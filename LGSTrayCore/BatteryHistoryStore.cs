using System.Text.Json;

namespace LGSTrayCore
{
    /// <summary>
    /// Keeps each device's <see cref="DeviceDrainHistory"/> in one JSON file, keyed by device id.
    /// A missing or unreadable file is an empty history; a failed write is dropped.
    /// </summary>
    public sealed class BatteryHistoryStore(string path)
    {
        public static string DefaultPath { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LGSTray", "battery-history.json");

        private Dictionary<string, DeviceDrainHistory>? _histories;

        public DeviceDrainHistory Get(string deviceId)
        {
            _histories ??= Load();
            if (!_histories.TryGetValue(deviceId, out var history))
            {
                history = new DeviceDrainHistory();
                _histories[deviceId] = history;
            }
            return history;
        }

        public void Save()
        {
            if (_histories == null) { return; }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                string temp = path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(_histories));
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        private Dictionary<string, DeviceDrainHistory> Load()
        {
            try
            {
                if (File.Exists(path))
                {
                    var loaded = JsonSerializer.Deserialize<Dictionary<string, DeviceDrainHistory?>>(File.ReadAllText(path)) ?? [];
                    // Valid JSON can still hold null entries or lists; read those as empty.
                    return loaded.ToDictionary(e => e.Key, e =>
                    {
                        var history = e.Value ?? new DeviceDrainHistory();
                        history.Samples ??= [];
                        return history;
                    });
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
            }
            return [];
        }
    }
}
