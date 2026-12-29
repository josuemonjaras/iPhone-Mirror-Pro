// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
namespace IMP;

public partial class SettingsWindow : Window
{
    readonly Settings _s; readonly MainWindow _w; bool _loading = true;
    internal SettingsWindow(Settings s, MainWindow w)
    {
        _s = s; _w = w; InitializeComponent();
        foreach (var n in MainWindow.ScaleNames) Scaling.Items.Add(n);
        Quality.SelectedIndex = s.Quality; Fps.SelectedIndex = s.MaxFps == 30 ? 1 : 0; Scaling.SelectedIndex = (int)s.Scale; Hardware.IsChecked = s.HardwareDecode;
        Volume(s.Volume); Buffer.SelectedIndex = s.AudioBuffer - 1; Sync.IsChecked = s.AvSync; Auto.IsChecked = s.AutoConnect; Full.IsChecked = s.StartFullscreen; Stats.IsChecked = s.ShowStats; Remember.IsChecked = s.Remember;
        var ms = MonitorDesc.All(); foreach (var m in ms) Monitor.Items.Add(m); Monitor.SelectedIndex = Math.Max(0, ms.FindIndex(m => m.Device == s.DefaultMonitor));
        Pick(Quality, () => _s.Quality = Quality.SelectedIndex, "video"); Pick(Fps, () => _s.MaxFps = Fps.SelectedIndex == 1 ? 30 : 60, "video"); Pick(Scaling, () => _s.Scale = (ScaleMode)Scaling.SelectedIndex, "video");
        Pick(Buffer, () => _s.AudioBuffer = Buffer.SelectedIndex + 1, "audio"); Pick(Monitor, () => _s.DefaultMonitor = ((MonitorDesc)Monitor.SelectedItem).Device, ""); Pick(Output, () => _s.AudioDevice = ((AudioOut)Output.SelectedItem).Id, "salida");
        Tick(Hardware, v => _s.HardwareDecode = v, "video"); Tick(Sync, v => _s.AvSync = v, "audio"); Tick(Auto, v => _s.AutoConnect = v, ""); Tick(Full, v => _s.StartFullscreen = v, ""); Tick(Stats, v => _s.ShowStats = v, "stats"); Tick(Remember, v => _s.Remember = v, "");
        Vol.ValueChanged += (_, e) => { VolText.Text = $"{e.NewValue * 100:F0} %"; if (!_loading) _w.SetVolume(e.NewValue, false); };
        Restore.Click += async (_, _) =>
        {
            if (MessageBox.Show(this, "Se devolverá la interfaz de video del iPhone al controlador de Apple. La pantalla no se verá hasta que vuelvas a asignar WinUSB. Windows pedirá permiso de administrador.\n\n¿Continuar?", "Restaurar controlador", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            Restore.IsEnabled = false; await _w.RestoreDriver(); Restore.IsEnabled = true; Keep.IsChecked = MainWindow.DriverTask.Exists;
        };
        Keep.IsChecked = MainWindow.DriverTask.Exists;
        Keep.Click += async (_, _) =>
        {
            var on = Keep.IsChecked == true; Keep.IsEnabled = false; await MainWindow.Driver(on ? "auto" : "auto-off");
            Keep.IsChecked = MainWindow.DriverTask.Exists; Keep.IsEnabled = true; _s.KeepDriver = on; _w.Apply("");
        };
        Touch.IsChecked = s.Control; Touch.Click += (_, _) => { _w.SetControl(Touch.IsChecked == true); Touch.IsChecked = _s.Control; };
        Layout.SelectedIndex = (int)s.PhoneKeys; Pick(Layout, () => _s.PhoneKeys = (PhoneKeys)Layout.SelectedIndex, "teclas");
        Folder.Click += (_, _) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Settings.Folder}\""));
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        _loading = false;
    }
    void Pick(ComboBox c, Action set, string what) => c.SelectionChanged += (_, _) => { if (_loading || c.SelectedItem == null) return; set(); _w.Apply(what); };
    void Tick(CheckBox c, Action<bool> set, string what) => c.Click += (_, _) => { set(c.IsChecked == true); _w.Apply(what); };
    internal void Control(bool on) => Touch.IsChecked = on;
    internal void Volume(double v) { var l = _loading; _loading = true; Vol.Value = v; VolText.Text = $"{v * 100:F0} %"; _loading = l; }
    internal void Outputs(List<AudioOut> list)
    {
        var l = _loading; _loading = true; Output.Items.Clear(); Output.Items.Add(new AudioOut("", "Predeterminada de Windows")); foreach (var o in list) Output.Items.Add(o);
        if (_s.AudioDevice.Length > 0 && list.All(o => o.Id != _s.AudioDevice)) Output.Items.Add(new AudioOut(_s.AudioDevice, "Salida elegida (desconectada)"));
        Output.SelectedItem = Output.Items.Cast<AudioOut>().First(o => o.Id == _s.AudioDevice); _loading = l;
    }
}
