using System.Collections.Concurrent;
using LGSTrayHID;

namespace LGSTrayTests;

public class DeviceSessionsTests
{
    /// <summary>A session that runs until cancelled and records how each one ended.</summary>
    private sealed class FakeSessions
    {
        public readonly ConcurrentQueue<(byte idx, int run)> Started = new();
        public readonly ConcurrentQueue<(byte idx, int run)> Cancelled = new();
        private int _runs;

        public async Task Run(byte idx, CancellationToken ct)
        {
            int run = Interlocked.Increment(ref _runs);
            Started.Enqueue((idx, run));
            try { await Task.Delay(Timeout.Infinite, ct); }
            finally { Cancelled.Enqueue((idx, run)); }
        }
    }

    private static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) { await Task.Delay(10); }
        Assert.True(condition());
    }

    [Fact]
    public async Task LinkUpTwice_CancelsFirstSession()
    {
        var fake = new FakeSessions();
        var sessions = new DeviceSessions(fake.Run);

        sessions.LinkUp(1);
        await Until(() => fake.Started.Count == 1);
        sessions.LinkUp(1);

        await Until(() => fake.Started.Count == 2 && fake.Cancelled.Count == 1);
        Assert.Equal(1, fake.Cancelled.Single().run);
        await Until(() => sessions.ActiveCount == 1);
    }

    [Fact]
    public async Task LinkDown_StopsOnlyThatDevice()
    {
        var fake = new FakeSessions();
        var sessions = new DeviceSessions(fake.Run);

        sessions.LinkUp(1);
        sessions.LinkUp(2);
        await Until(() => fake.Started.Count == 2);
        sessions.LinkDown(1);

        await Until(() => fake.Cancelled.Count == 1);
        Assert.Equal(1, fake.Cancelled.Single().idx);
        await Until(() => sessions.ActiveCount == 1);
    }

    [Fact]
    public async Task RapidUpDownUp_LeavesOneSession()
    {
        var fake = new FakeSessions();
        var sessions = new DeviceSessions(fake.Run);

        sessions.LinkUp(1);
        sessions.LinkDown(1);
        sessions.LinkUp(1);

        await Until(() => sessions.ActiveCount == 1);
        await Task.Delay(100);
        Assert.Equal(1, sessions.ActiveCount);
        Assert.Equal(fake.Started.Count - 1, fake.Cancelled.Count);
    }

    [Fact]
    public async Task StopAll_CancelsEverySession()
    {
        var fake = new FakeSessions();
        var sessions = new DeviceSessions(fake.Run);

        sessions.LinkUp(1);
        sessions.LinkUp(2);
        await Until(() => fake.Started.Count == 2);
        sessions.StopAll();

        await Until(() => sessions.ActiveCount == 0 && fake.Cancelled.Count == 2);
    }

    [Fact]
    public async Task SessionThatThrows_DoesNotCountAsActive()
    {
        var sessions = new DeviceSessions((_, _) => throw new InvalidOperationException("setup failed"));
        sessions.LinkUp(3);
        await Until(() => sessions.ActiveCount == 0);
    }
}
