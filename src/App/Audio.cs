// SPDX-License-Identifier: GPL-3.0-only
using System.Runtime.InteropServices;
namespace IMP;

sealed record AudioOut(string Id, string Name) { public override string ToString() => Name; }

/// <summary>Salidas de sonido de Windows. Solo dispositivos de reproducción: nunca se abre un micrófono.</summary>
static class AudioDevices
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out ICollection c); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice d); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICollection { [PreserveSig] int GetCount(out uint n); [PreserveSig] int Item(uint i, out IDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, nint p, out nint o); [PreserveSig] int OpenPropertyStore(int access, out IStore s); [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStore { [PreserveSig] int GetCount(out uint n); [PreserveSig] int GetAt(uint i, out Key k); [PreserveSig] int GetValue(ref Key k, out Variant v); }
    [StructLayout(LayoutKind.Sequential)] struct Key { public Guid F; public int P; }
    [StructLayout(LayoutKind.Sequential)] struct Variant { public ushort T, A, B, C; public nint P; public nint Q; }
    [DllImport("ole32")] static extern int PropVariantClear(ref Variant v);

    public static (List<AudioOut> list, string? defaultId) Read()
    {
        var l = new List<AudioOut>(); string? def = null; var e = (IEnumerator)new Enumerator();
        try
        {
            if (e.GetDefaultAudioEndpoint(0, 1, out var d) == 0) { d.GetId(out def); Marshal.ReleaseComObject(d); }
            if (e.EnumAudioEndpoints(0, 1, out var c) != 0) return (l, def);
            c.GetCount(out var n);
            for (uint i = 0; i < n; i++)
            {
                if (c.Item(i, out var x) != 0) continue;
                x.GetId(out var id); var name = "Salida de audio";
                if (x.OpenPropertyStore(0, out var s) == 0)
                {
                    var k = new Key { F = new("A45C254E-DF1C-4EFD-8020-67D146A850E0"), P = 14 };
                    if (s.GetValue(ref k, out var v) == 0) { if (v.T == 31) name = Marshal.PtrToStringUni(v.P) ?? name; PropVariantClear(ref v); }
                    Marshal.ReleaseComObject(s);
                }
                l.Add(new(id, name)); Marshal.ReleaseComObject(x);
            }
            Marshal.ReleaseComObject(c);
        }
        finally { Marshal.ReleaseComObject(e); }
        return (l, def);
    }
}
