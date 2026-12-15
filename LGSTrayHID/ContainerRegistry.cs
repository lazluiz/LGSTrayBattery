namespace LGSTrayHID
{
    /// <summary>
    /// Maps HID interface paths to the physical device (container) they belong to. A receiver or a
    /// cabled device exposes several HID++ interfaces under one container id; the container's
    /// <see cref="HidppDevices"/> lives until its last interface leaves. Thread-safe: the hidapi
    /// hotplug callbacks and the init thread call in concurrently.
    /// </summary>
    public sealed class ContainerRegistry
    {
        private readonly object _lock = new();
        private readonly Dictionary<Guid, HidppDevices> _containers = [];
        private readonly Dictionary<string, Guid> _paths = [];

        /// <summary>
        /// Registers <paramref name="path"/> under <paramref name="containerId"/> and returns the
        /// container's devices object, creating it when absent or when the existing one was disposed.
        /// </summary>
        public HidppDevices GetOrAdd(Guid containerId, string path, Func<HidppDevices> create)
        {
            lock (_lock)
            {
                if (!_containers.TryGetValue(containerId, out var devices) || devices.Disposed)
                {
                    devices = create();
                    _containers[containerId] = devices;
                    foreach (var stale in _paths.Where(x => x.Value == containerId).Select(x => x.Key).ToList())
                    {
                        _paths.Remove(stale);
                    }
                }
                _paths[path] = containerId;
                return devices;
            }
        }

        /// <summary>
        /// Unregisters <paramref name="path"/>. Returns the container's devices object when this
        /// was its last interface (the caller disposes it), otherwise null.
        /// </summary>
        public HidppDevices? RemovePath(string path)
        {
            lock (_lock)
            {
                if (!_paths.Remove(path, out var containerId)) { return null; }
                if (_paths.ContainsValue(containerId)) { return null; }
                _containers.Remove(containerId, out var devices);
                return devices;
            }
        }

        /// <summary>A snapshot of the live containers.</summary>
        public IReadOnlyList<HidppDevices> All()
        {
            lock (_lock)
            {
                return _containers.Values.ToList();
            }
        }
    }
}
