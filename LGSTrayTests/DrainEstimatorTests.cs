using LGSTrayCore;
using LGSTrayPrimitives;
using static LGSTrayPrimitives.PowerSupplyStatus;

namespace LGSTrayTests;

public class DrainEstimatorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(630);
    private static readonly TimeSpan Poll = TimeSpan.FromMinutes(10);

    private static bool Observe(DeviceDrainHistory h, double level, DateTimeOffset time, PowerSupplyStatus status = POWER_SUPPLY_STATUS_DISCHARGING)
        => DrainEstimator.Observe(h, level, status, time, MaxGap);

    /// <summary>Readings every 10 minutes at <paramref name="level"/>, <paramref name="count"/> times after <paramref name="from"/>.</summary>
    private static DateTimeOffset Hold(DeviceDrainHistory h, double level, DateTimeOffset from, int count)
    {
        var t = from;
        for (int i = 0; i < count; i++) { t += Poll; Observe(h, level, t); }
        return t;
    }

    [Fact]
    public void FirstDischargingReading_SetsAnchor()
    {
        var h = new DeviceDrainHistory();
        Assert.True(Observe(h, 60, T0));
        Assert.Equal(60, h.AnchorLevel);
        Assert.Equal(0, h.AnchorUseHours);
        Assert.Equal(T0, h.LastReading);
        Assert.Empty(h.Samples);
    }

    [Fact]
    public void ShortGaps_Accumulate()
    {
        var h = new DeviceDrainHistory();
        Observe(h, 60, T0);
        Observe(h, 59, T0 + Poll);
        Observe(h, 58, T0 + 2 * Poll);
        Assert.Equal(20.0 / 60, h.AnchorUseHours, 6);
        Assert.Empty(h.Samples);
    }

    [Fact]
    public void LongGap_IsNotCounted()
    {
        var h = new DeviceDrainHistory();
        Observe(h, 60, T0);
        Observe(h, 60, T0.AddHours(8));
        Assert.Equal(0, h.AnchorUseHours);
        Assert.Equal(T0.AddHours(8), h.LastReading);
    }

    [Fact]
    public void FivePointDrop_RecordsSample()
    {
        var h = new DeviceDrainHistory();
        Observe(h, 60, T0);
        var t = Hold(h, 58, T0, 29);
        Observe(h, 55, t + Poll);
        var sample = Assert.Single(h.Samples);
        Assert.Equal(5.0, sample.Hours, 6);
        Assert.Equal(t + Poll, sample.RecordedAt);
        Assert.Equal(55, h.AnchorLevel);
        Assert.Equal(0, h.AnchorUseHours);
    }

    [Fact]
    public void BigDrop_IsNormalisedToFivePoints()
    {
        var h = new DeviceDrainHistory();
        Observe(h, 60, T0);
        var t = Hold(h, 57, T0, 23);
        Observe(h, 50, t + Poll);
        Assert.Equal(2.0, Assert.Single(h.Samples).Hours, 6);
    }

    [Fact]
    public void DropWithNoUseTime_RecordsNothing()
    {
        var h = new DeviceDrainHistory();
        Observe(h, 60, T0);
        Observe(h, 54, T0.AddHours(9));
        Assert.Empty(h.Samples);
        Assert.Equal(54, h.AnchorLevel);
    }

    [Fact]
    public void WobbleUp_WithinAnchor_ChangesNothing()
    {
        var h = new DeviceDrainHistory();
        Observe(h, 60, T0);
        Observe(h, 58, T0 + Poll);
        Observe(h, 59, T0 + 2 * Poll);
        Assert.Equal(60, h.AnchorLevel);
        Assert.Equal(20.0 / 60, h.AnchorUseHours, 6);
    }

    [Fact]
    public void RiseOfTwo_RestartsDrop()
    {
        var h = new DeviceDrainHistory();
        Observe(h, 60, T0);
        Observe(h, 62, T0 + Poll);
        Assert.Equal(62, h.AnchorLevel);
        Assert.Equal(0, h.AnchorUseHours);
    }

    [Fact]
    public void RiseOfOne_IsWobble_KeepsDrop()
    {
        var h = new DeviceDrainHistory();
        Observe(h, 60, T0);
        Observe(h, 61, T0 + Poll);
        Assert.Equal(60, h.AnchorLevel);
        Assert.Equal(10.0 / 60, h.AnchorUseHours, 6);
    }

    [Fact]
    public void Charging_DiscardsPartialDrop_KeepsSamples()
    {
        var h = new DeviceDrainHistory();
        Observe(h, 60, T0);
        var t = Hold(h, 58, T0, 29);
        t += Poll; Observe(h, 55, t);
        t += Poll; Observe(h, 54, t);

        Assert.True(Observe(h, 54, t + Poll, POWER_SUPPLY_STATUS_CHARGING));

        Assert.Null(h.AnchorLevel);
        Assert.Equal(0, h.AnchorUseHours);
        Assert.Null(h.LastReading);
        Assert.Single(h.Samples);
    }

    [Fact]
    public void Full_AlsoEndsTheDrop()
    {
        var h = new DeviceDrainHistory();
        Observe(h, 60, T0);
        Observe(h, 100, T0 + Poll, POWER_SUPPLY_STATUS_FULL);
        Assert.Null(h.AnchorLevel);
    }

    [Fact]
    public void UnknownLevel_Ignored()
    {
        var h = new DeviceDrainHistory();
        Observe(h, 60, T0);
        Assert.False(Observe(h, -1, T0 + Poll));
        Assert.Equal(T0, h.LastReading);
    }

    [Fact]
    public void UnknownStatus_Ignored()
    {
        var h = new DeviceDrainHistory();
        Assert.False(Observe(h, 60, T0, POWER_SUPPLY_STATUS_UNKNOWN));
        Assert.Null(h.AnchorLevel);
    }

    [Fact]
    public void KeepsLastTenSamples()
    {
        var h = new DeviceDrainHistory();
        var t = T0;
        double level = 100;
        Observe(h, level, t);
        for (int i = 0; i < 12; i++)
        {
            t = Hold(h, level, t, i + 1);
            level -= 5;
            t += Poll;
            Observe(h, level, t);
        }

        Assert.Equal(10, h.Samples.Count);
        // Drop i took i + 2 polls of 10 min; the first two (20 and 30 min) are gone.
        Assert.Equal(40.0 / 60, h.Samples[0].Hours, 6);
    }

    [Fact]
    public void TimeLeft_NoSamples_IsNull() => Assert.Null(DrainEstimator.TimeLeft(new DeviceDrainHistory(), 60));

    [Fact]
    public void TimeLeft_IsLevelOverFiveTimesMean()
    {
        var h = new DeviceDrainHistory { Samples = [new(2, T0), new(4, T0)] };
        Assert.Equal(TimeSpan.FromHours(36), DrainEstimator.TimeLeft(h, 60));
    }

    [Fact]
    public void TimeLeft_UnknownLevel_IsNull()
    {
        var h = new DeviceDrainHistory { Samples = [new(2, T0)] };
        Assert.Null(DrainEstimator.TimeLeft(h, -1));
    }
}
