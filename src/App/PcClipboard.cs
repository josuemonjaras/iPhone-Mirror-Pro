// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace IMP;

/// <summary>Pasa lo copiado entre Windows y el iPhone. Lo de Windows solo se consulta al pulsar Ctrl+V; nada se guarda en disco.</summary>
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

    // ---------- Del iPhone a Windows ----------
    public sealed record Copy(int Pictures, string? Text, BitmapSource? Image, byte[]? Png);
    public static Copy Decode(string line)
    {
        var p = line.Split(' '); string? text = null; BitmapSource? image = null; byte[]? png = null;
        for (var i = 2; i + 1 < p.Length; i += 2)
        {
            var data = Convert.FromBase64String(p[i + 1]);
            if (p[i] == "public.utf8-plain-text") text = System.Text.Encoding.UTF8.GetString(data).Replace("\r\n", "\n").Replace("\n", "\r\n").Replace("\0", "");
            else { image = Open(data, p[i] == "public.heic"); if (p[i] == "public.png") png = data; }
        }
        return new(int.Parse(p[1]), text, image, png);
    }
    static BitmapSource Open(byte[] data, bool heic)
    {
        var f = BitmapFrame.Create(new MemoryStream(data), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        // Las fotos del iPhone se guardan tumbadas con una marca de giro; el portapapeles de Windows no la conoce.
        var turn = 1; if (!heic) try { turn = Convert.ToInt32((f.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") ?? 1); } catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException) { }
        BitmapSource b = new FormatConvertedBitmap(f, PixelFormats.Bgra32, null, 0);
        if (turn is > 1 and <= 8)
        {
            var m = Matrix.Identity; if (turn is 2 or 4 or 5 or 7) m.Scale(-1, 1); // los pares reflejados se giran después
            m.Rotate(turn switch { 3 or 4 => 180, 6 or 7 => 90, 5 or 8 => 270, _ => 0 }); b = new TransformedBitmap(b, new MatrixTransform(m));
        }
        // Lo transparente se pone sobre blanco: muchos programas lo pintarían de negro.
        int w = b.PixelWidth, h = b.PixelHeight, s = w * 4; var px = new byte[checked(s * h)]; b.CopyPixels(px, s, 0);
        for (var i = 0; i < px.Length; i += 4) if (px[i + 3] is var a && a < 255) { for (var c = 0; c < 3; c++) px[i + c] = (byte)((px[i + c] * a + 255 * (255 - a)) / 255); px[i + 3] = 255; }
        var r = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, s); r.Freeze(); return r;
    }
    /// <summary>Lo escrito aquí ya está en el iPhone, así que no cuenta como algo nuevo que pegar allí.</summary>
    public static async Task Write(Copy c)
    {
        var o = new DataObject(); if (c.Text != null) o.SetText(c.Text); if (c.Image != null) o.SetImage(c.Image); if (c.Png != null) o.SetData("PNG", new MemoryStream(c.Png), false);
        for (var i = 0; ; i++)
            try { Clipboard.SetDataObject(o, true); break; }
            catch (COMException) when (i < 15) { await Task.Delay(60); } // otro programa lo tiene abierto
        MarkSeen();
    }

    /// <summary>Los tipos vacíos se convierten a PNG porque no todas las apps del iPhone los aceptan.</summary>
    static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "public.png", [".jpg"] = "public.jpeg", [".jpeg"] = "public.jpeg", [".jfif"] = "public.jpeg", [".gif"] = "com.compuserve.gif", [".heic"] = "public.heic",
        [".webp"] = "", [".bmp"] = "", [".tif"] = "", [".tiff"] = ""
    };
}
