using StickyEdge;
using Xunit;
using System.Windows;

namespace StickyEdge.Tests
{
    public class EdgeLogicTests
    {
        [Fact]
        public void Enter_ShowsFromHidden()
        {
            var e = new EdgeLogic();
            e.PointerEnter();
            Assert.Equal(EdgeMode.Shown, e.Mode);
        }

        [Fact]
        public void GeometrySnapsOnlyWithinFortyDip()
        {
            var wa = new Rect(0, 0, 1000, 800);
            var x = 35d;
            Assert.True(EdgeGeometry.TrySnap(ref x, wa, 200));
            Assert.Equal(0, x);
            x = 41;
            Assert.False(EdgeGeometry.TrySnap(ref x, wa, 200));
        }

        [Fact]
        public void GeometryClampsAndChoosesNearestSide()
        {
            var wa = new Rect(10, 20, 1000, 700);
            Assert.Equal(10, EdgeGeometry.ClampX(-50, wa, 200));
            Assert.Equal(EdgeSide.Left, EdgeGeometry.NearestSide(20, wa, 200));
            Assert.Equal(EdgeSide.Right, EdgeGeometry.NearestSide(700, wa, 200));
        }

        [Theory]
        [InlineData(200, 10, -188)]
        [InlineData(700, 810, 188)]
        public void HiddenStripTracksNearestEdgeWhileFreePositionIsRetained(double freeLeft, double dockLeft, double offset)
        {
            var workArea = new Rect(10, 20, 1000, 700);
            var side = EdgeGeometry.NearestSide(freeLeft, workArea, 200);
            Assert.Equal(dockLeft, EdgeGeometry.DockLeft(side, workArea, 200));
            Assert.Equal(offset, EdgeGeometry.HiddenOffset(side, 200, 12));
            Assert.Equal(freeLeft, EdgeGeometry.ClampX(freeLeft, workArea, 200));
        }

        [Fact]
        public void Leave_Hides_WhenShown()
        {
            var e = new EdgeLogic();
            e.PointerEnter();
            e.PointerLeave();
            Assert.True(e.ShouldHide());
        }

        [Fact]
        public void Click_DoesNotPin()
        {
            var e = new EdgeLogic();
            e.PointerEnter();
            e.Click();
            Assert.Equal(EdgeMode.Shown, e.Mode);
            e.PointerLeave();
            Assert.True(e.ShouldHide());
        }

        [Fact]
        public void TogglePin_Unpins()
        {
            var e = new EdgeLogic();
            e.PointerEnter();
            e.TogglePin();
            Assert.Equal(EdgeMode.Pinned, e.Mode);
            e.TogglePin();
            Assert.Equal(EdgeMode.Shown, e.Mode);
        }

        [Fact]
        public void TogglePin_PinsFromShown()
        {
            var e = new EdgeLogic();
            e.PointerEnter();
            e.TogglePin();
            Assert.Equal(EdgeMode.Pinned, e.Mode);
        }

        [Fact]
        public void TextFocus_BlocksHide()
        {
            var e = new EdgeLogic();
            e.PointerEnter();
            e.SetTextFocus(true);
            e.PointerLeave();
            Assert.False(e.ShouldHide());
        }

        [Fact]
        public void ReEnter_CancelsHide()
        {
            var e = new EdgeLogic();
            e.PointerEnter();
            e.PointerLeave();
            e.PointerEnter();
            Assert.False(e.ShouldHide());
        }

        [Fact]
        public void Hide_SetsHidden_AndClearsPointer()
        {
            var e = new EdgeLogic();
            e.PointerEnter();
            e.Hide();
            Assert.Equal(EdgeMode.Hidden, e.Mode);
            Assert.False(e.ShouldHide());
        }
    }
}
