using static LGSTrayHID.HidApi.HidApi;
using static LGSTrayHID.HidApi.HidApiWinApi;
using static LGSTrayHID.HidApi.HidApiHotPlug;
using LGSTrayHID.HidApi;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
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
        /// <remarks>
        /// <paramref name="ArctisProductId"/> is non-zero for a SteelSeries Arctis status interface,
        /// which is read by <see cref="ArctisDevice"/> rather than as HID++.
        /// </remarks>
        private readonly record struct PendingInterface(string Path, HidppMessageType MessageType, ushort ArctisProductId = 0, string? Serial = null);

        private readonly ContainerRegistry _registry = new();
        private readonly BlockingCollection<PendingInterface> _deviceQueue = [];

        /// <summary>Arctis headsets by interface path.</summary>
        private readonly ConcurrentDictionary<string, ArctisDevice> _arctis = [];

        // Keep the delegates alive for as long as hidapi may call them.
        private unsafe HidApiHotPlugEventCallbackFn? _arrivedCallback;
        private unsafe HidApiHotPlugEventCallbackFn? _leftCallback;
        private unsafe HidApiHotPlugEventCallbackFn? _arctisArrivedCallback;
        private unsafe HidApiHotPlugEventCallbackFn? _arctisLeftCallback;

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

        private unsafe int EnqueueArctis(HidHotPlugCallbackHandle _, HidDeviceInfo* device, HidApiHotPlugEvent hidApiHotPlugEvent, nint __)
        {
            try
            {
                if (hidApiHotPlugEvent == HidApiHotPlugEvent.HID_API_HOTPLUG_EVENT_DEVICE_ARRIVED
                    && ArctisModels.IsStatusInterface((*device).ProductId, (*device).InterfaceNumber, (*device).UsagePage))
                {
                    string? serial = Marshal.PtrToStringUni((nint)(*device).SerialNumber);
                    _deviceQueue.Add(new((*device).GetPath(), HidppMessageType.NONE, (*device).ProductId, serial));
                }
            }
            catch (Exception ex)
            {
                HelperLog.Error("arctis arrived", ex);
            }

            return 0;
        }

        private void InitArctis(PendingInterface pending)
        {
            string name = ArctisModels.Name(pending.ArctisProductId)!;
            HidDevicePtr dev = HidOpenPath(pending.Path);
            if (dev == IntPtr.Zero)
            {
                HelperLog.Write($"Could not open {name} at {pending.Path}");
                return;
            }

            _ = HidWinApiGetContainerId(dev, out Guid containerId);
            var device = new ArctisDevice(
                new HidArctisTransport(dev),
                ArctisDevice.MakeIdentifier(pending.Serial, containerId),
                name,
                "steelseries:" + containerId,
                SignalDeviceEvent,
                GlobalSettings.settings.DisabledDevices);
            HelperLog.Write($"{name} {pending.Path} container {containerId} id {device.Identifier}");

            if (device.Disabled)
            {
                HelperLog.Write($"{name} is marked as disabled");
                device.Dispose();
                return;
            }

            if (_arctis.TryRemove(pending.Path, out var previous)) { previous.Dispose(); }
            _arctis[pending.Path] = device;
            _ = SafeTask.Run(() => device.PollAsync(CancellationToken.None), $"poll {name}");
        }

        private unsafe int ArctisLeft(HidHotPlugCallbackHandle _, HidDeviceInfo* deviceInfo, HidApiHotPlugEvent hidApiHotPlugEvent, nint __)
        {
            try
            {
                if (_arctis.TryRemove((*deviceInfo).GetPath(), out var device))
                {
                    HelperLog.Write($"Arctis {device.Identifier} left");
                    device.Dispose();
                    SignalDeviceEvent(IPCMessageType.SOURCE_LOST, new SourceLostMessage(device.Identifier, device.SourceKey, DateTimeOffset.Now));
                }
            }
            catch (Exception ex)
            {
                HelperLog.Error("arctis left", ex);
            }

            return 0;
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
                        if (pending.ArctisProductId != 0)
                        {
                            InitArctis(pending);
                        }
                        else
                        {
                            await InitDevice(pending);
                        }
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

                _arctisArrivedCallback = EnqueueArctis;
                _arctisLeftCallback = ArctisLeft;
                HidHotplugRegisterCallback(ArctisModels.VendorId, 0x00, HidApiHotPlugEvent.HID_API_HOTPLUG_EVENT_DEVICE_ARRIVED, HidApiHotPlugFlag.HID_API_HOTPLUG_ENUMERATE, _arctisArrivedCallback, IntPtr.Zero, (int*)IntPtr.Zero);
                HidHotplugRegisterCallback(ArctisModels.VendorId, 0x00, HidApiHotPlugEvent.HID_API_HOTPLUG_EVENT_DEVICE_LEFT, HidApiHotPlugFlag.NONE, _arctisLeftCallback, IntPtr.Zero, (int*)IntPtr.Zero);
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

            await Task.WhenAll(_arctis.Values.Select(device => Task.Run(device.PollOnce)));
        }
    }
}
