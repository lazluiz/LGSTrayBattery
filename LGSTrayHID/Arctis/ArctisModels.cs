namespace LGSTrayHID
{
    /// <summary>The SteelSeries Arctis dongles the helper reads, and which HID interface answers.</summary>
    public static class ArctisModels
    {
        public const ushort VendorId = 0x1038;

        private const int StatusInterface = 3;
        private const ushort StatusUsagePage = 0xFFC0;

        // The dongle names itself "Arctis Nova 7"; the 7P is the model behind this PID.
        private static readonly Dictionary<ushort, string> Names = new()
        {
            [0x22A1] = "Arctis Nova 7P",
        };

        public static string? Name(ushort productId) => Names.GetValueOrDefault(productId);

        public static bool IsStatusInterface(ushort productId, int interfaceNumber, ushort usagePage) =>
            Names.ContainsKey(productId) && interfaceNumber == StatusInterface && usagePage == StatusUsagePage;
    }
}
