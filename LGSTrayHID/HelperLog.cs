namespace LGSTrayHID
{
    /// <summary>
    /// A small rolling log file for the helper, so failures can be read after the fact.
    /// When the file reaches <c>maxBytes</c> it is moved to <c>&lt;path&gt;.1</c> (replacing
    /// any older one) and a new file is started. Never throws.
    /// </summary>
    public static class HelperLog
    {
        private static readonly object _lock = new();
        private static string? _path;
        private static long _maxBytes = 1_048_576;

        public static void Init(string path, long maxBytes = 1_048_576)
        {
            lock (_lock)
            {
                _path = path;
                _maxBytes = maxBytes;
            }
        }

        public static void Write(string message)
        {
            string line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {message}{Environment.NewLine}";
#if DEBUG
            Console.Write(line);
#endif
            lock (_lock)
            {
                if (_path == null) { return; }
                try
                {
                    var info = new FileInfo(_path);
                    if (info.Exists && info.Length + line.Length >= _maxBytes)
                    {
                        File.Move(_path, _path + ".1", overwrite: true);
                    }
                    File.AppendAllText(_path, line);
                }
                catch (Exception)
                {
                    // Logging must never take the helper down.
                }
            }
        }

        public static void Error(string context, Exception ex) => Write($"ERROR {context}: {ex}");
    }
}
