// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace IMP;

/// <summary>Lee lo copiado en Windows para pasarlo al iPhone. Solo se consulta al pulsar Ctrl+V y nunca se guarda en disco.</summary>
static class PcClipboard
{
    [DllImport("user32")] static extern uint GetClipboardSequenceNumber();
    const int MaxFiles = 10; const long MaxBytes = 40_000_000;
    static uint _done;
    /// <summary>Se copió algo en el PC después del último pegado (o de la última copia hecha en el iPhone).</summary>
    public static bool Fresh => GetClipboardSequenceNumber() != _done;
    public static void MarkSeen() => _done = GetClipboardSequenceNumber();

    /// <summary>Elementos para el iPhone (tipo de Apple y contenido); vacío si no hay nada que se pueda pegar.</summary>
    public static List<(string uti, byte[] data)> Read()
    {
        for (var i = 0; ; i++)
            try { return Read(Clipboard.GetDataObject()); }
            catch (COMException) when (i < 5) { Thread.Sleep(40); } // otro programa lo tiene abierto
    }
    static List<(string, byte[])> Read(IDataObject? o)
    {
        if (o == null) return [];
        if (o.GetDataPresent(DataFormats.FileDrop) && o.GetData(DataFormats.FileDrop) is string[] files)
        {
            var list = new List<(string, byte[])>(); long total = 0;
            foreach (var f in files.Where(f => Types.ContainsKey(Path.GetExtension(f))).Take(MaxFiles))
            {
                if ((total += new FileInfo(f).Length) > MaxBytes) throw new InvalidDataException("demasiado grande");
                var uti = Types[Path.GetExtension(f)]; var data = File.ReadAllBytes(f);
                list.Add(uti.Length > 0 ? (uti, data) : Encode(BitmapFrame.Create(new MemoryStream(data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)));
            }
            return list;
        }
        // Excel y otros copian el texto junto con una foto de él: en ese caso interesa el texto.
        if (o.GetDataPresent(DataFormats.UnicodeText) && o.GetData(DataFormats.UnicodeText) is string t && t.Trim().Length > 0) return [("public.utf8-plain-text", System.Text.Encoding.UTF8.GetBytes(t.Replace("\r\n", "\n")))];
        if (o.GetDataPresent("PNG") && o.GetData("PNG") is MemoryStream png && png.Length is > 0 and < 8_000_000) return [("public.png", png.ToArray())];
        // El mapa de bits de Windows suele traer la transparencia sin rellenar: se descarta para que no salga vacío.
        return Clipboard.GetImage() is { } b ? [Encode(new FormatConvertedBitmap(b, PixelFormats.Bgr24, null, 0))] : [];
    }
    static (string, byte[]) Encode(BitmapSource b)
    {
        var png = Save(new PngBitmapEncoder(), b);
        return png.Length < 8_000_000 ? ("public.png", png) : ("public.jpeg", Save(new JpegBitmapEncoder { QualityLevel = 93 }, b));
    }
    static byte[] Save(BitmapEncoder e, BitmapSource b) { e.Frames.Add(BitmapFrame.Create(b)); using var m = new MemoryStream(); e.Save(m); return m.ToArray(); }

    /// <summary>Los tipos vacíos se convierten a PNG porque no todas las apps del iPhone los aceptan.</summary>
    static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "public.png", [".jpg"] = "public.jpeg", [".jpeg"] = "public.jpeg", [".jfif"] = "public.jpeg", [".gif"] = "com.compuserve.gif", [".heic"] = "public.heic",
        [".webp"] = "", [".bmp"] = "", [".tif"] = "", [".tiff"] = ""
    };
}
