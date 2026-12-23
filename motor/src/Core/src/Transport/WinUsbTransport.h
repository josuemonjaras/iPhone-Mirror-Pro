// SPDX-License-Identifier: GPL-3.0-only
// iPhone Mirror Pro: transporte directo sobre WinUSB (controlador incluido en
// Windows) para la interfaz de video FF/2A del iPhone.
#pragma once
#include <cstddef>
#include <cstdint>
#include <memory>
#include <optional>
#include <span>
#include <string>
#include <string_view>

namespace iPhoneMirror::transport {
// Ruta de la interfaz de video ya enlazada a WinUSB para este numero de serie.
[[nodiscard]] std::optional<std::wstring> find_winusb_video_interface(std::string_view serial) noexcept;
// La interfaz de video existe pero Windows le asigno otro controlador.
[[nodiscard]] bool video_interface_needs_driver(std::string_view serial) noexcept;
[[nodiscard]] bool usbdk_activation_available() noexcept;

class WinUsbConnection {
public:
    [[nodiscard]] static WinUsbConnection open(const std::wstring& path);
    WinUsbConnection(WinUsbConnection&&) noexcept;
    WinUsbConnection& operator=(WinUsbConnection&&) noexcept;
    ~WinUsbConnection();
    [[nodiscard]] std::size_t read(std::span<std::uint8_t> destination, unsigned timeout_ms);
    void write(std::span<const std::uint8_t> source, unsigned timeout_ms);
    void clear_halt();
    void recover_handshake();
    [[nodiscard]] bool request_normal_configuration();
    void cancel_pending_io() noexcept;
    void clear_io_cancellation() noexcept;
    void close() noexcept;
private:
    struct State;
    explicit WinUsbConnection(std::unique_ptr<State> state);
    std::unique_ptr<State> state_;
};
}
