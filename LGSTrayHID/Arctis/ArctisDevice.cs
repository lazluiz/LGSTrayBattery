using LGSTrayPrimitives;
using LGSTrayPrimitives.MessageStructs;

using static LGSTrayHID.HidApi.HidApi;

namespace LGSTrayHID
{
    /// <summary>Writes a report to, and reads one from, the dongle's status interface.</summary>
    public interface IArctisTransport : IDisposable
    {
        bool Write(byte[] report);

        /// <summary>The next input report, or null on timeout or error.</summary>
        byte[]? Read(int timeoutMs);
    }

    internal sealed class HidArctisTransport(nint handle) : IArctisTransport
    {
        private const int ReportSize = 64;
        private nint _handle = handle;

        public bool Write(byte[] report) => _handle != IntPtr.Zero && HidWrite(_handle, report, (nuint)report.Length) > 0;

        public byte[]? Read(int timeoutMs)
        {
            if (_handle == IntPtr.Zero) { return null; }
            var buffer = new byte[ReportSize];
            int read = HidReadTimeOut(_handle, buffer, (nuint)buffer.Length, timeoutMs);
            return read > 0 ? buffer[..read] : null;
        }

        public void Dispose()
        {
            var handle = Interlocked.Exchange(ref _handle, IntPtr.Zero);
            if (handle != IntPtr.Zero) { HidClose(handle); }
        }
    }

    /// <summary>
    /// A SteelSeries Arctis headset behind its dongle. Polls the status query and posts what the
    /// tray needs: the device once it is first seen on, a reading every poll while it is on, and
    /// a lost source when it goes off. SteelSeries GG may poll the same interface, so replies that
    /// are not ours are skipped.
    /// </summary>
    public sealed class ArctisDevice : IDisposable
    {
        public static readonly TimeSpan PollPeriod = TimeSpan.FromSeconds(60);

        private const int ReadTimeoutMs = 1000;
        private const int MaxReportsPerQuery = 5;

        // Windows hands every open handle each input report, so replies to GG's queries pile up
        // in ours between polls; the buffer holds 32 by default. Drop them before asking.
        private const int MaxStaleReports = 64;

        private readonly IArctisTransport _transport;
        private readonly string _name;
        private readonly Action<IPCMessageType, IPCMessage> _publish;
        private readonly object _lock = new();
        private readonly CancellationTokenSource _cts = new();

        private bool _announced;
        private bool _online;
        private bool _disposed;

        public string Identifier { get; }
        public string SourceKey { get; }
        public bool Disabled { get; }

        public ArctisDevice(IArctisTransport transport, string identifier, string name, string sourceKey,
            Action<IPCMessageType, IPCMessage> publish, IEnumerable<string> disabledTags)
        {
            _transport = transport;
            Identifier = identifier;
            _name = name;
            SourceKey = sourceKey;
            _publish = publish;
            Disabled = disabledTags.Any(tag => !string.IsNullOrEmpty(tag) && name.Contains(tag));
        }

        public static string MakeIdentifier(string? serial, Guid containerId) =>
            "ss-" + (string.IsNullOrEmpty(serial) ? containerId.ToString("N") : serial);

        /// <summary>Queries the headset once and posts the result. Returns whether a valid reply arrived.</summary>
        public bool PollOnce()
        {
            lock (_lock)
            {
                if (_disposed || Disabled) { return false; }

                for (int i = 0; i < MaxStaleReports && _transport.Read(0) != null; i++) { }

                var query = new byte[65];
                query[1] = ArctisReplies.StatusCommand;
                if (!_transport.Write(query)) { return false; }

                ArctisReading? reading = null;
                for (int i = 0; i < MaxReportsPerQuery && reading == null; i++)
                {
                    var reply = _transport.Read(ReadTimeoutMs);
                    if (reply == null) { return false; }
                    if (reply.Length > 0 && reply[0] == ArctisReplies.StatusCommand)
                    {
                        reading = ArctisReplies.Parse(reply);
                        if (reading == null) { return false; }
                    }
                }
                if (reading is not { } r) { return false; }

                var now = DateTimeOffset.Now;
                if (r.State == ArctisState.Off)
                {
                    if (_announced && _online)
                    {
                        _publish(IPCMessageType.SOURCE_LOST, new SourceLostMessage(Identifier, SourceKey, now));
                    }
                    _online = false;
                    return true;
                }

                if (!_announced)
                {
                    _publish(IPCMessageType.INIT, new InitMessage(Identifier, _name, true, DeviceType.Headset));
                    _announced = true;
                }
                _online = true;
                _publish(IPCMessageType.UPDATE, new UpdateMessage(Identifier, r.Percent, ArctisReplies.ToPowerStatus(r), 0, now, sourceKey: SourceKey));
                return true;
            }
        }

        /// <summary>Polls until cancelled or disposed: every 60 s after a good read, every RetryTime after a failed one.</summary>
        public async Task PollAsync(CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cts.Token);
            var token = linked.Token;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    bool ok = PollOnce();
                    var delay = ok ? PollPeriod : TimeSpan.FromSeconds(GlobalSettings.settings.RetryTime);
                    await Task.Delay(delay, token);
                }
            }
            catch (OperationCanceledException) { }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) { return; }
                _disposed = true;
                _cts.Cancel();
                _transport.Dispose();
            }
            _cts.Dispose();
        }
    }
}
