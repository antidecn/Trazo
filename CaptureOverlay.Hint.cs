using System.Drawing.Drawing2D;

namespace Trazo {

    /// <summary>
    /// Recordatorio de qué se puede hacer antes de elegir la zona: una tarjeta oscura abajo y centrada en el monitor
    /// del ratón, con cada acción y sus teclas, dibujadas como en la ventana de atajos. Si el ratón se acerca, se aparta
    /// arriba. Desaparece al empezar a elegir la zona y, como se pinta sobre la captura, nunca sale en la imagen.
    /// </summary>
    internal sealed partial class CaptureOverlay {

        private static readonly (string keys, string action)[] HintItems = {
            ("Clic izquierdo", "capturar"),
            ("Clic derecho", "leer texto"),
            ("Ctrl+C", "copiar el color"),
        };
        private const TextFormatFlags HintText = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        /// <summary>Dónde se ve el recordatorio; vacío si no se ve.</summary>
        private Rectangle hintRect;

        // Teclas como las de la ventana de atajos; se crean la primera vez que se pintan
        private Font? hintKeyFont;
        private KeyCaps? hintKeys;

        private KeyCaps HintKeys => hintKeys ??= new KeyCaps(hintKeyFont = UiFont.Text(8.5f * 96f / 72f * scale, GraphicsUnit.Pixel), scale);

        private bool ShowHint => phase == Phase.Selecting && selectStart == null && !ocrRunning && !customizing;

        /// <summary>Lo coloca (o lo quita) según la fase y la posición del ratón.</summary>
        private void UpdateHint() {
            Rectangle target = ShowHint ? HintBounds() : Rectangle.Empty;
            if (target == hintRect) return;
            Invalidate(hintRect);
            hintRect = target;
            Invalidate(hintRect);
        }

        private Rectangle HintBounds() {
            Point cursor = PointToClient(Cursor.Position);
            Rectangle area = ScreenAreaFor(new Rectangle(cursor, new Size(1, 1)));
            Size size = LayoutHint(Point.Empty, draw: null);
            int x = area.Left + (area.Width - size.Width) / 2;
            var bottom = new Rectangle(x, area.Bottom - size.Height - S(28), size.Width, size.Height);
            if (!Rectangle.Inflate(bottom, S(48), S(48)).Contains(cursor)) return bottom;
            // Debajo de donde salen los avisos, para no taparlos
            return new Rectangle(x, area.Top + S(72), size.Width, size.Height);
        }

        /// <summary>
        /// Coloca las piezas desde <paramref name="origin"/> (la esquina de la tarjeta) y, si se pide, las pinta:
        /// las teclas y, a su derecha, la acción. Devuelve el tamaño de la tarjeta: así medir y pintar no pueden ir por separado.
        /// </summary>
        private Size LayoutHint(Point origin, Action<Point, string, Point, string>? draw) {
            int pad = S(12), keyGap = S(8), itemGap = S(20);
            KeyCaps keys = HintKeys;
            int lineHeight = TextRenderer.MeasureText(" ", cards.Label, Size.Empty, HintText).Height;
            int x = origin.X + pad, top = origin.Y + pad;
            foreach ((string keyText, string action) in HintItems) {
                var actionAt = new Point(x + keys.Width(keyText) + keyGap, top + (keys.Height - lineHeight) / 2);
                draw?.Invoke(new Point(x, top), keyText, actionAt, action);
                x = actionAt.X + TextRenderer.MeasureText(action, cards.Label, Size.Empty, HintText).Width + itemGap;
            }
            return new Size(x - itemGap + pad - origin.X, keys.Height + pad * 2);
        }

        private void DrawHint(Graphics g) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath card = Ui.RoundedRect(new Rectangle(hintRect.X, hintRect.Y, hintRect.Width - 1, hintRect.Height - 1), S(10)))
            using (var back = new SolidBrush(CardBack))
            using (var edge = new Pen(GlassEdge, 1)) {
                g.FillPath(back, card);
                g.DrawPath(edge, card);
            }
            KeyCaps keys = HintKeys;
            LayoutHint(hintRect.Location, (keysAt, keyText, actionAt, action) => {
                keys.Draw(g, keyText, keysAt.X, keysAt.Y);
                TextRenderer.DrawText(g, action, cards.Label, actionAt, TipSubText, HintText);
            });
        }
    }
}
