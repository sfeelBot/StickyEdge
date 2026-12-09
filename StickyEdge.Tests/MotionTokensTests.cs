using StickyEdge;
using Xunit;
using System.Windows;

namespace StickyEdge.Tests
{
    public class MotionTokensTests
    {
        [Theory]
        [InlineData(true, false, 360)]
        [InlineData(false, false, 520)]
        [InlineData(true, true, 520)]
        [InlineData(false, true, 620)]
        public void EdgeMotionAllowsMoreTimeForFreePositionTravel(bool hide, bool free, double milliseconds)
        {
            Assert.Equal(milliseconds, MotionTokens.Duration(hide, free));
        }

        [Theory]
        [InlineData(-188, 200, 0, 400, -188, 200)]
        [InlineData(988, 600, 600, 400, 388, 0)]
        [InlineData(-188, 0, 0, 200, -188, 0)]
        [InlineData(988, 800, 800, 200, 188, 0)]
        public void PanelMotionUsesOneFixedHostAcrossTheTravelPath(double current, double target,
            double hostLeft, double hostWidth, double fromOffset, double toOffset)
        {
            var plan = EdgeGeometry.PlanPanelMotion(current, target, 200, new Rect(0, 0, 1000, 800));

            Assert.Equal(hostLeft, plan.HostLeft);
            Assert.Equal(hostWidth, plan.HostWidth);
            Assert.Equal(fromOffset, plan.FromOffset);
            Assert.Equal(toOffset, plan.ToOffset);
        }

        [Fact]
        public void PanelPositionIncludesTheAnimatedOffsetWithinItsHost()
        {
            Assert.Equal(275, EdgeGeometry.PanelLeft(100, 175));
        }
    }
}
