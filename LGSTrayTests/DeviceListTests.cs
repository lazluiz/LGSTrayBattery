using LGSTrayCore;

namespace LGSTrayTests;

public class DeviceListTests
{
    private sealed class Item(string id) { public string Id = id; public int Updates; }

    [Fact]
    public void Upsert_SameIdTwice_KeepsOneEntryAndUpdatesIt()
    {
        var list = new List<Item>();
        DeviceList.Upsert(list, x => x.Id == "g703", () => new Item("g703"), x => x.Updates++);
        DeviceList.Upsert(list, x => x.Id == "g703", () => new Item("g703"), x => x.Updates++);

        var only = Assert.Single(list);
        Assert.Equal(2, only.Updates);
    }

    [Fact]
    public void Upsert_DifferentIds_AddsBoth()
    {
        var list = new List<Item>();
        DeviceList.Upsert(list, x => x.Id == "a", () => new Item("a"), _ => { });
        DeviceList.Upsert(list, x => x.Id == "b", () => new Item("b"), _ => { });
        Assert.Equal(2, list.Count);
    }
}
