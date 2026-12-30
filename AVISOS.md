# Avisos y licencias

iPhone Mirror Pro se distribuye bajo **GPL-3.0** (archivo `LICENSE`), porque incluye y modifica un motor con esa licencia. El código fuente completo acompaña al programa en `codigo-fuente.zip`.

| Componente | Origen | Licencia | Uso |
|---|---|---|---|
| Motor `iPhoneMirror.Core` 1.8.6-pre3 | github.com/RayrenSX/iPhoneMirror (revisión en `motor/ORIGEN.txt`) | GPL-3.0 | Protocolo USB, decodificación, Direct3D 11, WASAPI. **Modificado** |
| USBMirror | github.com/elghifari/USBMirror | GPL-3.0 | Solo estudiado; no se incluye su código |
| libusb 1.0 | libusb.info | LGPL-2.1 | Biblioteca dinámica `libusb-1.0.dll`, reemplazable |
| Cabeceras de libusb-win32 | libusb-win32 | LGPL | Solo para compilar; su controlador no se instala |
| Cabeceras ONNX Runtime | Microsoft | MIT | Solo para compilar; función no usada |
| .NET 10 y WPF | Microsoft | MIT | Incluidos en la carpeta del programa |
| UsbDk 1.0.22 | github.com/daynix/UsbDk (Red Hat) | Apache-2.0 | Controlador externo que activa el modo de video |
| pymobiledevice3 11.84.0 y sus dependencias | github.com/doronz88/pymobiledevice3 | GPL-3.0 y otras compatibles (`Licencias/control-python.txt`) | Control con el ratón: envía los toques por USB. Sin modificar |
| Python 3.11 | python.org | PSF-2.0 | Ejecuta `IMPControl.exe`, empaquetado con PyInstaller |
| Imagen de desarrollador de iOS | Apple | Apple | **No se incluye**: se descarga, con permiso, al activar el control |
| WinUSB | Incluido en Windows | Microsoft | Controlador de la interfaz de video |
| Runtime de Visual C++ (`VCRUNTIME140.dll`) | Redistribuible de Microsoft | Microsoft | Lo usa libusb |
| Apple Mobile Device Support | Licencia de Apple; **no se incluye**, se descarga de apple.com al instalar | Apple Inc. | Servicio USB de Apple |

Los textos completos están en la carpeta `Licencias` del programa y, en el código fuente, en `instalador/licencias`, `LICENSE` y `motor/third_party`.

## Cambios hechos al motor (diciembre de 2026)

- `Transport/WinUsbTransport.*` (nuevo): transporte por WinUSB con ocho lecturas en cola.
- `Capture/CaptureSession.*`: uso preferente de WinUSB, error -2120 cuando falta el controlador y vuelta al modo USB normal. Barra de estado real (hora, señal y batería) en lugar de la de demostración. La pantalla quieta ya no provoca reconexiones.
- `Media/MediaFoundationDecoder.*`: entrega inmediata de la última imagen cuando no hay cola.
- `Audio/WasapiRenderer.*`: elección de la salida de audio.
- `Renderer/D3D11PreviewRenderer.*`: modos rellenar y estirar, y mejor nitidez al reducir la imagen.
- `CoreApi.*`: `im_set_audio_output_device` e `im_session_set_window_scaling`.
- `CMakeLists.txt`: recortado a la biblioteca de captura.

iPhone y Apple son marcas de Apple Inc. Este proyecto no está afiliado a Apple.
