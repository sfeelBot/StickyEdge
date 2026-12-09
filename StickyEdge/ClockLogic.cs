using System;
using System.Diagnostics;

namespace StickyEdge
{
    public static class WorldClock
    {
        // Local wall time in zoneId, or null if the zone does not exist on this PC.
        public static DateTime? Now(string? zoneId, DateTime utc)
        {
            var zone = Find(zoneId);
            return zone == null ? null : TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
        }

        public static TimeZoneInfo? Find(string? zoneId)
        {
            // ArgumentException covers null/empty IDs (ArgumentNullException derives from it).
            try { return TimeZoneInfo.FindSystemTimeZoneById(zoneId!); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException) { return null; }
        }
    }

    // Elapsed comes only from System.Diagnostics.Stopwatch (monotonic), so sleep/resume cannot skew it.
    public class StopwatchModel
    {
        private readonly Stopwatch _sw = new();

        public TimeSpan Elapsed => _sw.Elapsed;
        public bool Running => _sw.IsRunning;
        public void Start() => _sw.Start();
        public void Stop() => _sw.Stop();
        public void Reset() => _sw.Reset();
    }

    public sealed class TimerModel
    {
        private readonly Func<long> _ticks;
        private readonly long _ticksPerSecond;
        private TimeSpan _duration;
        private long _startedAt;
        private TimeSpan _pausedRemaining;
        private bool _running;
        private bool _finished;

        public TimerModel() : this(System.Diagnostics.Stopwatch.GetTimestamp, System.Diagnostics.Stopwatch.Frequency) { }

        public TimerModel(Func<long> ticks, long ticksPerSecond)
        {
            _ticks = ticks ?? throw new ArgumentNullException(nameof(ticks));
            if (ticksPerSecond <= 0) throw new ArgumentOutOfRangeException(nameof(ticksPerSecond));
            _ticksPerSecond = ticksPerSecond;
        }

        public TimeSpan Duration => _duration;
        public bool Running => _running;
        public bool Finished => _finished || (_running && Remaining == TimeSpan.Zero);

        public TimeSpan Remaining
        {
            get
            {
                if (!_running) return _pausedRemaining < TimeSpan.Zero ? TimeSpan.Zero : _pausedRemaining;
                var elapsedTicks = Math.Max(0, _ticks() - _startedAt);
                var elapsed = TimeSpan.FromSeconds((double)elapsedTicks / _ticksPerSecond);
                var remaining = _duration - elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    _pausedRemaining = TimeSpan.Zero;
                    _running = false;
                    _finished = true;
                    return TimeSpan.Zero;
                }
                return remaining;
            }
        }

        public void SetDuration(TimeSpan duration)
        {
            if (duration < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
            _duration = duration;
            _pausedRemaining = duration;
            _finished = false;
            if (_running) _startedAt = _ticks();
        }

        public void Start()
        {
            if (_running || _duration <= TimeSpan.Zero) return;
            _startedAt = _ticks() - (long)(_duration - _pausedRemaining).TotalSeconds * _ticksPerSecond;
            _running = true;
            _finished = false;
        }

        public void Pause()
        {
            if (!_running) return;
            _pausedRemaining = Remaining;
            _running = false;
        }

        public void Reset()
        {
            _running = false;
            _finished = false;
            _pausedRemaining = _duration;
        }
    }
}
