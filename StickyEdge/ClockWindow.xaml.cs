using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace StickyEdge
{
    public partial class ClockWindow : EdgeWindow
    {
        public const double ClockWidth = 280;
        // ToString is what screen readers announce for a list item.
        private sealed record ClockChoice(string Entry, string DisplayName)
        {
            public override string ToString() => DisplayName;
        }
        private readonly ClockData _data;
        private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly List<(TimeZoneInfo Zone, TextBlock Time)> _rows = new();

        public ClockWindow(ClockData data) : base(ClockWidth, data.X, data.Y, data.Side, data.MonitorName)
        {
            InitializeComponent(); _data = data; if (data.Pinned) TogglePin(); WindowOpacity = data.Opacity;
            LayoutChanged += (_, _) => { _data.X = X; _data.Y = Y; _data.Side = Side; _data.MonitorName = MonitorName; _data.Pinned = Pinned; _data.Opacity = WindowOpacity; App.SaveSoon(); };
            AttachDragHandle(Header); AttachPinButton(PinButton); AttachOpacityButton(OpacityButton);
            CloseButton.Click += (_, _) => App.SetWidgetEnabled("clock", false);
            foreach (var entry in _data.ZoneIds)
            {
                var zone = WorldClock.Find(ZoneEntry.Parse(entry).ZoneId);
                if (zone != null) AddRow(entry, zone);
            }
            RefreshChoices();
            AddButton.Click += (_, _) => AddSelectedOrFirst();
            CitySearch.TextChanged += (_, _) => RefreshChoices();
            SearchPanel.PreviewKeyDown += OnSearchKeyDown;
            SearchPanel.IsKeyboardFocusWithinChanged += (_, _) =>
            {
                UpdateResultsVisibility();
                if (!KeepShown) HideSoon();
            };
            _tick.Tick += (_, _) => Refresh(); _tick.Start(); Closed += (_, _) => _tick.Stop(); Refresh();
        }
        protected override bool KeepShown => SearchPanel.IsKeyboardFocusWithin;

        private void AddRow(string storedEntry, TimeZoneInfo zone)
        {
            var remove = new Button { Content = "", Style = (Style)FindResource("HeaderButton"), Margin = new Thickness(4, 0, 0, 0), ToolTip = "삭제" };
            var name = ZoneEntry.Key(storedEntry).Label ?? zone.DisplayName;
            System.Windows.Automation.AutomationProperties.SetName(remove, name + " 삭제");
            var time = new TextBlock { FontFamily = (System.Windows.Media.FontFamily)FindResource("MonoFont"), FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock { Text = name, ToolTip = zone.DisplayName, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) }; DockPanel.SetDock(remove, Dock.Right); DockPanel.SetDock(time, Dock.Right);
            row.Children.Add(remove); row.Children.Add(time); row.Children.Add(label); ZonesHost.Children.Add(row); var rowEntry = (zone, time); _rows.Add(rowEntry);
            remove.Click += (_, _) =>
            {
                _data.ZoneIds.Remove(storedEntry);
                _rows.Remove(rowEntry);
                ZonesHost.Children.Remove(row);
                RefreshChoices();
                App.SaveSoon();
            };
        }

        private void AddSelectedOrFirst()
        {
            var choice = CityResults.SelectedItem as ClockChoice;
            if (choice == null && !string.IsNullOrWhiteSpace(CitySearch.Text) && CityResults.HasItems)
                choice = (ClockChoice)CityResults.Items[0];
            if (choice != null) AddZone(choice.Entry);
        }

        private void AddZone(string entry)
        {
            var key = ZoneEntry.Key(entry);
            if (_data.ZoneIds.Any(z => ZoneEntry.Key(z) == key)) return;
            var zone = WorldClock.Find(ZoneEntry.Parse(entry).ZoneId);
            if (zone == null) return;
            _data.ZoneIds.Add(entry);
            AddRow(entry, zone);
            CitySearch.Clear();
            RefreshChoices();
            App.SaveSoon();
        }

        private void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            // WPF reports keys consumed by the active IME as Key.ImeProcessed.
            if (Keyboard.Modifiers != ModifierKeys.None || !CityResults.HasItems ||
                (e.OriginalSource != CitySearch && !CityResults.IsKeyboardFocusWithin)) return;
            switch (e.Key)
            {
                case Key.Enter:
                    AddSelectedOrFirst();
                    break;
                case Key.Up:
                case Key.Down:
                    int index = CityResults.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                    CityResults.SelectedIndex = Math.Clamp(index, 0, CityResults.Items.Count - 1);
                    CityResults.ScrollIntoView(CityResults.SelectedItem);
                    break;
                default:
                    return;
            }
            e.Handled = true;
        }

        private void RefreshChoices()
        {
            string query = CitySearch.Text;
            string normalizedQuery = CityCatalog.WithoutSpaces(query);
            var added = _data.ZoneIds.Select(ZoneEntry.Key).ToHashSet();
            var cities = CityCatalog.Search(query);
            var cityZones = cities.Select(city => city.ZoneId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var cityChoices = cities.Select(city => new ClockChoice(ZoneEntry.Format(city.ZoneId, city.Korean), city.DisplayName));
            var zoneChoices = TimeZoneInfo.GetSystemTimeZones()
                .Where(zone => !cityZones.Contains(zone.Id) &&
                    (CityCatalog.Matches(zone.DisplayName, normalizedQuery) || CityCatalog.Matches(zone.Id, normalizedQuery)))
                .Select(zone => new ClockChoice(zone.Id, zone.DisplayName));
            CityResults.ItemsSource = cityChoices.Concat(zoneChoices).Where(choice => !added.Contains(ZoneEntry.Key(choice.Entry))).ToArray();
            UpdateResultsVisibility();
        }

        private void UpdateResultsVisibility() =>
            CityResults.Visibility = KeepShown && CityResults.HasItems ? Visibility.Visible : Visibility.Collapsed;
        private void Refresh()
        {
            var utc = DateTime.UtcNow; var today = DateTime.Now.Date;
            foreach (var (zone, time) in _rows) { var t = TimeZoneInfo.ConvertTimeFromUtc(utc, zone); int days = (t.Date - today).Days; time.Text = t.ToString("HH:mm:ss") + (days == 0 ? "" : $" {days:+0;-0}"); }
        }
    }
}
