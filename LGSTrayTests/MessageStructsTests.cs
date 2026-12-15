using LGSTrayPrimitives;
using LGSTrayPrimitives.MessageStructs;
using MessagePack;

namespace LGSTrayTests;

public class MessageStructsTests
{
    [Fact]
    public void SourceLost_RoundTripsThroughMessagePack()
    {
        var time = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
        IPCMessage sent = new SourceLostMessage("dev-1", "wired:abc", time);

        var received = MessagePackSerializer.Deserialize<IPCMessage>(MessagePackSerializer.Serialize(sent));

        var lost = Assert.IsType<SourceLostMessage>(received);
        Assert.Equal("dev-1", lost.deviceId);
        Assert.Equal("wired:abc", lost.sourceKey);
        Assert.Equal(time, lost.time);
    }

    [Fact]
    public void Update_CarriesSourceKey()
    {
        IPCMessage sent = new UpdateMessage("dev-1", 54, PowerSupplyStatus.POWER_SUPPLY_STATUS_DISCHARGING, 3900, DateTimeOffset.Now, sourceKey: "recv:abc");

        var received = Assert.IsType<UpdateMessage>(MessagePackSerializer.Deserialize<IPCMessage>(MessagePackSerializer.Serialize(sent)));

        Assert.Equal("recv:abc", received.sourceKey);
    }

    [Fact]
    public void Init_RoundTripsThroughMessagePack()
    {
        IPCMessage sent = new InitMessage("dev-1", "G703 LIGHTSPEED", true, DeviceType.Mouse);

        var received = Assert.IsType<InitMessage>(MessagePackSerializer.Deserialize<IPCMessage>(MessagePackSerializer.Serialize(sent)));

        Assert.Equal("dev-1", received.deviceId);
        Assert.Equal("G703 LIGHTSPEED", received.deviceName);
        Assert.True(received.hasBattery);
        Assert.Equal(DeviceType.Mouse, received.deviceType);
    }

    [Fact]
    public void Update_RoundTripsAllFields()
    {
        var time = new DateTimeOffset(2026, 12, 15, 16, 0, 0, TimeSpan.FromHours(-5));
        IPCMessage sent = new UpdateMessage("dev-1", 62.5, PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING, 4050, time, mileage: 12.5, sourceKey: "wired:abc");

        var received = Assert.IsType<UpdateMessage>(MessagePackSerializer.Deserialize<IPCMessage>(MessagePackSerializer.Serialize(sent)));

        Assert.Equal("dev-1", received.deviceId);
        Assert.Equal(62.5, received.batteryPercentage);
        Assert.Equal(PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING, received.powerSupplyStatus);
        Assert.Equal(4050, received.batteryMVolt);
        Assert.Equal(time, received.updateTime);
        Assert.Equal(12.5, received.Mileage);
        Assert.Equal("wired:abc", received.sourceKey);
    }

    [Fact]
    public void Update_WithoutSourceKey_DefaultsToEmpty() =>
        Assert.Equal("", new UpdateMessage("d", 1, PowerSupplyStatus.POWER_SUPPLY_STATUS_FULL, -1, DateTimeOffset.Now).sourceKey);
}
