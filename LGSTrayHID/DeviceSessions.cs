namespace LGSTrayHID
{
    /// <summary>
    /// At most one running session per device index. A session is setup-with-retries then polling,
    /// and runs until its link goes down. Before this, every link-up started another endless polling
    /// loop and none was ever stopped.
    /// </summary>
    public sealed class DeviceSessions(Func<byte, CancellationToken, Task> runSession)
    {
        private readonly object _lock = new();
        private readonly Dictionary<byte, (CancellationTokenSource cts, Task task)> _sessions = [];

        /// <summary>Starts a fresh session for the device, cancelling the one it replaces.</summary>
        public void LinkUp(byte deviceIdx)
        {
            lock (_lock)
            {
                CancelLocked(deviceIdx);
                var cts = new CancellationTokenSource();
                var task = SafeTask.Run(() => runSession(deviceIdx, cts.Token), $"session device {deviceIdx}");
                _sessions[deviceIdx] = (cts, task);
            }
        }

        public void LinkDown(byte deviceIdx)
        {
            lock (_lock)
            {
                CancelLocked(deviceIdx);
            }
        }

        public void StopAll()
        {
            lock (_lock)
            {
                foreach (var idx in _sessions.Keys.ToList())
                {
                    CancelLocked(idx);
                }
            }
        }

        /// <summary>Sessions still running (not cancelled and not finished).</summary>
        public int ActiveCount
        {
            get
            {
                lock (_lock)
                {
                    return _sessions.Values.Count(x => !x.task.IsCompleted);
                }
            }
        }

        private void CancelLocked(byte deviceIdx)
        {
            if (_sessions.Remove(deviceIdx, out var session))
            {
                session.cts.Cancel();
                session.cts.Dispose();
            }
        }
    }
}
