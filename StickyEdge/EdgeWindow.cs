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
        public const double StripHeight = 100;

        // Auto-hide timing: the delay remains separate from the Apple-like enter/exit motion.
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
        private readonly ScaleTransform _panelScale = new ScaleTransform(1, 1);
        private readonly TranslateTransform _bodySlide = new TranslateTransform();
        private readonly Grid _root = new Grid();
        private readonly ContentPresenter _body = new ContentPresenter();
        private readonly double _panelWidth;
        private double _dragOffsetX, _dragOffsetY;
        private EdgeSide _side;
        private double _freeLeft;
        private ButtonBase? _pinButton, _opacityButton;
        private readonly Border _grip;
        private readonly ScaleTransform _gripScale = new ScaleTransform();

        private static readonly ElasticEase Spring = new ElasticEase { Oscillations = 1, Springiness = 7 };

        public FrameworkElement Panel { get; }
        public bool Pinned => _logic.Mode == EdgeMode.Pinned;
        public double Y => Top;
        public double X => Left;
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
            Left = x == 0 ? (side == EdgeSide.Right ? wa.Right - width : wa.Left) : EdgeGeometry.ClampX(x, wa, width);
            _freeLeft = Left;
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
            var strip = new Border
            {
                Width = StripWidth, Height = StripHeight, VerticalAlignment = VerticalAlignment.Top,
                Child = _grip, BorderThickness = new Thickness(1, 0, 0, 0)
            };
            strip.SetResourceReference(Border.BackgroundProperty, "StripBrush");
            strip.SetResourceReference(Border.BorderBrushProperty, "StripEdgeBrush");
            strip.SetResourceReference(Border.CornerRadiusProperty, "StripRadius");
            DockPanel.SetDock(strip, Dock.Left);
            // Background and edge paint the body only, never the strip column.
            // No DropShadowEffect: in a layered window its pixels would widen the hit-testable strip.
            // The edge is drawn over the fill (inner Border), so the body's colored area spans the same
            // rows as the strip instead of ending 1px short at the top and bottom.
            var bodyEdge = new Border { Child = _body, BorderThickness = new Thickness(0, 1, 0, 1) };
            bodyEdge.SetResourceReference(Border.BorderBrushProperty, "PanelEdgeBrush");
            var bodyBox = new Border { Child = bodyEdge, RenderTransform = _bodySlide };
            bodyBox.SetResourceReference(Border.BackgroundProperty, "PanelBackground");
            // Round the body's bottom-left corner only where nothing is beside it. A short body (empty
            // checklist) ends level with the 100 DIP strip; a full radius there cut a notch next to the
            // strip and left the strip's square corner sticking out below the body.
            bodyBox.SizeChanged += (_, e) =>
            {
                var r = new CornerRadius(0, 0, 0, Math.Clamp(e.NewSize.Height - StripHeight, 0, BodyRadius));
                bodyBox.CornerRadius = r;
                bodyEdge.CornerRadius = r;
            };
            var panel = new DockPanel
            {
                RenderTransform = new TransformGroup { Children = { _slide, _panelScale } },
                RenderTransformOrigin = side == EdgeSide.Right ? new Point(1, 0.5) : new Point(0, 0.5)
            };
            panel.Children.Add(strip);
            panel.Children.Add(bodyBox);
            Panel = panel;
            _root.UseLayoutRounding = true; // crisp 12 DIP strip at 125%/150%
            _root.Children.Add(panel);
            UpdatePinLook();
            Content = _root;
            _slide.X = side == EdgeSide.Right ? width - StripWidth : 0;

            MouseEnter += (_, _) => { _hideTimer.Stop(); _logic.PointerEnter(); Apply(); };
            MouseLeave += (_, _) => { _logic.PointerLeave(); _hideTimer.Stop(); _hideTimer.Start(); };
            PreviewMouseDown += (_, e) =>
            {
                // A pin button toggles itself; auto-pinning first would make it undo the pin.
                if (_pinButton != null && e.OriginalSource is Visual v && _pinButton.IsAncestorOf(v)) return;
            };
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
                if (_logic.ShouldHide() && !KeepShown) { _logic.Hide(); Apply(); }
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

        private void Redock()
        {
            var wa = SystemParameters.WorkArea;
            if (_logic.Mode == EdgeMode.Hidden) Left = _side == EdgeSide.Right ? wa.Right - _panelWidth : wa.Left;
            else Left = EdgeGeometry.ClampX(_freeLeft, wa, _panelWidth);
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
            handle.MouseLeftButtonDown += (_, e) =>
            {
                _dragOffsetX = e.GetPosition(this).X; _dragOffsetY = e.GetPosition(this).Y;
                handle.CaptureMouse();
                e.Handled = true;
            };
            handle.MouseMove += (_, e) =>
            {
                if (!handle.IsMouseCaptured) return;
                var p = e.GetPosition(this);
                var wa = SystemParameters.WorkArea;
                Left = EdgeGeometry.ClampX(Left + p.X - _dragOffsetX, wa, _panelWidth);
                Top = EdgeGeometry.ClampY(Top + p.Y - _dragOffsetY, wa, ActualHeight);
            };
            handle.MouseLeftButtonUp += (_, e) =>
            {
                if (!handle.IsMouseCaptured) return;
                handle.ReleaseMouseCapture();
                var wa = SystemParameters.WorkArea;
                var x = Left;
                if (EdgeGeometry.TrySnap(ref x, wa, _panelWidth))
                {
                    Left = x;
                    _side = x <= wa.Left ? EdgeSide.Left : EdgeSide.Right;
                    _slide.X = 0;
                    _bodySlide.X = 0;
                }
                _freeLeft = Left;
                RaiseLayoutChanged();
            };
        }

        private double ClampTop(double top)
        {
            var wa = SystemParameters.WorkArea;
            return EdgeGeometry.ClampY(top, wa, Math.Max(ActualHeight, StripHeight));
        }

        private void Apply()
        {
            // BeginAnimation replaces any running motion from its current value, so re-entry reverses cleanly.
            bool hide = _logic.Mode == EdgeMode.Hidden;
            bool reduced = !SystemParameters.ClientAreaAnimation;
            if (reduced)
            {
                if (_side == EdgeSide.Right) _slide.X = hide ? _panelWidth - StripWidth : 0;
                else _bodySlide.X = hide ? -_panelWidth : 0;
                _panelScale.ScaleX = 1;
                _panelScale.ScaleY = 1;
                _body.Opacity = hide ? 0.92 : 1;
                UpdatePinLook();
                return;
            }
            var duration = TimeSpan.FromMilliseconds(reduced ? MotionTokens.ReducedMilliseconds :
                (hide ? MotionTokens.HideMilliseconds : MotionTokens.ShowMilliseconds));
            var slideTo = _side == EdgeSide.Right
                ? (hide ? _panelWidth - StripWidth : 0)
                : (hide ? -_panelWidth : 0);
            var slide = new DoubleAnimation(slideTo, duration)
            {
                EasingFunction = reduced ? null : Spring,
                FillBehavior = FillBehavior.HoldEnd
            };
            var scale = new DoubleAnimation(hide ? MotionTokens.HideScale : 1, duration)
            {
                EasingFunction = reduced ? null : Spring,
                FillBehavior = FillBehavior.HoldEnd
            };
            if (_side == EdgeSide.Right)
            {
                _slide.BeginAnimation(TranslateTransform.XProperty, slide);
            }
            else
            {
                _bodySlide.BeginAnimation(TranslateTransform.XProperty, slide);
            }
            _panelScale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
            _panelScale.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
            _body.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(hide ? 0.92 : 1, duration)
            {
                EasingFunction = Spring,
                FillBehavior = FillBehavior.HoldEnd
            });
            UpdatePinLook();
        }

        // One value for the whole layered window, strip included (never 0: alpha 0 is click-through).
        public double WindowOpacity
        {
            get => Opacity;
            set
            {
                Opacity = Store.ClampOpacity(value);
                if (_opacityButton != null) _opacityButton.ToolTip = $"투명도 {Math.Round(Opacity * 100)}%";
            }
        }

        // Each click steps 100 -> 85 -> 70 -> 55 -> 40 -> 100% and raises LayoutChanged (persistence).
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
