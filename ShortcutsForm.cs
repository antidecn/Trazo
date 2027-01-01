using System.Drawing.Drawing2D;

namespace Trazo {

    /// <summary>
    /// Ayuda: todos los atajos de Trazo en dos columnas, con el mismo aspecto oscuro que la configuración
    /// y cada tecla dibujada como una tecla.
    /// </summary>
    internal sealed class ShortcutsForm : DarkDialog {

        /// <summary>
        /// Una fila: descripción y teclas. En las teclas, "+" une las que se pulsan a la vez y "|" separa alternativas.
        /// </summary>
        private sealed class Row {
            public Row(string text, string keys) { Text = text; Keys = keys; }
            public string Text { get; }
            public string Keys { get; }
        }

        private sealed class Section {
            public Section(string title, Row[] rows) { Title = title; Rows = rows; }
            public string Title { get; }
            public Row[] Rows { get; }
        }

        private readonly Section[][] columns;
        private readonly Font textFont;
        private readonly Font titleFont;
        private readonly KeyCaps keys;
        private readonly Font headerFont;

        // Buscador: filtra las filas por su descripción, sus teclas o su sección (sin distinguir mayúsculas ni tildes)
        private readonly SearchBox searchBox;
        private Rectangle searchFrame;
        private string[] query = Array.Empty<string>();

        public ShortcutsForm(Keys captureHotkey) {
            string capture = HotkeyText.Format(captureHotkey).Replace(" + ", "+");
            columns = new[] {
                new[] {
                    new Section("Captura", new[] {
                        new Row("Hacer una captura", capture),
                        new Row("Elegir el monitor entero", "Clic sin arrastrar"),
                        new Row("Leer el texto de una zona y copiarlo", "Arrastrar con clic derecho"),
                        new Row("Copiar el color bajo el cursor (antes de elegir zona)", "Ctrl+C"),
                        new Row("Cerrar sin guardar", "Esc"),
                    }),
                    new Section("Herramientas", new[] {
                        new Row("Rectángulo", "R"),
                        new Row("Elipse", "E"),
                        new Row("Flecha", "A"),
                        new Row("Pintar flecha (otra vez: recto o redondeado)", "F"),
                        new Row("Línea", "L"),
                        new Row("Subrayador (otra vez: siguiente color)", "H"),
                        new Row("Texto", "T"),
                        new Row("Pixelar", "P"),
                        new Row("Cuentagotas", "I"),
                        new Row("Leer texto (OCR)", "O"),
                    }),
                },
                new[] {
                    new Section("Edición", new[] {
                        new Row("Deshacer", "Ctrl+Z"),
                        new Row("Duplicar el elemento seleccionado", "Ctrl+D"),
                        new Row("Borrar el elemento seleccionado", "Supr"),
                        new Row("Mover el elemento seleccionado", "Flechas"),
                        new Row("Cambiar su tamaño (borde derecho o inferior)", "Mayús+Flechas"),
                        new Row("Grosor, o tamaño del texto", "Ctrl+Rueda"),
                        new Row("Recto, cuadrado o círculo al dibujar", "Mayús"),
                        new Row("Activar o desactivar las guías", "Ctrl+R"),
                        new Row("Mover sin ajustarse a las guías", "Alt"),
                        new Row("Seleccionar un elemento para moverlo", "Doble clic"),
                    }),
                    new Section("Terminar", new[] {
                        new Row("Copiar la imagen y cerrar", "Ctrl+C|Intro"),
                        new Row("Guardar como imagen", "Ctrl+S"),
                    }),
                },
            };

            Text = "Atajos de teclado de Trazo";
            ShowInTaskbar = true;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            float s = DeviceDpi / 96f;
            textFont = Keep(UiFont.Text(9.5f * 96f / 72f * s, GraphicsUnit.Pixel));
            titleFont = Keep(UiFont.Title(11f * 96f / 72f * s, GraphicsUnit.Pixel));
            keys = new KeyCaps(Keep(UiFont.Text(8.5f * 96f / 72f * s, GraphicsUnit.Pixel)), s);
            headerFont = Keep(UiFont.Title(15f * 96f / 72f * s, GraphicsUnit.Pixel));

            searchBox = new SearchBox {
                BorderStyle = BorderStyle.None,
                BackColor = SettingsForm.Surface,
                ForeColor = SettingsForm.TextColor,
                Font = textFont,
                AutoSize = false,
            };
            searchBox.TextChanged += (_, _) => {
                query = Normalize(searchBox.Text).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                Invalidate();
            };
            searchBox.GotFocus += (_, _) => Invalidate(searchFrame);
            searchBox.LostFocus += (_, _) => Invalidate(searchFrame);
            Controls.Add(searchBox);

            // El tamaño es el de todos los atajos: al buscar, la ventana no cambia de tamaño
            ClientSize = LayoutContent(null);
            // Con la altura de GDI, que es quien pinta el texto: la que propone el cuadro recorta la parte baja de Onest
            int boxHeight = TextRenderer.MeasureText(" ", textFont).Height;
            searchBox.SetBounds(searchFrame.X + Px(10), searchFrame.Y + (searchFrame.Height - boxHeight) / 2, searchFrame.Width - Px(20), boxHeight);
        }

        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            // Se puede escribir directamente lo que se busca
            searchBox.Focus();
        }

        private static string Normalize(string text) {
            string decomposed = text.Normalize(System.Text.NormalizationForm.FormD);
            var plain = decomposed.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark);
            return new string(plain.ToArray()).ToLowerInvariant();
        }

        /// <summary>Si la fila coincide con todas las palabras buscadas (en su descripción, sus teclas o su sección).</summary>
        private bool Matches(Section section, Row row) {
            if (query.Length == 0) return true;
            string searchable = Normalize($"{section.Title} {row.Text} {row.Keys.Replace('+', ' ').Replace('|', ' ')}");
            return query.All(searchable.Contains);
        }

        private float UiScale => DeviceDpi / 96f;
        private int Px(float logical) => (int)Math.Round(logical * UiScale);

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
            if (keyData == Keys.Escape) {
                // Primero se borra la búsqueda; con el buscador vacío, se cierra
                if (searchBox.TextLength > 0) searchBox.Clear();
                else Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnPaint(PaintEventArgs e) {
            e.Graphics.Clear(BackColor);
            LayoutContent(e.Graphics);
        }

        /// <summary>
        /// Coloca (y si hay <paramref name="g"/>, dibuja) el contenido con los atajos que coinciden con la búsqueda;
        /// devuelve el tamaño que ocupa.
        /// </summary>
        private Size LayoutContent(Graphics? g) {
            int pad = Px(24), columnGap = Px(36), rowHeight = Px(30), descGap = Px(16);
            int y0 = pad;

            // Ancho de cada columna con todos los atajos (no cambia al buscar): la descripción más larga más las teclas más anchas
            int[] widths = columns.Select(column => {
                int descWidth = column.SelectMany(c => c.Rows).Max(r => TextRenderer.MeasureText(r.Text, textFont).Width);
                return descWidth + descGap + column.SelectMany(c => c.Rows).Max(r => keys.Width(r.Keys));
            }).ToArray();
            string hint = "Funcionan en la captura después de elegir la zona, salvo los indicados.";
            int contentWidth = Math.Max(widths.Sum() + columnGap * (widths.Length - 1), TextRenderer.MeasureText(hint, textFont).Width);

            if (g != null) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                TextRenderer.DrawText(g, "Atajos de teclado", headerFont, new Point(pad, y0), SettingsForm.TextColor, TextFormatFlags.NoPadding);
            }
            y0 += TextRenderer.MeasureText("Atajos de teclado", headerFont).Height + Px(14);

            // Buscador, del ancho de todo el contenido (el cuadro de texto va encima del marco)
            searchFrame = new Rectangle(pad, y0, contentWidth, Px(34));
            if (g != null) {
                using GraphicsPath frame = Ui.RoundedRect(new Rectangle(searchFrame.X, searchFrame.Y, searchFrame.Width - 1, searchFrame.Height - 1), Px(6));
                using var back = new SolidBrush(SettingsForm.Surface);
                g.FillPath(back, frame);
                using var edge = new Pen(searchBox.Focused ? SettingsForm.AccentLine : SettingsForm.Edge);
                g.DrawPath(edge, frame);
            }
            y0 = searchFrame.Bottom + Px(14);

            if (g != null) TextRenderer.DrawText(g, hint, textFont, new Point(pad, y0), SettingsForm.SubText, TextFormatFlags.NoPadding);
            y0 += TextRenderer.MeasureText(hint, textFont).Height + Px(18);

            // Al buscar, los resultados van todos seguidos en una sola columna, desde la izquierda
            Section[][] shown = query.Length == 0 ? columns : new[] { columns.SelectMany(column => column).ToArray() };

            int x = pad, bottom = y0;
            bool anyShown = false;
            for (int c = 0; c < shown.Length; c++) {
                int width = query.Length == 0 ? widths[c] : widths.Max();
                // El hueco de las teclas, el de las más anchas de lo que se muestra en esta columna
                int descWidth = width - descGap - shown[c].SelectMany(s => s.Rows).Max(r => keys.Width(r.Keys));
                int y = y0;

                foreach (Section section in shown[c]) {
                    Row[] rows = section.Rows.Where(r => Matches(section, r)).ToArray();
                    if (rows.Length == 0) continue;
                    anyShown = true;
                    if (g != null) TextRenderer.DrawText(g, section.Title, titleFont, new Point(x, y), SettingsForm.TextColor, TextFormatFlags.NoPadding);
                    y += TextRenderer.MeasureText(section.Title, titleFont).Height + Px(6);

                    foreach (Row row in rows) {
                        if (g != null) {
                            var desc = new Rectangle(x, y, descWidth, rowHeight);
                            TextRenderer.DrawText(g, row.Text, textFont, desc, SettingsForm.TextColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                            keys.Draw(g, row.Keys, x + width - keys.Width(row.Keys), y + (rowHeight - keys.Height) / 2);
                            // Línea fina entre filas
                            using var line = new Pen(Color.FromArgb(40, 255, 255, 255));
                            g.DrawLine(line, x, y + rowHeight, x + width, y + rowHeight);
                        }
                        y += rowHeight + 1;
                    }
                    y += Px(18);
                }
                bottom = Math.Max(bottom, y);
                x += width + columnGap;
            }
            if (!anyShown && g != null) {
                TextRenderer.DrawText(g, $"Ningún atajo coincide con «{searchBox.Text.Trim()}».", textFont, new Point(pad, y0), SettingsForm.SubText, TextFormatFlags.NoPadding);
            }
            return new Size(pad + contentWidth + pad, bottom - Px(18) + pad);
        }

        /// <summary>Cuadro con una pista mientras está vacío. La de Windows es de un gris que no se lee sobre el fondo oscuro.</summary>
        private sealed class SearchBox : TextBox {

            private const int WM_PAINT = 0x000F;

            protected override void WndProc(ref Message m) {
                base.WndProc(ref m);
                if (m.Msg != WM_PAINT || TextLength > 0) return;
                using Graphics g = Graphics.FromHwnd(Handle);
                TextRenderer.DrawText(g, "Buscar un atajo, por ejemplo «deshacer»", Font, Point.Empty, SettingsForm.SubText, TextFormatFlags.NoPadding);
            }

            protected override void OnTextChanged(EventArgs e) {
                base.OnTextChanged(e);
                // Al vaciarlo vuelve la pista
                Invalidate();
            }
        }
    }
}
