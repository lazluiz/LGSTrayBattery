using LGSTrayPrimitives;

namespace LGSTrayCore
{
    /// <summary>
    /// What the tray says about a device: whether its reading is stale, and the tooltip text.
    /// </summary>
    public static class DeviceDisplay
    {
        /// <summary>
        /// A native device is stale once every source it was read through is lost, or when no
        /// reading arrived within <c>pollPeriod + retryTime × 3</c> seconds. G Hub devices only
        /// report on change, so they are never stale.
        /// </summary>
        public static bool IsStale(bool isNative, bool allSourcesLost, DateTimeOffset lastUpdate, DateTimeOffset now, int pollPeriod, int retryTime)
        {
            if (!isNative) { return false; }
            if (allSourcesLost) { return true; }
            if (lastUpdate == DateTimeOffset.MinValue) { return false; }
            return now - lastUpdate > TimeSpan.FromSeconds(pollPeriod + retryTime * 3);
        }

        public static string Relative(TimeSpan age) => age switch
        {
            _ when age < TimeSpan.FromMinutes(1) => "just now",
            _ when age < TimeSpan.FromHours(1) => $"{(int)age.TotalMinutes} min ago",
            _ when age < TimeSpan.FromDays(1) => $"{(int)age.TotalHours} h ago",
            _ => $"{(int)age.TotalDays} d ago",
        };

        /// <summary>
        /// The level the device had when it was plugged in: captured from the last on-battery
        /// reading when charging starts, kept while charging or full, cleared once on battery.
        /// </summary>
        public static double? NextPluggedIn(PowerSupplyStatus previousStatus, double previousPercentage, double? previousPluggedIn, PowerSupplyStatus newStatus)
        {
            bool onPower(PowerSupplyStatus s) => s is PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING or PowerSupplyStatus.POWER_SUPPLY_STATUS_FULL;

            if (!onPower(newStatus)) { return null; }
            if (onPower(previousStatus)) { return previousPluggedIn; }
            return previousPercentage >= 0 ? previousPercentage : null;
        }

        /// <summary>
        /// While charging, a voltage-derived reading (<paramref name="batteryMVolt"/> &gt; 0) is
        /// inflated by the charging current, so it is marked as an estimate. On battery, a fresh
        /// reading with a known <paramref name="timeLeft"/> adds the hours of use left.
        /// </summary>
        public static string ToolTip(string name, double percentage, PowerSupplyStatus status, int batteryMVolt, double? pluggedIn, bool stale, DateTimeOffset lastUpdate, DateTimeOffset now, TimeSpan? timeLeft = null)
        {
            string text = status switch
            {
                PowerSupplyStatus.POWER_SUPPLY_STATUS_FULL => $"{name} · Full",
                PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING => ChargingText(name, percentage, batteryMVolt, pluggedIn),
                _ when percentage < 0 => $"{name}, ?",
                _ => $"{name}, {percentage:f0}%",
            };

            if (status == PowerSupplyStatus.POWER_SUPPLY_STATUS_DISCHARGING && percentage >= 0 && !stale && timeLeft is TimeSpan left)
            {
                text += left < TimeSpan.FromHours(1) ? " · <1 h left" : $" · ~{left.TotalHours:f0} h left";
            }

            if (stale && lastUpdate != DateTimeOffset.MinValue)
            {
                text += $" · last seen {Relative(now - lastUpdate)}";
            }

            return text;
        }

        private static string ChargingText(string name, double percentage, int batteryMVolt, double? pluggedIn)
        {
            string text = $"{name} · Charging";
            if (percentage >= 0)
            {
                text += batteryMVolt > 0 ? $" · ~{percentage:f0}% now (est.)" : $" · {percentage:f0}% now";
            }
            if (pluggedIn is double level)
            {
                text += $" · {level:f0}% when plugged in";
            }
            return text;
        }
    }
}
