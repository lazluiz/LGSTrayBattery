using LGSTrayHID;

namespace LGSTrayTests;

public class ReplyMatchTests
{
    // IRoot getFeature(0x0001) to device 1: feature 0x00, function 0, software id 0x0A
    private static readonly byte[] GetFeature = [0x10, 0x01, 0x00, 0x0A, 0x00, 0x01, 0x00];

    [Fact] public void Hidpp20_SameDeviceFeatureFunction_IsReply() =>
        Assert.Equal(ReplyMatch.Reply, HidppReplies.Match20(GetFeature, [0x11, 0x01, 0x00, 0x0A, 0x05, 0x00, 0x00]));

    [Fact] public void Hidpp20_LatePingReply_IsNotAReplyToGetFeature() => // ping = function 1
        Assert.Equal(ReplyMatch.None, HidppReplies.Match20(GetFeature, [0x10, 0x01, 0x00, 0x1A, 0x04, 0x05, 0x56]));

    [Fact] public void Hidpp20_OtherDevicesReply_IsNotOurs() =>
        Assert.Equal(ReplyMatch.None, HidppReplies.Match20(GetFeature, [0x11, 0x02, 0x00, 0x0A, 0x05, 0x00, 0x00]));

    [Fact] public void Hidpp20_ErrorForOurRequest_IsError() =>
        Assert.Equal(ReplyMatch.Error, HidppReplies.Match20(GetFeature, [0x11, 0x01, 0xFF, 0x00, 0x0A, 0x05, 0x00]));

    [Fact] public void Hidpp20_Hidpp10ErrorForOurRequest_IsError() =>
        Assert.Equal(ReplyMatch.Error, HidppReplies.Match20(GetFeature, [0x10, 0x01, 0x8F, 0x00, 0x0A, 0x09, 0x00]));

    [Fact] public void Hidpp20_Hidpp10ErrorFromOtherDevice_IsNotOurs() =>
        Assert.Equal(ReplyMatch.None, HidppReplies.Match20(GetFeature, [0x10, 0x03, 0x8F, 0x00, 0x0A, 0x09, 0x00]));

    [Fact] public void Hidpp20_Empty_IsNone() => Assert.Equal(ReplyMatch.None, HidppReplies.Match20(GetFeature, []));

    // Receiver: get register 0x02 (paired device count)
    private static readonly byte[] GetCount = [0x10, 0xFF, 0x81, 0x02, 0x00, 0x00, 0x00];

    [Fact] public void Hidpp10_RegisterReply_IsReply() =>
        Assert.Equal(ReplyMatch.Reply, HidppReplies.Match10(GetCount, [0x10, 0xFF, 0x81, 0x02, 0x00, 0x01, 0x00]));

    [Fact] public void Hidpp10_OtherRegister_IsNone() =>
        Assert.Equal(ReplyMatch.None, HidppReplies.Match10(GetCount, [0x10, 0xFF, 0x81, 0xB5, 0x00, 0x01, 0x00]));

    [Fact] public void Hidpp10_ErrorForOurRegister_IsError() =>
        Assert.Equal(ReplyMatch.Error, HidppReplies.Match10(GetCount, [0x10, 0xFF, 0x8F, 0x81, 0x02, 0x02, 0x00]));

    [Fact] public void Hidpp10_ErrorFromDevice1_IsNotOurs() =>
        Assert.Equal(ReplyMatch.None, HidppReplies.Match10(GetCount, [0x10, 0x01, 0x8F, 0x81, 0x02, 0x02, 0x00]));

    [Fact]
    public void PingPayloads_AreUniqueAcrossThreads()
    {
        var payloads = new System.Collections.Concurrent.ConcurrentBag<byte>();
        Parallel.For(0, 200, _ => payloads.Add(PingPayload.Next()));
        Assert.Equal(200, payloads.Count);
        Assert.True(payloads.Distinct().Count() >= 199); // wraps only after 256
    }
}
