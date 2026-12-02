using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Trazo {

    /// <summary>
    /// Icono de Trazo en el menú Inicio (su acceso directo) y en "Aplicaciones instaladas": el isotipo sin recuadro,
    /// en blanco con el tema oscuro de Windows y en negro con el claro. Windows no cambia solo el icono de un acceso
    /// directo con el tema, así que Trazo lo ajusta al arrancar y cuando cambia el tema. Solo toca lo que es de Trazo
    /// y lo que se puede cambiar sin permisos de administrador (instalación para el usuario); si algo falla, lo deja.
    /// </summary>
    internal static class ShellIcons {

        private const string ProductsKey = @"Software\Microsoft\Installer\Products";

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern void SHChangeNotify(int eventId, uint flags, string item, IntPtr item2);

        private const int SHCNE_UPDATEITEM = 0x2000;
        private const uint SHCNF_PATHW = 0x5;

        /// <summary>Lo hace en segundo plano: abrir el acceso directo tarda unos milisegundos y no debe retrasar el arranque.</summary>
        public static void ApplyInBackground(bool lightTheme) => Task.Run(() => Apply(lightTheme));

        private static void Apply(bool lightTheme) {
            string exe = Application.ExecutablePath;
            string icon = Path.Combine(Path.GetDirectoryName(exe)!, lightTheme ? "TrazoTrayBlack.ico" : "TrazoTray.ico");
            // Sin los iconos junto al ejecutable (por ejemplo, compilado sin instalar) no hay nada que ajustar
            if (!File.Exists(icon)) return;

            foreach (Environment.SpecialFolder folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }) {
                string shortcut = Path.Combine(Environment.GetFolderPath(folder), "Trazo.lnk");
                if (File.Exists(shortcut)) TrySetShortcutIcon(shortcut, exe, icon);
            }
            TrySetUninstallIcon(icon);
        }

        /// <summary>Cambia el icono del acceso directo si apunta a este Trazo y aún no tiene ese icono.</summary>
        private static void TrySetShortcutIcon(string path, string exe, string icon) {
            object? shell = null, link = null;
            try {
                Type? type = Type.GetTypeFromProgID("WScript.Shell");
                if (type == null) return;
                shell = Activator.CreateInstance(type);
                link = Invoke(shell, "CreateShortcut", BindingFlags.InvokeMethod, path)!;
                string target = (string)Invoke(link, "TargetPath", BindingFlags.GetProperty)!;
                if (!string.Equals(Path.GetFullPath(target), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)) return;

                string location = icon + ",0";
                if (string.Equals((string)Invoke(link, "IconLocation", BindingFlags.GetProperty)!, location, StringComparison.OrdinalIgnoreCase)) return;
                Invoke(link, "IconLocation", BindingFlags.SetProperty, location);
                Invoke(link, "Save", BindingFlags.InvokeMethod);
                // Que el menú Inicio vuelva a leer el icono
                SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW, path, IntPtr.Zero);
            } catch (Exception) {
                // Sin permisos (instalación para todos los usuarios) o acceso directo dañado: se deja como está
            } finally {
                if (link != null) Marshal.ReleaseComObject(link);
                if (shell != null) Marshal.ReleaseComObject(shell);
            }
        }

        private static object? Invoke(object target, string name, BindingFlags kind, params object[] args) =>
            target.GetType().InvokeMember(name, kind, null, target, args);

        /// <summary>
        /// El icono de "Aplicaciones instaladas". En una instalación de Windows Installer para el usuario está en el
        /// ProductIcon de su producto (HKCU); para todos los usuarios está en HKLM y se deja el del instalador.
        /// </summary>
        private static void TrySetUninstallIcon(string icon) {
            try {
                using RegistryKey? products = Registry.CurrentUser.OpenSubKey(ProductsKey);
                if (products == null) return;
                foreach (string name in products.GetSubKeyNames()) {
                    using RegistryKey? product = products.OpenSubKey(name, writable: false);
                    if (product?.GetValue("ProductName") as string != "Trazo") continue;
                    if (string.Equals(product.GetValue("ProductIcon") as string, icon, StringComparison.OrdinalIgnoreCase)) return;
                    using RegistryKey? writable = products.OpenSubKey(name, writable: true);
                    writable?.SetValue("ProductIcon", icon);
                    return;
                }
            } catch (Exception) {
                // Sin permisos: se deja el que puso el instalador
            }
        }
    }
}
