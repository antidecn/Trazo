using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.System.UserProfile;

namespace Trazo {

    /// <summary>
    /// Reconocimiento de texto con el motor OCR integrado en Windows 10/11.
    /// Usa los idiomas instalados en Windows; no necesita archivos de datos propios.
    /// </summary>
    internal static class OcrService {

        /// <remarks>
        /// Todo se hace fuera del hilo de la ventana: preparar la imagen (ampliarla y pasarla a gris) lleva
        /// su tiempo en zonas grandes y la captura se quedaría congelada.
        /// El motor se crea en cada lectura y no se guarda: crearlo apenas tarda unos milisegundos
        /// y así su memoria se libera al cerrar la captura en lugar de quedarse en reposo.
        /// </remarks>
        public static Task<string> RecognizeAsync(Bitmap source) => Task.Run(() => Recognize(source));

        private static async Task<string> Recognize(Bitmap source) {
            List<OcrEngine> engines = CreateEngines();
            Analysis analysis = Analyze(source);

            // Primera pasada con una ampliación pensada para la letra habitual de pantalla
            float scale = ClampScale(source, InitialScale);
            List<LineBox> lines = await RecognizeAt(engines, source, scale, analysis.Main);

            // El motor acierta más con letras de unos 30-40 píxeles de alto: si la que ha encontrado
            // queda lejos de eso (letra muy pequeña o muy grande), se repite con la ampliación justa
            double height = MedianLineHeight(lines) * scale;
            if (height > 0 && (height < TargetLineHeight * 0.7 || height > TargetLineHeight * 1.8)) {
                float better = ClampScale(source, scale * (float)(TargetLineHeight / height));
                if (Math.Abs(better / scale - 1) > 0.2f) {
                    List<LineBox> second = await RecognizeAt(engines, source, better, analysis.Main);
                    if (second.Count > 0) {
                        lines = second;
                        scale = better;
                    }
                }
            }

            // Zona con partes claras y oscuras: cada parte se lee con su propio ajuste de tono
            // y de cada lectura se queda el texto que cae en su parte
            if (analysis.Other is Tone other) {
                List<LineBox> extra = await RecognizeAt(engines, source, scale, other);
                return JoinRegions(
                    lines.Where(l => analysis.IsDark(l) == analysis.Main.Invert).ToList(),
                    extra.Where(l => analysis.IsDark(l) == other.Invert).ToList());
            }
            return JoinParagraphs(lines);
        }

        // ───────────────────────────── Motores e idiomas ─────────────────────────────

        /// <summary>
        /// Motor del idioma principal y, si en Windows hay idiomas con otra escritura (cirílico, griego, chino…),
        /// uno por cada una: el del idioma principal leería ese texto como letras latinas sin sentido.
        /// </summary>
        private static List<OcrEngine> CreateEngines() {
            OcrEngine main = OcrEngine.TryCreateFromUserProfileLanguages()
                ?? OcrEngine.TryCreateFromLanguage(new Language("es-ES"))
                ?? OcrEngine.TryCreateFromLanguage(new Language("en-US"))
                ?? throw new InvalidOperationException(
                    "No hay ningún idioma de OCR instalado en Windows.\n" +
                    "Instálalo en Configuración > Hora e idioma > Idioma y región.");

            var engines = new List<OcrEngine> { main };
            var scripts = new HashSet<string> { main.RecognizerLanguage.Script };
            foreach (string tag in GlobalizationPreferences.Languages) {
                var language = new Language(tag);
                if (!OcrEngine.IsLanguageSupported(language) || !scripts.Add(language.Script)) continue;
                if (OcrEngine.TryCreateFromLanguage(language) is OcrEngine engine) engines.Add(engine);
            }
            return engines;
        }

        /// <summary>
        /// Lee la imagen preparada con cada motor y se queda con el que reconoce claramente más letras;
        /// si no hay una diferencia clara, con el del idioma principal.
        /// </summary>
        private static async Task<List<LineBox>> RecognizeAt(List<OcrEngine> engines, Bitmap source, float scale, Tone tone) {
            using SoftwareBitmap bitmap = Prepare(source, scale, tone);
            int margin = Margin(scale);
            List<LineBox>? best = null;
            int bestLetters = 0;
            foreach (OcrEngine engine in engines) {
                OcrResult result = await engine.RecognizeAsync(bitmap);
                var lines = result.Lines.Where(l => l.Words.Count > 0).Select(l => new LineBox(l, margin, scale)).ToList();
                int letters = lines.Sum(l => l.Text.Count(char.IsLetter));
                if (best == null || letters > bestLetters * 1.2) {
                    best = lines;
                    bestLetters = letters;
                }
            }
            return best!;
        }

        // ───────────────────────────── Unión de renglones ─────────────────────────────

        /// <summary>Texto de cada parte (clara y oscura), empezando por la que está más arriba (o más a la izquierda).</summary>
        private static string JoinRegions(params List<LineBox>[] regions) =>
            string.Join(Environment.NewLine, regions
                .Where(r => r.Count > 0)
                .OrderBy(r => r[0].Top).ThenBy(r => r[0].Left)
                .Select(JoinParagraphs));

        /// <summary>
        /// El motor devuelve una línea por cada renglón visual, así que un párrafo que en pantalla
        /// ocupa varios renglones saldría partido. Se unen los renglones que, por su posición,
        /// son continuación del anterior; los títulos, listas y líneas sueltas se mantienen aparte.
        /// </summary>
        private static string JoinParagraphs(List<LineBox> lines) {
            var sb = new StringBuilder();
            LineBox? prev = null;

            foreach (LineBox box in lines) {
                if (prev == null) {
                    sb.Append(box.Text);
                } else if (Continues(prev, box)) {
                    // Palabra cortada con guion al final del renglón: se recompone
                    string done = sb.ToString();
                    if (done.Length >= 2 && done[done.Length - 1] == '-' && char.IsLetter(done[done.Length - 2]) && char.IsLower(box.Text[0])) {
                        sb.Length--;
                    } else {
                        sb.Append(' ');
                    }
                    sb.Append(box.Text);
                } else {
                    sb.Append(Environment.NewLine).Append(box.Text);
                }
                prev = box;
            }
            return sb.ToString();
        }

        private static bool Continues(LineBox prev, LineBox next) {
            double h = Math.Max(prev.Height, next.Height);

            // Tamaño de letra parecido (un título no se une con el texto que le sigue)
            if (Math.Min(prev.Height, next.Height) < h * 0.75) return false;

            // Justo debajo, sin el hueco que separa párrafos
            double gap = next.Top - prev.Bottom;
            if (gap < -h * 0.3 || gap > h * 0.75) return false;

            // Mismo margen izquierdo (se admite sangría en la primera línea del párrafo)
            double indent = prev.Left - next.Left;
            if (indent < -h || indent > h * 3) return false;

            // Un renglón partido por falta de sitio suele ser largo; los elementos de menús
            // o listas cortas van cada uno en su línea
            if (prev.WordCount < 4) return false;

            // Si la primera palabra del siguiente renglón cabía al final del anterior,
            // el salto era intencionado
            if (next.Right - prev.Right > next.FirstWordWidth + h) return false;

            // Viñetas y listas numeradas empiezan línea nueva
            if (ListMarker.IsMatch(next.Text)) return false;

            return true;
        }

        private static readonly Regex ListMarker = new(@"^\s*([•·▪◦‣►\-–—*]|\d{1,3}[.)]|[a-zA-Z][)])\s");

        /// <summary>Renglón leído, con su posición en píxeles de la zona original (sin ampliar ni margen).</summary>
        private sealed class LineBox {
            public string Text { get; }
            public int WordCount { get; }
            public double Left { get; }
            public double Top { get; }
            public double Right { get; }
            public double Bottom { get; }
            public double FirstWordWidth { get; }
            public double Height => Bottom - Top;

            public LineBox(OcrLine line, int margin, float scale) {
                Text = line.Text;
                WordCount = line.Words.Count;
                double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
                foreach (OcrWord w in line.Words) {
                    var r = w.BoundingRect;
                    left = Math.Min(left, r.X);
                    top = Math.Min(top, r.Y);
                    right = Math.Max(right, r.X + r.Width);
                    bottom = Math.Max(bottom, r.Y + r.Height);
                }
                Left = (left - margin) / scale;
                Top = (top - margin) / scale;
                Right = (right - margin) / scale;
                Bottom = (bottom - margin) / scale;
                FirstWordWidth = line.Words[0].BoundingRect.Width / scale;
            }
        }

        /// <summary>Alto típico de los renglones encontrados, en píxeles de la zona original.</summary>
        private static double MedianLineHeight(List<LineBox> lines) {
            if (lines.Count == 0) return 0;
            List<double> heights = lines.Select(l => l.Height).OrderBy(h => h).ToList();
            return heights[heights.Count / 2];
        }

        // ───────────────────────────── Análisis del tono ─────────────────────────────

        /// <summary>
        /// Brillo del fondo y de la tinta, para pasar la zona a texto oscuro sobre fondo claro
        /// con el máximo contraste (el motor falla más con texto claro sobre fondo oscuro o con poco contraste).
        /// </summary>
        private readonly struct Tone {
            public readonly bool Invert;
            /// <summary>Brillo (ya invertido si hace falta) que pasa a negro y a blanco.</summary>
            public readonly int Ink, Paper;
            public Tone(bool invert, int ink, int paper) { Invert = invert; Ink = ink; Paper = paper; }
        }

        /// <summary>
        /// Tono de la zona. Si tiene partes de fondo claro y de fondo oscuro que ocupan bastante
        /// (por ejemplo, una barra lateral oscura junto a una página clara), hay un tono para cada una.
        /// </summary>
        private sealed class Analysis {
            public Tone Main { get; }
            public Tone? Other { get; }
            /// <summary>Qué bloques de la zona tienen fondo oscuro; solo si hay dos tonos.</summary>
            private readonly bool[,]? darkBlocks;

            public Analysis(Tone main, Tone? other = null, bool[,]? darkBlocks = null) {
                Main = main;
                Other = other;
                this.darkBlocks = darkBlocks;
            }

            /// <summary>Si el renglón está sobre fondo oscuro, según el bloque donde cae su centro.</summary>
            public bool IsDark(LineBox line) {
                if (darkBlocks == null) return Main.Invert;
                int col = (int)((line.Left + line.Right) / 2 / BlockSize), row = (int)((line.Top + line.Bottom) / 2 / BlockSize);
                col = Math.Max(0, Math.Min(darkBlocks.GetLength(0) - 1, col));
                row = Math.Max(0, Math.Min(darkBlocks.GetLength(1) - 1, row));
                return darkBlocks[col, row];
            }
        }

        /// <summary>Lado de los bloques en que se divide la zona para ver qué partes tienen fondo claro u oscuro.</summary>
        private const int BlockSize = 24;
        /// <summary>Parte de los bloques que debe tener cada tono para leer la zona en dos pasadas.</summary>
        private const double MixedShare = 0.1;


        private static Analysis Analyze(Bitmap source) {
            int w = source.Width, h = source.Height;
            byte[] px = ReadPixels(source, out int stride);
            int LumaAt(int x, int y) {
                int i = y * stride + x * 4;
                return Ui.Luma(px[i + 2], px[i + 1], px[i]);
            }

            var all = new int[256];
            // Basta con una muestra de unos 400.000 píxeles
            int step = Math.Max(1, (int)Math.Sqrt((double)w * h / 400_000));
            for (int y = 0; y < h; y += step) {
                for (int x = 0; x < w; x += step) all[LumaAt(x, y)]++;
            }

            // El fondo de cada bloque es su brillo mediano (el texto ocupa una parte pequeña)
            int cols = (w + BlockSize - 1) / BlockSize, rows = (h + BlockSize - 1) / BlockSize;
            var darkBlocks = new bool[cols, rows];
            var darkPapers = new List<int>();
            var lightPapers = new List<int>();
            var block = new int[256];
            for (int c = 0; c < cols; c++) {
                for (int r = 0; r < rows; r++) {
                    Array.Clear(block, 0, block.Length);
                    int x1 = Math.Min(w, (c + 1) * BlockSize), y1 = Math.Min(h, (r + 1) * BlockSize);
                    for (int y = r * BlockSize; y < y1; y += 2) {
                        for (int x = c * BlockSize; x < x1; x += 2) block[LumaAt(x, y)]++;
                    }
                    int paper = Percentile(block, 0.5);
                    darkBlocks[c, r] = paper < 128;
                    (paper < 128 ? darkPapers : lightPapers).Add(paper);
                }
            }

            int blocks = cols * rows;
            if (blocks >= 8 && darkPapers.Count >= blocks * MixedShare && lightPapers.Count >= blocks * MixedShare) {
                Tone light = MakeTone(all, invert: false, Median(lightPapers));
                Tone dark = MakeTone(all, invert: true, 255 - Median(darkPapers));
                // Primero el tono de la parte que más ocupa
                return darkPapers.Count > lightPapers.Count
                    ? new Analysis(dark, light, darkBlocks)
                    : new Analysis(light, dark, darkBlocks);
            }

            // Un solo tono: el fondo es lo que hay en los bordes de la zona
            var border = new int[256];
            for (int x = 0; x < w; x++) { border[LumaAt(x, 0)]++; border[LumaAt(x, h - 1)]++; }
            for (int y = 0; y < h; y++) { border[LumaAt(0, y)]++; border[LumaAt(w - 1, y)]++; }
            int background = Percentile(border, 0.5);
            bool invert = background < 128;
            return new Analysis(MakeTone(all, invert, invert ? 255 - background : background));
        }

        /// <summary>
        /// Tono con ese fondo (ya invertido si hace falta). La tinta es lo más oscuro,
        /// sin hacer caso de unos pocos píxeles sueltos.
        /// </summary>
        private static Tone MakeTone(int[] histogram, bool invert, int paper) {
            int need = Math.Max(5, histogram.Sum() / 2000), seen = 0, ink = 0;
            for (int v = 0; v < 256; v++) {
                seen += histogram[invert ? 255 - v : v];
                if (seen >= need) { ink = v; break; }
            }
            // Sin contraste apreciable (zona lisa): no se estira
            if (paper - ink < 8) return new Tone(invert, 0, 255);
            return new Tone(invert, ink, paper);
        }

        private static int Median(List<int> values) {
            values.Sort();
            return values[values.Count / 2];
        }

        private static int Percentile(int[] histogram, double p) {
            int total = histogram.Sum(), target = (int)(total * p), seen = 0;
            for (int v = 0; v < 256; v++) {
                seen += histogram[v];
                if (seen > target) return v;
            }
            return 255;
        }

        // ───────────────────────────── Preparación de la imagen ─────────────────────────────

        /// <summary>Ampliación de la primera pasada: la letra de pantalla (11-16 px) queda en unos 30-45 px.</summary>
        private const float InitialScale = 3f;
        /// <summary>Alto de renglón, en píxeles de la imagen ampliada, con el que mejor lee el motor.</summary>
        private const double TargetLineHeight = 36;
        private const float MinScale = 0.5f, MaxScale = 6f;
        /// <summary>Límite de píxeles de la imagen ampliada, para no gastar demasiada memoria ni tiempo.</summary>
        private const double MaxPixels = 8_000_000;

        /// <summary>Ampliación limitada por el tamaño máximo que admite el motor y por la memoria.</summary>
        private static float ClampScale(Bitmap source, float scale) {
            scale = Math.Max(MinScale, Math.Min(MaxScale, scale));
            double max = OcrEngine.MaxImageDimension - Margin(scale) * 2;
            scale = (float)Math.Min(scale, max / Math.Max(source.Width, source.Height));
            scale = (float)Math.Min(scale, Math.Sqrt(MaxPixels / ((double)source.Width * source.Height)));
            return Math.Max(0.1f, scale);
        }

        /// <summary>Margen alrededor: el motor lee mal (o no lee) las letras que tocan el borde de la imagen.</summary>
        private static int Margin(float scale) => (int)Math.Round(Math.Max(16, 10 * scale));

        /// <summary>
        /// Amplía la zona, la pasa a gris con el texto oscuro sobre fondo blanco y el contraste estirado
        /// (así también desaparecen los bordes de colores del ClearType) y le añade un margen blanco.
        /// </summary>
        private static SoftwareBitmap Prepare(Bitmap source, float scale, Tone tone) {
            int w = Math.Max(1, (int)Math.Round(source.Width * scale));
            int h = Math.Max(1, (int)Math.Round(source.Height * scale));
            using var scaled = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(scaled)) {
                g.InterpolationMode = scale >= 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                // Los bordes se repiten hacia fuera en lugar de mezclarse con negro
                using var attrs = new ImageAttributes();
                attrs.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(source, new Rectangle(0, 0, w, h), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attrs);
            }

            // Tabla de brillo: invertir si hace falta y estirar [tinta, papel] a [0, 255]
            var map = new byte[256];
            int range = Math.Max(1, tone.Paper - tone.Ink);
            for (int v = 0; v < 256; v++) {
                int l = tone.Invert ? 255 - v : v;
                map[v] = (byte)Math.Max(0, Math.Min(255, (l - tone.Ink) * 255 / range));
            }

            byte[] src = ReadPixels(scaled, out int stride);
            int margin = Margin(scale);
            int outW = w + margin * 2, outH = h + margin * 2;
            byte[] dst = new byte[outW * outH * 4];
            for (int i = 0; i < dst.Length; i++) dst[i] = 255;   // margen blanco y opaco
            for (int y = 0; y < h; y++) {
                int s = y * stride, d = ((y + margin) * outW + margin) * 4;
                for (int x = 0; x < w; x++, s += 4, d += 4) {
                    byte v = map[Ui.Luma(src[s + 2], src[s + 1], src[s])];
                    dst[d] = dst[d + 1] = dst[d + 2] = v;
                }
            }
            return SoftwareBitmap.CreateCopyFromBuffer(dst.AsBuffer(), BitmapPixelFormat.Bgra8, outW, outH, BitmapAlphaMode.Premultiplied);
        }

        private static byte[] ReadPixels(Bitmap bmp, out int stride) {
            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try {
                stride = data.Stride;
                byte[] pixels = new byte[stride * bmp.Height];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                return pixels;
            } finally {
                bmp.UnlockBits(data);
            }
        }
    }
}
