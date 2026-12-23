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
/// Lee la batería por el mismo servicio USB local de Apple (127.0.0.1), con el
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
        using var r = System.Xml.XmlReader.Create(new MemoryStream(b), new() { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null });
        return Dict(XDocument.Load(r).Root!.Elements().First());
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

    public static (int level, bool charging)? Battery(string udid)
    {
        static string Norm(string s) => s.Replace("-", "").ToLowerInvariant();
        string serial = ""; int id = 0;
        using (var c = Connect())
        {
            var l = Mux(c.GetStream(), ("MessageType", "ListDevices"));
            foreach (var e in l["DeviceList"].Elements())
            {
                var p = Dict(Dict(e)["Properties"]);
                if (p["ConnectionType"].Value == "USB" && Norm(p["SerialNumber"].Value) == Norm(udid)) { serial = p["SerialNumber"].Value; id = int.Parse(p["DeviceID"].Value); }
            }
        }
        if (id == 0) return null;
        Dictionary<string, XElement> pair;
        using (var c = Connect())
        {
            var r = Mux(c.GetStream(), ("MessageType", "ReadPairRecord"), ("PairRecordID", serial));
            if (!r.TryGetValue("PairRecordData", out var data)) return null;
            pair = Parse(Convert.FromBase64String(data.Value));
        }
        string Pem(string k) => Encoding.UTF8.GetString(Convert.FromBase64String(pair[k].Value));
        using var t = Connect(); var s = t.GetStream();
        var port = (ushort)((62078 & 0xff) << 8 | 62078 >> 8);
        if (Mux(s, ("MessageType", "Connect"), ("DeviceID", id), ("PortNumber", (int)port))["Number"].Value != "0") return null;
        var start = Ask(s, ("Request", "StartSession"), ("HostID", pair["HostID"].Value), ("SystemBUID", pair["SystemBUID"].Value));
        if (start.TryGetValue("Error", out var err)) throw new InvalidOperationException(err.Value);
        using var pem = X509Certificate2.CreateFromPem(Pem("HostCertificate"), Pem("HostPrivateKey"));
        using var cert = X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pfx), null);
        using var device = X509Certificate2.CreateFromPem(Pem("DeviceCertificate"));
        // El iPhone se autentica con el certificado guardado al emparejarlo, no con una CA.
        using var ssl = new SslStream(s, false, (_, c, _, _) => c != null && c.GetRawCertData().AsSpan().SequenceEqual(device.RawData));
        ssl.AuthenticateAsClient(new SslClientAuthenticationOptions { TargetHost = "iPhone", ClientCertificates = [cert], EnabledSslProtocols = SslProtocols.None,
            LocalCertificateSelectionCallback = (_, _, _, _, _) => cert });
        var v = Ask(ssl, ("Request", "GetValue"), ("Domain", "com.apple.mobile.battery"));
        if (!v.TryGetValue("Value", out var val)) return null;
        var b = Dict(val);
        return (int.Parse(b["BatteryCurrentCapacity"].Value), b.TryGetValue("BatteryIsCharging", out var ch) && ch.Name.LocalName == "true");
    }
}
