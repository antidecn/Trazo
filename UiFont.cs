using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Trazo {

    /// <summary>
    /// Tipografía de la interfaz de Trazo: Onest (Medium en los títulos) para todo lo que se lee, y JetBrains Mono solo
    /// para los datos (códigos de color y medidas), donde el ancho fijo evita que los números bailen al cambiar.
    /// Van dentro del ejecutable (en assets\) y se registran solo para este proceso, sin instalar nada en Windows:
    /// en GDI+ (lo que Trazo pinta por su cuenta) y en GDI (los controles y TextRenderer).
    /// </summary>
    internal static class UiFont {

        // Las de Windows, por si no se pudieran cargar
        private const string TextFallback = "Segoe UI", DataFallback = "Consolas";

        private static readonly PrivateFontCollection collection = new();
        private static FontFamily? title, text, data;

        [DllImport("gdi32.dll")]
        private static extern IntPtr AddFontMemResourceEx(IntPtr data, uint length, IntPtr reserved, ref uint fonts);

        /// <summary>Carga las fuentes; se llama una vez al arrancar, antes de crear ninguna ventana.</summary>
        public static void Load() {
            // Cada grosor es una familia aparte ("Onest" y "Onest Medium")
            text = LoadFamily("Onest-Regular.ttf");
            title = LoadFamily("Onest-Medium.ttf");
            data = LoadFamily("JetBrainsMono-Regular.ttf");
        }

        private static FontFamily? LoadFamily(string resource) {
            try {
                // Read puede devolver menos bytes de los pedidos: se copia entero
                using Stream stream = typeof(UiFont).Assembly.GetManifestResourceStream(resource)!;
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                byte[] bytes = copy.ToArray();
                // GDI+ y GDI leen la fuente de esta memoria mientras Trazo esté abierto: no se libera nunca
                IntPtr data = Marshal.AllocCoTaskMem(bytes.Length);
                Marshal.Copy(bytes, 0, data, bytes.Length);

                // La colección devuelve sus familias por orden alfabético: la nueva es la que no estaba
                var before = new HashSet<string>(collection.Families.Select(f => f.Name));
                collection.AddMemoryFont(data, bytes.Length);
                uint count = 0;
                AddFontMemResourceEx(data, (uint)bytes.Length, IntPtr.Zero, ref count);
                return collection.Families.FirstOrDefault(f => !before.Contains(f.Name));
            } catch (Exception) {
                return null;
            }
        }

        /// <summary>Títulos.</summary>
        public static Font Title(float size, GraphicsUnit unit = GraphicsUnit.Point) => Create(title, TextFallback, size, unit);

        /// <summary>El resto del texto: descripciones, botones, menús y teclas.</summary>
        public static Font Text(float size, GraphicsUnit unit = GraphicsUnit.Point) => Create(text, TextFallback, size, unit);

        /// <summary>Códigos de color y medidas, con todas las cifras del mismo ancho.</summary>
        public static Font Data(float size, GraphicsUnit unit = GraphicsUnit.Point) => Create(data, DataFallback, size, unit);

        private static Font Create(FontFamily? family, string fallback, float size, GraphicsUnit unit) =>
            family != null ? new Font(family, size, FontStyle.Regular, unit) : new Font(fallback, size, FontStyle.Regular, unit);
    }
}
