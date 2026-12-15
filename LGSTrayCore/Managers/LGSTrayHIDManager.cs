using LGSTrayPrimitives.MessageStructs;
using MessagePack.Resolvers;
using MessagePipe;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Diagnostics;

namespace LGSTrayCore.Managers
{
    public class LGSTrayHIDManager : IDeviceManager, IHostedService, IDisposable
    {
        #region IDisposable
        private Func<Task>? _diposeSubs;
        private bool disposedValue;

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    _ = _diposeSubs?.Invoke();
                    _diposeSubs = null;
                }

                // TODO: free unmanaged resources (unmanaged objects) and override finalizer
                disposedValue = true;
            }
        }

        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~LGSTrayHIDDaemon()
        // {
        //     // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        //     Dispose(disposing: false);
        // }

        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
        #endregion

        private readonly CancellationTokenSource _cts = new();
        private CancellationTokenSource? _daemonCts;

        private readonly IDistributedSubscriber<IPCMessageType, IPCMessage> _subscriber;
        private readonly IPublisher<IPCMessage> _deviceEventBus;

        public LGSTrayHIDManager(
            IDistributedSubscriber<IPCMessageType, IPCMessage> subscriber,
            IPublisher<IPCMessage> deviceEventBus
        )
        {
            _subscriber = subscriber;
            _deviceEventBus = deviceEventBus;
        }

        private async Task<int> DaemonLoop()
        {
            _daemonCts = new();

            using Process proc = new();
            proc.StartInfo = new()
            {
                RedirectStandardError = false,
                RedirectStandardInput = false,
                RedirectStandardOutput = false,
                FileName = Path.Combine(AppContext.BaseDirectory, "LGSTrayHID.exe"),
                Arguments = Environment.ProcessId.ToString(),
                UseShellExecute = true,
                CreateNoWindow = true
            };
            proc.Start();

            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, _daemonCts.Token);
                await proc.WaitForExitAsync(cts.Token);
            }
            catch (Exception)
            {
                if (!proc.HasExited)
                {
                    proc.Kill();
                }
            }
            finally
            {
                _daemonCts.Dispose();
                _daemonCts = null;
            }

            return proc.HasExited ? proc.ExitCode : -1;
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            var sub1 = await _subscriber.SubscribeAsync(
                IPCMessageType.INIT,
                x =>
                {
                    var initMessage = (InitMessage)x;
                    //_logiDeviceCollection.OnInitMessage(initMessage);
                    _deviceEventBus.Publish(initMessage);
                },
                cancellationToken
            );

            var sub2 = await _subscriber.SubscribeAsync(
                IPCMessageType.UPDATE,
                x =>
                {
                    var updateMessage = (UpdateMessage)x;
                    //_logiDeviceCollection.OnUpdateMessage(updateMessage);
                    _deviceEventBus.Publish(updateMessage);
                },
                cancellationToken
            );

            var sub3 = await _subscriber.SubscribeAsync(
                IPCMessageType.SOURCE_LOST,
                x => _deviceEventBus.Publish((SourceLostMessage)x),
                cancellationToken
            );

            _diposeSubs = async () =>
            {
                await sub1.DisposeAsync();
                await sub2.DisposeAsync();
                await sub3.DisposeAsync();
            };

            _ = Task.Run(async () =>
            {
                // Keep the helper running for as long as the tray runs. Before, four quick
                // failures stopped the restarts for good and the tray went on showing the last
                // readings as if they were current.
                var restartPolicy = new RestartPolicy();

                while (!_cts.Token.IsCancellationRequested)
                {
                    DateTime then = DateTime.Now;
                    try
                    {
                        await DaemonLoop();
                    }
                    catch (Exception)
                    {
                        // Could not start or watch the helper; treated like a quick exit.
                    }

                    if (_cts.Token.IsCancellationRequested) { break; }

                    // Everything the helper was reading is unknown until the new one reports.
                    _deviceEventBus.Publish(new SourceLostMessage(SourceLostMessage.AllDevices, SourceLostMessage.AllDevices, DateTimeOffset.Now));

                    try
                    {
                        await Task.Delay(restartPolicy.NextDelay(DateTime.Now - then), _cts.Token);
                    }
                    catch (OperationCanceledException) { break; }
                }
            }, CancellationToken.None);

            return;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            _cts.Cancel();

            return Task.CompletedTask;
        }

        public void RediscoverDevices()
        {
            _daemonCts?.Cancel();
        }
    }
}
