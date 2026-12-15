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
    public void Update_WithoutSourceKey_DefaultsToEmpty() =>
        Assert.Equal("", new UpdateMessage("d", 1, PowerSupplyStatus.POWER_SUPPLY_STATUS_FULL, -1, DateTimeOffset.Now).sourceKey);
}
