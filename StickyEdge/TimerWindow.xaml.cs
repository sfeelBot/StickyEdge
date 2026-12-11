using System;
using System.Globalization;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace StickyEdge
{
    public partial class TimerWindow : EdgeWindow
    {
        public const double WidgetWidth = 240;
        private readonly TimerData _data; private readonly TimerModel _timer = new(); private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(50) }; private bool _alerted;
        public TimerWindow(TimerData data) : base(WidgetWidth, data.X, data.Y, data.Side, data.MonitorName)
        {
            InitializeComponent(); _data = data; if (data.Pinned) TogglePin(); WindowOpacity = data.Opacity;
            LayoutChanged += (_, _) => { _data.X = X; _data.Y = Y; _data.Side = Side; _data.MonitorName = MonitorName; _data.Pinned = Pinned; _data.Opacity = WindowOpacity; App.SaveSoon(); };
            AttachDragHandle(Header); AttachPinButton(PinButton); AttachOpacityButton(OpacityButton); CloseButton.Click += (_, _) => App.SetWidgetEnabled("timer", false);
            _timer.SetDuration(TimeSpan.FromSeconds(Math.Clamp(data.Seconds, 1, 5999))); DurationBox.Text = Format(_timer.Duration);
            DurationBox.TextChanged += (_, _) => DurationError.Visibility = Visibility.Collapsed;
            SetButton.Click += (_, _) => ApplyInput(resetDuration: true);
            OneButton.Click += (_, _) => SetPreset(60);
            FiveButton.Click += (_, _) => SetPreset(300);
            TenButton.Click += (_, _) => SetPreset(600);
            StartButton.Click += (_, _) =>
            {
                if (_timer.Running) _timer.Pause();
                else
                {
                    if (!ApplyInput(resetDuration: false)) return;
                    _timer.Start();
                    _alerted = false;
                }
                Refresh();
            };
            ResetButton.Click += (_, _) => { _timer.Reset(); _alerted = false; Refresh(); };
            _tick.Tick += (_, _) => { Refresh(); if (_timer.Finished && !_alerted) Alert(); }; _tick.Start(); Closed += (_, _) => _tick.Stop(); Refresh();
        }
        protected override bool KeepShown => DurationBox.IsKeyboardFocusWithin;
        private void SetPreset(int seconds)
        {
            _timer.SetDuration(TimeSpan.FromSeconds(seconds));
            DurationBox.Text = Format(_timer.Duration);
            _data.Seconds = seconds;
            _alerted = false;
            DurationError.Visibility = Visibility.Collapsed;
            Refresh();
            App.SaveSoon();
        }
        private bool ApplyInput(bool resetDuration)
        {
            string[] parts = DurationBox.Text.Split(':');
            if (parts.Length != 2 || parts[0].Length is < 1 or > 2 || parts[1].Length != 2 ||
                !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) ||
                minutes > 99 || seconds > 59 || minutes + seconds == 0)
            {
                DurationError.Visibility = Visibility.Visible;
                return false;
            }

            int totalSeconds = minutes * 60 + seconds;
            if (resetDuration || totalSeconds != _timer.Duration.TotalSeconds) SetPreset(totalSeconds);
            return true;
        }
        private void Alert()
        {
            _alerted = true; for (var i = 0; i < 3; i++) SystemSounds.Exclamation.Play(); App.ShowTimerFinished(); if (!Pinned) TogglePin();
        }
        private void Refresh()
        {
            TimerText.Text = Format(_timer.Remaining);
            string label = _timer.Running ? "일시정지" : "시작";
            if (!Equals(StartButton.Content, label)) StartButton.Content = label;
        }

        private static string Format(TimeSpan time)
        {
            int seconds = (int)Math.Ceiling(time.TotalSeconds);
            return $"{seconds / 60:00}:{seconds % 60:00}";
        }
    }
}
