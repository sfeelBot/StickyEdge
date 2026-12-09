using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace StickyEdge
{
    // Transparent layered window docked to the primary monitor's right edge.
    // Only Panel is painted; transparent pixels pass clicks to the desktop.
    // XAML subclasses use <local:EdgeWindow> as root; their content is moved into Panel.
    public abstract class EdgeWindow : Window
    {
        public const double StripWidth = 12;

        private readonly EdgeLogic _logic = new EdgeLogic();
        private readonly DispatcherTimer _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        private readonly TranslateTransform _slide = new TranslateTransform();
        private readonly Grid _root = new Grid();
        private readonly ContentPresenter _body = new ContentPresenter();
        private readonly double _panelWidth;
        private double _dragOffset;
        private ButtonBase? _pinButton;

        public FrameworkElement Panel { get; }
        public bool Pinned => _logic.Mode == EdgeMode.Pinned;
        public double Y => Top;

        // Raised when Y or Pinned changes (for persistence).
        public event EventHandler? LayoutChanged;

        protected EdgeWindow(double width, double y)
        {
            _panelWidth = width;
            AllowsTransparency = true;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = width;
            Left = SystemParameters.WorkArea.Right - width;
            Top = y;

            var strip = new Border { Width = StripWidth };
            strip.SetResourceReference(Border.BackgroundProperty, "StripBrush");
            DockPanel.SetDock(strip, Dock.Left);
            var dock = new DockPanel();
            dock.Children.Add(strip);
            dock.Children.Add(_body);
            var panel = new Border { Child = dock, RenderTransform = _slide };
            panel.SetResourceReference(Border.BackgroundProperty, "PanelBackground");
            Panel = panel;
            _root.Children.Add(panel);
            Content = _root;
            _slide.X = width - StripWidth;

            MouseEnter += (_, _) => { _hideTimer.Stop(); _logic.PointerEnter(); Apply(); };
            MouseLeave += (_, _) => { _logic.PointerLeave(); _hideTimer.Stop(); _hideTimer.Start(); };
            PreviewMouseDown += (_, e) =>
            {
                // A pin button toggles itself; auto-pinning first would make it undo the pin.
                if (_pinButton != null && e.OriginalSource is Visual v && _pinButton.IsAncestorOf(v)) return;
                bool was = Pinned;
                _logic.Click();
                if (Pinned != was) { Apply(); RaiseLayoutChanged(); }
            };
            IsKeyboardFocusWithinChanged += (_, e) =>
            {
                _logic.SetTextFocus((bool)e.NewValue);
                if (!(bool)e.NewValue) { _hideTimer.Stop(); _hideTimer.Start(); }
            };
            _hideTimer.Tick += (_, _) =>
            {
                _hideTimer.Stop();
                if (_logic.ShouldHide()) { _logic.Hide(); Apply(); }
            };
            SizeChanged += (_, _) => Top = ClampTop(Top);
        }

        public void TogglePin()
        {
            _logic.TogglePin();
            Apply();
            RaiseLayoutChanged();
            // Unpinned with the pointer already gone: start the normal hide countdown.
            if (!Pinned && !IsMouseOver) { _logic.PointerLeave(); _hideTimer.Stop(); _hideTimer.Start(); }
        }

        // Move XAML/child content into the sliding panel, keeping _root as the window content.
        protected override void OnContentChanged(object oldContent, object newContent)
        {
            base.OnContentChanged(oldContent, newContent);
            if (ReferenceEquals(newContent, _root)) return;
            Content = _root;
            _body.Content = newContent;
        }

        // Clicking this button toggles the pin (exempt from click-to-pin).
        protected void AttachPinButton(ButtonBase button)
        {
            _pinButton = button;
            button.Click += (_, _) => TogglePin();
        }

        // Dragging this element moves the window vertically only, clamped to WorkArea.
        protected void AttachDragHandle(UIElement handle)
        {
            handle.MouseLeftButtonDown += (_, e) =>
            {
                _dragOffset = e.GetPosition(this).Y;
                handle.CaptureMouse();
                e.Handled = true;
            };
            handle.MouseMove += (_, e) =>
            {
                if (!handle.IsMouseCaptured) return;
                Top = ClampTop(Top + e.GetPosition(this).Y - _dragOffset);
            };
            handle.MouseLeftButtonUp += (_, e) =>
            {
                if (!handle.IsMouseCaptured) return;
                handle.ReleaseMouseCapture();
                RaiseLayoutChanged();
            };
        }

        private double ClampTop(double top)
        {
            var wa = SystemParameters.WorkArea;
            return Math.Max(wa.Top, Math.Min(top, wa.Bottom - ActualHeight));
        }

        private void Apply()
        {
            double to = _logic.Mode == EdgeMode.Hidden ? _panelWidth - StripWidth : 0;
            var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(250))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            _slide.BeginAnimation(TranslateTransform.XProperty, anim);
        }

        private void RaiseLayoutChanged() => LayoutChanged?.Invoke(this, EventArgs.Empty);
    }
}
