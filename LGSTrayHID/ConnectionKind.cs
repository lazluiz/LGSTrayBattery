namespace LGSTrayHID
{
    public enum ConnectionKind
    {
        /// <summary>A Unifying/Lightspeed receiver: devices sit behind it at indices 1-6.</summary>
        Receiver,
        /// <summary>A device on its own cable: it answers HID++ 2.0 itself at index 0xFF.</summary>
        Direct,
        /// <summary>Answered neither way (yet).</summary>
        Unknown,
    }

    public static class ConnectionKindRules
    {
        public static ConnectionKind Classify(int? receiverDeviceCount, bool pingAt0xFFAnswered) =>
            receiverDeviceCount != null ? ConnectionKind.Receiver
            : pingAt0xFFAnswered ? ConnectionKind.Direct
            : ConnectionKind.Unknown;
    }

    public static class HidppReports
    {
        public const byte SHORT_REPORT_ID = 0x10;
        public const byte LONG_REPORT_ID = 0x11;
        public const int LONG_REPORT_LENGTH = 20;

        /// <summary>
        /// Re-frames a 7-byte short request as a 20-byte long one, for connections that only
        /// expose the long HID++ collection. Other reports are returned as they are.
        /// </summary>
        public static byte[] ToLongReport(byte[] report)
        {
            if (report.Length == 0 || report[0] != SHORT_REPORT_ID) { return report; }

            byte[] longReport = new byte[LONG_REPORT_LENGTH];
            Array.Copy(report, longReport, Math.Min(report.Length, LONG_REPORT_LENGTH));
            longReport[0] = LONG_REPORT_ID;
            return longReport;
        }
    }
}
