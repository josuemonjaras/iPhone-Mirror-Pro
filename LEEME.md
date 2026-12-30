# iPhone Mirror Pro

Muestra la pantalla completa del iPhone y reproduce su audio en Windows 10 y 11, solo por cable USB. También permite **mover el iPhone con el ratón**, por el mismo cable. La imagen y el sonido no salen del PC ni se guardan; sin cuentas y sin telemetría.

## Instalarlo

Haz doble clic en el instalador. Comprueba qué le falta al PC, lo instala y pide permiso de administrador **una sola vez**. Hace falta Internet si el PC no tiene el servicio USB de Apple (38 MB): su licencia no permite incluirlo, así que se descarga de apple.com y se comprueba que sea el archivo exacto. Si Windows muestra «Windows protegió su PC», es porque el instalador no lleva firma digital comercial: *Más información > Ejecutar de todas formas*.

## Usarlo

1. Conecta el iPhone con un cable **de datos** (USB-C o Lightning) y desbloquéalo. El instalador te pedirá desenchufarlo antes de empezar; conéctalo cuando termine.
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
| Ctrl+T | Activar o apagar el control con el ratón |

Modos de imagen: **Ajustar** (toda la pantalla, sin deformar), **Rellenar** (recorta) y **Estirar** (deforma). La barra flotante aparece al mover el ratón.

## Mover el iPhone con el ratón

Actívalo con el botón del ratón de la barra flotante, con **Ctrl+T** o en Ajustes.

| Ratón | iPhone |
|---|---|
| Clic / mantener pulsado | Tocar / mantener el dedo |
| Arrastrar | Deslizar (también desde los bordes: inicio, volver, centro de control) |
| Rueda | Desplazar |
| Clic central | Ir a inicio |
| Clic derecho | Mostrar u ocultar la barra de controles |

El **teclado del PC** escribe en el iPhone. Ctrl hace de Comando (Ctrl+C y Ctrl+V funcionan). Se escribe lo que marca cada tecla de tu PC (ñ, tildes, @…), según el teclado del iPhone que elijas en *Ajustes > Teclado del iPhone* (Latinoamérica, España u otro). Si cambias el teclado en el iPhone, reinícialo para que lo aplique. **Pegar desde el PC:** copia una imagen (desde el navegador, un recorte de pantalla o hasta 10 archivos de imagen del Explorador) o un texto en Windows, toca el cuadro de texto en el iPhone y pulsa Ctrl+V. Lo copiado solo se lee en ese momento, va por el cable y no se guarda en el PC. La app del iPhone tiene que admitir pegar imágenes. **Copiar del iPhone al PC:** con el control activo, copia un texto, un enlace o una imagen en el iPhone (con el menú Copiar o con Ctrl+C) y pégalo en Windows con Ctrl+V. Va por el cable y no se guarda en ningún archivo; ten en cuenta que todo lo que copies en el iPhone, también una contraseña, queda en el portapapeles de Windows. Si copias varias fotos pasa la primera, y los videos y archivos no se pueden pasar. El latinoamericano de iOS no ofrece `<` ni `>`. F11, Esc (en pantalla completa), Ctrl+T, Ctrl+R, Ctrl+1 y Ctrl+2 siguen siendo de la app.

Con el control activo el doble clic va al iPhone; la pantalla completa sigue en F11.

La primera vez:

1. En el iPhone: **Ajustes > Privacidad y seguridad > Modo de desarrollador**, actívalo y reinicia. Reduce parte de la protección del iPhone mientras está activo; se quita en el mismo sitio.
2. La app pide permiso para instalar un componente de Apple. Lo descarga de GitHub y pide su firma a Apple, a la que envía identificadores del chip del iPhone. Aparte de la instalación, **es lo único que usa Internet** y puede repetirse al reiniciar el iPhone.

## Qué necesita

El instalador pone lo que falte:

- **Windows 10 (versión 1809 o posterior) u 11, de 64 bits**, con procesador Intel o AMD. No funciona en Windows de 32 bits ni ARM.
- **iPhone**: la pantalla y el audio usan una función que iOS ofrece por cable desde hace años; el control con ratón y teclado necesita iOS 17.4 o posterior. Probado solo con un iPhone Air (iOS 26).
- **Servicio USB de Apple**: vale el que instala este programa, iTunes o **Dispositivos Apple** de Microsoft Store.
- **UsbDk**: activa el modo de video del iPhone.
- **Funciones multimedia**: solo faltan en las ediciones N de Windows.
- **WinUSB** en la interfaz de video del iPhone. El instalador lo deja preparado; si falta, la app muestra el botón **Asignar controlador**. Mientras esté asignado, compartir Internet por USB puede no funcionar. Windows puede devolverla a Apple cada vez que reaparece; por eso ese botón crea también la tarea **iPhone Mirror Pro - Controlador**, que se ejecuta como SYSTEM desde `Archivos de programa` y solo repite esa asignación cuando la app la inicia. Se quita en *Ajustes > Mantener asignado* o al desinstalar. Todo se revierte en *Ajustes > Restaurar controlador de Apple*.

## Si algo falla

| Mensaje | Qué hacer |
|---|---|
| Conecta tu iPhone | Prueba otro cable o puerto; muchos cables solo cargan |
| Toca «Confiar» | Desbloquea el iPhone; si no sale el aviso, pulsa el botón de la app |
| Iniciando el servicio USB de Apple | Abre Dispositivos Apple una vez, o reinicia el PC |
| Falta el componente USB de Apple | Ejecuta otra vez el instalador con Internet |
| El iPhone no envió imagen | Desbloquéalo, pulsa Conectar; si sigue, reconecta el cable |
| Otra aplicación está usando la pantalla | Cierra USB Mirror |

Registros técnicos, sin contenido del iPhone: `%LOCALAPPDATA%\iPhoneMirrorPro`.

## Límites conocidos

- **Contenido con DRM** (Netflix y similares): iOS no lo entrega por USB: sale en negro o con un aviso de HDCP. No se intenta evitar. El botón **Ver en Windows** de la barra pausa el iPhone y abre el servicio oficial en Microsoft Edge, donde entras con tu cuenta. Para volver, pulsa **Conectar**.
- **Llamadas**: iOS corta el audio por USB durante una llamada. La app vuelve a pedirlo después.
- **Pantalla quieta al conectar**: iOS no envía imagen hasta que algo se mueve; desliza la pantalla del iPhone.
- **Teléfono en vertical**: en un monitor horizontal quedan bandas negras con el modo Ajustar.
- **Control**: un solo dedo, sin pellizcar.

## Cómo funciona

`iPhone → USB (H.264 + PCM 48 kHz) → WinUSB → motor C++ → Media Foundation/GPU → Direct3D 11` y `PCM → WASAPI`.

- `src/App`: interfaz en C#/.NET 10 con WPF. El video va en una ventana nativa que dibuja el motor.
- `src/Control`: `IMPControl.exe`, ayudante en Python que convierte el ratón en toques.
- `src/Driver`: `IMPDriver.exe`, asigna o devuelve el controlador de la interfaz de video.
- `motor`: biblioteca C++20 de captura (ver `AVISOS.md`).
- `instalador` y `compilar.ps1`: compilación Release x64 e instalador.
