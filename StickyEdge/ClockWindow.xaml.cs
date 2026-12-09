using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace StickyEdge
{
    public partial class ClockWindow : EdgeWindow
    {
        public const double ClockWidth = 280;
        private static readonly Dictionary<string, string> KnownNames = new() { ["Korea Standard Time"] = "서울", ["Tokyo Standard Time"] = "도쿄", ["Eastern Standard Time"] = "뉴욕", ["GMT Standard Time"] = "런던" };
        private readonly ClockData _data;
        private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly List<(TimeZoneInfo Zone, TextBlock Time)> _rows = new();

        public ClockWindow(ClockData data) : base(ClockWidth, data.Y)
        {
            InitializeComponent(); _data = data; if (data.Pinned) TogglePin(); WindowOpacity = data.Opacity;
            LayoutChanged += (_, _) => { _data.Y = Y; _data.Pinned = Pinned; _data.Opacity = WindowOpacity; App.SaveSoon(); };
            AttachDragHandle(Header); AttachPinButton(PinButton); AttachOpacityButton(OpacityButton);
            CloseButton.Click += (_, _) => App.SetWidgetEnabled("clock", false);
            foreach (var id in _data.ZoneIds) { var zone = WorldClock.Find(id); if (zone != null) AddRow(zone); }
            RefreshChoices();
            AddButton.Click += (_, _) => { if (AddCombo.SelectedItem is not TimeZoneInfo zone || _data.ZoneIds.Contains(zone.Id)) return; _data.ZoneIds.Add(zone.Id); AddRow(zone); RefreshChoices(); App.SaveSoon(); };
            AddCombo.DropDownClosed += (_, _) => HideSoon(); _tick.Tick += (_, _) => Refresh(); _tick.Start(); Closed += (_, _) => _tick.Stop(); Refresh();
        }
        protected override bool KeepShown => AddCombo.IsDropDownOpen;
        private void AddRow(TimeZoneInfo zone)
        {
            var remove = new Button { Content = "×", Style = (Style)FindResource("HeaderButton"), Margin = new Thickness(4, 0, 0, 0), ToolTip = "삭제" };
            var name = KnownNames.TryGetValue(zone.Id, out var n) ? n : zone.DisplayName;
            System.Windows.Automation.AutomationProperties.SetName(remove, name + " 삭제");
            var time = new TextBlock { FontFamily = (System.Windows.Media.FontFamily)FindResource("MonoFont"), FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock { Text = name, ToolTip = zone.DisplayName, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) }; DockPanel.SetDock(remove, Dock.Right); DockPanel.SetDock(time, Dock.Right);
            row.Children.Add(remove); row.Children.Add(time); row.Children.Add(label); ZonesHost.Children.Add(row); var entry = (zone, time); _rows.Add(entry);
            remove.Click += (_, _) => { _data.ZoneIds.Remove(zone.Id); _rows.Remove(entry); ZonesHost.Children.Remove(row); RefreshChoices(); App.SaveSoon(); };
        }
        private void RefreshChoices() => AddCombo.ItemsSource = TimeZoneInfo.GetSystemTimeZones().Where(z => !_data.ZoneIds.Contains(z.Id)).ToList();
        private void Refresh()
        {
            var utc = DateTime.UtcNow; var today = DateTime.Now.Date;
            foreach (var (zone, time) in _rows) { var t = TimeZoneInfo.ConvertTimeFromUtc(utc, zone); int days = (t.Date - today).Days; time.Text = t.ToString("HH:mm:ss") + (days == 0 ? "" : $" {days:+0;-0}"); }
        }
    }
}
