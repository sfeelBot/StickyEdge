using StickyEdge;
using Xunit;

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
