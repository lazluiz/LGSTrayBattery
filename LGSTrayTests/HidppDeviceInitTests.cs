using LGSTrayHID;
using LGSTrayHID.HidApi;

namespace LGSTrayTests;

public class HidppDeviceInitTests
{
    /// <summary>A connection that answers every ping and records each request.</summary>
    private sealed class FakeConnection : HidppDevices
    {
        public int Requests;
        public Action<int>? OnRequest;

        public override Task<bool> Ping20(byte deviceId, int timeout = 100)
        {
            OnRequest?.Invoke(++Requests);
            return Task.FromResult(true);
        }

        public override Task<Hidpp20> WriteRead20(HidDevicePtr hidDevicePtr, Hidpp20 buffer, int timeout = 100)
        {
            OnRequest?.Invoke(++Requests);
            return Task.FromResult((Hidpp20)Array.Empty<byte>());
        }
    }

    [Fact]
    public async Task InitAsync_AlreadyCancelled_SendsNothing()
    {
        var connection = new FakeConnection();
        var device = new HidppDevice(connection, 1);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => device.InitAsync(cts.Token));
        Assert.Equal(0, connection.Requests);
    }

    [Fact]
    public async Task InitAsync_CancelledMidway_StopsAtNextRequest()
    {
        var connection = new FakeConnection();
        var device = new HidppDevice(connection, 1);
        using var cts = new CancellationTokenSource();
        connection.OnRequest = n => { if (n == 2) { cts.Cancel(); } };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => device.InitAsync(cts.Token));
        Assert.Equal(2, connection.Requests);
    }
}
