using System.Drawing.Drawing2D;

namespace Trazo {

    /// <summary>
    /// Mensaje con el aspecto de Trazo (fondo oscuro, logotipo, texto claro y botones redondeados) en lugar
    /// del cuadro de mensaje de Windows. No es modal: mientras está abierto se puede seguir haciendo capturas,
    /// y el teclado de la captura no se lo queda el mensaje.
    /// </summary>
    internal sealed class TrazoMessage : DarkDialog {

        private readonly TaskCompletionSource<bool> result = new();
        private readonly Bitmap logoImage;
        private bool accepted;

        /// <summary>No es modal: devuelve una tarea que termina al cerrarse el mensaje.</summary>
        /// <param name="accept">Texto del botón principal.</param>
        /// <param name="cancel">Texto del botón secundario; null para un mensaje que solo se acepta.</param>
        /// <param name="link">Línea con un enlace tras el mensaje (opcional): la frase, la parte de ella que es el enlace y su dirección.</param>
        /// <param name="footer">Texto tras el enlace (opcional), por ejemplo la pregunta a la que responden los botones.</param>
        /// <returns>True si se ha pulsado el botón principal.</returns>
        public static Task<bool> ShowAsync(string title, string message, string accept = "Aceptar", string? cancel = null,
                                           (string Text, string LinkText, string Url)? link = null, string? footer = null) {
            var form = new TrazoMessage(title, message, accept, cancel, link, footer);
            form.Show();
            form.Activate();
            return form.result.Task;
        }

        private TrazoMessage(string title, string message, string acceptText, string? cancelText,
                             (string Text, string LinkText, string Url)? link, string? footer) {
            Text = "Trazo";
            Font = Keep(UiFont.Text(9.5f));
            ShowInTaskbar = true;
            // Encima del resto para que no quede escondido, pero por debajo de una captura que se abra después
            TopMost = true;
            AutoScaleMode = AutoScaleMode.Font;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(LogicalToDeviceUnits(22), LogicalToDeviceUnits(20), LogicalToDeviceUnits(22), LogicalToDeviceUnits(18));

            // Logotipo arriba y, debajo, el texto (como el aviso de versión nueva)
            logoImage = Icons.Logotype(LogicalToDeviceUnits(18), Color.White);
            var logo = new PictureBox {
                Image = logoImage,
                Size = logoImage.Size,
                // Alineado con el texto: las etiquetas de Windows dejan ese hueco antes de la primera letra
                Margin = new Padding(LogicalToDeviceUnits(3), 0, 0, LogicalToDeviceUnits(14)),
            };

            int textWidth = LogicalToDeviceUnits(380);
            var titleLabel = new Label {
                Text = title,
                Font = Keep(UiFont.Title(12f)),
                AutoSize = true,
                MaximumSize = new Size(textWidth, 0),
                Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(6)),
                UseMnemonic = false,
            };
            var messageLabel = new Label {
                Text = message,
                ForeColor = SettingsForm.SubText,
                AutoSize = true,
                MaximumSize = new Size(textWidth, 0),
                Margin = Padding.Empty,
                UseMnemonic = false,
            };
            var texts = new FlowLayoutPanel {
                FlowDirection = FlowDirection.TopDown,
                AutoSize = true,
                WrapContents = false,
                Margin = Padding.Empty,
            };
            texts.Controls.Add(titleLabel);
            texts.Controls.Add(ScrollIfTall(messageLabel, textWidth));

            // Enlace (por ejemplo, a la página de la versión en GitHub): solo la parte indicada es clicable
            if (link is { } l) {
                int start = Math.Max(0, l.Text.IndexOf(l.LinkText, StringComparison.Ordinal));
                var linkLabel = new LinkLabel {
                    Text = l.Text,
                    LinkArea = new LinkArea(start, l.LinkText.Length),
                    ForeColor = SettingsForm.SubText,
                    LinkColor = SettingsForm.AccentLine,
                    ActiveLinkColor = Color.White,
                    VisitedLinkColor = SettingsForm.AccentLine,
                    LinkBehavior = LinkBehavior.AlwaysUnderline,
                    AutoSize = true,
                    MaximumSize = new Size(textWidth, 0),
                    Margin = new Padding(0, LogicalToDeviceUnits(10), 0, 0),
                    UseMnemonic = false,
                };
                linkLabel.LinkClicked += (_, _) => Ui.OpenUrl(l.Url);
                texts.Controls.Add(linkLabel);
            }
            if (footer != null) {
                texts.Controls.Add(new Label {
                    Text = footer,
                    ForeColor = SettingsForm.SubText,
                    AutoSize = true,
                    MaximumSize = new Size(textWidth, 0),
                    Margin = new Padding(0, LogicalToDeviceUnits(14), 0, 0),
                    UseMnemonic = false,
                });
            }

            var acceptButton = new SettingsForm.DarkButton(acceptText, primary: true) { Margin = Padding.Empty };
            acceptButton.Click += (_, _) => {
                accepted = true;
                Close();
            };
            var buttons = new FlowLayoutPanel {
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, LogicalToDeviceUnits(22), 0, 0),
            };
            if (cancelText != null) {
                var cancelButton = new SettingsForm.DarkButton(cancelText, primary: false) { Margin = Padding.Empty };
                cancelButton.Click += (_, _) => Close();
                buttons.Controls.Add(cancelButton);
                acceptButton.Margin = new Padding(0, 0, LogicalToDeviceUnits(8), 0);
                CancelButton = cancelButton;
            } else {
                CancelButton = acceptButton;
            }
            buttons.Controls.Add(acceptButton);
            AcceptButton = acceptButton;

            var layout = new TableLayoutPanel {
                AutoSize = true,
                ColumnCount = 1,
                RowCount = 3,
                Dock = DockStyle.Fill,
            };
            layout.Controls.Add(logo, 0, 0);
            layout.Controls.Add(texts, 0, 1);
            layout.Controls.Add(buttons, 0, 2);
            Controls.Add(layout);
        }

        /// <summary>
        /// Un texto largo (por ejemplo, las novedades de una versión) va en una zona con barra de desplazamiento,
        /// para que la ventana quepa en la pantalla y los botones se vean siempre.
        /// </summary>
        private Control ScrollIfTall(Label label, int width) {
            int maxHeight = Screen.FromPoint(Cursor.Position).WorkingArea.Height * 2 / 5;
            // Con la fuente del mensaje: la etiqueta aún no la ha heredado y mediría con la de Windows, más estrecha
            label.Font = Font;
            Size text = label.GetPreferredSize(new Size(width, 0));
            if (text.Height <= maxHeight) return label;

            label.AutoSize = false;
            label.Size = new Size(width, text.Height);
            return new ScrollView(label, maxHeight, LogicalToDeviceUnits(4), LogicalToDeviceUnits(12));
        }

        /// <summary>
        /// Zona con desplazamiento vertical y una barra fina dibujada a mano: solo el tirador, sin carril.
        /// Se mueve con la rueda, arrastrando el tirador o pulsando en su franja.
        /// </summary>
        private sealed class ScrollView : Control {

            private readonly Control content;
            private readonly int barWidth, barLeft;
            private int offset, dragY = -1, dragOffset;
            private bool hot;

            public ScrollView(Control content, int height, int barWidth, int gap) {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                this.content = content;
                this.barWidth = barWidth;
                barLeft = content.Width + gap;
                Size = new Size(barLeft + barWidth, height);
                Margin = Padding.Empty;
                content.Location = Point.Empty;
                Controls.Add(content);
            }

            private int MaxOffset => content.Height - Height;

            private Rectangle Thumb {
                get {
                    int h = Math.Max(barWidth * 6, Height * Height / content.Height);
                    return new Rectangle(barLeft, (Height - h) * offset / MaxOffset, barWidth, h);
                }
            }

            private void ScrollTo(int value) {
                value = Math.Max(0, Math.Min(MaxOffset, value));
                if (value == offset) return;
                offset = value;
                content.Top = -offset;
                Invalidate();
            }

            // La rueda sobre el texto también llega aquí: la etiqueta no la usa y la pasa a su contenedor
            protected override void OnMouseWheel(MouseEventArgs e) =>
                ScrollTo(offset - e.Delta * SystemInformation.MouseWheelScrollLines * content.Font.Height / 120);

            protected override void OnMouseDown(MouseEventArgs e) {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left || e.X < barLeft) return;
                Rectangle thumb = Thumb;
                if (thumb.Contains(e.Location)) {
                    dragY = e.Y;
                    dragOffset = offset;
                } else {
                    ScrollTo(offset + (e.Y < thumb.Top ? -Height : Height));
                }
            }

            protected override void OnMouseMove(MouseEventArgs e) {
                base.OnMouseMove(e);
                if (dragY >= 0) {
                    Rectangle thumb = Thumb;
                    ScrollTo(dragOffset + (e.Y - dragY) * MaxOffset / Math.Max(1, Height - thumb.Height));
                }
                SetHot(dragY >= 0 || e.X >= barLeft);
            }

            protected override void OnMouseUp(MouseEventArgs e) {
                base.OnMouseUp(e);
                dragY = -1;
                SetHot(e.X >= barLeft && ClientRectangle.Contains(e.Location));
            }

            protected override void OnMouseLeave(EventArgs e) {
                base.OnMouseLeave(e);
                if (dragY < 0) SetHot(false);
            }

            private void SetHot(bool value) {
                if (value == hot) return;
                hot = value;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e) {
                e.Graphics.Clear(BackColor);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var brush = new SolidBrush(hot ? SettingsForm.SubText : SettingsForm.Edge);
                using GraphicsPath path = Ui.RoundedRect(Thumb, barWidth / 2f);
                e.Graphics.FillPath(brush, path);
            }
        }

        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            // Sin el borde de foco en el botón al abrir
            ActiveControl = null;
        }

        protected override void OnFormClosed(FormClosedEventArgs e) {
            base.OnFormClosed(e);
            result.TrySetResult(accepted);
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                logoImage.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
