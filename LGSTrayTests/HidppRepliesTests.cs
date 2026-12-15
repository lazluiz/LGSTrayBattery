using LGSTrayHID;

namespace LGSTrayTests;

public class HidppRepliesTests
{
    [Fact] public void DeviceCount_EmptyReply_IsNull() => Assert.Null(HidppReplies.ParseReceiverDeviceCount([]));
    [Fact] public void DeviceCount_ShortReply_IsNull() => Assert.Null(HidppReplies.ParseReceiverDeviceCount([0x10, 0xFF, 0x81]));
    [Fact] public void DeviceCount_ErrorReply_IsNull() => Assert.Null(HidppReplies.ParseReceiverDeviceCount([0x10, 0xFF, 0x8F, 0x81, 0x02, 0x00, 0x00]));
    [Fact] public void DeviceCount_Valid_ReturnsCount() => Assert.Equal(2, HidppReplies.ParseReceiverDeviceCount([0x10, 0xFF, 0x81, 0x02, 0x00, 0x02, 0x00]));

    [Fact] public void FeatureId_EmptyReply_Fails() => Assert.False(HidppReplies.TryParseFeatureId((Hidpp20)Array.Empty<byte>(), out _));

    [Fact]
    public void FeatureId_Valid()
    {
        Assert.True(HidppReplies.TryParseFeatureId((Hidpp20)new byte[] { 0x10, 1, 1, 0x1A, 0x10, 0x01, 0 }, out var id));
        Assert.Equal(0x1001, id);
    }

    [Fact] public void FeatureIndex_EmptyReply_Fails() => Assert.False(HidppReplies.TryParseFeatureIndex((Hidpp20)Array.Empty<byte>(), out _));

    [Fact]
    public void FeatureIndex_Valid()
    {
        Assert.True(HidppReplies.TryParseFeatureIndex((Hidpp20)new byte[] { 0x10, 1, 0, 0x0A, 0x05, 0, 0 }, out var idx));
        Assert.Equal(5, idx);
    }

    [Fact] public void HasParams_Empty_False() => Assert.False(((Hidpp20)Array.Empty<byte>()).HasParams(1));
    [Fact] public void HasParams_Seven_HasThree() => Assert.True(((Hidpp20)new byte[7]).HasParams(3));

    [Fact]
    public void FeatureMap_EnumerationGap_LeavesMapUnset()
    {
        var replies = new List<Hidpp20>
        {
            new byte[] { 0x10, 1, 1, 0x1A, 0x00, 0x00, 0 },
            Array.Empty<byte>(),
            new byte[] { 0x10, 1, 1, 0x1A, 0x10, 0x01, 0 },
        };
        Assert.Null(HidppDevice.BuildFeatureMap(replies));
    }

    [Fact]
    public void FeatureMap_Complete_MapsIdToIndex()
    {
        var replies = new List<Hidpp20>
        {
            new byte[] { 0x10, 1, 1, 0x1A, 0x00, 0x00, 0 },
            new byte[] { 0x10, 1, 1, 0x1A, 0x00, 0x01, 0 },
            new byte[] { 0x10, 1, 1, 0x1A, 0x10, 0x01, 0 },
        };
        var map = HidppDevice.BuildFeatureMap(replies);
        Assert.NotNull(map);
        Assert.Equal(2, map![0x1001]);
        Assert.Equal(1, map[0x0001]);
    }
}
