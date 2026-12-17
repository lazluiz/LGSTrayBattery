using LGSTrayPrimitives;

namespace LGSTrayHID
{
    public enum ArctisState { Off, OnBattery, Charging }

    /// <summary>One status reading; <see cref="Percent"/> is 0 when the headset is off.</summary>
    public readonly record struct ArctisReading(ArctisState State, int Percent);

    /// <summary>
    /// Decodes the reply to the Arctis Nova status query (0xB0). Layout observed on the 1038:22A1
    /// dongle: byte 0 echoes 0xB0, byte 2 is the battery %, byte 3 is 3 on battery, 1 charging,
    /// 0 headset off. When the headset is off byte 2 keeps the last value, so it is dropped.
    /// </summary>
    public static class ArctisReplies
    {
        public const byte StatusCommand = 0xB0;

        public static ArctisReading? Parse(ReadOnlySpan<byte> reply)
        {
            if (reply.Length < 4 || reply[0] != StatusCommand) { return null; }

            return reply[3] switch
            {
                0 => new ArctisReading(ArctisState.Off, 0),
                1 when reply[2] <= 100 => new ArctisReading(ArctisState.Charging, reply[2]),
                3 when reply[2] <= 100 => new ArctisReading(ArctisState.OnBattery, reply[2]),
                _ => null,
            };
        }

        public static PowerSupplyStatus ToPowerStatus(ArctisReading reading) => reading switch
        {
            { State: ArctisState.Charging, Percent: >= 100 } => PowerSupplyStatus.POWER_SUPPLY_STATUS_FULL,
            { State: ArctisState.Charging } => PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING,
            _ => PowerSupplyStatus.POWER_SUPPLY_STATUS_DISCHARGING,
        };
    }
}
