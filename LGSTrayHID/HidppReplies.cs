namespace LGSTrayHID
{
    public enum ReplyMatch
    {
        /// <summary>Not an answer to this request (another device's, another function's, or late).</summary>
        None,
        /// <summary>The answer to this request.</summary>
        Reply,
        /// <summary>An error answer to this request.</summary>
        Error,
    }

    /// <summary>Ping payloads, unique per request across threads (wrapping at 256).</summary>
    public static class PingPayload
    {
        private static int _next = 0x55;
        public static byte Next() => (byte)Interlocked.Increment(ref _next);
    }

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

        /// <summary>
        /// Whether <paramref name="reply"/> answers the HID++ 2.0 <paramref name="request"/>: same
        /// device index, feature index and function/software id byte; or an error naming them.
        /// A late reply to an earlier request (a slow ping, the previous feature in an
        /// enumeration) differs in one of these, so it is not taken as this one's answer.
        /// </summary>
        public static ReplyMatch Match20(byte[] request, byte[] reply)
        {
            if (reply is null || reply.Length < 5 || reply[1] != request[1]) { return ReplyMatch.None; }
            if (reply[2] == request[2] && reply[3] == request[3]) { return ReplyMatch.Reply; }
            if (reply[2] == 0xFF && reply[3] == request[2] && reply[4] == request[3]) { return ReplyMatch.Error; }
            if (reply[2] == 0x8F && reply[3] == request[2] && reply[4] == request[3]) { return ReplyMatch.Error; }
            return ReplyMatch.None;
        }

        /// <summary>
        /// Whether <paramref name="reply"/> answers the HID++ 1.0 register <paramref name="request"/>:
        /// same device index, sub id and register; or an error naming them.
        /// </summary>
        public static ReplyMatch Match10(byte[] request, byte[] reply)
        {
            if (reply is null || reply.Length < 5 || reply[1] != request[1]) { return ReplyMatch.None; }
            if (reply[2] == request[2] && reply[3] == request[3]) { return ReplyMatch.Reply; }
            if (reply[2] == 0x8F && reply[3] == request[2] && reply[4] == request[3]) { return ReplyMatch.Error; }
            return ReplyMatch.None;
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
