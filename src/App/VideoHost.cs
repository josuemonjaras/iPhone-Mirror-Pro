// SPDX-License-Identifier: GPL-3.0-only
using System.Runtime.InteropServices;
using System.Windows.Interop;
namespace IMP;

/// <summary>Superficie nativa donde el motor presenta con Direct3D 11. El ratón la atraviesa hacia la ventana.</summary>
sealed class VideoHost : HwndHost
{
    static readonly Win.WndProc Proc = Win.DefWindowProcW;
    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        var c = new Win.WNDCLASSEX { Size = Marshal.SizeOf<Win.WNDCLASSEX>(), Proc = Marshal.GetFunctionPointerForDelegate(Proc), Inst = Win.GetModuleHandleW(null), Brush = Win.GetStockObject(4), Name = "IMPVideo" };
        Win.RegisterClassExW(ref c);
        var h = Win.CreateWindowExW(0, "IMPVideo", null, 0x40000000 | 0x04000000 | 0x02000000, 0, 0, 1, 1, parent.Handle, 0, c.Inst, 0);
        if (h == 0) throw new System.ComponentModel.Win32Exception();
        Win.SetPropW(h, "iPhoneMirrorFullScreen", 1); // sin esquinas ni marco dibujados por el motor
        return new(this, h);
    }
    protected override void DestroyWindowCore(HandleRef h) { Win.RemovePropW(h.Handle, "iPhoneMirrorFullScreen"); Win.DestroyWindow(h.Handle); }
    protected override nint WndProc(nint h, int m, nint w, nint l, ref bool handled)
    {
        if (m == 0x84) { handled = true; return -1; } // WM_NCHITTEST -> HTTRANSPARENT
        return base.WndProc(h, m, w, l, ref handled);
    }
}
