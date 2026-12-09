using StickyEdge;
using Xunit;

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
    }
}
