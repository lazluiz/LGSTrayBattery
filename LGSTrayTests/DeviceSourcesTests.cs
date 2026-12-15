using LGSTrayCore;

namespace LGSTrayTests;

public class DeviceSourcesTests
{
    [Fact] public void Sources_NothingSeen_NotAllLost() => Assert.False(new DeviceSources().AllLost);

    [Fact]
    public void Sources_CableBeforeReceiverDown_NotAllLost()
    {
        var s = new DeviceSources();
        s.Seen("recv:A");
        s.Seen("wired:B");
        s.Lost("recv:A");
        Assert.False(s.AllLost);
    }

    [Fact]
    public void Sources_BothLost_AllLost()
    {
        var s = new DeviceSources();
        s.Seen("recv:A");
        s.Seen("wired:B");
        s.Lost("recv:A");
        s.Lost("wired:B");
        Assert.True(s.AllLost);
    }

    [Fact]
    public void Sources_LoseAll_ThenSeen_Recovers()
    {
        var s = new DeviceSources();
        s.Seen("recv:A");
        s.LoseAll();
        Assert.True(s.AllLost);
        s.Seen("recv:A");
        Assert.False(s.AllLost);
    }

    [Fact]
    public void Sources_EmptyKeyIgnored()
    {
        var s = new DeviceSources();
        s.Seen("");
        Assert.False(s.AllLost);
        s.LoseAll();
        Assert.False(s.AllLost);
    }
}
