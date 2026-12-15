using LGSTrayPrimitives;

namespace LGSTrayCore
{
    /// <summary>One measured drop: the hours of use a drop of <see cref="DrainEstimator.DropSize"/> points took.</summary>
    public sealed record DrainSample(double Hours, DateTimeOffset RecordedAt);

    /// <summary>What a device's drain has been learned to be, and the drop being measured now.</summary>
    public sealed class DeviceDrainHistory
    {
        public List<DrainSample> Samples { get; set; } = [];

        /// <summary>The level the drop being measured started from; null while charging or before the first reading.</summary>
        public double? AnchorLevel { get; set; }

        /// <summary>Hours of use counted since <see cref="AnchorLevel"/>.</summary>
        public double AnchorUseHours { get; set; }

        public DateTimeOffset? LastReading { get; set; }
    }

    /// <summary>
    /// Learns how many hours of use a 5-point drop takes. Only the time between two readings at
    /// most <c>maxGap</c> apart counts, so time asleep, off or out of reach never does.
    /// </summary>
    public static class DrainEstimator
    {
        public const double DropSize = 5;
        public const int MaxSamples = 10;

        /// <summary>
        /// How far above the start a reading must be to restart the drop. Voltage-derived levels
        /// wobble by a point or two; restarting on every 1-point rise would start drops at the top
        /// of a wobble and end them at the bottom of the next, measuring short drops as 5.
        /// </summary>
        public const double RestartRise = 2;

        /// <summary>Feeds one reading into <paramref name="history"/>; true when it changed.</summary>
        public static bool Observe(DeviceDrainHistory history, double level, PowerSupplyStatus status, DateTimeOffset time, TimeSpan maxGap)
        {
            if (level < 0) { return false; }

            switch (status)
            {
                case PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING:
                case PowerSupplyStatus.POWER_SUPPLY_STATUS_FULL:
                    bool hadDrop = history.AnchorLevel != null || history.LastReading != null || history.AnchorUseHours != 0;
                    history.AnchorLevel = null;
                    history.AnchorUseHours = 0;
                    history.LastReading = null;
                    return hadDrop;

                case PowerSupplyStatus.POWER_SUPPLY_STATUS_DISCHARGING:
                    break;

                default:
                    return false;
            }

            if (history.AnchorLevel is not double anchor)
            {
                history.AnchorLevel = level;
                history.AnchorUseHours = 0;
                history.LastReading = time;
                return true;
            }

            if (history.LastReading is DateTimeOffset last)
            {
                var gap = time - last;
                if (gap > TimeSpan.Zero && gap <= maxGap)
                {
                    history.AnchorUseHours += gap.TotalHours;
                }
            }
            history.LastReading = time;

            if (level >= anchor + RestartRise)
            {
                history.AnchorLevel = level;
                history.AnchorUseHours = 0;
            }
            else if (level <= anchor - DropSize)
            {
                if (history.AnchorUseHours > 0)
                {
                    history.Samples.Add(new DrainSample(history.AnchorUseHours * DropSize / (anchor - level), time));
                    if (history.Samples.Count > MaxSamples)
                    {
                        history.Samples.RemoveRange(0, history.Samples.Count - MaxSamples);
                    }
                }
                history.AnchorLevel = level;
                history.AnchorUseHours = 0;
            }

            return true;
        }

        /// <summary>Hours of use left at <paramref name="level"/>; null until a drop has been measured.</summary>
        public static TimeSpan? TimeLeft(DeviceDrainHistory history, double level)
        {
            if (level < 0 || history.Samples.Count == 0) { return null; }
            return TimeSpan.FromHours(level / DropSize * history.Samples.Average(s => s.Hours));
        }
    }
}
