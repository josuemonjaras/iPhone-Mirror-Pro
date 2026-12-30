// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
namespace IMP;

public partial class MainWindow : Window
{
    readonly Settings _s; readonly Overlay _o = new(); MirrorService? _m; Snapshot _snap = new(Phase.Iniciando, "Iniciando…", "");
    readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromMilliseconds(200) }, _save = new() { Interval = TimeSpan.FromMilliseconds(600) };
    nint _hwnd; bool _full, _wantFull, _closing, _stopped, _menu, _moving; Win.WINDOWPLACEMENT _before; string? _fullDevice;
    Win.POINT _mouse; long _movedAt; uint _w, _h; SettingsWindow? _settings;
    readonly ControlService _c; bool _bar, _online; int _controlTries; long _controlRetry; readonly DispatcherTimer _wheel = new() { Interval = TimeSpan.FromMilliseconds(12) }; Point _wheelAt; double _wheelTo; long _wheelSeen;

    internal MainWindow(Settings s, bool full)
    {
        _s = s; _c = new(ControlChanged) { Layout = s.PhoneKeys, Missing = c => _o.Say($"El teclado del iPhone no tiene «{c}»"), PasteFailed = () => _o.Say("El iPhone no aceptó lo copiado"), Copied = CopyToPc, CopyFailed = big => _o.Say(big ? "Lo copiado en el iPhone es demasiado grande (máximo 40 MB)" : "Lo copiado en el iPhone no es texto ni una imagen") }; _wantFull = full || s.StartFullscreen; InitializeComponent(); Chrome();
        SourceInitialized += OnReady; Loaded += OnLoaded;
        LocationChanged += (_, _) => Follow(); SizeChanged += (_, _) => Follow(); StateChanged += (_, _) => { Root.Margin = WindowState == WindowState.Maximized && !_full ? new(7) : new(0); MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922"; Follow(); };
        PreviewKeyDown += Keys_Down; MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2 && !_c.Ready && e.GetPosition(Stage).Y >= 0) { ToggleFull(); e.Handled = true; } };
        _idle.Tick += (_, _) => Idle(); _save.Tick += (_, _) => { _save.Stop(); _s.Save(); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += Displays;
        _o.Volume.Value = s.Volume; _o.Volume.ValueChanged += (_, e) => SetVolume(e.NewValue, false);
        _o.Mute.Click += (_, _) => ToggleMute(); _o.Full.Click += (_, _) => ToggleFull(); _o.Gear.Click += (_, _) => OpenSettings();
        _o.Reconnect.Click += (_, _) => Reconnect(); _o.Scale.Click += (_, _) => ScaleMenu(); _o.Monitors.Click += (_, _) => MonitorMenu(); _o.Watch.Click += (_, _) => WatchMenu();
        _o.Control.Click += (_, _) => SetControl(!_s.Control); _o.Home.Click += (_, _) => _c.Home();
        Stage.PreviewMouseDown += Touch_Down; Stage.PreviewMouseMove += Touch_Move; Stage.PreviewMouseUp += Touch_Up; Stage.LostMouseCapture += (_, _) => Lift(); Stage.PreviewMouseWheel += Touch_Wheel; _wheel.Tick += (_, _) => WheelStep();
        ComponentDispatcher.ThreadPreprocessMessage += Keys_Phone; Deactivated += (_, _) => _c.ReleaseKeys();
        ShowControl(); ShowAudio(); Closing += OnClosing;
    }

    void Chrome() => WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 40, GlassFrameThickness = new(0), CornerRadius = new(0), ResizeBorderThickness = new(6), UseAeroCaptionButtons = false });
    void Corners(bool round) { var v = round ? 2 : 1; Win.DwmSetWindowAttribute(_hwnd, 33, ref v, 4); v = 1; Win.DwmSetWindowAttribute(_hwnd, 20, ref v, 4); v = round ? 0x2A2A2C : unchecked((int)0xFFFFFFFE); Win.DwmSetWindowAttribute(_hwnd, 34, ref v, 4); }

    void OnReady(object? _, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle; Corners(true);
        HwndSource.FromHwnd(_hwnd)!.AddHook((nint h, int m, nint w, nint l, ref bool handled) =>
        {
            if (m == 0x02E0 && _full) Dispatcher.BeginInvoke(Cover); // WM_DPICHANGED al cambiar de monitor
            return 0;
        });
        PlaceOn(Default());
    }
    MonitorDesc Default() { var a = MonitorDesc.All(); return a.FirstOrDefault(m => m.Device == _s.DefaultMonitor) ?? a[0]; }
    void OnLoaded(object _, RoutedEventArgs e)
    {
        _o.Owner = this; _o.Show(); Follow();
        _m = new MirrorService(_s, Video.Handle); _m.Changed += s => Dispatcher.BeginInvoke(() => Render(s)); _m.OutputsChanged += () => Dispatcher.BeginInvoke(() => _settings?.Outputs(_m.Outputs));
        _m.Start(); _movedAt = Environment.TickCount64; _idle.Start(); Render(_snap);
        if (_wantFull) EnterFull(Default());
    }
    internal void BringUp() { if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); }

    // ---------- Estado ----------
    void Render(Snapshot s)
    {
        if (_closing) return;
        var was = _snap.Phase; _snap = s; var live = s.Phase == Phase.Transmitiendo;
        UsbDot.Fill = new SolidColorBrush(live ? Color.FromRgb(0x30, 0xD1, 0x58) : s.Usb ? Color.FromRgb(0xFF, 0xD6, 0x0A) : Color.FromRgb(0x63, 0x63, 0x66));
        UsbText.Text = live ? "USB" : s.Usb ? "USB · en espera" : "Sin USB"; DeviceText.Text = s.Device.Length > 0 ? s.Device : "iPhone Mirror Pro"; DeviceText.ToolTip = s.Ios.Length > 0 ? $"{s.Device} · iOS {s.Ios}" : null;
        BatteryText.Text = s.Battery is { } b ? $"{b} %" : ""; BatteryIcon.Text = s.Battery is { } q ? ((char)((s.Charging ? 0xE85A : 0xE850) + Math.Clamp(q / 10, 0, 9))).ToString() : "";
        if (live)
        {
            if (was != Phase.Transmitiendo) { Video.Visibility = Visibility.Visible; Panel.Visibility = Visibility.Collapsed; Win.SetThreadExecutionState(0x80000003); _movedAt = Environment.TickCount64; }
            if (s.Width > 0 && (s.Width != _w || s.Height != _h)) { var turned = _w == 0 || s.Width > s.Height != _w > _h; (_w, _h) = (s.Width, s.Height); if (turned) FitWindow(); }
            var snd = _s.Muted ? "Silenciado" : s.Peak > 0 ? "Audio activo" : "Sin sonido en el iPhone";
            _o.Info.Text = (_full && s.Device.Length > 0 ? $"USB  ·  {s.Device}{(s.Battery is { } y ? $" {y} %" : "")}  ·  " : "") + $"{s.Width}×{s.Height}  ·  {s.Fps:F0} FPS  ·  {snd}";
            _o.StatsText.Text = $"Resolución  {s.Width}×{s.Height}\nRecibidos   {s.Fps:F1} FPS\nEn pantalla {s.Presented:F1} FPS\nLatencia    {s.Latency:F0} ms (en el PC)\nVideo       {(s.HardwareDecoder ? "GPU" : "CPU")}\nAudio       {(s.SampleRate > 0 ? $"{s.SampleRate / 1000.0:F0} kHz, {(s.Channels == 2 ? "estéreo" : s.Channels + " can.")}" : "—")}\nSeñal       {(s.Peak > 0 ? $"{20 * Math.Log10(s.Peak):F0} dB" : "silencio")}";
        }
        else
        {
            if (was == Phase.Transmitiendo) { Video.Visibility = Visibility.Hidden; Win.SetThreadExecutionState(0x80000000); }
            Panel.Visibility = Visibility.Visible; PanelTitle.Text = s.Title; PanelText.Text = s.Detail; _o.Info.Text = s.Device.Length > 0 ? $"{s.Device}{(s.Ios.Length > 0 ? $"  ·  iOS {s.Ios}" : "")}" : "Sin iPhone";
            Busy.Visibility = s.Phase is Phase.Conectando or Phase.Iniciando or Phase.ServicioApple or Phase.SinRespuesta ? Visibility.Visible : Visibility.Collapsed;
            PanelIcon.Text = s.Phase switch { Phase.SinConfianza => "\uE72E", Phase.Error or Phase.FaltaControlador or Phase.FaltaUsbDk => "\uE7BA", _ => "\uE8EA" };
            var t = s.Phase switch { Phase.Listo or Phase.Error => "Conectar", Phase.FaltaControlador => "Asignar controlador", Phase.SinConfianza => AppleUsb.Classic ? "Volver a pedir confianza" : "Abrir Dispositivos Apple", Phase.ServicioApple => AppleUsb.Installed ? (AppleUsb.StoreApp != null ? "Abrir Dispositivos Apple" : null) : "Instalar Dispositivos Apple", _ => null };
            PanelButton.Content = t; PanelButton.Visibility = t == null ? Visibility.Collapsed : Visibility.Visible;
        }
        _o.ShowStats(live && _s.ShowStats);
        if (!live) { if (_c.State != ControlState.Apagado) _c.Stop(); _controlTries = 0; _controlRetry = 0; }
        else if (_s.Control && s.Udid.Length > 0 && Environment.TickCount64 >= _controlRetry && (_c.State == ControlState.Apagado || _c.State == ControlState.Error && _controlTries < 4)) StartControl();
    }

    // ---------- Control con el ratón ----------
    void StartControl() { _controlTries++; _controlRetry = Environment.TickCount64 + 4000; _c.Start(_snap.Udid, _s.ControlOnline || _online); }
    internal void SetControl(bool on)
    {
        _s.Control = on; _controlTries = 0; _controlRetry = 0; _bar = false; SaveSoon();
        if (!on) { _c.Stop(); _o.Say("Control con el ratón apagado"); }
        else if (_snap.Phase == Phase.Transmitiendo) StartControl(); else _o.Say("El control se activará al conectar el iPhone");
        ShowControl(); _settings?.Control(on);
    }
    void ShowControl()
    {
        _o.Control.Foreground = _c.Ready ? (Brush)FindResource("Accent") : (Brush)FindResource("Text"); _o.Control.Opacity = _s.Control && !_c.Ready ? .5 : 1;
        _o.Home.Visibility = _c.Ready ? Visibility.Visible : Visibility.Collapsed;
        _o.Control.ToolTip = _c.Ready ? "Dejar de controlar el iPhone (Ctrl+T)" : "Controlar el iPhone con el ratón (Ctrl+T)";
    }
    void ControlChanged(ControlState s, string why)
    {
        ShowControl(); if (_closing) return;
        switch (s)
        {
            case ControlState.Iniciando when _controlTries <= 1: _o.Say("Activando el control…"); break;
            case ControlState.Preparando: _o.Say("Preparando el iPhone la primera vez…"); break;
            case ControlState.Bloqueado: _o.Say("Desbloquea el iPhone para terminar"); break;
            case ControlState.Listo: _controlTries = 0; _movedAt = 0; _o.Say("Ya puedes usar el ratón y el teclado\nClic derecho: controles"); break;
            case ControlState.Error when _controlTries >= 4: _o.Say("No se pudo activar el control"); break;
            case ControlState.NoDisponible: _o.Say("Este iPhone solo admite ver la pantalla:\nel control necesita iOS 17.4 o posterior"); break;
            case ControlState.FaltaModo: Dispatcher.BeginInvoke(AskMode); break;
            case ControlState.FaltaPermiso: Dispatcher.BeginInvoke(AskOnline); break;
        }
    }
    MessageBoxResult Ask(string text, MessageBoxButton b) { _menu = true; try { return MessageBox.Show(this, text, "Control con el ratón", b, MessageBoxImage.Information); } finally { _menu = false; } }
    void AskMode()
    {
        if (Ask("Para mover el iPhone con el ratón hay que activar su Modo de desarrollador:\n\n1. En el iPhone: Ajustes → Privacidad y seguridad → Modo de desarrollador.\n2. Actívalo y reinicia el iPhone.\n3. Al volver, desbloquéalo y confirma «Activar».\n\nReduce parte de la protección del iPhone mientras está activo; puedes quitarlo ahí mismo.\n\nPulsa Aceptar cuando esté activo, o Cancelar para dejar solo la imagen.", MessageBoxButton.OKCancel) == MessageBoxResult.OK) Retry(); else SetControl(false);
    }
    void AskOnline()
    {
        if (Ask("Falta un componente de Apple en el iPhone. Para instalarlo se descarga la imagen de desarrollador (GitHub) y se pide su firma a Apple, enviando identificadores del chip del iPhone. No se envía tu pantalla, tu audio ni tus datos.\n\nPuede repetirse cuando reinicies el iPhone.\n\n¿Permitirlo?", MessageBoxButton.YesNo) != MessageBoxResult.Yes) { SetControl(false); return; }
        _s.ControlOnline = _online = true; SaveSoon(); Retry();
    }
    void Retry() { _c.Stop(); _controlTries = 0; _controlRetry = 0; if (_snap.Phase == Phase.Transmitiendo) StartControl(); }

    /// <summary>Con el control activo, las teclas van al iPhone, salvo los atajos de la app.</summary>
    void Keys_Phone(ref MSG m, ref bool handled)
    {
        if (handled || m.message is < 0x100 or > 0x105 || !_c.Ready || _menu || m.hwnd != _hwnd && m.hwnd != new WindowInteropHelper(_o).Handle) return;
        if (m.message is 0x102 or 0x103) { handled = true; return; }
        var l = (long)m.lParam; int vk = (int)m.wParam; var down = m.message is 0x100 or 0x104; var ctrl = (Win.GetKeyState(0x11) & 0x8000) != 0; var alt = (Win.GetKeyState(0x12) & 0x8000) != 0;
        if (down && (vk == 0x7A || vk == 0x73 && alt || vk == 0x1B && _full || ctrl && !alt && (vk is 'T' or 'R' or '1' or '2' or 0x61 or 0x62))) { _c.ReleaseKeys(); return; }
        if (down && (l & 1 << 30) != 0) { handled = true; return; } // la repetición la hace el propio iPhone
        if (down && ctrl && !alt && (vk is 'C' or 'X')) PcClipboard.MarkSeen(); // lo próximo que se pegue será lo copiado en el iPhone
        if (down && ctrl && !alt && vk == 'V' && PcClipboard.Fresh && PasteFromPc()) { handled = true; return; }
        if (_c.Key(vk, (int)(l >> 16) & 0xFF, (l & 1 << 24) != 0, down)) handled = m.message != 0x101; // si WPF no ve soltar la tecla, toma la siguiente F11 por una repetición
    }

    /// <summary>Pasa al iPhone lo copiado en Windows y lo pega. Devuelve false si no hay nada nuevo que pasar.</summary>
    bool PasteFromPc()
    {
        try
        {
            var items = PcClipboard.Read(); if (items.Count == 0) { PcClipboard.MarkSeen(); return false; }
            var image = items[0].uti != "public.utf8-plain-text"; if (image) _o.Say(items.Count == 1 ? "Pegando la imagen…" : $"Pegando {items.Count} imágenes…");
            Log.Write($"pegar {(image ? "imagen" : "texto")} elementos={items.Count} bytes={items.Sum(i => (long)i.data.Length)}"); _c.Paste(items); PcClipboard.MarkSeen();
        }
        catch (Exception e) { Log.Write("pegar: " + e.GetType().Name); _o.Say(e is InvalidDataException ? "Son demasiado grandes para pegarlas (máximo 40 MB)" : "No se pudo leer lo copiado en el PC"); }
        return true;
    }

    /// <summary>Deja en Windows lo que se acaba de copiar en el iPhone. Si llegan dos copias seguidas, vale la última.</summary>
    async void CopyToPc(string line)
    {
        var n = ++_copy;
        try
        {
            var c = await Task.Run(() => PcClipboard.Decode(line)); if (n != _copy || _closing) return;
            await PcClipboard.Write(c); Log.Write($"copiar {(c.Image != null ? "imagen" : "texto")} caracteres={line.Length}");
            _o.Say(c.Image == null ? "Copiado también en el PC" : c.Pictures > 1 ? $"Copiada en el PC la primera de {c.Pictures} imágenes" : "Imagen copiada también en el PC");
        }
        catch (Exception e) { Log.Write("copiar: " + e.GetType().Name); _o.Say(e is NotSupportedException or FileFormatException ? "Windows no puede abrir el formato de esa imagen" : "No se pudo pasar al PC lo copiado en el iPhone"); }
    }
    int _copy;

    /// <summary>Posición (0 a 1) dentro de la imagen, con el mismo encuadre que usa el motor; fuera de ella puede salirse del rango.</summary>
    Point Spot(MouseEventArgs e) => Spot(e.MouseDevice);
    Point Spot(MouseDevice d)
    {
        var p = d.GetPosition(Stage); double w = Math.Max(1, Stage.ActualWidth), h = Math.Max(1, Stage.ActualHeight), iw = w, ih = h, a = _h == 0 ? 1 : (double)_w / _h;
        if (_s.Scale != ScaleMode.Estirar) { if (w / h > a != (_s.Scale == ScaleMode.Rellenar)) iw = h * a; else ih = w / a; }
        return new((p.X - (w - iw) / 2) / iw, (p.Y - (h - ih) / 2) / ih);
    }
    static bool Inside(Point p) => p.X is >= 0 and <= 1 && p.Y is >= 0 and <= 1;
    Point _last;
    void Touch_Down(object _, MouseButtonEventArgs e)
    {
        if (!_c.Ready) return; e.Handled = true; Activate();
        if (e.ChangedButton == MouseButton.Right) { _bar = !_bar; return; }
        if (e.ChangedButton == MouseButton.Middle) { _c.Home(); return; }
        var p = Spot(e); if (e.ChangedButton != MouseButton.Left || !Inside(p)) return;
        WheelEnd(); _bar = false; _last = p; _c.Down(p.X, p.Y, _snap.Turns); Stage.CaptureMouse();
    }
    void Touch_Move(object _, MouseEventArgs e) { if (!_c.IsDown || _wheel.IsEnabled) return; var p = Spot(e); if (p == _last) return; _last = p; _c.Move(p.X, p.Y, _snap.Turns); }
    void Touch_Up(object _, MouseButtonEventArgs e) { if (e.ChangedButton != MouseButton.Left || !_c.IsDown || _wheel.IsEnabled) return; _last = Spot(e); Lift(); Stage.ReleaseMouseCapture(); e.Handled = true; }
    void Lift() { if (_c.IsDown && !_wheel.IsEnabled) _c.Up(_last.X, _last.Y, _snap.Turns); }

    // La rueda es un dedo que se arrastra bajo el cursor y se levanta al parar, sin inercia.
    void Touch_Wheel(object _, MouseWheelEventArgs e)
    {
        if (!_c.Ready) return; e.Handled = true; var p = Spot(e); if (!Inside(p) || _c.IsDown && !_wheel.IsEnabled) return;
        if (!_wheel.IsEnabled) { _wheelAt = new(Math.Clamp(p.X, .05, .95), Math.Clamp(p.Y, .15, .85)); _wheelTo = _wheelAt.Y; _c.Down(_wheelAt.X, _wheelAt.Y, _snap.Turns); _wheel.Start(); }
        _wheelTo += e.Delta / 120.0 * .11; _wheelSeen = Environment.TickCount64;
    }
    void WheelStep()
    {
        if (!_c.IsDown) { _wheel.Stop(); return; }
        var d = _wheelTo - _wheelAt.Y;
        if (Math.Abs(d) < .001) { if (Environment.TickCount64 - _wheelSeen > 120) WheelEnd(); return; }
        var y = _wheelAt.Y + Math.Clamp(d * .3, -.05, .05); if (Math.Abs(d) < .004) y = _wheelTo; // sin tope, un giro rápido salta al borde y el iPhone lo toma por un toque
        // Al llegar al borde se levanta el dedo y se vuelve a apoyar enfrente para seguir desplazando.
        if (y is < .06 or > .94) { var left = _wheelTo - _wheelAt.Y; if (Math.Abs(left) < .03) { WheelEnd(); return; } _c.Up(_wheelAt.X, _wheelAt.Y, _snap.Turns); _wheelAt.Y = left > 0 ? .15 : .85; _wheelTo = _wheelAt.Y + left; _c.Down(_wheelAt.X, _wheelAt.Y, _snap.Turns); return; }
        _wheelAt.Y = y; _c.Move(_wheelAt.X, y, _snap.Turns);
    }
    void WheelEnd() { if (!_wheel.IsEnabled) return; _wheel.Stop(); _c.Up(_wheelAt.X, _wheelAt.Y, _snap.Turns); }
    async void PanelButton_Click(object _, RoutedEventArgs e)
    {
        if (_snap.Phase is Phase.SinConfianza or Phase.ServicioApple) { if (_snap.Phase == Phase.SinConfianza && AppleUsb.Classic) _m?.AskTrust(); else if (AppleUsb.Installed) AppleUsb.Open(); else AppleUsb.Store(); return; }
        if (_snap.Phase == Phase.FaltaControlador && await Driver(_s.KeepDriver ? "auto" : "install") != 0) { _o.Say("No se asignó el controlador"); return; }
        _m?.Reconnect();
    }
    /// <summary>Tarea de Windows que repite la asignación sin volver a pedir permiso (la crea "IMPDriver auto").</summary>
    internal static class DriverTask
    {
        static dynamic Task() { dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!; s.Connect(); return s.GetFolder("\\").GetTask("iPhone Mirror Pro - Controlador"); }
        public static bool Exists { get { try { return Task() != null; } catch { return false; } } }
        public static bool Run()
        {
            try
            {
                var t = Task(); var before = (DateTime)t.LastRunTime; t.Run(null); var end = Environment.TickCount64 + 20000;
                do Thread.Sleep(200); while (((int)t.State is 2 or 4 || (DateTime)t.LastRunTime == before) && Environment.TickCount64 < end); // en cola o en marcha
                var rc = (int)t.LastTaskResult; Log.Write($"controlador automático rc={rc}"); return rc == 0;
            }
            catch (Exception e) { Log.Write("controlador automático: " + e.GetBaseException().Message); return false; }
        }
    }
    internal static async Task<int> Driver(string verb)
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "IMPDriver.exe"), $"{verb} \"{Path.Combine(Settings.Folder, "controlador.log")}\" {(verb == "auto" ? System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value : "")}") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })!;
            await p.WaitForExitAsync(); Log.Write($"controlador {verb} rc={p.ExitCode}"); return p.ExitCode;
        }
        catch (Exception x) { Log.Write("controlador: " + x.Message); return -1; }
    }
    internal async Task RestoreDriver()
    {
        _m?.Disconnect(); for (var i = 0; i < 60 && _snap.Phase == Phase.Transmitiendo; i++) await Task.Delay(100);
        _o.Say(await Driver("restore") == 0 ? "Controlador de Apple restaurado" : "No se pudo restaurar el controlador");
    }

    // ---------- Ventana y pantalla completa ----------
    void Follow()
    {
        if (!IsLoaded || _moving || Stage.ActualWidth < 1 || PresentationSource.FromVisual(Stage) == null || WindowState == WindowState.Minimized) return;
        var h = new WindowInteropHelper(_o).Handle; if (h == 0) return;
        var a = Stage.PointToScreen(new(0, 0)); var b = Stage.PointToScreen(new(Stage.ActualWidth, Stage.ActualHeight));
        Win.SetWindowPos(h, 0, (int)a.X, (int)a.Y, (int)(b.X - a.X), (int)(b.Y - a.Y), 0x0014); // NOZORDER | NOACTIVATE
    }
    void PlaceOn(MonitorDesc m)
    {
        Win.GetWindowRect(_hwnd, out var r); int w = Math.Min(r.W, m.Work.W), h = Math.Min(r.H, m.Work.H);
        for (var i = 0; i < 2; i++) { Win.SetWindowPos(_hwnd, 0, m.Work.L + (m.Work.W - w) / 2, m.Work.T + (m.Work.H - h) / 2, w, h, 0x0014); Win.GetWindowRect(_hwnd, out r); w = Math.Min(r.W, m.Work.W); h = Math.Min(r.H, m.Work.H); }
    }
    /// <summary>Al empezar o girar el iPhone, la ventana toma su proporción para no dejar bandas.</summary>
    void FitWindow()
    {
        if (_full || WindowState != WindowState.Normal || _w == 0) return;
        var m = MonitorDesc.Of(_hwnd); var k = VisualTreeHelper.GetDpi(this).DpiScaleX; double ww = m.Work.W / k, wh = m.Work.H / k, title = TitleRow.ActualHeight, a = (double)_w / _h;
        double h = a < 1 ? wh * .94 - title : Math.Min(wh * .9 - title, ww * .72 / a), w = h * a; if (w > ww * .94) { w = ww * .94; h = w / a; }
        w = Math.Max(w, MinWidth); h = Math.Max(h, MinHeight - title);
        Width = w; Height = h + title; UpdateLayout(); PlaceOn(m);
    }
    void ToggleFull() { if (_full) ExitFull(); else EnterFull(MonitorDesc.Of(_hwnd)); }
    void EnterFull(MonitorDesc m)
    {
        if (!_full)
        {
            _before = new() { Length = Marshal.SizeOf<Win.WINDOWPLACEMENT>() }; Win.GetWindowPlacement(_hwnd, ref _before); _full = true; _moving = true;
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            WindowChrome.SetWindowChrome(this, null); WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Root.Margin = new(0); TitleRow.Height = new(0); TitleBar.Visibility = Visibility.Collapsed; Corners(false); _moving = false;
        }
        _fullDevice = m.Device; Cover(); Mark(true); Activate(); _o.Full.Content = "\uE73F"; _o.Full.ToolTip = "Salir de pantalla completa (Esc)"; _movedAt = Environment.TickCount64;
        Win.GetWindowRect(_hwnd, out var r); Log.Write($"pantalla completa monitor={m.Number} area={m.Bounds.L},{m.Bounds.T} {m.Bounds.W}x{m.Bounds.H} ventana={r.L},{r.T} {r.W}x{r.H}");
    }
    void Cover()
    {
        if (!_full) return; var all = MonitorDesc.All(); var m = all.FirstOrDefault(x => x.Device == _fullDevice) ?? all[0]; _fullDevice = m.Device;
        for (var i = 0; i < 3; i++)
        {
            Win.SetWindowPos(_hwnd, 0, m.Bounds.L, m.Bounds.T, m.Bounds.W, m.Bounds.H, 0x0020 | 0x0040);
            Win.GetWindowRect(_hwnd, out var r); if (r.L == m.Bounds.L && r.T == m.Bounds.T && r.W == m.Bounds.W && r.H == m.Bounds.H) break;
        }
        UpdateLayout(); Follow(); _m?.Refresh();
    }
    void ExitFull()
    {
        if (!_full) return; _full = false; Mark(false); _moving = true; var target = MonitorDesc.All().FirstOrDefault(m => m.Device == _fullDevice);
        TitleRow.Height = new(40); TitleBar.Visibility = Visibility.Visible; ResizeMode = ResizeMode.CanResize; WindowStyle = WindowStyle.SingleBorderWindow; Chrome(); Corners(true);
        Win.SetWindowPlacement(_hwnd, ref _before); _moving = false; UpdateLayout();
        if (target != null && MonitorDesc.Of(_hwnd).Device != target.Device) PlaceOn(target);
        FitWindow(); Follow(); Cursor = null; _o.Full.Content = "\uE740"; _o.Full.ToolTip = "Pantalla completa (F11)"; _movedAt = Environment.TickCount64; _m?.Refresh(); Log.Write("ventana normal");
    }
    ITaskbarList2? _task;
    void Mark(bool on)
    {
        try { if (_task == null) { _task = (ITaskbarList2)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11d0-958A-006097C9A090"))!)!; _task.HrInit(); } _task.MarkFullscreenWindow(_hwnd, on); } catch (Exception e) { Log.Write("barra de tareas: " + e.Message); }
    }
    void GoMonitor(int n)
    {
        var a = MonitorDesc.All(); if (n > a.Count) { _o.Say(n == 2 ? "No hay un segundo monitor conectado" : $"No existe el monitor {n}"); return; }
        var m = a[n - 1]; if (_full) EnterFull(m); else { if (WindowState != WindowState.Normal) WindowState = WindowState.Normal; PlaceOn(m); FitWindow(); }
        _o.Say($"Monitor {n}");
    }
    void Displays(object? _, EventArgs e) => Dispatcher.BeginInvoke(async () => { await Task.Delay(500); if (_full) Cover(); else if (WindowState == WindowState.Normal) { var m = MonitorDesc.Of(_hwnd); Win.GetWindowRect(_hwnd, out var r); if (r.L > m.Work.R - 80 || r.T > m.Work.B - 80 || r.R < m.Work.L + 80 || r.H > m.Work.H) PlaceOn(m); } Follow(); });

    // ---------- Controles ----------
    void Idle()
    {
        if (!Win.GetCursorPos(out var p)) return; var now = Environment.TickCount64; Win.GetWindowRect(_hwnd, out var r);
        var inside = p.X >= r.L && p.X < r.R && p.Y >= r.T && p.Y < r.B && (IsMouseOver || _o.IsMouseOver);
        // Se ignora el temblor del sensor: algunos ratones oscilan un píxel en reposo.
        if (Math.Abs(p.X - _mouse.X) + Math.Abs(p.Y - _mouse.Y) > 3) { if (inside) _movedAt = now; _mouse = p; }
        var live = _snap.Phase == Phase.Transmitiendo; var over = _o.Bar.IsMouseOver && now - _movedAt < 8000;
        var moved = now - _movedAt < 2500 && (inside || now - _movedAt < 700);
        // Controlando el iPhone, la barra taparía su parte inferior: sale con el clic derecho o fuera de la imagen.
        var show = !live && !_full || _menu || (_c.Ready ? _bar || over && _o.BarShown || moved && !_c.IsDown && !Inside(Spot(Mouse.PrimaryDevice)) : over || moved);
        _o.ShowBar(show); var hide = _full && !show && !(_c.Ready && moved) && _settings is not { IsActive: true };
        Cursor = hide ? Cursors.None : null;
    }
    void Keys_Down(object _, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0; var k = e.Key == Key.System ? e.SystemKey : e.Key; e.Handled = true;
        switch (k)
        {
            case Key.F11 when !e.IsRepeat: ToggleFull(); break;
            case Key.Escape when _full: ExitFull(); break;
            case Key.M when !ctrl && !e.IsRepeat: ToggleMute(); break;
            case Key.Up when !ctrl: SetVolume(_s.Volume + .05, true); break;
            case Key.Down when !ctrl: SetVolume(_s.Volume - .05, true); break;
            case Key.D1 or Key.NumPad1 when ctrl: GoMonitor(1); break;
            case Key.D2 or Key.NumPad2 when ctrl: GoMonitor(2); break;
            case Key.R when ctrl && !e.IsRepeat: Reconnect(); break;
            case Key.T when ctrl && !e.IsRepeat: SetControl(!_s.Control); break;
            default: e.Handled = false; break;
        }
    }
    void Reconnect() { _o.Say("Reconectando el iPhone…"); _m?.Reconnect(); }
    void ToggleMute() { _s.Muted = !_s.Muted; ShowAudio(); _o.Say(_s.Muted ? "Sonido silenciado" : "Sonido activado"); _m?.ApplyAudio(); SaveSoon(); }
    internal void SetVolume(double v, bool say)
    {
        v = Math.Round(Math.Clamp(v, 0, 1), 3); if (v > 0 && _s.Muted && v != _s.Volume) _s.Muted = false; _s.Volume = v; if (_o.Volume.Value != v) _o.Volume.Value = v;
        ShowAudio(); if (say) _o.Say($"Volumen {v * 100:F0} %"); _m?.ApplyAudio(); _settings?.Volume(v); SaveSoon();
    }
    void ShowAudio() { _o.Mute.Content = _s.Muted || _s.Volume == 0 ? "\uE74F" : _s.Volume < .34 ? "\uE993" : _s.Volume < .67 ? "\uE994" : "\uE767"; _o.Mute.ToolTip = _s.Muted ? "Activar sonido (M)" : "Silenciar (M)"; }
    void SaveSoon() { _save.Stop(); _save.Start(); }
    void Menu(Button at, IEnumerable<(string t, bool on, Action a)> items)
    {
        var c = new ContextMenu { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Top, VerticalOffset = -10 };
        foreach (var (t, on, a) in items) { var i = new MenuItem { Header = t, IsChecked = on }; i.Click += (_, _) => a(); c.Items.Add(i); }
        _menu = true; c.Closed += (_, _) => { _menu = false; _movedAt = Environment.TickCount64; Activate(); }; c.IsOpen = true;
    }
    internal static readonly string[] ScaleNames = ["Ajustar  ·  imagen completa", "Rellenar  ·  recorta los bordes", "Estirar  ·  ocupa el 100 %"];
    void ScaleMenu() => Menu(_o.Scale, Enum.GetValues<ScaleMode>().Select(m => (ScaleNames[(int)m], _s.Scale == m, (Action)(() => SetScale(m)))));
    internal void SetScale(ScaleMode m) { _s.Scale = m; _m?.ApplyVideo(); SaveSoon(); }
    void MonitorMenu() { var here = _full ? _fullDevice : MonitorDesc.Of(_hwnd).Device; Menu(_o.Monitors, MonitorDesc.All().Select(m => (m.Title, m.Device == here, (Action)(() => GoMonitor(m.Number))))); }
    // iOS no entrega por USB el video con DRM. Se abre el servicio oficial en Edge, que lo reproduce con la protección de Windows.
    static readonly (string name, string url)[] Services = [("Netflix", "https://www.netflix.com/"), ("Disney+", "https://www.disneyplus.com/"), ("Prime Video", "https://www.primevideo.com/"), ("HBO Max", "https://www.hbomax.com/"), ("Apple TV", "https://tv.apple.com/")];
    void WatchMenu() => Menu(_o.Watch, Services.Select(s => ($"Ver {s.name} en Edge", false, (Action)(() => Watch(s.name, s.url)))));
    void Watch(string name, string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("microsoft-edge:" + url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { Log.Write("abrir servicio: " + e.Message); _o.Say("No se pudo abrir Microsoft Edge"); return; }
        Log.Write("ver en Windows"); if (_full) ExitFull(); if (_snap.Phase == Phase.Transmitiendo) _m?.Pause();
    }
    void OpenSettings()
    {
        if (_settings != null) { _settings.Activate(); return; }
        _settings = new SettingsWindow(_s, this) { Owner = this }; _settings.Outputs(_m?.Outputs ?? []);
        _settings.Closed += (_, _) => { _settings = null; _s.Save(); Activate(); }; _settings.Show();
    }
    internal void Apply(string what)
    {
        switch (what) { case "video": _m?.ApplyVideo(); break; case "audio": _m?.ApplyAudio(); break; case "salida": _m?.ApplyOutput(); break; case "teclas": _c.Layout = _s.PhoneKeys; break; case "stats": _o.ShowStats(_s.ShowStats && _snap.Phase == Phase.Transmitiendo); break; }
        SaveSoon();
    }
    void Minimize_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object s, RoutedEventArgs e) => Close();

    async void OnClosing(object? _, System.ComponentModel.CancelEventArgs e)
    {
        if (_stopped) return; e.Cancel = true; if (_closing) return; _closing = true;
        // Se espera a que el iPhone vuelva al modo USB normal; la ventana ya no estorba.
        _idle.Stop(); _save.Stop(); WheelEnd(); _c.Stop(); _s.Save(); Mark(false); _settings?.Close(); _o.Hide(); Hide(); Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= Displays;
        Win.SetThreadExecutionState(0x80000000); if (_m != null) await _m.StopAsync(); _stopped = true; Log.Write("fin"); Application.Current.Shutdown();
    }
}
