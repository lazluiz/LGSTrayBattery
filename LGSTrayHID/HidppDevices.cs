using LGSTrayHID.HidApi;
using System.Collections.Concurrent;
using System.Threading.Channels;

using static LGSTrayHID.HidApi.HidApi;

namespace LGSTrayHID
{
    public class HidppDevices : IDisposable
    {
        public const byte SW_ID = 0x0A;
        private byte PING_PAYLOAD = 0x55;

        private bool _isReading = true;
        private const int READ_TIMEOUT = 100;

        // Several device sessions share one connection; a request waits this long for its turn.
        private const int LOCK_TIMEOUT = 1000;

        private readonly ConcurrentDictionary<ushort, HidppDevice> _deviceCollection = [];
        public IReadOnlyDictionary<ushort, HidppDevice> DeviceCollection => _deviceCollection;

        private readonly DeviceSessions _sessions;

        /// <summary>
        /// Raised when a device that was set up stops being reachable through this connection:
        /// (device identifier, source key).
        /// </summary>
        public event Action<string, string>? SourceLost;

        /// <summary>Names this connection as a source of readings, for the tray to track.</summary>
        public string SourceKey => (Kind == ConnectionKind.Direct ? "wired:" : "recv:") + ContainerId;

        private readonly SemaphoreSlim _semaphore = new(1, 1);
        private readonly Channel<byte[]> _channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(5)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false, // the short and long read threads both write
        });

        private HidDevicePtr _devShort = IntPtr.Zero;
        public HidDevicePtr DevShort
        {
            get => _devShort;
        }

        /// <summary>
        /// Where requests go: the short collection when there is one, else the long one (requests
        /// are then re-framed as long reports).
        /// </summary>
        public HidDevicePtr RequestHandle => (_devShort != IntPtr.Zero) ? _devShort : _devLong;

        /// <summary>What this connection turned out to be; Unknown until classified.</summary>
        public ConnectionKind Kind { get; private set; } = ConnectionKind.Unknown;

        private int _setUpStarted = 0;

        // How long to wait for a short collection after the long one appears, before treating
        // the connection as long-only.
        private static readonly TimeSpan LongOnlyGrace = TimeSpan.FromSeconds(2);

        private HidDevicePtr _devLong = IntPtr.Zero;
        public HidDevicePtr DevLong
        {
            get => _devLong;
        }

        private int _disposeCount = 0;
        public bool Disposed => _disposeCount > 0;

        /// <summary>The physical device (Windows container) these interfaces belong to.</summary>
        public Guid ContainerId { get; }

        public HidppDevices() : this(Guid.Empty) { }

        public HidppDevices(Guid containerId)
        {
            ContainerId = containerId;
            _sessions = new DeviceSessions(RunSessionAsync);
        }

        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (Interlocked.Increment(ref _disposeCount) == 1)
            {
                _isReading = false;

                if (disposing)
                {
                    _sessions.StopAll();
                    foreach (var device in _deviceCollection.Values)
                    {
                        RaiseSourceLost(device);
                    }
                }

                _devShort = IntPtr.Zero;
                _devLong = IntPtr.Zero;
            }
        }

        ~HidppDevices()
        {
            Dispose(disposing: false);
        }

        public async Task SetDevShort(nint devShort)
        {
            if (Volatile.Read(ref _setUpStarted) == 1)
            {
                // Set up already started on the long collection alone; requests and reads are
                // bound to it, so a late short collection is not used.
                HelperLog.Write($"Container {ContainerId}: short interface arrived after long-only setup, closing it");
                HidClose(devShort);
                return;
            }
            if (_devShort != IntPtr.Zero)
            {
                // The same interface reported twice: keep the handle in use.
                HelperLog.Write($"Container {ContainerId}: short interface already open, closing duplicate");
                HidClose(devShort);
                return;
            }
            _devShort = devShort;
            await SetUp();
        }

        public async Task SetDevLong(nint devLong)
        {
            if (_devLong != IntPtr.Zero)
            {
                HelperLog.Write($"Container {ContainerId}: long interface already open, closing duplicate");
                HidClose(devLong);
                return;
            }
            _devLong = devLong;
            if (_devShort == IntPtr.Zero)
            {
                // Some cabled devices expose only the long collection. Give the short one a moment
                // to show up, then set up on the long one alone.
                _ = SafeTask.Run(async () =>
                {
                    await Task.Delay(LongOnlyGrace);
                    if (!Disposed && _devShort == IntPtr.Zero)
                    {
                        HelperLog.Write($"Container {ContainerId}: long collection only");
                        await SetUp();
                    }
                }, $"long-only setup {ContainerId}");
                return;
            }
            await SetUp();
        }

        private async Task ReadThread(HidDevicePtr dev, int bufferSize)
        {
            try
            {
                byte[] buffer = new byte[bufferSize];
                while (_isReading)
                {
                    var ret = dev.Read(buffer, bufferSize, READ_TIMEOUT);
                    if (!_isReading) { break; }

                    if (ret < 0)
                    {
                        HelperLog.Write($"Container {ContainerId}: read failed, interface closed");
                        break;
                    }
                    else if (ret == 0)
                    {
                        continue;
                    }

                    await ProcessMessgage(buffer);
                }
            }
            catch (Exception ex)
            {
                HelperLog.Error($"read container {ContainerId}", ex);
            }
            finally
            {
                HidClose(dev);
            }
        }

        /// <summary>Raised when the receiver reports a device's link going up or down.</summary>
        public event Action<DeviceConnection>? ConnectionChanged;

        /// <summary>Raised for an unsolicited device event: (device index, feature index).</summary>
        public event Action<byte, byte>? DeviceEventReceived;

        private async Task ProcessMessgage(byte[] buffer)
        {
            // The read loop reuses its buffer; anything kept past this call needs its own copy.
            byte[] report = (byte[])buffer.Clone();

            switch (HidppReportRouter.Classify(report))
            {
                case ReportKind.Reply:
                    await _channel.Writer.WriteAsync(report);
                    break;
                case ReportKind.DeviceConnection:
                    if (HidppReportRouter.ParseConnection(report) is { } connection)
                    {
                        ConnectionChanged?.Invoke(connection);
                    }
                    break;
                case ReportKind.DeviceEvent:
                    DeviceEventReceived?.Invoke(report[1], report[2]);
                    break;
            }
        }

        private void OnConnection(DeviceConnection connection)
        {
            if (connection.LinkUp)
            {
                _sessions.LinkUp(connection.DeviceIdx);
            }
            else
            {
                _sessions.LinkDown(connection.DeviceIdx);
                if (_deviceCollection.TryGetValue(connection.DeviceIdx, out var device))
                {
                    RaiseSourceLost(device);
                }
            }
        }

        private void OnDeviceEvent(byte deviceIdx, byte featureIndex)
        {
            if (_deviceCollection.TryGetValue(deviceIdx, out var device) && device.BatteryFeatureIndex == featureIndex)
            {
                _ = SafeTask.Run(device.UpdateBattery, $"battery event {device.DeviceName}");
            }
        }

        private void RaiseSourceLost(HidppDevice device)
        {
            if (string.IsNullOrEmpty(device.Identifier)) { return; }
            HelperLog.Write($"{device.DeviceName} ({device.Identifier}) lost on {SourceKey}");
            SourceLost?.Invoke(device.Identifier, SourceKey);
        }

        /// <summary>
        /// One device's session: set it up, retrying with backoff until it answers, then poll it
        /// until the link goes down (cancellation).
        /// </summary>
        private async Task RunSessionAsync(byte deviceIdx, CancellationToken cancellationToken)
        {
            var device = new HidppDevice(this, deviceIdx);
            _deviceCollection[deviceIdx] = device;

            var backoff = new Backoff(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60));
            await Task.Delay(1000, cancellationToken);
            try
            {
                while (!await device.InitAsync())
                {
                    var delay = backoff.Next();
                    HelperLog.Write($"Device {deviceIdx} on {SourceKey} did not answer setup; retrying in {delay.TotalSeconds:0}s");
                    await Task.Delay(delay, cancellationToken);
                }

                HelperLog.Write($"{device.DeviceName} ({device.Identifier}) ready on {SourceKey}");
                await device.PollAsync(cancellationToken);
            }
            catch (ObjectDisposedException) when (Disposed)
            {
                // The connection went away mid-request; the session simply ends.
            }
        }

        public async Task<byte[]> WriteRead10(HidDevicePtr hidDevicePtr, byte[] buffer, int timeout = 100)
        {
            ObjectDisposedException.ThrowIf(_disposeCount > 0, this);

            bool locked = await _semaphore.WaitAsync(LOCK_TIMEOUT);
            if (!locked)
            {
                return [];
            }

            try
            {
                await hidDevicePtr.WriteAsync(Frame(hidDevicePtr, buffer));

                using CancellationTokenSource cts = new();
                cts.CancelAfter(timeout);

                byte[] ret;
                while (!cts.IsCancellationRequested)
                {
                    try
                    {
                        ret = await _channel.Reader.ReadAsync(cts.Token);

                        if ((ret[2] == 0x8F) || (ret[2] == buffer[2]))
                        {
                            return ret;
                        }
                    }
                    catch (OperationCanceledException) { break; }
                }

                return [];
            }
            finally
            {
                _semaphore.Release();
            }
        }

        public async Task<Hidpp20> WriteRead20(HidDevicePtr hidDevicePtr, Hidpp20 buffer, int timeout = 100, bool ignoreHID10 = true)
        {
            ObjectDisposedException.ThrowIf(_disposeCount > 0, this);

            bool locked = await _semaphore.WaitAsync(LOCK_TIMEOUT);
            if (!locked)
            {
                return (Hidpp20)Array.Empty<byte>();
            }

            try
            {
                await hidDevicePtr.WriteAsync(Frame(hidDevicePtr, (byte[])buffer));

                using CancellationTokenSource cts = new();
                cts.CancelAfter(timeout);

                Hidpp20 ret;
                while (!cts.IsCancellationRequested)
                {
                    try
                    {
                        ret = await _channel.Reader.ReadAsync(cts.Token);

                        if (!ignoreHID10 && (ret.GetFeatureIndex() == 0x8F))
                        {
                            // HID++ 1.0 response or timeout
                            break;
                        }

                        if ((ret.GetFeatureIndex() == buffer.GetFeatureIndex()) && (ret.GetSoftwareId() == SW_ID))
                        {
                            return ret;
                        }
                    }
                    catch (OperationCanceledException) { break; }
                }

                return (Hidpp20) Array.Empty<byte>();
            }
            finally
            {
                _semaphore.Release();
            }
        }

        public async Task<bool> Ping20(byte deviceId, int timeout = 100, bool ignoreHIDPP10 = true)
        {
            ObjectDisposedException.ThrowIf(_disposeCount > 0, this);

            byte pingPayload = ++PING_PAYLOAD;
            Hidpp20 buffer = new byte[7] { 0x10, deviceId, 0x00, 0x10 | SW_ID, 0x00, 0x00, pingPayload };
            Hidpp20 ret = await WriteRead20(RequestHandle, buffer, timeout, ignoreHIDPP10);
            if (ret.Length == 0)
            {
                return false;
            }

            return (ret.GetFeatureIndex() == 0x00) && (ret.GetSoftwareId() == SW_ID) && (ret.GetParam(2) == pingPayload);
        }

        private byte[] Frame(HidDevicePtr target, byte[] request) =>
            (target == _devLong) ? HidppReports.ToLongReport(request) : request;

        private async Task SetUp()
        {
            bool shortAndLong = (_devShort != IntPtr.Zero) && (_devLong != IntPtr.Zero);
            bool longOnly = (_devShort == IntPtr.Zero) && (_devLong != IntPtr.Zero);
            if (!shortAndLong && !longOnly) { return; }
            if (Interlocked.Exchange(ref _setUpStarted, 1) == 1) { return; }

            ConnectionChanged += OnConnection;
            DeviceEventReceived += OnDeviceEvent;

            if (_devShort != IntPtr.Zero) { StartReadThread(_devShort, 7); }
            StartReadThread(_devLong, 20);

            var backoff = new Backoff(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60));
            const int maxAttempts = 5;
            for (int attempt = 1; attempt <= maxAttempts && !Disposed; attempt++)
            {
                // A receiver answers the HID++ 1.0 "paired devices" register; a device on a cable
                // doesn't, but answers a HID++ 2.0 ping at index 0xFF.
                byte[] ret = await WriteRead10(RequestHandle, [0x10, 0xFF, 0x81, 0x02, 0x00, 0x00, 0x00], 1000);
                int? deviceCount = HidppReplies.ParseReceiverDeviceCount(ret);
                bool directPing = deviceCount == null && await Ping20(0xFF, 300, false);

                Kind = ConnectionKindRules.Classify(deviceCount, directPing);
                HelperLog.Write($"Container {ContainerId}: {Kind} (attempt {attempt})");

                switch (Kind)
                {
                    case ConnectionKind.Receiver:
                        await StartReceiverAsync(deviceCount!.Value);
                        return;
                    case ConnectionKind.Direct:
                        _sessions.LinkUp(0xFF);
                        return;
                }

                await Task.Delay(backoff.Next());
            }

            HelperLog.Write($"Container {ContainerId}: not a HID++ receiver or device; leaving it idle");
        }

        private void StartReadThread(HidDevicePtr dev, int bufferSize)
        {
            Thread thread = new(() => ReadThread(dev, bufferSize).GetAwaiter().GetResult())
            {
                Priority = ThreadPriority.BelowNormal,
                IsBackground = true,
            };
            thread.Start();
        }

        private async Task StartReceiverAsync(int numDeviceFound)
        {
            if (numDeviceFound > 0)
            {
                // Force arrival announce
                _ = await WriteRead10(RequestHandle, [0x10, 0xFF, 0x80, 0x02, 0x02, 0x00, 0x00], 1000);
            }

            await Task.Delay(500);

            if (_deviceCollection.IsEmpty)
            {
                // No arrival announcements: find paired devices by pinging each slot
                for (byte i = 1; i <= 6; i++)
                {
                    if (await Ping20(i, 100, false))
                    {
                        _sessions.LinkUp(i);
                    }
                }
            }
        }
    }
}
