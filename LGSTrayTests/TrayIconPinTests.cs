using LGSTrayCore;
using Microsoft.Win32;

namespace LGSTrayTests;

public sealed class TrayIconPinTests : IDisposable
{
    private const string Exe = @"C:\Users\me\AppData\Local\Programs\LGSTray\LGSTray.exe";
    private static readonly Guid LocalAppData = new("F1B32785-6FBA-4FCF-9D55-7B8E7F157091");

    private readonly string _keyPath = $@"Software\LGSTrayTests\{Guid.NewGuid():N}";
    private readonly RegistryKey _root;

    public TrayIconPinTests() => _root = Registry.CurrentUser.CreateSubKey(_keyPath);

    public void Dispose()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_keyPath);
    }

    private static string? Folders(Guid id) => id == LocalAppData ? @"C:\Users\me\AppData\Local" : null;

    private void AddEntry(string name, string exePath, int? promoted = null)
    {
        using var k = _root.CreateSubKey(name);
        k.SetValue("ExecutablePath", exePath);
        if (promoted is int p) k.SetValue("IsPromoted", p, RegistryValueKind.DWord);
    }

    private object? Promoted(string name)
    {
        using var k = _root.OpenSubKey(name);
        return k!.GetValue("IsPromoted");
    }

    [Fact]
    public void UndecidedEntry_IsPromoted()
    {
        AddEntry("1", Exe);
        Assert.Equal(1, TrayIconPin.PromoteUndecided(_root, Exe, Folders));
        Assert.Equal(1, Promoted("1"));
    }

    [Fact]
    public void UserHiddenEntry_StaysHidden()
    {
        AddEntry("1", Exe, promoted: 0);
        TrayIconPin.PromoteUndecided(_root, Exe, Folders);
        Assert.Equal(0, Promoted("1"));
    }

    [Fact]
    public void KnownFolderPath_Matches()
    {
        AddEntry("1", @"{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}\Programs\LGSTray\LGSTray.exe");
        Assert.Equal(1, TrayIconPin.PromoteUndecided(_root, Exe, Folders));
        Assert.Equal(1, Promoted("1"));
    }

    [Fact]
    public void OtherApps_AreLeftAlone()
    {
        AddEntry("1", @"C:\Other\LGSTray.exe");
        AddEntry("2", @"{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}\Programs\Other\app.exe");
        Assert.Equal(0, TrayIconPin.PromoteUndecided(_root, Exe, Folders));
        Assert.Null(Promoted("1"));
        Assert.Null(Promoted("2"));
    }

    [Fact]
    public void PathMatch_IgnoresCase()
    {
        AddEntry("1", Exe.ToUpperInvariant());
        Assert.Equal(1, TrayIconPin.PromoteUndecided(_root, Exe, Folders));
    }

    [Theory]
    [InlineData(@"C:\a\b.exe", @"C:\a\b.exe")]
    [InlineData(@"{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}\x.exe", @"C:\Users\me\AppData\Local\x.exe")]
    [InlineData(@"{00000000-0000-0000-0000-000000000001}\x.exe", @"{00000000-0000-0000-0000-000000000001}\x.exe")]
    [InlineData(@"{not-a-guid}\x.exe", @"{not-a-guid}\x.exe")]
    public void Expand_ResolvesKnownFolders(string input, string expected) =>
        Assert.Equal(expected, TrayIconPin.Expand(input, Folders));
}
