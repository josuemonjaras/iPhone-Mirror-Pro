# SPDX-License-Identifier: GPL-3.0-only
"""Ayudante de control de iPhone Mirror Pro: convierte órdenes de la app en toques del iPhone por USB.

Uso: IMPControl <udid> [--red | --emparejar]
Entrada (una orden por línea): d x y borde | m x y | u x y | b home|lock | k [teclas pulsadas] | v tipo base64 … | fin   (x, y entre 0 y 1, en vertical)
Salida: listo | modo | nodisponible | permiso | preparando | bloqueado | nopegado <texto> | copiado imágenes tipo base64 … | nocopiado <texto> | error <texto>
--emparejar solo pide «Confiar» en el iPhone y termina con «emparejado» o «rechazado».
Sin --red nunca se conecta a Internet: si hace falta la firma de Apple responde «permiso» y termina.
"""
import asyncio
import base64
import contextlib
import sys
import threading
import types

# El túnel se hace dentro de este proceso; el adaptador de red virtual (wintun) no se usa ni se distribuye.
_tun = types.ModuleType("pytun_pmd3")
_tun.TunTapDevice = None
sys.modules["pytun_pmd3"] = _tun

HOLD = 0.05


def say(text):
    print(text, flush=True)


async def find(udid):
    from pymobiledevice3 import usbmux

    plain = udid.replace("-", "").lower()
    for d in await usbmux.list_devices():
        if d.connection_type == "USB" and d.serial.replace("-", "").lower() == plain:
            return d.serial
    raise RuntimeError("iPhone no disponible por USB")


async def image_ready(rsd):
    from pymobiledevice3.remote.core_device.hid_service import IndigoHIDService

    return IndigoHIDService.SERVICE_NAME in (rsd.peer_info or {}).get("Services", {})


def reader(loop, queue):
    for line in sys.stdin:
        loop.call_soon_threadsafe(queue.put_nowait, line.split())
    loop.call_soon_threadsafe(queue.put_nowait, ["fin"])


MAX_COPY = 40_000_000


class Board:
    """Avisa a la app cuando se copia algo en el iPhone. Lo que llega del PC no se devuelve."""

    def __init__(self, rsd):
        self.rsd = rsd
        self.lock = asyncio.Lock()  # un cambio propio se conoce antes de mirar qué ha cambiado
        self.last = None

    async def pull(self, policy, timeout):
        from pymobiledevice3.remote.core_device.pasteboard_service import GENERAL_PASTEBOARD, PasteboardService

        async with PasteboardService(self.rsd) as board:
            return await asyncio.wait_for(board.get(GENERAL_PASTEBOARD, policy), timeout)

    async def check(self):
        from pymobiledevice3.remote.core_device import pasteboard_service as ps

        async with self.lock:
            shot = await self.pull(ps.POLICY_PROMISE_SECONDARY, 20)
            change = ps._change_id(shot)
            if change is not None and change == self.last:
                return
            self.last = change
        items = shot.get("pasteboard", {}).get("items") or []
        types = {t for i in items for t in i.get("types") or []}
        found = content(shot)
        # Los enlaces y las páginas web llevan el texto en un formato secundario, y algunas fotos un JPEG además del HEIC.
        if types & USEFUL and (not found or found[0][0] == "public.heic" and types & {"public.jpeg", "public.png"}):
            with contextlib.suppress(asyncio.TimeoutError):
                full = await self.pull(ps.POLICY_ALL_RESOLVED, 90)
                if ps._change_id(full) != change:
                    return  # ya se copió otra cosa: llega su propio aviso
                found = content(full) or found
        if not found:
            if items:
                say("nocopiado formato")
            return
        if sum(len(d) for _, d in found) > MAX_COPY:
            say("nocopiado grande")
            return
        pictures = sum(any(t in ps.IMAGE_UTIS for t in i.get("types") or []) for i in items)
        say(f"copiado {pictures} " + " ".join(f"{u} {base64.b64encode(d).decode()}" for u, d in found))

    async def watch(self):
        from pymobiledevice3.remote.core_device import pasteboard_service as ps
        from pymobiledevice3.services.notification_proxy import NotificationProxyService

        first = True
        while True:
            try:
                async with NotificationProxyService(self.rsd) as notes:
                    await notes.notify_register_dispatch(ps.PASTEBOARD_CHANGED_NOTIFICATION)
                    if first:  # lo que ya había al conectar no se trae
                        async with self.lock:
                            self.last = ps._change_id(await self.pull(ps.POLICY_ALL_PROMISED, 20))
                        first = False
                    else:
                        await self.check()
                    async for note in notes.receive_notification():
                        if note.get("Name") == ps.PASTEBOARD_CHANGED_NOTIFICATION:
                            await self.check()
            except Exception as e:  # noqa: BLE001 - sin portapapeles el control sigue funcionando
                say(f"portapapeles {type(e).__name__}")
            await asyncio.sleep(2)


USEFUL = {
    "public.utf8-plain-text", "public.plain-text", "public.text", "public.url", "com.apple.webarchive",
    "public.png", "public.jpeg", "public.heic", "public.tiff", "com.compuserve.gif", "org.webmproject.webp",
}


def content(shot):
    """Texto o primera imagen de lo copiado, como lista de (tipo, contenido)."""
    from pymobiledevice3.remote.core_device import pasteboard_service as ps

    c = ps.PasteboardContent.from_snapshot(shot)
    text = c.text
    if text is None and c.image is None:
        for item in shot.get("pasteboard", {}).get("items") or []:
            raw = ((item.get("data") or {}).get("public.url") or {}).get("data")
            if isinstance(raw, bytes) and raw and not raw.startswith(b"bplist"):
                text = raw.decode("utf-8", "replace")
                break
    found = [(c.image_uti, c.image)] if c.image is not None else []
    if text:
        found.append(("public.utf8-plain-text", text.encode("utf-8")))
    return found


async def paste(rsd, pairs, board):
    """Pone en el portapapeles del iPhone lo copiado en el PC."""
    from pymobiledevice3.remote.core_device.pasteboard_service import PasteboardService, _change_id, data_item, text_item

    items = []
    for uti, data in zip(pairs[::2], pairs[1::2]):
        raw = base64.b64decode(data)
        items.append(text_item(raw.decode("utf-8")) if uti == "public.utf8-plain-text" else data_item(uti, raw))
    async with board.lock, PasteboardService(rsd) as service:
        reply = await service.set(items)
        board.last = _change_id(reply) or board.last
    if reply.get("command") != "SET_REPLY":
        raise RuntimeError("respuesta inesperada")


async def serve(rsd, hid, queue):
    board = Board(rsd)
    watcher = asyncio.create_task(board.watch())
    held = set()  # teclas pulsadas (usos HID de la página 7)
    down = None  # (x, y, borde) del dedo apoyado
    try:
        while True:
            c = await queue.get()
            # Si se acumulan movimientos solo cuenta el último: así el dedo no va por detrás del ratón.
            while c and c[0] == "m" and not queue.empty() and queue._queue[0] and queue._queue[0][0] == "m":
                c = queue.get_nowait()
            if not c:
                continue
            if c[0] == "fin":
                return
            if c[0] == "k":
                now = {int(v) for v in c[1:]}
                # Modificadores (0xE0 en adelante): se pulsan los primeros y se sueltan los últimos.
                for u in sorted(held - now):
                    await hid.send_button(7, u, 2)
                for u in sorted(now - held, reverse=True):
                    await hid.send_button(7, u, 1)
                held = now
                continue
            if c[0] == "v":
                try:
                    await asyncio.wait_for(paste(rsd, c[1:], board), 25)
                except Exception as e:  # noqa: BLE001 - sin el contenido nuevo no se pega el anterior
                    say(f"nopegado {type(e).__name__}")
                    continue
                keys = [0x19] if 0xE3 in held else [0xE3, 0x19]
                for u in keys:
                    await hid.send_button(7, u, 1)
                await asyncio.sleep(HOLD)
                for u in reversed(keys):
                    await hid.send_button(7, u, 2)
                continue
            if c[0] == "b":
                code = {"home": 0x40, "lock": 0x30}[c[1]]
                await hid.send_button(0x0C, code, 1)
                await asyncio.sleep(HOLD)
                await hid.send_button(0x0C, code, 2)
                continue
            x, y = (min(1.0, max(0.0, float(v))) for v in c[1:3])
            if c[0] == "d":
                if down:
                    await hid.send_digitizer(down[0], down[1], 2, edge=down[2])
                down = (x, y, int(c[3]))
                await hid.send_digitizer(x, y, 0, edge=down[2])
            elif down and c[0] == "m":
                down = (x, y, down[2])
                await hid.send_digitizer(x, y, 1, edge=down[2])
            elif down and c[0] == "u":
                edge, down = down[2], None
                await hid.send_digitizer(x, y, 2, edge=edge)
    finally:
        watcher.cancel()
        with contextlib.suppress(asyncio.CancelledError, Exception):
            await watcher
        for u in sorted(held):
            with contextlib.suppress(Exception):
                await hid.send_button(7, u, 2)
        if down:  # nunca se deja un dedo apoyado
            with contextlib.suppress(Exception):
                await hid.send_digitizer(down[0], down[1], 2, edge=down[2])


async def pair(udid):
    """Pide «Confiar» sin depender de ninguna app de Apple. La clave solo la guarda el servicio USB de Apple."""
    from pymobiledevice3 import exceptions as ex
    from pymobiledevice3 import lockdown as ld

    async def nowhere(self):  # sin copia propia de la clave en la carpeta del usuario
        return None

    ld.LockdownClient.save_pair_record = nowhere
    serial = await find(udid)
    for _ in range(60):
        client = await ld.create_using_usbmux(serial=serial, autopair=False)
        try:
            if not client.paired:
                await client.pair(timeout=120)
            say("emparejado")
            return
        except ex.UserDeniedPairingError:
            say("rechazado")
            return
        except (ex.PasswordRequiredError, ex.PairingDialogResponsePendingError):
            say("bloqueado")
        finally:
            await client.close()
        await asyncio.sleep(3)


async def main(udid, online):
    from pymobiledevice3.lockdown import create_using_usbmux
    from pymobiledevice3.remote.core_device.hid_service import IndigoHIDService
    from pymobiledevice3.remote.userspace_tunnel import UserspaceRsdTunnel
    from pymobiledevice3.services.amfi import AmfiService
    from pymobiledevice3.services.mobile_image_mounter import auto_mount

    queue = asyncio.Queue()
    threading.Thread(target=reader, args=(asyncio.get_running_loop(), queue), daemon=True).start()
    serial = await find(udid)
    lockdown = await create_using_usbmux(serial=serial, autopair=False)
    try:
        # El servicio de toques va por un túnel que iOS ofrece desde la 17.4.
        if tuple(int(n) for n in (lockdown.product_version.split(".") + ["0"])[:2]) < (17, 4):
            say("nodisponible")
            return
        if not await lockdown.get_developer_mode_status():
            with contextlib.suppress(Exception):  # hace visible el interruptor en Ajustes
                await AmfiService(lockdown).reveal_developer_mode_option_in_ui()
            say("modo")
            return
    finally:
        await lockdown.close()
    for attempt in range(2):
        async with UserspaceRsdTunnel(serial=serial, autopair=False) as rsd:
            if await image_ready(rsd):
                async with IndigoHIDService(rsd) as hid:
                    say("listo")
                    await serve(rsd, hid, queue)
                return
            if attempt:
                break
            if not online:
                say("permiso")
                return
            say("preparando")
            told = False
            for _ in range(100):
                try:
                    await auto_mount(rsd)
                    break
                except Exception as e:  # noqa: BLE001
                    if "DeviceLocked" not in str(e):
                        raise
                    if not told:
                        say("bloqueado")
                        told = True
                    await asyncio.sleep(3)
        await asyncio.sleep(1)
    say("nodisponible")


if __name__ == "__main__":
    try:
        asyncio.run(pair(sys.argv[1]) if "--emparejar" in sys.argv[2:] else main(sys.argv[1], "--red" in sys.argv[2:]))
    except KeyboardInterrupt:
        pass
    except BaseException as e:  # noqa: BLE001 - la app muestra el motivo
        say("error " + f"{type(e).__name__}: {e}".replace("\r", " ").replace("\n", " ")[:300])
        sys.exit(1)
