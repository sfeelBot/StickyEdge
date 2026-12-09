using System;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace StickyEdge
{
    public partial class TimerWindow : EdgeWindow
    {
        private readonly TimerData _data; private readonly TimerModel _timer = new(); private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(50) }; private bool _alerted;
        public TimerWindow(TimerData data) : base(240, data.X, data.Y, data.Side)
        {
            InitializeComponent(); _data = data; if (data.Pinned) TogglePin(); WindowOpacity = data.Opacity;
            LayoutChanged += (_, _) => { _data.X = X; _data.Y = Y; _data.Side = Side; _data.Pinned = Pinned; _data.Opacity = WindowOpacity; App.SaveSoon(); };
            AttachDragHandle(Header); AttachPinButton(PinButton); AttachOpacityButton(OpacityButton); CloseButton.Click += (_, _) => App.SetWidgetEnabled("timer", false);
            _timer.SetDuration(TimeSpan.FromSeconds(Math.Clamp(data.Seconds, 1, 5999))); DurationBox.Text = Format(_timer.Duration);
            SetButton.Click += (_, _) => SetFromBox(); OneButton.Click += (_, _) => SetPreset(60); FiveButton.Click += (_, _) => SetPreset(300); TenButton.Click += (_, _) => SetPreset(600);
            StartButton.Click += (_, _) => { if (_timer.Running) _timer.Pause(); else _timer.Start(); UpdateButton(); };
            ResetButton.Click += (_, _) => { _timer.Reset(); _alerted = false; UpdateButton(); Refresh(); };
            _tick.Tick += (_, _) => { Refresh(); if (_timer.Finished && !_alerted) Alert(); }; _tick.Start(); Closed += (_, _) => _tick.Stop(); Refresh();
        }
        protected override bool KeepShown => DurationBox.IsKeyboardFocusWithin;
        private void SetPreset(int seconds) { _timer.SetDuration(TimeSpan.FromSeconds(seconds)); DurationBox.Text = Format(_timer.Duration); _data.Seconds = seconds; _alerted = false; Refresh(); App.SaveSoon(); }
        private void SetFromBox()
        {
            if (!TimeSpan.TryParseExact(DurationBox.Text, new[] { @"m\:ss", @"mm\:ss" }, null, out var value) || value.TotalSeconds < 1 || value.TotalSeconds > 5999) return;
            _timer.SetDuration(TimeSpan.FromSeconds(Math.Floor(value.TotalSeconds))); _data.Seconds = (int)value.TotalSeconds; _alerted = false; DurationBox.Text = Format(_timer.Duration); Refresh(); App.SaveSoon();
        }
        private void Alert()
        {
            _alerted = true; for (var i = 0; i < 3; i++) SystemSounds.Exclamation.Play(); App.ShowTimerFinished(); if (!Pinned) TogglePin();
        }
        private void Refresh() { TimerText.Text = Format(_timer.Remaining); }
        private void UpdateButton() => StartButton.Content = _timer.Running ? "일시정지" : "시작";
        private static string Format(TimeSpan t) => $"{(int)t.TotalMinutes:00}:{t.Seconds:00}";
    }
}
