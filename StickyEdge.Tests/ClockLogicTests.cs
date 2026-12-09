using System;
using StickyEdge;
using Xunit;

namespace StickyEdge.Tests
{
    public class ClockLogicTests
    {
        private static DateTime Utc(int y, int mo, int d, int h) =>
            DateTime.SpecifyKind(new DateTime(y, mo, d, h, 0, 0), DateTimeKind.Utc);

        [Fact]
        public void Now_Tokyo()
        {
            var t = WorldClock.Now("Tokyo Standard Time", Utc(2026, 1, 1, 0));
            Assert.Equal(new DateTime(2026, 1, 1, 9, 0, 0), t);
        }

        [Fact]
        public void Now_DstAware()
        {
            var t = WorldClock.Now("Eastern Standard Time", Utc(2026, 7, 1, 12));
            Assert.Equal(new DateTime(2026, 7, 1, 8, 0, 0), t);
        }

        [Fact]
        public void Now_UnknownId_ReturnsNull()
        {
            Assert.Null(WorldClock.Now("No Such Zone", Utc(2026, 1, 1, 0)));
        }

        [Fact]
        public void WorldClock_Now_NullOrEmptyId_ReturnsNull()
        {
            Assert.Null(WorldClock.Now(null!, Utc(2026, 1, 1, 0)));
            Assert.Null(WorldClock.Now("", Utc(2026, 1, 1, 0)));
        }

        [Fact]
        public void Stopwatch_StartStopReset()
        {
            var sw = new StopwatchModel();
            sw.Start();
            Assert.True(sw.Running);
            sw.Stop();
            Assert.False(sw.Running);
            sw.Reset();
            Assert.Equal(TimeSpan.Zero, sw.Elapsed);
        }
    }
}
