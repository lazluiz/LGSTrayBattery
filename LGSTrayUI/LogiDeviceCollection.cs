using LGSTrayCore;
using LGSTrayPrimitives;
using LGSTrayPrimitives.MessageStructs;
using MessagePipe;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace LGSTrayUI
{
    public class LogiDeviceCollection : ILogiDeviceCollection
    {
        private readonly UserSettingsWrapper _userSettings;
        private readonly LogiDeviceViewModelFactory _logiDeviceViewModelFactory;
        private readonly ISubscriber<IPCMessage> _subscriber;
        private readonly NativeDeviceManagerSettings _nativeSettings;
        private readonly BatteryHistoryStore _historyStore;
        private readonly DispatcherTimer _staleTimer;

        public ObservableCollection<LogiDeviceViewModel> Devices { get; } = [];
        public IEnumerable<LogiDevice> GetDevices() => Devices;

        public LogiDeviceCollection(
            UserSettingsWrapper userSettings,
            LogiDeviceViewModelFactory logiDeviceViewModelFactory,
            ISubscriber<IPCMessage> subscriber,
            IOptions<AppSettings> appSettings,
            BatteryHistoryStore historyStore
        )
        {
            _userSettings = userSettings;
            _logiDeviceViewModelFactory = logiDeviceViewModelFactory;
            _subscriber = subscriber;
            _nativeSettings = appSettings.Value.Native ?? new NativeDeviceManagerSettings();
            _historyStore = historyStore;

            // Readings age even when nothing arrives; re-check them every 30 s.
            _staleTimer = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => RefreshStale(), Application.Current.Dispatcher);
            _staleTimer.Start();

            _subscriber.Subscribe(x =>
            {
                if (x is InitMessage initMessage)
                {
                    OnInitMessage(initMessage);
                }
                else if (x is UpdateMessage updateMessage)
                {
                    OnUpdateMessage(updateMessage);
                }
                else if (x is SourceLostMessage sourceLostMessage)
                {
                    OnSourceLostMessage(sourceLostMessage);
                }
            });

            LoadPreviouslySelectedDevices();
        }

        private void LoadPreviouslySelectedDevices()
        {
            foreach (var deviceId in _userSettings.SelectedDevices)
            {
                if (string.IsNullOrEmpty(deviceId))
                {
                    continue;
                }

                Devices.Add(
                    _logiDeviceViewModelFactory.CreateViewModel((x) =>
                    {
                        x.DeviceId = deviceId!;
                        x.DeviceName = "Not Initialised";
                        x.IsChecked = true;
                    })
                );
            }
        }

        public bool TryGetDevice(string deviceId, [NotNullWhen(true)] out LogiDevice? device)
        {
            device = Devices.FirstOrDefault(x => x.DeviceId == deviceId);

            return device != null;
        }

        public void OnInitMessage(InitMessage initMessage)
        {
            // Look up and add on the UI thread in one step: the cable and receiver sessions can
            // announce the same device moments apart, and two lookups off-thread both missed.
            Application.Current.Dispatcher.BeginInvoke(() => DeviceList.Upsert(
                Devices,
                x => x.DeviceId == initMessage.deviceId,
                () => _logiDeviceViewModelFactory.CreateViewModel(),
                x => x.UpdateState(initMessage)));
        }

        public void OnSourceLostMessage(SourceLostMessage message)
        {
            Application.Current.Dispatcher.BeginInvoke(() =>
            {
                var targets = (message.deviceId == SourceLostMessage.AllDevices)
                    ? Devices.Where(dev => dev.IsNative)
                    : Devices.Where(dev => dev.DeviceId == message.deviceId);

                foreach (var device in targets.ToList())
                {
                    device.SourceLost(message);
                    RefreshStale(device);
                }
            });
        }

        public void OnUpdateMessage(UpdateMessage updateMessage)
        {
            Application.Current.Dispatcher.BeginInvoke(() =>
            {
                var device = Devices.FirstOrDefault(dev => dev.DeviceId == updateMessage.deviceId);
                if (device == null) { return; }

                device.UpdateState(updateMessage);
                UpdateTimeLeft(device, updateMessage);
                RefreshStale(device);
            });
        }

        private void UpdateTimeLeft(LogiDevice device, UpdateMessage message)
        {
            if (!device.IsNative) { return; }

            var history = _historyStore.Get(device.DeviceId);
            var maxGap = TimeSpan.FromSeconds(_nativeSettings.PollPeriod + _nativeSettings.RetryTime * 3);
            if (DrainEstimator.Observe(history, message.batteryPercentage, message.powerSupplyStatus, message.updateTime, maxGap))
            {
                _historyStore.SaveIfDue(DateTimeOffset.Now);
            }
            device.TimeLeft = DrainEstimator.TimeLeft(history, message.batteryPercentage);
        }

        private void RefreshStale()
        {
            foreach (var device in Devices)
            {
                RefreshStale(device);
            }
        }

        private void RefreshStale(LogiDeviceViewModel device)
        {
            device.RefreshStale(DateTimeOffset.Now, _nativeSettings.PollPeriod, _nativeSettings.RetryTime);
        }
    }
}
