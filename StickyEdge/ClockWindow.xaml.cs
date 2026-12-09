using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace StickyEdge
{
    // World clocks + stopwatch in one edge window. Stopwatch time is never saved.
    public partial class ClockWindow : EdgeWindow
    {
        public const double ClockWidth = 280;

        private static readonly Dictionary<string, string> KnownNames = new()
        {
            ["Korea Standard Time"] = "서울",
            ["Tokyo Standard Time"] = "도쿄",
            ["Eastern Standard Time"] = "뉴욕",
            ["GMT Standard Time"] = "런던"
        };

        private readonly ClockData _data;
        private readonly StopwatchModel _stopwatch = new();
        private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly List<(TimeZoneInfo Zone, TextBlock Time)> _rows = new();

        public ClockWindow(ClockData data) : base(ClockWidth, data.Y)
        {
            InitializeComponent();
            _data = data;
            if (data.Pinned) TogglePin();
            LayoutChanged += (_, _) =>
            {
                _data.Y = Y;
                _data.Pinned = Pinned;
                UpdatePinLook();
                App.SaveSoon();
            };
            AttachDragHandle(Header);
            AttachPinButton(PinButton);
            UpdatePinLook();
            CloseButton.Click += (_, _) => App.SetClockEnabled(false);

            // Unknown IDs (zone missing on this PC) are skipped here but kept in state.
            foreach (var id in _data.ZoneIds)
            {
                var zone = WorldClock.Find(id);
                if (zone != null) AddRow(zone);
            }
            RefreshChoices();
            AddButton.Click += (_, _) =>
            {
                if (AddCombo.SelectedItem is not TimeZoneInfo zone || _data.ZoneIds.Contains(zone.Id)) return;
                _data.ZoneIds.Add(zone.Id);
                AddRow(zone);
                RefreshChoices();
                App.SaveSoon();
            };
            AddCombo.DropDownClosed += (_, _) => HideSoon();

            StartButton.Click += (_, _) =>
            {
                if (_stopwatch.Running) _stopwatch.Stop(); else _stopwatch.Start();
                StartButton.Content = _stopwatch.Running ? "정지" : "시작";
            };
            ResetButton.Click += (_, _) =>
            {
                _stopwatch.Reset();
                StartButton.Content = "시작";
            };

            _tick.Tick += (_, _) => Refresh();
            _tick.Start();
            Closed += (_, _) => _tick.Stop();
            Refresh();
        }

        protected override bool KeepShown => AddCombo.IsDropDownOpen;

        private void AddRow(TimeZoneInfo zone)
        {
            var remove = new Button { Content = "삭제", Margin = new Thickness(6, 1, 0, 1), Padding = new Thickness(4, 0, 4, 0), Focusable = false };
            var name = KnownNames.TryGetValue(zone.Id, out var n) ? n : zone.DisplayName;
            System.Windows.Automation.AutomationProperties.SetName(remove, name + " 삭제");
            var time = new TextBlock { FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock { Text = name, ToolTip = zone.DisplayName, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            DockPanel.SetDock(remove, Dock.Right);
            DockPanel.SetDock(time, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(time);
            row.Children.Add(label);
            ZonesHost.Children.Add(row);
            var entry = (zone, time);
            _rows.Add(entry);

            remove.Click += (_, _) =>
            {
                _data.ZoneIds.Remove(zone.Id);
                _rows.Remove(entry);
                ZonesHost.Children.Remove(row);
                RefreshChoices();
                App.SaveSoon();
            };
        }

        private void RefreshChoices() =>
            AddCombo.ItemsSource = TimeZoneInfo.GetSystemTimeZones().Where(z => !_data.ZoneIds.Contains(z.Id)).ToList();

        private void Refresh()
        {
            var utc = DateTime.UtcNow;
            var today = DateTime.Now.Date;
            foreach (var (zone, time) in _rows)
            {
                var t = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
                int days = (t.Date - today).Days;
                time.Text = t.ToString("HH:mm:ss") + (days == 0 ? "" : $" {days:+0;-0}");
            }
            var e = _stopwatch.Elapsed;
            StopwatchText.Text = $"{(int)e.TotalMinutes:00}:{e.Seconds:00}.{e.Milliseconds / 10:00}";
        }

        private void UpdatePinLook() => PinButton.Opacity = Pinned ? 1.0 : 0.4;
    }
}
