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

        [Fact]
        public void Timer_Remaining_CountsDown()
        {
            long ticks = 0;
            var timer = new TimerModel(() => ticks, 10);
            timer.SetDuration(TimeSpan.FromSeconds(5));
            timer.Start();

            ticks = 20;

            Assert.Equal(TimeSpan.FromSeconds(3), timer.Remaining);
            Assert.True(timer.Running);
        }

        [Fact]
        public void Timer_Pause_FreezesRemaining()
        {
            long ticks = 0;
            var timer = new TimerModel(() => ticks, 10);
            timer.SetDuration(TimeSpan.FromSeconds(5));
            timer.Start();
            ticks = 20;
            timer.Pause();
            ticks = 40;

            Assert.Equal(TimeSpan.FromSeconds(3), timer.Remaining);
            Assert.False(timer.Running);
        }

        [Fact]
        public void Timer_Resume_PreservesFractionalSecondsAndRestartsAfterExpiry()
        {
            long ticks = 0;
            var timer = new TimerModel(() => ticks, 10);
            timer.SetDuration(TimeSpan.FromSeconds(5));
            timer.Start();
            ticks = 15;
            timer.Pause();
            ticks = 25;
            timer.Start();
            Assert.Equal(TimeSpan.FromSeconds(3.5), timer.Remaining);

            ticks = 60;
            Assert.True(timer.Finished);
            timer.Start();
            Assert.Equal(TimeSpan.FromSeconds(5), timer.Remaining);
            Assert.True(timer.Running);
            Assert.False(timer.Finished);
        }

        [Fact]
        public void Timer_Finished_WhenRemainingZero_AndStaysZero()
        {
            long ticks = 0;
            var timer = new TimerModel(() => ticks, 10);
            timer.SetDuration(TimeSpan.FromSeconds(2));
            timer.Start();
            ticks = 25;

            Assert.True(timer.Finished);
            Assert.Equal(TimeSpan.Zero, timer.Remaining);
            Assert.False(timer.Running);
            ticks = 100;
            Assert.Equal(TimeSpan.Zero, timer.Remaining);
        }

        [Fact]
        public void Timer_Reset_RestoresDuration()
        {
            long ticks = 0;
            var timer = new TimerModel(() => ticks, 10);
            timer.SetDuration(TimeSpan.FromSeconds(5));
            timer.Start();
            ticks = 20;
            timer.Reset();

            Assert.Equal(TimeSpan.FromSeconds(5), timer.Remaining);
            Assert.False(timer.Running);
            Assert.False(timer.Finished);
        }

        [Fact]
        public void Timer_SetDuration_WhileRunning_RestartsFromNewDuration()
        {
            long ticks = 0;
            var timer = new TimerModel(() => ticks, 10);
            timer.SetDuration(TimeSpan.FromSeconds(5));
            timer.Start();
            ticks = 20;
            timer.SetDuration(TimeSpan.FromSeconds(8));
            ticks = 30;

            Assert.Equal(TimeSpan.FromSeconds(7), timer.Remaining);
            Assert.True(timer.Running);
        }

        [Fact]
        public void Timer_Remaining_NeverNegative()
        {
            long ticks = 0;
            var timer = new TimerModel(() => ticks, 10);
            timer.SetDuration(TimeSpan.FromSeconds(1));
            timer.Start();
            ticks = 1000;

            Assert.Equal(TimeSpan.Zero, timer.Remaining);
        }
    }
}
