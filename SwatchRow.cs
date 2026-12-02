namespace Trazo {

    /// <summary>
    /// Fila de muestras de color dentro de un desplegable, con el mismo aspecto que las del selector de color.
    /// La última es editable y lleva un lápiz dentro. Al hacer clic en una se avisa con su posición y se cierra el desplegable.
    /// </summary>
    internal sealed class SwatchRow : ToolStripItem {

        public event Action<int>? Picked;

        private Color[] colors = Array.Empty<Color>();
        private int chosen = -1;
        private int hover = -1;
        private Bitmap? pencil;

        public void SetColors(Color[] colors, int chosen) {
            this.colors = colors;
            this.chosen = chosen;
            // Lápiz oscuro sobre colores claros y claro sobre oscuros, para que se vea siempre
            pencil?.Dispose();
            pencil = colors.Length == 0 ? null
                : Icons.Create(IconKind.Pencil, Px(16), Ui.Luma(colors[colors.Length - 1]) > 140 ? Color.FromArgb(40, 40, 40) : Color.White);
            Invalidate();
        }

        protected override void Dispose(bool disposing) {
            if (disposing) pencil?.Dispose();
            base.Dispose(disposing);
        }

        private float Scale => (Owner?.DeviceDpi ?? 96) / 96f;
        private int Px(float logical) => (int)Math.Round(logical * Scale);
        private int SwatchSize => Px(22);
        private int Gap => Px(6);

        public override Size GetPreferredSize(Size constrainingSize) =>
            new(colors.Length * (SwatchSize + Gap) - Gap + Px(14) * 2, SwatchSize + Px(8) * 2);

        /// <summary>Muestras centradas en la fila.</summary>
        private Rectangle SwatchBounds(int i) {
            int total = colors.Length * (SwatchSize + Gap) - Gap;
            int x = (Width - total) / 2 + i * (SwatchSize + Gap);
            return new Rectangle(x, (Height - SwatchSize) / 2, SwatchSize, SwatchSize);
        }

        private int SwatchAt(Point p) {
            for (int i = 0; i < colors.Length; i++) {
                if (SwatchBounds(i).Contains(p)) return i;
            }
            return -1;
        }

        protected override void OnPaint(PaintEventArgs e) {
            for (int i = 0; i < colors.Length; i++) {
                Ui.DrawSwatch(e.Graphics, SwatchBounds(i), colors[i], i == chosen, i == hover, Scale);
            }
            if (pencil != null) {
                Rectangle last = SwatchBounds(colors.Length - 1);
                e.Graphics.DrawImageUnscaled(pencil, last.X + (last.Width - pencil.Width) / 2, last.Y + (last.Height - pencil.Height) / 2);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            int i = SwatchAt(e.Location);
            if (i == hover) return;
            hover = i;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);
            hover = -1;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            int i = SwatchAt(e.Location);
            if (i < 0) return;
            (Owner as ToolStripDropDown)?.Close(ToolStripDropDownCloseReason.ItemClicked);
            Picked?.Invoke(i);
        }
    }
}
