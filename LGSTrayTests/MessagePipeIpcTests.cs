using LGSTrayPrimitives;
using LGSTrayPrimitives.IPC;
using LGSTrayPrimitives.MessageStructs;
using MessagePipe;
using Microsoft.Extensions.DependencyInjection;

namespace LGSTrayTests;

public class MessagePipeIpcTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task HelperMessages_ReachTheTrayOverTheNamedPipe()
    {
        // A pipe name of its own, so the test never meets a running tray.
        var pipeName = $"LGSTrayTest-{Guid.NewGuid():N}";

        var tray = new ServiceCollection();
        tray.AddLGSMessagePipe(hostAsServer: true, pipeName: pipeName);
        await using var trayProvider = tray.BuildServiceProvider();

        var helper = new ServiceCollection();
        helper.AddLGSMessagePipe(pipeName: pipeName);
        await using var helperProvider = helper.BuildServiceProvider();

        var subscriber = trayProvider.GetRequiredService<IDistributedSubscriber<IPCMessageType, IPCMessage>>();
        var publisher = helperProvider.GetRequiredService<IDistributedPublisher<IPCMessageType, IPCMessage>>();

        var init = new TaskCompletionSource<IPCMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var update = new TaskCompletionSource<IPCMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lost = new TaskCompletionSource<IPCMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var s1 = await subscriber.SubscribeAsync(IPCMessageType.INIT, m => init.TrySetResult(m));
        await using var s2 = await subscriber.SubscribeAsync(IPCMessageType.UPDATE, m => update.TrySetResult(m));
        await using var s3 = await subscriber.SubscribeAsync(IPCMessageType.SOURCE_LOST, m => lost.TrySetResult(m));

        var time = new DateTimeOffset(2026, 12, 15, 16, 0, 0, TimeSpan.Zero);
        await publisher.PublishAsync(IPCMessageType.INIT, new InitMessage("dev-1", "G703 LIGHTSPEED", true, DeviceType.Mouse));
        await publisher.PublishAsync(IPCMessageType.UPDATE, new UpdateMessage("dev-1", 62, PowerSupplyStatus.POWER_SUPPLY_STATUS_DISCHARGING, 3900, time, sourceKey: "recv:abc"));
        await publisher.PublishAsync(IPCMessageType.SOURCE_LOST, new SourceLostMessage(SourceLostMessage.AllDevices, "", time));

        var gotInit = Assert.IsType<InitMessage>(await init.Task.WaitAsync(Timeout));
        Assert.Equal("G703 LIGHTSPEED", gotInit.deviceName);
        var gotUpdate = Assert.IsType<UpdateMessage>(await update.Task.WaitAsync(Timeout));
        Assert.Equal(62, gotUpdate.batteryPercentage);
        Assert.Equal("recv:abc", gotUpdate.sourceKey);
        var gotLost = Assert.IsType<SourceLostMessage>(await lost.Task.WaitAsync(Timeout));
        Assert.Equal(SourceLostMessage.AllDevices, gotLost.deviceId);
    }
}
