using LGSTrayCore;
using Microsoft.Win32;
using System;
using System.Threading.Tasks;

namespace LGSTrayUI;

/// <summary>
/// Explorer creates an icon's NotifyIconSettings entry a moment after the icon is added, so the pin
/// is retried for a short while each time a tray icon appears.
/// </summary>
public static class TrayIconPinScheduler
{
    private const int Attempts = 15;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    public static void Schedule()
    {
        var exe = Environment.ProcessPath;
        if (exe == null || !OperatingSystem.IsWindows())
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            for (int i = 0; i < Attempts; i++)
            {
                await Task.Delay(Interval);
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey(TrayIconPin.SettingsKeyPath, writable: true);
                    if (key != null && TrayIconPin.PromoteUndecided(key, exe) > 0)
                    {
                        return;
                    }
                }
                catch (Exception)
                {
                    // Pinning is cosmetic; a registry error must not take the tray down.
                    return;
                }
            }
        });
    }
}
