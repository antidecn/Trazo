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
        /// <summary>Su tamaño, que no cambia: se mide una vez y no en cada movimiento del ratón.</summary>
        private Size? hintSize;

        // Teclas como las de la ventana de atajos; se crean la primera vez que se pintan
        private KeyCaps? hintKeys;

        private KeyCaps HintKeys => hintKeys ??= new KeyCaps(cards.Label, scale);

        private bool ShowHint => phase == Phase.Selecting && selectStart == null && !ocrRunning && !customizing;

        /// <summary>Hueco entre una acción y la siguiente, con una línea en medio: cada una se lee con su gesto.</summary>
        private int HintItemGap => S(32);

        /// <summary>Lo coloca (o lo quita) según la fase y la posición del ratón.</summary>
        private void UpdateHint() {
            Rectangle target = ShowHint ? HintBounds() : Rectangle.Empty;
            if (target == hintRect) return;
            Invalidate(Ui.ShadowBounds(hintRect, scale));
            hintRect = target;
            Invalidate(Ui.ShadowBounds(hintRect, scale));
        }

        private Rectangle HintBounds() {
            Point cursor = PointToClient(Cursor.Position);
            Rectangle area = ScreenAreaFor(new Rectangle(cursor, new Size(1, 1)));
            Size size = hintSize ??= LayoutHint(Point.Empty, draw: null);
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
            int pad = S(12), keyGap = S(8);
            KeyCaps keys = HintKeys;
            int x = origin.X + pad, top = origin.Y + pad;
            foreach ((string keyText, string action) in HintItems) {
                var actionAt = new Point(x + keys.Width(keyText) + keyGap, top);
                draw?.Invoke(new Point(x, top), keyText, actionAt, action);
                x = actionAt.X + TextRenderer.MeasureText(action, cards.Label, Size.Empty, HintText).Width + HintItemGap;
            }
            return new Size(x - HintItemGap + pad - origin.X, keys.Height + pad * 2);
        }

        private void DrawHint(Graphics g) {
            DrawCard(g, hintRect, S(10));
            KeyCaps keys = HintKeys;
            LayoutHint(hintRect.Location, (keysAt, keyText, actionAt, action) => {
                if (keyText != HintItems[0].keys) DrawSeparatorLine(g, keysAt.X - HintItemGap / 2, keysAt.Y, keys.Height, 1);
                keys.Draw(g, keyText, keysAt.X, keysAt.Y);
                // Centrada en el alto de las teclas, como sus letras: así comparten la línea base
                var actionRect = Rectangle.FromLTRB(actionAt.X, actionAt.Y, hintRect.Right, actionAt.Y + keys.Height);
                TextRenderer.DrawText(g, action, cards.Label, actionRect, TipSubText, HintText | TextFormatFlags.VerticalCenter);
            });
        }
    }
}
