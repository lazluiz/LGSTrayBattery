using CommunityToolkit.Mvvm.ComponentModel;
using LGSTrayPrimitives;

namespace LGSTrayCore
{
    public partial class LogiDevice : ObservableObject
    {
        public const string NOT_FOUND = "NOT FOUND";

        [ObservableProperty]
        private DeviceType _deviceType;

        [ObservableProperty]
        private string _deviceId = NOT_FOUND;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private string _deviceName = NOT_FOUND;

        [ObservableProperty]
        private bool _hasBattery = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private double _batteryPercentage = -1;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private double _batteryVoltage;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private double _batteryMileage;


        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private PowerSupplyStatus _powerSupplyStatus;

        /// <summary>The level when charging started, while charging or full; null otherwise.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private double? _pluggedInPercentage;

        /// <summary>The reading can't be trusted as current: shown dimmed, with "last seen".</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private bool _isStale;

        /// <summary>Hours of use left, from the device's learned drain; null until one drop is measured.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private TimeSpan? _timeLeft;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private DateTimeOffset _lastUpdate = DateTimeOffset.MinValue;

        public string ToolTipString
        {
            get
            {
                string text = DeviceDisplay.ToolTip(DeviceName, BatteryPercentage, PowerSupplyStatus, (int)(BatteryVoltage * 1000), PluggedInPercentage, IsStale, LastUpdate, DateTimeOffset.Now, TimeLeft);
#if DEBUG
                text += $" - {LastUpdate}";
#endif
                return text;
            }
        }

        /// <summary>True for devices read by the native helper (they report a source); G Hub's don't.</summary>
        public bool IsNative { get; protected set; }

        /// <summary>The connections this device has been read through.</summary>
        public DeviceSources Sources { get; } = new();

        public Func<Task>? UpdateBatteryFunc;

        /// <summary>Re-evaluates <see cref="IsStale"/>; also refreshes the "last seen" wording.</summary>
        public void RefreshStale(DateTimeOffset now, int pollPeriod, int retryTime)
        {
            IsStale = DeviceDisplay.IsStale(IsNative, Sources.AllLost, LastUpdate, now, pollPeriod, retryTime);
            OnPropertyChanged(nameof(ToolTipString));
        }
        public async Task UpdateBatteryAsync()
        {
            if (UpdateBatteryFunc != null)
            {
                await UpdateBatteryFunc.Invoke();
            }
        }

        partial void OnLastUpdateChanged(DateTimeOffset value)
        {
            Console.WriteLine(ToolTipString);
        }

        public string GetXmlData()
        {
            return
                $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                $"<xml>" +
                $"<device_id>{DeviceId}</device_id>" +
                $"<device_name>{DeviceName}</device_name>" +
                $"<device_type>{DeviceType}</device_type>" +
                $"<battery_percent>{BatteryPercentage:f2}</battery_percent>" +
                $"<battery_voltage>{BatteryVoltage:f2}</battery_voltage>" +
                $"<mileage>{BatteryMileage:f2}</mileage>" +
                $"<charging>{PowerSupplyStatus == PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING}</charging>" +
                $"<last_update>{LastUpdate}</last_update>" +
                $"</xml>"
                ;
        }
    }
}
