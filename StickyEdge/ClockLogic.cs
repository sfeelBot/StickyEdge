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
}
