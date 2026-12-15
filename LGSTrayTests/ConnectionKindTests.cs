using LGSTrayHID;

namespace LGSTrayTests;

public class ConnectionKindTests
{
    [Fact] public void ReceiverAnswered_IsReceiver() => Assert.Equal(ConnectionKind.Receiver, ConnectionKindRules.Classify(1, pingAt0xFFAnswered: false));
    [Fact] public void ReceiverWithNoDevices_IsReceiver() => Assert.Equal(ConnectionKind.Receiver, ConnectionKindRules.Classify(0, pingAt0xFFAnswered: true));
    [Fact] public void NoReceiverButPing_IsDirect() => Assert.Equal(ConnectionKind.Direct, ConnectionKindRules.Classify(null, pingAt0xFFAnswered: true));
    [Fact] public void Neither_IsUnknown() => Assert.Equal(ConnectionKind.Unknown, ConnectionKindRules.Classify(null, pingAt0xFFAnswered: false));

    [Fact]
    public void ToLongReport_ConvertsShortRequest()
    {
        byte[] shortReport = [0x10, 0xFF, 0x00, 0x1A, 0x00, 0x00, 0x56];
        byte[] longReport = HidppReports.ToLongReport(shortReport);

        Assert.Equal(20, longReport.Length);
        Assert.Equal(0x11, longReport[0]);
        Assert.Equal(shortReport[1..], longReport[1..7]);
        Assert.All(longReport[7..], b => Assert.Equal(0, b));
    }

    [Fact]
    public void ToLongReport_LeavesLongReportAlone()
    {
        byte[] longReport = new byte[20];
        longReport[0] = 0x11;
        Assert.Same(longReport, HidppReports.ToLongReport(longReport));
    }
}
