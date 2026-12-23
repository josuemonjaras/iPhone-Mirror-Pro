// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
namespace IMP;

public partial class App : Application
{
    static Mutex? _one; static EventWaitHandle? _show;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _one = new Mutex(true, "iPhoneMirrorPro.Instancia", out var first);
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, "iPhoneMirrorPro.Mostrar");
        if (!first) { _show.Set(); Shutdown(); return; }
        Log.Start(); Log.Write("inicio version=" + typeof(App).Assembly.GetName().Version);
        DispatcherUnhandledException += (_, x) => { Log.Write("error de interfaz: " + x.Exception); x.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, x) => Log.Write("error fatal: " + x.ExceptionObject);
        var w = new MainWindow(Settings.Load(), e.Args.Contains("--pantalla-completa")); MainWindow = w; w.Show();
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(w.BringUp), null, -1, false);
    }
}
