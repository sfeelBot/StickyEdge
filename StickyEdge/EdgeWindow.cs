using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace StickyEdge
{
    // Transparent layered window that hides at either edge of its current monitor.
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
        internal static bool RevealOnClick { get; set; }
        private bool _allowClose;

        private readonly EdgeLogic _logic = new EdgeLogic();
        private readonly DispatcherTimer _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(HideDelayMs) };
        private readonly TranslateTransform _slide = new TranslateTransform();
        private readonly Grid _root = new Grid();
        private readonly DockPanel _panel = new DockPanel();
        private readonly ContentPresenter _body = new ContentPresenter();
        protected const double MinimumNoteWidth = 244;
        private const double MinimumNoteHeight = 132;
        private const double AutoNoteMaxHeight = 360;
        private double _preferredWidth;
        private double? _preferredHeight;
        private Thumb? _resizeGrip;
        private bool _dragging;
        private DesktopMonitor _monitor;
        private EdgeSide _side;
        private double _freeLeft;
        private Rect WorkArea => _monitor.WorkArea;
        private ButtonBase? _pinButton, _opacityButton;
        private readonly Border _grip;
        private readonly Border _strip, _bodyBox, _bodyEdge;
        private bool _returningToFreePosition;
        private Point? _pointerAtHide;
        private readonly ScaleTransform _gripScale = new ScaleTransform();


        public FrameworkElement Panel => _panel;
        public bool Pinned => _logic.Mode == EdgeMode.Pinned;
        public double Y => Top;
        public double X => _freeLeft;
        public EdgeSide Side => _side;
        public string MonitorName => _monitor.Name;

        // Raised when Y or Pinned changes (for persistence).
        public event EventHandler? LayoutChanged;

        protected EdgeWindow(double width, double x, double y, EdgeSide side = EdgeSide.Right, string? monitorName = null)
        {
            _preferredWidth = width;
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
            var displays = MonitorLayout.Read();
            bool legacyPosition = x == 0 && monitorName == null;
            _monitor = legacyPosition ? Array.Find(displays, display => display.Primary) :
                MonitorLayout.Select(displays, new Point(x + width / 2, y), monitorName);
            var wa = WorkArea;
            FitToMonitor();
            _freeLeft = legacyPosition ? EdgeGeometry.DockLeft(side, wa, _panel.Width) : EdgeGeometry.ClampX(x, wa, _panel.Width);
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
            _panel.RenderTransform = _slide;
            _panel.HorizontalAlignment = HorizontalAlignment.Left;
            _panel.Children.Add(_strip);
            _panel.Children.Add(_bodyBox);
            SetSide(legacyPosition ? side : EdgeGeometry.NearestSide(_freeLeft, wa, _panel.Width));
            _root.UseLayoutRounding = true; // crisp 12 DIP strip at 125%/150%
            _root.ClipToBounds = true;
            _root.Children.Add(_panel);
            UpdatePinLook();
            Content = _root;
            MovePanel(HiddenPanelLeft(wa), animate: false);

            MouseEnter += (_, _) => ShowFromPointer();
            AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, _) =>
            {
                if (RevealOnClick && _logic.Mode == EdgeMode.Hidden) ShowFromPointer(fromClick: true);
            }), true);
            AddHandler(PreviewMouseRightButtonDownEvent, new MouseButtonEventHandler((_, _) =>
            {
                ShowFromPointer(fromClick: true);
            }), true);
            AddHandler(ContextMenuService.ContextMenuClosingEvent, new ContextMenuEventHandler((_, _) => HideSoon()), true);
            MouseMove += (_, _) => { if (!RevealOnClick && _logic.Mode == EdgeMode.Hidden) ShowFromPointer(); };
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
                if (_logic.Mode != EdgeMode.Shown) return;
                // Capture and WPF hover state can stay stale while the pointer is over another HWND.
                if (GetAsyncKeyState(0x02) < 0 || Mouse.Captured is MenuBase or MenuItem ||
                    _returningToFreePosition || IsMouseCaptureWithin || KeepShown)
                {
                    _hideTimer.Start();
                    return;
                }
                var pointer = ReadCursorPosition();
                if (!IsMouseOver || !ContainsPointer(pointer)) _logic.PointerLeave();
                if (!_logic.ShouldHide())
                {
                    _hideTimer.Start();
                    return;
                }
                _pointerAtHide = pointer;
                _logic.Hide();
                Apply();
            };
            SizeChanged += (_, _) => { if (!_dragging) Top = ClampTop(Top); };

            // Work area changes (taskbar move, dock/undock, resolution, RDP): re-dock to the new edge.
            // Both events are static: unsubscribe on Closed or every closed window leaks.
            System.ComponentModel.PropertyChangedEventHandler onParams = (_, e) => { if (e.PropertyName == "WorkArea") Redock(); };
            EventHandler onDisplay = (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Redock));
            SystemParameters.StaticPropertyChanged += onParams;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += onDisplay;
            Closed += (_, _) =>
            {
                _hideTimer.Stop();
                SystemParameters.StaticPropertyChanged -= onParams;
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= onDisplay;
            };
        }

        private void ShowFromPointer(bool fromClick = false)
        {
            bool hidden = _logic.Mode == EdgeMode.Hidden;
            var pointer = ReadCursorPosition();
            if (!ContainsPointer(pointer)) return;
            // The strip can slide under a stationary cursor as the panel finishes hiding.
            if (hidden && !fromClick && _pointerAtHide == pointer) return;
            if (fromClick) _logic.Click();
            else _logic.PointerEnter(RevealOnClick);
            if (_logic.Mode == EdgeMode.Hidden) return;
            if (hidden) Apply();
            if (!Pinned) _hideTimer.Start();
        }

        private bool ContainsPointer(Point screenPoint)
        {
            var local = _panel.PointFromScreen(screenPoint);
            return local.X >= 0 && local.X < _panel.ActualWidth && local.Y >= 0 && local.Y < _panel.ActualHeight;
        }

        private void SetSide(EdgeSide side)
        {
            _side = side;
            bool left = side == EdgeSide.Left;
            DockPanel.SetDock(_strip, left ? Dock.Right : Dock.Left);
            _strip.BorderThickness = left ? new Thickness(0, 0, 1, 0) : new Thickness(1, 0, 0, 0);
            _strip.CornerRadius = left ? new CornerRadius(0, BodyRadius, BodyRadius, 0) : new CornerRadius(BodyRadius, 0, 0, BodyRadius);
            if (_resizeGrip != null)
            {
                _resizeGrip.HorizontalAlignment = left ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                _resizeGrip.Cursor = left ? Cursors.SizeNWSE : Cursors.SizeNESW;
                _resizeGrip.FlowDirection = left ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
            }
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
            if (_dragging) return;
            bool docked = IsDocked;
            var oldArea = WorkArea;
            var monitor = MonitorLayout.Select(MonitorLayout.Read(), new Point(_freeLeft + _panel.Width / 2, Top), MonitorName);
            if (monitor == _monitor) return;
            SettlePanel();
            _monitor = monitor;
            FitToMonitor();
            _freeLeft = docked ? EdgeGeometry.DockLeft(_side, WorkArea, _panel.Width) :
                EdgeGeometry.ClampX(WorkArea.Left + _freeLeft - oldArea.Left, WorkArea, _panel.Width);
            Top = ClampTop(WorkArea.Top + Top - oldArea.Top);
            SetSide(EdgeGeometry.NearestSide(_freeLeft, WorkArea, _panel.Width));
            MovePanel(_logic.Mode == EdgeMode.Hidden ? HiddenPanelLeft(WorkArea) : _freeLeft, animate: false);
        }

        private void FitToMonitor()
        {
            Width = Math.Min(_preferredWidth, WorkArea.Width);
            _panel.Width = Width;
            MaxHeight = _resizeGrip != null && !_preferredHeight.HasValue
                ? Math.Min(AutoNoteMaxHeight, WorkArea.Height)
                : WorkArea.Height;
            if (_preferredHeight is double height)
            {
                SizeToContent = SizeToContent.Manual;
                Height = Math.Min(height, MaxHeight);
            }
        }

        protected void EnableNoteResize(double? initialHeight, Action<double, double> rememberSize)
        {
            _preferredHeight = initialHeight is double height && double.IsFinite(height)
                ? Math.Max(MinimumNoteHeight, height) : null;
            _resizeGrip = new Thumb
            {
                Style = (Style)FindResource("NoteResizeGrip"),
                VerticalAlignment = VerticalAlignment.Bottom,
                ToolTip = "끌어서 메모 크기 조절"
            };
            System.Windows.Automation.AutomationProperties.SetName(_resizeGrip, "메모 크기 조절");
            var layer = new Grid();
            _bodyBox.Child = null;
            layer.Children.Add(_bodyEdge);
            layer.Children.Add(_resizeGrip);
            _bodyBox.Child = layer;
            FitToMonitor();
            SetSide(_side);
            MovePanel(HiddenPanelLeft(WorkArea), animate: false);

            Point pointer = default;
            Rect size = Rect.Empty;
            bool fromLeft = false;
            bool resized = false;
            bool restoreAutoHeight = false;
            _resizeGrip.DragStarted += (_, _) =>
            {
                var panelLeft = SettlePanel();
                _dragging = true;
                restoreAutoHeight = SizeToContent != SizeToContent.Manual;
                MaxHeight = WorkArea.Height;
                if (restoreAutoHeight)
                {
                    var currentHeight = Math.Max(ActualHeight, StripHeight);
                    SizeToContent = SizeToContent.Manual;
                    Height = currentHeight;
                }
                pointer = PointToScreen(Mouse.GetPosition(this));
                size = new Rect(panelLeft, Top, _panel.Width, Math.Max(ActualHeight, StripHeight));
                fromLeft = _side == EdgeSide.Right;
                resized = false;
            };
            _resizeGrip.DragDelta += (_, _) =>
            {
                var offset = (PointToScreen(Mouse.GetPosition(this)) - pointer) / MonitorLayout.Scale;
                var target = EdgeGeometry.ResizeNote(size, offset, WorkArea, fromLeft, MinimumNoteWidth, MinimumNoteHeight);
                if (!resized && Math.Abs(target.Width - size.Width) < 1 && Math.Abs(target.Height - size.Height) < 1) return;
                resized = true;
                _preferredWidth = target.Width;
                _preferredHeight = target.Height;
                _freeLeft = target.Left;
                _panel.Width = target.Width;
                ApplyWindowRect(target);
                _slide.X = 0;
            };
            _resizeGrip.DragCompleted += (_, _) =>
            {
                _dragging = false;
                if (resized)
                {
                    rememberSize(_panel.Width, Height);
                    RaiseLayoutChanged();
                }
                else if (restoreAutoHeight)
                {
                    SizeToContent = SizeToContent.Height;
                    ClearValue(HeightProperty);
                    MaxHeight = Math.Min(AutoNoteMaxHeight, WorkArea.Height);
                }
                if (!resized) Apply();
                HideSoon();
            };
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
        private const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect bounds);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int virtualKey);

        [StructLayout(LayoutKind.Sequential)]
        private struct CursorPoint { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        private Point ReadCursorPosition() => GetCursorPos(out var point)
            ? new Point(point.X, point.Y)
            : PointToScreen(Mouse.GetPosition(this));

        private void ApplyWindowRect(Rect bounds)
        {
            var pixels = EdgeGeometry.ToDeviceRect(bounds, MonitorLayout.Scale);
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || !SetWindowPos(hwnd, IntPtr.Zero, pixels.X, pixels.Y,
                    pixels.Width, pixels.Height, SWP_NOZORDER | SWP_NOACTIVATE))
            {
                Left = bounds.Left;
                Top = bounds.Top;
                Width = bounds.Width;
                Height = bounds.Height;
                return;
            }

            // Keep WPF's local values aligned after the single native position-and-size update.
            SetCurrentValue(LeftProperty, bounds.Left);
            SetCurrentValue(TopProperty, bounds.Top);
            SetCurrentValue(WidthProperty, bounds.Width);
            SetCurrentValue(HeightProperty, bounds.Height);
        }

        private void ApplyWindowHorizontal(double left, double width)
        {
            double scale = MonitorLayout.Scale;
            int x = (int)Math.Round(left * scale, MidpointRounding.AwayFromZero);
            int deviceWidth = (int)Math.Round(width * scale, MidpointRounding.AwayFromZero);
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var current) ||
                !SetWindowPos(hwnd, IntPtr.Zero, x, current.Top, deviceWidth, current.Bottom - current.Top,
                    SWP_NOZORDER | SWP_NOACTIVATE))
            {
                Left = left;
                Width = width;
                return;
            }

            SetCurrentValue(LeftProperty, left);
            SetCurrentValue(WidthProperty, width);
        }

        public void TogglePin()
        {
            _logic.TogglePin();
            Apply();
            RaiseLayoutChanged();
            HideSoon();
        }

        protected void RevealForEditing()
        {
            _logic.PointerEnter();
            Apply();
            Activate();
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
                var panelLeft = SettlePanel();
                pointerStart = PointToScreen(e.GetPosition(this));
                windowStart = new Point(panelLeft, Top);
                moved = false;
                if (handle.CaptureMouse()) e.Handled = true;
            };
            handle.MouseMove += (_, e) =>
            {
                if (!handle.IsMouseCaptured) return;
                var offset = PointToScreen(e.GetPosition(this)) - pointerStart;
                double scale = MonitorLayout.Scale;
                double dx = offset.X / scale, dy = offset.Y / scale;
                if (!moved && Math.Abs(dx) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(dy) < SystemParameters.MinimumVerticalDragDistance) return;
                moved = true;
                _dragging = true;
                MovePanel(windowStart.X + dx, animate: false);
                Top = windowStart.Y + dy;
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
                    _dragging = false;
                    var pointer = PointToScreen(Mouse.GetPosition(this));
                    double scale = MonitorLayout.Scale;
                    _monitor = MonitorLayout.Select(MonitorLayout.Read(), new Point(pointer.X / scale, pointer.Y / scale));
                    FitToMonitor();
                    var x = EdgeGeometry.ClampX(Left, WorkArea, _panel.Width);
                    EdgeGeometry.TrySnap(ref x, WorkArea, _panel.Width);
                    _freeLeft = x;
                    Top = ClampTop(Top);
                    SetSide(EdgeGeometry.NearestSide(x, WorkArea, _panel.Width));
                    MovePanel(x, animate: false);
                    RaiseLayoutChanged();
                }
                else Apply();
                HideSoon();
            };
        }

        private double ClampTop(double top)
        {
            double height = SizeToContent == SizeToContent.Manual ? Height : ActualHeight;
            return EdgeGeometry.ClampY(top, WorkArea, Math.Max(height, StripHeight));
        }

        private double HiddenPanelLeft(Rect workArea) =>
            EdgeGeometry.DockLeft(_side, workArea, _panel.Width) +
            EdgeGeometry.HiddenOffset(_side, _panel.Width, StripWidth);

        private bool IsDocked => Math.Abs(_freeLeft - EdgeGeometry.DockLeft(_side, WorkArea, _panel.Width)) < 0.5;

        private void PlacePanel(double panelLeft)
        {
            // Clip only the portion crossing the edge of the work area.
            double windowLeft = _dragging ? panelLeft : EdgeGeometry.ClampX(panelLeft, WorkArea, _panel.Width);
            _slide.X = panelLeft - windowLeft;
            ApplyWindowHorizontal(windowLeft, _panel.Width);
        }

        private double SettlePanel()
        {
            if (!double.IsFinite(Left)) return Left;
            double panelLeft = EdgeGeometry.PanelLeft(Left, _slide.X);
            _returningToFreePosition = false;
            _slide.BeginAnimation(TranslateTransform.XProperty, null);
            PlacePanel(panelLeft);
            return panelLeft;
        }

        private void MovePanel(double target, bool animate)
        {
            double current = SettlePanel();
            if (!double.IsFinite(current) || !animate || Math.Abs(current - target) < 0.5)
            {
                PlacePanel(target);
                return;
            }
            bool hide = _logic.Mode == EdgeMode.Hidden;
            bool free = !IsDocked;
            _returningToFreePosition = !hide && free;
            var plan = EdgeGeometry.PlanPanelMotion(current, target, _panel.Width, WorkArea);
            _slide.X = plan.FromOffset;
            ApplyWindowHorizontal(plan.HostLeft, plan.HostWidth);
            var motion = new DoubleAnimation(plan.FromOffset, plan.ToOffset,
                TimeSpan.FromMilliseconds(MotionTokens.Duration(hide, free)))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            };
            motion.Completed += (_, _) =>
            {
                PlacePanel(target);
                if (_returningToFreePosition)
                {
                    _returningToFreePosition = false;
                    HideSoon();
                }
            };
            _slide.BeginAnimation(TranslateTransform.XProperty, motion);
            _slide.X = plan.ToOffset;
        }

        private void Apply()
        {
            bool hide = _logic.Mode == EdgeMode.Hidden;
            MovePanel(hide ? HiddenPanelLeft(WorkArea) : _freeLeft,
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
