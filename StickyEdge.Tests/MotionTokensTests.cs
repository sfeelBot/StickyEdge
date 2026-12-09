using StickyEdge;
using Xunit;

namespace StickyEdge.Tests
{
    public class MotionTokensTests
    {
        [Fact]
        public void AppleMotion_UsesRequestedDurationsAndSubtleOvershoot()
        {
            Assert.Equal(420, MotionTokens.ShowMilliseconds);
            Assert.Equal(220, MotionTokens.HideMilliseconds);
            Assert.InRange(MotionTokens.ShowOvershoot, 0.02, 0.05);
            Assert.InRange(MotionTokens.HideOvershoot, 0.01, 0.04);
        }

        [Fact]
        public void CurveSamples_ReturnToStableEndpoints()
        {
            Assert.Equal(0, MotionTokens.SampleShow(0));
            Assert.InRange(MotionTokens.SampleShow(1), 0.999, 1.001);
            Assert.True(MotionTokens.SampleShow(0.8) > 1);
            Assert.Equal(0, MotionTokens.SampleHide(0));
            Assert.InRange(MotionTokens.SampleHide(1), 0.999, 1.001);
            Assert.True(MotionTokens.SampleHide(0.82) > 1);
        }
    }
}
