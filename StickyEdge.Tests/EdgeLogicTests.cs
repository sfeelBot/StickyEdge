using StickyEdge;
using Xunit;
using System.Windows;

namespace StickyEdge.Tests
{
    public class EdgeLogicTests
    {
        [Fact]
        public void DisplaySelectionSupportsNegativeAndStackedCoordinates()
        {
            var primary = new DesktopMonitor("primary", new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1032), true);
            var left = new DesktopMonitor("left", new Rect(-1280, 0, 1280, 1024), new Rect(-1280, 0, 1280, 984), false);
            var upper = new DesktopMonitor("upper", new Rect(0, -900, 1600, 900), new Rect(0, -900, 1600, 860), false);
            var right = new DesktopMonitor("right", new Rect(1920, 0, 1600, 900), new Rect(1920, 0, 1600, 860), false);
            DesktopMonitor[] monitors = { primary, left, upper, right };

            Assert.Equal(left, MonitorLayout.Select(monitors, new Point(-60, 500)));
            Assert.Equal(upper, MonitorLayout.Select(monitors, new Point(0, -30)));
            Assert.Equal(right, MonitorLayout.Select(monitors, new Point(1920, 40)));
            Assert.Equal(upper, MonitorLayout.Select(monitors, new Point(0, 0), "upper"));
            Assert.Equal(primary, MonitorLayout.Select(new[] { primary }, new Point(-1000, 500), "left"));
            Assert.Equal(-260, EdgeGeometry.DockLeft(EdgeSide.Right, left.WorkArea, 260));
            Assert.Equal(1920, EdgeGeometry.DockLeft(EdgeSide.Left, right.WorkArea, 260));
            Assert.Equal(-900, EdgeGeometry.ClampY(-920, upper.WorkArea, 160));
        }

        [Theory]
        [InlineData(false, 1000, 220)]
        [InlineData(true, 1100, 120)]
        public void NoteResizeKeepsStationaryEdgeAndFitsWorkArea(bool fromLeft, double expectedLeft, double expectedWidth)
        {
            var size = EdgeGeometry.ResizeNote(new Rect(1000, 100, 220, 200), new Vector(100, 800),
                new Rect(0, 0, 1220, 600), fromLeft, 110, 132);
            Assert.Equal(expectedLeft, size.Left);
            Assert.Equal(expectedWidth, size.Width);
            Assert.Equal(500, size.Height);
        }

        [Fact]
        public void WindowRectangleConvertsToDevicePixelsAsOneUnit()
        {
            var pixels = EdgeGeometry.ToDeviceRect(new Rect(-10.25, 20.25, 244.5, 132.5), 1.5);

            Assert.Equal(-15, pixels.X);
            Assert.Equal(30, pixels.Y);
            Assert.Equal(367, pixels.Width);
            Assert.Equal(199, pixels.Height);
        }

        [Theory]
        [InlineData(false, EdgeMode.Shown)]
        [InlineData(true, EdgeMode.Hidden)]
        public void Enter_RevealsOnlyInHoverMode(bool revealOnClick, EdgeMode expected)
        {
            var e = new EdgeLogic();
            e.PointerEnter(revealOnClick);
            Assert.Equal(expected, e.Mode);
        }

        [Fact]
        public void Click_RevealsInClickMode()
        {
            var e = new EdgeLogic();
            e.PointerEnter(revealOnClick: true);
            e.Click();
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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ReEnter_CancelsHide(bool revealOnClick)
        {
            var e = new EdgeLogic();
            e.Click();
            e.PointerLeave();
            Assert.True(e.ShouldHide());
            e.PointerEnter(revealOnClick);
            Assert.Equal(EdgeMode.Shown, e.Mode);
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
