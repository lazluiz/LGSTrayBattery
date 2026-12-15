using LGSTrayHID;

namespace LGSTrayTests;

public class ContainerRegistryTests
{
    private static readonly Guid C1 = Guid.NewGuid();

    [Fact]
    public void Registry_SecondInterface_SameContainer_SameInstance()
    {
        var reg = new ContainerRegistry();
        var a = reg.GetOrAdd(C1, "path-short", () => new HidppDevices());
        var b = reg.GetOrAdd(C1, "path-long", () => new HidppDevices());
        Assert.Same(a, b);
    }

    [Fact]
    public void Registry_RemoveFirstOfTwoPaths_ReturnsNull()
    {
        var reg = new ContainerRegistry();
        reg.GetOrAdd(C1, "path-short", () => new HidppDevices());
        reg.GetOrAdd(C1, "path-long", () => new HidppDevices());
        Assert.Null(reg.RemovePath("path-short"));
    }

    [Fact]
    public void Registry_RemoveLastPath_ReturnsContainer()
    {
        var reg = new ContainerRegistry();
        var a = reg.GetOrAdd(C1, "path-short", () => new HidppDevices());
        reg.GetOrAdd(C1, "path-long", () => new HidppDevices());
        reg.RemovePath("path-short");
        Assert.Same(a, reg.RemovePath("path-long"));
    }

    [Fact]
    public void Registry_RemoveUnknownPath_ReturnsNull() => Assert.Null(new ContainerRegistry().RemovePath("nope"));

    [Fact]
    public void Registry_ReArrivalAfterDispose_CreatesNew()
    {
        var reg = new ContainerRegistry();
        var a = reg.GetOrAdd(C1, "path-short", () => new HidppDevices());
        a.Dispose();
        var b = reg.GetOrAdd(C1, "path-short", () => new HidppDevices());
        Assert.NotSame(a, b);
    }
}
