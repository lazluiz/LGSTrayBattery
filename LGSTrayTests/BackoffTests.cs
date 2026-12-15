using LGSTrayHID;

namespace LGSTrayTests;

public class BackoffTests
{
    [Fact]
    public void Backoff_Sequence()
    {
        var b = new Backoff(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60));
        var seq = Enumerable.Range(0, 7).Select(_ => b.Next().TotalSeconds).ToArray();
        Assert.Equal(new double[] { 2, 4, 8, 16, 32, 60, 60 }, seq);
    }

    [Fact]
    public void Backoff_ResetStartsOver()
    {
        var b = new Backoff(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60));
        b.Next(); b.Next(); b.Next();
        b.Reset();
        Assert.Equal(TimeSpan.FromSeconds(2), b.Next());
    }
}
