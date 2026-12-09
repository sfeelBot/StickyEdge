namespace StickyEdge
{
    public enum EdgeMode { Hidden, Shown, Pinned }

    public class EdgeLogic
    {
        private bool _pointerInside;

        public EdgeMode Mode { get; private set; } = EdgeMode.Hidden;
        public bool TextFocused { get; private set; }

        public void PointerEnter()
        {
            _pointerInside = true;
            if (Mode == EdgeMode.Hidden) Mode = EdgeMode.Shown;
        }

        public void PointerLeave() => _pointerInside = false;

        public void Click()
        {
            if (Mode == EdgeMode.Shown) Mode = EdgeMode.Pinned;
        }

        public void TogglePin() =>
            Mode = Mode == EdgeMode.Pinned ? EdgeMode.Shown : EdgeMode.Pinned;

        public void Hide()
        {
            Mode = EdgeMode.Hidden;
            _pointerInside = false;
        }

        public void SetTextFocus(bool focused) => TextFocused = focused;

        // Caller checks this 300ms after PointerLeave.
        public bool ShouldHide() => Mode == EdgeMode.Shown && !_pointerInside && !TextFocused;
    }
}
