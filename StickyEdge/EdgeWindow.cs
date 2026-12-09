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
    // Transparent layered window that hides at either edge of the primary monitor.
    // Only Panel is painted; transparent pixels pass clicks to the desktop.
    // XAML subclasses use <local:EdgeWindow> as root; their content is moved into Panel.
    public abstract class EdgeWindow : Window
    {
        public const double StripWidth = 12;
        public const double StripHeight = 100;

        // The auto-hide delay is separate from the slide duration.
        private const int HideDelayMs = 120;
        private const double StateMs = 150;
        private const double BodyRadius = 8;

        // Window opacity steps (whole window, strip included); the opacity button cycles through them.
        private static readonly double[] OpacitySteps = { 1.0, 0.85, 0.7, 0.55, 0.95 };

        // Set before Application.Shutdown (tray exit, session end, crash) so OnClosing lets windows go.
        public static bool AppExiting { get; set; }
        private bool _allowClose;

        private readonly EdgeLogic _logic = new EdgeLogic();
        private readonly DispatcherTimer _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(HideDelayMs) };
        private readonly TranslateTransform _slide = new TranslateTransform();
        private readonly Grid _root = new Grid();
        private readonly ContentPresenter _body = new ContentPresenter();
        private readonly double _panelWidth;
        private EdgeSide _side;
        private double _freeLeft;
        private Rect _workArea;
        private ButtonBase? _pinButton, _opacityButton;
        private readonly Border _grip;
        private readonly Border _strip, _bodyBox, _bodyEdge;
        private bool _returningToFreePosition;
        private Point? _pointerAtHide;
        private static readonly DependencyProperty PanelLeftProperty = DependencyProperty.Register(
            "PanelLeft", typeof(double), typeof(EdgeWindow),
            new PropertyMetadata(0d, (element, e) => ((EdgeWindow)element).PositionPanel((double)e.NewValue)));
        private readonly ScaleTransform _gripScale = new ScaleTransform();


        public FrameworkElement Panel { get; }
        public bool Pinned => _logic.Mode == EdgeMode.Pinned;
        public double Y => Top;
        public double X => _freeLeft;
        public EdgeSide Side => _side;

        // Raised when Y or Pinned changes (for persistence).
        public event EventHandler? LayoutChanged;

        protected EdgeWindow(double width, double x, double y, EdgeSide side = EdgeSide.Right)
        {
            _panelWidth = width;
            _side = side;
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
            var wa = SystemParameters.WorkArea;
            _workArea = wa;
            _freeLeft = x == 0 ? EdgeGeometry.DockLeft(side, wa, width) : EdgeGeometry.ClampX(x, wa, width);
            Top = EdgeGeometry.ClampY(y, wa, StripHeight);

            SetResourceReference(FontFamilyProperty, "UiFont");
            SetResourceReference(FontSizeProperty, "FontSizeBody");
            SetResourceReference(ForegroundProperty, "InkBrush");

            // Grip on the strip: short and faint when unpinned, full when pinned.
            _grip = new Border
            {
                Width = 4, Height = 28, CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = _gripScale, RenderTransformOrigin = new Point(0.5, 0.5)
            };
            _grip.SetResourceReference(Border.BackgroundProperty, "StripGripBrush");
            // 1px dark outer edge (inside the 12 DIP) keeps light strips >= 3:1 against white windows.
            // Fixed height, shorter than App.SlotStep: strips of stacked windows never cover each other,
            // and below it the column is transparent (click-through) even though the window is taller.
            _strip = new Border
            {
                Width = StripWidth, Height = StripHeight, VerticalAlignment = VerticalAlignment.Top,
                Child = _grip
            };
            _strip.SetResourceReference(Border.BackgroundProperty, "StripBrush");
            _strip.SetResourceReference(Border.BorderBrushProperty, "StripEdgeBrush");
            // Background and edge paint the body only, never the strip column.
            // No DropShadowEffect: in a layered window its pixels would widen the hit-testable strip.
            // The edge is drawn over the fill (inner Border), so the body's colored area spans the same
            // rows as the strip instead of ending 1px short at the top and bottom.
            _bodyEdge = new Border { Child = _body, BorderThickness = new Thickness(0, 1, 0, 1) };
            _bodyEdge.SetResourceReference(Border.BorderBrushProperty, "PanelEdgeBrush");
            _bodyBox = new Border { Child = _bodyEdge };
            _bodyBox.SetResourceReference(Border.BackgroundProperty, "PanelBackground");
            _bodyBox.SizeChanged += (_, _) => UpdateBodyCorners();
            var panel = new DockPanel { RenderTransform = _slide };
            panel.Children.Add(_strip);
            panel.Children.Add(_bodyBox);
            Panel = panel;
            SetSide(x == 0 ? side : EdgeGeometry.NearestSide(_freeLeft, wa, width));
            _root.UseLayoutRounding = true; // crisp 12 DIP strip at 125%/150%
            _root.ClipToBounds = true;
            _root.Children.Add(panel);
            UpdatePinLook();
            Content = _root;
            MovePanel(HiddenPanelLeft(wa), animate: false);

            MouseEnter += (_, _) => ShowOnHover();
            MouseMove += (_, _) => { if (_logic.Mode == EdgeMode.Hidden) ShowOnHover(); };
            MouseLeave += (_, _) => { _logic.PointerLeave(); _hideTimer.Stop(); _hideTimer.Start(); };
            // Only a text box with focus keeps the panel open; buttons, checkboxes etc. do not.
            // Got/Lost (not IsKeyboardFocusWithinChanged) so moves between children inside the window are seen too.
            KeyboardFocusChangedEventHandler onFocus = (_, _) =>
            {
                bool text = IsKeyboardFocusWithin && Keyboard.FocusedElement is TextBoxBase;
                _logic.SetTextFocus(text);
                if (!text) { _hideTimer.Stop(); _hideTimer.Start(); }
            };
            GotKeyboardFocus += onFocus;
            LostKeyboardFocus += onFocus;
            _hideTimer.Tick += (_, _) =>
            {
                _hideTimer.Stop();
                if (_returningToFreePosition || IsMouseCaptureWithin || !_logic.ShouldHide() || KeepShown) return;
                _pointerAtHide = PointToScreen(Mouse.GetPosition(this));
                _logic.Hide();
                Apply();
            };
            SizeChanged += (_, _) => Top = ClampTop(Top);

            // Work area changes (taskbar move, dock/undock, resolution, RDP): re-dock to the new edge.
            // Both events are static: unsubscribe on Closed or every closed window leaks.
            System.ComponentModel.PropertyChangedEventHandler onParams = (_, e) => { if (e.PropertyName == "WorkArea") Redock(); };
            EventHandler onDisplay = (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Redock));
            SystemParameters.StaticPropertyChanged += onParams;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += onDisplay;
            Closed += (_, _) =>
            {
                SystemParameters.StaticPropertyChanged -= onParams;
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= onDisplay;
            };
        }

        private void ShowOnHover()
        {
            bool hidden = _logic.Mode == EdgeMode.Hidden;
            // The strip can slide under a stationary cursor as the panel finishes hiding.
            if (hidden && _pointerAtHide == PointToScreen(Mouse.GetPosition(this))) return;
            _hideTimer.Stop();
            _logic.PointerEnter();
            if (hidden) Apply();
        }

        private void SetSide(EdgeSide side)
        {
            _side = side;
            bool left = side == EdgeSide.Left;
            DockPanel.SetDock(_strip, left ? Dock.Right : Dock.Left);
            _strip.BorderThickness = left ? new Thickness(0, 0, 1, 0) : new Thickness(1, 0, 0, 0);
            _strip.CornerRadius = left ? new CornerRadius(0, BodyRadius, BodyRadius, 0) : new CornerRadius(BodyRadius, 0, 0, BodyRadius);
            UpdateBodyCorners();
        }

        private void UpdateBodyCorners()
        {
            // Keep the short body's corner flush with the strip.
            var radius = Math.Clamp(_bodyBox.ActualHeight - StripHeight, 0, BodyRadius);
            var corners = _side == EdgeSide.Left
                ? new CornerRadius(0, 0, radius, 0)
                : new CornerRadius(0, 0, 0, radius);
            _bodyBox.CornerRadius = corners;
            _bodyEdge.CornerRadius = corners;
        }

        private void Redock()
        {
            var wa = SystemParameters.WorkArea;
            _freeLeft = IsDocked
                ? EdgeGeometry.DockLeft(_side, wa, _panelWidth)
                : EdgeGeometry.ClampX(_freeLeft, wa, _panelWidth);
            _workArea = wa;
            SetSide(EdgeGeometry.NearestSide(_freeLeft, wa, _panelWidth));
            MovePanel(_logic.Mode == EdgeMode.Hidden ? HiddenPanelLeft(wa) : _freeLeft, animate: false);
            Top = ClampTop(Top);
        }

        // Alt+F4 / WM_CLOSE would destroy a note with no way back: only ForceClose or app exit close.
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_allowClose && !AppExiting) e.Cancel = true;
            base.OnClosing(e);
        }

        public void ForceClose()
        {
            _allowClose = true;
            Close();
        }

        // Tool window: kept out of Alt+Tab / Task View. No WS_EX_NOACTIVATE: text boxes need focus.
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW);
        }

        private const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80;
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        public void TogglePin()
        {
            _logic.TogglePin();
            Apply();
            RaiseLayoutChanged();
            HideSoon();
        }

        // Subclasses veto auto-hide while this is true (e.g. a ComboBox drop-down is open:
        // its popup is a separate window, so the pointer "leaves" while still using it).
        protected virtual bool KeepShown => false;

        // Not pinned and the pointer already gone: start the normal hide countdown.
        protected void HideSoon()
        {
            if (Pinned || IsMouseOver) return;
            _logic.PointerLeave();
            _hideTimer.Stop();
            _hideTimer.Start();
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
            UpdatePinLook();
        }

        // Dragging moves the free-position panel in both axes and snaps near either edge.
        protected void AttachDragHandle(UIElement handle)
        {
            Point pointerStart = default;
            Point windowStart = default;
            bool moved = false;
            handle.MouseLeftButtonDown += (_, e) =>
            {
                pointerStart = PointToScreen(e.GetPosition(this));
                windowStart = new Point(Left, Top);
                moved = false;
                if (handle.CaptureMouse()) e.Handled = true;
            };
            handle.MouseMove += (_, e) =>
            {
                if (!handle.IsMouseCaptured) return;
                var offset = PointToScreen(e.GetPosition(this)) - pointerStart;
                var dpi = VisualTreeHelper.GetDpi(this);
                double dx = offset.X / dpi.DpiScaleX, dy = offset.Y / dpi.DpiScaleY;
                if (!moved && Math.Abs(dx) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(dy) < SystemParameters.MinimumVerticalDragDistance) return;
                moved = true;
                MovePanel(EdgeGeometry.ClampX(windowStart.X + dx, _workArea, _panelWidth), animate: false);
                Top = ClampTop(windowStart.Y + dy);
            };
            handle.MouseLeftButtonUp += (_, e) =>
            {
                if (!handle.IsMouseCaptured) return;
                handle.ReleaseMouseCapture();
                e.Handled = true;
            };
            handle.LostMouseCapture += (_, e) =>
            {
                if (!ReferenceEquals(e.OriginalSource, handle)) return;
                if (moved)
                {
                    moved = false;
                    var x = Left;
                    EdgeGeometry.TrySnap(ref x, _workArea, _panelWidth);
                    _freeLeft = x;
                    SetSide(EdgeGeometry.NearestSide(x, _workArea, _panelWidth));
                    MovePanel(x, animate: false);
                    RaiseLayoutChanged();
                }
                HideSoon();
            };
        }

        private double ClampTop(double top)
        {
            var wa = SystemParameters.WorkArea;
            return EdgeGeometry.ClampY(top, wa, Math.Max(ActualHeight, StripHeight));
        }

        private double HiddenPanelLeft(Rect workArea) =>
            EdgeGeometry.DockLeft(_side, workArea, _panelWidth) +
            EdgeGeometry.HiddenOffset(_side, _panelWidth, StripWidth);

        private bool IsDocked => Math.Abs(_freeLeft - EdgeGeometry.DockLeft(_side, _workArea, _panelWidth)) < 0.5;

        private void PositionPanel(double panelLeft)
        {
            // Clip only the portion crossing the edge of the work area.
            double windowLeft = EdgeGeometry.ClampX(panelLeft, _workArea, _panelWidth);
            if (Left != windowLeft) Left = windowLeft;
            _slide.X = panelLeft - windowLeft;
        }

        private void MovePanel(double target, bool animate)
        {
            double current = Left + _slide.X;
            BeginAnimation(PanelLeftProperty, null);
            _returningToFreePosition = false;
            if (!animate || Math.Abs(current - target) < 0.5)
            {
                SetValue(PanelLeftProperty, target);
                PositionPanel(target);
                return;
            }
            bool hide = _logic.Mode == EdgeMode.Hidden;
            bool free = !IsDocked;
            _returningToFreePosition = !hide && free;
            var motion = new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(MotionTokens.Duration(hide, free)))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            };
            if (_returningToFreePosition)
            {
                motion.Completed += (_, _) =>
                {
                    _returningToFreePosition = false;
                    HideSoon();
                };
            }
            BeginAnimation(PanelLeftProperty, motion);
            SetValue(PanelLeftProperty, target);
        }

        private void Apply()
        {
            bool hide = _logic.Mode == EdgeMode.Hidden;
            MovePanel(hide ? HiddenPanelLeft(_workArea) : _freeLeft,
                animate: SystemParameters.ClientAreaAnimation);
            UpdatePinLook();
        }

        // One value for the whole layered window, strip included (never 0: alpha 0 is click-through).
        public double WindowOpacity
        {
            get => Opacity;
            set
            {
                Opacity = Store.ClampOpacity(value);
                if (_opacityButton != null)
                {
                    var percentage = $"{Math.Round(Opacity * 100)}%";
                    var label = $"투명도 {percentage}";
                    _opacityButton.Content = percentage;
                    _opacityButton.ToolTip = $"{label} · 클릭하여 변경";
                    System.Windows.Automation.AutomationProperties.SetName(_opacityButton, label);
                }
            }
        }

        // Each click lowers opacity to the next step, then cycles back to fully opaque.
        protected void AttachOpacityButton(ButtonBase button)
        {
            _opacityButton = button;
            button.Click += (_, _) =>
            {
                double next = 1.0;
                foreach (var s in OpacitySteps) if (s < Opacity - 0.001) { next = s; break; }
                WindowOpacity = next;
                RaiseLayoutChanged();
            };
            WindowOpacity = Opacity;
        }

        // Pin state: filled vs outline pin glyph, and the strip grip grows and brightens.
        private void UpdatePinLook()
        {
            _gripScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(Pinned ? 1 : 0.55, TimeSpan.FromMilliseconds(StateMs)));
            _grip.BeginAnimation(OpacityProperty, new DoubleAnimation(Pinned ? 1 : 0.6, TimeSpan.FromMilliseconds(StateMs)));
            if (_pinButton is ContentControl pin)
            {
                pin.Content = Pinned ? "" : "";
                pin.ToolTip = Pinned ? "고정 해제" : "고정";
                pin.SetResourceReference(ForegroundProperty, Pinned ? "InkBrush" : "InkMutedBrush");
            }
        }

        private void RaiseLayoutChanged() => LayoutChanged?.Invoke(this, EventArgs.Empty);
    }
}
