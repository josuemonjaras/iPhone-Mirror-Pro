// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
namespace IMP;

enum Phase { Iniciando, ServicioApple, SinIphone, SinRespuesta, SinConfianza, Listo, Conectando, Transmitiendo, FaltaControlador, FaltaUsbDk, Error }

sealed record Snapshot(Phase Phase, string Title, string Detail)
{
    public string Device = "", Ios = "", Udid = ""; public int Turns; public int? Battery; public bool Charging, Usb;
    public uint Width, Height; public double Fps, Presented, Latency; public ulong Frames, AudioPackets;
    public uint SampleRate, Channels; public double Peak; public bool HardwareDecoder;
}

/// <summary>
/// Dueño único del motor. Todo ocurre en un hilo propio: detectar, conectar,
/// vigilar y reconectar. La interfaz solo envía órdenes y recibe instantáneas.
/// </summary>
sealed class MirrorService(Settings settings, nint video)
{
    readonly BlockingCollection<Action> _commands = [];
    readonly Settings _s = settings; readonly nint _hwnd = video;
    Thread? _thread; volatile bool _quit;
    ulong _h; DeviceInfo? _dev; Snapshot _snap = new(Phase.Iniciando, "Iniciando…", "");
    int _failures; long _retryAt, _streamingSince, _lastScan = -100000, _lastBattery = -100000, _lastAudioScan = -100000, _lastLog, _serviceAsked = -100000; int _absent;
    bool _userStopped, _hold; ulong _audioSeq; double _peak; long _peakAt; byte[] _pcm = new byte[65536];
    string? _defaultOut, _serviceUdid; int? _battery; bool _charging;
    public List<AudioOut> Outputs { get; private set; } = [];
    public event Action<Snapshot>? Changed; public event Action? OutputsChanged;
    static long Now => Environment.TickCount64;

    public void Start() { _thread = new Thread(Run) { IsBackground = true, Name = "Motor" }; _thread.SetApartmentState(ApartmentState.MTA); _thread.Start(); }
    public Task StopAsync() { _quit = true; _commands.Add(() => { }); return Task.Run(() => _thread?.Join(20000)); }
    void Post(Action a) { if (!_quit) _commands.Add(a); }

    int _driverTries; void Resume() => Post(() => { if (_userStopped) return; _hold = false; _retryAt = 0; _lastScan = -100000; _manual = true; });
    public void Reconnect() => Post(() => { Close(); _driverTries = 0; _failures = 0; _retryAt = 0; _userStopped = _hold = _paused = false; _lastScan = -100000; _manual = true; });
    bool _manual;
    public void Disconnect() => Post(() => { Close(); _userStopped = true; });
    /// <summary>Suelta el iPhone hasta que se pulse «Conectar». Al soltarlo reaparece en el USB: esa ausencia breve no quita la pausa.</summary>
    public void Pause() => Post(() => { Close(); _userStopped = _paused = true; _pausedAt = Now; _lastScan = -100000; Log.Write("iPhone en pausa"); });
    bool _paused; long _pausedAt;
    public void ApplyVideo() => Post(() => { if (_h != 0) { Video(); } });
    public void ApplyAudio() => Post(() => { if (_h != 0) Audio(); });
    public void ApplyOutput() => Post(() => Core.im_set_audio_output_device(_s.AudioDevice));
    public void Refresh() => Post(() => { if (_h != 0) Core.im_session_force_preview_refresh(_h, _hwnd); });

    void Set(Phase p, string t, string d = "")
    {
        var usb = _dev != null;
        var n = new Snapshot(p, t, d) { Device = ModelName(), Ios = _dev?.OsVersion ?? "", Battery = _battery, Charging = _charging, Usb = usb };
        if (p != _snap.Phase || t != _snap.Title) Log.Write($"estado={p} \"{t}\"");
        _snap = n; Changed?.Invoke(n);
    }
    string ModelName() => _dev is not { } d ? "" : (string.IsNullOrWhiteSpace(d.Name) ? "iPhone" : d.Name) is var n && Models.TryGetValue(d.ProductType ?? "", out var m) ? (n == m ? m : $"{n} ({m})") : n;
    static readonly Dictionary<string, string> Models = new()
    {
        ["iPhone18,4"] = "iPhone Air", ["iPhone18,5"] = "iPhone 17e", ["iPhone18,3"] = "iPhone 17", ["iPhone18,1"] = "iPhone 17 Pro", ["iPhone18,2"] = "iPhone 17 Pro Max",
        ["iPhone17,3"] = "iPhone 16", ["iPhone17,4"] = "iPhone 16 Plus", ["iPhone17,1"] = "iPhone 16 Pro", ["iPhone17,2"] = "iPhone 16 Pro Max", ["iPhone17,5"] = "iPhone 16e",
        ["iPhone15,4"] = "iPhone 15", ["iPhone15,5"] = "iPhone 15 Plus", ["iPhone16,1"] = "iPhone 15 Pro", ["iPhone16,2"] = "iPhone 15 Pro Max",
        ["iPhone14,7"] = "iPhone 14", ["iPhone14,8"] = "iPhone 14 Plus", ["iPhone15,2"] = "iPhone 14 Pro", ["iPhone15,3"] = "iPhone 14 Pro Max", ["iPhone14,6"] = "iPhone SE (3.ª gen.)",
        ["iPhone14,5"] = "iPhone 13", ["iPhone14,4"] = "iPhone 13 mini", ["iPhone14,2"] = "iPhone 13 Pro", ["iPhone14,3"] = "iPhone 13 Pro Max",
        ["iPhone13,2"] = "iPhone 12", ["iPhone13,1"] = "iPhone 12 mini", ["iPhone13,3"] = "iPhone 12 Pro", ["iPhone13,4"] = "iPhone 12 Pro Max", ["iPhone12,8"] = "iPhone SE (2.ª gen.)",
        ["iPhone12,1"] = "iPhone 11", ["iPhone12,3"] = "iPhone 11 Pro", ["iPhone12,5"] = "iPhone 11 Pro Max", ["iPhone11,8"] = "iPhone XR", ["iPhone11,2"] = "iPhone XS", ["iPhone11,4"] = "iPhone XS Max", ["iPhone11,6"] = "iPhone XS Max",
        ["iPhone10,3"] = "iPhone X", ["iPhone10,6"] = "iPhone X", ["iPhone10,1"] = "iPhone 8", ["iPhone10,4"] = "iPhone 8", ["iPhone10,2"] = "iPhone 8 Plus", ["iPhone10,5"] = "iPhone 8 Plus",
    };

    void Run()
    {
        try
        {
            Environment.SetEnvironmentVariable("IPHONE_MIRROR_LOG_FILE", Path.Combine(Settings.Folder, "motor.log"));
            var r = Core.im_initialize();
            if (r != 0 || Core.im_api_version() != Core.Api) { Set(Phase.Error, "No se pudo iniciar el motor de video", $"Código {r}. Reinstala iPhone Mirror Pro."); return; }
            Core.im_set_audio_output_device(_s.AudioDevice);
            while (!_quit)
            {
                if (_commands.TryTake(out var a, _h != 0 ? 50 : 250)) { a(); while (_commands.TryTake(out a)) a(); }
                if (_quit) break;
                ScanOutputs();
                if (_h != 0) Watch(); else Scan();
            }
        }
        catch (DllNotFoundException e)
        {
            Log.Write("fallo del servicio: " + e.Message); var media = File.Exists(Path.Combine(Environment.SystemDirectory, "mfplat.dll"));
            Set(Phase.Error, media ? "No se pudo cargar el motor de video" : "Faltan las funciones multimedia de Windows", media ? "Reinstala iPhone Mirror Pro." : "Tu Windows es una edición N. Instala «Media Feature Pack» en Ajustes > Aplicaciones > Características opcionales y reinicia el PC.");
        }
        catch (Exception e) { Log.Write("fallo del servicio: " + e); Set(Phase.Error, "El motor de video se detuvo", e.Message); }
        finally { EndPair(); try { Close(); Core.im_shutdown(); } catch (Exception e) { Log.Write("cierre: " + e.Message); } Log.Write("motor cerrado"); }
    }

    void ScanOutputs()
    {
        if (Now - _lastAudioScan < 2000) return; _lastAudioScan = Now;
        try
        {
            var (l, def) = AudioDevices.Read();
            var changed = !l.SequenceEqual(Outputs);
            // El motor abre un dispositivo concreto: hay que avisarle si Windows cambia el predeterminado
            // o si la salida elegida aparece o desaparece.
            if ((_defaultOut != null && def != _defaultOut) || (changed && Outputs.Count > 0)) Core.im_set_audio_output_device(_s.AudioDevice);
            _defaultOut = def; Outputs = l; if (changed) OutputsChanged?.Invoke();
        }
        catch (Exception e) { Log.Write("salidas de audio: " + e.Message); }
    }

    void Scan()
    {
        if (Now - _lastScan < 1000) return; _lastScan = Now;
        if (!Lockdown.ServiceUp())
        {
            if (Now - _serviceAsked > 30000) { _serviceAsked = Now; StartAppleService(); }
            if (!AppleUsb.Installed) Set(Phase.ServicioApple, "Falta el componente USB de Apple", "Instala «Dispositivos Apple», gratis en Microsoft Store, o ejecuta otra vez el instalador de iPhone Mirror Pro con Internet.");
            else Set(Phase.ServicioApple, "Iniciando el servicio USB de Apple…", AppleUsb.StoreApp != null ? "Si no arranca en unos segundos, abre la aplicación «Dispositivos Apple»." : "Si no arranca en unos segundos, reinicia el PC.");
            return;
        }
        var list = new DeviceInfo[8]; for (var i = 0; i < 8; i++) { list[i].Size = (uint)Marshal.SizeOf<DeviceInfo>(); list[i].Api = Core.Api; }
        uint n = 8; var known = _dev is { } old && old.Udid.Length > 0 && old.PairRecord != 0 && !string.IsNullOrEmpty(old.OsVersion);
        Core.im_refresh_devices_ex(list, ref n, known ? 0 : 1);
        if (n == 0)
        {
            // Reiniciar la conexión USB dura un instante; no se borra el dispositivo a la primera.
            if (++_absent < 3 && _dev != null) return;
            EndPair(); _pairNext = _noMux = _untrusted = 0; _dev = null; _battery = null; _failures = _driverTries = 0; _retryAt = 0; _hold = false; _lastBattery = -100000;
            if (Now - _pausedAt > 20000) _paused = false; _userStopped = _paused;
            Set(Phase.SinIphone, "Conecta tu iPhone", "Usa un cable de datos y desbloquea la pantalla."); return;
        }
        _absent = 0; var d = list[0];
        if (known && string.IsNullOrEmpty(d.OsVersion)) { d.OsVersion = _dev!.Value.OsVersion; d.ProductType = _dev.Value.ProductType; d.Name = _dev.Value.Name; }
        if (d.Udid != _serviceUdid) { _serviceUdid = d.Udid; _battery = null; _lastBattery = -100000; _failures = 0; _hold = false; Log.Write($"iPhone detectado modelo={d.ProductType} iOS={d.OsVersion} estado={d.State} emparejado={d.PairRecord}"); }
        _dev = d;
        if (d.State == ConnectionState.UsbPresentNoMux) { if (_noMux == 0) _noMux = Now; Set(Phase.SinRespuesta, "iPhone detectado, esperando respuesta…", Now - _noMux < 6000 ? "Desbloquéalo. Si aparece «¿Confiar en esta computadora?», toca «Confiar»." : "Desenchufa el cable, espera unos segundos y vuelve a enchufarlo con el iPhone desbloqueado."); return; }
        _noMux = 0;
        // El iPhone puede dar sus datos antes de que se acepte «Confiar». Activar el video reinicia el USB y haría salir el aviso otra vez.
        if (d.PairRecord == 0)
        {
            // El servicio de Apple suele pedirlo solo; el ayudante espera para no repetir el aviso.
            if (_untrusted == 0) { _untrusted = Now; _pairNext = Now + 45000; }
            Set(Phase.SinConfianza, "Desbloquea el iPhone y toca «Confiar»", "Aparecerá el aviso «¿Confiar en esta computadora?». Escribe tu código en el iPhone. Si no aparece, " + (AppleUsb.Classic ? "pulsa el botón o vuelve a conectar el cable." : "abre «Dispositivos Apple».")); PairIfNeeded(d.Udid); return;
        }
        _untrusted = 0;
        if (_hold || _userStopped || !_s.AutoConnect) ReadBattery(); // al conectar se lee después: activar el video corta esa consulta
        if (_hold) return; // El último mensaje explica qué hacer; no se insiste en bucle.
        if (_userStopped || (!_s.AutoConnect && !_manual)) { Set(Phase.Listo, _paused ? "iPhone en pausa" : $"{ModelName()} listo", "Pulsa «Conectar» para ver la pantalla."); return; }
        if (Now < _retryAt) return;
        Open(d.Udid);
    }

    long _noMux, _untrusted;
    static void StartAppleService()
    {
        // El agente de la app oficial de Apple levanta el servicio USB local sin mostrar ventana.
        try
        {
            if (AppleUsb.StoreApp == null) return; // el servicio clásico lo inicia Windows; sin ninguno de los dos no hay qué iniciar
            var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\AMPDevicesAgent.exe");
            Log.Write("se pide iniciar el servicio USB de Apple");
            try { _agent = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("054AA48D-7681-4C3C-9554-AE093D8798DB"))!); }
            catch (Exception e) { Log.Write("agente COM: " + e.Message); if (File.Exists(alias)) Process.Start(new ProcessStartInfo(alias) { UseShellExecute = false, CreateNoWindow = true }); }
            for (var i = 0; i < 40; i++) { if (Lockdown.ServiceUp()) { Log.Write("servicio USB de Apple activo"); return; } Thread.Sleep(200); }
            AppleUsb.Open(true);
        }
        catch (Exception e) { Log.Write("servicio de Apple: " + e.Message); }
    }
    static object? _agent;

    // Con el servicio clásico de Apple no hay ninguna app que pida «Confiar»: lo pide el ayudante.
    Process? _pair; long _pairNext;
    public void AskTrust() => Post(() => { _pairNext = 0; _lastScan = -100000; });
    void PairIfNeeded(string udid)
    {
        if (!AppleUsb.Classic || _pair is { HasExited: false } || Now < _pairNext) return; _pairNext = Now + 60000;
        try
        {
            _pair?.Dispose(); var i = new ProcessStartInfo(ControlService.Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }; i.Environment["PYTHONUTF8"] = "1"; i.ArgumentList.Add(udid); i.ArgumentList.Add("--emparejar");
            var p = new Process { StartInfo = i }; p.OutputDataReceived += (_, e) => { if (e.Data is not { } l) return; Log.Write("emparejar: " + l); if (l == "rechazado") _pairNext = long.MaxValue; }; p.ErrorDataReceived += (_, _) => { }; p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); _pair = p;
        }
        catch (Exception e) { Log.Write("emparejar: " + e.Message); }
    }
    void EndPair() { try { if (_pair is { HasExited: false } p) p.Kill(); } catch { } _pair?.Dispose(); _pair = null; }

    void Open(string udid)
    {
        _manual = false; Set(Phase.Conectando, "Conectando…", "Mantén el iPhone desbloqueado."); _peak = 0; _audioSeq = 0; _streamingSince = 0; _lastFrames = 0; _audioPackets = 0; _audioSeen = _audioNext = 0; _audioTries = 0; _released = false; _turns = -1; _orientation = 1; _orientationNext = 0;
        var o = new CaptureOptions { Size = (uint)Marshal.SizeOf<CaptureOptions>(), Api = Core.Api, Fps = (uint)_s.MaxFps, PlayAudio = _s.Muted ? 0 : 1, Volume = Gain, Decoder = _s.HardwareDecode ? 0u : 2u, Color = 1 };
        (o.Width, o.Height) = Limit;
        var r = Core.im_session_create(udid, ref o, out var h);
        if (r != 0) { Log.Write($"crear sesion={r} {Core.LastError}"); Failed(FailureKind.SessionCreation, r); return; }
        _h = h;
        r = Core.im_session_attach_preview(h, _hwnd); if (r != 0) Log.Write($"vista={r} {Core.LastError}");
        Video(); Audio();
    }
    (uint, uint) Limit => _s.Quality switch { 1 => (1920, 1920), 2 => (1280, 1280), _ => (0, 0) };
    float Gain => (float)(_s.Volume * _s.Volume); // curva cercana a la percepción del oído
    void Video()
    {
        var (w, h) = Limit;
        Check(Core.im_session_set_video_preferences(_h, w, h, (uint)_s.MaxFps), "video");
        Check(Core.im_session_set_pipeline_preferences(_h, _s.HardwareDecode ? 0u : 2u, 1), "decodificador");
        Check(Core.im_session_set_window_scaling(_h, _hwnd, (uint)_s.Scale), "escala");
    }
    void Audio()
    {
        Check(Core.im_session_set_audio_enabled(_h, _s.Muted ? 0 : 1), "audio");
        Check(Core.im_session_set_audio_volume(_h, Gain), "volumen");
        Check(Core.im_session_set_audio_playback_preferences(_h, (uint)_s.AudioBuffer, _s.AvSync ? 1 : 0, 0), "sincronia");
    }
    static void Check(int r, string what) { if (r != 0) Log.Write($"{what}={r} {Core.LastError}"); }

    const string Waiting = "Desliza la pantalla del iPhone";
    ulong _lastFrames; long _frameAt;
    void Watch()
    {
        var s = new CaptureStatus { Size = (uint)Marshal.SizeOf<CaptureStatus>(), Api = Core.Api };
        if (Core.im_session_get_status(_h, ref s) != 0) { Failed(FailureKind.Unknown, -1); return; }
        if (s.State is CaptureState.Error or CaptureState.Stopped) { Log.Write($"motor estado={s.State} fallo={s.Failure} etapa={s.Stage} codigo={s.ErrorCode}"); Failed(s.Failure, s.ErrorCode); return; }
        if (s.State != CaptureState.Streaming || s.VideoFrames == 0)
        {
            var t = s.State switch { CaptureState.ActivatingUsb => "Activando la pantalla por USB…", CaptureState.WaitingForDevice => "Esperando al iPhone…", _ => "Recibiendo imagen…" };
            // Con la pantalla quieta iOS no manda ni el primer cuadro hasta que algo cambia en ella.
            if (s.State == CaptureState.Streaming && s.AudioPackets > 300) { if (_snap.Title != Waiting) Set(Phase.Conectando, Waiting, "Está conectado, pero solo envía imagen cuando algo se mueve en su pantalla."); return; }
            if (t != _snap.Title) Set(Phase.Conectando, t, "Mantén el iPhone desbloqueado."); return;
        }
        if (_streamingSince == 0) { _streamingSince = _frameAt = Now; _lastLog = Now; }
        if (s.VideoFrames != _lastFrames) { _lastFrames = s.VideoFrames; _frameAt = Now; }
        if (Now - _streamingSince > 10000) _failures = _driverTries = 0;
        MeasureAudio(); ReviveAudio(s.AudioPackets);
        if (Now - _streamingSince > 1000) WatchOrientation(); Rotate(s.Width, s.Height);
        if (_snap.Phase == Phase.Transmitiendo && Now - _snapAt < 500) return; _snapAt = Now;
        if (Now - _streamingSince > 2500) ReadBattery();
        var v = new VideoOutputStatus { Size = (uint)Marshal.SizeOf<VideoOutputStatus>(), Api = Core.Api }; Core.im_session_get_video_output_status(_h, 0, ref v);
        uint w = s.Width, h = s.Height; if (Core.im_session_try_get_latest_video_size(_h, out var lw, out var lh) == 0 && lw > 0) { w = lw; h = lh; }
        if (w == 0) return;
        // iOS manda el lienzo en vertical aunque el iPhone esté en horizontal; si algún día llega ya girado, no se toca.
        if (h > w && (Turns & 1) == 1) (w, h) = (h, w);
        var shown = Core.im_session_preview_rate(_h, _hwnd, out _, out _);
        if (_snap.Phase != Phase.Transmitiendo) Log.Write($"estado=Transmitiendo {w}x{h}");
        else if (w != _snap.Width || h != _snap.Height) Log.Write($"cambio de tamaño {_snap.Width}x{_snap.Height} -> {w}x{h}");
        _snap = new Snapshot(Phase.Transmitiendo, "", "") { Udid = _dev?.Udid ?? "", Turns = Math.Max(0, _turns), Device = ModelName(), Ios = _dev?.OsVersion ?? "", Battery = _battery, Charging = _charging, Usb = true, Width = w, Height = h, Fps = s.Fps,
            Presented = shown, Latency = s.LatencyMs, Frames = s.VideoFrames, AudioPackets = s.AudioPackets, SampleRate = s.SampleRate, Channels = s.Channels, Peak = Now - _peakAt < 1500 ? _peak : 0, HardwareDecoder = v.DecoderMode == 1 };
        if (Now - _lastLog >= 5000) { _lastLog = Now; Log.Write($"video {w}x{h} fps={s.Fps:F1} presentados={shown:F1} latencia={s.LatencyMs:F1}ms cuadros={s.VideoFrames} decodificador={v.DecoderMode} audio={s.AudioPackets} {s.SampleRate}Hz/{s.Channels} pico={_snap.Peak:F4}"); }
        Changed?.Invoke(_snap);
    }
    long _snapAt;

    volatile int _orientation = 1; volatile bool _orientationBusy; int _turns = -1; long _orientationNext; bool _orientationFailed;
    /// <summary>Cuartos de vuelta en el sentido del reloj que enderezan la imagen.</summary>
    int Turns => _orientation switch { 2 => 2, 3 => 3, 4 => 1, _ => 0 };
    void Rotate(uint w, uint h)
    {
        var t = w > h ? 0 : Turns; if (t == _turns) return;
        var r = Core.im_session_set_window_rotation(_h, _hwnd, t); if (r != 0) { Check(r, "giro"); return; }
        // Con la pantalla quieta no llegan cuadros: hay que redibujar el último ya girado.
        _turns = t; _snapAt = 0; Core.im_session_force_preview_refresh(_h, _hwnd); Log.Write($"orientacion={_orientation} giro={t}");
    }
    void WatchOrientation()
    {
        if (_orientationBusy || Now < _orientationNext || _dev is not { } d) return; _orientationBusy = true; var h = _h;
        new Thread(() =>
        {
            try { Lockdown.WatchOrientation(d.Udid, () => !_quit && _h == h, o => { if (o is >= 1 and <= 4) _orientation = o; _orientationFailed = false; }); }
            catch (Exception e) { if (!_orientationFailed && _h == h) Log.Write("orientacion no disponible, se reintenta: " + e.GetBaseException().Message); _orientationFailed = true; }
            finally { _orientationNext = Now + 2000; _orientationBusy = false; }
        }) { IsBackground = true, Name = "Orientacion" }.Start();
    }

    /// <summary>
    /// Una llamada detiene el reloj de audio de iOS y, al colgar, el iPhone no lo reanuda solo.
    /// Si dejan de llegar paquetes (el silencio normal sí los trae) se vuelve a pedir el audio.
    /// </summary>
    void ReviveAudio(ulong packets)
    {
        if (packets != _audioPackets) { if (_audioTries > 0) Log.Write($"audio recuperado tras {_audioTries} intento(s)"); _audioPackets = packets; _audioSeen = Now; _audioTries = 0; _audioNext = 0; _released = false; return; }
        if (_audioSeen == 0) _audioSeen = Now;
        if (_released) { if (Now >= _audioNext) { _released = false; _audioNext = Now + 15000; Audio(); } return; }
        if (Now - _audioSeen < 8000 || Now < _audioNext) return;
        _audioTries++; _released = true; _audioNext = Now + 700; if (_audioTries <= 3) Log.Write("sin paquetes de audio: se vuelve a pedir al iPhone");
        Core.im_session_set_audio_playback_preferences(_h, (uint)_s.AudioBuffer, _s.AvSync ? 1 : 0, 1);
    }
    ulong _audioPackets; long _audioSeen, _audioNext; int _audioTries; bool _released;

    unsafe void MeasureAudio()
    {
        for (var k = 0; k < 64; k++)
        {
            var i = new AudioPacketInfo { Size = (uint)sizeof(AudioPacketInfo), Api = Core.Api }; var n = (uint)_pcm.Length; int r;
            fixed (byte* b = _pcm) r = Core.im_session_copy_next_audio_packet(_h, _audioSeq, ref i, b, ref n);
            if (r == -3 && n > _pcm.Length) { _pcm = new byte[n]; continue; }
            if (r != 0 || n == 0) return;
            _audioSeq = i.Sequence; var max = 0;
            foreach (var x in MemoryMarshal.Cast<byte, short>(_pcm.AsSpan(0, (int)n))) max = Math.Max(max, Math.Abs((int)x));
            var p = max / 32768.0; if (p > 0.0005) { _peak = p; _peakAt = Now; }
        }
    }

    void ReadBattery()
    {
        if (_dev is not { } d || Now - _lastBattery < 60000 || _batteryBusy) return; _lastBattery = Now; _batteryBusy = true;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { if (Lockdown.Battery(d.Udid) is { } b) { (_battery, _charging) = (b.level, b.charging); Log.Write($"bateria={b.level}% cargando={b.charging}"); } }
            catch (Exception e) { Log.Write("bateria no disponible: " + e.GetBaseException().Message); }
            finally { _batteryBusy = false; }
        });
    }
    volatile bool _batteryBusy;

    void Failed(FailureKind k, int code)
    {
        Close(); _lastScan = Now;
        if (k == FailureKind.Driver && code == -2120)
        {
            _hold = true;
            // Windows vuelve a elegir el controlador de Apple cada vez que reaparece la interfaz: si existe la tarea, se reasigna sola.
            if (_driverTries < 5 && MainWindow.DriverTask.Exists)
            {
                _driverTries++; Set(Phase.Conectando, "Preparando el controlador…", "Mantén el iPhone desbloqueado.");
                new Thread(() => { if (!MainWindow.DriverTask.Run()) _driverTries = 5; if (!_quit) Resume(); }) { IsBackground = true, Name = "Controlador" }.Start(); return;
            }
            Set(Phase.FaltaControlador, "Falta asignar el controlador de video", "Windows necesita usar su controlador WinUSB para la interfaz de video del iPhone. Se te pedirá permiso de administrador una vez y una tarea de Windows lo mantendrá asignado. Puedes quitarla en Ajustes."); return;
        }
        if (k == FailureKind.DeviceDisconnected) { _absent = 2; _retryAt = Now + 1500; Set(Phase.Conectando, "iPhone desconectado", "Se reconectará solo cuando vuelvas a enchufarlo."); return; }
        if (!UsbDkInstalled) { _hold = true; Set(Phase.FaltaUsbDk, "Falta el componente UsbDk", "Es el que activa la pantalla del iPhone por USB. Ejecuta el instalador de iPhone Mirror Pro y marca «UsbDk»."); return; }
        // LIBUSB_ERROR_OTHER al listar: UsbDk está instalado, pero Windows aún no lo ha enganchado al concentrador USB.
        if (code == -99) { _hold = true; Set(Phase.Error, "Reinicia el PC para terminar la instalación", "Windows necesita reiniciarse para activar UsbDk, el componente que enciende la pantalla del iPhone por USB."); return; }
        _failures++;
        // Cada intento reinicia el puerto USB del iPhone: tres como máximo.
        if (_failures < 3) { _retryAt = Now + 2500 * _failures; Set(Phase.Conectando, "Reintentando la conexión…", "Desbloquea el iPhone y déjalo en la pantalla de inicio."); return; }
        _hold = true;
        var (t, d) = k switch
        {
            FailureKind.Timeout or FailureKind.NoVideoFrames => ("El iPhone no envió imagen", "Desbloquéalo y pulsa «Conectar». Si continúa, desenchufa el cable y vuelve a conectarlo."),
            FailureKind.SystemClosed => ("El iPhone cerró la transmisión", "Desbloquéalo y pulsa «Conectar»."),
            FailureKind.ExistingSession => ("Otra aplicación está usando la pantalla del iPhone", "Cierra USB Mirror u otra aplicación similar y pulsa «Conectar»."),
            FailureKind.VideoStream or FailureKind.InvalidVideoDimensions => ("Se interrumpió el video", "Pulsa «Conectar» para volver a empezar."),
            _ => ("No se pudo conectar", "Desenchufa el iPhone, vuelve a conectarlo y desbloquéalo.")
        };
        Set(Phase.Error, t, $"{d}  (código {code})");
    }
    static bool UsbDkInstalled => File.Exists(Path.Combine(Environment.SystemDirectory, "UsbDkHelper.dll")) && Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\UsbDk") is { } k && Using(k);
    static bool Using(IDisposable d) { d.Dispose(); return true; }

    void Close()
    {
        if (_h == 0) return; var h = _h; _h = 0; var t = Now;
        Core.im_session_detach_preview(h, _hwnd); var r = Core.im_session_stop(h); Core.im_session_destroy(h); Log.Write($"sesion cerrada r={r} en {Now - t} ms");
    }
}
