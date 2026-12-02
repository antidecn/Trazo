using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Microsoft.Win32;

namespace Trazo {

    /// <summary>
    /// Configuración guardada en %AppData%\Trazo\settings.json.
    /// </summary>
    [DataContract]
    internal sealed class AppSettings {

        /// <summary>Tecla más modificadores (Keys.Control, Keys.Alt, Keys.Shift).</summary>
        [DataMember] public Keys Hotkey { get; set; }

        [DataMember] public bool StartWithWindows { get; set; }

        /// <summary>
        /// Avisar cuando haya una versión nueva (se comprueba como mucho una vez al día). Solo avisa:
        /// nunca descarga ni instala nada sin que el usuario lo pida.
        /// </summary>
        [DataMember] public bool NotifyUpdates { get; set; }

        /// <summary>Última comprobación automática que llegó a GitHub (UTC, formato ISO 8601); vacío si nunca.</summary>
        [DataMember] public string LastUpdateCheck { get; set; } = "";

        /// <summary>Última versión de la que se ha avisado: de cada una se avisa una sola vez.</summary>
        [DataMember] public string NotifiedVersion { get; set; } = "";

        // Último estilo de dibujo elegido; colores en formato #RRGGBB

        [DataMember] public string StrokeColor { get; set; } = "";

        /// <summary>Null = sin relleno.</summary>
        [DataMember] public string? FillColor { get; set; }

        /// <summary>Rectángulos y elipses sin borde (flechas, líneas y textos siguen usando StrokeColor).</summary>
        [DataMember] public bool NoStroke { get; set; }

        [DataMember] public float StrokeWidth { get; set; }

        /// <summary>Últimos colores elegidos en el selector (#RRGGBB, el más reciente primero).</summary>
        [DataMember] public List<string> RecentColors { get; set; } = new();

        [DataMember] public string TextFont { get; set; } = "";

        /// <summary>Tamaño del texto en píxeles.</summary>
        [DataMember] public float TextSize { get; set; }

        /// <summary>Última herramienta de dibujo elegida (Arrow, PathArrow, Line, Rectangle, Ellipse o Text).</summary>
        [DataMember] public string LastTool { get; set; } = "";

        /// <summary>Última flecha elegida (Arrow o PathArrow): la que muestra y activa el botón de flechas.</summary>
        [DataMember] public string LastArrowTool { get; set; } = "";

        /// <summary>Pintar flecha: esquinas redondeadas en vez de en ángulo recto.</summary>
        [DataMember] public bool PathArrowRounded { get; set; }

        /// <summary>Color del subrayador: uno de los pastel (0-3) o el personalizado (4).</summary>
        [DataMember] public int HighlighterColor { get; set; }

        [DataMember] public string HighlighterCustomColor { get; set; } = "";

        /// <summary>Guías para centrar y alinear elementos en la captura (su botón de la barra o Ctrl+R).</summary>
        [DataMember] public bool ShowGuides { get; set; }

        /// <summary>Botones de la barra de la captura en orden ("|" = separador); null = la barra por defecto (ver <see cref="ToolbarLayout"/>).</summary>
        [DataMember] public List<string>? ToolbarButtons { get; set; }

        /// <summary>Botones que el usuario ha quitado de la barra.</summary>
        [DataMember] public List<string>? ToolbarHidden { get; set; }

        // Aspecto de la imagen copiada o guardada

        [DataMember] public bool RoundCorners { get; set; }

        /// <summary>Radio de las esquinas en píxeles de la captura.</summary>
        [DataMember] public int CornerRadius { get; set; }

        [DataMember] public bool AddBorder { get; set; }

        [DataMember] public string BorderColor { get; set; } = "";

        /// <summary>Grosor del borde en píxeles de la captura.</summary>
        [DataMember] public int BorderWidth { get; set; }

        public AppSettings() => SetDefaults();

        // El serializador no ejecuta el constructor: así los valores que falten en el archivo
        // (por ejemplo, de una versión anterior) toman su valor por defecto
        [OnDeserializing]
        private void OnDeserializing(StreamingContext context) => SetDefaults();

        private void SetDefaults() {
            Hotkey = Keys.Control | Keys.Alt | Keys.S;
            StartWithWindows = true;
            NotifyUpdates = false;
            LastUpdateCheck = "";
            NotifiedVersion = "";
            StrokeColor = "#E61E1E";
            FillColor = null;
            NoStroke = false;
            StrokeWidth = 3;
            RecentColors = new List<string>();
            TextFont = TextShape.DefaultFontFamily;
            TextSize = 24;
            LastTool = "Arrow";
            LastArrowTool = "";
            PathArrowRounded = false;
            HighlighterColor = 0;
            HighlighterCustomColor = "#FFCD96";
            ShowGuides = false;
            ToolbarButtons = null;
            ToolbarHidden = null;
            RoundCorners = false;
            CornerRadius = 12;
            AddBorder = false;
            BorderColor = "#C8C8C8";
            BorderWidth = 3;
        }

        public Color BorderColorValue {
            get => ParseColor(BorderColor) ?? Color.FromArgb(200, 200, 200);
            set => BorderColor = Ui.ToHex(value);
        }

        public Color StrokeColorValue {
            get => ParseColor(StrokeColor) ?? Color.FromArgb(230, 30, 30);
            set => StrokeColor = Ui.ToHex(value);
        }

        public Color? FillColorValue {
            get => ParseColor(FillColor);
            set => FillColor = value is Color c ? Ui.ToHex(c) : null;
        }

        public Color HighlighterCustomColorValue {
            get => ParseColor(HighlighterCustomColor) ?? Color.FromArgb(255, 205, 150);
            set => HighlighterCustomColor = Ui.ToHex(value);
        }

        private static Color? ParseColor(string? hex) => Ui.TryParseHex(hex, out Color c) ? c : null;

        /// <summary>No existía archivo de configuración: es la primera vez que se abre.</summary>
        public bool IsFirstRun { get; private set; }

        private static readonly DataContractJsonSerializer Serializer = new(typeof(AppSettings));

        private static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        private static readonly string FilePath = Path.Combine(AppData, "Trazo", "settings.json");
        // Ubicación anterior, de cuando el programa se llamaba Screenshot
        private static readonly string LegacyFilePath = Path.Combine(AppData, "Screenshot", "settings.json");

        public static AppSettings Load() {
            try {
                string? path = File.Exists(FilePath) ? FilePath : File.Exists(LegacyFilePath) ? LegacyFilePath : null;
                if (path != null) {
                    using FileStream stream = File.OpenRead(path);
                    return Serializer.ReadObject(stream) as AppSettings ?? new AppSettings();
                }
            } catch (Exception) {
                // Archivo corrupto o ilegible: se usan los valores por defecto
            }
            return new AppSettings { IsFirstRun = true };
        }

        /// <summary>Borra la configuración del usuario actual (al desinstalar, si lo pide).</summary>
        public static void DeleteAll() {
            try {
                string folder = Path.GetDirectoryName(FilePath)!;
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
                if (File.Exists(LegacyFilePath)) File.Delete(LegacyFilePath);
            } catch (Exception) {
                // Archivo bloqueado o sin permisos: se deja como está
            }
        }

        public void Save() {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            using FileStream stream = File.Create(FilePath);
            using var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, ownsStream: false, indent: true);
            Serializer.WriteObject(writer, this);
        }
    }

    /// <summary>
    /// Inicio automático con Windows (HKCU\...\Run). El instalador crea el valor y lo borra al desinstalar.
    /// </summary>
    internal static class Autostart {

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "Trazo";

        public static bool IsEnabled {
            get {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) != null;
            }
        }

        public static void Set(bool enabled) {
            try {
                using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (enabled) key.SetValue(ValueName, $"\"{Application.ExecutablePath}\"");
                else key.DeleteValue(ValueName, throwOnMissingValue: false);
            } catch (Exception) {
                // Sin permisos sobre el registro: no es crítico
            }
        }
    }

    internal static class HotkeyText {

        public static string Format(Keys hotkey) {
            var parts = new List<string>();
            if (hotkey.HasFlag(Keys.Control)) parts.Add("Ctrl");
            if (hotkey.HasFlag(Keys.Alt)) parts.Add("Alt");
            if (hotkey.HasFlag(Keys.Shift)) parts.Add("Mayús");

            Keys key = hotkey & Keys.KeyCode;
            if (key != Keys.None) parts.Add(KeyName(key));
            return string.Join(" + ", parts);
        }

        private static string KeyName(Keys key) => key switch {
            Keys.PrintScreen => "Impr Pant",
            Keys.Pause => "Pausa",
            Keys.Scroll => "Bloq Despl",
            Keys.Insert => "Insert",
            Keys.Delete => "Supr",
            Keys.Home => "Inicio",
            Keys.End => "Fin",
            Keys.PageUp => "Re Pág",
            Keys.PageDown => "Av Pág",
            Keys.Space => "Espacio",
            >= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
            >= Keys.NumPad0 and <= Keys.NumPad9 => $"Num {key - Keys.NumPad0}",
            _ => key.ToString(),
        };
    }
}
