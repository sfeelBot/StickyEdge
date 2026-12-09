using System;
using System.Windows;
using System.Windows.Threading;

namespace StickyEdge
{
    public partial class StopwatchWindow : EdgeWindow
    {
        public const double WidgetWidth = 240;
        private readonly WidgetData _data; private readonly StopwatchModel _stopwatch = new(); private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(50) };
        public StopwatchWindow(WidgetData data) : base(WidgetWidth, data.X, data.Y, data.Side, data.MonitorName)
        {
            InitializeComponent(); _data = data; if (data.Pinned) TogglePin(); WindowOpacity = data.Opacity;
            LayoutChanged += (_, _) => { _data.X = X; _data.Y = Y; _data.Side = Side; _data.MonitorName = MonitorName; _data.Pinned = Pinned; _data.Opacity = WindowOpacity; App.SaveSoon(); };
            AttachDragHandle(Header); AttachPinButton(PinButton); AttachOpacityButton(OpacityButton); CloseButton.Click += (_, _) => App.SetWidgetEnabled("stopwatch", false);
            StartButton.Click += (_, _) =>
            {
                if (_stopwatch.Running) _stopwatch.Stop();
                else _stopwatch.Start();
                StartButton.Content = _stopwatch.Running ? "일시정지" : "시작";
                Refresh();
            };
            ResetButton.Click += (_, _) => { _stopwatch.Reset(); StartButton.Content = "시작"; Refresh(); };
            _tick.Tick += (_, _) => Refresh(); _tick.Start(); Closed += (_, _) => _tick.Stop();
        }
        private void Refresh() { var e = _stopwatch.Elapsed; StopwatchText.Text = $"{(int)e.TotalMinutes:00}:{e.Seconds:00}.{e.Milliseconds / 10:00}"; }
    }
}
