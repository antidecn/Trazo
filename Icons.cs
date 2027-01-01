using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Trazo {

    internal enum IconKind { Arrow, PathArrowStraight, PathArrowRounded, Line, Rectangle, Ellipse, Text, Pixelate, Picker, Undo, Ocr, Copy, Save, Close, Update, Help, Check, Guides, AddSeparator, Duplicate, Delete, LeftClick, RightClick }

    /// <summary>
    /// Iconos de la barra dibujados por código: nítidos a cualquier escala y sin archivos de recursos.
    /// Se diseñan en una cuadrícula de 24×24 y se escalan al tamaño pedido. Los trazos miden 2 y van en coordenadas
    /// enteras: a 24 px (la barra al 100 %) ocupan píxeles completos y no se emborronan.
    /// </summary>
    internal static class Icons {

        /// <summary>Iconos y texto claros sobre los fondos oscuros de Trazo.</summary>
        public static readonly Color LightInk = Color.FromArgb(240, 240, 240);
        /// <summary>Iconos y texto sobre lo elegido, que va en claro.</summary>
        public static readonly Color DarkInk = Color.FromArgb(28, 28, 30);

        /// <summary>Pinta en <see cref="DarkInk"/> un icono creado en <see cref="LightInk"/>, para lo elegido.</summary>
        public static void DrawDark(Graphics g, Image icon, Rectangle dest) {
            using var attrs = new ImageAttributes();
            attrs.SetColorMatrix(new ColorMatrix {
                Matrix00 = (float)DarkInk.R / LightInk.R,
                Matrix11 = (float)DarkInk.G / LightInk.G,
                Matrix22 = (float)DarkInk.B / LightInk.B,
            });
            g.DrawImage(icon, dest, 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, attrs);
        }

        /// <summary>Símbolo para la bandeja: en negro sobre la barra de tareas clara y en blanco sobre la oscura.</summary>
        public static Icon TrayIcon(int size, bool lightTaskbar) =>
            LoadIcon(lightTaskbar ? "TrazoTrayBlack.ico" : "TrazoTray.ico", size);

        /// <summary>
        /// Logotipo de Trazo (el nombre) de esa altura, sobre transparente. Se dibuja desde sus vectores
        /// (TrazoLogotipo.bin, que genera assets\build-assets.ps1), así queda nítido a cualquier escala.
        /// </summary>
        public static Bitmap Logotype(int height, Color color) {
            using GraphicsPath shape = LoadPath("TrazoLogotipo.bin");
            RectangleF b = shape.GetBounds();
            float scale = height / b.Height;
            var bmp = new Bitmap((int)Math.Ceiling(b.Width * scale), height);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.ScaleTransform(scale, scale);
            using var brush = new SolidBrush(color);
            g.FillPath(brush, shape);
            return bmp;
        }

        /// <summary>Trazado guardado como número de puntos y, por cada uno, x, y (float) y su tipo (byte).</summary>
        private static GraphicsPath LoadPath(string resource) {
            using Stream stream = typeof(Icons).Assembly.GetManifestResourceStream(resource)!;
            using var reader = new BinaryReader(stream);
            int count = reader.ReadInt32();
            var points = new PointF[count];
            var types = new byte[count];
            for (int i = 0; i < count; i++) {
                points[i] = new PointF(reader.ReadSingle(), reader.ReadSingle());
                types[i] = reader.ReadByte();
            }
            return new GraphicsPath(points, types, FillMode.Winding);
        }

        private static Icon LoadIcon(string resource, int size) {
            using Stream stream = typeof(Icons).Assembly.GetManifestResourceStream(resource)!;
            return new Icon(stream, size, size);
        }

        public static Bitmap Create(IconKind kind, int size, Color ink) {
            return Draw(size, g => {
                using var pen = new Pen(ink, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                using var brush = new SolidBrush(ink);

                switch (kind) {
                    case IconKind.Arrow:
                        g.DrawLine(pen, 5, 19, 15, 9);
                        g.FillPolygon(brush, new PointF[] { new(19.5f, 4.5f), new(10.5f, 7), new(17, 13.5f) });
                        break;

                    case IconKind.Line:
                        g.DrawLine(pen, 5, 19, 19, 5);
                        break;

                    case IconKind.PathArrowStraight:
                        g.DrawLines(pen, new PointF[] { new(4, 6), new(16, 6), new(16, 14) });
                        g.FillPolygon(brush, new PointF[] { new(16, 20.5f), new(11.5f, 13.5f), new(20.5f, 13.5f) });
                        break;

                    case IconKind.PathArrowRounded:
                        using (var path = new GraphicsPath()) {
                            path.AddLine(4, 6, 10, 6);
                            path.AddArc(4, 6, 12, 12, 270, 90);
                            path.AddLine(16, 12, 16, 14);
                            g.DrawPath(pen, path);
                        }
                        g.FillPolygon(brush, new PointF[] { new(16, 20.5f), new(11.5f, 13.5f), new(20.5f, 13.5f) });
                        break;

                    case IconKind.Pixelate:
                        // Cuadrícula de bloques con distintas intensidades
                        for (int row = 0; row < 3; row++) {
                            for (int col = 0; col < 3; col++) {
                                int alpha = (row + col) % 2 == 0 ? 255 : 110;
                                using var block = new SolidBrush(Color.FromArgb(alpha * ink.A / 255, ink));
                                g.FillRectangle(block, 4 + col * 5.5f, 4 + row * 5.5f, 5, 5);
                            }
                        }
                        break;

                    case IconKind.Rectangle:
                        g.DrawRectangle(pen, 4, 6, 16, 12);
                        break;

                    case IconKind.Ellipse:
                        g.DrawEllipse(pen, 4, 6, 16, 12);
                        break;

                    case IconKind.Text:
                        g.DrawLine(pen, 5, 5, 19, 5);
                        g.DrawLine(pen, 12, 5, 12, 19);
                        g.DrawLine(pen, 9, 19, 15, 19);
                        break;

                    case IconKind.Picker:
                        // Cuentagotas: bulbo arriba a la derecha, tope y tubo hueco en diagonal, como el resto de contornos
                        g.DrawLines(pen, new PointF[] { new(13, 8), new(5, 16), new(4, 20), new(8, 19), new(16, 11) });
                        g.DrawLine(pen, 11, 6, 18, 13);
                        pen.Width = 5;
                        g.DrawLine(pen, 16, 8, 18.5f, 5.5f);
                        break;

                    case IconKind.Undo:
                        g.DrawLine(pen, 4, 9, 15, 9);
                        g.DrawArc(pen, 10, 9, 10, 10, -90, 180);
                        g.DrawLine(pen, 15, 19, 9, 19);
                        g.DrawLines(pen, new PointF[] { new(8, 5), new(4, 9), new(8, 13) });
                        break;

                    case IconKind.Ocr:
                        // Esquinas de "escáner" con líneas de texto dentro
                        g.DrawLines(pen, new PointF[] { new(4, 9), new(4, 4), new(9, 4) });
                        g.DrawLines(pen, new PointF[] { new(15, 4), new(20, 4), new(20, 9) });
                        g.DrawLines(pen, new PointF[] { new(20, 15), new(20, 20), new(15, 20) });
                        g.DrawLines(pen, new PointF[] { new(9, 20), new(4, 20), new(4, 15) });
                        g.DrawLine(pen, 8, 10, 16, 10);
                        g.DrawLine(pen, 8, 14, 13.5f, 14);
                        break;

                    case IconKind.Copy:
                        // Portapapeles: no se confunde con las dos hojas de duplicar, que se ven a la vez en la otra barra
                        g.DrawLines(pen, new PointF[] { new(9, 5), new(5, 5), new(5, 20), new(19, 20), new(19, 5), new(15, 5) });
                        g.DrawRectangle(pen, 9, 3, 6, 4);
                        g.DrawLine(pen, 9, 12, 15, 12);
                        g.DrawLine(pen, 9, 16, 13, 16);
                        break;

                    case IconKind.Save:
                        g.DrawLine(pen, 12, 4, 12, 15);
                        g.DrawLines(pen, new PointF[] { new(8, 11), new(12, 15), new(16, 11) });
                        g.DrawLines(pen, new PointF[] { new(4, 15), new(4, 20), new(20, 20), new(20, 15) });
                        break;

                    case IconKind.Close:
                        g.DrawLine(pen, 6, 6, 18, 18);
                        g.DrawLine(pen, 18, 6, 6, 18);
                        break;

                    case IconKind.Guides:
                        // Imán en herradura (los elementos se "pegan" a las guías), con los polos marcados
                        using (var magnet = new GraphicsPath()) {
                            magnet.AddLine(4, 4, 4, 12);
                            magnet.AddArc(4, 4, 16, 16, 180, -180);
                            magnet.AddLine(20, 12, 20, 4);
                            magnet.AddLine(20, 4, 15, 4);
                            magnet.AddLine(15, 4, 15, 12);
                            magnet.AddArc(9, 9, 6, 6, 0, 180);
                            magnet.AddLine(9, 12, 9, 4);
                            magnet.CloseFigure();
                            g.DrawPath(pen, magnet);
                        }
                        g.DrawLine(pen, 4, 8, 9, 8);
                        g.DrawLine(pen, 15, 8, 20, 8);
                        break;

                    case IconKind.AddSeparator:
                        // Un separador vertical entre dos botones, con un + encima
                        g.DrawLine(pen, 12, 12, 12, 21);
                        g.DrawRectangle(pen, 3, 13, 5, 7);
                        g.DrawRectangle(pen, 16, 13, 5, 7);
                        g.DrawLine(pen, 12, 2, 12, 8);
                        g.DrawLine(pen, 9, 5, 15, 5);
                        break;

                    case IconKind.Duplicate:
                        // Dos hojas: la de delante tapa la esquina de la de detrás
                        g.DrawLines(pen, new PointF[] { new(15, 4), new(4, 4), new(4, 15) });
                        g.DrawRectangle(pen, 9, 9, 11, 11);
                        break;

                    case IconKind.Delete:
                        // Papelera: tapa con asa y cubo que se estrecha hacia abajo
                        g.DrawLine(pen, 4, 7, 20, 7);
                        g.DrawLines(pen, new PointF[] { new(9, 7), new(9, 4), new(15, 4), new(15, 7) });
                        g.DrawLines(pen, new PointF[] { new(6, 7), new(7, 20), new(17, 20), new(18, 7) });
                        break;

                    case IconKind.LeftClick:
                    case IconKind.RightClick:
                        // Ratón apagado con el botón que se pulsa encendido
                        using (var body = new GraphicsPath())
                        using (var faint = new Pen(Color.FromArgb(150, ink), 1.5f)) {
                            body.AddArc(5, 2, 14, 14, 180, 180);
                            body.AddArc(5, 8, 14, 14, 0, 180);
                            body.CloseFigure();
                            GraphicsState state = g.Save();
                            g.SetClip(new RectangleF(kind == IconKind.LeftClick ? 4 : 12, 1, 8, 10));
                            g.FillPath(brush, body);
                            g.Restore(state);
                            g.DrawPath(faint, body);
                            g.DrawLine(faint, 5, 11, 19, 11);
                            g.DrawLine(faint, 12, 2, 12, 11);
                        }
                        break;

                    case IconKind.Check:
                        g.DrawLines(pen, new PointF[] { new(5, 12.5f), new(10, 17.5f), new(19, 7) });
                        break;

                    case IconKind.Update:
                        // Dos flechas en círculo
                        g.DrawArc(pen, 5, 5, 14, 14, 200, 130);
                        g.DrawArc(pen, 5, 5, 14, 14, 20, 130);
                        g.FillPolygon(brush, new PointF[] { new(20.5f, 6.5f), new(20, 12.5f), new(14.5f, 10) });
                        g.FillPolygon(brush, new PointF[] { new(3.5f, 17.5f), new(4, 11.5f), new(9.5f, 14) });
                        break;

                    case IconKind.Help:
                        g.DrawEllipse(pen, 3.5f, 3.5f, 17, 17);
                        using (var path = new GraphicsPath()) {
                            path.AddArc(9, 7, 6, 6, 180, 270);
                            path.AddLine(12, 13, 12, 14.5f);
                            g.DrawPath(pen, path);
                        }
                        g.FillEllipse(brush, 10.8f, 16.3f, 2.4f, 2.4f);
                        break;
                }
            });
        }

        /// <summary>Rotulador en diagonal sobre una franja con el color del subrayador.</summary>
        public static Bitmap Highlighter(Color color, int size, bool onLight) => Draw(size, g => {
            Color ink = onLight ? DarkInk : LightInk;
            using (var band = new SolidBrush(color)) g.FillRectangle(band, 3, 17.5f, 18, 4.5f);
            if (onLight) {
                // Un color pastel no se distingue sin contorno
                using var outline = new Pen(ink, 1);
                g.DrawRectangle(outline, 3.5f, 17.5f, 17, 4);
            }
            using var pen = new Pen(ink, 2f) { LineJoin = LineJoin.Round };
            // Cuerpo y punta biselada, que apoya sobre la franja
            g.DrawPolygon(pen, new PointF[] { new(9.5f, 12.5f), new(17, 5), new(20, 8), new(12.5f, 15.5f) });
            using var tip = new SolidBrush(ink);
            g.FillPolygon(tip, new PointF[] { new(9.5f, 12.5f), new(12.5f, 15.5f), new(8.5f, 17.5f), new(7.5f, 16.5f) });
        });

        /// <summary>Cuadrado hueco con el color del borde, o tachado si no hay borde.</summary>
        public static Bitmap Stroke(Color? color, int size) => Draw(size, g => {
            using var outline = new Pen(Color.FromArgb(150, 150, 150), 1f);
            g.DrawRectangle(outline, 4.5f, 4.5f, 15, 15);
            g.DrawRectangle(outline, 8.5f, 8.5f, 7, 7);
            if (color is Color c) {
                using var pen = new Pen(c, 3f);
                g.DrawRectangle(pen, 6.5f, 6.5f, 11, 11);
            } else {
                // Sin borde: tachado, como el relleno sin color
                using var red = new Pen(Color.FromArgb(220, 40, 40), 2f);
                g.DrawLine(red, 5.5f, 18.5f, 18.5f, 5.5f);
            }
        });

        /// <summary>Cuadrado relleno con el color de fondo, o tachado si no hay relleno.</summary>
        public static Bitmap Fill(Color? color, int size) => Draw(size, g => {
            using var outline = new Pen(Color.FromArgb(150, 150, 150), 1f);
            if (color is Color c) {
                using var brush = new SolidBrush(c);
                g.FillRectangle(brush, 4, 4, 16, 16);
            } else {
                g.FillRectangle(Brushes.White, 4, 4, 16, 16);
                using var red = new Pen(Color.FromArgb(220, 40, 40), 2f);
                g.DrawLine(red, 5.5f, 18.5f, 18.5f, 5.5f);
            }
            g.DrawRectangle(outline, 4.5f, 4.5f, 15, 15);
        });

        /// <summary>Línea horizontal con el grosor indicado.</summary>
        public static Bitmap Line(float width, int size, Color ink) => Draw(size, g => {
            using var pen = new Pen(ink, Math.Min(width, 9f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, 5, 12, 19, 12);
        });

        /// <summary>Tres puntos en vertical en una imagen estrecha (el botón de personalizar la barra).</summary>
        public static Bitmap MoreDots(int size, Color ink) {
            var bmp = new Bitmap(Math.Max(4, size * 2 / 5), size);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(ink);
            float d = size * 3.4f / 24, step = size * 6f / 24, cx = bmp.Width / 2f, cy = size / 2f;
            for (int i = -1; i <= 1; i++) g.FillEllipse(brush, cx - d / 2, cy + i * step - d / 2, d, d);
            return bmp;
        }

        private static Bitmap Draw(int size, Action<Graphics> paint) {
            var bmp = new Bitmap(size, size);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.ScaleTransform(size / 24f, size / 24f);
            paint(g);
            return bmp;
        }
    }
}
