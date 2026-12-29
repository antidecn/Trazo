namespace Trazo {

    /// <summary>
    /// Lo que hace que la primera captura tras encender el ordenador responda como las demás.
    /// </summary>
    internal sealed partial class CaptureOverlay {

        /// <summary>
        /// Ensaya una captura pequeña sin mostrarla: .NET compila cada función la primera vez que se usa y, recién
        /// encendido el ordenador, eso retrasaba la primera captura. No toca la pantalla, el foco ni el portapapeles.
        /// </summary>
        public static void WarmUp(AppSettings settings) {
            try {
                var bounds = new Rectangle(0, 0, 800, 600);
                using var overlay = new CaptureOverlay(new Bitmap(bounds.Width, bounds.Height), bounds, settings);
                using var canvas = new Bitmap(bounds.Width, bounds.Height);

                // Antes de elegir la zona: el recordatorio y la lupa
                overlay.mouse = new Point(50, 50);
                overlay.UpdateHint();
                overlay.DrawToBitmap(canvas, bounds);

                // Con la zona elegida y un elemento seleccionado: las barras, el marco y los tiradores
                overlay.selection = new Rectangle(100, 100, 600, 300);
                var shape = new RectangleShape { Start = new Point(200, 200), End = new Point(400, 300) };
                overlay.shapes.Add(shape);
                overlay.selected = shape;
                overlay.EnterEditing();
                overlay.DrawToBitmap(canvas, bounds);
                foreach (ToolStrip bar in new[] { overlay.toolbar, overlay.guidesBar, overlay.shapeBar }) {
                    bar.DrawToBitmap(canvas, new Rectangle(Point.Empty, bar.Size));
                }

                overlay.RenderOutput().Dispose();
                // Solo lo consulta: así ya está cargado al copiar por primera vez
                Clipboard.ContainsImage();
            } catch (Exception) {
                // Es solo una ayuda: si falla, la primera captura tarda un poco más
            }
        }

        /// <summary>
        /// Trae la ventana al frente con el teclado. Si desde que se pulsó el atajo ha habido otra pulsación en otra
        /// aplicación (basta con que la captura tarde un poco), Windows se niega a cambiar el foco y Ctrl+C iría a parar
        /// a esa aplicación: una entrada vacía propia le devuelve el permiso a Trazo.
        /// </summary>
        private void TakeFocus() {
            Activate();
            if (NativeMethods.GetForegroundWindow() == Handle) return;
            NativeMethods.SendEmptyInput();
            Activate();
        }
    }
}
