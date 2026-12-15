using LGSTrayHID;

namespace LGSTrayTests;

public class HidppReportRouterTests
{
    [Fact]
    public void LinkUp()
    {
        var c = HidppReportRouter.ParseConnection([0x10, 0x01, 0x41, 0x04, 0x00, 0x8A, 0x40]);
        Assert.Equal(new DeviceConnection(1, true), c);
    }

    [Fact]
    public void LinkDown()
    {
        var c = HidppReportRouter.ParseConnection([0x10, 0x01, 0x41, 0x04, 0x40, 0x8A, 0x40]);
        Assert.Equal(new DeviceConnection(1, false), c);
    }

    [Fact] public void ParseConnection_NotAConnectionReport_IsNull() => Assert.Null(HidppReportRouter.ParseConnection([0x11, 0x01, 0x06, 0x0A, 0x0F, 0xA0, 0x00]));
    [Fact] public void ConnectionReport() => Assert.Equal(ReportKind.DeviceConnection, HidppReportRouter.Classify([0x10, 0x01, 0x41, 0x04, 0x00, 0x8A, 0x40]));
    [Fact] public void OurReply() => Assert.Equal(ReportKind.Reply, HidppReportRouter.Classify([0x11, 0x01, 0x06, 0x0A, 0x0F, 0xA0, 0x00]));
    [Fact] public void BatteryBroadcast() => Assert.Equal(ReportKind.DeviceEvent, HidppReportRouter.Classify([0x11, 0x01, 0x06, 0x00, 0x0F, 0xA0, 0x00]));
    [Fact] public void Truncated() => Assert.Equal(ReportKind.Ignore, HidppReportRouter.Classify([0x10, 0x01]));
    [Fact] public void Hidpp10RegisterReply_IsReply() => Assert.Equal(ReportKind.Reply, HidppReportRouter.Classify([0x10, 0xFF, 0x81, 0x02, 0x00, 0x02, 0x00]));
    [Fact] public void Hidpp10Error_IsReply() => Assert.Equal(ReportKind.Reply, HidppReportRouter.Classify([0x10, 0x01, 0x8F, 0x00, 0x1A, 0x09, 0x00]));
    [Fact] public void Hidpp20Error_IsReply() => Assert.Equal(ReportKind.Reply, HidppReportRouter.Classify([0x11, 0x01, 0xFF, 0x06, 0x0A, 0x05, 0x00]));
    [Fact] public void OtherSoftwaresReply_IsIgnored() => Assert.Equal(ReportKind.Ignore, HidppReportRouter.Classify([0x11, 0x01, 0x06, 0x01, 0x0F, 0xA0, 0x00]));
}
