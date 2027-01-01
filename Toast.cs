using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Trazo {

    /// <summary>
    /// Aviso que sobrevive al cierre de la captura (color copiado, texto leído), arriba y centrado en la pantalla.
    /// No roba el foco, no recibe clics y se cierra solo. Solo hay uno a la vez: el nuevo sustituye al anterior.
    /// Es una ventana con transparencia por píxel: la tarjeta se compone en una imagen con las esquinas suavizadas
    /// y Windows la muestra tal cual, sin dientes en el borde. Entra bajando desde un poco más arriba mientras aparece
    /// y se va subiendo mientras se desvanece, como la barra al personalizarla.
    /// </summary>
    internal sealed class Toast : Form {

        private const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

        private static Toast? current;

        /// <summary>La tarjeta ya compuesta, con su sombra y su transparencia.</summary>
        private readonly Bitmap image;
        /// <summary>Opacidad de toda la tarjeta (255 = opaca).</summary>
        private readonly byte opacity;
        private readonly System.Windows.Forms.Timer closeTimer = new();

        // La imagen, ya preparada para Windows: cada fotograma de la animación solo cambia la posición y la opacidad
        private IntPtr memory, bitmap, previousBitmap;
        /// <summary>Sitio final de la tarjeta; al entrar y al salir está más arriba.</summary>
        private Point target;
        private readonly FrameLoop frames;
        private readonly System.Diagnostics.Stopwatch clock = new();
        private bool leaving;

        /// <summary>Lo que sube la tarjeta respecto a su sitio al entrar y al salir.</summary>
        private int Rise => (int)Math.Round(14 * DeviceDpi / 96f);

        public static void ShowMessage(string message, Point near, Color? swatch = null) =>
            new Toast(near, s => s.MeasureMessage(message, swatch != null), s => s.MessageRadius, 2500, 235,
                (g, s, r) => s.DrawMessage(g, r, message, swatch)).ShowAlone();

        public static void ShowOcr(string text, Point near) =>
            // Más tiempo cuanto más largo es el texto; casi opaca para que lo de debajo no se mezcle con él
            new Toast(near, s => s.MeasureOcr(text), s => s.OcrRadius, Math.Max(3500, Math.Min(8000, 2500 + text.Length * 25)), 250,
                (g, s, r) => s.DrawOcr(g, r, text, null)).ShowAlone();

        /// <summary>Cierra el aviso visible, si lo hay. Devuelve true si había uno.</summary>
        public static bool CloseCurrent() {
            Toast? toast = current;
            current = null;
            if (toast == null || toast.IsDisposed) return false;
            toast.Close();
            return true;
        }

        private Toast(Point near, Func<CardStyle, Size> measure, Func<CardStyle, int> radius, int visibleMs, byte opacity,
                      Action<Graphics, CardStyle, Rectangle> paint) {
            this.opacity = opacity;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;

            float scale = DeviceDpi / 96f;
            using var style = new CardStyle(scale);
            Rectangle card = style.TopCenter(Screen.FromPoint(near).Bounds, measure(style));
            Bounds = Ui.ShadowBounds(card, scale);
            target = Location;
            card.Offset(-Left, -Top);
            image = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(image))
            using (Bitmap content = Compose(style, card.Size, radius(style), paint)) {
                Ui.DrawShadow(g, card, radius(style), scale);
                g.DrawImage(content, card);
            }

            frames = new FrameLoop(this, "Trazo: animación del aviso", AnimationFrame);
            closeTimer.Interval = visibleMs;
            closeTimer.Tick += (_, _) => Dismiss();
        }

        /// <summary>
        /// La tarjeta se pinta sobre su color de fondo, opaco (el texto que pinta Windows no respeta la transparencia),
        /// y después toma la transparencia de su forma redondeada, suavizada.
        /// </summary>
        private static Bitmap Compose(CardStyle style, Size size, int radius, Action<Graphics, CardStyle, Rectangle> paint) {
            var r = new Rectangle(Point.Empty, size);
            var card = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(card)) {
                g.Clear(CardStyle.Back);
                paint(g, style, r);
            }

            // La forma se pinta a 4 veces su tamaño y se reduce: la curva de las esquinas sale mucho más suave
            // que con el suavizado normal, que en un borde tan fino deja escalones
            const int Supersample = 4;
            using var shape = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
            using (var big = new Bitmap(r.Width * Supersample, r.Height * Supersample, PixelFormat.Format32bppArgb)) {
                using (Graphics g = Graphics.FromImage(big))
                using (GraphicsPath path = Ui.RoundedRect(r, radius)) {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.ScaleTransform(Supersample, Supersample);
                    g.FillPath(Brushes.White, path);
                }
                using Graphics small = Graphics.FromImage(shape);
                small.InterpolationMode = InterpolationMode.HighQualityBilinear;
                small.PixelOffsetMode = PixelOffsetMode.HighQuality;
                small.DrawImage(big, r);
            }

            BitmapData cardData = card.LockBits(r, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            BitmapData shapeData = shape.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try {
                var row = new int[r.Width];
                var alpha = new int[r.Width];
                for (int y = 0; y < r.Height; y++) {
                    System.Runtime.InteropServices.Marshal.Copy(cardData.Scan0 + y * cardData.Stride, row, 0, r.Width);
                    System.Runtime.InteropServices.Marshal.Copy(shapeData.Scan0 + y * shapeData.Stride, alpha, 0, r.Width);
                    for (int x = 0; x < r.Width; x++) row[x] = (row[x] & 0x00FFFFFF) | (alpha[x] & unchecked((int)0xFF000000));
                    System.Runtime.InteropServices.Marshal.Copy(row, 0, cardData.Scan0 + y * cardData.Stride, r.Width);
                }
            } finally {
                card.UnlockBits(cardData);
                shape.UnlockBits(shapeData);
            }
            return card;
        }

        private void ShowAlone() {
            CloseCurrent();
            current = this;
            Show();
            // Entra; al terminar de entrar empieza a contar el tiempo que se queda
            clock.Restart();
            frames.Start();
        }

        /// <summary>Se va: sube y se desvanece, y al terminar se cierra.</summary>
        private void Dismiss() {
            closeTimer.Stop();
            leaving = true;
            clock.Restart();
            frames.Start();
        }

        private void AnimationFrame() {
            double p = Math.Min(1, clock.Elapsed.TotalMilliseconds / FrameLoop.DurationMs);
            double eased = FrameLoop.EaseOut(p);
            Present(leaving ? 1 - eased : eased);
            if (p < 1) return;
            frames.Stop();
            if (leaving) Close();
            else closeTimer.Start();
        }

        /// <summary>
        /// Muestra la tarjeta en un punto de la animación: 0 = más arriba e invisible, 1 = en su sitio y con su opacidad.
        /// </summary>
        private void Present(double shown) {
            IntPtr screen = NativeMethods.GetDC(IntPtr.Zero);
            try {
                var position = new NativeMethods.NativePoint { X = target.X, Y = target.Y - (int)Math.Round(Rise * (1 - shown)) };
                var size = new NativeMethods.NativeSize { Width = image.Width, Height = image.Height };
                var origin = new NativeMethods.NativePoint();
                // AC_SRC_OVER con la transparencia de cada píxel (AC_SRC_ALPHA) y la opacidad de toda la tarjeta
                var blend = new NativeMethods.BlendFunction { BlendOp = 0, SourceConstantAlpha = (byte)Math.Round(opacity * shown), AlphaFormat = 1 };
                NativeMethods.UpdateLayeredWindow(Handle, screen, ref position, ref size, memory, ref origin, 0, ref blend, NativeMethods.ULW_ALPHA);
            } finally {
                NativeMethods.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams {
            get {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | NativeMethods.WS_EX_LAYERED;
                return cp;
            }
        }

        /// <summary>Prepara la imagen para Windows antes de mostrar la ventana: aparece ya pintada, aunque aún invisible.</summary>
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            IntPtr screen = NativeMethods.GetDC(IntPtr.Zero);
            memory = NativeMethods.CreateCompatibleDC(screen);
            NativeMethods.ReleaseDC(IntPtr.Zero, screen);
            bitmap = image.GetHbitmap(Color.FromArgb(0));
            previousBitmap = NativeMethods.SelectObject(memory, bitmap);
            Present(0);
        }

        protected override void OnFormClosed(FormClosedEventArgs e) {
            if (current == this) current = null;
            frames.Stop();
            closeTimer.Dispose();
            if (memory != IntPtr.Zero) {
                NativeMethods.SelectObject(memory, previousBitmap);
                NativeMethods.DeleteObject(bitmap);
                NativeMethods.DeleteDC(memory);
                memory = IntPtr.Zero;
            }
            image.Dispose();
            base.OnFormClosed(e);
            Dispose();
        }
    }
}
