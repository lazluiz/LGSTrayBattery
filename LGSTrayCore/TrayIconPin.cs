using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace LGSTrayCore;

/// <summary>
/// Moves this app's tray icon out of the Windows 11 overflow flyout, once.
/// Explorer keeps one subkey per tray icon under <see cref="SettingsKeyPath"/>, created the first
/// time the icon is shown. <c>IsPromoted</c> is absent on entries nobody has toggled (seen on this
/// machine); 1 shows the icon on the taskbar, 0 keeps it in the overflow. Only absent values are set,
/// so an icon the user hid (assumed to be written as 0 by Settings) stays hidden.
/// </summary>
[SupportedOSPlatform("windows")]
public static class TrayIconPin
{
    public const string SettingsKeyPath = @"Control Panel\NotifyIconSettings";
    private const string PromotedValue = "IsPromoted";

    /// <summary>Promotes every not-yet-decided entry for <paramref name="exePath"/>; returns how many entries matched.</summary>
    public static int PromoteUndecided(RegistryKey settingsKey, string exePath, Func<Guid, string?>? knownFolder = null)
    {
        knownFolder ??= KnownFolderPath;
        int matched = 0;

        foreach (var name in settingsKey.GetSubKeyNames())
        {
            using var entry = settingsKey.OpenSubKey(name, writable: true);
            if (entry?.GetValue("ExecutablePath") is not string path
                || !SamePath(Expand(path, knownFolder), exePath))
            {
                continue;
            }

            matched++;
            if (entry.GetValue(PromotedValue) == null)
            {
                entry.SetValue(PromotedValue, 1, RegistryValueKind.DWord);
            }
        }

        return matched;
    }

    /// <summary>Explorer writes paths under known folders as "{FOLDERID}\rest"; turns them back into plain paths.</summary>
    public static string Expand(string path, Func<Guid, string?> knownFolder)
    {
        int close = path.IndexOf('}');
        if (!path.StartsWith('{') || close < 0 || !Guid.TryParse(path.AsSpan(0, close + 1), out var id))
        {
            return path;
        }

        var root = knownFolder(id);
        return root == null ? path : Path.Join(root, path[(close + 1)..].TrimStart('\\'));
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private static string? KnownFolderPath(Guid id)
    {
        if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var ptr) != 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(ptr);
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(
        [MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);
}
