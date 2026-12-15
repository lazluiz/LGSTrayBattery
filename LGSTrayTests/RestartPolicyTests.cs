using LGSTrayCore.Managers;

namespace LGSTrayTests;

public class RestartPolicyTests
{
    [Fact]
    public void Restart_Backoff()
    {
        var policy = new RestartPolicy();
        var delays = Enumerable.Range(0, 8).Select(_ => policy.NextDelay(TimeSpan.FromSeconds(1)).TotalSeconds).ToArray();
        Assert.Equal(new double[] { 1, 2, 4, 8, 16, 32, 60, 60 }, delays);
    }

    [Fact]
    public void Restart_ResetsAfterLongRun()
    {
        var policy = new RestartPolicy();
        for (int i = 0; i < 5; i++) { policy.NextDelay(TimeSpan.FromSeconds(1)); }
        Assert.Equal(TimeSpan.FromSeconds(1), policy.NextDelay(TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public void Restart_NeverGivesUp()
    {
        var policy = new RestartPolicy();
        for (int i = 0; i < 100; i++) { Assert.True(policy.NextDelay(TimeSpan.Zero) <= TimeSpan.FromSeconds(60)); }
    }
}
