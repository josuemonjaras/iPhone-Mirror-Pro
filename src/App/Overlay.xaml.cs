// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
namespace IMP;

/// <summary>Capa flotante sobre el video. Se oculta del todo cuando no muestra nada, para no costar rendimiento.</summary>
public partial class Overlay : Window
{
    public bool BarShown { get; private set; } = true; int _toast;
    public Overlay()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; Win.SetWindowLongPtr(h, -20, Win.GetWindowLongPtr(h, -20) | 0x08000000 | 0x80); }; // NOACTIVATE | TOOLWINDOW
    }
    static void Fade(UIElement e, double to, int ms, Action? done = null)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuadraticEase() };
        if (done != null) a.Completed += (_, _) => done(); e.BeginAnimation(OpacityProperty, a);
    }
    public void ShowBar(bool on)
    {
        if (on == BarShown) return; BarShown = on; Bar.IsHitTestVisible = on; if (on) Visibility = Visibility.Visible;
        Fade(Bar, on ? 1 : 0, on ? 140 : 260, Settle);
    }
    public async void Say(string text)
    {
        ToastText.Text = text; Visibility = Visibility.Visible; Fade(Toast, 1, 120); var n = ++_toast; await Task.Delay(1500);
        if (n == _toast) Fade(Toast, 0, 260, Settle);
    }
    public void ShowStats(bool on) { Stats.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (on) Visibility = Visibility.Visible; else Settle(); }
    void Settle() { if (!BarShown && Stats.Visibility != Visibility.Visible && Toast.Opacity < .01) Visibility = Visibility.Hidden; }
}
