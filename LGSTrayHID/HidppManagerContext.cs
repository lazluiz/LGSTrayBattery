using static LGSTrayHID.HidApi.HidApi;
using static LGSTrayHID.HidApi.HidApiWinApi;
using static LGSTrayHID.HidApi.HidApiHotPlug;
using LGSTrayHID.HidApi;
using System.Collections.Concurrent;
using LGSTrayPrimitives.MessageStructs;

namespace LGSTrayHID
{
    public sealed class HidppManagerContext
    {
        public static readonly HidppManagerContext _instance = new();
        public static HidppManagerContext Instance => _instance;

        /// <summary>
        /// A HID interface reported by hotplug. The path is copied out inside the callback: the
        /// <see cref="HidDeviceInfo"/> hidapi passes belongs to hidapi, and nothing guarantees it
        /// outlives the callback.
        /// </summary>
        private readonly record struct PendingInterface(string Path, HidppMessageType MessageType);

        private readonly ContainerRegistry _registry = new();
        private readonly BlockingCollection<PendingInterface> _deviceQueue = [];

        // Keep the delegates alive for as long as hidapi may call them.
        private unsafe HidApiHotPlugEventCallbackFn? _arrivedCallback;
        private unsafe HidApiHotPlugEventCallbackFn? _leftCallback;

        public delegate void HidppDeviceEventHandler(IPCMessageType messageType, IPCMessage message);

        public event HidppDeviceEventHandler? HidppDeviceEvent;

        private HidppManagerContext()
        {

        }

        static HidppManagerContext()
        {
            _ = HidInit();
        }

        public void SignalDeviceEvent(IPCMessageType messageType, IPCMessage message)
        {
            try
            {
                HidppDeviceEvent?.Invoke(messageType, message);
            }
            catch (Exception ex)
            {
                HelperLog.Error($"publish {messageType}", ex);
            }
        }

        private unsafe int EnqueueDevice(HidHotPlugCallbackHandle _, HidDeviceInfo* device, HidApiHotPlugEvent hidApiHotPlugEvent, nint __)
        {
            try
            {
                if (hidApiHotPlugEvent == HidApiHotPlugEvent.HID_API_HOTPLUG_EVENT_DEVICE_ARRIVED)
                {
                    var messageType = (*device).GetHidppMessageType();
                    if (messageType is HidppMessageType.SHORT or HidppMessageType.LONG)
                    {
                        _deviceQueue.Add(new((*device).GetPath(), messageType));
                    }
                }
            }
            catch (Exception ex)
            {
                HelperLog.Error("hotplug arrived", ex);
            }

            return 0;
        }

        private async Task InitDevice(PendingInterface pending)
        {
            HidDevicePtr dev = HidOpenPath(pending.Path);
            if (dev == IntPtr.Zero)
            {
                HelperLog.Write($"Could not open {pending.Path}");
                return;
            }

            _ = HidWinApiGetContainerId(dev, out Guid containerId);
            HelperLog.Write($"Interface {pending.MessageType} {pending.Path} container {containerId}");

            var devices = _registry.GetOrAdd(containerId, pending.Path, () =>
            {
                var created = new HidppDevices(containerId);
                created.SourceLost += (identifier, sourceKey) => SignalDeviceEvent(
                    IPCMessageType.SOURCE_LOST,
                    new SourceLostMessage(identifier, sourceKey, DateTimeOffset.Now));
                return created;
            });

            switch (pending.MessageType)
            {
                case HidppMessageType.SHORT:
                    await devices.SetDevShort(dev);
                    break;
                case HidppMessageType.LONG:
                    await devices.SetDevLong(dev);
                    break;
            }
        }

        private unsafe int DeviceLeft(HidHotPlugCallbackHandle callbackHandle, HidDeviceInfo* deviceInfo, HidApiHotPlugEvent hidApiHotPlugEvent, nint userData)
        {
            try
            {
                string devPath = (*deviceInfo).GetPath();
                var devices = _registry.RemovePath(devPath);
                if (devices != null)
                {
                    HelperLog.Write($"Container {devices.ContainerId} left");
                    devices.Dispose();
                }
            }
            catch (Exception ex)
            {
                HelperLog.Error("hotplug left", ex);
            }

            return 0;
        }

        public void Start(CancellationToken cancellationToken)
        {
            _ = SafeTask.Run(async () =>
            {
                foreach (var pending in _deviceQueue.GetConsumingEnumerable(cancellationToken))
                {
                    try
                    {
                        await InitDevice(pending);
                    }
                    catch (Exception ex)
                    {
                        HelperLog.Error($"init {pending.Path}", ex);
                    }
                }
            }, "device queue");

            unsafe
            {
                _arrivedCallback = EnqueueDevice;
                _leftCallback = DeviceLeft;
                HidHotplugRegisterCallback(0x046D, 0x00, HidApiHotPlugEvent.HID_API_HOTPLUG_EVENT_DEVICE_ARRIVED, HidApiHotPlugFlag.HID_API_HOTPLUG_ENUMERATE, _arrivedCallback, IntPtr.Zero, (int*)IntPtr.Zero);
                HidHotplugRegisterCallback(0x046D, 0x00, HidApiHotPlugEvent.HID_API_HOTPLUG_EVENT_DEVICE_LEFT, HidApiHotPlugFlag.NONE, _leftCallback, IntPtr.Zero, (int*)IntPtr.Zero);
            }
        }

        public async Task ForceBatteryUpdates()
        {
            foreach (var hidppDevice in _registry.All())
            {
                var tasks = hidppDevice.DeviceCollection
                    .Select(x => x.Value)
                    .Select(x => x.UpdateBattery());

                await Task.WhenAll(tasks);
            }
        }
    }
}
