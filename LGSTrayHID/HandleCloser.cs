namespace LGSTrayHID
{
    /// <summary>
    /// Closes a connection's hidapi handles only once nothing can touch them: no request holds the
    /// request lock (which it then keeps, so no later request can write) and every read thread has
    /// exited. Writing to or reading from a closed handle is a use-after-free in hidapi, an access
    /// violation that terminates the process and can't be caught.
    /// </summary>
    public sealed class HandleCloser(SemaphoreSlim requestLock)
    {
        private readonly object _lock = new();
        private int _readers;
        private TaskCompletionSource _readersDone = NewDone();
        private Task? _closing;

        private static TaskCompletionSource NewDone()
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tcs.SetResult();
            return tcs;
        }

        public void ReaderStarted()
        {
            lock (_lock)
            {
                if (_readers++ == 0)
                {
                    _readersDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }
            }
        }

        public void ReaderEnded()
        {
            lock (_lock)
            {
                if (--_readers == 0)
                {
                    _readersDone.TrySetResult();
                }
            }
        }

        /// <summary>Runs <paramref name="close"/> once, when idle. Later calls return the same task.</summary>
        public Task CloseWhenIdleAsync(Action close)
        {
            lock (_lock)
            {
                return _closing ??= CloseAsync(close);
            }
        }

        private async Task CloseAsync(Action close)
        {
            await requestLock.WaitAsync();   // never released: no request may follow
            Task readers;
            lock (_lock)
            {
                readers = _readersDone.Task;
            }
            await readers;
            close();
        }
    }
}
