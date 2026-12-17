using LGSTrayCore;

namespace LGSTrayTests;

public sealed class BatteryHistoryStoreTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 12, 0, 0, TimeSpan.FromHours(-5));
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"lgstray-history-{Guid.NewGuid():N}");

    private string FilePath => Path.Combine(_dir, "battery-history.json");

    public BatteryHistoryStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void MissingFile_GivesEmptyHistory()
    {
        var h = new BatteryHistoryStore(FilePath).Get("dev-1");
        Assert.Empty(h.Samples);
        Assert.Null(h.AnchorLevel);
    }

    [Fact]
    public void CorruptFile_GivesEmptyHistory()
    {
        File.WriteAllText(FilePath, "{not json");
        var h = new BatteryHistoryStore(FilePath).Get("dev-1");
        Assert.Empty(h.Samples);
    }

    [Fact]
    public void NullEntries_AreTreatedAsEmpty()
    {
        File.WriteAllText(FilePath, """{"a":null,"b":{"Samples":null,"AnchorLevel":50}}""");
        var store = new BatteryHistoryStore(FilePath);

        Assert.Empty(store.Get("a").Samples);
        var b = store.Get("b");
        Assert.Empty(b.Samples);
        Assert.Equal(50, b.AnchorLevel);
        Assert.Null(DrainEstimator.TimeLeft(b, 50));
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var store = new BatteryHistoryStore(FilePath);
        var h = store.Get("dev-1");
        h.Samples.Add(new DrainSample(2.5, T0));
        h.Samples.Add(new DrainSample(3.0, T0.AddHours(4)));
        h.AnchorLevel = 55;
        h.AnchorUseHours = 1.5;
        h.LastReading = T0.AddHours(5);
        store.Save();

        var loaded = new BatteryHistoryStore(FilePath).Get("dev-1");

        Assert.Equal(h.Samples, loaded.Samples);
        Assert.Equal(55, loaded.AnchorLevel);
        Assert.Equal(1.5, loaded.AnchorUseHours);
        Assert.Equal(T0.AddHours(5), loaded.LastReading);
    }

    [Fact]
    public void Save_CreatesDirectory()
    {
        var path = Path.Combine(_dir, "nested", "battery-history.json");
        var store = new BatteryHistoryStore(path);
        store.Get("dev-1").AnchorLevel = 40;
        store.Save();

        Assert.Equal(40, new BatteryHistoryStore(path).Get("dev-1").AnchorLevel);
    }

    [Fact]
    public void Histories_AreKeptPerDevice()
    {
        var store = new BatteryHistoryStore(FilePath);
        store.Get("mouse").AnchorLevel = 60;
        store.Get("keyboard").AnchorLevel = 80;
        store.Save();

        var loaded = new BatteryHistoryStore(FilePath);
        Assert.Equal(60, loaded.Get("mouse").AnchorLevel);
        Assert.Equal(80, loaded.Get("keyboard").AnchorLevel);
    }

    [Fact]
    public void Get_ReturnsTheSameHistoryEachTime()
    {
        var store = new BatteryHistoryStore(FilePath);
        Assert.Same(store.Get("dev-1"), store.Get("dev-1"));
    }

    [Fact]
    public void SaveIfDue_WritesAtMostOncePerInterval()
    {
        // The headset reports every 10 s; rewriting the file on each reading is ~360 writes an hour.
        var store = new BatteryHistoryStore(FilePath);
        store.Get("dev-1").AnchorLevel = 80;
        Assert.True(store.SaveIfDue(T0));

        store.Get("dev-1").AnchorLevel = 70;
        Assert.False(store.SaveIfDue(T0 + TimeSpan.FromSeconds(30)));
        Assert.Equal(80, new BatteryHistoryStore(FilePath).Get("dev-1").AnchorLevel);

        Assert.True(store.SaveIfDue(T0 + BatteryHistoryStore.MinSaveInterval));
        Assert.Equal(70, new BatteryHistoryStore(FilePath).Get("dev-1").AnchorLevel);
    }
}
