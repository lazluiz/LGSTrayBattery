namespace LGSTrayHID
{
    /// <summary>
    /// Length-checked readers for HID++ replies. A request that times out yields an empty reply,
    /// so nothing may index a reply before one of these has accepted it.
    /// </summary>
    public static class HidppReplies
    {
        /// <summary>
        /// Reads the paired-device count from a receiver's HID++ 1.0 "get register 0x02" reply.
        /// Null when the reply is missing, truncated, or an error: the connection is not a
        /// receiver that answered.
        /// </summary>
        public static int? ParseReceiverDeviceCount(byte[] reply)
        {
            if (reply is null || reply.Length < 6) { return null; }
            if (reply[2] != 0x81 || reply[3] != 0x02) { return null; }
            return reply[5];
        }

        /// <summary>Reads the feature index from an IRoot getFeature reply (parameter 0).</summary>
        public static bool TryParseFeatureIndex(Hidpp20 reply, out byte index)
        {
            index = 0;
            if (!reply.HasParams(1)) { return false; }
            index = reply.GetParam(0);
            return true;
        }

        /// <summary>Reads the feature id from an IFeatureSet getFeatureId reply (parameters 0-1).</summary>
        public static bool TryParseFeatureId(Hidpp20 reply, out ushort featureId)
        {
            featureId = 0;
            if (!reply.HasParams(2)) { return false; }
            featureId = (ushort)((reply.GetParam(0) << 8) + reply.GetParam(1));
            return true;
        }
    }
}
