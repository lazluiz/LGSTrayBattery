namespace LGSTrayCore.Managers
{
    /// <summary>
    /// How long to wait before restarting the HID helper after it exits: 1 s, doubling, capped at
    /// 60 s; back to 1 s once a run lasted 5 minutes. It never gives up: a tray that stops
    /// restarting the helper shows dead readings as live.
    /// </summary>
    public sealed class RestartPolicy
    {
        private static readonly TimeSpan Initial = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan Max = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan HealthyRun = TimeSpan.FromMinutes(5);

        private TimeSpan _next = Initial;

        public TimeSpan NextDelay(TimeSpan lastRunDuration)
        {
            if (lastRunDuration >= HealthyRun) { _next = Initial; }

            var delay = _next;
            var doubled = TimeSpan.FromTicks(_next.Ticks * 2);
            _next = doubled > Max ? Max : doubled;
            return delay;
        }
    }
}
