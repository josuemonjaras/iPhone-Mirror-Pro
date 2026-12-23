// SPDX-License-Identifier: GPL-3.0-only
using System.Buffers.Binary;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
namespace IMP;

/// <summary>
/// Lee la batería y la orientación por el mismo servicio USB local de Apple (127.0.0.1), con el
/// emparejamiento que este PC ya tiene. Las claves solo viven en memoria.
/// </summary>
static class Lockdown
{
    static string Esc(string s) => new XText(s).ToString();
    static byte[] Plist(params (string k, object v)[] d)
    {
        var b = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\"><plist version=\"1.0\"><dict>");
        foreach (var (k, v) in d) b.Append($"<key>{Esc(k)}</key>").Append(v is string s ? $"<string>{Esc(s)}</string>" : $"<integer>{v}</integer>");
        return Encoding.UTF8.GetBytes(b.Append("</dict></plist>").ToString());
    }
    static Dictionary<string, XElement> Dict(XElement e)
    {
        var r = new Dictionary<string, XElement>(); string? k = null;
        foreach (var c in e.Elements()) if (c.Name.LocalName == "key") k = c.Value; else if (k != null) { r[k] = c; k = null; }
        return r;
    }
    static Dictionary<string, XElement> Parse(byte[] b)
    {
        if (b.AsSpan().StartsWith("bplist00"u8)) return ParseBinary(b);
        using var r = System.Xml.XmlReader.Create(new MemoryStream(b), new() { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null });
        return Dict(XDocument.Load(r).Root!.Elements().First());
    }
    /// <summary>Plist binario: solo un diccionario plano de textos ASCII y enteros, que es lo que responde SpringBoard.</summary>
    static Dictionary<string, XElement> ParseBinary(byte[] b)
    {
        if (b.Length < 40) throw new InvalidDataException();
        long Num(long at, int n) { long v = 0; for (var i = 0; i < n; i++) v = v << 8 | b[at + i]; return v; }
        var end = b.Length - 32; int offSize = b[end + 6], refSize = b[end + 7]; long top = Num(end + 16, 8), table = Num(end + 24, 8);
        long At(long o) => Num(table + o * offSize, offSize);
        XElement? Value(long at) => (b[at] >> 4) switch
        {
            1 => new XElement("integer", Num(at + 1, 1 << (b[at] & 15))),
            5 when (b[at] & 15) < 15 => new XElement("string", Encoding.ASCII.GetString(b, (int)at + 1, b[at] & 15)),
            5 when b[at + 1] == 0x10 => new XElement("string", Encoding.ASCII.GetString(b, (int)at + 3, b[at + 2])),
            _ => null
        };
        var d = At(top); var n = b[d] & 15; if (b[d] >> 4 != 13 || n == 15) throw new InvalidDataException();
        var r = new Dictionary<string, XElement>();
        for (var i = 0; i < n; i++)
            if (Value(At(Num(d + 1 + i * refSize, refSize))) is { } k && Value(At(Num(d + 1 + (n + i) * refSize, refSize))) is { } v) r[k.Value] = v;
        return r;
    }
    static byte[] Read(Stream s, int n) { if (n is < 0 or > 4_000_000) throw new InvalidDataException(); var b = new byte[n]; s.ReadExactly(b); return b; }
    static Dictionary<string, XElement> Mux(Stream s, params (string, object)[] d)
    {
        var p = Plist([.. d, ("ClientVersionString", "iPhone Mirror Pro"), ("ProgName", "iPhone Mirror Pro"), ("kLibUSBMuxVersion", 3)]);
        var h = new byte[16]; BinaryPrimitives.WriteInt32LittleEndian(h, 16 + p.Length); h[4] = 1; h[8] = 8; h[12] = 1; s.Write(h); s.Write(p);
        return Parse(Read(s, BinaryPrimitives.ReadInt32LittleEndian(Read(s, 16)) - 16));
    }
    static Dictionary<string, XElement> Ask(Stream s, params (string, object)[] d)
    {
        var p = Plist([("Label", "iPhone Mirror Pro"), .. d]); var h = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(h, p.Length); s.Write(h); s.Write(p); s.Flush();
        return Parse(Read(s, BinaryPrimitives.ReadInt32BigEndian(Read(s, 4))));
    }
    static TcpClient Connect() { var c = new TcpClient { ReceiveTimeout = 4000, SendTimeout = 4000 }; if (!c.ConnectAsync("127.0.0.1", 27015).Wait(1500)) { c.Dispose(); throw new TimeoutException(); } return c; }
    public static bool ServiceUp() { try { using var c = Connect(); return true; } catch { return false; } }

    /// <summary>Sesión autenticada con el iPhone; permite preguntar valores y abrir servicios.</summary>
    sealed class Session : IDisposable
    {
        readonly List<IDisposable> _own = []; X509Certificate2 _cert = null!, _device = null!; int _id; public Stream Stream = null!;
        T Own<T>(T x) where T : IDisposable { _own.Add(x); return x; }
        public void Dispose() { for (var i = _own.Count - 1; i >= 0; i--) try { _own[i].Dispose(); } catch { } _own.Clear(); }

        public static Session? Open(string udid) { var s = new Session(); try { if (s.Start(udid)) return s; } catch { s.Dispose(); throw; } s.Dispose(); return null; }
        bool Start(string udid)
        {
            static string Norm(string s) => s.Replace("-", "").ToLowerInvariant();
            var serial = "";
            using (var c = Connect())
            {
                var l = Mux(c.GetStream(), ("MessageType", "ListDevices"));
                foreach (var e in l["DeviceList"].Elements())
                {
                    var p = Dict(Dict(e)["Properties"]);
                    if (p["ConnectionType"].Value == "USB" && Norm(p["SerialNumber"].Value) == Norm(udid)) { serial = p["SerialNumber"].Value; _id = int.Parse(p["DeviceID"].Value); }
                }
            }
            if (_id == 0) return false;
            Dictionary<string, XElement> pair;
            using (var c = Connect())
            {
                var r = Mux(c.GetStream(), ("MessageType", "ReadPairRecord"), ("PairRecordID", serial));
                if (!r.TryGetValue("PairRecordData", out var data)) return false;
                pair = Parse(Convert.FromBase64String(data.Value));
            }
            string Pem(string k) => Encoding.UTF8.GetString(Convert.FromBase64String(pair[k].Value));
            if (Port(62078) is not { } s) return false;
            var start = Ask(s, ("Request", "StartSession"), ("HostID", pair["HostID"].Value), ("SystemBUID", pair["SystemBUID"].Value));
            if (start.TryGetValue("Error", out var err)) throw new InvalidOperationException(err.Value);
            using var pem = X509Certificate2.CreateFromPem(Pem("HostCertificate"), Pem("HostPrivateKey"));
            _cert = Own(X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pfx), null));
            _device = Own(X509Certificate2.CreateFromPem(Pem("DeviceCertificate")));
            Stream = Secure(s); return true;
        }
        Stream? Port(int port)
        {
            var s = Own(Connect()).GetStream();
            return Mux(s, ("MessageType", "Connect"), ("DeviceID", _id), ("PortNumber", (port & 0xff) << 8 | port >> 8))["Number"].Value == "0" ? s : null;
        }
        SslStream Secure(Stream s)
        {
            // El iPhone se autentica con el certificado guardado al emparejarlo, no con una CA.
            var ssl = Own(new SslStream(s, false, (_, c, _, _) => c != null && c.GetRawCertData().AsSpan().SequenceEqual(_device.RawData)));
            ssl.AuthenticateAsClient(new SslClientAuthenticationOptions { TargetHost = "iPhone", ClientCertificates = [_cert], EnabledSslProtocols = SslProtocols.None,
                LocalCertificateSelectionCallback = (_, _, _, _, _) => _cert });
            return ssl;
        }
        public Stream Service(string name)
        {
            var r = Ask(Stream, ("Request", "StartService"), ("Service", name));
            if (r.TryGetValue("Error", out var err)) throw new InvalidOperationException(err.Value);
            var s = Port(int.Parse(r["Port"].Value)) ?? throw new IOException("servicio no disponible");
            return r.TryGetValue("EnableServiceSSL", out var x) && x.Name.LocalName == "true" ? Secure(s) : s;
        }
    }

    public static (int level, bool charging)? Battery(string udid)
    {
        using var s = Session.Open(udid); if (s == null) return null;
        var v = Ask(s.Stream, ("Request", "GetValue"), ("Domain", "com.apple.mobile.battery"));
        if (!v.TryGetValue("Value", out var val)) return null;
        var b = Dict(val);
        return (int.Parse(b["BatteryCurrentCapacity"].Value), b.TryGetValue("BatteryIsCharging", out var ch) && ch.Name.LocalName == "true");
    }

    /// <summary>
    /// Avisa de la orientación de la interfaz (1 vertical, 2 invertida, 3 y 4 horizontal) mientras <paramref name="keep"/> sea cierto.
    /// Hace falta porque iOS manda el video siempre en vertical y no indica cuándo se gira.
    /// </summary>
    public static void WatchOrientation(string udid, Func<bool> keep, Action<int> seen)
    {
        using var s = Session.Open(udid) ?? throw new IOException("iPhone no disponible");
        var sb = s.Service("com.apple.springboardservices");
        while (keep())
        {
            var p = Plist(("command", "getInterfaceOrientation")); var h = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(h, p.Length); sb.Write(h); sb.Write(p); sb.Flush();
            var r = Parse(Read(sb, BinaryPrimitives.ReadInt32BigEndian(Read(sb, 4))));
            if (!r.TryGetValue("interfaceOrientation", out var o)) throw new InvalidDataException("SpringBoard no dio la orientación");
            seen(int.Parse(o.Value)); Thread.Sleep(200);
        }
    }
}
