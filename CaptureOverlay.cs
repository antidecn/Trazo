using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Trazo {

    /// <summary>
    /// Ventana sin bordes que cubre todos los monitores con la captura congelada.
    /// Primero se selecciona una zona y después se dibuja sobre ella.
    /// </summary>
    internal sealed partial class CaptureOverlay : Form {

        private enum Phase { Selecting, Editing }
        private enum Tool { Arrow, PathArrow, Line, Highlighter, Rectangle, Ellipse, Text, Pixelate, Picker }

        /// <summary>Lados de la zona que se arrastran al redimensionarla (dos a la vez en las esquinas).</summary>
        [Flags]
        private enum Edge { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

        private const int WM_DPICHANGED = 0x02E0;
        private const int MagnifierSource = 15;   // píxeles capturados alrededor del cursor
        /// <summary>Píxeles de la lupa por cada píxel de la pantalla: 8 al 100 %, y más con más escala para que no se vea pequeña.</summary>
        private int MagnifierZoom => Math.Max(8, (int)Math.Round(8 * scale));
        /// <summary>Gris del borde de la barra de herramientas; también el del recuadro de selección.</summary>
        private static readonly Color EdgeGray = Color.FromArgb(85, 85, 90);
        /// <summary>Borde fino de la barra de herramientas y la lupa.</summary>
        private static readonly Color GlassEdge = Color.FromArgb(70, 255, 255, 255);
        private static readonly float[] Widths = { 2, 3, 5, 8 };

        // Fuentes habituales de Windows que se ofrecen directamente; el resto, con "Otra fuente…"
        private static readonly string[] CommonFonts = {
            "Arial", "Segoe UI", "Calibri", "Verdana", "Tahoma", "Trebuchet MS",
            "Times New Roman", "Georgia", "Consolas", "Courier New", "Comic Sans MS", "Impact",
        };
        private static readonly float[] TextSizes = { 12, 14, 16, 18, 20, 24, 28, 32, 40, 48, 64, 72, 96 };
        private const float MinTextSize = 6, MaxTextSize = 300;
        /// <summary>Píxeles que se mueve el elemento seleccionado, o su borde, con cada pulsación de las flechas.</summary>
        private const int NudgeStep = 4;

        private readonly Bitmap screenshot;
        private readonly Bitmap dimmed;
        /// <summary>La captura pixelada para la herramienta de pixelar; se crea la primera vez que se usa.</summary>
        private Bitmap? mosaic;
        private readonly Rectangle virtualBounds;
        private readonly float scale;
        private readonly CrossCursor crossCursor;

        private Phase phase = Phase.Selecting;
        private Rectangle selection;
        private Point? selectStart;
        /// <summary>Botón con el que se elige la zona: el derecho la lleva directamente al lector de texto.</summary>
        private MouseButtons selectButton;
        private Edge resizing;
        // Botón para mover la zona entera: esquina elegida (0 arriba izq., 1 arriba der., 2 abajo izq., 3 abajo der.)
        // y si va dentro de la zona porque fuera no cabe
        private bool movingSelection;
        private int moveCorner;
        private bool moveInside;
        private bool moveHover;
        private Rectangle resizeOrigin;
        private Point resizeStart;
        private const int MinSelection = 8;

        private Tool tool = Tool.Arrow;
        private readonly List<Shape> shapes = new();
        private readonly Stack<List<Shape>> undoStack = new();
        private Shape? drawing;
        private Shape? selected;
        private bool moving;
        private bool movedSinceDown;
        // Arrastre del elemento seleccionado: dónde empezó y cuánto se ha movido ya (con el ajuste a las guías)
        private Point moveStart;
        private Point moveApplied;
        // Redimensionado del elemento seleccionado con sus tiradores
        private Edge shapeResize;
        private Rectangle shapeOrigin;
        // Ctrl+rueda: giro acumulado y elemento de la última racha, para deshacerla de una vez
        private int wheelDelta;
        private Shape? wheelShape;
        private int wheelUndoDepth = -1;
        // Flechas: elemento de la última racha de pulsaciones, para deshacerla de una vez
        private Shape? nudgeShape;
        private int nudgeUndoDepth = -1;

        private readonly AppSettings settings;
        /// <summary>El estilo o la herramienta han cambiado: se guarda una sola vez, al cerrar.</summary>
        private bool settingsChanged;
        private Color strokeColor;
        /// <summary>Rectángulos y elipses sin borde; flechas, líneas y textos siguen usando <see cref="strokeColor"/>.</summary>
        private bool noStroke;
        private Color? fillColor;
        private float strokeWidth;
        private string textFont;
        private float textSize;

        // El texto se escribe en un TextBox invisible (fuera de la vista) y se pinta en directo sobre la captura
        private TextBox? textEditor;
        private TextShape? editingText;
        private bool editingExisting;
        private bool caretVisible;
        private readonly System.Windows.Forms.Timer caretTimer = new() { Interval = Math.Max(300, SystemInformation.CaretBlinkTime) };

        private Point mouse = new(-1000, -1000);
        private string? status;
        private Color? statusSwatch;
        private Rectangle statusRect;
        private readonly System.Windows.Forms.Timer statusTimer = new() { Interval = 2500 };
        private readonly System.Windows.Forms.Timer fadeTimer = new() { Interval = 10 };

        private string? ocrText;
        private Rectangle ocrRect;
        private bool ocrRunning;

        private readonly ToolStrip toolbar;
        private readonly ToolStrip guidesBar;
        private readonly Dictionary<Tool, ToolStripButton> toolButtons = new();
        // Pintar flecha: el botón activa la herramienta y su desplegable elige recto o redondeado
        private ToolStripSplitButton arrowButton = null!;
        private bool pathRounded;
        /// <summary>Última flecha elegida (normal o pintada): la que activa el botón.</summary>
        private Tool arrowTool;
        private ToolStripButton guidesButton = null!;
        // Fuente y tamaño del texto: submenús del desplegable de la barra del texto
        private ToolStripMenuItem fontMenu = null!;
        private ToolStripMenuItem sizeMenu = null!;
        // Subrayador: el botón activa la herramienta y la barra del subrayado seleccionado elige el color
        // (los pastel de HighlighterShape.Pastels y, el último, el personalizado)
        private ToolStripButton highlighterButton = null!;
        private int highlighterIndex;
        private Color highlighterCustom;
        private Bitmap? toolbarBackdrop;
        private Bitmap? guidesBackdrop;
        private Bitmap? magnifierCard;
        private readonly List<Font> previewFonts = new();
        private readonly int iconSize;
        private readonly Font uiFont;
        private readonly CardStyle cards;

        public CaptureOverlay(Bitmap screenshot, Rectangle virtualBounds, AppSettings settings) {
            this.screenshot = screenshot;
            this.virtualBounds = virtualBounds;
            this.settings = settings;
            strokeColor = settings.StrokeColorValue;
            noStroke = settings.NoStroke;
            fillColor = settings.FillColorValue;
            strokeWidth = Widths.Contains(settings.StrokeWidth) ? settings.StrokeWidth : 3;
            textFont = string.IsNullOrWhiteSpace(settings.TextFont) ? TextShape.DefaultFontFamily : settings.TextFont;
            textSize = MathUtil.Clamp(settings.TextSize, MinTextSize, MaxTextSize);
            pathRounded = settings.PathArrowRounded;
            highlighterIndex = MathUtil.Clamp(settings.HighlighterColor, 0, HighlighterShape.Pastels.Length);
            highlighterCustom = settings.HighlighterCustomColorValue;
            // Configuraciones anteriores no guardaban la última flecha: entonces se deduce de la última herramienta
            string lastArrow = string.IsNullOrEmpty(settings.LastArrowTool) ? settings.LastTool : settings.LastArrowTool;
            arrowTool = lastArrow == nameof(Tool.PathArrow) ? Tool.PathArrow : Tool.Arrow;
            dimmed = CreateDimmed(screenshot);

            scale = DeviceDpi / 96f;
            iconSize = (int)Math.Round(20 * scale);
            uiFont = UiFont.Text(9f);
            cards = new CardStyle(scale);
            showGuides = settings.ShowGuides;

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = virtualBounds;
            ShowInTaskbar = false;
            TopMost = true;
            Opacity = 0;
            KeyPreview = true;
            crossCursor = new CrossCursor(scale);
            Cursor = crossCursor.Cursor;
            Text = "Trazo";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

            // La barra del elemento va primero: lleva los menús de texto que la principal pone al día al crearse,
            // y queda por encima de las otras si se solapan
            shapeBar = BuildShapeBar();
            Controls.Add(shapeBar);
            toolbarLayout = ToolbarLayout.Load(settings);
            toolbar = BuildToolbar();
            ApplyToolbarLayout();
            Controls.Add(toolbar);
            guidesBar = BuildGuidesBar();
            Controls.Add(guidesBar);
            // Se abre con la última herramienta de dibujo usada
            SetTool(Enum.TryParse(settings.LastTool, out Tool last) && IsDrawingTool(last) ? last : Tool.Arrow);

            statusTimer.Tick += (_, _) => ShowStatus(null);
            frameDashTimer.Tick += (_, _) => AdvanceFrameDash();
            tipTimer.Tick += (_, _) => PlaceTip();
            caretTimer.Tick += (_, _) => {
                caretVisible = !caretVisible;
                InvalidateEditingText();
            };
        }

        // ───────────────────────────── Ciclo de vida ─────────────────────────────

        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            Bounds = virtualBounds;
            TakeFocus();
            UpdateHint();
            FadeIn();
        }

        private const int FadeInMs = 300;

        /// <summary>
        /// La pantalla se va oscureciendo al abrir. Como la captura coincide con lo que ya se ve,
        /// basta con subir la opacidad de la ventana.
        /// </summary>
        private void FadeIn() {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            fadeTimer.Tick += (_, _) => {
                double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / FadeInMs);
                // Al llegar a 1 WinForms quita el estilo de ventana con capas y se vuelve a pintar sin coste extra
                Opacity = 1 - Math.Pow(1 - t, 3);
                if (t >= 1) fadeTimer.Stop();
            };
            fadeTimer.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e) {
            // Una sola escritura por captura, aunque se cambie el estilo muchas veces (p. ej. con Ctrl+rueda)
            if (settingsChanged) {
                settingsChanged = false;
                try {
                    settings.Save();
                } catch (Exception) {
                    // Sin permisos o disco lleno: el estilo se conserva en memoria mientras Trazo siga abierto
                }
            }
            base.OnFormClosed(e);
        }

        protected override void WndProc(ref Message m) {
            // La ventana abarca monitores con distinto escalado: Windows no debe redimensionarla
            if (m.Msg == WM_DPICHANGED) return;
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                statusTimer.Dispose();
                frameDashTimer.Dispose();
                tipTimer.Dispose();
                caretTimer.Dispose();
                fadeTimer.Dispose();
                screenshot.Dispose();
                dimmed.Dispose();
                mosaic?.Dispose();
                hintKeyFont?.Dispose();
                toolbarBackdrop?.Dispose();
                guidesBackdrop?.Dispose();
                shapeBarBackdrop?.Dispose();
                DisposeCustomizerImages();
                magnifierCard?.Dispose();
                foreach (Font f in previewFonts) f.Dispose();
                // Iconos de la barra y de sus desplegables y submenús; los desplegables propios
                // (DarkMenu.Style) no se liberan solos con su botón. También los de los botones ocultos.
                void DisposeItems(IEnumerable<ToolStripItem> items) {
                    foreach (ToolStripItem item in items) {
                        item.Image?.Dispose();
                        if (item is ToolStripDropDownItem { HasDropDownItems: true } dd) {
                            DisposeItems(dd.DropDownItems.Cast<ToolStripItem>());
                            if (!dd.DropDown.IsDisposed) dd.DropDown.Dispose();
                        }
                    }
                }
                DisposeItems(toolbarItems.Values.Append(customizeButton).Append(guidesButton).Concat(shapeBar.Items.Cast<ToolStripItem>()));
                uiFont.Dispose();
                cards.Dispose();
            }
            base.Dispose(disposing);
            // Después de cerrar la ventana, cuando ya no se está mostrando
            if (disposing) crossCursor.Dispose();
        }

        /// <summary>
        /// La captura oscurecida (como un velo negro de alfa 175: cada canal a 80/255). Se calcula por filas
        /// en paralelo: con varios monitores es unas tres veces más rápido que pintar el velo con GDI+.
        /// </summary>
        private static Bitmap CreateDimmed(Bitmap source) {
            int w = source.Width, h = source.Height;
            var rect = new Rectangle(0, 0, w, h);
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            BitmapData src = source.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            BitmapData dst = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try {
                Parallel.For(0, h, () => new int[w], (y, _, row) => {
                    Marshal.Copy(src.Scan0 + y * src.Stride, row, 0, w);
                    for (int x = 0; x < w; x++) {
                        // Rojo y azul a la vez, y luego verde: multiplicar por 80 y dividir por 256 ≈ 80/255
                        int p = row[x];
                        row[x] = unchecked((int)0xFF000000) | (((p & 0xFF00FF) * 80 >> 8) & 0xFF00FF) | (((p & 0x00FF00) * 80 >> 8) & 0x00FF00);
                    }
                    Marshal.Copy(row, 0, dst.Scan0 + y * dst.Stride, w);
                    return row;
                }, _ => { });
            } finally {
                bmp.UnlockBits(dst);
                source.UnlockBits(src);
            }
            return bmp;
        }

        // ───────────────────────────── Barra de herramientas ─────────────────────────────

        /// <summary>Barra vacía con el aspecto de cristal de Trazo (la de herramientas y la de las guías).</summary>
        private ToolStrip NewGlassStrip() => new() {
            Dock = DockStyle.None,
            GripStyle = ToolStripGripStyle.Hidden,
            AutoSize = true,
            CanOverflow = false,
            // Fondo transparente: el renderizador pinta el efecto cristal y las esquinas redondeadas
            BackColor = Color.Transparent,
            Renderer = new GlassToolbarRenderer(this),
            Font = uiFont,
            ImageScalingSize = new Size(iconSize, iconSize),
            // WinForms deja 2 px de más a la derecha de los botones: se compensan a la izquierda para que queden centrados
            Padding = new Padding(GlassPad + 2, GlassPad, GlassPad, GlassPad),
            Visible = false,
            Cursor = Cursors.Default,
            // Las descripciones las pinta Trazo (CaptureOverlay.Tips.cs)
            ShowItemToolTips = false,
        };

        /// <summary>
        /// Recuadro aparte, a la izquierda de la barra de herramientas, con el botón de las guías: es un ajuste de la
        /// captura, no una herramienta, y no se puede quitar ni mover como los botones de la barra.
        /// </summary>
        private int GlassPad => (int)Math.Round(6 * scale);

        private ToolStrip BuildGuidesBar() {
            ToolStrip strip = NewGlassStrip();
            guidesButton = NewIconButton("Guías (Ctrl+R)\nAl mover o redimensionar un elemento, se ajusta al centro y a los bordes\n" +
                                         "de la zona y de los demás elementos · Alt: mover sin ajustar", GuidesIcon(), ToggleGuides);
            AttachTip(guidesButton);
            strip.Items.Add(guidesButton);
            return strip;
        }

        /// <summary>Botón de icono de las barras, con su descripción (la pinta Trazo) y lo que hace al pulsarlo.</summary>
        private ToolStripButton NewIconButton(string tip, Image? image, Action onClick) {
            var button = new ToolStripButton {
                DisplayStyle = ToolStripItemDisplayStyle.Image,
                Image = image,
                ToolTipText = tip,
                AutoToolTip = false,
                Padding = new Padding(S(4)),
                Margin = new Padding(1, 0, 1, 0),
            };
            button.Click += (_, _) => onClick();
            return button;
        }

        /// <summary>Gris de los iconos apagados: el de las guías cuando están desactivadas.</summary>
        private static readonly Color DimInk = Color.FromArgb(115, 115, 122);

        /// <summary>El imán de las guías: blanco si están activadas y gris oscuro si no.</summary>
        private Bitmap GuidesIcon() => Icons.Create(IconKind.Guides, iconSize, showGuides ? Icons.LightInk : DimInk);

        private ToolStrip BuildToolbar() {
            ToolStrip strip = NewGlassStrip();

            // Cada botón se registra con su clave; ApplyToolbarLayout los coloca en el orden del usuario
            T Add<T>(string key, T item) where T : ToolStripItem {
                strip.Items.Add(item);
                toolbarItems[key] = item;
                return item;
            }

            ToolStripButton IconButton(string key, IconKind kind, string tip, Action onClick) =>
                Add(key, NewIconButton(tip, Icons.Create(kind, iconSize, Icons.LightInk), onClick));

            void AddTool(Tool t, IconKind icon, string tip) => toolButtons[t] = IconButton(t.ToString(), icon, tip, () => SetTool(t));

            // Botón de herramienta con desplegable: activa la herramienta y, si ya está activa, abre el desplegable
            ToolStripSplitButton SplitTool(string key, string tip, Action select) {
                int pad = (int)Math.Round(4 * scale);
                var b = new ToolStripSplitButton {
                    DisplayStyle = ToolStripItemDisplayStyle.Image,
                    ToolTipText = tip,
                    AutoToolTip = false,
                    // Sin relleno a la derecha: la flecha del desplegable queda pegada al icono
                    Padding = new Padding(pad, pad, 0, pad),
                    Margin = new Padding(1, 0, 1, 0),
                    DropDownButtonWidth = (int)Math.Round(9 * scale),
                };
                b.ButtonClick += (_, _) => {
                    if (IsActive(b)) b.ShowDropDown();
                    else select();
                };
                return Add(key, b);
            }

            AddTool(Tool.Rectangle, IconKind.Rectangle, "Rectángulo (R)\nMayús: cuadrado");
            AddTool(Tool.Ellipse, IconKind.Ellipse, "Elipse (E)\nMayús: círculo");
            // El botón vuelve a la última flecha usada; el desplegable elige entre las tres
            arrowButton = SplitTool("Arrows", "Flechas\nFlecha (A) · Mayús: horizontal / vertical\n" +
                                    "Pintar flecha (F): dibuja el recorrido a mano y Trazo lo endereza\n" +
                                    "F otra vez: recto / redondeado · Mayús: sin diagonales", () => SetTool(arrowTool));
            var simple = new ToolStripMenuItem("Flecha", Icons.Create(IconKind.Arrow, iconSize, Icons.LightInk)) { Tag = ArrowMode.Simple };
            simple.Click += (_, _) => SetTool(Tool.Arrow);
            arrowButton.DropDownItems.Add(simple);
            foreach (bool rounded in new[] { false, true }) {
                var item = new ToolStripMenuItem(rounded ? "Redondeado" : "Recto",
                    Icons.Create(rounded ? IconKind.PathArrowRounded : IconKind.PathArrowStraight, iconSize, Icons.LightInk)) {
                    Tag = rounded ? ArrowMode.Rounded : ArrowMode.Straight,
                };
                item.Click += (_, _) => {
                    SetPathMode(rounded);
                    SetTool(Tool.PathArrow);
                };
                arrowButton.DropDownItems.Add(item);
            }
            DarkMenu.Style(arrowButton);
            UpdateArrowButton();
            AddTool(Tool.Line, IconKind.Line, "Línea (L)\nMayús: horizontal / vertical");
            // Su icono lleva el color con el que se subraya; el color se cambia en la barra del subrayado seleccionado
            highlighterButton = Add("Highlighter", NewIconButton("Subrayador (H)\nA mano alzada · Mayús: recto\nH otra vez: siguiente color",
                                                                 null, () => SetTool(Tool.Highlighter)));
            toolButtons[Tool.Highlighter] = highlighterButton;
            UpdateHighlighterButton();
            AddTool(Tool.Text, IconKind.Text, "Texto (T)\nIntro: aceptar · Mayús+Intro: nueva línea\nDoble clic en un texto seleccionado para editarlo");

            AddTool(Tool.Pixelate, IconKind.Pixelate, "Pixelar (P)\nOculta lo que hay debajo de la zona");
            AddTool(Tool.Picker, IconKind.Picker, "Cuentagotas (I)\nCopia el color de un píxel");
            IconButton("Ocr", IconKind.Ocr, "Leer texto (O)\nReconoce el texto de la zona y lo copia", RecognizeText);
            IconButton("Copy", IconKind.Copy, "Copiar imagen y cerrar (Ctrl+C / Intro)", CopyAndClose);
            IconButton("Save", IconKind.Save, "Guardar como imagen (Ctrl+S)", SaveAndClose);
            IconButton("Undo", IconKind.Undo, "Deshacer (Ctrl+Z)", Undo);
            IconButton("Close", IconKind.Close, "Cerrar sin guardar (Esc)", Close);

            // Tres puntos estrechos y sin escalar, siempre al final: ponen la barra en modo edición
            int dotsPad = (int)Math.Round(4 * scale), dotsSide = (int)Math.Round(2 * scale);
            customizeButton = new ToolStripButton {
                DisplayStyle = ToolStripItemDisplayStyle.Image,
                Image = Icons.MoreDots(iconSize, Icons.LightInk),
                ImageScaling = ToolStripItemImageScaling.None,
                ToolTipText = "Personalizar la barra\nOrdenar, ocultar botones y añadir separadores",
                AutoToolTip = false,
                Padding = new Padding(dotsSide, dotsPad, dotsSide, dotsPad),
                Margin = new Padding(1, 0, 0, 0),
            };
            customizeButton.Click += (_, _) => StartCustomizing();
            foreach (ToolStripItem item in toolbarItems.Values.Append(customizeButton)) AttachTip(item);

            UpdateTextControls();
            return strip;
        }

        /// <summary>
        /// Elige el color de borde partiendo de <paramref name="current"/> (null: sin color) y lo aplica.
        /// "Sin color" solo se ofrece en rectángulos y elipses: flechas, líneas y textos siempre llevan color.
        /// </summary>
        private void PickStroke(Color? current, bool allowNone) {
            Color? c;
            if (allowNone) {
                if (!PickWithDialogOrNone(current, out c)) return;
            } else {
                c = PickWithDialog(current ?? strokeColor);
                if (c == null) return;
            }
            noStroke = c == null;
            if (c is Color color) strokeColor = color;
            DrawingStyleChanged(SetStroke);
        }

        /// <summary>Elige el relleno partiendo de <paramref name="current"/> (null: sin relleno) y lo aplica.</summary>
        private void PickFill(Color? current) {
            if (!PickWithDialogOrNone(current, out Color? c)) return;
            fillColor = c;
            DrawingStyleChanged(SetFill);
        }

        /// <summary>Opciones de grosor de un desplegable; el marcado lo pone quien lo muestra.</summary>
        private void AddWidthItems(ToolStripDropDownItem button) {
            foreach (float w in Widths) {
                var item = new ToolStripMenuItem($"{w} px", Icons.Line(w, iconSize, Icons.LightInk)) { Tag = w };
                item.Click += (_, _) => {
                    strokeWidth = w;
                    DrawingStyleChanged(s => s.Width = strokeWidth);
                };
                button.DropDownItems.Add(item);
            }
        }

        private static void CheckWidth(ToolStripDropDownItem button, float width) {
            foreach (ToolStripMenuItem item in button.DropDownItems) item.Checked = item.Tag is float w && w == width;
        }

        private void SetFill(Shape s) {
            if (s is not SegmentShape and not PixelateShape and not PathArrowShape and not HighlighterShape) s.Fill = fillColor;
        }

        /// <summary>Color de borde de un elemento: los rectángulos y elipses pueden ir sin borde; el resto, siempre con color.</summary>
        private Color StrokeFor(Shape s) => noStroke && CanHaveNoStroke(s) ? Color.Transparent : strokeColor;

        private static bool CanHaveNoStroke(Shape s) => s is RectangleShape or EllipseShape;

        /// <summary>Color de borde de un elemento, o null si va sin borde.</summary>
        private static Color? StrokeOrNone(Shape s) => s.Stroke.A == 0 ? null : s.Stroke;

        private void SetStroke(Shape s) {
            // Los subrayados tienen sus propios colores, en la barra del subrayado, y el pixelado no tiene borde
            if (s is not HighlighterShape and not PixelateShape) s.Stroke = StrokeFor(s);
        }

        /// <summary>Pintar flecha en recto o redondeado; también cambia la flecha pintada que esté seleccionada.</summary>
        private void SetPathMode(bool rounded) {
            if (selected is PathArrowShape) ApplyStyleToSelected(s => ((PathArrowShape)s).Rounded = rounded);
            pathRounded = rounded;
            if (settings.PathArrowRounded != rounded) {
                settings.PathArrowRounded = rounded;
                settingsChanged = true;
            }
            UpdateArrowButton();
        }

        private Color HighlighterColor => highlighterIndex < HighlighterShape.Pastels.Length
            ? HighlighterShape.Pastels[highlighterIndex]
            : highlighterCustom;

        /// <summary>Color del subrayador (índice de los pastel o, el último, el personalizado); también recolorea el subrayado seleccionado.</summary>
        private void SetHighlighterColor(int index) {
            highlighterIndex = index;
            if (selected is HighlighterShape) ApplyStyleToSelected(s => s.Stroke = HighlighterColor);
            if (settings.HighlighterColor != index) {
                settings.HighlighterColor = index;
                settingsChanged = true;
            }
            UpdateHighlighterButton();
        }

        /// <summary>
        /// Elige el color del subrayador con el selector de color. Si es uno de los pastel se recuerda como tal;
        /// si no, pasa a ser el personalizado (H con la herramienta sigue pasando por los pastel y el personalizado).
        /// </summary>
        private void PickHighlighterColor(Color current) {
            if (PickWithDialog(current) is not Color color) return;
            int index = Array.FindIndex(HighlighterShape.Pastels, p => p.ToArgb() == color.ToArgb());
            if (index < 0) {
                highlighterCustom = color;
                settings.HighlighterCustomColorValue = color;
                index = HighlighterShape.Pastels.Length;
            }
            SetHighlighterColor(index);
        }

        /// <summary>El icono del botón lleva el color con el que se subraya.</summary>
        private void UpdateHighlighterButton() {
            highlighterButton.Image?.Dispose();
            highlighterButton.Image = Icons.Highlighter(HighlighterColor, iconSize, Icons.LightInk);
        }

        private enum ArrowMode { Simple, Straight, Rounded }

        private ArrowMode CurrentArrowMode => arrowTool == Tool.Arrow ? ArrowMode.Simple : pathRounded ? ArrowMode.Rounded : ArrowMode.Straight;

        /// <summary>Si la herramienta del botón con desplegable (el de las flechas) es la elegida.</summary>
        private bool IsActive(ToolStripSplitButton button) => button == arrowButton && tool is Tool.Arrow or Tool.PathArrow;

        /// <summary>El icono del botón de flechas es el de la última flecha usada, que queda marcada en el desplegable.</summary>
        private void UpdateArrowButton() {
            ArrowMode mode = CurrentArrowMode;
            arrowButton.Image?.Dispose();
            arrowButton.Image = Icons.Create(mode switch {
                ArrowMode.Simple => IconKind.Arrow,
                ArrowMode.Rounded => IconKind.PathArrowRounded,
                _ => IconKind.PathArrowStraight,
            }, iconSize, Icons.LightInk);
            foreach (ToolStripMenuItem item in arrowButton.DropDownItems) item.Checked = item.Tag is ArrowMode m && m == mode;
        }

        private void SetTextFont(string family) {
            textFont = family;
            DrawingStyleChanged(s => { if (s is TextShape t) t.FontFamily = textFont; });
        }

        private void SetTextSize(float size) {
            textSize = MathUtil.Clamp(size, MinTextSize, MaxTextSize);
            DrawingStyleChanged(s => { if (s is TextShape t) t.FontSize = textSize; });
        }

        /// <summary>Cualquier fuente instalada, con el diálogo de fuentes de Windows.</summary>
        private void PickOtherFont() {
            // El diálogo trabaja en puntos; el texto de Trazo, en píxeles de la captura
            // Parte de la fuente del texto seleccionado o en edición, o de la de los siguientes
            TextShape? text = editingText ?? selected as TextShape;
            using var current = new Font(text?.FontFamily ?? textFont, Math.Max(1, (text?.FontSize ?? textSize) * 72f / 96f));
            using var dialog = new FontDialog {
                Font = current,
                ShowEffects = false,
                FontMustExist = true,
                AllowVerticalFonts = false,
                MinSize = 5,
                MaxSize = 220,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            textFont = dialog.Font.FontFamily.Name;
            textSize = MathUtil.Clamp((float)Math.Round(dialog.Font.SizeInPoints * 96f / 72f), MinTextSize, MaxTextSize);
            DrawingStyleChanged(s => {
                if (s is not TextShape t) return;
                t.FontFamily = textFont;
                t.FontSize = textSize;
            });
        }

        /// <summary>
        /// El desplegable de la barra del texto muestra la fuente y el tamaño del texto seleccionado o en edición
        /// (o los que se usarán en el siguiente).
        /// </summary>
        private void UpdateTextControls() {
            TextShape? text = editingText ?? selected as TextShape;
            string font = text?.FontFamily ?? textFont;
            float size = text?.FontSize ?? textSize;

            fontMenu.Text = $"Fuente: {(font.Length > 20 ? font.Substring(0, 19) + "…" : font)}";
            sizeMenu.Text = $"Tamaño: {size} px";
            foreach (ToolStripItem item in fontMenu.DropDownItems) {
                if (item is ToolStripMenuItem m && m.Tag is string name) m.Checked = name.Equals(font, StringComparison.OrdinalIgnoreCase);
            }
            foreach (ToolStripItem item in sizeMenu.DropDownItems) {
                if (item is ToolStripMenuItem m) m.Checked = m.Tag is float s && s == size;
            }
        }

        /// <summary>
        /// Aplica el cambio (solo esa propiedad) al elemento seleccionado o al texto en edición,
        /// y recuerda el estilo para la próxima captura y el próximo arranque.
        /// </summary>
        private void DrawingStyleChanged(Action<Shape> apply) {
            ApplyStyleToSelected(apply);
            UpdateTextControls();
            settings.StrokeColorValue = strokeColor;
            settings.NoStroke = noStroke;
            settings.FillColorValue = fillColor;
            settings.StrokeWidth = strokeWidth;
            settings.TextFont = textFont;
            settings.TextSize = textSize;
            settingsChanged = true;
        }

        private Color? PickWithDialog(Color current) {
            settings.RecentColors ??= new List<string>();
            Color? picked = ColorPicker.Pick(this, current, settings.RecentColors);
            if (picked != null) settingsChanged = true;
            return picked;
        }

        /// <summary>Selector con la muestra "Sin color". False si se cancela; <paramref name="picked"/> es null si se elige sin color.</summary>
        private bool PickWithDialogOrNone(Color? current, out Color? picked) {
            settings.RecentColors ??= new List<string>();
            bool accepted = ColorPicker.PickOrNone(this, current, settings.RecentColors, out picked);
            if (accepted) settingsChanged = true;
            return accepted;
        }

        /// <summary>Herramientas que se recuerdan entre capturas; el cuentagotas y Pixelar, no.</summary>
        private static bool IsDrawingTool(Tool t) => t is Tool.Arrow or Tool.PathArrow or Tool.Line or Tool.Highlighter or Tool.Rectangle or Tool.Ellipse or Tool.Text;

        private void SetTool(Tool t) {
            CommitText();
            // Al cambiar de herramienta se suelta el elemento seleccionado
            if (t != tool) Deselect();
            tool = t;
            foreach (KeyValuePair<Tool, ToolStripButton> pair in toolButtons) pair.Value.Checked = pair.Key == t;
            if (t is Tool.Arrow or Tool.PathArrow) {
                if (t != arrowTool) {
                    arrowTool = t;
                    UpdateArrowButton();
                }
                // Se recuerda aparte para que el botón la siga mostrando aunque luego se use otra herramienta
                if (settings.LastArrowTool != t.ToString()) {
                    settings.LastArrowTool = t.ToString();
                    settingsChanged = true;
                }
            }
            // El botón partido no tiene estado marcado: el renderizador lo resalta según la herramienta
            arrowButton.Invalidate();
            if (IsDrawingTool(t) && settings.LastTool != t.ToString()) {
                settings.LastTool = t.ToString();
                settingsChanged = true;
            }
            UpdateTextControls();
            Cursor = ToolCursor;
            Invalidate(MagnifierRect(mouse));
        }

        private Cursor ToolCursor => phase == Phase.Selecting ? crossCursor.Cursor
            // Fuera de la zona no se puede dibujar: cursor normal sea cual sea la herramienta
            : !selection.Contains(mouse) ? Cursors.Default
            : tool switch {
            Tool.Text => Cursors.IBeam,
            // Elegida la zona, la cruz deja paso al cursor normal del usuario
            _ => Cursors.Default,
        };

        private void PositionToolbar() {
            (toolbar.Bounds, guidesBar.Bounds) = ToolbarsBounds();
            toolbarBackdrop?.Dispose();
            toolbarBackdrop = CreateBlurredBackdrop(toolbar.Bounds);
            guidesBackdrop?.Dispose();
            guidesBackdrop = CreateBlurredBackdrop(guidesBar.Bounds);
        }

        /// <summary>Las dos barras se muestran y ocultan a la vez; la del elemento seleccionado, con ellas.</summary>
        private bool ToolbarsVisible {
            set {
                toolbar.Visible = value;
                guidesBar.Visible = value;
                UpdateShapeBar();
            }
        }

        /// <summary>Fondo difuminado de cada barra de cristal.</summary>
        private Bitmap? BackdropFor(ToolStrip bar) =>
            bar == guidesBar ? guidesBackdrop : bar == shapeBar ? shapeBarBackdrop : toolbarBackdrop;

        /// <summary>
        /// El recuadro de las guías y, a su derecha con un hueco, la barra de herramientas: se colocan como un solo bloque
        /// (debajo de la zona y alineado a su derecha, o encima si no cabe).
        /// </summary>
        private (Rectangle toolbar, Rectangle guides) ToolbarsBounds() {
            Size main = toolbar.PreferredSize, side = guidesBar.PreferredSize;
            Rectangle all = ToolbarBounds(new Size(side.Width + ToolbarGap + main.Width, Math.Max(main.Height, side.Height)));
            var bar = new Rectangle(all.Right - main.Width, all.Y, main.Width, main.Height);
            return (bar, GuidesBoxLeftOf(bar));
        }

        private int ToolbarGap => (int)Math.Round(8 * scale);

        /// <summary>Sitio del recuadro de las guías junto a una barra en esa posición (también mientras se anima el modo edición).</summary>
        private Rectangle GuidesBoxLeftOf(Rectangle bar) {
            Size side = guidesBar.PreferredSize;
            return new Rectangle(bar.X - ToolbarGap - side.Width, bar.Y, side.Width, side.Height);
        }

        /// <summary>Sitio de una barra de ese tamaño: debajo de la zona y alineada a su derecha, o encima si no cabe.</summary>
        private Rectangle ToolbarBounds(Size size) {
            Rectangle area = ScreenAreaFor(selection);
            int x = selection.Right - size.Width;
            int y = selection.Bottom + 6;
            if (y + size.Height > area.Bottom) y = selection.Top - size.Height - 6;
            if (y < area.Top) y = selection.Bottom - size.Height - 6;

            x = Math.Max(area.Left, Math.Min(x, area.Right - size.Width));
            y = Math.Max(area.Top, Math.Min(y, area.Bottom - size.Height));
            return new Rectangle(new Point(x, y), size);
        }

        /// <summary>
        /// Fondo de cristal de las barras: lo de detrás difuminado, un velo oscuro translúcido (más opaco cuanto mayor
        /// es <paramref name="veil"/>), esquinas redondeadas y un borde fino. El fondo difuminado va en <paramref name="backdropAt"/>
        /// (por defecto, en la esquina de la barra).
        /// </summary>
        private void DrawGlass(Graphics g, Rectangle bounds, Bitmap? backdrop, int veil, Pen edge, Point? backdropAt = null) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            using GraphicsPath path = Ui.RoundedRect(r, (int)Math.Round(12 * scale));
            if (backdrop != null) {
                GraphicsState state = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                Point at = backdropAt ?? bounds.Location;
                g.DrawImageUnscaled(backdrop, at.X, at.Y);
                g.Restore(state);
            }
            using (var brush = new SolidBrush(Color.FromArgb(veil, 18, 18, 20))) g.FillPath(brush, path);
            g.DrawPath(edge, path);
        }

        /// <summary>La captura (oscurecida fuera de la zona) que hay en <paramref name="r"/>, pintada desde el origen de <paramref name="g"/>.</summary>
        private void DrawScreenBehind(Graphics g, Rectangle r) {
            g.DrawImage(dimmed, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel);
            Rectangle bright = Rectangle.Intersect(r, selection);
            if (bright.IsEmpty) return;
            var dest = bright;
            dest.Offset(-r.X, -r.Y);
            g.DrawImage(screenshot, dest, bright, GraphicsUnit.Pixel);
        }

        /// <summary>
        /// Lo que hay detrás de la barra, difuminado, para el efecto cristal. Se calcula una sola vez
        /// al colocar la barra: reducir la imagen 10 veces y volver a ampliarla la desenfoca casi gratis.
        /// </summary>
        private Bitmap CreateBlurredBackdrop(Rectangle r) {
            using var behind = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(behind)) DrawScreenBehind(g, r);

            int sw = Math.Max(1, r.Width / 10), sh = Math.Max(1, r.Height / 10);
            using var small = new Bitmap(sw, sh, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(small)) {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(behind, 0, 0, sw, sh);
            }

            var result = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(result))
            using (var attrs = new ImageAttributes()) {
                attrs.SetWrapMode(WrapMode.TileFlipXY);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(small, new Rectangle(0, 0, r.Width, r.Height), 0, 0, sw, sh, GraphicsUnit.Pixel, attrs);
            }
            return result;
        }

        protected override void OnInvalidated(InvalidateEventArgs e) {
            base.OnInvalidated(e);
            // Las barras pintan lo que tienen detrás (esquinas transparentes): se repintan si eso cambia
            foreach (ToolStrip bar in new[] { toolbar, guidesBar, shapeBar }) {
                if (bar is { Visible: true } && e.InvalidRect.IntersectsWith(bar.Bounds)) bar.Invalidate();
            }
        }

        /// <summary>
        /// Barra con aspecto de cristal: fondo difuminado con un velo gris translúcido, esquinas redondeadas
        /// y botones con resaltado suave. Los desplegables usan el estilo de <see cref="DarkMenu.Style"/>.
        /// </summary>
        private sealed class GlassToolbarRenderer : ToolStripProfessionalRenderer {

            private readonly CaptureOverlay owner;

            public GlassToolbarRenderer(CaptureOverlay owner) {
                this.owner = owner;
                RoundedEdges = false;
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
                using var edge = new Pen(GlassEdge, 1f);
                owner.DrawGlass(e.Graphics, new Rectangle(Point.Empty, e.ToolStrip.Size),
                    owner.BackdropFor(e.ToolStrip), 205, edge);
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
                // El borde ya va en el fondo, redondeado
            }

            protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) {
                var button = (ToolStripButton)e.Item;
                DrawHighlight(e.Graphics, e.Item, button.Pressed, button.Checked);
            }

            protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) =>
                DrawHighlight(e.Graphics, e.Item, e.Item.Pressed, active: false);

            protected override void OnRenderSplitButtonBackground(ToolStripItemRenderEventArgs e) {
                var button = (ToolStripSplitButton)e.Item;
                DrawHighlight(e.Graphics, e.Item, button.ButtonPressed || button.DropDownButtonPressed, owner.IsActive(button));
                // Un poco a la izquierda del centro de su zona, para que quede pegada al icono
                Rectangle arrowBounds = button.DropDownButtonBounds;
                arrowBounds.Offset(-(int)Math.Round(2 * owner.scale), 0);
                DrawArrow(new ToolStripArrowRenderEventArgs(e.Graphics, button, arrowBounds, Icons.LightInk, ArrowDirection.Down));
            }

            /// <summary>Velo blanco redondeado: más intenso al pulsar, medio en la herramienta activa y suave al pasar por encima.</summary>
            private void DrawHighlight(Graphics g, ToolStripItem item, bool pressed, bool active) {
                int alpha = pressed ? 75 : active ? 60 : item.Selected ? 35 : 0;
                if (alpha == 0) return;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new Rectangle(0, 0, item.Width - 1, item.Height - 1);
                using GraphicsPath path = Ui.RoundedRect(r, (int)Math.Round(6 * owner.scale));
                using var brush = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255));
                g.FillPath(brush, path);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
                int x = e.Item.Width / 2;
                int margin = e.Item.Height / 4;
                using var pen = new Pen(Color.FromArgb(70, 255, 255, 255), 1f);
                e.Graphics.DrawLine(pen, x, margin, x, e.Item.Height - margin);
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) {
                e.ArrowColor = Icons.LightInk;
                base.OnRenderArrow(e);
            }
        }

        /// <summary>Área de trabajo (en coordenadas de la ventana) del monitor que contiene el rectángulo.</summary>
        private Rectangle ScreenAreaFor(Rectangle clientRect) {
            var screenRect = clientRect;
            screenRect.Offset(virtualBounds.Location);
            Rectangle area = System.Windows.Forms.Screen.FromRectangle(screenRect).WorkingArea;
            area.Offset(-virtualBounds.X, -virtualBounds.Y);
            return area;
        }

        // ───────────────────────────── Pintado ─────────────────────────────

        protected override void OnPaintBackground(PaintEventArgs e) {
            // Todo se pinta en OnPaint
        }

        protected override void OnPaint(PaintEventArgs e) {
            Graphics g = e.Graphics;
            Rectangle clip = e.ClipRectangle;

            // Copia directa de píxeles: lo más rápido posible
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(dimmed, clip, clip, GraphicsUnit.Pixel);
            if (!selection.IsEmpty) {
                Rectangle bright = Rectangle.Intersect(clip, selection);
                if (!bright.IsEmpty) g.DrawImage(screenshot, bright, bright, GraphicsUnit.Pixel);
            }
            g.CompositingMode = CompositingMode.SourceOver;

            if (!selection.IsEmpty) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                GraphicsState state = g.Save();
                g.SetClip(selection);
                // Solo las figuras que tocan la parte que se repinta (con la que se está dibujando en su sitio)
                foreach (Shape s in PaintOrder(drawing == null ? shapes : shapes.Append(drawing))) {
                    if (s.Bounds.IntersectsWith(clip)) s.Draw(g);
                }
                editingText?.Draw(g);
                DrawGuides(g);
                g.Restore(state);

                if (editingText != null && textEditor != null) DrawCaret(g, editingText, textEditor.SelectionStart);

                // El borde de la zona y sus escuadras solo si se repinta algo de su franja: dibujarlos crea pinceles
                // y trazados, y la mayoría de repintados (mover un elemento, la línea del marco) caen dentro de la zona
                if (TouchesSelectionEdge(clip)) {
                    DrawSelectionFrame(g);
                    if (phase == Phase.Editing) DrawSelectionHandles(g);
                }
                if (clip.IntersectsWith(MoveHandleBounds)) DrawMoveHandle(g);
                // Lo seleccionado o el texto que se escribe, encima de los tiradores de la zona
                DrawShapeHandles(g, HandleTarget);
                if (phase == Phase.Selecting || resizing != Edge.None) DrawSizeLabel(g);
            }

            // La lupa del cuentagotas pasa por encima del recordatorio
            if (!hintRect.IsEmpty) DrawHint(g);
            if (ShowMagnifier) DrawMagnifier(g);
            if (ocrText != null) DrawOcrPreview(g);
            if (status != null) DrawStatus(g);
            if (customizing) DrawCustomizer(g);
            DrawTip(g);
        }

        /// <summary>Radio de las esquinas de la zona: solo es un detalle visual, la captura sigue siendo rectangular.</summary>
        private int SelectionRadius => Math.Min((int)Math.Round(4 * scale), Math.Min(selection.Width, selection.Height) / 2);

        /// <summary>
        /// Si <paramref name="clip"/> toca la franja del borde de la zona: el borde, sus esquinas redondeadas y las
        /// escuadras (de 3 px con sombra) no se salen de unos pocos píxeles a cada lado de él.
        /// </summary>
        private bool TouchesSelectionEdge(Rectangle clip) {
            int band = S(5) + 2;
            return clip.IntersectsWith(Rectangle.Inflate(selection, band, band))
                && !Rectangle.Inflate(selection, -band, -band).Contains(clip);
        }

        /// <summary>Borde redondeado de la zona; fuera de la curva se vuelve a pintar la pantalla oscurecida.</summary>
        private void DrawSelectionFrame(Graphics g) {
            int radius = SelectionRadius;
            using var border = new Pen(EdgeGray, 1);
            if (radius < 1) {
                g.SmoothingMode = SmoothingMode.None;
                g.DrawRectangle(border, selection.X, selection.Y, selection.Width - 1, selection.Height - 1);
                return;
            }

            g.SmoothingMode = SmoothingMode.AntiAlias;
            using GraphicsPath rounded = Ui.RoundedRect(new Rectangle(selection.X, selection.Y, selection.Width - 1, selection.Height - 1), radius);
            using (var ring = new GraphicsPath(FillMode.Alternate)) {
                ring.AddRectangle(new RectangleF(selection.X - 0.5f, selection.Y - 0.5f, selection.Width, selection.Height));
                ring.AddPath(rounded, false);

                int size = radius + 2;
                var image = new Rectangle(Point.Empty, dimmed.Size);
                GraphicsState state = g.Save();
                foreach (Point corner in new[] {
                    new Point(selection.X - 1, selection.Y - 1), new Point(selection.Right - size + 1, selection.Y - 1),
                    new Point(selection.X - 1, selection.Bottom - size + 1), new Point(selection.Right - size + 1, selection.Bottom - size + 1) }) {
                    Rectangle cr = Rectangle.Intersect(new Rectangle(corner, new Size(size, size)), image);
                    if (cr.IsEmpty) continue;
                    using var texture = new TextureBrush(dimmed, cr);
                    texture.TranslateTransform(cr.X, cr.Y);
                    g.SetClip(cr);
                    g.FillPath(texture, ring);
                }
                g.Restore(state);
            }
            g.DrawPath(border, rounded);
        }

        private Rectangle SizeLabelRect(Rectangle sel) {
            Size size = TextRenderer.MeasureText($"{sel.Width} × {sel.Height}", cards.Label);
            var r = new Rectangle(sel.X, sel.Y - size.Height - 8, size.Width + 10, size.Height + 4);
            if (r.Y < ScreenAreaFor(sel).Top) r.Y = sel.Y + 4;
            return r;
        }

        private void DrawSizeLabel(Graphics g) {
            Rectangle r = SizeLabelRect(selection);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var back = new SolidBrush(Color.FromArgb(210, 20, 20, 20));
            using GraphicsPath path = Ui.RoundedRect(r, Math.Min((int)Math.Round(5 * scale), r.Height / 2));
            g.FillPath(back, path);
            TextRenderer.DrawText(g, $"{selection.Width} × {selection.Height}", cards.Label, r, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        private bool ShowMagnifier => tool == Tool.Picker && phase == Phase.Editing || phase == Phase.Selecting;

        private Rectangle MagnifierRect(Point p) {
            int size = MagnifierSource * MagnifierZoom;
            var r = new Rectangle(p.X + 20, p.Y + 20, size, size + MagnifierLabelHeight);
            Rectangle area = ScreenAreaFor(new Rectangle(p, new Size(1, 1)));
            if (r.Right > area.Right) r.X = p.X - 20 - r.Width;
            if (r.Bottom > area.Bottom) r.Y = p.Y - 20 - r.Height;
            r.Inflate(2, 2);
            return r;
        }

        private int MagnifierRadius => (int)Math.Round(8 * scale);

        /// <summary>Pie de la lupa, con el código del color.</summary>
        private int MagnifierLabelHeight => TextRenderer.MeasureText("0", cards.Label).Height + S(8);

        private void DrawMagnifier(Graphics g) {
            if (!ClientRectangle.Contains(mouse)) return;
            Rectangle outer = MagnifierRect(mouse);
            int size = MagnifierSource * MagnifierZoom;
            int labelHeight = MagnifierLabelHeight;
            var card = new Rectangle(outer.X + 2, outer.Y + 2, size, size + labelHeight);
            var src = new Rectangle(mouse.X - MagnifierSource / 2, mouse.Y - MagnifierSource / 2, MagnifierSource, MagnifierSource);

            int radius = MagnifierRadius;

            // Se compone en un mapa de bits y se pinta con un pincel de textura para que las esquinas salgan suavizadas
            magnifierCard ??= new Bitmap(card.Width, card.Height, PixelFormat.Format32bppPArgb);
            using (Graphics cg = Graphics.FromImage(magnifierCard)) {
                cg.Clear(Color.Black);
                cg.InterpolationMode = InterpolationMode.NearestNeighbor;
                cg.PixelOffsetMode = PixelOffsetMode.Half;
                cg.DrawImage(screenshot, new Rectangle(0, 0, size, size), src, GraphicsUnit.Pixel);
                cg.PixelOffsetMode = PixelOffsetMode.Default;

                var center = new Rectangle(MagnifierSource / 2 * MagnifierZoom, MagnifierSource / 2 * MagnifierZoom,
                    MagnifierZoom, MagnifierZoom);
                cg.DrawRectangle(Pens.White, center);

                TextRenderer.DrawText(cg, Ui.ToHex(PixelAt(mouse)), cards.Label, new Rectangle(0, size, size, labelHeight),
                    Color.White, Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            using var texture = new TextureBrush(magnifierCard);
            texture.TranslateTransform(card.X, card.Y);
            using GraphicsPath path = Ui.RoundedRect(card, radius);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.FillPath(texture, path);
            g.PixelOffsetMode = PixelOffsetMode.Default;

            // Borde fino que contrasta con lo que hay debajo: claro sobre zonas oscuras y oscuro sobre zonas claras
            using GraphicsPath edgePath = Ui.RoundedRect(new Rectangle(card.X, card.Y, card.Width - 1, card.Height - 1), radius);
            using var edge = new Pen(EdgeColorUnder(card), 1f);
            g.DrawPath(edge, edgePath);
        }

        /// <summary>
        /// Color del borde según el brillo medio de lo que se ve bajo la zona: la captura dentro de la selección
        /// y la pantalla oscurecida fuera de ella.
        /// </summary>
        private Color EdgeColorUnder(Rectangle area) {
            // Unos 20 × 20 puntos bastan, sea cual sea el tamaño (se repite con cada movimiento del ratón)
            int stepX = Math.Max(4, area.Width / 20), stepY = Math.Max(4, area.Height / 20);
            double total = 0;
            int count = 0;
            for (int y = area.Top; y < area.Bottom; y += stepY) {
                for (int x = area.Left; x < area.Right; x += stepX) {
                    if (x < 0 || y < 0 || x >= screenshot.Width || y >= screenshot.Height) continue;
                    total += Ui.Luma((selection.Contains(x, y) ? screenshot : dimmed).GetPixel(x, y));
                    count++;
                }
            }
            double luma = count > 0 ? total / count : 0;
            return luma > 90 ? Color.FromArgb(150, 0, 0, 0) : GlassEdge;
        }

        private Color PixelAt(Point p) =>
            p.X >= 0 && p.Y >= 0 && p.X < screenshot.Width && p.Y < screenshot.Height ? screenshot.GetPixel(p.X, p.Y) : Color.Black;

        /// <summary>Fondo de los avisos dentro de la captura: el de las tarjetas, algo translúcido.</summary>
        private static readonly Color CardBack = Color.FromArgb(235, CardStyle.Back);

        /// <param name="swatch">Si se indica, se muestra una muestra de ese color a la izquierda del texto.</param>
        private void ShowStatus(string? message, Color? swatch = null) {
            Invalidate(statusRect);
            status = message;
            statusSwatch = swatch;
            statusTimer.Stop();
            if (message == null) return;
            // Ocupan el mismo sitio: un aviso nuevo sustituye al texto leído
            HideOcrPreview();

            Rectangle area = ScreenAreaFor(selection.IsEmpty ? new Rectangle(mouse, new Size(1, 1)) : selection);
            statusRect = cards.TopCenter(area, cards.MeasureMessage(message, swatch != null));
            Invalidate(statusRect);
            statusTimer.Start();
        }

        private void DrawStatus(Graphics g) => cards.DrawMessage(g, statusRect, status!, statusSwatch, CardBack);

        private void InvalidateShape(Shape s, Rectangle? before = null) {
            Rectangle r = s.Bounds;
            if (before is Rectangle b) r = Rectangle.Union(r, b);
            // Incluye el marco y los tiradores, que sobresalen del contorno
            int margin = HandleSize + S(4) + 2;
            r.Inflate(margin, margin);
            Invalidate(r);
        }

        // ───────────────────────────── Guías ─────────────────────────────

        private static readonly Color GuideColor = Color.FromArgb(255, 60, 170);

        /// <summary>Guías de alineación activadas (su botón de la barra o Ctrl+R); se recuerda entre capturas.</summary>
        private bool showGuides;
        /// <summary>Guías que se ven mientras se arrastra: posiciones X de las verticales e Y de las horizontales.</summary>
        private readonly List<int> guideXs = new(), guideYs = new();
        /// <summary>Líneas a las que se ajusta el arrastre en curso; se calculan una vez por arrastre.</summary>
        private (Shape? exclude, int[] xs, int[] ys)? snapTargets;

        private int SnapDistance => (int)Math.Round(6 * scale);

        /// <summary>Con Alt pulsado se mueve y dibuja libremente, sin ajustarse a las guías.</summary>
        private bool SnapEnabled => showGuides && phase == Phase.Editing && (ModifierKeys & Keys.Alt) == 0;

        private void ToggleGuides() {
            showGuides = !showGuides;
            if (settings.ShowGuides != showGuides) {
                settings.ShowGuides = showGuides;
                settingsChanged = true;
            }
            guidesButton.Image?.Dispose();
            guidesButton.Image = GuidesIcon();
            SetGuides(null, null);
            ShowStatus(showGuides ? "Guías activadas · Alt: mover sin ajustar" : "Guías desactivadas");
        }

        /// <summary>Rectángulo con el que se alinea un elemento: su contorno sin el margen del trazo.</summary>
        private static Rectangle AlignBox(Shape s) => s switch {
            BoxShape box => box.Rect,
            SegmentShape segment => MathUtil.Normalize(segment.Start, segment.End),
            PolylineShape line => MathUtil.BoundingBox(line.Points),
            _ => s.Bounds,
        };

        /// <summary>Inicio, centro y final de un tramo.</summary>
        private static int[] Lines(int start, int size) => new[] { start, start + size / 2, start + size };

        /// <summary>
        /// Bordes y centro de la zona para el elemento que se mueve. El trazo se dibuja centrado sobre el contorno,
        /// así que los bordes se meten hacia dentro medio grosor para que el trazo quede entero dentro de la captura.
        /// </summary>
        private static int[] SelectionLines(int start, int size, Shape? moving) {
            if (moving is null or PixelateShape or TextShape) return Lines(start, size);
            // Con grosor impar el trazo ocupa justo hasta el último píxel de la zona
            int inset = (int)Math.Ceiling((moving.Width - 1) / 2);
            return new[] { start + inset, start + size / 2, start + size - 1 - inset };
        }

        /// <summary>
        /// Bordes y centros de la zona y de los demás elementos: las líneas a las que se ajusta lo que se mueve.
        /// </summary>
        private (int[] xs, int[] ys) SnapTargets(Shape? exclude) {
            if (snapTargets is { } cached && cached.exclude == exclude) return (cached.xs, cached.ys);
            var xs = new List<int>(SelectionLines(selection.X, selection.Width, exclude));
            var ys = new List<int>(SelectionLines(selection.Y, selection.Height, exclude));
            foreach (Shape s in shapes) {
                if (s == exclude) continue;
                Rectangle b = AlignBox(s);
                xs.AddRange(Lines(b.X, b.Width));
                ys.AddRange(Lines(b.Y, b.Height));
            }
            snapTargets = (exclude, xs.ToArray(), ys.ToArray());
            return (snapTargets.Value.xs, snapTargets.Value.ys);
        }

        /// <summary>Desplazamiento que lleva el valor más próximo a una de las líneas, o 0 si ninguna está cerca.</summary>
        private int BestSnap(int[] values, int[] targets) {
            int best = 0, bestDistance = int.MaxValue;
            foreach (int v in values) {
                foreach (int t in targets) {
                    int d = Math.Abs(t - v);
                    if (d < bestDistance) { bestDistance = d; best = t - v; }
                }
            }
            return bestDistance <= SnapDistance ? best : 0;
        }

        private Point SnapPoint(Point p, Shape? exclude) {
            if (!SnapEnabled) return p;
            var (xs, ys) = SnapTargets(exclude);
            return new Point(p.X + BestSnap(new[] { p.X }, xs), p.Y + BestSnap(new[] { p.Y }, ys));
        }

        private int SnapValue(int v, Shape? exclude, bool vertical) {
            if (!SnapEnabled) return v;
            var (xs, ys) = SnapTargets(exclude);
            return v + BestSnap(new[] { v }, vertical ? xs : ys);
        }

        /// <summary>Desplazamiento que alinea un borde o el centro del rectángulo con alguna línea, y muestra las guías.</summary>
        private Point SnapBox(Rectangle box, Shape? exclude) {
            if (!SnapEnabled) {
                SetGuides(null, null);
                return Point.Empty;
            }
            var (xs, ys) = SnapTargets(exclude);
            int dx = BestSnap(Lines(box.X, box.Width), xs);
            int dy = BestSnap(Lines(box.Y, box.Height), ys);
            box.Offset(dx, dy);
            MarkGuides(Lines(box.X, box.Width), Lines(box.Y, box.Height), exclude);
            return new Point(dx, dy);
        }

        /// <summary>Muestra como guía cada valor que coincide exactamente con una línea.</summary>
        private void MarkGuides(IEnumerable<int> x, IEnumerable<int> y, Shape? exclude) {
            if (!SnapEnabled) {
                SetGuides(null, null);
                return;
            }
            var (xs, ys) = SnapTargets(exclude);
            SetGuides(x.Where(xs.Contains), y.Where(ys.Contains));
        }

        private void SetGuides(IEnumerable<int>? xs, IEnumerable<int>? ys) {
            List<int> nx = xs?.Distinct().OrderBy(v => v).ToList() ?? new List<int>();
            List<int> ny = ys?.Distinct().OrderBy(v => v).ToList() ?? new List<int>();
            if (nx.SequenceEqual(guideXs) && ny.SequenceEqual(guideYs)) return;
            InvalidateGuides();
            guideXs.Clear();
            guideXs.AddRange(nx);
            guideYs.Clear();
            guideYs.AddRange(ny);
            InvalidateGuides();
        }

        /// <summary>Al terminar un arrastre: fuera guías y las líneas se vuelven a calcular en el siguiente.</summary>
        private void EndSnapping() {
            SetGuides(null, null);
            snapTargets = null;
        }

        private void InvalidateGuides() {
            foreach (int x in guideXs) Invalidate(new Rectangle(x - 2, selection.Top, 5, selection.Height));
            foreach (int y in guideYs) Invalidate(new Rectangle(selection.Left, y - 2, selection.Width, 5));
        }

        /// <summary>Líneas de color de lado a lado de la zona donde el elemento queda alineado o centrado.</summary>
        private void DrawGuides(Graphics g) {
            if (guideXs.Count == 0 && guideYs.Count == 0) return;
            g.SmoothingMode = SmoothingMode.None;
            using var pen = new Pen(GuideColor, 1);
            foreach (int x in guideXs) {
                int gx = Math.Min(x, selection.Right - 1);
                g.DrawLine(pen, gx, selection.Top, gx, selection.Bottom - 1);
            }
            foreach (int y in guideYs) {
                int gy = Math.Min(y, selection.Bottom - 1);
                g.DrawLine(pen, selection.Left, gy, selection.Right - 1, gy);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }

        // ───────────────────────────── Vista previa del OCR ─────────────────────────────

        private void ShowOcrPreview(string text) {
            HideOcrPreview();
            ocrText = text;
            ocrRect = cards.TopCenter(ScreenAreaFor(selection), cards.MeasureOcr(text));
            Invalidate(ocrRect);
        }

        private void HideOcrPreview() {
            if (ocrText == null) return;
            ocrText = null;
            Invalidate(ocrRect);
        }

        private void DrawOcrPreview(Graphics g) => cards.DrawOcr(g, ocrRect, ocrText!, "Esc para ocultar", CardBack);

        // ───────────────────────────── Ratón ─────────────────────────────

        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if (customizing) { CustomizeMouseDown(e); return; }

            if (textEditor != null) {
                // Los tiradores de la caja cambian su ancho sin dejar de escribir; cualquier otro clic termina el texto
                Edge textHandle = e.Button == MouseButtons.Left ? ShapeHandleAt(e.Location) : Edge.None;
                if (textHandle != Edge.None) StartShapeResize(textHandle, e.Location);
                else CommitText();
                return;
            }

            if (phase == Phase.Selecting) {
                // Con el botón derecho la zona se pasa directamente al lector de texto;
                // un clic derecho sin arrastrar explica cómo hacerlo (al soltarlo)
                // Mientras se lee el texto de un arrastre con el botón derecho no se empieza otra zona
                if (!ocrRunning && selectStart == null && e.Button is MouseButtons.Left or MouseButtons.Right) {
                    selectStart = e.Location;
                    selectButton = e.Button;
                    UpdateHint();
                }
                return;
            }

            HideOcrPreview();
            if (e.Button != MouseButtons.Left) return;
            snapTargets = null;

            // Botón de mover: se arrastra la zona entera
            if (OnMoveHandle(e.Location)) {
                movingSelection = true;
                StartSelectionDrag(e.Location);
                return;
            }

            // Tiradores del elemento seleccionado: se redimensiona ese elemento
            Edge handle = ShapeHandleAt(e.Location);
            if (handle != Edge.None) {
                StartShapeResize(handle, e.Location);
                return;
            }

            // Bordes y tiradores de la zona: se redimensiona la captura
            Edge edge = EdgeAt(e.Location);
            if (edge != Edge.None) {
                resizing = edge;
                StartSelectionDrag(e.Location);
                return;
            }

            if (tool == Tool.Picker) {
                PickColor(e.Location);
                return;
            }

            // Solo el elemento seleccionado se arrastra, también desde dentro; en el resto se dibuja encima
            if (selected != null && selected.CanGrab(e.Location)) {
                StartMoving(e.Location);
                return;
            }
            Deselect();

            // Solo se añaden elementos dentro de la zona elegida
            if (!selection.Contains(e.Location)) return;

            // El ajuste a las guías solo se aplica al mover el elemento ya dibujado, no al dibujarlo
            Point start = e.Location;
            switch (tool) {
                case Tool.Arrow:
                    drawing = new ArrowShape { Start = start, End = start, Stroke = strokeColor, Width = strokeWidth };
                    break;

                case Tool.PathArrow:
                    drawing = new PathArrowShape(e.Location) { Stroke = strokeColor, Width = strokeWidth, Rounded = pathRounded };
                    break;

                case Tool.Line:
                    drawing = new LineShape { Start = start, End = start, Stroke = strokeColor, Width = strokeWidth };
                    break;

                case Tool.Highlighter:
                    drawing = new HighlighterShape(screenshot, start) { Stroke = HighlighterColor, Width = strokeWidth };
                    break;

                case Tool.Pixelate:
                    drawing = new PixelateShape(mosaic ??= PixelateShape.CreateMosaic(screenshot)) { Start = start, End = start };
                    break;

                case Tool.Rectangle:
                    drawing = new RectangleShape { Start = start, End = start, Fill = fillColor, Width = strokeWidth };
                    drawing.Stroke = StrokeFor(drawing);
                    break;

                case Tool.Ellipse:
                    drawing = new EllipseShape { Start = start, End = start, Fill = fillColor, Width = strokeWidth };
                    drawing.Stroke = StrokeFor(drawing);
                    break;

                case Tool.Text:
                    BeginText(new TextShape {
                        Location = e.Location, Stroke = strokeColor, Fill = fillColor,
                        Width = strokeWidth, FontFamily = textFont, FontSize = textSize,
                    }, isExisting: false);
                    break;
            }
        }

        /// <summary>
        /// Doble clic sobre un elemento: lo selecciona y, si se mantiene pulsado, se arrastra.
        /// Doble clic sobre un texto ya seleccionado: se edita.
        /// </summary>
        protected override void OnMouseWheel(MouseEventArgs e) {
            base.OnMouseWheel(e);
            if (customizing) return;
            WheelStyle(e);
        }

        /// <summary>
        /// Ctrl+rueda: tamaño del texto (con la herramienta Texto o un texto seleccionado o en edición)
        /// o grosor de líneas y bordes, saltando por los mismos valores que los desplegables.
        /// </summary>
        private void WheelStyle(MouseEventArgs e) {
            if (phase != Phase.Editing || (ModifierKeys & Keys.Control) == 0) return;
            if (e is HandledMouseEventArgs handled) handled.Handled = true;

            // Los paneles táctiles mandan giros pequeños: se acumulan hasta una muesca
            wheelDelta += e.Delta;
            int steps = wheelDelta / SystemInformation.MouseWheelScrollDelta;
            if (steps == 0) return;
            wheelDelta -= steps * SystemInformation.MouseWheelScrollDelta;

            // Una racha de giros sobre el mismo elemento se deshace de una vez
            bool coalesce = selected != null && selected == wheelShape && undoStack.Count == wheelUndoDepth;
            int depth = undoStack.Count;

            TextShape? text = editingText ?? selected as TextShape;
            if (text != null || (tool == Tool.Text && selected == null)) {
                float size = StepValue(TextSizes, text?.FontSize ?? textSize, steps);
                SetTextSize(size);
                ShowStatus($"Tamaño del texto: {size} px");
            } else {
                strokeWidth = StepValue(Widths, selected?.Width ?? strokeWidth, steps);
                DrawingStyleChanged(s => s.Width = strokeWidth);
                ShowStatus($"Grosor: {strokeWidth} px");
            }

            if (coalesce && undoStack.Count > depth) undoStack.Pop();
            wheelShape = selected;
            wheelUndoDepth = undoStack.Count;
        }

        /// <summary>El valor de la lista que queda <paramref name="steps"/> posiciones por encima o por debajo.</summary>
        private static float StepValue(float[] values, float current, int steps) {
            int i = steps > 0
                ? Array.FindLastIndex(values, v => v <= current)
                : Array.FindIndex(values, v => v >= current);
            if (i < 0) i = steps > 0 ? -1 : values.Length;
            float next = values[Math.Max(0, Math.Min(values.Length - 1, i + steps))];
            // Fuera de la lista (p. ej. un tamaño elegido con "Otra fuente…") nunca se mueve al revés
            return steps > 0 ? Math.Max(next, current) : Math.Min(next, current);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e) {
            base.OnMouseDoubleClick(e);
            if (customizing) return;
            if (phase != Phase.Editing || textEditor != null || e.Button != MouseButtons.Left) return;
            if (tool == Tool.Picker || resizing != Edge.None || movingSelection || shapeResize != Edge.None) return;

            Shape? hit = HitTest(e.Location) ?? BoxAround(e.Location);
            if (hit == null) return;

            // El segundo clic ya empezó a dibujar una figura: se descarta
            if (drawing != null) {
                Rectangle b = drawing.Bounds;
                drawing = null;
                b.Inflate(4, 4);
                Invalidate(b);
            }

            if (hit == selected && hit is TextShape text) {
                // El segundo clic empezó a arrastrarlo
                if (moving) {
                    moving = false;
                    if (!movedSinceDown) undoStack.Pop();
                }
                Deselect();
                BeginText(text, isExisting: true);
                return;
            }

            if (hit != selected) {
                Deselect();
                selected = hit;
                SelectedChanged();
                InvalidateShape(hit);
            }
            if (!moving) StartMoving(e.Location);
        }

        private void StartMoving(Point p) {
            PushUndo();
            moving = true;
            movedSinceDown = false;
            moveStart = p;
            moveApplied = Point.Empty;
        }

        /// <summary>
        /// Arrastra el elemento seleccionado. Con las guías activadas, sus bordes o su centro se ajustan a los de la zona
        /// y los demás elementos cuando pasan cerca.
        /// </summary>
        private void MoveSelected(Point p) {
            if (selected == null) return;
            int tx = p.X - moveStart.X, ty = p.Y - moveStart.Y;
            // Con ajuste, un temblor al hacer clic no debe hacer saltar el elemento a una guía
            if (SnapEnabled && !movedSinceDown && Math.Abs(tx) < 3 && Math.Abs(ty) < 3) return;

            Rectangle box = AlignBox(selected);
            box.Offset(tx - moveApplied.X, ty - moveApplied.Y);
            Point snap = SnapBox(box, selected);
            tx += snap.X;
            ty += snap.Y;

            int dx = tx - moveApplied.X, dy = ty - moveApplied.Y;
            if (dx == 0 && dy == 0) return;
            Rectangle before = selected.Bounds;
            selected.Offset(dx, dy);
            moveApplied = new Point(tx, ty);
            movedSinceDown = true;
            InvalidateShape(selected, before);
            UpdateShapeBar();
        }

        private void Deselect() {
            if (selected == null) return;
            InvalidateShape(selected);
            selected = null;
            SelectedChanged();
        }

        /// <summary>Empieza a mover o redimensionar la zona: la barra se esconde hasta soltar.</summary>
        private void StartSelectionDrag(Point p) {
            resizeOrigin = selection;
            resizeStart = p;
            ToolbarsVisible = false;
            InvalidateSelectionChange(selection, selection);
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if (customizing) { CustomizeMouseMove(e); return; }

            if (ShowMagnifier) {
                Invalidate(MagnifierRect(mouse));
                Invalidate(MagnifierRect(e.Location));
            }
            mouse = e.Location;

            if (phase == Phase.Selecting) {
                UpdateHint();
                if (selectStart is Point start) {
                    Rectangle old = selection;
                    selection = Rectangle.Intersect(MathUtil.Normalize(start, e.Location), ClientRectangle);
                    InvalidateSelectionChange(old, selection);
                }
                return;
            }

            if (movingSelection) {
                Rectangle old = selection;
                selection = Moved(resizeOrigin, e.X - resizeStart.X, e.Y - resizeStart.Y);
                if (selection != old) InvalidateSelectionChange(old, selection);
                return;
            }

            if (resizing != Edge.None) {
                Rectangle old = selection;
                selection = Resized(resizeOrigin, resizing, e.X - resizeStart.X, e.Y - resizeStart.Y);
                if (selection != old) InvalidateSelectionChange(old, selection);
                return;
            }

            if (shapeResize != Edge.None) {
                ResizeShape(e.Location);
                return;
            }

            if (drawing != null) {
                Rectangle before = drawing.Bounds;
                bool shift = (ModifierKeys & Keys.Shift) != 0;
                // Lo que se dibuja no sale de la zona elegida
                Point p = ClampToSelection(e.Location);
                switch (drawing) {
                    case BoxShape box:
                        box.End = shift ? ConstrainSquareInside(box.Start, p) : p;
                        break;
                    case SegmentShape segment:
                        segment.End = shift ? ConstrainAxis(segment.Start, p) : p;
                        break;
                    case PathArrowShape path:
                        path.AddPoint(p, axisOnly: shift);
                        break;
                    case HighlighterShape highlight:
                        // A mano alzada; con Mayús, recto en horizontal o vertical
                        highlight.AddPoint(p, shift ? ConstrainAxis(highlight.Start, p) : null);
                        break;
                }
                InvalidateShape(drawing, before);
            } else if (moving && selected != null) {
                MoveSelected(e.Location);
            } else if (textEditor == null) {
                bool overMove = OnMoveHandle(e.Location);
                if (overMove != moveHover) {
                    moveHover = overMove;
                    Invalidate(MoveHandleBounds);
                }
                Edge handle = ShapeHandleAt(e.Location);
                Edge edge = EdgeAt(e.Location);
                Cursor = overMove ? Cursors.SizeAll
                    : handle != Edge.None ? ShapeHandleCursor(handle)
                    : edge != Edge.None ? EdgeCursor(edge)
                    : tool != Tool.Picker && selected != null && selected.CanGrab(e.Location) ? Cursors.SizeAll
                    : ToolCursor;
            } else {
                Edge handle = ShapeHandleAt(e.Location);
                Cursor = handle != Edge.None ? ShapeHandleCursor(handle) : ToolCursor;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if (customizing) { CustomizeMouseUp(e); return; }

            if (phase == Phase.Selecting) {
                if (selectStart == null || e.Button != selectButton) return;
                selectStart = null;
                if (selectButton == MouseButtons.Right) {
                    if (selection.Width < 4 || selection.Height < 4) {
                        // Un clic derecho sin arrastrar no basta para leer el texto: se explica cómo hacerlo
                        Rectangle old = selection;
                        selection = Rectangle.Empty;
                        InvalidateSelectionChange(old, selection);
                        ShowStatus("Arrastra con el clic derecho para elegir la zona cuyo texto quieres leer");
                        UpdateHint();
                        return;
                    }
                    RecognizeAndClose();
                    return;
                }
                if (selection.Width < 4 || selection.Height < 4) {
                    // Un clic sin arrastrar selecciona el monitor entero
                    Rectangle monitor = System.Windows.Forms.Screen.FromPoint(PointToScreen(e.Location)).Bounds;
                    monitor.Offset(-virtualBounds.X, -virtualBounds.Y);
                    selection = Rectangle.Intersect(monitor, ClientRectangle);
                }
                EnterEditing();
                return;
            }

            EndSnapping();

            if (shapeResize != Edge.None) {
                EndShapeResize();
                UpdateShapeBar();
                return;
            }

            if (resizing != Edge.None || movingSelection) {
                resizing = Edge.None;
                movingSelection = false;
                // Quita la etiqueta de tamaño y vuelve a colocar la barra y el botón de mover junto a la nueva zona
                InvalidateSelectionChange(selection, selection);
                PositionToolbar();
                ToolbarsVisible = true;
                PlaceMoveHandle();
                return;
            }

            if (drawing != null) {
                Rectangle b = drawing.Bounds;
                drawing.Finish();
                if (!drawing.TooSmall) {
                    PushUndo();
                    shapes.Add(drawing);
                    // Queda seleccionado para moverlo o ajustarlo sin tener que hacer doble clic
                    selected = drawing;
                    UpdateTextControls();
                }
                drawing = null;
                b.Inflate(HandleSize + 2, HandleSize + 2);
                Invalidate(b);
            }

            if (moving) {
                moving = false;
                if (!movedSinceDown) undoStack.Pop();
            }
            // Lo recién dibujado o lo que se acaba de soltar
            UpdateShapeBar();
        }

        private void EnterEditing() {
            phase = Phase.Editing;
            UpdateHint();
            Cursor = ToolCursor;
            UpdateTextControls();
            PositionToolbar();
            ToolbarsVisible = true;
            PlaceMoveHandle();
            Invalidate();
        }

        private void InvalidateSelectionChange(Rectangle oldSel, Rectangle newSel) {
            Rectangle r = Rectangle.Union(Decorated(oldSel), Decorated(newSel));
            Invalidate(r);

            Rectangle Decorated(Rectangle sel) {
                if (sel.IsEmpty) return sel;
                Rectangle d = Rectangle.Union(sel, SizeLabelRect(sel));
                if (phase == Phase.Editing) d = Rectangle.Union(d, MoveHandleRect(sel, moveCorner, moveInside));
                // Incluye los tiradores, que sobresalen de la zona
                int margin = HandleSize + 2;
                d.Inflate(margin, margin);
                return d;
            }
        }

        // ───────────────────────────── Mover la zona ─────────────────────────────

        private int MoveButtonSize => (int)Math.Round(22 * scale);

        /// <summary>Botón de mover junto a una esquina de la zona: en diagonal por fuera o, si no cabe, por dentro.</summary>
        private Rectangle MoveHandleRect(Rectangle sel, int corner, bool inside) {
            int d = MoveButtonSize, gap = (int)Math.Round(8 * scale);
            bool left = corner is 0 or 2, top = corner is 0 or 1;
            int x = inside ? (left ? sel.X + gap : sel.Right - gap - d) : (left ? sel.X - gap - d : sel.Right + gap);
            int y = inside ? (top ? sel.Y + gap : sel.Bottom - gap - d) : (top ? sel.Y - gap - d : sel.Bottom + gap);
            return new Rectangle(x, y, d, d);
        }

        private Rectangle MoveHandleBounds {
            get {
                Rectangle r = MoveHandleRect(selection, moveCorner, moveInside);
                r.Inflate(2, 2);
                return r;
            }
        }

        /// <summary>
        /// Elige la esquina más visible para el botón de mover: la primera (arriba a la izquierda, arriba a la derecha,
        /// abajo a la izquierda, abajo a la derecha) donde quepa en la pantalla sin tapar la barra de herramientas.
        /// Si por fuera no cabe en ninguna (la zona ocupa casi toda la pantalla), va por dentro.
        /// </summary>
        private void PlaceMoveHandle() {
            Invalidate(MoveHandleBounds);
            Rectangle area = ScreenAreaFor(selection);
            Rectangle bar = Rectangle.Union(toolbar.Bounds, guidesBar.Bounds);
            bar.Inflate(4, 4);
            (moveCorner, moveInside) = (0, true);
            bool found = false;
            foreach (bool inside in new[] { false, true }) {
                for (int corner = 0; corner < 4 && !found; corner++) {
                    Rectangle r = MoveHandleRect(selection, corner, inside);
                    if (!area.Contains(r) || r.IntersectsWith(bar)) continue;
                    (moveCorner, moveInside) = (corner, inside);
                    found = true;
                }
                if (found) break;
            }
            moveHover = false;
            Invalidate(MoveHandleBounds);
        }

        private bool ShowMoveHandle => phase == Phase.Editing && resizing == Edge.None;

        private bool OnMoveHandle(Point p) {
            if (!ShowMoveHandle || movingSelection) return false;
            Rectangle r = MoveHandleRect(selection, moveCorner, moveInside);
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, reach = r.Width / 2f + 2;
            return (p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy) <= reach * reach;
        }

        /// <summary>Círculo con el mismo cristal oscuro que la barra de herramientas y el icono de mover.</summary>
        private void DrawMoveHandle(Graphics g) {
            if (!ShowMoveHandle) return;
            Icons.DrawMoveButton(g, MoveHandleRect(selection, moveCorner, moveInside), scale,
                highlight: movingSelection ? 70 : moveHover ? 40 : 0, GlassEdge);
        }

        /// <summary>La zona desplazada sin cambiar de tamaño y sin salirse de la pantalla.</summary>
        private Rectangle Moved(Rectangle r, int dx, int dy) {
            Rectangle bounds = ClientRectangle;
            int x = MathUtil.Clamp(r.X + dx, bounds.Left, bounds.Right - r.Width);
            int y = MathUtil.Clamp(r.Y + dy, bounds.Top, bounds.Bottom - r.Height);
            return new Rectangle(x, y, r.Width, r.Height);
        }

        // ───────────────────────────── Redimensionar la zona ─────────────────────────────

        private int HandleSize => (int)Math.Round(8 * scale);

        /// <summary>Distancia al borde de la zona dentro de la que se puede arrastrar para redimensionarla.</summary>
        private int EdgeTolerance => (int)Math.Round(5 * scale);

        /// <summary>Los 8 tiradores de un rectángulo (esquinas y centros de los lados) y los lados que mueve cada uno.</summary>
        private static IEnumerable<(Point point, Edge edge)> HandlePoints(Rectangle r) {
            int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            int right = r.Right - 1, bottom = r.Bottom - 1;
            yield return (new Point(r.X, r.Y), Edge.Left | Edge.Top);
            yield return (new Point(cx, r.Y), Edge.Top);
            yield return (new Point(right, r.Y), Edge.Right | Edge.Top);
            yield return (new Point(right, cy), Edge.Right);
            yield return (new Point(right, bottom), Edge.Right | Edge.Bottom);
            yield return (new Point(cx, bottom), Edge.Bottom);
            yield return (new Point(r.X, bottom), Edge.Left | Edge.Bottom);
            yield return (new Point(r.X, cy), Edge.Left);
        }

        /// <summary>
        /// Tiradores de la zona: escuadras en las esquinas (siguiendo su curva), finas y blancas sobre una sombra suave
        /// para que se vean también sobre fondos claros. Se acortan en zonas pequeñas. Los lados se arrastran desde el borde.
        /// </summary>
        private void DrawSelectionHandles(Graphics g) {
            var r = new RectangleF(selection.X + 0.5f, selection.Y + 0.5f, selection.Width - 1, selection.Height - 1);
            float length = Math.Min(16 * scale, Math.Min(r.Width, r.Height) / 4);
            float radius = Math.Min(SelectionRadius, length / 2), d = radius * 2;

            using var path = new GraphicsPath();
            void Corner(float x, float y, int sx, int sy, float startAngle) {
                // Del lado vertical al horizontal, pasando por el arco de la esquina
                path.StartFigure();
                path.AddLine(x, y + sy * length, x, y + sy * radius);
                if (radius > 0) path.AddArc(sx > 0 ? x : x - d, sy > 0 ? y : y - d, d, d, startAngle, sx * sy > 0 ? 90 : -90);
                path.AddLine(x + sx * radius, y, x + sx * length, y);
            }
            Corner(r.Left, r.Top, 1, 1, 180);
            Corner(r.Right, r.Top, -1, 1, 0);
            Corner(r.Right, r.Bottom, -1, -1, 0);
            Corner(r.Left, r.Bottom, 1, -1, 180);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            float width = 3 * scale;
            using var shadow = new Pen(Color.FromArgb(65, 0, 0, 0), width + 2) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var bar = new Pen(Color.FromArgb(235, 255, 255, 255), width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawPath(shadow, path);
            g.DrawPath(bar, path);
        }

        // ───────────────────────────── Tiradores del elemento seleccionado ─────────────────────────────

        /// <summary>
        /// Marco del elemento seleccionado, si lo lleva: en rectángulos, elipses y pixelados, un poco por fuera
        /// del trazo para no taparlo; en textos, justo alrededor de la caja.
        /// </summary>
        private Rectangle? SelectedFrame(Shape? shape) {
            switch (shape) {
                case BoxShape box:
                    float stroke = box is PixelateShape ? 0 : box.Width;
                    int gap = (int)Math.Ceiling(stroke / 2) + S(2);
                    return Rectangle.Inflate(box.Rect, gap, gap);
                case TextShape text:
                    return Rectangle.Inflate(text.Bounds, S(2), S(2));
                default:
                    return null;
            }
        }

        /// <summary>
        /// Tiradores del marco y los lados que mueven: las esquinas en las figuras; en los textos, el centro de los
        /// lados izquierdo y derecho, porque solo se cambia el ancho de la caja (las líneas se reparten solas).
        /// </summary>
        private static IEnumerable<(Point point, Edge edge)> FrameHandles(Shape shape, Rectangle frame) =>
            HandlePoints(frame).Where(h => shape is TextShape ? h.edge is Edge.Left or Edge.Right : IsCorner(h.edge));

        /// <summary>
        /// Tiradores que no se ven, en el centro de cada lado de las figuras: redimensionan solo ese lado. Los textos
        /// no llevan, porque sus tiradores ya están en el centro de los lados.
        /// </summary>
        private static IEnumerable<(Point point, Edge edge)> SideHandles(Shape shape, Rectangle frame) =>
            shape is TextShape ? Enumerable.Empty<(Point, Edge)>() : HandlePoints(frame).Where(h => !IsCorner(h.edge));

        /// <summary>Sobre el tirador invisible de un lado: tan ancho como un tirador y más largo a lo largo del lado.</summary>
        private bool OnSideHandle(Point p, Point handle, Edge edge) =>
            edge is Edge.Left or Edge.Right ? Near(p, handle, HandleReach, S(12)) : Near(p, handle, S(12), HandleReach);

        private static bool IsCorner(Edge edge) => edge is (Edge.Left | Edge.Top) or (Edge.Right | Edge.Top) or (Edge.Right | Edge.Bottom) or (Edge.Left | Edge.Bottom);

        /// <summary>
        /// Línea discontinua blanca de 1 px con las esquinas curvas, como la zona, que avanza despacio
        /// (<see cref="FrameDashOffset"/>). Debajo, el mismo patrón más ancho y casi transparente hace de sombra
        /// suave: la separa de fondos claros sin dibujar un segundo borde.
        /// </summary>
        private void DrawSelectedFrame(Graphics g, Rectangle frame) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Medio píxel hacia dentro: la línea de 1 px cae justo sobre los píxeles y no se emborrona
            var r = new RectangleF(frame.X + 0.5f, frame.Y + 0.5f, frame.Width - 1, frame.Height - 1);
            using GraphicsPath path = Ui.RoundedRect(r, S(4));
            foreach ((float width, int alpha) in new[] { (4f, 28), (2.5f, 60) }) {
                using Pen shadow = FrameDashPen(Color.FromArgb(alpha, 0, 0, 0), width);
                g.DrawPath(shadow, path);
            }
            using Pen line = FrameDashPen(Color.White, 1);
            g.DrawPath(line, path);
        }

        /// <summary>Lápiz del patrón del marco; GDI+ mide el patrón y su desplazamiento en múltiplos del grosor.</summary>
        private Pen FrameDashPen(Color color, float width) => new(color, width) {
            DashPattern = new[] { FrameDash / width, FrameGap / width },
            DashOffset = FrameDashOffset / width,
        };

        private float FrameDash => S(4);
        private float FrameGap => S(3);

        // La línea del marco avanza despacio mientras hay algo seleccionado; solo se repinta el marco
        private const float FrameDashSpeed = 8;   // píxeles por segundo, al 100 %
        // Unos 15 pasos por segundo: a esta velocidad cada uno avanza medio píxel y se sigue viendo fluido
        private readonly System.Windows.Forms.Timer frameDashTimer = new() { Interval = 66 };
        private readonly System.Diagnostics.Stopwatch frameDashClock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>Desplazamiento del patrón ahora mismo; negativo para que avance en el sentido de las agujas del reloj.</summary>
        private float FrameDashOffset =>
            -(float)(frameDashClock.Elapsed.TotalSeconds * FrameDashSpeed * scale % (FrameDash + FrameGap));

        /// <summary>
        /// En cada paso se repintan solo las cuatro franjas del marco, una a una: juntas, Windows pediría repintar
        /// todo el rectángulo que abarcan (la figura entera). Sin marco que mover, el temporizador se para.
        /// </summary>
        private void AdvanceFrameDash() {
            if (SelectedFrame(HandleTarget) is not Rectangle frame) {
                frameDashTimer.Stop();
                return;
            }
            int band = 3;   // la sombra más ancha sobresale 2 px de la línea
            Rectangle o = Rectangle.Inflate(frame, band, band);
            foreach (Rectangle strip in new[] {
                new Rectangle(o.X, o.Y, o.Width, 2 * band), new Rectangle(o.X, o.Bottom - 2 * band, o.Width, 2 * band),
                new Rectangle(o.X, o.Y + 2 * band, 2 * band, o.Height - 4 * band), new Rectangle(o.Right - 2 * band, o.Y + 2 * band, 2 * band, o.Height - 4 * band),
            }) {
                Invalidate(strip);
                Update();
            }
        }

        /// <summary>Tiradores: cuadraditos blancos con el canto redondeado y una sombra suave, iguales en todos los elementos.</summary>
        private void DrawHandleSquares(Graphics g, IEnumerable<Point> points) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float size = S(6), radius = 1.5f * scale;
            using var fill = new SolidBrush(Color.White);
            using var shadow = new SolidBrush(Color.FromArgb(45, 0, 0, 0));
            foreach (Point c in points) {
                var square = new RectangleF(c.X - size / 2, c.Y - size / 2, size, size);
                // Dos capas cada vez más anchas: la sombra se difumina hacia fuera
                for (int i = 2; i >= 1; i--) {
                    using GraphicsPath halo = Ui.RoundedRect(RectangleF.Inflate(square, i, i), radius + i);
                    g.FillPath(shadow, halo);
                }
                using GraphicsPath body = Ui.RoundedRect(square, radius);
                g.FillPath(fill, body);
            }
        }

        /// <summary>
        /// Lo que indica que hay algo seleccionado: el marco con sus tiradores en figuras y textos, y los mismos
        /// cuadraditos en los extremos y vértices de flechas y líneas.
        /// </summary>
        private void DrawShapeHandles(Graphics g, Shape? shape) {
            if (shape != null && SelectedFrame(shape) is Rectangle frame) {
                DrawSelectedFrame(g, frame);
                // Hay un marco a la vista: que siga avanzando (se para solo cuando deja de haberlo)
                if (!frameDashTimer.Enabled) frameDashTimer.Start();
                DrawHandleSquares(g, FrameHandles(shape, frame).Select(h => h.point));
            } else if (shape is SegmentShape segment) {
                DrawHandleSquares(g, new[] { segment.Start, segment.End });
            } else if (shape is PathArrowShape path) {
                DrawHandleSquares(g, path.Points);
            }
        }

        private bool OnHandle(Point p, Point handle) => Near(p, handle, HandleReach, HandleReach);

        /// <summary>Distancia al centro de un tirador dentro de la que se agarra.</summary>
        private int HandleReach => HandleSize / 2 + 2;

        private static bool Near(Point p, Point center, int reachX, int reachY) =>
            Math.Abs(p.X - center.X) <= reachX && Math.Abs(p.Y - center.Y) <= reachY;

        /// <summary>
        /// Lados del marco bajo el ratón: los de su tirador, el del tirador invisible del centro de cada lado o, a lo
        /// largo del marco, el de ese lado (en los textos, solo izquierdo y derecho). Por lo demás, sobre el propio
        /// elemento no cuenta, para poder seguir moviéndolo desde ahí. El centro siempre queda libre para moverlo:
        /// en los elementos pequeños los tiradores lo taparían entero.
        /// </summary>
        private Edge FrameEdgeAt(Shape shape, Rectangle frame, Point p) {
            var center = Rectangle.Inflate(frame, -Math.Min(HandleReach, frame.Width / 4), -Math.Min(HandleReach, frame.Height / 4));
            if (center.Contains(p)) return Edge.None;

            foreach ((Point point, Edge edge) in FrameHandles(shape, frame)) {
                if (OnHandle(p, point)) return edge;
            }
            // El centro de cada lado redimensiona aunque caiga sobre el trazo del propio elemento
            foreach ((Point point, Edge edge) in SideHandles(shape, frame)) {
                if (OnSideHandle(p, point, edge)) return edge;
            }
            if (shape.HitTest(p)) return Edge.None;

            int tol = EdgeTolerance;
            if (!Rectangle.Inflate(frame, tol, tol).Contains(p)) return Edge.None;
            int dl = Math.Abs(p.X - frame.Left), dr = Math.Abs(p.X - (frame.Right - 1));
            int dt = Math.Abs(p.Y - frame.Top), db = Math.Abs(p.Y - (frame.Bottom - 1));
            if (Math.Min(dl, dr) <= tol) return dl <= dr ? Edge.Left : Edge.Right;
            if (Math.Min(dt, db) <= tol && shape is not TextShape) return dt <= db ? Edge.Top : Edge.Bottom;
            return Edge.None;
        }

        /// <summary>Lados de la zona bajo el ratón: en los tiradores o a lo largo del borde.</summary>
        private Edge EdgeAt(Point p) {
            if (phase != Phase.Editing || selection.IsEmpty) return Edge.None;

            foreach ((Point point, Edge edge) in HandlePoints(selection)) {
                if (OnHandle(p, point)) return edge;
            }

            int tol = EdgeTolerance;
            Rectangle outer = selection;
            outer.Inflate(tol, tol);
            if (!outer.Contains(p)) return Edge.None;

            Edge result = Edge.None;
            int dl = Math.Abs(p.X - selection.Left), dr = Math.Abs(p.X - (selection.Right - 1));
            int dt = Math.Abs(p.Y - selection.Top), db = Math.Abs(p.Y - (selection.Bottom - 1));
            if (Math.Min(dl, dr) <= tol) result |= dl <= dr ? Edge.Left : Edge.Right;
            if (Math.Min(dt, db) <= tol) result |= dt <= db ? Edge.Top : Edge.Bottom;
            return result;
        }

        // ───────────────────────────── Redimensionar elementos ─────────────────────────────

        /// <summary>Punto clave de la flecha pintada seleccionada bajo el ratón, o -1. La punta tiene preferencia.</summary>
        private int PathHandleAt(Point p) {
            if (selected is not PathArrowShape path) return -1;
            for (int i = path.Points.Length - 1; i >= 0; i--) {
                if (OnHandle(p, path.Points[i])) return i;
            }
            return -1;
        }

        /// <summary>Punto clave que se está arrastrando de la flecha pintada.</summary>
        private int pathHandle = -1;

        /// <summary>Lo que redimensionan los tiradores: el texto que se está escribiendo o, si no, el elemento seleccionado.</summary>
        private Shape? HandleTarget => editingText ?? selected;

        /// <summary>
        /// Tirador del elemento seleccionado bajo el ratón. En figuras y textos, los lados que mueve;
        /// en flechas, Left para el origen y Right para la punta.
        /// </summary>
        private Edge ShapeHandleAt(Point p) {
            if (tool == Tool.Picker) return Edge.None;
            Shape? target = HandleTarget;
            if (target != null && SelectedFrame(target) is Rectangle frame) return FrameEdgeAt(target, frame, p);
            switch (target) {
                case SegmentShape segment:
                    // La punta primero: si los extremos están muy juntos, suele ser la que se quiere mover
                    if (OnHandle(p, segment.End)) return Edge.Right;
                    if (OnHandle(p, segment.Start)) return Edge.Left;
                    break;
                case PathArrowShape:
                    // Cualquier valor sirve para indicar que hay tirador; el punto lo da PathHandleAt
                    if (PathHandleAt(p) >= 0) return Edge.Right;
                    break;
            }
            return Edge.None;
        }

        private Cursor ShapeHandleCursor(Edge edge) => HandleTarget is SegmentShape or PathArrowShape ? Cursors.SizeAll : EdgeCursor(edge);

        private void StartShapeResize(Edge edge, Point p) {
            // El texto que se está escribiendo ya guardó cómo estaba al empezar a escribirlo
            if (editingText == null) PushUndo();
            shapeResize = edge;
            movedSinceDown = false;
            resizeStart = p;
            switch (HandleTarget) {
                case BoxShape box:
                    shapeOrigin = box.Rect;
                    break;
                case TextShape text:
                    shapeOrigin = text.Bounds;
                    break;
                case PathArrowShape path:
                    pathHandle = PathHandleAt(p);
                    path.BeginEdit();
                    break;
            }
        }

        private void ResizeShape(Point p) {
            Shape? target = HandleTarget;
            if (target == null) return;
            Rectangle before = target.Bounds;
            bool shift = (ModifierKeys & Keys.Shift) != 0;

            switch (target) {
                case TextShape text: {
                    // Solo cambia el ancho de la caja; el lado que se mueve se ajusta a las guías
                    int min = (int)Math.Ceiling(text.MinWrapWidth + TextShape.HorizontalPadding);
                    int dx = p.X - resizeStart.X;
                    int left = shapeOrigin.Left, right = shapeOrigin.Right;
                    if (shapeResize == Edge.Left) left = Math.Min(SnapValue(left + dx, text, vertical: true), right - min);
                    else right = Math.Max(SnapValue(right + dx, text, vertical: true), left + min);
                    MarkGuides(new[] { shapeResize == Edge.Left ? left : right }, Array.Empty<int>(), text);
                    text.Location = new Point(left, text.Location.Y);
                    text.WrapWidth = right - left - TextShape.HorizontalPadding;
                    break;
                }
                case BoxShape box: {
                    int dx = p.X - resizeStart.X, dy = p.Y - resizeStart.Y;
                    int left = shapeOrigin.Left, top = shapeOrigin.Top, right = shapeOrigin.Right, bottom = shapeOrigin.Bottom;
                    // Los lados que se mueven se ajustan a las guías
                    var gx = new List<int>();
                    var gy = new List<int>();
                    if (shapeResize.HasFlag(Edge.Left)) gx.Add(left = SnapValue(left + dx, box, vertical: true));
                    if (shapeResize.HasFlag(Edge.Right)) gx.Add(right = SnapValue(right + dx, box, vertical: true));
                    if (shapeResize.HasFlag(Edge.Top)) gy.Add(top = SnapValue(top + dy, box, vertical: false));
                    if (shapeResize.HasFlag(Edge.Bottom)) gy.Add(bottom = SnapValue(bottom + dy, box, vertical: false));
                    MarkGuides(gx, gy, box);
                    // Se puede dar la vuelta pasando un lado por encima del opuesto: Rect se normaliza
                    box.Start = new Point(left, top);
                    box.End = new Point(right, bottom);
                    break;
                }
                case SegmentShape segment: {
                    // El extremo que se arrastra se ajusta a las guías
                    Point q = SnapPoint(p, segment);
                    if (shapeResize == Edge.Right) segment.End = shift ? ConstrainAxis(segment.Start, q) : q;
                    else segment.Start = shift ? ConstrainAxis(segment.End, q) : q;
                    Point moved = shapeResize == Edge.Right ? segment.End : segment.Start;
                    MarkGuides(new[] { moved.X }, new[] { moved.Y }, segment);
                    break;
                }
                case PathArrowShape path when pathHandle >= 0: {
                    Point q = SnapPoint(p, path);
                    path.MoveVertex(pathHandle, q);
                    MarkGuides(new[] { q.X }, new[] { q.Y }, path);
                    break;
                }
            }
            movedSinceDown = true;
            InvalidateShape(target, before);
            UpdateShapeBar();
        }

        private void EndShapeResize() {
            shapeResize = Edge.None;
            if (editingText != null) {
                // Se sigue escribiendo
                textEditor?.Focus();
                ResetCaret();
                return;
            }
            if (selected is PathArrowShape edited) {
                edited.EndEdit();
                pathHandle = -1;
                InvalidateShape(edited);
            }
            if (!movedSinceDown) {
                undoStack.Pop();
                return;
            }
            // Una figura que se ha quedado sin tamaño se deshace, igual que al dibujarla
            if (selected?.TooSmall == true) Undo();
        }

        private static Cursor EdgeCursor(Edge edge) => edge switch {
            Edge.Left or Edge.Right => Cursors.SizeWE,
            Edge.Top or Edge.Bottom => Cursors.SizeNS,
            Edge.Left | Edge.Top or Edge.Right | Edge.Bottom => Cursors.SizeNWSE,
            _ => Cursors.SizeNESW,
        };

        /// <summary>
        /// Flechas: mueven el elemento seleccionado <see cref="NudgeStep"/> px.
        /// Mayús+flechas: mueven el borde derecho (izquierda/derecha) o el inferior (arriba/abajo),
        /// la misma distancia, dejando quietos el izquierdo y el superior.
        /// Una racha de pulsaciones sobre el mismo elemento se deshace de una vez.
        /// </summary>
        private bool NudgeSelected(Keys keyData) {
            if (selected == null || moving || drawing != null || shapeResize != Edge.None) return false;
            Keys key = keyData & Keys.KeyCode, mods = keyData & Keys.Modifiers;
            if (key is not (Keys.Left or Keys.Right or Keys.Up or Keys.Down)) return false;
            if (mods is not (Keys.None or Keys.Shift)) return false;

            bool coalesce = selected == nudgeShape && undoStack.Count == nudgeUndoDepth;
            int depth = undoStack.Count;

            int dx = key == Keys.Left ? -NudgeStep : key == Keys.Right ? NudgeStep : 0;
            int dy = key == Keys.Up ? -NudgeStep : key == Keys.Down ? NudgeStep : 0;
            if (mods == Keys.Shift) {
                ResizeSelected(dx, dy);
            } else {
                PushUndo();
                Rectangle before = selected.Bounds;
                selected.Offset(dx, dy);
                InvalidateShape(selected, before);
            }

            if (coalesce && undoStack.Count > depth) undoStack.Pop();
            nudgeShape = selected;
            nudgeUndoDepth = undoStack.Count;
            UpdateShapeBar();
            return true;
        }

        /// <summary>
        /// Mueve el borde derecho <paramref name="dx"/> px y el inferior <paramref name="dy"/> px del elemento seleccionado.
        /// En flechas y líneas se mueve el extremo que queda más a la derecha o más abajo.
        /// Un texto no tiene bordes propios: derecha y abajo agrandan la letra, izquierda y arriba la encogen,
        /// saltando por los mismos tamaños que el desplegable.
        /// </summary>
        private void ResizeSelected(int dx, int dy) {
            if (selected is TextShape text) {
                float size = StepValue(TextSizes, text.FontSize, dx + dy > 0 ? 1 : -1);
                SetTextSize(size);
                ShowStatus($"Tamaño del texto: {size} px");
                return;
            }

            Point start, end;
            switch (selected) {
                case BoxShape box: {
                    // Rect está normalizado: Start queda arriba a la izquierda y End abajo a la derecha
                    Rectangle r = box.Rect;
                    start = r.Location;
                    end = new Point(Math.Max(r.Right + dx, r.Left + 3), Math.Max(r.Bottom + dy, r.Top + 3));
                    if (end == new Point(r.Right, r.Bottom)) return;
                    break;
                }
                case SegmentShape segment: {
                    (start, end) = (segment.Start, segment.End);
                    // Al encoger, el extremo que se mueve no pasa por delante del otro
                    if (dx != 0) {
                        if (start.X > end.X) start.X = Math.Max(start.X + dx, end.X);
                        else end.X = Math.Max(end.X + dx, start.X);
                    }
                    if (dy != 0) {
                        if (start.Y > end.Y) start.Y = Math.Max(start.Y + dy, end.Y);
                        else end.Y = Math.Max(end.Y + dy, start.Y);
                    }
                    if ((start == segment.Start && end == segment.End) || MathUtil.Distance(start, end) < 5) return;
                    break;
                }
                default:
                    return;
            }

            PushUndo();
            Rectangle before = selected.Bounds;
            // Solo llegan aquí rectángulos, elipses, flechas y líneas: los demás ya han salido arriba
            var twoPoint = (TwoPointShape)selected;
            twoPoint.Start = start;
            twoPoint.End = end;
            InvalidateShape(selected, before);
            Rectangle area = MathUtil.Normalize(start, end);
            ShowStatus($"Tamaño: {area.Width} × {area.Height} px");
        }

        private Rectangle Resized(Rectangle r, Edge edge, int dx, int dy) {
            Rectangle bounds = ClientRectangle;
            int left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom;
            if (edge.HasFlag(Edge.Left)) left = MathUtil.Clamp(left + dx, bounds.Left, right - MinSelection);
            if (edge.HasFlag(Edge.Right)) right = MathUtil.Clamp(right + dx, left + MinSelection, bounds.Right);
            if (edge.HasFlag(Edge.Top)) top = MathUtil.Clamp(top + dy, bounds.Top, bottom - MinSelection);
            if (edge.HasFlag(Edge.Bottom)) bottom = MathUtil.Clamp(bottom + dy, top + MinSelection, bounds.Bottom);
            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        /// <summary>El elemento de más arriba bajo el punto.</summary>
        private Shape? HitTest(Point p) => PaintOrder(shapes).Reverse().FirstOrDefault(s => s.HitTest(p));

        /// <summary>La figura de más arriba que tiene el punto dentro, aunque no lleve relleno.</summary>
        private Shape? BoxAround(Point p) => shapes.OfType<BoxShape>().LastOrDefault(s => s.Contains(p));

        /// <summary>
        /// Orden en que se pintan los elementos: los subrayados primero, debajo de todo (como la tinta sobre el papel,
        /// y para que nunca destapen lo pixelado), y después el resto en el orden en que se dibujaron.
        /// </summary>
        private static IEnumerable<Shape> PaintOrder(IEnumerable<Shape> all) =>
            all.Where(s => s is HighlighterShape).Concat(all.Where(s => s is not HighlighterShape));

        /// <summary>El punto más cercano dentro de la zona elegida.</summary>
        private Point ClampToSelection(Point p) => new(
            Math.Max(selection.Left, Math.Min(p.X, selection.Right - 1)),
            Math.Max(selection.Top, Math.Min(p.Y, selection.Bottom - 1)));

        /// <summary>Cuadrado (o círculo) desde el punto inicial, encogido para no salir de la zona elegida.</summary>
        private Point ConstrainSquareInside(Point start, Point p) {
            int dx = p.X - start.X, dy = p.Y - start.Y;
            int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
            int roomX = dx < 0 ? start.X - selection.Left : selection.Right - 1 - start.X;
            int roomY = dy < 0 ? start.Y - selection.Top : selection.Bottom - 1 - start.Y;
            d = Math.Min(d, Math.Min(roomX, roomY));
            return new Point(start.X + (dx < 0 ? -d : d), start.Y + (dy < 0 ? -d : d));
        }

        private static Point ConstrainAxis(Point start, Point p) =>
            Math.Abs(p.X - start.X) >= Math.Abs(p.Y - start.Y) ? new Point(p.X, start.Y) : new Point(start.X, p.Y);

        // ───────────────────────────── Estilo y deshacer ─────────────────────────────

        private void ApplyStyleToSelected(Action<Shape> apply) {
            // Texto que se está escribiendo: se actualiza en directo y se sigue escribiendo
            if (editingText != null) {
                Rectangle beforeEditing = editingText.Bounds;
                apply(editingText);
                InvalidateShape(editingText, beforeEditing);
                UpdateShapeBar();
                textEditor?.Focus();
                return;
            }
            if (selected == null) return;
            PushUndo();
            Rectangle before = selected.Bounds;
            apply(selected);
            InvalidateShape(selected, before);
            UpdateShapeBar();
        }

        private void PushUndo() => undoStack.Push(shapes.Select(s => s.Clone()).ToList());

        private void Undo() {
            CommitText();
            if (undoStack.Count == 0) return;
            shapes.Clear();
            shapes.AddRange(undoStack.Pop());
            selected = null;
            SelectedChanged();
            Invalidate();
        }

        /// <summary>Distancia a la que aparece la copia de un elemento duplicado.</summary>
        private const int DuplicateOffset = 16;

        /// <summary>
        /// Ctrl+D: copia el elemento seleccionado un poco desplazado (abajo a la derecha, o hacia el otro lado
        /// si se saldría de la zona) y deja seleccionada la copia, lista para moverla.
        /// </summary>
        private void DuplicateSelected() {
            if (selected == null || moving || drawing != null || shapeResize != Edge.None) return;
            PushUndo();
            Shape copy = selected.Clone();
            Rectangle box = AlignBox(selected);
            int dx = box.Right + DuplicateOffset > selection.Right ? -DuplicateOffset : DuplicateOffset;
            int dy = box.Bottom + DuplicateOffset > selection.Bottom ? -DuplicateOffset : DuplicateOffset;
            copy.Offset(dx, dy);
            shapes.Add(copy);
            Deselect();
            selected = copy;
            SelectedChanged();
            InvalidateShape(copy);
        }

        private void DeleteSelected() {
            if (selected == null) return;
            PushUndo();
            shapes.Remove(selected);
            InvalidateShape(selected);
            selected = null;
            SelectedChanged();
        }

        // ───────────────────────────── Texto ─────────────────────────────

        private void BeginText(TextShape shape, bool isExisting) {
            editingText = shape;
            editingExisting = isExisting;
            if (isExisting) {
                PushUndo();
                shapes.Remove(shape);
                InvalidateShape(shape);
            }

            textEditor = new TextBox {
                Multiline = true,
                AcceptsReturn = true,
                Location = new Point(-20000, -20000),
                Size = new Size(10, 10),
                Text = shape.Text,
            };
            textEditor.TextChanged += (_, _) => {
                Rectangle before = shape.Bounds;
                shape.Text = textEditor.Text;
                ResetCaret();
                InvalidateShape(shape, before);
                UpdateShapeBar();
            };
            textEditor.KeyDown += (_, e) => {
                if (e.KeyCode == Keys.Enter && !e.Shift) {
                    e.SuppressKeyPress = true;
                    CommitText();
                } else if (e.KeyCode == Keys.Escape) {
                    e.SuppressKeyPress = true;
                    CancelText();
                }
            };
            // Flechas, Inicio, Fin…: el cursor se mueve sin cambiar el texto
            textEditor.KeyUp += (_, _) => ResetCaret();
            // Mientras se escribe, la rueda le llega al cuadro de texto
            textEditor.MouseWheel += (_, e) => WheelStyle(e);

            Controls.Add(textEditor);
            textEditor.Focus();
            textEditor.SelectionStart = textEditor.Text.Length;
            ResetCaret();
            caretTimer.Start();
            SelectedChanged();
        }

        private void ResetCaret() {
            caretVisible = true;
            caretTimer.Stop();
            caretTimer.Start();
            InvalidateEditingText();
        }

        private void InvalidateEditingText() {
            if (editingText != null) InvalidateShape(editingText);
        }

        /// <summary>Cursor parpadeante del texto que se está escribiendo (su marco lo pinta DrawShapeHandles).</summary>
        private void DrawCaret(Graphics g, TextShape shape, int caretIndex) {
            if (!caretVisible) return;
            var (top, bottom) = shape.Caret(caretIndex);
            using var caret = new Pen(shape.Stroke, Math.Max(2f, shape.FontSize / 14f));
            g.DrawLine(caret, top, bottom);
        }

        private void CommitText() {
            if (textEditor == null || editingText == null) return;
            TextShape shape = editingText;
            string text = textEditor.Text.TrimEnd();
            CloseTextEditor();

            if (text.Length > 0) {
                if (!editingExisting) PushUndo();
                shape.Text = text;
                shapes.Add(shape);
                selected = shape;
                SelectedChanged();
                InvalidateShape(shape);
            }
        }

        private void CancelText() {
            if (textEditor == null) return;
            CloseTextEditor();
            if (editingExisting) Undo();
        }

        private void CloseTextEditor() {
            if (textEditor == null) return;
            caretTimer.Stop();
            InvalidateEditingText();
            editingText = null;
            Controls.Remove(textEditor);
            textEditor.Dispose();
            textEditor = null;
            ActiveControl = null;
            Focus();
            SelectedChanged();
        }

        // ───────────────────────────── Acciones ─────────────────────────────

        private void PickColor(Point p) {
            Color c = CopyColor(p, out string message);
            ShowStatus(message, c);
        }

        /// <summary>Copia el código del píxel y devuelve su color y el aviso que lo cuenta.</summary>
        private Color CopyColor(Point p, out string message) {
            Color c = PixelAt(p);
            string hex = Ui.ToHex(c);
            Clipboard.SetText(hex);
            message = $"Color {hex} (RGB {c.R}, {c.G}, {c.B}) copiado al portapapeles";
            return c;
        }

        private Bitmap RenderSelection(bool withShapes) {
            var bmp = new Bitmap(selection.Width, selection.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.DrawImage(screenshot, new Rectangle(0, 0, selection.Width, selection.Height), selection, GraphicsUnit.Pixel);
            if (withShapes) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.TranslateTransform(-selection.X, -selection.Y);
                foreach (Shape s in PaintOrder(shapes)) s.Draw(g);
            }
            return bmp;
        }

        /// <summary>La imagen que se copia o guarda: con las anotaciones y, si se han configurado, esquinas redondeadas y borde.</summary>
        private Bitmap RenderOutput() {
            Bitmap image = RenderSelection(withShapes: true);
            int w = image.Width, h = image.Height;
            float radius = settings.RoundCorners ? Math.Min(settings.CornerRadius, Math.Min(w, h) / 2f) : 0;
            float border = settings.AddBorder ? Math.Min(settings.BorderWidth, Math.Min(w, h) / 2f) : 0;
            if (radius <= 0 && border <= 0) return image;

            var result = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (image)
            using (var g = Graphics.FromImage(result))
            using (var texture = new TextureBrush(image)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                // Con medio píxel de desplazamiento el contorno coincide con los bordes de la imagen
                g.PixelOffsetMode = PixelOffsetMode.Half;
                using (GraphicsPath shape = Ui.RoundedRect(new RectangleF(0, 0, w, h), radius)) {
                    g.FillPath(texture, shape);
                }
                if (border > 0) {
                    // Por dentro de la imagen, siguiendo la curva de las esquinas
                    float inset = border / 2;
                    using GraphicsPath line = Ui.RoundedRect(new RectangleF(inset, inset, w - border, h - border), Math.Max(0, radius - inset));
                    using var pen = new Pen(settings.BorderColorValue, border);
                    g.DrawPath(pen, line);
                }
            }
            return result;
        }

        /// <summary>Formatos sin transparencia (JPEG, BMP y la imagen normal del portapapeles): las esquinas, en blanco.</summary>
        private static Bitmap Flatten(Bitmap image) {
            var bmp = new Bitmap(image.Width, image.Height, PixelFormat.Format24bppRgb);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.DrawImage(image, new Rectangle(0, 0, image.Width, image.Height));
            return bmp;
        }

        private bool HasTransparentCorners => settings.RoundCorners && settings.CornerRadius > 0;

        private void CopyAndClose() {
            if (phase != Phase.Editing) return;
            CommitText();
            using Bitmap bmp = RenderOutput();
            if (HasTransparentCorners) {
                // PNG para las aplicaciones que respetan la transparencia y una copia con fondo blanco para el resto
                using var png = new MemoryStream();
                bmp.Save(png, ImageFormat.Png);
                using Bitmap flat = Flatten(bmp);
                var data = new DataObject();
                data.SetData("PNG", false, png);
                data.SetImage(flat);
                Clipboard.SetDataObject(data, copy: true);
            } else {
                Clipboard.SetImage(bmp);
            }
            Close();
        }

        private void SaveAndClose() {
            if (phase != Phase.Editing) return;
            CommitText();
            using var dialog = new SaveFileDialog {
                Title = "Guardar captura",
                Filter = "PNG (*.png)|*.png|JPEG (*.jpg)|*.jpg|BMP (*.bmp)|*.bmp",
                FileName = $"Captura_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                AddExtension = true,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            ImageFormat format = Path.GetExtension(dialog.FileName).ToLowerInvariant() switch {
                ".jpg" or ".jpeg" => ImageFormat.Jpeg,
                ".bmp" => ImageFormat.Bmp,
                _ => ImageFormat.Png,
            };
            using Bitmap bmp = RenderOutput();
            if (format.Equals(ImageFormat.Png) || !HasTransparentCorners) {
                bmp.Save(dialog.FileName, format);
            } else {
                using Bitmap flat = Flatten(bmp);
                flat.Save(dialog.FileName, format);
            }
            Close();
        }

        private const string NoTextFound = "No se ha encontrado texto en la zona seleccionada";

        /// <summary>
        /// Lee el texto de la zona (sin las anotaciones, que confundirían al OCR) y lo copia si hay alguno.
        /// Devuelve null si ha fallado (ya se ha avisado del error) y una cadena vacía si no hay texto.
        /// </summary>
        private async Task<string?> ReadSelectionText() {
            ocrRunning = true;
            ShowStatus("Reconociendo texto…");
            try {
                string text;
                using (Bitmap bmp = RenderSelection(withShapes: false)) {
                    text = await OcrService.RecognizeAsync(bmp);
                }
                if (IsDisposed) return null;
                ShowStatus(null);
                if (string.IsNullOrWhiteSpace(text)) return "";
                Clipboard.SetText(text);
                return text;
            } catch (Exception ex) {
                if (!IsDisposed) {
                    ShowStatus(null);
                    MessageBox.Show(this, ex.Message, "Error de OCR", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return null;
            } finally {
                ocrRunning = false;
            }
        }

        /// <summary>
        /// Arrastre con el botón derecho: lee el texto sin abrir el editor y cierra la captura, dejando el texto
        /// en un aviso aparte. Si no hay texto no se cierra: se vuelve a elegir zona.
        /// </summary>
        private async void RecognizeAndClose() {
            Cursor = Cursors.AppStarting;
            Point near = PointToScreen(new Point(selection.X + selection.Width / 2, selection.Y + selection.Height / 2));
            string? text = await ReadSelectionText();
            if (IsDisposed) return;
            if (text == "") {
                ShowStatus(NoTextFound);
                Rectangle old = selection;
                selection = Rectangle.Empty;
                InvalidateSelectionChange(old, selection);
                Cursor = ToolCursor;
                return;
            }
            if (text != null) Toast.ShowOcr(text, near);
            Close();
        }

        private async void RecognizeText() {
            if (phase != Phase.Editing || ocrRunning) return;
            CommitText();
            HideOcrPreview();
            string? text = await ReadSelectionText();
            if (text == "") ShowStatus(NoTextFound);
            else if (text != null) ShowOcrPreview(text);
        }

        // ───────────────────────────── Teclado ─────────────────────────────

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
            if (textEditor != null) return base.ProcessCmdKey(ref msg, keyData);
            if (customizing) return CustomizeKey(keyData);

            if (keyData == Keys.Escape) {
                if (ocrText != null) {
                    HideOcrPreview();
                } else if (selected != null) {
                    Deselect();
                } else {
                    Close();
                }
                return true;
            }

            // Antes de elegir zona la lupa ya muestra el color: Ctrl+C lo copia sin pasar por el cuentagotas
            // y cierra, dejando el aviso en una ventana aparte
            if (phase == Phase.Selecting && keyData == (Keys.Control | Keys.C)) {
                if (!ClientRectangle.Contains(mouse)) return true;
                Color c = CopyColor(mouse, out string message);
                Toast.ShowMessage(message, PointToScreen(mouse), c);
                Close();
                return true;
            }

            if (keyData == (Keys.Control | Keys.R)) {
                ToggleGuides();
                return true;
            }

            if (phase != Phase.Editing) return base.ProcessCmdKey(ref msg, keyData);

            if (NudgeSelected(keyData)) return true;

            switch (keyData) {
                case Keys.Control | Keys.C:
                case Keys.Enter:
                    CopyAndClose();
                    return true;
                case Keys.Control | Keys.S:
                    SaveAndClose();
                    return true;
                case Keys.Control | Keys.Z:
                    Undo();
                    return true;
                case Keys.Control | Keys.D:
                    DuplicateSelected();
                    return true;
                case Keys.Delete:
                case Keys.Back:
                    DeleteSelected();
                    return true;
                case Keys.A: SetTool(Tool.Arrow); return true;
                case Keys.F:
                    // Con la herramienta ya elegida, alterna entre recto y redondeado
                    if (tool == Tool.PathArrow) {
                        SetPathMode(!pathRounded);
                        ShowStatus($"Pintar flecha: {(pathRounded ? "redondeado" : "recto")}");
                    } else {
                        SetTool(Tool.PathArrow);
                    }
                    return true;
                case Keys.L: SetTool(Tool.Line); return true;
                case Keys.H:
                    // Con la herramienta ya elegida, pasa al siguiente color
                    if (tool == Tool.Highlighter) {
                        SetHighlighterColor((highlighterIndex + 1) % (HighlighterShape.Pastels.Length + 1));
                        ShowStatus("Subrayador", HighlighterColor);
                    } else {
                        SetTool(Tool.Highlighter);
                    }
                    return true;
                case Keys.P: SetTool(Tool.Pixelate); return true;
                case Keys.R: SetTool(Tool.Rectangle); return true;
                case Keys.E: SetTool(Tool.Ellipse); return true;
                case Keys.T: SetTool(Tool.Text); return true;
                case Keys.I: SetTool(Tool.Picker); return true;
                case Keys.O: RecognizeText(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
