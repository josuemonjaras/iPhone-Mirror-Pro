// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Text.Json;
namespace IMP;

enum ScaleMode { Ajustar, Rellenar, Estirar }

sealed class Settings
{
    public int Quality { get; set; }              // 0 máxima, 1 alta, 2 media
    public int MaxFps { get; set; } = 60;
    public bool HardwareDecode { get; set; } = true;
    public string AudioDevice { get; set; } = ""; // vacío = predeterminada de Windows
    public double Volume { get; set; } = 1;
    public bool Muted { get; set; }
    public bool AvSync { get; set; } = true;
    public int AudioBuffer { get; set; } = 1;     // 1 baja latencia, 2 normal, 3 alta estabilidad
    public string DefaultMonitor { get; set; } = "";
    public ScaleMode Scale { get; set; } = ScaleMode.Ajustar;
    public bool StartFullscreen { get; set; }
    public bool AutoConnect { get; set; } = true;
    public bool ShowStats { get; set; }
    public bool Control { get; set; }             // mover el iPhone con el ratón
    public PhoneKeys PhoneKeys { get; set; }      // teclado elegido en el iPhone; "Otro" envía las teclas por posición
    public bool ControlOnline { get; set; }       // permiso para pedir a Apple la firma del componente
    public bool KeepDriver { get; set; } = true;  // al asignar WinUSB, crear la tarea que lo mantiene
    public bool Remember { get; set; } = true;

    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iPhoneMirrorPro");
    static string FilePath => Path.Combine(Folder, "ajustes.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static Settings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new();
            s.Volume = double.IsFinite(s.Volume) ? Math.Clamp(s.Volume, 0, 1) : 1;
            s.Quality = Math.Clamp(s.Quality, 0, 2); s.AudioBuffer = Math.Clamp(s.AudioBuffer, 1, 3);
            if (s.MaxFps is not (30 or 60)) s.MaxFps = 60;
            if (!Enum.IsDefined(s.PhoneKeys)) s.PhoneKeys = PhoneKeys.Latinoamerica;
            if (!Enum.IsDefined(s.Scale)) s.Scale = ScaleMode.Ajustar;
            return s;
        }
        catch { return new(); }
    }
    /// <summary>Con "Recordar" apagado solo se guarda esa elección.</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder); var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Remember ? this : new Settings { Remember = false }, Json));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e) { Log.Write("ajustes no guardados: " + e.Message); }
    }
}

/// <summary>Registro técnico local: estados y cifras, nunca imagen, audio ni identificadores.</summary>
static class Log
{
    static readonly object Gate = new();
    public static string FilePath => Path.Combine(Settings.Folder, "registro.log");
    public static void Start()
    {
        try { Directory.CreateDirectory(Settings.Folder); if (new FileInfo(FilePath) is { Exists: true, Length: > 1_000_000 }) File.Move(FilePath, FilePath + ".1", true); } catch { }
    }
    public static void Write(string s) { lock (Gate) try { File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {s}\r\n"); } catch { } }
}
