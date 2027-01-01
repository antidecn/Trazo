<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/logotipo-claro.png">
    <img src="docs/logotipo-oscuro.png" height="48" alt="Trazo">
  </picture>
</p>

<p align="center">
  Capturas de pantalla para Windows con anotaciones, cuentagotas y lectura de texto.<br>
  Ligera, sin conexión a internet y sin nada en segundo plano más allá de su icono en la bandeja.
</p>

<p align="center">
  <img src="docs/capturas/anotaciones.png" alt="Panel de analítica capturado con un rectángulo seleccionado y su barra encima, una flecha, un texto y los clientes pixelados, y la barra de herramientas de Trazo">
</p>

---

## Qué hace

Pulsa <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>S</kbd>, elige una zona de la pantalla y:

- **Anótala** con rectángulos, elipses, flechas, líneas, texto y un **subrayador** que resalta sin tapar.
- **Pinta flechas a mano**: Trazo endereza el recorrido en tramos rectos, en ángulo recto o redondeados.
- **Pixela** lo que no quieras enseñar.
- **Lee el texto** de la zona y cópialo, con el OCR que incluye Windows (o arrastra con el botón derecho para leerlo directamente).
- **Copia el color** de cualquier píxel con el cuentagotas, en formato `#RRGGBB`.
- **Copia o guarda** la imagen, con esquinas redondeadas y borde si lo activas.

Cada objeto que dibujas queda seleccionado, con una barra pequeña encima para cambiarle el color, el relleno o el grosor, duplicarlo o borrarlo. Se puede mover y redimensionar en cualquier momento.

Además, la zona se puede mover y redimensionar, hay guías para alinear (el botón del imán, junto a la barra, o <kbd>Ctrl</kbd>+<kbd>R</kbd>), la barra de herramientas se puede ordenar a tu gusto y Trazo recuerda la última herramienta y estilo que usaste.

| Pintar flecha | Lectura de texto |
|---|---|
| <img src="docs/capturas/flecha-pintada.png" alt="Flecha pintada a mano que Trazo ha enderezado en tramos rectos, del indicador de ingresos al punto del gráfico donde empieza a subir"> | <img src="docs/capturas/ocr.png" alt="Líneas de código leídas con OCR y copiadas al portapapeles"> |
| **Cuentagotas** | **Subrayador** |
| <img src="docs/capturas/cuentagotas.png" alt="Lupa del cuentagotas sobre la leyenda de un gráfico, con su color #8B5CF6"> | <img src="docs/capturas/subrayador.png" alt="Dos frases de un correo resaltadas con el subrayador en amarillo y verde"> |

## Atajos principales

| Acción | Atajo |
|---|---|
| Hacer una captura | <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>S</kbd> (configurable) |
| Rectángulo · Elipse · Flecha · Línea · Texto | <kbd>R</kbd> · <kbd>E</kbd> · <kbd>A</kbd> · <kbd>L</kbd> · <kbd>T</kbd> |
| Pintar flecha · Subrayador · Pixelar | <kbd>F</kbd> · <kbd>H</kbd> · <kbd>P</kbd> |
| Cuentagotas · Leer texto | <kbd>I</kbd> · <kbd>O</kbd> |
| Copiar y cerrar · Guardar | <kbd>Ctrl</kbd>+<kbd>C</kbd> o <kbd>Intro</kbd> · <kbd>Ctrl</kbd>+<kbd>S</kbd> |
| Deshacer · Duplicar · Borrar | <kbd>Ctrl</kbd>+<kbd>Z</kbd> · <kbd>Ctrl</kbd>+<kbd>D</kbd> · <kbd>Supr</kbd> |
| Cerrar sin guardar | <kbd>Esc</kbd> |

Con <kbd>Mayús</kbd> las líneas quedan rectas y las figuras, cuadradas o circulares. La lista completa está en **Ayuda**, dentro de la configuración.

## Instalación

Descarga `Trazo-<versión>.msi` desde **Releases** y ábrelo. Puedes instalarlo solo para ti (sin permisos de administrador) o para todos los usuarios.

> [!NOTE]
> El instalador no está firmado, así que Windows puede mostrar *"Windows protegió su PC"*. Pulsa **Más información → Ejecutar de todas formas**.

- **Requisitos:** Windows 10 (1903 o posterior) o Windows 11.
- **Actualizar:** **Buscar actualizaciones…** en el menú de la bandeja o en la configuración. Si quieres, Trazo puede avisarte de las versiones nuevas (viene desactivado); nunca instala nada sin preguntar.
- **Desinstalar:** desde *Configuración → Aplicaciones*. Trazo pregunta si quieres borrar también tu configuración.

## Consumo de recursos

Trazo pasa casi todo el tiempo esperando el atajo, así que en reposo no gasta procesador y apenas ocupa memoria. Al terminar una captura libera lo que ha usado:

| Trazo 1.6.0 | Procesador | Memoria (RAM) |
|---|---|---|
| En reposo | **0 %** | **~1 MB** |
| Haciendo una captura | 0,3 % de media | ~40 MB |
| Después de capturar | **0 %** | **1–2 MB** |

Se abre en **0,15 s** y ocupa **0,9 MB** en disco. Tras cinco capturas seguidas la memoria vuelve siempre al mismo punto, sin crecer.

Comparado en el mismo equipo con otros programas de capturas:

| | Trazo | Otros programas |
|---|---|---|
| RAM en reposo, esperando en la bandeja | **~1 MB** | 27–31 MB |
| RAM después de capturar | **1–2 MB** | 47–168 MB |
| Espacio en disco | **0,9 MB** | 5,3–586 MB |

El informe completo de la comparativa está en [docs/Comparativa-recursos.pdf](docs/Comparativa-recursos.pdf).

## Para desarrolladores

Necesitas Windows con el [SDK de .NET](https://dotnet.microsoft.com/download) y el paquete de destino de .NET Framework 4.8.

```powershell
dotnet build Trazo.csproj -c Release                         # aplicación
dotnet build installer\Trazo.Installer.wixproj -c Release    # instalador MSI
```

| Dónde | Qué hay |
|---|---|
| `CaptureOverlay*.cs`, `Shapes.cs` | La pantalla de captura, sus herramientas y lo que se dibuja |
| `OcrService.cs` | Lectura de texto con el OCR de Windows |
| `SettingsForm.cs`, `AppSettings.cs` | Configuración, guardada en `%AppData%\Trazo` |
| `TrayContext.cs`, `Updater.cs` | Icono de la bandeja, atajo global y actualizaciones |
| `Ui.cs`, `UiFont.cs`, `Icons.cs` | Estilo compartido, tipografía e iconos dibujados por código |
| `assets/` | Isotipo y logotipo (`Trazo-simbolo.ai`), tipografía y el script que genera los iconos |
| `installer/` | Instalador MSI con el aspecto de Trazo ([cómo funciona](installer/README.md)) |

La versión se cambia en `Trazo.csproj` (`Version`) y en `installer\Trazo.Installer.wixproj` (`AppVersion`). Para publicarla, crea una Release con la etiqueta `v<versión>` y adjunta el `.msi`.

## Licencia

Trazo tiene el código visible, pero **no es software libre**: puedes usarlo, compilarlo y hacer un fork, pero no usarlo con fines comerciales ni distribuirlo como propio. Los términos completos están en [LICENSE](LICENSE).

Las tipografías [Onest](https://github.com/googlefonts/onest) y [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) se distribuyen con la SIL Open Font License ([licencia de Onest](assets/Onest-OFL.txt), [licencia de JetBrains Mono](assets/JetBrainsMono-OFL.txt)).

© 2026 [Antidecn](https://github.com/antidecn)
