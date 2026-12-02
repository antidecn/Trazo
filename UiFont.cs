using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Trazo {

    /// <summary>
    /// Tipografía de la interfaz de Trazo, JetBrains Mono, que va dentro del ejecutable (en assets\):
    /// SemiBold para títulos y Regular para el resto.
    /// Se registran solo para este proceso, sin instalar nada en Windows: en GDI+ (lo que Trazo pinta por su cuenta)
    /// y en GDI (los controles y TextRenderer). Si alguna no se pudiera cargar, se usa Segoe UI.
    /// </summary>
    internal static class UiFont {

        private const string Fallback = "Segoe UI";

        private static readonly PrivateFontCollection collection = new();
        private static FontFamily? title, text;

        [DllImport("gdi32.dll")]
        private static extern IntPtr AddFontMemResourceEx(IntPtr data, uint length, IntPtr reserved, ref uint fonts);

        /// <summary>Carga las fuentes; se llama una vez al arrancar, antes de crear ninguna ventana.</summary>
        public static void Load() {
            // Cada grosor se registra como una familia aparte ("JetBrains Mono" y "JetBrains Mono SemiBold")
            text = LoadFamily("JetBrainsMono-Regular.ttf");
            title = LoadFamily("JetBrainsMono-SemiBold.ttf");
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

        /// <summary>Títulos (JetBrains Mono SemiBold).</summary>
        public static Font Title(float size, GraphicsUnit unit = GraphicsUnit.Point) => Create(title, size, unit);

        /// <summary>El resto del texto: descripciones, botones, menús, teclas y códigos (JetBrains Mono Regular).</summary>
        public static Font Text(float size, GraphicsUnit unit = GraphicsUnit.Point) => Create(text, size, unit);

        private static Font Create(FontFamily? family, float size, GraphicsUnit unit) =>
            family != null ? new Font(family, size, FontStyle.Regular, unit) : new Font(Fallback, size, FontStyle.Regular, unit);
    }
}
