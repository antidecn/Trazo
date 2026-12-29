using System.Runtime.InteropServices;

namespace Trazo {

    internal static class NativeMethods {

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        /// <summary>Estructura INPUT de Windows con su variante de ratón, la más grande.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput {
            public IntPtr Type;   // en 64 bits ocupa 8 bytes por la alineación
            public int X, Y;
            public uint Data, Flags, Time;
            public IntPtr ExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, MouseInput[] inputs, int size);

        /// <summary>
        /// Movimiento de ratón de cero píxeles: no hace nada, pero Windows solo deja ponerse delante
        /// al programa que ha tenido la última entrada.
        /// </summary>
        public static void SendEmptyInput() => SendInput(1, new MouseInput[1], Marshal.SizeOf<MouseInput>());

        [DllImport("kernel32.dll")]
        public static extern IntPtr GetCurrentProcess();

        /// <summary>Texto de ayuda en gris dentro de un cuadro de texto vacío.</summary>
        public const int EM_SETCUEBANNER = 0x1501;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        /// <summary>Espera al siguiente refresco del escritorio: marca el ritmo de las animaciones. 0 si ha esperado.</summary>
        [DllImport("dwmapi.dll")]
        public static extern int DwmFlush();

        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_BORDER_COLOR = 34, DWMWA_CAPTION_COLOR = 35;
        /// <summary>Esquinas redondeadas de Windows 11, las de las ventanas.</summary>
        public const int DWMWCP_ROUND = 2;

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [StructLayout(LayoutKind.Sequential)]
        private struct WtaOptions {
            public uint Flags;
            public uint Mask;
        }

        private const int WTA_NONCLIENT = 1;
        private const uint WTNCA_NODRAWCAPTION = 0x1, WTNCA_NODRAWICON = 0x2;

        [DllImport("uxtheme.dll")]
        private static extern int SetWindowThemeAttribute(IntPtr hwnd, int attribute, ref WtaOptions options, uint size);

        /// <summary>
        /// Barra de título limpia, sin icono ni texto. Siguen viéndose en la barra de tareas y en Alt+Tab.
        /// </summary>
        public static void HideCaption(IntPtr hwnd) {
            var options = new WtaOptions { Flags = WTNCA_NODRAWCAPTION | WTNCA_NODRAWICON, Mask = WTNCA_NODRAWCAPTION | WTNCA_NODRAWICON };
            SetWindowThemeAttribute(hwnd, WTA_NONCLIENT, ref options, (uint)Marshal.SizeOf(typeof(WtaOptions)));
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr minimumSize, IntPtr maximumSize);

        [StructLayout(LayoutKind.Sequential)]
        public struct IconInfo {
            [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
            public int xHotspot;
            public int yHotspot;
            public IntPtr hbmMask;
            public IntPtr hbmColor;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr CreateIconIndirect(ref IconInfo info);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyCursor(IntPtr hCursor);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bitsPerPixel, byte[] bits);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeleteObject(IntPtr hObject);

        // Captura de pantalla sin pasar por GDI+

        public const int SRCCOPY = 0x00CC0020;

        [StructLayout(LayoutKind.Sequential)]
        public struct BitmapInfoHeader {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfoHeader bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BitBlt(IntPtr hdcDest, int x, int y, int width, int height, IntPtr hdcSrc, int srcX, int srcY, int rop);

        // Ventanas con transparencia por píxel (los avisos que quedan al cerrar la captura)

        public const int WS_EX_LAYERED = 0x80000, ULW_ALPHA = 2;

        [StructLayout(LayoutKind.Sequential)]
        public struct BlendFunction {
            public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct NativePoint {
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct NativeSize {
            public int Width, Height;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref NativePoint pptDst, ref NativeSize psize,
                                                      IntPtr hdcSrc, ref NativePoint pptSrc, int crKey, ref BlendFunction pblend, int dwFlags);
    }

    /// <summary>
    /// Cruz de selección: el trazo invierte lo que tiene debajo (como la de Windows) y lleva un
    /// contorno negro para que se vea también sobre grises, donde el invertido apenas cambia nada.
    /// </summary>
    internal sealed class CrossCursor : IDisposable {

        private readonly IntPtr handle;
        public Cursor Cursor { get; }

        public CrossCursor(float scale) {
            int arm = Math.Max(6, (int)Math.Round(7 * scale));    // largo de cada brazo desde el centro
            int center = arm + 1;                                  // deja 1 px para el contorno
            // Cursor monocromo: ancho múltiplo de 16 (filas alineadas a 2 bytes)
            int size = (center * 2 + 1 + 15) / 16 * 16;
            int stride = size / 8;

            // Máscara AND arriba y XOR abajo. AND=1/XOR=0: transparente · AND=0/XOR=0: negro · AND=1/XOR=1: invertido
            var bits = new byte[stride * size * 2];
            for (int i = 0; i < stride * size; i++) bits[i] = 0xFF;

            void Set(int x, int y, bool and, bool xor) {
                int index = y * stride + x / 8;
                byte bit = (byte)(0x80 >> (x % 8));
                if (and) bits[index] |= bit; else bits[index] &= (byte)~bit;
                int xorIndex = index + stride * size;
                if (xor) bits[xorIndex] |= bit; else bits[xorIndex] &= (byte)~bit;
            }

            for (int t = -arm - 1; t <= arm + 1; t++) {
                for (int o = -1; o <= 1; o++) {
                    Set(center + t, center + o, false, false);
                    Set(center + o, center + t, false, false);
                }
            }
            for (int t = -arm; t <= arm; t++) {
                Set(center + t, center, true, true);
                Set(center, center + t, true, true);
            }

            IntPtr mask = NativeMethods.CreateBitmap(size, size * 2, 1, 1, bits);
            var info = new NativeMethods.IconInfo { fIcon = false, xHotspot = center, yHotspot = center, hbmMask = mask };
            handle = NativeMethods.CreateIconIndirect(ref info);
            NativeMethods.DeleteObject(mask);
            Cursor = handle != IntPtr.Zero ? new Cursor(handle) : Cursors.Cross;
        }

        public void Dispose() {
            if (handle != IntPtr.Zero) NativeMethods.DestroyCursor(handle);
        }
    }

    /// <summary>Cálculos sencillos compartidos (Clamp porque .NET Framework 4.8 no trae Math.Clamp).</summary>
    internal static class MathUtil {

        public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;

        public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;

        /// <summary>Rectángulo entre dos esquinas opuestas cualesquiera.</summary>
        public static Rectangle Normalize(Point a, Point b) =>
            Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

        /// <summary>Rectángulo que abarca todos los puntos.</summary>
        public static Rectangle BoundingBox(IReadOnlyCollection<Point> pts) =>
            Rectangle.FromLTRB(pts.Min(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.X), pts.Max(p => p.Y));

        /// <summary>Longitud de un recorrido de varios tramos.</summary>
        public static double PathLength(IReadOnlyList<Point> pts) {
            double length = 0;
            for (int i = 1; i < pts.Count; i++) length += Distance(pts[i - 1], pts[i]);
            return length;
        }

        public static double Distance(Point a, Point b) => Math.Sqrt((double)(a.X - b.X) * (a.X - b.X) + (double)(a.Y - b.Y) * (a.Y - b.Y));
    }
}
