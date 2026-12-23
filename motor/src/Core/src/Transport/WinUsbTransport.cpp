// SPDX-License-Identifier: GPL-3.0-only
#include "Transport/WinUsbTransport.h"
#include <windows.h>
#include <setupapi.h>
#include <cfgmgr32.h>
#include <winusb.h>
#include <algorithm>
#include <array>
#include <cstring>
#include <cwctype>
#include <format>
#include <stdexcept>
#include <vector>

namespace iPhoneMirror::transport {
namespace {
constexpr GUID VideoGuid{0x6B3D1F0A,0x7C52,0x4E0B,{0x9A,0x41,0x2E,0x5D,0x8F,0x1C,0x7A,0x90}};
constexpr std::size_t ReadCount = 8, ReadBytes = 256 * 1024;

std::wstring plain(std::wstring_view text) {
    std::wstring result;
    for (const auto c : text) if (c != L'-') result.push_back(static_cast<wchar_t>(std::towupper(c)));
    return result;
}
bool parent_matches(DEVINST node, std::string_view serial) {
    DEVINST parent{}; wchar_t id[MAX_DEVICE_ID_LEN]{};
    if (CM_Get_Parent(&parent, node, 0) != CR_SUCCESS ||
        CM_Get_Device_IDW(parent, id, MAX_DEVICE_ID_LEN, 0) != CR_SUCCESS) return false;
    const std::wstring_view full(id);
    const auto slash = full.rfind(L'\\');
    return slash != full.npos && !serial.empty() &&
        plain(full.substr(slash + 1)) == plain(std::wstring(serial.begin(), serial.end()));
}
struct DeviceSet {
    HDEVINFO value;
    ~DeviceSet() { if (value != INVALID_HANDLE_VALUE) SetupDiDestroyDeviceInfoList(value); }
};
[[noreturn]] void fail(const char* operation, DWORD code = GetLastError()) {
    throw std::runtime_error(std::format("{} failed: win32={}", operation, code));
}
}

std::optional<std::wstring> find_winusb_video_interface(std::string_view serial) noexcept try {
    DeviceSet set{SetupDiGetClassDevsW(&VideoGuid, nullptr, nullptr, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE)};
    if (set.value == INVALID_HANDLE_VALUE) return std::nullopt;
    SP_DEVICE_INTERFACE_DATA item{sizeof(item)};
    for (DWORD i{}; SetupDiEnumDeviceInterfaces(set.value, nullptr, &VideoGuid, i, &item); ++i) {
        std::vector<std::byte> bytes(4096);
        auto* detail = reinterpret_cast<SP_DEVICE_INTERFACE_DETAIL_DATA_W*>(bytes.data());
        detail->cbSize = sizeof(*detail);
        SP_DEVINFO_DATA info{sizeof(info)};
        if (SetupDiGetDeviceInterfaceDetailW(set.value, &item, detail,
                static_cast<DWORD>(bytes.size()), nullptr, &info) && parent_matches(info.DevInst, serial))
            return std::wstring(detail->DevicePath);
    }
    return std::nullopt;
} catch (...) { return std::nullopt; }

bool video_interface_needs_driver(std::string_view serial) noexcept try {
    DeviceSet set{SetupDiGetClassDevsW(nullptr, L"USB", nullptr, DIGCF_PRESENT | DIGCF_ALLCLASSES)};
    if (set.value == INVALID_HANDLE_VALUE) return false;
    SP_DEVINFO_DATA info{sizeof(info)};
    for (DWORD i{}; SetupDiEnumDeviceInfo(set.value, i, &info); ++i) {
        std::array<wchar_t, 2048> ids{}; DWORD type{};
        if (!SetupDiGetDeviceRegistryPropertyW(set.value, &info, SPDRP_COMPATIBLEIDS, &type,
                reinterpret_cast<BYTE*>(ids.data()), sizeof(ids) - 4, nullptr)) continue;
        for (const wchar_t* id = ids.data(); *id; id += std::wcslen(id) + 1)
            if (_wcsnicmp(id, L"USB\\Class_FF&SubClass_2A", 24) == 0 && parent_matches(info.DevInst, serial))
                return !find_winusb_video_interface(serial);
    }
    return false;
} catch (...) { return false; }

bool usbdk_activation_available() noexcept {
    wchar_t path[MAX_PATH]{};
    const auto length = GetSystemDirectoryW(path, MAX_PATH);
    if (!length || length > MAX_PATH - 20) return false;
    wcscat_s(path, L"\\UsbDkHelper.dll");
    return GetFileAttributesW(path) != INVALID_FILE_ATTRIBUTES;
}

struct WinUsbConnection::State {
    struct Slot { OVERLAPPED io{}; std::vector<std::uint8_t> bytes; bool pending{}; DWORD ready{}; bool done{}; };
    HANDLE file{INVALID_HANDLE_VALUE};
    WINUSB_INTERFACE_HANDLE usb{};
    UCHAR in{}, out{};
    std::array<Slot, ReadCount> slots;
    std::size_t head{}, offset{};
    bool reading{};
    HANDLE cancelled{CreateEventW(nullptr, TRUE, FALSE, nullptr)};
    HANDLE write_event{CreateEventW(nullptr, TRUE, FALSE, nullptr)};

    void submit(Slot& slot) {
        ResetEvent(slot.io.hEvent);
        const auto event = slot.io.hEvent; slot.io = {}; slot.io.hEvent = event;
        slot.done = false; slot.ready = 0;
        if (!WinUsb_ReadPipe(usb, in, slot.bytes.data(), static_cast<ULONG>(slot.bytes.size()), nullptr, &slot.io) &&
            GetLastError() != ERROR_IO_PENDING) { slot.pending = false; fail("QuickTime bulk read"); }
        slot.pending = true;
    }
    void stop_reads() noexcept {
        if (usb && reading) {
            WinUsb_AbortPipe(usb, in);
            // Los buffers no se liberan hasta que el controlador los devuelva.
            for (auto& slot : slots) if (slot.pending) {
                DWORD n{}; WinUsb_GetOverlappedResult(usb, &slot.io, &n, TRUE); slot.pending = false; slot.done = false;
            }
        }
        reading = false; head = offset = 0;
    }
    ~State() {
        stop_reads();
        if (usb) WinUsb_Free(usb);
        if (file != INVALID_HANDLE_VALUE) CloseHandle(file);
        for (auto& slot : slots) if (slot.io.hEvent) CloseHandle(slot.io.hEvent);
        CloseHandle(cancelled); CloseHandle(write_event);
    }
};

WinUsbConnection::WinUsbConnection(std::unique_ptr<State> state) : state_(std::move(state)) {}
WinUsbConnection::WinUsbConnection(WinUsbConnection&&) noexcept = default;
WinUsbConnection& WinUsbConnection::operator=(WinUsbConnection&&) noexcept = default;
WinUsbConnection::~WinUsbConnection() = default;

WinUsbConnection WinUsbConnection::open(const std::wstring& path) {
    auto state = std::make_unique<State>();
    state->file = CreateFileW(path.c_str(), GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
        nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
    if (state->file == INVALID_HANDLE_VALUE) fail("open WinUSB video interface");
    if (!WinUsb_Initialize(state->file, &state->usb)) fail("WinUsb_Initialize");
    USB_INTERFACE_DESCRIPTOR descriptor{};
    if (!WinUsb_QueryInterfaceSettings(state->usb, 0, &descriptor)) fail("WinUsb_QueryInterfaceSettings");
    if (descriptor.bInterfaceClass != 0xFF || descriptor.bInterfaceSubClass != 0x2A)
        throw std::runtime_error("WinUSB interface is not the QuickTime video interface");
    for (UCHAR i{}; i < descriptor.bNumEndpoints; ++i) {
        WINUSB_PIPE_INFORMATION pipe{};
        if (!WinUsb_QueryPipe(state->usb, 0, i, &pipe) || pipe.PipeType != UsbdPipeTypeBulk) continue;
        (USB_ENDPOINT_DIRECTION_IN(pipe.PipeId) ? state->in : state->out) = pipe.PipeId;
    }
    if (!state->in || !state->out) throw std::runtime_error("QuickTime bulk endpoints are missing");
    for (auto& slot : state->slots) {
        slot.bytes.resize(ReadBytes);
        slot.io.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        if (!slot.io.hEvent) fail("CreateEvent");
    }
    return WinUsbConnection(std::move(state));
}

std::size_t WinUsbConnection::read(std::span<std::uint8_t> destination, unsigned timeout_ms) {
    if (!state_ || destination.empty()) throw std::invalid_argument("invalid QuickTime USB read");
    auto& s = *state_;
    if (!s.reading) { s.reading = true; s.head = s.offset = 0; for (auto& slot : s.slots) s.submit(slot); }
    auto& slot = s.slots[s.head];
    if (!slot.done) {
        // Un tiempo agotado nunca cancela la lectura: los bytes no se pierden.
        const HANDLE events[]{slot.io.hEvent, s.cancelled};
        const auto wait = WaitForMultipleObjects(2, events, FALSE, timeout_ms);
        if (wait != WAIT_OBJECT_0) return 0;
        DWORD n{};
        const BOOL ok = WinUsb_GetOverlappedResult(s.usb, &slot.io, &n, FALSE);
        const auto error = GetLastError();
        slot.pending = false;
        if (!ok) fail("QuickTime bulk read", error);
        slot.done = true; slot.ready = n; s.offset = 0;
    }
    const auto amount = std::min<std::size_t>(destination.size(), slot.ready - s.offset);
    std::memcpy(destination.data(), slot.bytes.data() + s.offset, amount);
    s.offset += amount;
    if (s.offset >= slot.ready) { s.offset = 0; s.submit(slot); s.head = (s.head + 1) % ReadCount; }
    return amount;
}

void WinUsbConnection::write(std::span<const std::uint8_t> source, unsigned timeout_ms) {
    if (!state_ || source.empty()) throw std::invalid_argument("invalid QuickTime USB write");
    auto& s = *state_;
    OVERLAPPED io{}; io.hEvent = s.write_event; ResetEvent(io.hEvent);
    if (!WinUsb_WritePipe(s.usb, s.out, const_cast<PUCHAR>(source.data()),
            static_cast<ULONG>(source.size()), nullptr, &io) && GetLastError() != ERROR_IO_PENDING)
        fail("QuickTime bulk write");
    const bool timed_out = WaitForSingleObject(io.hEvent, timeout_ms) != WAIT_OBJECT_0;
    if (timed_out) WinUsb_AbortPipe(s.usb, s.out);
    DWORD n{};
    if (!WinUsb_GetOverlappedResult(s.usb, &io, &n, TRUE)) fail("QuickTime bulk write", timed_out ? WAIT_TIMEOUT : GetLastError());
    if (n != source.size()) throw std::runtime_error("QuickTime bulk write was incomplete");
}

namespace {
bool vendor_out(HANDLE usb, UCHAR request, USHORT value, USHORT index) {
    WINUSB_SETUP_PACKET packet{0x40, request, value, index, 0};
    OVERLAPPED io{}; io.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (!io.hEvent) return false;
    BOOL ok = WinUsb_ControlTransfer(usb, packet, nullptr, 0, nullptr, &io);
    if (!ok && GetLastError() == ERROR_IO_PENDING) { DWORD n{}; ok = WinUsb_GetOverlappedResult(usb, &io, &n, TRUE); }
    CloseHandle(io.hEvent); return ok != FALSE;
}
}

void WinUsbConnection::clear_halt() {
    if (!state_ || state_->reading) return;
    WinUsb_ResetPipe(state_->usb, state_->in); WinUsb_ResetPipe(state_->usb, state_->out);
}
void WinUsbConnection::recover_handshake() {
    if (state_ && !vendor_out(state_->usb, 0x40, 0x6400, 0x6400)) fail("recover QuickTime handshake");
}
bool WinUsbConnection::request_normal_configuration() {
    if (!state_) throw std::runtime_error("QuickTime handle is closed");
    state_->stop_reads();
    return vendor_out(state_->usb, 0x52, 0, 0);
}
void WinUsbConnection::cancel_pending_io() noexcept { if (state_) SetEvent(state_->cancelled); }
void WinUsbConnection::clear_io_cancellation() noexcept { if (state_) ResetEvent(state_->cancelled); }
void WinUsbConnection::close() noexcept { state_.reset(); }
}
