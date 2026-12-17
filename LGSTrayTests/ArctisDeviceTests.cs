using LGSTrayHID;
using LGSTrayPrimitives;
using LGSTrayPrimitives.MessageStructs;

namespace LGSTrayTests;

public class ArctisDeviceTests
{
    private static readonly byte[] OnBattery73 = [0xb0, 0x03, 0x49, 0x03];
    private static readonly byte[] Charging75 = [0xb0, 0x03, 0x4b, 0x01];
    private static readonly byte[] Off = [0xb0, 0x02, 0x4b, 0x00];

    private sealed class FakeTransport : IArctisTransport
    {
        public readonly Queue<byte[]?> Replies = new();
        /// <summary>Reports the device sends only once it has been written to.</summary>
        public readonly Queue<byte[]?> AfterWrite = new();
        public readonly List<byte[]> Writes = [];
        public bool WriteOk = true;
        public bool Disposed;

        public bool Write(byte[] report)
        {
            Writes.Add(report);
            while (AfterWrite.Count > 0) { Replies.Enqueue(AfterWrite.Dequeue()); }
            return WriteOk;
        }
        public byte[]? Read(int timeoutMs) => Replies.Count > 0 ? Replies.Dequeue() : null;
        public void Dispose() => Disposed = true;
    }

    private readonly FakeTransport _transport = new();
    private readonly List<(IPCMessageType Type, IPCMessage Message)> _posted = [];

    private ArctisDevice Make(params string[] disabledTags) =>
        new(_transport, "ss-1", "Arctis Nova 7P", "steelseries:abc", (t, m) => _posted.Add((t, m)), disabledTags);

    private bool Poll(ArctisDevice device, params byte[][] replies)
    {
        foreach (var r in replies) { _transport.AfterWrite.Enqueue(r); }
        return device.PollOnce();
    }

    [Fact]
    public void FirstOnlineReading_PostsInitThenUpdate()
    {
        var device = Make();
        Assert.True(Poll(device, OnBattery73));

        Assert.Equal([IPCMessageType.INIT, IPCMessageType.UPDATE], _posted.Select(x => x.Type));
        var init = Assert.IsType<InitMessage>(_posted[0].Message);
        Assert.Equal(("ss-1", "Arctis Nova 7P", true, DeviceType.Headset), (init.deviceId, init.deviceName, init.hasBattery, init.deviceType));
        var update = Assert.IsType<UpdateMessage>(_posted[1].Message);
        Assert.Equal((73.0, PowerSupplyStatus.POWER_SUPPLY_STATUS_DISCHARGING, "steelseries:abc"), (update.batteryPercentage, update.powerSupplyStatus, update.sourceKey));

        var write = Assert.Single(_transport.Writes);
        Assert.Equal(65, write.Length);
        Assert.Equal((byte)0x00, write[0]);
        Assert.Equal((byte)0xB0, write[1]);
    }

    [Fact]
    public void NotAnnouncedUntilFirstOnlineReading()
    {
        var device = Make();
        Assert.True(Poll(device, Off));
        Assert.True(Poll(device, Off));
        Assert.Empty(_posted);

        Poll(device, OnBattery73);
        Assert.Equal([IPCMessageType.INIT, IPCMessageType.UPDATE], _posted.Select(x => x.Type));
    }

    [Fact]
    public void OffPostsSourceLostOnce()
    {
        var device = Make();
        Poll(device, OnBattery73);
        Poll(device, Off);
        Poll(device, Off);
        Poll(device, Charging75);

        Assert.Equal(
            [IPCMessageType.INIT, IPCMessageType.UPDATE, IPCMessageType.SOURCE_LOST, IPCMessageType.UPDATE],
            _posted.Select(x => x.Type));
        var lost = Assert.IsType<SourceLostMessage>(_posted[2].Message);
        Assert.Equal(("ss-1", "steelseries:abc"), (lost.deviceId, lost.sourceKey));
        Assert.Equal(PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING, Assert.IsType<UpdateMessage>(_posted[3].Message).powerSupplyStatus);
    }

    [Fact]
    public void SkipsForeignReportsBeforeB0()
    {
        var device = Make();
        Assert.True(Poll(device, [0xc0, 0x01], [0xd1, 0x02], OnBattery73));
        Assert.Equal(73.0, Assert.IsType<UpdateMessage>(_posted[1].Message).batteryPercentage);
    }

    [Fact]
    public void DrainsStaleReportsBeforeQuery()
    {
        // Windows hands every open handle each input report, including replies to GG's own
        // queries, so old readings wait in the buffer ahead of the answer to ours.
        var device = Make();
        _transport.Replies.Enqueue(OnBattery73);
        _transport.Replies.Enqueue(OnBattery73);
        Assert.True(Poll(device, Charging75));

        var update = Assert.IsType<UpdateMessage>(_posted[1].Message);
        Assert.Equal((75.0, PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING), (update.batteryPercentage, update.powerSupplyStatus));
    }

    [Fact]
    public void TooManyForeignReports_GivesUp()
    {
        var device = Make();
        byte[] foreign = [0xc0, 0x01];
        Assert.False(Poll(device, foreign, foreign, foreign, foreign, foreign, foreign, OnBattery73));
        Assert.Empty(_posted);
    }

    [Fact]
    public void FailedWriteOrTimeout_PostsNothing()
    {
        var device = Make();
        _transport.WriteOk = false;
        Assert.False(Poll(device, OnBattery73));
        _transport.Replies.Clear();

        _transport.WriteOk = true;
        Assert.False(device.PollOnce());
        Assert.Empty(_posted);
    }

    [Fact]
    public void DisabledDevicePostsNothing()
    {
        var device = Make("Nova 7P");
        Assert.True(device.Disabled);
        Assert.False(Poll(device, OnBattery73));
        Assert.Empty(_posted);
    }

    [Fact]
    public void DisposedDevicePostsNothing()
    {
        var device = Make();
        device.Dispose();
        Assert.True(_transport.Disposed);
        Assert.False(Poll(device, OnBattery73));
        Assert.Empty(_transport.Writes);
        Assert.Empty(_posted);
    }

    [Fact]
    public void PollsEveryTenSeconds() => Assert.Equal(TimeSpan.FromSeconds(10), ArctisDevice.PollPeriod);

    [Fact]
    public void MakeIdentifier_PrefersSerial()
    {
        var container = Guid.Parse("0123456789abcdef0123456789abcdef");
        Assert.Equal("ss-ABC", ArctisDevice.MakeIdentifier("ABC", container));
        Assert.Equal("ss-0123456789abcdef0123456789abcdef", ArctisDevice.MakeIdentifier(null, container));
        Assert.Equal("ss-0123456789abcdef0123456789abcdef", ArctisDevice.MakeIdentifier("", container));
    }
}
