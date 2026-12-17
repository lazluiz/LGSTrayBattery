using LGSTrayHID;
using LGSTrayPrimitives;

namespace LGSTrayTests;

public class ArctisRepliesTests
{
    // Replies captured from the 1038:22A1 dongle on 2026-12-16, checked against SteelSeries GG.
    [Fact]
    public void Parse_OnBattery() =>
        Assert.Equal(new ArctisReading(ArctisState.OnBattery, 73), ArctisReplies.Parse([0xb0, 0x03, 0x49, 0x03, 0x64, 0x01]));

    [Fact]
    public void Parse_Charging() =>
        Assert.Equal(new ArctisReading(ArctisState.Charging, 75), ArctisReplies.Parse([0xb0, 0x03, 0x4b, 0x01, 0x64, 0x00]));

    [Fact]
    public void Parse_Off_DoesNotTrustThePercent() =>
        Assert.Equal(new ArctisReading(ArctisState.Off, 0), ArctisReplies.Parse([0xb0, 0x02, 0x4b, 0x00, 0x64, 0x64, 0x00, 0x00, 0x01]));

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0xb0, 0x03, 0x49 })]
    [InlineData(new byte[] { 0xc0, 0x03, 0x49, 0x03 })]
    [InlineData(new byte[] { 0xb0, 0x03, 0x65, 0x03 })]
    [InlineData(new byte[] { 0xb0, 0x03, 0x49, 0x02 })]
    public void Parse_Rejects(byte[] reply) => Assert.Null(ArctisReplies.Parse(reply));

    [Fact]
    public void ToPowerStatus_Maps()
    {
        Assert.Equal(PowerSupplyStatus.POWER_SUPPLY_STATUS_DISCHARGING, ArctisReplies.ToPowerStatus(new(ArctisState.OnBattery, 73)));
        Assert.Equal(PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING, ArctisReplies.ToPowerStatus(new(ArctisState.Charging, 75)));
        // The headset has no "full" state; at 100% on the cable it still says charging, as GG shows.
        Assert.Equal(PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING, ArctisReplies.ToPowerStatus(new(ArctisState.Charging, 100)));
    }

    [Fact]
    public void Name_KnownAndUnknown()
    {
        Assert.Equal("Arctis Nova 7P", ArctisModels.Name(0x22A1));
        Assert.Null(ArctisModels.Name(0x2202));
    }

    [Theory]
    [InlineData((ushort)0x22A1, 3, (ushort)0xFFC0, true)]
    [InlineData((ushort)0x22A1, 5, (ushort)0xFF00, false)]
    [InlineData((ushort)0x22A1, 4, (ushort)0x000C, false)]
    [InlineData((ushort)0x2202, 3, (ushort)0xFFC0, false)]
    public void IsStatusInterface(ushort pid, int iface, ushort page, bool expected) =>
        Assert.Equal(expected, ArctisModels.IsStatusInterface(pid, iface, page));
}
