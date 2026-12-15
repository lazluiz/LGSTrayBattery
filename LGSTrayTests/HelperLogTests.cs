using LGSTrayHID;

namespace LGSTrayTests;

[CollectionDefinition("HelperLog", DisableParallelization = true)]
public class HelperLogCollection { }

[Collection("HelperLog")]
public class HelperLogTests
{
    [Fact]
    public void HelperLog_RollsAtLimit()
    {
        string path = Path.Combine(Path.GetTempPath(), $"lgstray-log-{Guid.NewGuid():N}.log");
        HelperLog.Init(path, maxBytes: 100);

        for (int i = 0; i < 10; i++) { HelperLog.Write("0123456789012345678"); }

        Assert.True(File.Exists(path + ".1"));
        Assert.True(new FileInfo(path).Length < 100);
    }
}

[Collection("HelperLog")]
public class SafeTaskTests
{
    [Fact]
    public async Task SafeTask_Throwing_DoesNotPropagate_AndLogs()
    {
        string path = Path.Combine(Path.GetTempPath(), $"lgstray-log-{Guid.NewGuid():N}.log");
        HelperLog.Init(path);

        await SafeTask.Run(() => throw new InvalidOperationException("boom-x"), "ctx-setup");

        string log = File.ReadAllText(path);
        Assert.Contains("ctx-setup", log);
        Assert.Contains("boom-x", log);
    }

    [Fact]
    public async Task SafeTask_Completes_WhenWorkSucceeds()
    {
        bool ran = false;
        await SafeTask.Run(() => { ran = true; return Task.CompletedTask; }, "ok");
        Assert.True(ran);
    }
}
