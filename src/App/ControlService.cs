// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
namespace IMP;

enum PhoneKeys { Latinoamerica, Espana, Otro }
enum ControlState { Apagado, Iniciando, Preparando, Bloqueado, Listo, FaltaModo, FaltaPermiso, NoDisponible, Error }

/// <summary>
/// Lleva el ratón al iPhone por el mismo cable. Un proceso ayudante (IMPControl.exe) mantiene abierto el servicio
/// de toques de iOS; aquí solo se le escriben coordenadas. Todas las llamadas llegan del hilo de la interfaz.
/// </summary>
sealed class ControlService(Action<ControlState, string> changed)
{
    Process? _p; bool _down;
    public ControlState State { get; private set; }
    public bool Ready => State == ControlState.Listo;
    public static string Exe => Path.Combine(AppContext.BaseDirectory, "Control", "IMPControl.exe");

    public void Start(string udid, bool online)
    {
        Stop(); if (udid.Length == 0) return;
        try
        {
            var i = new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false) };
            i.Environment["PYTHONUTF8"] = "1"; i.ArgumentList.Add(udid); if (online) i.ArgumentList.Add("--red");
            var p = new Process { StartInfo = i, EnableRaisingEvents = true };
            p.OutputDataReceived += (_, e) => { if (e.Data is { } l) Post(p, () => Line(l)); };
            p.ErrorDataReceived += (_, _) => { };
            p.Exited += (_, _) => Post(p, () => { _p = null; if (State is ControlState.Iniciando or ControlState.Preparando or ControlState.Bloqueado or ControlState.Listo) Set(ControlState.Error, "se cerró la conexión de control"); });
            _p = p; Set(ControlState.Iniciando); p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
        }
        catch (Exception e) { _p = null; Set(ControlState.Error, e.Message); }
    }
    /// <summary>Se ignora lo que llegue de un ayudante ya sustituido.</summary>
    void Post(Process p, Action a) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { if (_p == p) a(); });
    void Line(string l)
    {
        switch (l.Split(' ', 2)[0])
        {
            case "listo": Set(ControlState.Listo); break;
            case "preparando": Set(ControlState.Preparando); break;
            case "bloqueado": Set(ControlState.Bloqueado); break;
            case "modo": Set(ControlState.FaltaModo); break;
            case "nodisponible": Set(ControlState.NoDisponible); break;
            case "permiso": Set(ControlState.FaltaPermiso); break;
            case "nopegado": Log.Write("control: " + l); PasteFailed?.Invoke(); break;
            case "copiado": Copied?.Invoke(l); break;
            case "nocopiado": Log.Write("control: " + l); CopyFailed?.Invoke(l.EndsWith("grande")); break;
            case "portapapeles": Log.Write("control: " + l); break;
            case "error": Set(ControlState.Error, l.Length > 6 ? l[6..] : ""); break;
        }
    }
    void Set(ControlState s, string why = "") { State = s; if (s != ControlState.Listo) { _down = false; _mods.Clear(); _pressed.Clear(); _sent.Clear(); } Log.Write($"control={s} {why}".TrimEnd()); changed(s, why); }

    public void Stop()
    {
        var p = _p; _p = null; _down = false; if (State != ControlState.Apagado) Set(ControlState.Apagado); if (p == null) return;
        try { p.StandardInput.WriteLine("fin"); p.StandardInput.Close(); } catch { }
        Task.Run(() => { try { if (!p.WaitForExit(3000)) p.Kill(); } catch { } p.Dispose(); });
    }
    void Send(string s) { if (!Ready || _p is not { } p) return; try { p.StandardInput.WriteLine(s); p.StandardInput.Flush(); } catch (Exception e) { Log.Write("control: " + e.Message); } }
    static string N(double v) => Math.Clamp(v, 0, 1).ToString("F5", CultureInfo.InvariantCulture);

    /// <summary>Pasa de la imagen tal como se ve a la pantalla en vertical, que es la referencia de iOS.</summary>
    internal static (double x, double y) Native(double u, double v, int turns) => turns switch { 1 => (v, 1 - u), 2 => (1 - u, 1 - v), 3 => (1 - v, u), _ => (u, v) };
    /// <summary>Un gesto que nace en un borde debe declararlo para que iOS lo trate como tal (inicio, centro de control, volver).</summary>
    internal static int Edge(double x, double y) => y > .975 ? 3 : y < .02 ? 1 : x < .02 ? 2 : x > .98 ? 4 : 0;

    public bool IsDown => _down;
    public void Down(double u, double v, int turns) { if (!Ready) return; var (x, y) = Native(u, v, turns); _down = true; Send($"d {N(x)} {N(y)} {Edge(x, y)}"); }
    public void Move(double u, double v, int turns) { if (!_down) return; var (x, y) = Native(u, v, turns); Send($"m {N(x)} {N(y)}"); }
    public void Up(double u, double v, int turns) { if (!_down) return; _down = false; var (x, y) = Native(u, v, turns); Send($"u {N(x)} {N(y)}"); }
    public void Home() => Send("b home");
    /// <summary>Deja los elementos en el portapapeles del iPhone y pulsa Comando+V allí cuando ya han llegado.</summary>
    public void Paste(IEnumerable<(string uti, byte[] data)> items) => Send("v " + string.Join(' ', items.Select(i => i.uti + " " + Convert.ToBase64String(i.data))));
    public Action? PasteFailed { get; set; }
    /// <summary>Se copió algo en el iPhone: «copiado», número de imágenes y parejas de tipo y contenido en base64.</summary>
    public Action<string>? Copied { get; set; }
    public Action<bool>? CopyFailed { get; set; }

    // ---------- Teclado ----------
    readonly SortedSet<int> _mods = [], _sent = []; readonly Dictionary<int, int> _pressed = [];
    public PhoneKeys Layout { get; set; } bool ByPosition => Layout == PhoneKeys.Otro;
    /// <summary>La tecla marca un carácter que el teclado elegido en el iPhone no tiene.</summary>
    public Action<char>? Missing { get; set; }
    /// <summary>
    /// Lo que marca la tecla en este PC es lo que se escribe: se averigua el carácter con la distribución de Windows y se
    /// pulsa la combinación que lo produce en el teclado físico de iOS. Las demás teclas van por su posición.
    /// </summary>
    public bool Key(int vk, int scan, bool extended, bool down)
    {
        if (vk == 0xE7) return false;
        var id = scan | (extended ? 0x100 : 0); var u = extended ? Extended.GetValueOrDefault(scan) : scan < Plain.Length ? Plain[scan] : 0;
        if (u == 0x39 && !ByPosition) return true; // Bloq Mayús ya va incluido en el carácter
        if (u >= 0xE0)
        {
            if (u == 0xE6 && down) _mods.Remove(0xE3); // AltGr llega precedido de un Ctrl que nadie ha pulsado
            if (down) _mods.Add(u); else _mods.Remove(u);
            if (_pressed.Count == 0) Report(_mods); return true;
        }
        if (!down) { if (!_pressed.Remove(id)) return u != 0; Report(_pressed.Count == 0 ? _mods : _sent.Where(x => x >= 0xE0)); return true; }
        var command = _mods.Contains(0xE3) || _mods.Contains(0xE7); var alt = _mods.Contains(0xE2);
        if (command && !ByPosition && vk is >= 'A' and <= 'Z') u = vk - 'A' + 4;
        else if (!command && !alt && !ByPosition && Text(vk, scan) is var (c, dead) && c >= ' ')
        {
            if (Chord(c, Layout) is not { } k) { Missing?.Invoke(c); return true; }
            Report(k.mods); _pressed[id] = k.usage; Report(k.mods);
            if (!dead && "´¨`^~".Contains(c)) { _pressed.Remove(id); Report([]); _pressed[id] = 0x2C; Report([]); }
            return true;
        }
        if (u == 0) return false;
        Report(_mods); _pressed[id] = u; Report(_mods); return true;
    }
    void Report(IEnumerable<int> mods)
    {
        var now = mods.Concat(_pressed.Values).ToHashSet(); if (_sent.SetEquals(now)) return;
        _sent.Clear(); _sent.UnionWith(now); Send(("k " + string.Join(' ', _sent)).TrimEnd());
    }
    public void ReleaseKeys() { _mods.Clear(); _pressed.Clear(); Report([]); }
    static (char c, bool dead) Text(int vk, int scan)
    {
        var state = new byte[256]; var text = new char[8]; if (!Win.GetKeyboardState(state)) return default;
        var n = Win.ToUnicodeEx((uint)vk, (uint)scan, state, text, text.Length, 4, Win.GetKeyboardLayout(0)); // 4: no altera el estado de las tildes de Windows
        return n == 0 ? default : (text[0], n < 0);
    }
    /// <summary>Combinación que produce el carácter en el teclado físico de iOS. Las dos tablas se leyeron tecla a tecla en un iPhone real.</summary>
    internal static (int[] mods, int usage)? Chord(char c, PhoneKeys layout)
    {
        int[] none = [], shift = [0xE1], option = [0xE6]; var latin = layout == PhoneKeys.Latinoamerica;
        if (c is >= 'a' and <= 'z') return (none, c - 'a' + 4);
        if (c is >= 'A' and <= 'Z') return (shift, c - 'A' + 4);
        if (c is >= '1' and <= '9') return (none, c - '1' + 0x1E);
        if (c == '€') return (option, 0x08);
        if (c == '@') return (option, latin ? 0x14 : 0x1F);
        c = c switch { '°' when !latin => 'º', '\u02C6' => '^', '\u02DC' => '~', _ => c };
        var (plain, shifted, optioned) = latin
            ? (" 0\0\0\0\0\0\0\0\0\0'¿´+}ñ{|,.-\0", "\0=!\"#$%&/()?¡¨*]Ñ[°;:_\0", "\0º\0\0£¢\0§\0\0ª\\\0«~`\0^¬\0\0\0\0")
            : (" 0\0\0\0\0\0\0\0\0\0'¡`+çñ´<,.-º", "\0=!\"·$%&/()?¿^*ÇÑ¨>;:_ª", "\0\0|\0#¢\0¬÷\0\0\0\0[]}~{\0\0\0\0\\");
        var i = plain.IndexOf(c); if (i >= 0) return (none, Places[i]);
        i = shifted.IndexOf(c); if (i >= 0) return (shift, Places[i]);
        i = optioned.IndexOf(c); return i >= 0 ? (option, Places[i]) : null;
    }
    static readonly int[] Places = [0x2C, 0x27, 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x2D, 0x2E, 0x2F, 0x30, 0x31, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x64];
    // Código de Windows -> uso HID. Ctrl pasa a ser Comando, para que Ctrl+C y Ctrl+V sirvan en el iPhone.
    static readonly int[] Plain =
    [
        0, 0x29, 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x2D, 0x2E, 0x2A, 0x2B,
        0x14, 0x1A, 0x08, 0x15, 0x17, 0x1C, 0x18, 0x0C, 0x12, 0x13, 0x2F, 0x30, 0x28, 0xE3, 0x04, 0x16,
        0x07, 0x09, 0x0A, 0x0B, 0x0D, 0x0E, 0x0F, 0x33, 0x34, 0x35, 0xE1, 0x31, 0x1D, 0x1B, 0x06, 0x19,
        0x05, 0x11, 0x10, 0x36, 0x37, 0x38, 0xE5, 0x55, 0xE2, 0x2C, 0x39, 0x3A, 0x3B, 0x3C, 0x3D, 0x3E,
        0x3F, 0x40, 0x41, 0x42, 0x43, 0, 0, 0x5F, 0x60, 0x61, 0x56, 0x5C, 0x5D, 0x5E, 0x57, 0x59,
        0x5A, 0x5B, 0x62, 0x63, 0, 0, 0x64, 0x44, 0x45
    ];
    static readonly Dictionary<int, int> Extended = new()
    {
        [0x1C] = 0x58, [0x1D] = 0xE7, [0x35] = 0x54, [0x38] = 0xE6, [0x47] = 0x4A, [0x48] = 0x52, [0x49] = 0x4B, [0x4B] = 0x50,
        [0x4D] = 0x4F, [0x4F] = 0x4D, [0x50] = 0x51, [0x51] = 0x4E, [0x52] = 0x49, [0x53] = 0x4C
    };
}
