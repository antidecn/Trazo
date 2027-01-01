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
        // Asa para mover la zona entera; los sitios, en orden de preferencia
        private enum MovePlace { Above, Below, Right, Left, InsideTop, InsideBottom }
        private bool movingSelection;
        private MovePlace movePlace;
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
        /// <summary>Icono del subrayador cuando es la herramienta elegida: oscuro, pero con su franja de color.</summary>
        private Bitmap? activeHighlighterIcon;
        private int highlighterIndex;
        private Color highlighterCustom;
        private Bitmap? magnifierImage;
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
            iconSize = (int)Math.Round(24 * scale);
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
                tipTimer.Dispose();
                caretTimer.Dispose();
                fadeTimer.Dispose();
                screenshot.Dispose();
                dimmed.Dispose();
                mosaic?.Dispose();
                activeHighlighterIcon?.Dispose();
                DisposeCustomizerImages();
                magnifierImage?.Dispose();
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

        /// <summary>Barra vacía con el aspecto de Trazo (la de herramientas, la de las guías y la del elemento seleccionado).</summary>
        private ToolStrip NewBarStrip() {
            ToolStrip strip = new() {
                Dock = DockStyle.None,
                GripStyle = ToolStripGripStyle.Hidden,
                AutoSize = true,
                CanOverflow = false,
                // Fondo transparente: el renderizador pinta la barra con sus esquinas redondeadas
                BackColor = Color.Transparent,
                Renderer = new BarRenderer(this),
                Font = uiFont,
                ImageScalingSize = new Size(iconSize, iconSize),
                Padding = BarPadding(BarPad),
                Visible = false,
                Cursor = Cursors.Default,
                // Las descripciones las pinta Trazo (CaptureOverlay.Tips.cs)
                ShowItemToolTips = false,
            };
            RepaintShadowOf(strip);
            return strip;
        }

        /// <summary>
        /// Relleno de una barra para que sus botones queden a <paramref name="pad"/> px de los cuatro lados: a la
        /// izquierda cuenta el margen de 1 px del botón y a la derecha, los 2 px de más que deja WinForms.
        /// </summary>
        private static Padding BarPadding(int pad) => new(pad - 1, pad, pad - 2, pad);

        /// <summary>La sombra de una barra la pinta la captura, por fuera de ella: al moverse o esconderse hay que borrarla.</summary>
        private void RepaintShadowOf(ToolStrip bar) {
            Rectangle painted = Rectangle.Empty;
            void Repaint(object? sender, EventArgs e) {
                Rectangle now = bar.Visible ? Ui.ShadowBounds(bar.Bounds, scale) : Rectangle.Empty;
                if (now == painted) return;
                Invalidate(painted);
                Invalidate(now);
                painted = now;
            }
            bar.LocationChanged += Repaint;
            bar.SizeChanged += Repaint;
            bar.VisibleChanged += Repaint;
        }

        private void DrawBarShadows(Graphics g) {
            foreach (ToolStrip bar in new[] { toolbar, guidesBar, shapeBar }) {
                if (bar.Visible) Ui.DrawShadow(g, bar.Bounds, BarRadius(bar), scale);
            }
        }

        private int BarPad => S(6);

        /// <summary>Esquinas concéntricas con las de los botones; la barra del elemento es más compacta.</summary>
        private int BarRadius(ToolStrip bar) => ButtonRadius + (bar == shapeBar ? BarPad / 2 : BarPad);

        /// <summary>
        /// Recuadro aparte, a la izquierda de la barra de herramientas, con el botón de las guías: es un ajuste de la
        /// captura, no una herramienta, y no se puede quitar ni mover como los botones de la barra. El botón ocupa el
        /// recuadro entero, que se enciende de una pieza al activarlas.
        /// </summary>
        private ToolStrip BuildGuidesBar() {
            ToolStrip strip = NewBarStrip();
            guidesButton = NewIconButton("Guías (Ctrl+R)\nAl mover o redimensionar un elemento, se ajusta al centro y a los bordes\n" +
                                         "de la zona y de los demás elementos\nAlt: mover sin ajustar",
                                         Icons.Create(IconKind.Guides, iconSize, Icons.LightInk), ToggleGuides);
            guidesButton.Checked = showGuides;
            guidesButton.AutoSize = false;
            guidesButton.Margin = Padding.Empty;
            guidesButton.Size = GuidesBoxSize;
            strip.AutoSize = false;
            strip.Padding = Padding.Empty;
            strip.Size = GuidesBoxSize;
            // El resaltado es el fondo de la barra, no el del botón
            guidesButton.MouseEnter += (_, _) => strip.Invalidate();
            guidesButton.MouseLeave += (_, _) => strip.Invalidate();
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
                Padding = new Padding(ButtonPad),
                Margin = new Padding(1, 0, 1, 0),
            };
            button.Click += (_, _) => onClick();
            return button;
        }

        private ToolStrip BuildToolbar() {
            ToolStrip strip = NewBarStrip();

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
                int pad = ButtonPad;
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
            arrowButton = SplitTool("Arrows", "Flechas\nFlecha (A), con Mayús horizontal o vertical\n" +
                                    "Pintar flecha (F): dibuja el recorrido a mano y Trazo lo endereza\n" +
                                    "F otra vez: recto o redondeado\nMayús: sin diagonales", () => SetTool(arrowTool));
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
            highlighterButton = Add("Highlighter", NewIconButton("Subrayador (H)\nA mano alzada, con Mayús recto\nH otra vez: siguiente color",
                                                                 null, () => SetTool(Tool.Highlighter)));
            toolButtons[Tool.Highlighter] = highlighterButton;
            UpdateHighlighterButton();
            AddTool(Tool.Text, IconKind.Text, "Texto (T)\nIntro: aceptar\nMayús+Intro: nueva línea\nDoble clic en un texto seleccionado para editarlo");

            AddTool(Tool.Pixelate, IconKind.Pixelate, "Pixelar (P)\nOculta lo que hay debajo de la zona");
            AddTool(Tool.Picker, IconKind.Picker, "Cuentagotas (I)\nCopia el color de un píxel");
            IconButton("Ocr", IconKind.Ocr, "Leer texto (O)\nReconoce el texto de la zona y lo copia", RecognizeText);
            IconButton("Copy", IconKind.Copy, "Copiar imagen y cerrar (Ctrl+C / Intro)", CopyAndClose);
            IconButton("Save", IconKind.Save, "Guardar como imagen (Ctrl+S)", SaveAndClose);
            IconButton("Undo", IconKind.Undo, "Deshacer (Ctrl+Z)", Undo);
            IconButton("Close", IconKind.Close, "Cerrar sin guardar (Esc)", Close);

            // Tres puntos estrechos y sin escalar, siempre al final: ponen la barra en modo edición
            customizeButton = new ToolStripButton {
                DisplayStyle = ToolStripItemDisplayStyle.Image,
                Image = Icons.MoreDots(iconSize, Icons.LightInk),
                ImageScaling = ToolStripItemImageScaling.None,
                ToolTipText = "Personalizar la barra\nOrdenar, ocultar botones y añadir separadores",
                AutoToolTip = false,
                Padding = new Padding(ButtonPad),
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
            highlighterButton.Image = Icons.Highlighter(HighlighterColor, iconSize, onLight: false);
            activeHighlighterIcon?.Dispose();
            activeHighlighterIcon = Icons.Highlighter(HighlighterColor, iconSize, onLight: true);
        }

        private enum ArrowMode { Simple, Straight, Rounded }

        private ArrowMode CurrentArrowMode => arrowTool == Tool.Arrow ? ArrowMode.Simple : pathRounded ? ArrowMode.Rounded : ArrowMode.Straight;

        /// <summary>Si un botón de las barras está activo: la herramienta elegida o las guías.</summary>
        private bool IsActive(ToolStripItem item) =>
            item == arrowButton ? tool is Tool.Arrow or Tool.PathArrow : item is ToolStripButton { Checked: true };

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
            Invalidate(MagnifierBounds(mouse));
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
            // Antes de mostrar las barras: la del elemento seleccionado lo esquiva
            PlaceMoveHandle();
        }

        /// <summary>Las dos barras se muestran y ocultan a la vez; la del elemento seleccionado, con ellas.</summary>
        private bool ToolbarsVisible {
            set {
                toolbar.Visible = value;
                guidesBar.Visible = value;
                UpdateShapeBar();
            }
        }

        /// <summary>
        /// El recuadro de las guías y, a su derecha con un hueco, la barra de herramientas: se colocan como un solo bloque
        /// (debajo de la zona y alineado a su derecha, o encima si no cabe).
        /// </summary>
        private (Rectangle toolbar, Rectangle guides) ToolbarsBounds() {
            Size main = toolbar.PreferredSize;
            Rectangle all = ToolbarBounds(new Size(GuidesBoxSize.Width + ToolbarGap + main.Width, main.Height));
            var bar = new Rectangle(all.Right - main.Width, all.Y, main.Width, main.Height);
            return (bar, GuidesBoxLeftOf(bar));
        }

        /// <summary>Hueco entre las barras, y entre ellas y la zona.</summary>
        private int ToolbarGap => S(8);

        /// <summary>Sitio del recuadro de las guías junto a una barra en esa posición (también mientras se anima el modo edición).</summary>
        private Rectangle GuidesBoxLeftOf(Rectangle bar) =>
            new(new Point(bar.X - ToolbarGap - GuidesBoxSize.Width, bar.Y), GuidesBoxSize);

        /// <summary>Cuadrado y con el alto de la barra de herramientas.</summary>
        private Size GuidesBoxSize => new(toolbar.PreferredSize.Height, toolbar.PreferredSize.Height);

        /// <summary>Color del recuadro de las guías: claro si están activadas y distinto al pasar por encima y al pulsarlo.</summary>
        private Color GuidesBack(bool hover = false, bool pressed = false) =>
            SettingsForm.DarkButton.FaceColor(showGuides, hover, pressed, rest: CardStyle.Back);

        /// <summary>Sitio de una barra de ese tamaño: debajo de la zona y alineada a su derecha, o encima si no cabe.</summary>
        private Rectangle ToolbarBounds(Size size) {
            Rectangle area = ScreenAreaFor(selection);
            int x = selection.Right - size.Width;
            int y = selection.Bottom + ToolbarGap;
            if (y + size.Height > area.Bottom) y = selection.Top - size.Height - ToolbarGap;
            if (y < area.Top) y = selection.Bottom - size.Height - ToolbarGap;

            x = Math.Max(area.Left, Math.Min(x, area.Right - size.Width));
            y = Math.Max(area.Top, Math.Min(y, area.Bottom - size.Height));
            return new Rectangle(new Point(x, y), size);
        }

        private int ButtonRadius => S(6);
        private int ButtonPad => S(2);

        /// <summary>Fondo redondeado que resalta un botón de las barras.</summary>
        private void DrawButtonHighlight(Graphics g, Rectangle r, Color color) {
            if (color.A == 0) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using GraphicsPath path = Ui.RoundedRect(r, ButtonRadius);
            using var brush = new SolidBrush(color);
            g.FillPath(brush, path);
        }

        /// <summary>Icono de un botón activo, en oscuro sobre su resaltado claro.</summary>
        private void DrawActiveIcon(Graphics g, ToolStripItem item, Rectangle dest) {
            if (item == highlighterButton) g.DrawImage(activeHighlighterIcon!, dest);
            else Icons.DrawDark(g, item.Image, dest);
        }

        protected override void OnInvalidated(InvalidateEventArgs e) {
            base.OnInvalidated(e);
            // Lo de detrás de las barras solo asoma por sus esquinas: se repintan si eso cambia
            foreach (ToolStrip bar in new[] { toolbar, guidesBar, shapeBar }) {
                if (bar is not { Visible: true } || !e.InvalidRect.IntersectsWith(bar.Bounds)) continue;
                int size = BarRadius(bar) + 1, right = bar.Width - size, bottom = bar.Height - size;
                foreach (Point corner in new[] { Point.Empty, new Point(right, 0), new Point(0, bottom), new Point(right, bottom) }) {
                    bar.Invalidate(new Rectangle(corner, new Size(size, size)));
                }
            }
        }

        /// <summary>
        /// Barra oscura con esquinas redondeadas y botones con resaltado suave. Los desplegables usan el estilo de <see cref="DarkMenu.Style"/>.
        /// </summary>
        private sealed class BarRenderer : ToolStripProfessionalRenderer {

            private readonly CaptureOverlay owner;

            public BarRenderer(CaptureOverlay owner) {
                this.owner = owner;
                RoundedEdges = false;
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
                bool guides = e.ToolStrip == owner.guidesBar;
                Ui.FillRounded(e.Graphics, new Rectangle(Point.Empty, e.ToolStrip.Size), owner.BarRadius(e.ToolStrip),
                               guides ? owner.GuidesBack(owner.guidesButton.Selected, owner.guidesButton.Pressed) : CardStyle.Back);
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
                // Sin borde: las separa su sombra
            }

            protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) {
                DrawHighlight(e.Graphics, e.Item, e.Item.Pressed);
            }

            protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) =>
                DrawHighlight(e.Graphics, e.Item, e.Item.Pressed);

            protected override void OnRenderSplitButtonBackground(ToolStripItemRenderEventArgs e) {
                var button = (ToolStripSplitButton)e.Item;
                DrawHighlight(e.Graphics, e.Item, button.ButtonPressed || button.DropDownButtonPressed);
                // Un poco a la izquierda del centro de su zona, para que quede pegada al icono
                Rectangle arrowBounds = button.DropDownButtonBounds;
                arrowBounds.Offset(-(int)Math.Round(2 * owner.scale), 0);
                DrawArrow(new ToolStripArrowRenderEventArgs(e.Graphics, button, arrowBounds, Icons.LightInk, ArrowDirection.Down));
            }

            protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e) {
                if (owner.IsActive(e.Item)) owner.DrawActiveIcon(e.Graphics, e.Item, e.ImageRectangle);
                else base.OnRenderItemImage(e);
            }

            /// <summary>Lo activo, en claro, que se apaga un poco al pulsar; lo demás, con un velo blanco más intenso al pulsar que al pasar por encima.</summary>
            private void DrawHighlight(Graphics g, ToolStripItem item, bool pressed) {
                // El de las guías se resalta con todo su recuadro
                if (item == owner.guidesButton) return;
                Color color = owner.IsActive(item)
                    ? SettingsForm.DarkButton.FaceColor(primary: true, item.Selected, pressed)
                    : Color.FromArgb(pressed ? 75 : item.Selected ? 35 : 0, Color.White);
                owner.DrawButtonHighlight(g, new Rectangle(0, 0, item.Width - 1, item.Height - 1), color);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) =>
                DrawSeparatorLine(e.Graphics, e.Item.Width / 2, 0, e.Item.Height, 1);

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) {
                e.ArrowColor = owner.IsActive(e.Item) ? Icons.DarkInk : Icons.LightInk;
                // El suavizado que deje el botón anterior la emborronaría
                e.Graphics.SmoothingMode = SmoothingMode.None;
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
                GraphicsState state = g.Save();
                // Solo para las figuras: a los avisos y las medidas, que pinta Windows, este suavizado los engorda
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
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
                // y trazados, y la mayoría de repintados (mover un elemento) caen dentro de la zona
                if (TouchesSelectionEdge(clip)) {
                    DrawSelectionFrame(g);
                    if (phase == Phase.Editing) DrawSelectionHandles(g);
                }
                if (clip.IntersectsWith(MoveHandleBounds)) DrawMoveHandle(g);
                // Lo seleccionado o el texto que se escribe, encima de los tiradores de la zona
                DrawShapeHandles(g, HandleTarget);
                if (phase == Phase.Selecting || resizing != Edge.None) DrawSizeLabel(g);
            }

            DrawBarShadows(g);
            bool Touches(Rectangle card) => clip.IntersectsWith(Ui.ShadowBounds(card, scale));
            if (!hintRect.IsEmpty && Touches(hintRect)) DrawHint(g);
            // La lupa del cuentagotas pasa por encima del recordatorio
            if (ShowMagnifier) DrawMagnifier(g);
            if (ocrText != null && Touches(ocrRect)) DrawOcrPreview(g);
            if (status != null && Touches(statusRect)) DrawStatus(g);
            if (customizing) DrawCustomizer(g);
            DrawTip(g);
        }

        /// <summary>Radio de las esquinas de la zona: solo es un detalle visual, la captura sigue siendo rectangular.</summary>
        private int SelectionRadius => Math.Min((int)Math.Round(4 * scale), Math.Min(selection.Width, selection.Height) / 2);

        /// <summary>
        /// Si <paramref name="clip"/> toca la franja del borde de la zona: el borde, sus esquinas redondeadas y las
        /// escuadras (de 3 px con contorno) no se salen de unos pocos píxeles a cada lado de él.
        /// </summary>
        private bool TouchesSelectionEdge(Rectangle clip) {
            int band = S(5) + 2;
            return clip.IntersectsWith(Rectangle.Inflate(selection, band, band))
                && !Rectangle.Inflate(selection, -band, -band).Contains(clip);
        }

        /// <summary>Borde redondeado de la zona; fuera de la curva se vuelve a pintar la pantalla oscurecida.</summary>
        private void DrawSelectionFrame(Graphics g) {
            int radius = SelectionRadius;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using GraphicsPath rounded = Ui.RoundedRect(new Rectangle(selection.X, selection.Y, selection.Width - 1, selection.Height - 1), radius);
            if (radius >= 1) {
                using var ring = new GraphicsPath(FillMode.Alternate);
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
            // Filo oscuro por fuera y línea clara sobre el borde, apoyada en otra oscura: se ve sobre cualquier fondo
            using (GraphicsPath outside = Ui.RoundedRect(new Rectangle(selection.X - 1, selection.Y - 1, selection.Width + 1, selection.Height + 1), radius + 1))
            using (var outline = new Pen(HandleOutline, 1)) {
                g.DrawPath(outline, outside);
            }
            using (var under = new Pen(Color.FromArgb(90, 0, 0, 0), 1)) g.DrawPath(under, rounded);
            using var line = new Pen(Color.FromArgb(153, 255, 255, 255), 1);
            g.DrawPath(line, rounded);
        }

        private Rectangle SizeLabelRect(Rectangle sel) {
            Size size = TextRenderer.MeasureText($"{sel.Width} × {sel.Height}", cards.Data);
            var r = new Rectangle(sel.X, sel.Y - size.Height - 8, size.Width + 10, size.Height + 4);
            if (r.Y < ScreenAreaFor(sel).Top) r.Y = sel.Y + 4;
            return r;
        }

        private void DrawSizeLabel(Graphics g) {
            Rectangle r = SizeLabelRect(selection);
            Ui.FillRounded(g, r, Math.Min(S(5), r.Height / 2), Color.FromArgb(210, 20, 20, 20));
            TextRenderer.DrawText(g, $"{selection.Width} × {selection.Height}", cards.Data, r, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        private bool ShowMagnifier => tool == Tool.Picker && phase == Phase.Editing || phase == Phase.Selecting;

        /// <summary>Lado de la imagen ampliada y marco de la tarjeta que la rodea.</summary>
        private int MagnifierSize => MagnifierSource * MagnifierZoom;
        private int MagnifierPad => S(6);

        /// <summary>Tarjeta de la lupa: abajo a la derecha del cursor o, si no cabe en la pantalla, al otro lado.</summary>
        private Rectangle MagnifierRect(Point p) {
            var r = new Rectangle(p.X + 20, p.Y + 20, MagnifierSize + MagnifierPad * 2, MagnifierPad + MagnifierSize + MagnifierFootHeight);
            Rectangle area = ScreenAreaFor(new Rectangle(p, new Size(1, 1)));
            if (r.Right > area.Right) r.X = p.X - 20 - r.Width;
            if (r.Bottom > area.Bottom) r.Y = p.Y - 20 - r.Height;
            return r;
        }

        /// <summary>Lo que ocupa la lupa con su sombra.</summary>
        private Rectangle MagnifierBounds(Point p) => Ui.ShadowBounds(MagnifierRect(p), scale);

        /// <summary>Pie de la lupa, con la muestra y el código del color.</summary>
        private int MagnifierFootHeight => TextRenderer.MeasureText("0", cards.Data).Height + S(10);

        private void DrawMagnifier(Graphics g) {
            if (!ClientRectangle.Contains(mouse)) return;
            Rectangle card = MagnifierRect(mouse);
            if (!g.IsVisible(Ui.ShadowBounds(card, scale))) return;
            Color color = PixelAt(mouse);
            DrawCard(g, card, S(12));

            // Se compone en un mapa de bits y se pinta con un pincel de textura para que las esquinas salgan suavizadas
            int size = MagnifierSize;
            magnifierImage ??= new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            using (Graphics ig = Graphics.FromImage(magnifierImage)) {
                var src = new Rectangle(mouse.X - MagnifierSource / 2, mouse.Y - MagnifierSource / 2, MagnifierSource, MagnifierSource);
                ig.Clear(Color.Black);
                ig.InterpolationMode = InterpolationMode.NearestNeighbor;
                ig.PixelOffsetMode = PixelOffsetMode.Half;
                ig.DrawImage(screenshot, new Rectangle(0, 0, size, size), src, GraphicsUnit.Pixel);
                ig.PixelOffsetMode = PixelOffsetMode.Default;
                DrawMagnifierMark(ig, color);
            }
            var image = new Rectangle(card.X + MagnifierPad, card.Y + MagnifierPad, size, size);
            using (var texture = new TextureBrush(magnifierImage))
            using (GraphicsPath path = Ui.RoundedRect(image, S(6))) {
                texture.TranslateTransform(image.X, image.Y);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.FillPath(texture, path);
                g.PixelOffsetMode = PixelOffsetMode.Default;
            }

            // Muestra y código, centrados juntos en el pie
            string hex = Ui.ToHex(color);
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            int swatch = S(14), gap = S(6);
            int textWidth = TextRenderer.MeasureText(g, hex, cards.Data, Size.Empty, flags).Width;
            var foot = new Rectangle(card.X + (card.Width - swatch - gap - textWidth) / 2, image.Bottom, swatch + gap + textWidth, card.Bottom - image.Bottom);
            Ui.DrawSwatch(g, new Rectangle(foot.X, foot.Y + (foot.Height - swatch) / 2, swatch, swatch), color, chosen: false, hover: false, scale, radius: 3);
            TextRenderer.DrawText(g, hex, cards.Data, new Rectangle(foot.X + swatch + gap, foot.Y, textWidth, foot.Height), Icons.LightInk, flags);
        }

        /// <summary>Señala el píxel del centro de la lupa: un marco que se ve sobre cualquier color, y su fila y su columna.</summary>
        private void DrawMagnifierMark(Graphics g, Color color) {
            int zoom = MagnifierZoom, start = MagnifierSource / 2 * zoom, end = start + zoom, size = MagnifierSize;
            using (var guide = new SolidBrush(Ui.Luma(color) > 140 ? Color.FromArgb(51, 0, 0, 0) : Color.FromArgb(61, 255, 255, 255))) {
                g.FillRectangle(guide, 0, start, start, zoom);
                g.FillRectangle(guide, end, start, size - end, zoom);
                g.FillRectangle(guide, start, 0, zoom, start);
                g.FillRectangle(guide, start, end, zoom, size - end);
            }

            // Blanco de 2 px entre dos filos oscuros, casi todo por fuera del píxel para no tapar su color
            using var outline = new Pen(HandleOutline);
            Ring(3, outline);
            Ring(2, Pens.White);
            Ring(1, Pens.White);
            Ring(0, outline);

            void Ring(int distance, Pen pen) =>
                g.DrawRectangle(pen, start - distance, start - distance, zoom + distance * 2 - 1, zoom + distance * 2 - 1);
        }

        private Color PixelAt(Point p) =>
            p.X >= 0 && p.Y >= 0 && p.X < screenshot.Width && p.Y < screenshot.Height ? screenshot.GetPixel(p.X, p.Y) : Color.Black;

        /// <summary>Fondo de los avisos dentro de la captura: el de las tarjetas, algo translúcido.</summary>
        private static readonly Color CardBack = Color.FromArgb(235, CardStyle.Back);

        /// <param name="swatch">Si se indica, se muestra una muestra de ese color a la izquierda del texto.</param>
        private void ShowStatus(string? message, Color? swatch = null) {
            Invalidate(Ui.ShadowBounds(statusRect, scale));
            status = message;
            statusSwatch = swatch;
            statusTimer.Stop();
            if (message == null) return;
            // Ocupan el mismo sitio: un aviso nuevo sustituye al texto leído
            HideOcrPreview();

            Rectangle area = ScreenAreaFor(selection.IsEmpty ? new Rectangle(mouse, new Size(1, 1)) : selection);
            statusRect = cards.TopCenter(area, cards.MeasureMessage(message, swatch != null));
            Invalidate(Ui.ShadowBounds(statusRect, scale));
            statusTimer.Start();
        }

        private void DrawStatus(Graphics g) {
            DrawCard(g, statusRect, cards.MessageRadius);
            cards.DrawMessage(g, statusRect, status!, statusSwatch);
        }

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
            guidesButton.Checked = showGuides;
            SetGuides(null, null);
            ShowStatus(showGuides ? "Guías activadas. Alt: mover sin ajustar" : "Guías desactivadas");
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
            Invalidate(Ui.ShadowBounds(ocrRect, scale));
        }

        private void HideOcrPreview() {
            if (ocrText == null) return;
            ocrText = null;
            Invalidate(Ui.ShadowBounds(ocrRect, scale));
        }

        private void DrawOcrPreview(Graphics g) {
            DrawCard(g, ocrRect, cards.OcrRadius);
            cards.DrawOcr(g, ocrRect, ocrText!, "Esc para ocultar");
        }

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
                Invalidate(MagnifierBounds(mouse));
                Invalidate(MagnifierBounds(e.Location));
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
            Invalidate();
        }

        private void InvalidateSelectionChange(Rectangle oldSel, Rectangle newSel) {
            Rectangle r = Rectangle.Union(Decorated(oldSel), Decorated(newSel));
            Invalidate(r);

            Rectangle Decorated(Rectangle sel) {
                if (sel.IsEmpty) return sel;
                Rectangle d = Rectangle.Union(sel, SizeLabelRect(sel));
                if (phase == Phase.Editing) d = Rectangle.Union(d, Ui.ShadowBounds(MoveHandleRect(sel, movePlace), scale));
                // Incluye los tiradores, que sobresalen de la zona
                int margin = HandleSize + 2;
                d.Inflate(margin, margin);
                return d;
            }
        }

        // ───────────────────────────── Mover la zona ─────────────────────────────

        /// <summary>Asa de mover: centrada en un lado de la zona, por fuera o por dentro, sin salirse de la pantalla.</summary>
        private Rectangle MoveHandleRect(Rectangle sel, MovePlace place) {
            var size = new Size(S(56), S(20));
            int gap = S(8);
            int x = place switch {
                MovePlace.Right => sel.Right + gap,
                MovePlace.Left => sel.X - gap - size.Width,
                _ => sel.X + (sel.Width - size.Width) / 2,
            };
            int y = place switch {
                MovePlace.Above => sel.Y - gap - size.Height,
                MovePlace.Below => sel.Bottom + gap,
                MovePlace.InsideTop => sel.Y + gap,
                MovePlace.InsideBottom => sel.Bottom - gap - size.Height,
                _ => sel.Y + (sel.Height - size.Height) / 2,
            };
            // Solo se corrige a lo largo de su lado: a lo ancho, acercarla la metería en la zona
            Rectangle area = ScreenAreaFor(sel);
            if (place is MovePlace.Right or MovePlace.Left) y = MathUtil.Clamp(y, area.Top, area.Bottom - size.Height);
            else x = MathUtil.Clamp(x, area.Left, area.Right - size.Width);
            return new Rectangle(new Point(x, y), size);
        }

        /// <summary>Lo que ocupa el asa con su sombra.</summary>
        private Rectangle MoveHandleBounds => Ui.ShadowBounds(MoveHandleRect(selection, movePlace), scale);

        /// <summary>
        /// Elige el sitio del asa: el primero donde quepa en la pantalla sin tocar las barras. Por dentro tapa la captura,
        /// así que antes se prueban los cuatro lados.
        /// </summary>
        private void PlaceMoveHandle() {
            Invalidate(MoveHandleBounds);
            Rectangle area = ScreenAreaFor(selection);
            Rectangle bar = Rectangle.Inflate(Rectangle.Union(toolbar.Bounds, guidesBar.Bounds), 4, 4);
            bool Fits(MovePlace place) {
                Rectangle r = MoveHandleRect(selection, place);
                return area.Contains(r) && !r.IntersectsWith(bar);
            }
            var places = (MovePlace[])Enum.GetValues(typeof(MovePlace));
            movePlace = places.Where(Fits).DefaultIfEmpty(MovePlace.InsideTop).First();
            moveHover = false;
            Invalidate(MoveHandleBounds);
        }

        private bool ShowMoveHandle => phase == Phase.Editing && resizing == Edge.None;

        private bool OnMoveHandle(Point p) {
            if (!ShowMoveHandle || movingSelection) return false;
            // Con un poco de margen: es baja, y hasta el borde de la zona queda sitio
            return Rectangle.Inflate(MoveHandleRect(selection, movePlace), S(3), S(3)).Contains(p);
        }

        /// <summary>Pastilla con dos filas de puntos, como el asa de una ventana, del color y con la sombra de las barras.</summary>
        private void DrawMoveHandle(Graphics g) {
            if (!ShowMoveHandle) return;
            Rectangle r = MoveHandleRect(selection, movePlace);
            float radius = r.Height / 2f;
            Ui.DrawShadow(g, r, radius, scale);

            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Las coordenadas son los bordes de los píxeles: la pastilla ocupa exactamente su rectángulo
            g.PixelOffsetMode = PixelOffsetMode.Half;
            using (GraphicsPath pill = Ui.RoundedRect(r, radius))
            using (var back = new SolidBrush(SettingsForm.DarkButton.FaceColor(primary: false, moveHover, movingSelection, rest: CardStyle.Back))) {
                g.FillPath(back, pill);
            }
            float step = 6 * scale, dot = 3 * scale, cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            using var ink = new SolidBrush(Icons.LightInk);
            for (int column = -2; column <= 2; column++) {
                foreach (float row in new[] { -0.5f, 0.5f }) {
                    g.FillEllipse(ink, cx + column * step - dot / 2, cy + row * step - dot / 2, dot, dot);
                }
            }
            g.Restore(state);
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
        /// Tiradores de la zona: escuadras en las esquinas (siguiendo su curva) y una barrita en el centro de cada lado,
        /// finas y blancas con un contorno oscuro para que se vean también sobre fondos claros. En zonas pequeñas las
        /// escuadras se acortan y las barritas que no caben se quitan; los lados se arrastran igual desde el borde.
        /// </summary>
        private void DrawSelectionHandles(Graphics g) {
            var r = new RectangleF(selection.X, selection.Y, selection.Width - 1, selection.Height - 1);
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

            void Bar(float x1, float y1, float x2, float y2) {
                path.StartFigure();
                path.AddLine(x1, y1, x2, y2);
            }
            float half = 10 * scale, room = 80 * scale, cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            if (r.Width >= room) foreach (float y in new[] { r.Top, r.Bottom }) Bar(cx - half, y, cx + half, y);
            if (r.Height >= room) foreach (float x in new[] { r.Left, r.Right }) Bar(x, cy - half, x, cy + half);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            float width = 3 * scale;
            using var outline = new Pen(HandleOutline, width + 2) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var bar = new Pen(Color.White, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawPath(outline, path);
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

        private static bool IsCorner(Edge edge) => edge is (Edge.Left | Edge.Top) or (Edge.Right | Edge.Top) or (Edge.Right | Edge.Bottom) or (Edge.Left | Edge.Bottom);

        /// <summary>
        /// Línea continua blanca de 1 px con las esquinas curvas, como la zona, entre dos oscuras: sobre fondos claros se
        /// ven ellas y sobre los oscuros, la blanca.
        /// </summary>
        private void DrawSelectedFrame(Graphics g, Rectangle frame) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // En coordenadas enteras, la línea de 1 px cae justo sobre los píxeles y no se emborrona
            using GraphicsPath path = Ui.RoundedRect(new Rectangle(frame.X, frame.Y, frame.Width - 1, frame.Height - 1), S(4));
            using (var outline = new Pen(HandleOutline, 3)) g.DrawPath(outline, path);
            using var line = new Pen(Color.White, 1);
            g.DrawPath(line, path);
        }

        /// <summary>Contorno de lo que se pinta en blanco sobre la captura (marco, tiradores y escuadras), para que se vea también sobre fondos claros.</summary>
        private static readonly Color HandleOutline = Color.FromArgb(150, 0, 0, 0);

        /// <summary>Tiradores: cuadraditos blancos con el canto redondeado y un contorno oscuro, iguales en todos los elementos.</summary>
        private void DrawHandleSquares(Graphics g, IEnumerable<Point> points) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float size = HandleSize, radius = 1.5f * scale;
            using var fill = new SolidBrush(Color.White);
            using var outline = new SolidBrush(HandleOutline);
            foreach (Point c in points) {
                var square = new RectangleF(c.X - size / 2, c.Y - size / 2, size, size);
                using (GraphicsPath around = Ui.RoundedRect(RectangleF.Inflate(square, 1, 1), radius + 1)) g.FillPath(outline, around);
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
        /// Distancia al marco de una figura, por dentro y por fuera, dentro de la que se redimensiona. Más amplia que la
        /// de la zona: el lado entero responde, también sobre el trazo, sin tener que buscar un punto concreto.
        /// </summary>
        private int FrameReach => S(8);

        /// <summary>
        /// Lados del marco bajo el ratón. En las figuras, a lo largo de todo el marco (cerca de una esquina, sus dos
        /// lados); en los textos, solo izquierdo y derecho, y sin contar la propia caja, para poder moverlos desde ahí.
        /// El centro siempre queda libre para mover el elemento: en los pequeños, los lados lo taparían entero.
        /// </summary>
        private Edge FrameEdgeAt(Shape shape, Rectangle frame, Point p) {
            bool text = shape is TextShape;
            int reach = text ? HandleReach : FrameReach;
            var center = Rectangle.Inflate(frame, -Math.Min(reach, frame.Width / 4), -Math.Min(reach, frame.Height / 4));
            if (center.Contains(p)) return Edge.None;
            if (!text) return SidesNear(frame, p, reach);

            foreach ((Point point, Edge edge) in FrameHandles(shape, frame)) {
                if (OnHandle(p, point)) return edge;
            }
            return shape.HitTest(p) ? Edge.None : SidesNear(frame, p, EdgeTolerance) & (Edge.Left | Edge.Right);
        }

        /// <summary>Lados del rectángulo a esa distancia o menos del punto: ninguno, uno o, en las esquinas, dos.</summary>
        private static Edge SidesNear(Rectangle r, Point p, int reach) {
            if (!Rectangle.Inflate(r, reach, reach).Contains(p)) return Edge.None;

            Edge result = Edge.None;
            int dl = Math.Abs(p.X - r.Left), dr = Math.Abs(p.X - (r.Right - 1));
            int dt = Math.Abs(p.Y - r.Top), db = Math.Abs(p.Y - (r.Bottom - 1));
            if (Math.Min(dl, dr) <= reach) result |= dl <= dr ? Edge.Left : Edge.Right;
            if (Math.Min(dt, db) <= reach) result |= dt <= db ? Edge.Top : Edge.Bottom;
            return result;
        }

        /// <summary>Lados de la zona bajo el ratón: en los tiradores o a lo largo del borde.</summary>
        private Edge EdgeAt(Point p) {
            if (phase != Phase.Editing || selection.IsEmpty) return Edge.None;

            foreach ((Point point, Edge edge) in HandlePoints(selection)) {
                if (OnHandle(p, point)) return edge;
            }

            return SidesNear(selection, p, EdgeTolerance);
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
