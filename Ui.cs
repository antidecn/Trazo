using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Trazo {

    /// <summary>Utilidades de dibujo y de ventanas compartidas por todas las pantallas de Trazo.</summary>
    internal static class Ui {

        /// <summary>Windows 11 pone él mismo esquinas redondeadas y borde a las ventanas; Windows 10, no.</summary>
        public static bool IsWindows11 { get; } = Environment.OSVersion.Version.Build >= 22000;

        /// <summary>Ventana con barra de título: oscura, del color del fondo y sin icono ni texto (siguen en la barra de tareas).</summary>
        public static void StyleDialog(IntPtr handle) {
            SetAttribute(handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
            SetAttribute(handle, NativeMethods.DWMWA_CAPTION_COLOR, ColorTranslator.ToWin32(SettingsForm.Back));
            SetAttribute(handle, NativeMethods.DWMWA_BORDER_COLOR, ColorTranslator.ToWin32(SettingsForm.Edge));
            NativeMethods.HideCaption(handle);
        }

        /// <summary>Ventana sin barra (menús, avisos, selector de color): esquinas redondeadas y borde gris fino.</summary>
        public static void StylePopup(IntPtr handle) {
            SetAttribute(handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, NativeMethods.DWMWCP_ROUND);
            SetAttribute(handle, NativeMethods.DWMWA_BORDER_COLOR, ColorTranslator.ToWin32(SettingsForm.Edge));
        }

        private static void SetAttribute(IntPtr handle, int attribute, int value) =>
            NativeMethods.DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));

        /// <summary>El borde que Windows 10 no pone a las ventanas sin barra.</summary>
        public static void DrawWindows10Border(Graphics g, Size size) {
            if (IsWindows11) return;
            using var pen = new Pen(SettingsForm.Edge);
            g.DrawRectangle(pen, 0, 0, size.Width - 1, size.Height - 1);
        }

        public static void OpenUrl(string url) {
            try {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            } catch (Exception) {
                // Sin programa asociado (por ejemplo, sin navegador predeterminado): no hay nada más que hacer
            }
        }

        /// <summary>Modo claro u oscuro de la barra de tareas (independiente del de las aplicaciones).</summary>
        public static bool IsTaskbarLight() {
            try {
                using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                // Sin el valor (Windows antiguos), la barra de tareas es oscura
                return key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
            } catch {
                return false;
            }
        }

        public static GraphicsPath RoundedRect(Rectangle r, int radius) => RoundedRect((RectangleF)r, radius);

        public static GraphicsPath RoundedRect(RectangleF r, float radius) {
            float d = radius * 2;
            var path = new GraphicsPath();
            if (d <= 0) {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>
        /// Rellena un rectángulo redondeado. Va medio píxel antes porque GDI+ centra las coordenadas en los píxeles: así el
        /// relleno cae en píxeles enteros y los bordes salen nítidos.
        /// </summary>
        public static void FillRounded(Graphics g, Rectangle r, float radius, Color color) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using GraphicsPath path = RoundedRect(new RectangleF(r.X - 0.5f, r.Y - 0.5f, r.Width, r.Height), radius);
            using var brush = new SolidBrush(color);
            g.FillPath(brush, path);
        }

        // Sombra de barras y tarjetas al 100 %: cae 4 px y se difumina en 10. Por dentro empieza algo antes del borde,
        // que es lo que asoma por abajo al estar desplazada
        private const int ShadowDrop = 4, ShadowBlur = 10, ShadowInset = 5;
        /// <summary>Opacidad de cada capa de la sombra, de fuera adentro: apiladas dan una caída suave.</summary>
        private static readonly int[] shadowLayers = ShadowLayers();

        private static int[] ShadowLayers() {
            var layers = new int[ShadowBlur + ShadowInset];
            double covered = 0;
            for (int i = 0; i < layers.Length; i++) {
                double distance = ShadowBlur - i;
                double target = 0.4 / (1 + Math.Exp(distance / 2.9));
                layers[i] = (int)Math.Round(255 * (1 - (1 - target) / (1 - covered)));
                covered = 1 - (1 - covered) * (1 - layers[i] / 255.0);
            }
            return layers;
        }

        /// <summary>Lo que ocupa una tarjeta con su sombra: lo que hay que repintar cuando aparece, se mueve o se va.</summary>
        public static Rectangle ShadowBounds(Rectangle card, float scale) {
            if (card.IsEmpty) return card;
            int reach = (int)Math.Ceiling((ShadowBlur + ShadowDrop) * scale) + 1;
            return Rectangle.Inflate(card, reach, reach);
        }

        /// <summary>Sombra suave debajo de una tarjeta: la separa de la captura sin necesidad de borde.</summary>
        public static void DrawShadow(Graphics g, Rectangle card, float radius, float scale) {
            if (!g.IsVisible(ShadowBounds(card, scale))) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var shadow = new RectangleF(card.X, card.Y + ShadowDrop * scale, card.Width, card.Height);
            for (int i = 0; i < shadowLayers.Length; i++) {
                float grow = (ShadowBlur - i) * scale;
                using GraphicsPath path = RoundedRect(RectangleF.Inflate(shadow, grow, grow), Math.Max(0, radius + grow));
                using var brush = new SolidBrush(Color.FromArgb(shadowLayers[i], 0, 0, 0));
                g.FillPath(brush, path);
            }
        }

        /// <summary>Brillo percibido de un color, de 0 a 255.</summary>
        public static int Luma(Color c) => Luma(c.R, c.G, c.B);

        public static int Luma(int r, int g, int b) => (r * 299 + g * 587 + b * 114) / 1000;

        /// <summary>
        /// Muestra de color redondeada, como las del selector de color: el borde es blanco y más grueso
        /// en la elegida, blanco fino al pasar por encima y apenas visible en las demás.
        /// </summary>
        public static void DrawSwatch(Graphics g, Rectangle rect, Color color, bool chosen, bool hover, float scale, int radius = 5) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using GraphicsPath path = RoundedRect(new RectangleF(rect.X + 0.5f, rect.Y + 0.5f, rect.Width - 1, rect.Height - 1), radius * scale);
            using (var b = new SolidBrush(color)) g.FillPath(b, path);
            Color ink = chosen || hover ? Color.White : Color.FromArgb(70, 255, 255, 255);
            using var pen = new Pen(ink, chosen ? 2f * scale : 1f);
            g.DrawPath(pen, path);
        }

        /// <summary>Código #RRGGBB de un color (sin transparencia).</summary>
        public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        /// <summary>Acepta RRGGBB o RGB, con o sin almohadilla.</summary>
        public static bool TryParseHex(string? text, out Color color) {
            color = Color.Empty;
            if (text == null) return false;
            string hex = text.Trim().TrimStart('#');
            if (hex.Length == 3) hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
            if (hex.Length != 6 || !int.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out int rgb)) return false;
            color = Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            return true;
        }
    }

    /// <summary>Ventana con barra de título y el aspecto oscuro de Trazo: configuración, atajos y mensajes.</summary>
    internal abstract class DarkDialog : Form {

        private readonly List<Font> fonts = new();
        /// <summary>
        /// El isotipo sin recuadro, como el de la bandeja: blanco o negro según el tema de la barra de tareas.
        /// En la barra de título no se ve (<see cref="Ui.StyleDialog"/> la deja sin icono ni título).
        /// </summary>
        private readonly Icon taskbarIcon;

        protected DarkDialog() {
            BackColor = SettingsForm.Back;
            ForeColor = SettingsForm.TextColor;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            taskbarIcon = Icons.TrayIcon(LogicalToDeviceUnits(32), Ui.IsTaskbarLight());
            Icon = taskbarIcon;
        }

        /// <summary>La fuente se libera con la ventana.</summary>
        protected Font Keep(Font font) {
            fonts.Add(font);
            return font;
        }

        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            Ui.StyleDialog(Handle);
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                foreach (Font f in fonts) f.Dispose();
                taskbarIcon.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Avisos con forma de tarjeta oscura: los de dentro de la captura y los de las ventanas flotantes
    /// (<see cref="Toast"/>) se miden y dibujan con el mismo código para que se vean iguales.
    /// </summary>
    internal sealed class CardStyle : IDisposable {

        public static readonly Color Back = Color.FromArgb(28, 28, 30);
        private static readonly Color OkGreen = Color.FromArgb(90, 200, 120);
        private static readonly Color FootGray = Color.FromArgb(150, 150, 150);
        private const TextFormatFlags BodyFlags =
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

        private readonly float scale;
        /// <summary>Texto de los avisos de una línea (y de otras etiquetas de la captura).</summary>
        public Font Label { get; }
        /// <summary>Códigos de color y medidas de la captura.</summary>
        public Font Data { get; }
        private readonly Font title, body, foot;

        public CardStyle(float scale) {
            this.scale = scale;
            Label = UiFont.Text(12f * scale, GraphicsUnit.Pixel);
            Data = UiFont.Data(12f * scale, GraphicsUnit.Pixel);
            title = UiFont.Title(13f * scale, GraphicsUnit.Pixel);
            body = UiFont.Text(13.5f * scale, GraphicsUnit.Pixel);
            foot = UiFont.Text(12f * scale, GraphicsUnit.Pixel);
        }

        private int Px(float logical) => (int)(logical * scale);
        private int Pad => Px(14);
        private int SwatchSize => Px(26);
        private int TitleHeight => Px(24);
        private int FootHeight => Px(20);

        /// <summary>Radio de las esquinas de los avisos de una línea y de la tarjeta del texto leído.</summary>
        public int MessageRadius => Px(8);
        public int OcrRadius => Px(10);

        /// <summary>Arriba y centrado en <paramref name="area"/>, el sitio de todos los avisos.</summary>
        public Rectangle TopCenter(Rectangle area, Size size) {
            int y = Math.Max(area.Top, Math.Min(area.Top + Px(16), area.Bottom - size.Height));
            return new Rectangle(area.Left + (area.Width - size.Width) / 2, y, size.Width, size.Height);
        }

        // ── Aviso de una línea, con una muestra de color opcional ──

        public Size MeasureMessage(string message, bool swatch) {
            Size text = TextRenderer.MeasureText(message, Label);
            int padY = Px(8);
            int width = text.Width + (swatch ? SwatchSize + Pad / 2 * 2 : 0) + Pad * 2;
            int height = Math.Max(text.Height, swatch ? SwatchSize : 0) + padY * 2;
            return new Size(width, height);
        }

        /// <summary>El contenido del aviso; la tarjeta la pinta quien lo muestra.</summary>
        public void DrawMessage(Graphics g, Rectangle r, string message, Color? swatch) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle textRect = r;
            if (swatch is Color c) {
                var box = new Rectangle(r.X + Pad, r.Y + (r.Height - SwatchSize) / 2, SwatchSize, SwatchSize);
                using (GraphicsPath path = Ui.RoundedRect(box, Px(5)))
                using (var fill = new SolidBrush(c))
                using (var border = new Pen(Color.FromArgb(200, 255, 255, 255), 1.5f)) {
                    g.FillPath(fill, path);
                    g.DrawPath(border, path);
                }
                textRect = Rectangle.FromLTRB(box.Right + Pad / 2, r.Y, r.Right - Pad / 2, r.Bottom);
            }
            TextRenderer.DrawText(g, message, Label, textRect, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        // ── Texto leído con el OCR ──

        public Size MeasureOcr(string text) {
            int width = Px(380);
            Size size = TextRenderer.MeasureText(text, body, new Size(width - Pad * 2, int.MaxValue), BodyFlags);
            return new Size(width, Pad + TitleHeight + Math.Min(size.Height, Px(260)) + Px(4) + FootHeight + Pad);
        }

        /// <summary>El contenido de la tarjeta del texto leído; la tarjeta la pinta quien la muestra.</summary>
        /// <param name="hint">A la derecha del pie (por ejemplo, cómo ocultar la tarjeta); null si no hace falta.</param>
        public void DrawOcr(Graphics g, Rectangle r, string text, string? hint) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var titleRect = new Rectangle(r.X + Pad, r.Y + Pad, r.Width - Pad * 2, TitleHeight);
            int iconSize = Px(16);
            using (Bitmap check = Icons.Create(IconKind.Check, iconSize, OkGreen)) {
                g.DrawImage(check, titleRect.X, titleRect.Y + (titleRect.Height - iconSize) / 2, iconSize, iconSize);
            }
            Rectangle titleText = Rectangle.FromLTRB(titleRect.X + iconSize + Px(4), titleRect.Y, titleRect.Right, titleRect.Bottom);
            TextRenderer.DrawText(g, "Texto copiado al portapapeles", title, titleText, Color.White, TextFormatFlags.Left | TextFormatFlags.Top);

            var footRect = new Rectangle(titleRect.Left, r.Bottom - Pad - FootHeight, titleRect.Width, FootHeight);
            var bodyRect = Rectangle.FromLTRB(titleRect.Left, titleRect.Bottom, titleRect.Right, footRect.Top - Px(4));
            TextRenderer.DrawText(g, text, body, bodyRect, Color.White, BodyFlags);

            int lines = text.Split('\n').Length;
            string summary = $"{lines} {(lines == 1 ? "línea" : "líneas")}, {text.Length} {(text.Length == 1 ? "carácter" : "caracteres")}";
            TextRenderer.DrawText(g, summary, foot, footRect, FootGray, TextFormatFlags.Left | TextFormatFlags.Bottom);
            if (hint != null) TextRenderer.DrawText(g, hint, foot, footRect, FootGray, TextFormatFlags.Right | TextFormatFlags.Bottom);
        }

        public void Dispose() {
            Label.Dispose();
            Data.Dispose();
            title.Dispose();
            body.Dispose();
            foot.Dispose();
        }
    }
}
