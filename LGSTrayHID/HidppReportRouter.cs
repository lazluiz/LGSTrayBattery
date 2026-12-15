namespace LGSTrayHID
{
    public enum ReportKind
    {
        /// <summary>A reply to one of our requests (or an error reply): goes to the reply channel.</summary>
        Reply,
        /// <summary>The receiver announcing a device's link going up or down (HID++ 1.0 0x41).</summary>
        DeviceConnection,
        /// <summary>An unsolicited HID++ 2.0 event from a device, such as a battery change.</summary>
        DeviceEvent,
        /// <summary>Anything else, including replies addressed to other software.</summary>
        Ignore,
    }

    public readonly record struct DeviceConnection(byte DeviceIdx, bool LinkUp);

    /// <summary>
    /// Sorts incoming HID++ reports. Before this, everything but link-up announcements went to
    /// the 5-slot reply channel, so device events were dropped and could push out real replies.
    /// </summary>
    public static class HidppReportRouter
    {
        private const byte CONNECTION_NOTIFICATION = 0x41;
        private const byte HIDPP10_ERROR = 0x8F;
        private const byte HIDPP20_ERROR = 0xFF;

        public static ReportKind Classify(byte[] report)
        {
            if (report is null || report.Length < 4) { return ReportKind.Ignore; }

            byte featureIndex = report[2];
            if (featureIndex == CONNECTION_NOTIFICATION) { return ReportKind.DeviceConnection; }

            // HID++ 1.0 register replies (set/get short/long register) and both error forms
            if (featureIndex is >= 0x80 and <= 0x83 or HIDPP10_ERROR or HIDPP20_ERROR) { return ReportKind.Reply; }

            if (featureIndex < 0x80)
            {
                byte softwareId = (byte)(report[3] & 0x0F);
                if (softwareId == HidppDevices.SW_ID) { return ReportKind.Reply; }
                if (softwareId == 0) { return ReportKind.DeviceEvent; }
            }

            return ReportKind.Ignore;
        }

        public static DeviceConnection? ParseConnection(byte[] report)
        {
            if (report is null || report.Length < 5 || report[2] != CONNECTION_NOTIFICATION) { return null; }
            bool linkUp = (report[4] & 0x40) == 0;
            return new DeviceConnection(report[1], linkUp);
        }
    }
}
