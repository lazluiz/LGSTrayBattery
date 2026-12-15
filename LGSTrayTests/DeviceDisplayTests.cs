using LGSTrayCore;
using LGSTrayPrimitives;
using static LGSTrayPrimitives.PowerSupplyStatus;

namespace LGSTrayTests;

public class DeviceDisplayTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private const PowerSupplyStatus CHARGING = POWER_SUPPLY_STATUS_CHARGING;
    private const PowerSupplyStatus FULL = POWER_SUPPLY_STATUS_FULL;
    private const PowerSupplyStatus DISCHARGING = POWER_SUPPLY_STATUS_DISCHARGING;

    [Fact] public void Stale_GHubNever() => Assert.False(DeviceDisplay.IsStale(false, true, T0, T0.AddHours(5), 600, 10));
    [Fact] public void Stale_At631s() => Assert.True(DeviceDisplay.IsStale(true, false, T0, T0.AddSeconds(631), 600, 10));
    [Fact] public void Fresh_At629s() => Assert.False(DeviceDisplay.IsStale(true, false, T0, T0.AddSeconds(629), 600, 10));
    [Fact] public void Stale_AllSourcesLost() => Assert.True(DeviceDisplay.IsStale(true, true, T0, T0, 600, 10));
    [Fact] public void Stale_NeverUpdated_IsNotStale() => Assert.False(DeviceDisplay.IsStale(true, false, DateTimeOffset.MinValue, T0, 600, 10));

    [Fact] public void Tip_ChargingVoltage() => Assert.Equal("G703 LIGHTSPEED · Charging · ~62% now (est.) · 13% when plugged in", DeviceDisplay.ToolTip("G703 LIGHTSPEED", 62, CHARGING, 4050, 13, false, T0, T0));
    [Fact] public void Tip_ChargingReal_NoPlug() => Assert.Equal("MX Keys · Charging · 62% now", DeviceDisplay.ToolTip("MX Keys", 62, CHARGING, -1, null, false, T0, T0));
    [Fact] public void Tip_Full() => Assert.Equal("G703 LIGHTSPEED · Full", DeviceDisplay.ToolTip("G703 LIGHTSPEED", 100, FULL, 4180, 13, false, T0, T0));
    [Fact] public void Tip_Discharging() => Assert.Equal("G703 LIGHTSPEED, 54%", DeviceDisplay.ToolTip("G703 LIGHTSPEED", 54, DISCHARGING, 3900, null, false, T0, T0));
    [Fact] public void Tip_StaleDischarging() => Assert.Equal("G703 LIGHTSPEED, 54% · last seen 3 h ago", DeviceDisplay.ToolTip("G703 LIGHTSPEED", 54, DISCHARGING, 3900, null, true, T0, T0.AddHours(3)));
    [Fact] public void Tip_OnBattery_WithTimeLeft() => Assert.Equal("G703 LIGHTSPEED, 60% · ~36 h left", DeviceDisplay.ToolTip("G703 LIGHTSPEED", 60, DISCHARGING, 3900, null, false, T0, T0, TimeSpan.FromHours(36)));
    [Fact] public void Tip_UnderAnHour() => Assert.Equal("G703 LIGHTSPEED, 4% · <1 h left", DeviceDisplay.ToolTip("G703 LIGHTSPEED", 4, DISCHARGING, 3500, null, false, T0, T0, TimeSpan.FromMinutes(40)));
    [Fact] public void Tip_Charging_IgnoresTimeLeft() => Assert.Equal("MX Keys · Charging · 62% now", DeviceDisplay.ToolTip("MX Keys", 62, CHARGING, -1, null, false, T0, T0, TimeSpan.FromHours(36)));
    [Fact] public void Tip_Stale_IgnoresTimeLeft() => Assert.Equal("G703 LIGHTSPEED, 60% · last seen 2 h ago", DeviceDisplay.ToolTip("G703 LIGHTSPEED", 60, DISCHARGING, 3900, null, true, T0, T0.AddHours(2), TimeSpan.FromHours(36)));
    [Fact] public void Tip_NoReading_IgnoresTimeLeft() => Assert.Equal("G703 LIGHTSPEED, ?", DeviceDisplay.ToolTip("G703 LIGHTSPEED", -1, DISCHARGING, -1, null, false, T0, T0, TimeSpan.FromHours(36)));
    [Fact] public void Tip_NoReading() => Assert.Equal("G703 LIGHTSPEED, ?", DeviceDisplay.ToolTip("G703 LIGHTSPEED", -1, DISCHARGING, -1, null, false, DateTimeOffset.MinValue, T0));

    [Fact] public void Relative_JustNow() => Assert.Equal("just now", DeviceDisplay.Relative(TimeSpan.FromSeconds(59)));
    [Fact] public void Relative_Minutes() => Assert.Equal("5 min ago", DeviceDisplay.Relative(TimeSpan.FromMinutes(5.5)));
    [Fact] public void Relative_Hours() => Assert.Equal("3 h ago", DeviceDisplay.Relative(TimeSpan.FromHours(3)));
    [Fact] public void Relative_Days() => Assert.Equal("2 d ago", DeviceDisplay.Relative(TimeSpan.FromDays(2.2)));

    [Fact] public void PluggedIn_CapturedOnStartCharging() => Assert.Equal(13, DeviceDisplay.NextPluggedIn(DISCHARGING, 13, null, CHARGING));
    [Fact] public void PluggedIn_KeptWhileCharging() => Assert.Equal(13, DeviceDisplay.NextPluggedIn(CHARGING, 62, 13, CHARGING));
    [Fact] public void PluggedIn_KeptWhenFull() => Assert.Equal(13, DeviceDisplay.NextPluggedIn(CHARGING, 98, 13, FULL));
    [Fact] public void PluggedIn_ClearedOnUnplug() => Assert.Null(DeviceDisplay.NextPluggedIn(CHARGING, 62, 13, DISCHARGING));
    [Fact] public void PluggedIn_UnknownWhenFirstSeenCharging() => Assert.Null(DeviceDisplay.NextPluggedIn(DISCHARGING, -1, null, CHARGING));
}
