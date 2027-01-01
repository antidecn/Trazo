using System.Drawing.Drawing2D;

namespace Trazo {

    /// <summary>
    /// Teclas dibujadas como teclas: gris oscuro, borde fino y una sombra debajo. Las usan la ventana de atajos y el
    /// recordatorio de la captura, para que se vean iguales. En el texto de las teclas, "+" une las que se pulsan a la
    /// vez y "|" separa alternativas ("Ctrl+C|Intro"). Los gestos del ratón ("Doble clic") no son teclas: llevan un ratón con
    /// el botón que se pulsa encendido y su nombre.
    /// </summary>
    internal sealed class KeyCaps {

        private readonly Font font;
        private readonly float scale;

        public KeyCaps(Font font, float scale) {
            this.font = font;
            this.scale = scale;
        }

        private int Px(float logical) => (int)Math.Round(logical * scale);

        public int Height => Px(22);
        private int Pad => Px(10);
        private int Gap => Px(7);
        private int MouseSize => Px(18);
        private int MouseGap => Px(4);

        private static IEnumerable<string[]> Alternatives(string keys) => keys.Split('|').Select(a => a.Split('+'));

        private int Measure(string text) {
            // Sin un lienzo, MeasureText añade un margen aunque se le pida NoPadding
            using Graphics screen = Graphics.FromHwnd(IntPtr.Zero);
            return TextRenderer.MeasureText(screen, text, font, Size.Empty, TextFormatFlags.NoPadding).Width;
        }

        private static bool IsMouseGesture(string key) => key.IndexOf("clic", StringComparison.OrdinalIgnoreCase) >= 0;

        private int KeyWidth(string key) => IsMouseGesture(key) ? MouseSize + MouseGap + Measure(key) : Math.Max(Height, Measure(key) + Pad * 2);

        /// <summary>Lo que ocupan a lo ancho todas las teclas, con sus "+" y sus "o".</summary>
        public int Width(string keys) {
            int width = 0;
            bool first = true;
            foreach (string[] alternative in Alternatives(keys)) {
                if (!first) width += Measure("o") + Gap * 2;
                first = false;
                for (int i = 0; i < alternative.Length; i++) {
                    if (i > 0) width += Measure("+") + Gap * 2;
                    width += KeyWidth(alternative[i]);
                }
            }
            return width;
        }

        /// <summary>Las teclas, desde <paramref name="x"/> y con su parte de arriba en <paramref name="y"/>.</summary>
        public void Draw(Graphics g, string keys, int x, int y) {
            bool first = true;
            foreach (string[] alternative in Alternatives(keys)) {
                if (!first) x = DrawSeparator(g, "o", x, y);
                first = false;
                for (int i = 0; i < alternative.Length; i++) {
                    if (i > 0) x = DrawSeparator(g, "+", x, y);
                    var cap = new Rectangle(x, y, KeyWidth(alternative[i]), Height);
                    Rectangle text = cap;
                    if (IsMouseGesture(alternative[i])) {
                        DrawMouse(g, alternative[i], cap);
                        text = Rectangle.FromLTRB(cap.X + MouseSize + MouseGap, cap.Y, cap.Right, cap.Bottom);
                    } else {
                        DrawCap(g, cap);
                    }
                    TextRenderer.DrawText(g, alternative[i], font, text, SettingsForm.TextColor,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                    x = cap.Right;
                }
            }
        }

        private void DrawMouse(Graphics g, string gesture, Rectangle cap) {
            bool right = gesture.IndexOf("derecho", StringComparison.OrdinalIgnoreCase) >= 0;
            using Bitmap mouse = Icons.Create(right ? IconKind.RightClick : IconKind.LeftClick, MouseSize, SettingsForm.TextColor);
            g.DrawImage(mouse, cap.X, cap.Y + (cap.Height - MouseSize) / 2, MouseSize, MouseSize);
        }

        /// <summary>El fondo de una tecla: gris oscuro, borde fino y sombra debajo.</summary>
        private void DrawCap(Graphics g, Rectangle cap) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(cap.X + 0.5f, cap.Y + 0.5f, cap.Width - 1, cap.Height - 1);
            float radius = 5 * scale;
            using (GraphicsPath path = Ui.RoundedRect(r, radius)) {
                using var fill = new SolidBrush(SettingsForm.Surface);
                g.FillPath(fill, path);
                using var edge = new Pen(SettingsForm.Edge);
                g.DrawPath(edge, path);
            }
            // Sombra inferior: aspecto de tecla
            using var shadow = new Pen(Color.FromArgb(90, 0, 0, 0), 1.5f);
            g.DrawLine(shadow, r.Left + radius, r.Bottom + 0.75f, r.Right - radius, r.Bottom + 0.75f);
        }

        private int DrawSeparator(Graphics g, string text, int x, int y) {
            x += Gap;
            int width = Measure(text);
            TextRenderer.DrawText(g, text, font, new Rectangle(x, y, width, Height), SettingsForm.SubText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            return x + width + Gap;
        }
    }
}
