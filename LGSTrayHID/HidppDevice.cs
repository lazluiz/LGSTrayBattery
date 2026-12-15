using LGSTrayPrimitives;
using LGSTrayPrimitives.MessageStructs;
using LGSTrayHID.Features;
using System.Text;

using static LGSTrayHID.HidppDevices;

#if DEBUG
using Log = System.Console;
#else
using Log = System.Diagnostics.Debug;
#endif

namespace LGSTrayHID
{
    public class HidppDevice
    {
        private readonly SemaphoreSlim _initSemaphore = new(1, 1);
        private Func<HidppDevice, Task<BatteryUpdateReturn?>>? _getBatteryAsync;

        public string DeviceName { get; private set; } = string.Empty;
        public int DeviceType { get; private set; } = 3;
        public string Identifier { get; private set; } = string.Empty;

        private DateTimeOffset lastUpdate = DateTimeOffset.MinValue;

        private readonly HidppDevices _parent;
        public HidppDevices Parent => _parent;

        private readonly byte _deviceIdx;
        public byte DeviceIdx => _deviceIdx;

        private readonly Dictionary<ushort, byte> _featureMap = [];
        public Dictionary<ushort, byte> FeatureMap => _featureMap;

        public HidppDevice(HidppDevices parent, byte deviceIdx)
        {
            _parent = parent;
            _deviceIdx = deviceIdx;
        }

        /// <summary>
        /// Builds the feature id → index map from the IFeatureSet enumeration replies, where
        /// <c>replies[i]</c> answers index <c>i</c>. Null if any reply is missing or truncated,
        /// so a partial enumeration never becomes the device's map.
        /// </summary>
        internal static Dictionary<ushort, byte>? BuildFeatureMap(IReadOnlyList<Hidpp20> replies)
        {
            Dictionary<ushort, byte> map = [];
            for (int i = 0; i < replies.Count; i++)
            {
                if (!HidppReplies.TryParseFeatureId(replies[i], out ushort featureId)) { return null; }
                map[featureId] = (byte)i;
            }
            return map;
        }

        /// <summary>
        /// Discovers the device's features and identity. Returns false when the device didn't
        /// answer completely, leaving the caller to retry; true once the device is set up
        /// (including devices that are ignored, such as disabled or nameless ones).
        /// </summary>
        public async Task<bool> InitAsync(CancellationToken cancellationToken = default)
        {
            await _initSemaphore.WaitAsync(cancellationToken);
            try
            {
                Hidpp20 ret;

                // Sync Ping
                int successCount = 0;
                int successThresh = 3;
                for (int i = 0; i < 10; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var ping = await _parent.Ping20(_deviceIdx, 100);
                    if (ping)
                    {
                        successCount++;
                    }
                    else
                    {
                        successCount = 0;
                    }

                    if (successCount >= successThresh) { break; }
                }

                if (successCount < successThresh) { return false; }

                // Find 0x0001 IFeatureSet
                ret = await RequestAsync(new byte[7] { 0x10, _deviceIdx, 0x00, 0x00 | SW_ID, 0x00, 0x01, 0x00 }, cancellationToken);
                if (!HidppReplies.TryParseFeatureIndex(ret, out byte featureSetIdx)) { return false; }

                // Get Feature Count
                ret = await RequestAsync(new byte[7] { 0x10, _deviceIdx, featureSetIdx, 0x00 | SW_ID, 0x00, 0x00, 0x00 }, cancellationToken);
                if (!ret.HasParams(1)) { return false; }
                int featureCount = ret.GetParam(0);

                // Enumerate Features
                List<Hidpp20> replies = [];
                for (byte i = 0; i <= featureCount; i++)
                {
                    replies.Add(await RequestAsync(new byte[7] { 0x10, _deviceIdx, featureSetIdx, 0x10 | SW_ID, i, 0x00, 0x00 }, cancellationToken));
                }

                var map = BuildFeatureMap(replies);
                if (map == null) { return false; }

                _featureMap.Clear();
                foreach (var (id, idx) in map) { _featureMap[id] = idx; }
                _featureMap[0x0001] = featureSetIdx;

                return await InitPopulateAsync(cancellationToken);
            }
            finally
            {
                _initSemaphore.Release();
            }
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0018:Inline variable declaration")]
        /// <summary>
        /// Sends a setup request unless the session was cancelled: a replaced session must stop
        /// talking, not finish its setup alongside the new one.
        /// </summary>
        private async Task<Hidpp20> RequestAsync(byte[] request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await _parent.WriteRead20(_parent.RequestHandle, request);
        }

        private async Task<bool> InitPopulateAsync(CancellationToken cancellationToken)
        {
            Hidpp20 ret;
            byte featureId;

            // Device name
            if (_featureMap.TryGetValue(0x0005, out featureId))
            {
                ret = await RequestAsync(new byte[7] { 0x10, _deviceIdx, featureId, 0x00 | SW_ID, 0x00, 0x00, 0x00 }, cancellationToken);
                if (!ret.HasParams(1)) { return false; }
                int nameLength = ret.GetParam(0);

                string name = "";

                while (name.Length < nameLength)
                {
                    ret = await RequestAsync(new byte[7] { 0x10, _deviceIdx, featureId, 0x10 | SW_ID, (byte)name.Length, 0x00, 0x00 }, cancellationToken);
                    if (!ret.HasParams(1)) { return false; }
                    name += Encoding.UTF8.GetString(ret.GetParams());
                }

                DeviceName = name.TrimEnd('\0');

                foreach (var tag in GlobalSettings.settings.DisabledDevices)
                {
                    if (DeviceName.Contains(tag))
                    {
                        Log.WriteLine($"{DeviceName} is marked as disabled");
                        return true;
                    }
                };

                ret = await RequestAsync(new byte[7] { 0x10, _deviceIdx, featureId, 0x20 | SW_ID, 0x00, 0x00, 0x00 }, cancellationToken);
                if (!ret.HasParams(1)) { return false; }
                DeviceType = ret.GetParam(0);
            }
            else
            {
                // Device does not have a name/Hidpp error ignore it
                return true;
            }

            if (_featureMap.TryGetValue(0x0003, out featureId))
            {
                ret = await RequestAsync(new byte[7] { 0x10, _deviceIdx, featureId, 0x00 | SW_ID, 0x00, 0x00, 0x00 }, cancellationToken);
                if (!ret.HasParams(15)) { return false; }

                string unitId = BitConverter.ToString(ret.GetParams().ToArray(), 1, 4).Replace("-", string.Empty);
                string modelId = BitConverter.ToString(ret.GetParams().ToArray(), 7, 5).Replace("-", string.Empty);

                bool serialNumberSupported = (ret.GetParam(14) & 0x1) == 0x1;
                string? serialNumber = null;
                if (serialNumberSupported)
                {
                    ret = await RequestAsync(new byte[7] { 0x10, _deviceIdx, featureId, 0x20 | SW_ID, 0x00, 0x00, 0x00 }, cancellationToken);
                    if (!ret.HasParams(11)) { return false; }
                    serialNumber = BitConverter.ToString(ret.GetParams().ToArray(), 0, 11).Replace("-", string.Empty);
                }

                Identifier = serialNumber ?? $"{unitId}-{modelId}";
            }
            else
            {
                // Device does not have a serial identifier the device name as a hash identifier
                Identifier = $"{DeviceName.GetHashCode():X04}";
            }

#if DEBUG
            Log.WriteLine("---");
            Log.WriteLine(DeviceName + " Ready");
            Log.WriteLine(Identifier);
            foreach ((ushort featureIdItr, string featureDesc) in new (ushort, string)[]
            {
                (0x1000, "Battery Unified Level"),
                (0x1001, "Battery Voltage"),
                (0x1004, "Unified Battery"),
            })
            {
                if (_featureMap.ContainsKey(featureIdItr))
                {
                    Log.WriteLine($"0x{featureIdItr:X} - {featureDesc} Found");
                }
            }
            Log.WriteLine("---");
#endif

            _getBatteryAsync = FeatureMap switch
            {
                { } when FeatureMap.ContainsKey(0x1000) => Battery1000.GetBatteryAsync,
                { } when FeatureMap.ContainsKey(0x1001) => Battery1001.GetBatteryAsync,
                { } when FeatureMap.ContainsKey(0x1004) => Battery1004.GetBatteryAsync,
                _ => null
            };

            // A session replaced or ended during setup must not announce the device.
            cancellationToken.ThrowIfCancellationRequested();
            HidppManagerContext.Instance.SignalDeviceEvent(
                IPCMessageType.INIT,
                new InitMessage(Identifier, DeviceName, _getBatteryAsync != null, (DeviceType)DeviceType)
            );

            return true;
        }

        /// <summary>The index of the battery feature this device is read through, if any.</summary>
        public byte? BatteryFeatureIndex => _getBatteryAsync switch
        {
            null => null,
            _ when _featureMap.TryGetValue(0x1000, out var i) => i,
            _ when _featureMap.TryGetValue(0x1001, out var i) => i,
            _ when _featureMap.TryGetValue(0x1004, out var i) => i,
            _ => null,
        };

        /// <summary>
        /// Reads the battery until cancelled: every <c>pollPeriod</c> after a good read, every
        /// <c>retryTime</c> after a failed one.
        /// </summary>
        public async Task PollAsync(CancellationToken cancellationToken)
        {
            if (_getBatteryAsync == null) { return; }

            await Task.Delay(1000, cancellationToken);
            while (!cancellationToken.IsCancellationRequested)
            {
                bool ok = await UpdateBattery();
#if DEBUG
                int delaySeconds = ok ? 1 : GlobalSettings.settings.RetryTime;
#else
                int delaySeconds = ok ? GlobalSettings.settings.PollPeriod : GlobalSettings.settings.RetryTime;
#endif
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), cancellationToken);
            }
        }

        /// <summary>
        /// Reads the battery once and publishes the reading. Every good read is published, changed
        /// or not, so the tray's "last seen" stays true. Returns whether the read succeeded.
        /// </summary>
        public async Task<bool> UpdateBattery()
        {
            if (Parent.Disposed) { return false; }
            if (_getBatteryAsync == null) { return false; }

            var ret = await _getBatteryAsync.Invoke(this);
            if (ret == null) { return false; }

            var batStatus = ret.Value;
            lastUpdate = DateTimeOffset.Now;

            HidppManagerContext.Instance.SignalDeviceEvent(
                IPCMessageType.UPDATE,
                new UpdateMessage(Identifier, batStatus.batteryPercentage, batStatus.status, batStatus.batteryMVolt, lastUpdate, sourceKey: Parent.SourceKey)
            );
            return true;
        }
    }
}
