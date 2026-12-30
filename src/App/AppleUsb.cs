// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using Microsoft.Win32;
namespace IMP;

/// <summary>Qué aporta el servicio USB de Apple en este PC: el servicio clásico de Windows o una app de Microsoft Store.</summary>
static class AppleUsb
{
    public static bool Classic { get { using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Apple Mobile Device Service"); return k != null; } }
    /// <summary>Identificador de la app de Store que hay que abrir, o null si no hay ninguna.</summary>
    public static string? StoreApp
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"); var n = k?.GetSubKeyNames() ?? [];
            return n.Any(x => x.StartsWith("AppleInc.AppleDevices_")) ? "AppleInc.AppleDevices_nzyj5cx40ttqa!App" : n.Any(x => x.StartsWith("AppleInc.iTunes_")) ? "AppleInc.iTunes_nzyj5cx40ttqa!iTunes" : null;
        }
    }
    public static bool Installed => Classic || StoreApp != null;
    public static void Open(bool minimized = false) { if (StoreApp is { } id) Run("explorer.exe", @"shell:AppsFolder\" + id, minimized); }
    public static void Store() => Run("explorer.exe", "ms-windows-store://pdp/?productid=9NP83LWLPZ9K", false);
    static void Run(string exe, string args, bool minimized) { try { Process.Start(new ProcessStartInfo(exe, args) { WindowStyle = minimized ? ProcessWindowStyle.Minimized : ProcessWindowStyle.Normal }); } catch (Exception e) { Log.Write(e.Message); } }
}
