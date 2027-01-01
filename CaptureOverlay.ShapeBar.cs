namespace Trazo {

    /// <summary>
    /// Barra contextual del elemento seleccionado (o del texto que se escribe): una barra pequeña justo encima de él
    /// (debajo si no cabe) con solo lo que se puede cambiar de ese elemento, más duplicar y borrar. Los cambios se
    /// aplican a ese elemento y quedan como estilo para los siguientes. Se esconde mientras se arrastra o redimensiona.
    /// </summary>
    internal sealed partial class CaptureOverlay {

        private ToolStrip shapeBar = null!;
        private ToolStripButton shapeStrokeButton = null!;
        private ToolStripButton shapeFillButton = null!;
        private ToolStripDropDownButton shapeWidthButton = null!;
        private ToolStripButton shapePathModeButton = null!;
        private ToolStripDropDownButton shapeFontButton = null!;
        private ToolStripSeparator shapeActionsSeparator = null!;
        private ToolStripButton shapeDuplicateButton = null!;
        private ToolStripButton shapeDeleteButton = null!;
        /// <summary>La barra quedó debajo del elemento porque encima no cabía.</summary>
        private bool shapeBarBelow;
        /// <summary>Estilo del elemento con el que se pusieron los botones por última vez.</summary>
        private object? shapeBarStyle;

        /// <summary>Rojo suave del botón de borrar, legible sobre la barra oscura.</summary>
        private static readonly Color DeleteInk = Color.FromArgb(255, 107, 99);

        private ToolStrip BuildShapeBar() {
            ToolStrip strip = NewBarStrip();
            // Más compacta que la principal: es una ayuda junto al elemento, no la barra de trabajo
            strip.Padding = BarPadding(BarPad / 2);

            T Add<T>(T item) where T : ToolStripItem {
                strip.Items.Add(item);
                return item;
            }
            ToolStripDropDownButton DropDown(string tip) => Add(new ToolStripDropDownButton {
                DisplayStyle = ToolStripItemDisplayStyle.Image,
                ToolTipText = tip,
                AutoToolTip = false,
                Padding = new Padding(ButtonPad),
                Margin = new Padding(1, 0, 1, 0),
            });

            // Borde (o color de flechas, líneas, textos y subrayados) y relleno: sus iconos son las muestras del elemento
            shapeStrokeButton = Add(NewIconButton("", null, () => {
                Shape s = ShapeBarTarget!;
                if (s is HighlighterShape) PickHighlighterColor(s.Stroke);
                else PickStroke(StrokeOrNone(s), allowNone: CanHaveNoStroke(s));
            }));
            shapeFillButton = Add(NewIconButton("", null, () => PickFill(ShapeBarTarget!.Fill)));

            shapeWidthButton = DropDown("Grosor");
            AddWidthItems(shapeWidthButton);

            shapePathModeButton = Add(NewIconButton("Recto / redondeado", null,
                                                    () => SetPathMode(!((PathArrowShape)ShapeBarTarget!).Rounded)));

            // Fuente y tamaño del texto, en submenús
            shapeFontButton = DropDown("Fuente y tamaño");
            shapeFontButton.Image = Icons.Create(IconKind.Text, iconSize, Icons.LightInk);
            fontMenu = new ToolStripMenuItem("Fuente");
            var installed = new HashSet<string>(FontFamily.Families.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            foreach (string name in CommonFonts.Where(installed.Contains)) {
                var item = new ToolStripMenuItem(name) { Font = new Font(name, 10f), Tag = name };
                previewFonts.Add(item.Font);
                item.Click += (_, _) => SetTextFont(name);
                fontMenu.DropDownItems.Add(item);
            }
            fontMenu.DropDownItems.Add(new ToolStripSeparator());
            fontMenu.DropDownItems.Add("Otra fuente…", null, (_, _) => PickOtherFont());
            sizeMenu = new ToolStripMenuItem("Tamaño");
            foreach (float s in TextSizes) {
                var item = new ToolStripMenuItem($"{s} px") { Tag = s };
                item.Click += (_, _) => SetTextSize(s);
                sizeMenu.DropDownItems.Add(item);
            }
            shapeFontButton.DropDownItems.Add(fontMenu);
            shapeFontButton.DropDownItems.Add(sizeMenu);

            shapeActionsSeparator = Add(new ToolStripSeparator());
            shapeDuplicateButton = Add(NewIconButton("Duplicar (Ctrl+D)", Icons.Create(IconKind.Duplicate, iconSize, Icons.LightInk), DuplicateSelected));
            shapeDeleteButton = Add(NewIconButton("Borrar (Supr)", Icons.Create(IconKind.Delete, iconSize, DeleteInk), DeleteSelected));

            // Desplegables oscuros, como el menú de la bandeja
            foreach (ToolStripDropDownItem dd in new ToolStripDropDownItem[] { shapeWidthButton, shapeFontButton, fontMenu, sizeMenu }) {
                DarkMenu.Style(dd);
            }

            foreach (ToolStripItem item in strip.Items) AttachTip(item);
            return strip;
        }

        /// <summary>El elemento que lleva barra ahora mismo (el seleccionado o el texto que se escribe), o null si no se debe ver.</summary>
        private Shape? ShapeBarTarget {
            get {
                // Con la zona en movimiento o la barra principal en modo edición, las barras están escondidas
                if (phase != Phase.Editing || !toolbar.Visible || drawing != null) return null;
                // Durante un arrastre taparía lo que se está colocando; al soltar vuelve a salir
                if ((moving || shapeResize != Edge.None) && movedSinceDown) return null;
                return HandleTarget;
            }
        }

        /// <summary>Muestra, coloca o esconde la barra según lo seleccionado.</summary>
        private void UpdateShapeBar() {
            Shape? target = ShapeBarTarget;
            if (target == null) {
                shapeBar.Visible = false;
                return;
            }

            UpdateShapeBarButtons(target);
            Rectangle bounds = ShapeBarBounds(SelectedFrame(target) ?? target.Bounds, shapeBar.PreferredSize);
            shapeBar.Bounds = bounds;
            shapeBar.Visible = true;
        }

        /// <summary>
        /// Centrada en el elemento: encima, debajo, por encima del asa de mover o, si no cabe en ninguno, por dentro. Nunca
        /// sale de la pantalla ni tapa la franja del marco desde la que se redimensiona.
        /// </summary>
        private Rectangle ShapeBarBounds(Rectangle anchor, Size size) {
            Rectangle area = ScreenAreaFor(selection);
            int gap = FrameReach + S(2);
            int x = MathUtil.Clamp(anchor.X + (anchor.Width - size.Width) / 2, area.Left, area.Right - size.Width);
            Rectangle At(int y) => new(new Point(x, y), size);

            Rectangle moveHandle = MoveHandleRect(selection, movePlace);
            bool Fits(Rectangle r) => r.Top >= area.Top && r.Bottom <= area.Bottom
                && !new[] { moveHandle, toolbar.Bounds, guidesBar.Bounds }.Any(r.IntersectsWith);

            Rectangle above = At(anchor.Top - gap - size.Height), below = At(anchor.Bottom + gap);
            Rectangle overHandle = At(Math.Min(anchor.Top - gap, moveHandle.Top - S(6)) - size.Height);
            Rectangle inside = At(Math.Min(anchor.Bottom - gap, area.Bottom) - size.Height);
            Rectangle place = new[] { above, below, overHandle }.Where(Fits).DefaultIfEmpty(inside).First();
            shapeBarBelow = place == below || place == inside;
            return place;
        }

        /// <summary>
        /// Solo los botones que sirven para ese elemento, con su estilo (no el de los siguientes):
        /// rectángulos y elipses, borde, relleno y grosor; flechas y líneas, color y grosor (y la pintada, recto o
        /// redondeado); subrayados, su color (con el mismo selector) y grosor; textos, color, fondo, fuente y tamaño; el pixelado, nada más
        /// que duplicar y borrar. Mientras se escribe un texto no se duplica ni se borra.
        /// </summary>
        private void UpdateShapeBarButtons(Shape shape) {
            // Mientras se escribe o se mueve el estilo no cambia: solo se rehacen los iconos cuando cambia
            var style = (shape.GetType(), shape.Stroke, shape.Fill, shape.Width, shape is PathArrowShape { Rounded: true },
                         shape == editingText);
            if (style.Equals(shapeBarStyle)) return;
            shapeBarStyle = style;

            bool box = CanHaveNoStroke(shape), text = shape is TextShape;
            bool line = shape is SegmentShape or PathArrowShape, highlight = shape is HighlighterShape;

            void Show(ToolStripItem item, bool available, Func<Image>? image = null) {
                item.Available = available;
                if (!available || image == null) return;
                item.Image?.Dispose();
                item.Image = image();
            }

            Show(shapeStrokeButton, box || line || text || highlight, () => Icons.Stroke(StrokeOrNone(shape), iconSize));
            shapeStrokeButton.ToolTipText = box ? "Color del borde\nSin color: sin borde" : text ? "Color del texto"
                : highlight ? "Color del subrayado\nH con la herramienta: siguiente color" : "Color";
            Show(shapeFillButton, box || text, () => Icons.Fill(shape.Fill, iconSize));
            shapeFillButton.ToolTipText = text ? "Fondo del texto" : "Relleno";
            Show(shapeWidthButton, box || line || highlight, () => Icons.Line(shape.Width, iconSize, Icons.LightInk));
            CheckWidth(shapeWidthButton, shape.Width);

            bool rounded = shape is PathArrowShape { Rounded: true };
            Show(shapePathModeButton, shape is PathArrowShape,
                 () => Icons.Create(rounded ? IconKind.PathArrowRounded : IconKind.PathArrowStraight, iconSize, Icons.LightInk));
            shapeFontButton.Available = text;

            bool actions = shape != editingText;
            shapeDuplicateButton.Available = actions;
            shapeDeleteButton.Available = actions;
            // Separa el estilo de las acciones; sin uno de los dos lados sobra
            shapeActionsSeparator.Available = actions && shape is not PixelateShape;
        }

        /// <summary>Lo seleccionado ha cambiado: los controles que dependen de ello se ponen al día.</summary>
        private void SelectedChanged() {
            UpdateTextControls();
            UpdateShapeBar();
        }
    }
}
