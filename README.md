# iPhone Mirror Pro

Aplicación de escritorio para duplicar la pantalla del iPhone y reproducir su audio por USB en Windows 11 x64, y para manejarlo con el ratón y el teclado del PC. La transmisión es local. No requiere Wi-Fi.

> Proyecto independiente. No está afiliado a Apple Inc. ni cuenta con su aprobación o patrocinio. iPhone y Apple son marcas de Apple Inc.

## Instalación

1. Instala Dispositivos Apple y conecta el iPhone desbloqueado con un cable USB de datos. Acepta la solicitud de confianza en el teléfono.
2. Descarga [iPhoneMirrorPro-1.3.0-x64.exe](https://github.com/josuemonjaras/iPhone-Mirror-Pro/releases/download/v1.3.0/iPhoneMirrorPro-1.3.0-x64.exe) y verifica su SHA-256 con [SHA256SUMS.txt](https://github.com/josuemonjaras/iPhone-Mirror-Pro/releases/download/v1.3.0/SHA256SUMS.txt).
3. Ejecuta el instalador. El motor requiere UsbDk y WinUSB en la interfaz de video. La instalación de controladores puede solicitar permisos de administrador. El instalador no tiene firma digital, así que Windows puede mostrar una advertencia.
4. Cierra otras aplicaciones de duplicación y abre iPhone Mirror Pro. Si solicita asignar WinUSB, considera que puede afectar el uso compartido de Internet por cable. Puedes restaurar el controlador de Apple desde Ajustes.

## Uso

Pulsa **F11** para entrar en pantalla completa y **Esc** para salir. Usa **Ctrl+1** o **Ctrl+2** para elegir monitor. El modo **Ajustar** conserva la imagen completa. En vertical deja bandas laterales. **Rellenar** recorta y **Estirar** cambia las proporciones.

Con el **control** activo (**Ctrl+T**), el ratón toca y desliza en el iPhone y el teclado del PC escribe en él. Es opcional: requiere el Modo de desarrollador del iPhone, que reduce parte de su protección, y un componente de Apple que la app descarga con tu permiso. Es lo único que usa Internet, y envía a Apple identificadores del chip del iPhone para obtener su firma.

Con el control activo, **Ctrl+V** pega en el iPhone la imagen, los archivos de imagen o el texto copiados en Windows. iOS puede pedir permiso cada vez.

El video protegido (DRM) no se muestra en la ventana. El botón **▶** pausa el iPhone y abre el servicio oficial en Microsoft Edge.

Consulta [la guía de uso](LEEME.md) para ver los demás atajos y solucionar problemas. La transmisión se probó con un iPhone Air en una PC con Windows 11 Pro. La tasa de cuadros varía con el contenido. Algunas apps restringen la captura de imagen o sonido.

## Desarrollo

| Componente | Tecnología |
| --- | --- |
| Interfaz | C#, .NET 10, WPF y XAML |
| Captura y transporte | C++20, WinUSB y libusb |
| Video | H.264, Media Foundation y Direct3D 11 |
| Audio | PCM y WASAPI |
| Control | Python 3.11 y pymobiledevice3 |
| Instalador | Inno Setup |

Para compilar, usa una consola de herramientas nativas x64 de Visual Studio con MSVC, Windows SDK 10.0.26100, .NET SDK 10, Python 3.11, CMake y Ninja. Ejecuta `powershell -File .\compilar.ps1`. Usa una carpeta de salida corta, nueva y exclusiva del proyecto porque el script sincroniza su subcarpeta src con robocopy /MIR. Para generar el instalador, proporciona también las rutas a ISCC.exe y al MSI de UsbDk mediante los parámetros -Iscc y -UsbDk.

## Licencia y procedencia

[GPL-3.0-only](LICENSE). El motor adapta [RayrenSX/iPhoneMirror](https://github.com/RayrenSX/iPhoneMirror/tree/e3005169bb236892a3b7e654056db53e33facba5). Consulta [los cambios y créditos](AVISOS.md) y [las licencias de terceros](motor/THIRD_PARTY_NOTICES.md), con los textos de UsbDk y .NET en [instalador/licencias](instalador/licencias).

