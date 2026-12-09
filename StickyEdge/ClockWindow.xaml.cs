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
        private bool _refreshingChoices;

        public ClockWindow(ClockData data) : base(ClockWidth, data.X, data.Y, data.Side, data.MonitorName)
        {
            InitializeComponent(); _data = data; if (data.Pinned) TogglePin(); WindowOpacity = data.Opacity;
            LayoutChanged += (_, _) => { _data.X = X; _data.Y = Y; _data.Side = Side; _data.MonitorName = MonitorName; _data.Pinned = Pinned; _data.Opacity = WindowOpacity; App.SaveSoon(); };
            AttachDragHandle(Header); AttachPinButton(PinButton); AttachOpacityButton(OpacityButton);
            CloseButton.Click += (_, _) => App.SetWidgetEnabled("clock", false);
            foreach (var id in _data.ZoneIds) { var zone = WorldClock.Find(id); if (zone != null) AddRow(zone); }
            AddCombo.DisplayMemberPath = "DisplayName";
            RefreshChoices("");
            AddButton.Click += (_, _) => AddSelected();
            AddCombo.DropDownClosed += (_, _) => HideSoon();
            AddCombo.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler(OnCitySearchChanged));
            _tick.Tick += (_, _) => Refresh(); _tick.Start(); Closed += (_, _) => _tick.Stop(); Refresh();
        }
        protected override bool KeepShown => AddCombo.IsDropDownOpen;
        private void AddRow(TimeZoneInfo zone)
        {
            var remove = new Button { Content = "×", Style = (Style)FindResource("HeaderButton"), Margin = new Thickness(4, 0, 0, 0), ToolTip = "삭제" };
            var storedEntry = _data.ZoneIds.FirstOrDefault(z => ZoneEntry.Parse(z).ZoneId == zone.Id);
            var savedLabel = storedEntry == null ? null : ZoneEntry.Parse(storedEntry).Label;
            var name = savedLabel ?? (KnownNames.TryGetValue(zone.Id, out var n) ? n : zone.DisplayName);
            System.Windows.Automation.AutomationProperties.SetName(remove, name + " 삭제");
            var time = new TextBlock { FontFamily = (System.Windows.Media.FontFamily)FindResource("MonoFont"), FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock { Text = name, ToolTip = zone.DisplayName, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) }; DockPanel.SetDock(remove, Dock.Right); DockPanel.SetDock(time, Dock.Right);
            row.Children.Add(remove); row.Children.Add(time); row.Children.Add(label); ZonesHost.Children.Add(row); var rowEntry = (zone, time); _rows.Add(rowEntry);
            remove.Click += (_, _) => { var stored = _data.ZoneIds.FirstOrDefault(z => ZoneEntry.Parse(z).ZoneId == zone.Id); if (stored != null) _data.ZoneIds.Remove(stored); _rows.Remove(rowEntry); ZonesHost.Children.Remove(row); RefreshChoices(AddCombo.Text); App.SaveSoon(); };
        }
        private void AddSelected()
        {
            if (AddCombo.SelectedItem is City city) { AddZone(city.ZoneId, city.Korean); return; }
            if (AddCombo.SelectedItem is TimeZoneInfo zone) AddZone(zone.Id, null);
        }
        private void AddZone(string zoneId, string? label)
        {
            if (_data.ZoneIds.Any(z => ZoneEntry.Parse(z).ZoneId == zoneId)) return;
            var zone = WorldClock.Find(zoneId); if (zone == null) return;
            _data.ZoneIds.Add(ZoneEntry.Format(zoneId, label));
            AddRow(zone);
            RefreshChoices("");
            App.SaveSoon();
        }

        private void OnCitySearchChanged(object sender, TextChangedEventArgs e)
        {
            if (_refreshingChoices || e.OriginalSource is not TextBox input) return;
            string? selectedName = AddCombo.SelectedItem switch
            {
                City city => city.DisplayName,
                TimeZoneInfo zone => zone.DisplayName,
                _ => null
            };
            if (input.Text == selectedName) return;
            int caret = input.CaretIndex;
            RefreshChoices(input.Text);
            input.CaretIndex = caret;
            if (input.IsKeyboardFocused)
                AddCombo.IsDropDownOpen = AddCombo.HasItems && !string.IsNullOrWhiteSpace(input.Text);
        }

        private void RefreshChoices(string text)
        {
            string query = text.Trim();
            var added = _data.ZoneIds.Select(entry => ZoneEntry.Parse(entry).ZoneId).ToHashSet();
            var cities = CityCatalog.Search(query).Where(city => !added.Contains(city.ZoneId)).ToArray();
            var cityZones = cities.Select(city => city.ZoneId).ToHashSet();
            var zones = TimeZoneInfo.GetSystemTimeZones().Where(zone =>
                !added.Contains(zone.Id) && !cityZones.Contains(zone.Id) &&
                zone.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase));

            _refreshingChoices = true;
            try
            {
                AddCombo.ItemsSource = cities.Cast<object>().Concat(zones).ToArray();
                AddCombo.Text = text;
            }
            finally
            {
                _refreshingChoices = false;
            }
        }
        private void Refresh()
        {
            var utc = DateTime.UtcNow; var today = DateTime.Now.Date;
            foreach (var (zone, time) in _rows) { var t = TimeZoneInfo.ConvertTimeFromUtc(utc, zone); int days = (t.Date - today).Days; time.Text = t.ToString("HH:mm:ss") + (days == 0 ? "" : $" {days:+0;-0}"); }
        }
    }
}
