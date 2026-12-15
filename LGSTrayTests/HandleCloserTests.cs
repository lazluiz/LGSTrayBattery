using LGSTrayHID;

namespace LGSTrayTests;

public class HandleCloserTests
{
    [Fact]
    public async Task Closes_WhenNoReadersAndNoRequest()
    {
        var closer = new HandleCloser(new SemaphoreSlim(1, 1));
        int closed = 0;
        await closer.CloseWhenIdleAsync(() => closed++).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task WaitsForActiveReader()
    {
        var closer = new HandleCloser(new SemaphoreSlim(1, 1));
        int closed = 0;
        closer.ReaderStarted();

        var closing = closer.CloseWhenIdleAsync(() => closed++);
        await Task.Delay(100);
        Assert.Equal(0, closed);

        closer.ReaderEnded();
        await closing.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task WaitsForRequestInFlight()
    {
        var requestLock = new SemaphoreSlim(1, 1);
        var closer = new HandleCloser(requestLock);
        int closed = 0;
        await requestLock.WaitAsync(); // a request is writing

        var closing = closer.CloseWhenIdleAsync(() => closed++);
        await Task.Delay(100);
        Assert.Equal(0, closed);

        requestLock.Release();
        await closing.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task KeepsRequestsOutAfterClosing()
    {
        var requestLock = new SemaphoreSlim(1, 1);
        var closer = new HandleCloser(requestLock);
        await closer.CloseWhenIdleAsync(() => { }).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(await requestLock.WaitAsync(50));
    }

    [Fact]
    public async Task ClosesOnlyOnce()
    {
        var closer = new HandleCloser(new SemaphoreSlim(1, 1));
        int closed = 0;
        var a = closer.CloseWhenIdleAsync(() => closed++);
        var b = closer.CloseWhenIdleAsync(() => closed++);
        await Task.WhenAll(a, b).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, closed);
    }
}
