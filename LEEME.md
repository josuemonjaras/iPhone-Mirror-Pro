# iPhone Mirror Pro

Muestra la pantalla completa del iPhone y reproduce su audio en Windows 11, solo por cable USB. Todo ocurre en el PC: sin Internet, sin cuentas, sin telemetría y sin guardar imagen ni sonido.

## Usarlo

1. Conecta el iPhone con un cable USB-C **de datos** y desbloquéalo.
2. La primera vez, toca **Confiar** en el iPhone y escribe tu código.
3. Abre **iPhone Mirror Pro**. Se conecta solo en unos segundos.

| Atajo | Acción |
|---|---|
| F11 o doble clic | Entrar o salir de pantalla completa |
| Esc | Salir de pantalla completa |
| M | Silenciar |
| ↑ / ↓ | Volumen |
| Ctrl+1 / Ctrl+2 | Monitor principal / segundo monitor |
| Ctrl+R | Reconectar el iPhone |

Modos de imagen: **Ajustar** (toda la pantalla, sin deformar), **Rellenar** (recorta) y **Estirar** (deforma). La barra flotante aparece al mover el ratón.

## Qué necesita

- Windows 11 x64 y la aplicación **Dispositivos Apple** de Microsoft Store (aporta el servicio USB de Apple).
- **UsbDk**: activa el modo de video del iPhone. El instalador lo ofrece si falta.
- **WinUSB** en la interfaz de video del iPhone. Si falta, la app muestra el botón **Asignar controlador**. Mientras esté asignado, compartir Internet por USB puede no funcionar. Se revierte en *Ajustes > Restaurar controlador de Apple*.

## Si algo falla

| Mensaje | Qué hacer |
|---|---|
| Conecta tu iPhone | Prueba otro cable o puerto; muchos cables solo cargan |
| Toca «Confiar» | Desbloquea el iPhone; si no sale el aviso, abre Dispositivos Apple |
| Iniciando el servicio USB de Apple | Abre Dispositivos Apple una vez |
| El iPhone no envió imagen | Desbloquéalo, pulsa Conectar; si sigue, reconecta el cable |
| Otra aplicación está usando la pantalla | Cierra USB Mirror |

Registros técnicos, sin contenido del iPhone: `%LOCALAPPDATA%\iPhoneMirrorPro`.

## Límites conocidos

- **Contenido con DRM** (Netflix y similares): iOS lo envía en negro. No se intenta evitar.
- **Hora 9:41 en la barra de estado**: la pone iOS en el modo de captura por USB. El modo alternativo muestra otra señal, pero obliga a decodificar por CPU y bajó a unos 16 FPS.
- **Llamadas**: iOS corta el audio por USB durante una llamada. La app vuelve a pedirlo después.
- **Teléfono en vertical**: en un monitor horizontal quedan bandas negras con el modo Ajustar.
- No permite controlar el iPhone desde el PC.

## Cómo funciona

`iPhone → USB (H.264 + PCM 48 kHz) → WinUSB → motor C++ → Media Foundation/GPU → Direct3D 11` y `PCM → WASAPI`.

- `src/App`: interfaz en C#/.NET 10 con WPF. El video va en una ventana nativa que dibuja el motor.
- `src/Driver`: `IMPDriver.exe`, asigna o devuelve el controlador de la interfaz de video.
- `motor`: biblioteca C++20 de captura (ver `AVISOS.md`).
- `instalador` y `compilar.ps1`: compilación Release x64 e instalador.
