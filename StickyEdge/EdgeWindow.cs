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

        // Set before Application.Shutdown (tray exit, session end, crash) so OnClosing lets windows go.
        public static bool AppExiting { get; set; }
        private bool _allowClose;

        private readonly EdgeLogic _logic = new EdgeLogic();
        private readonly DispatcherTimer _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        private readonly TranslateTransform _slide = new TranslateTransform();
        private readonly Grid _root = new Grid();
        private readonly ContentPresenter _body = new ContentPresenter();
        private readonly double _panelWidth;
        private double _dragOffset;
        private ButtonBase? _pinButton;
        private readonly Border _grip;
        private readonly ScaleTransform _gripScale = new ScaleTransform();

        // Motion tokens (ecc:motion-foundations): slide uses the "smooth" ease-out curve.
        private static readonly KeySpline SmoothOut = new KeySpline(0.22, 1, 0.36, 1);
        private const double SlideMs = 250, StateMs = 150;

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
            Top = Math.Max(SystemParameters.WorkArea.Top, Math.Min(y, SystemParameters.WorkArea.Bottom - StripWidth));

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
            var bodyBox = new Border { Child = _body, BorderThickness = new Thickness(0, 1, 0, 1), CornerRadius = new CornerRadius(0, 0, 0, 8) };
            bodyBox.SetResourceReference(Border.BackgroundProperty, "PanelBackground");
            bodyBox.SetResourceReference(Border.BorderBrushProperty, "PanelEdgeBrush");
            var panel = new DockPanel { RenderTransform = _slide };
            panel.Children.Add(strip);
            panel.Children.Add(bodyBox);
            Panel = panel;
            _root.UseLayoutRounding = true; // crisp 12 DIP strip at 125%/150%
            _root.Children.Add(panel);
            UpdatePinLook();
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
            Left = SystemParameters.WorkArea.Right - _panelWidth;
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
            _slide.BeginAnimation(TranslateTransform.XProperty, Ease(to, SlideMs));
            UpdatePinLook();
        }

        // Windows "Show animations" off = reduced motion: jump instead of sliding.
        private static AnimationTimeline Ease(double to, double ms)
        {
            var d = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? ms : 0);
            var anim = new DoubleAnimationUsingKeyFrames();
            anim.KeyFrames.Add(new SplineDoubleKeyFrame(to, KeyTime.FromTimeSpan(d), SmoothOut));
            return anim;
        }

        // Pin state: filled vs outline pin glyph, and the strip grip grows and brightens.
        private void UpdatePinLook()
        {
            _gripScale.BeginAnimation(ScaleTransform.ScaleYProperty, Ease(Pinned ? 1 : 0.55, StateMs));
            _grip.BeginAnimation(OpacityProperty, Ease(Pinned ? 1 : 0.6, StateMs));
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
