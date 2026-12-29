// SPDX-License-Identifier: GPL-3.0-only
using System.Runtime.InteropServices;
namespace IMP;

enum CaptureState { Idle, ActivatingUsb, WaitingForDevice, Handshaking, Streaming, Stopping, Stopped, Error }
enum FailureKind { None, UsbConnection, SessionCreation, Driver, VideoStream, InvalidVideoDimensions, NoVideoFrames,
    SystemClosed, DeviceDisconnected, Timeout, ExistingSession, ChildProcessExited, Unknown = 100 }
enum ConnectionState { Disconnected, UsbPresentNoMux, Connected, Paired, Ready, Error }

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct DeviceInfo
{
    public uint Size, Api, DeviceId, MuxPort; public ConnectionState State; public int Usb, PairRecord, Lockdown;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Udid;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ProductType;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string OsVersion;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Connection;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 192)] public string Status;
}
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct CaptureStatus
{
    public uint Size, Api; public CaptureState State; public uint Width, Height; public double Fps, LatencyMs;
    public ulong VideoFrames, AudioPackets; public uint SampleRate, Channels; public FailureKind Failure; public int Stage, ErrorCode;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 192)] public string Message;
}
[StructLayout(LayoutKind.Sequential)]
struct CaptureOptions
{
    public uint Size, Api, Width, Height, Fps; public int PlayAudio; public float Volume;
    public uint Hpd0, Hpd1, UsbMode, Decoder, Color;
}
[StructLayout(LayoutKind.Sequential)]
struct AudioPacketInfo { public uint Size, Api; public ulong Sequence; public uint SampleRate; public ushort Channels, Bits; }
[StructLayout(LayoutKind.Sequential)]
struct VideoOutputStatus
{
    public uint Size, Api, MonitorHdr; public int SourceHdrKnown, SourceHdr, HdrSurface, HdrEffective;
    public uint ColorPref, ReqDecoder, AppliedDecoder, SwitchState, DecoderMode; public ulong ReqGen, AppliedGen;
}

/// <summary>API C del motor (iPhoneMirror.Core.dll).</summary>
static class Core
{
    public const uint Api = 18; const string D = "iPhoneMirror.Core.dll"; const CallingConvention C = CallingConvention.Cdecl;
    [DllImport(D, CallingConvention = C)] public static extern int im_initialize();
    [DllImport(D, CallingConvention = C)] public static extern void im_shutdown();
    [DllImport(D, CallingConvention = C)] public static extern uint im_api_version();
    [DllImport(D, CallingConvention = C)] public static extern int im_refresh_devices_ex([In, Out] DeviceInfo[] d, ref uint n, int metadata);
    [DllImport(D, CallingConvention = C, CharSet = CharSet.Unicode)] public static extern int im_session_create(string udid, ref CaptureOptions o, out ulong h);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_stop(ulong h);
    [DllImport(D, CallingConvention = C)] public static extern void im_session_destroy(ulong h);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_get_status(ulong h, ref CaptureStatus s);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_get_video_output_status(ulong h, nint hwnd, ref VideoOutputStatus s);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_attach_preview(ulong h, nint hwnd);
    [DllImport(D, CallingConvention = C)] public static extern void im_session_detach_preview(ulong h, nint hwnd);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_set_window_rotation(ulong h, nint hwnd, int quarterTurns);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_set_video_preferences(ulong h, uint w, uint he, uint fps);
    [DllImport(D, CallingConvention = C)] public static extern double im_session_preview_rate(ulong h, nint hwnd, out uint mode, out uint target);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_set_pipeline_preferences(ulong h, uint decoder, uint color);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_set_audio_enabled(ulong h, int on);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_set_audio_volume(ulong h, float v);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_set_audio_playback_preferences(ulong h, uint buffer, int sync, int deviceOutput);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_try_get_latest_video_size(ulong h, out uint w, out uint he);
    [DllImport(D, CallingConvention = C)] public static extern unsafe int im_session_copy_next_audio_packet(ulong h, ulong after, ref AudioPacketInfo i, byte* b, ref uint n);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_force_preview_refresh(ulong h, nint hwnd);
    [DllImport(D, CallingConvention = C)] public static extern int im_session_set_window_scaling(ulong h, nint hwnd, uint mode);
    [DllImport(D, CallingConvention = C, CharSet = CharSet.Unicode)] public static extern int im_set_audio_output_device(string? id);
    [DllImport(D, CallingConvention = C)] static extern nint im_last_error();
    public static string LastError => Marshal.PtrToStringUni(im_last_error()) ?? "";
}

static class Win
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; public readonly int W => R - L; public readonly int H => B - T; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct WINDOWPLACEMENT { public int Length, Flags, ShowCmd; public POINT Min, Max; public RECT Normal; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX { public int Size; public RECT Monitor, Work; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WNDCLASSEX { public int Size, Style; public nint Proc; public int Cls, Wnd; public nint Inst, Icon, Cursor, Brush; public string? Menu; public string Name; public nint Small; }
    public delegate bool MonitorProc(nint m, nint dc, ref RECT r, nint p);
    public delegate nint WndProc(nint h, uint m, nint w, nint l);
    [DllImport("user32")] public static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc p, nint d);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(nint m, ref MONITORINFOEX i);
    [DllImport("user32")] public static extern nint MonitorFromWindow(nint h, int f);
    [DllImport("user32", SetLastError = true)] public static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int he, uint f);
    [DllImport("user32")] public static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32")] public static extern bool GetKeyboardState(byte[] s);
    [DllImport("user32")] public static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, [Out] char[] text, int size, uint flags, nint layout);
    [DllImport("user32")] public static extern short GetKeyState(int vk);
    [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] public static extern bool GetWindowPlacement(nint h, ref WINDOWPLACEMENT p);
    [DllImport("user32")] public static extern bool SetWindowPlacement(nint h, ref WINDOWPLACEMENT p);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] public static extern nint GetWindowLongPtr(nint h, int i);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] public static extern nint SetWindowLongPtr(nint h, int i, nint v);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool SetPropW(nint h, string n, nint v);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint RemovePropW(nint h, string n);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] public static extern ushort RegisterClassExW(ref WNDCLASSEX c);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] public static extern nint CreateWindowExW(int ex, string c, string? n, int s, int x, int y, int w, int h, nint p, nint m, nint i, nint l);
    [DllImport("user32")] public static extern bool DestroyWindow(nint h);
    [DllImport("user32")] public static extern nint DefWindowProcW(nint h, uint m, nint w, nint l);
    [DllImport("gdi32")] public static extern nint GetStockObject(int i);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? n);
    [DllImport("dwmapi")] public static extern int DwmSetWindowAttribute(nint h, int a, ref int v, int s);
    [DllImport("kernel32")] public static extern uint SetThreadExecutionState(uint f);
}

[ComImport, Guid("602D4995-B13A-429b-A66E-1935E44F4317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ITaskbarList2 { void HrInit(); void AddTab(nint h); void DeleteTab(nint h); void ActivateTab(nint h); void SetActiveAlt(nint h); void MarkFullscreenWindow(nint h, [MarshalAs(UnmanagedType.Bool)] bool f); }

sealed record MonitorDesc(int Number, string Device, Win.RECT Bounds, Win.RECT Work, bool Primary)
{
    public string Title => $"Monitor {Number}  ·  {Bounds.W}×{Bounds.H}" + (Primary ? "  ·  principal" : "");
    public override string ToString() => Title;
    /// <summary>El principal siempre es el 1; el resto, de izquierda a derecha.</summary>
    public static List<MonitorDesc> All()
    {
        var l = new List<(string d, Win.RECT b, Win.RECT w, bool p)>();
        Win.EnumDisplayMonitors(0, 0, (nint m, nint _, ref Win.RECT _, nint _) =>
        {
            var i = new Win.MONITORINFOEX { Size = Marshal.SizeOf<Win.MONITORINFOEX>() };
            if (Win.GetMonitorInfoW(m, ref i)) l.Add((i.Device, i.Monitor, i.Work, (i.Flags & 1) != 0));
            return true;
        }, 0);
        return l.OrderByDescending(x => x.p).ThenBy(x => x.b.L).ThenBy(x => x.b.T).Select((x, n) => new MonitorDesc(n + 1, x.d, x.b, x.w, x.p)).ToList();
    }
    public static MonitorDesc Of(nint hwnd)
    {
        var i = new Win.MONITORINFOEX { Size = Marshal.SizeOf<Win.MONITORINFOEX>() };
        Win.GetMonitorInfoW(Win.MonitorFromWindow(hwnd, 2), ref i);
        var all = All(); return all.FirstOrDefault(m => m.Device == i.Device) ?? all[0];
    }
}
