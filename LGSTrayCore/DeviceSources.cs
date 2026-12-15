namespace LGSTrayCore
{
    /// <summary>
    /// The connections a device has been read through, and which are gone. A device can be on
    /// the receiver and on its cable, and their events reach the tray in either order, so it is
    /// lost only once every source it was seen on is lost.
    /// </summary>
    public sealed class DeviceSources
    {
        private readonly HashSet<string> _seen = [];
        private readonly HashSet<string> _live = [];

        public void Seen(string sourceKey)
        {
            if (string.IsNullOrEmpty(sourceKey)) { return; }
            _seen.Add(sourceKey);
            _live.Add(sourceKey);
        }

        public void Lost(string sourceKey) => _live.Remove(sourceKey);

        public void LoseAll() => _live.Clear();

        /// <summary>True when the device was seen on some source and none is left.</summary>
        public bool AllLost => _seen.Count > 0 && _live.Count == 0;
    }
}
