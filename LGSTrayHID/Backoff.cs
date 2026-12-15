namespace LGSTrayHID
{
    /// <summary>Doubling delay from <c>initial</c>, capped at <c>max</c>.</summary>
    public sealed class Backoff(TimeSpan initial, TimeSpan max)
    {
        private readonly TimeSpan _initial = initial;
        private TimeSpan _next = initial;

        public TimeSpan Next()
        {
            var current = _next;
            var doubled = TimeSpan.FromTicks(_next.Ticks * 2);
            _next = doubled > max ? max : doubled;
            return current > max ? max : current;
        }

        public void Reset() => _next = _initial;
    }
}
