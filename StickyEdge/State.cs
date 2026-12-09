using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace StickyEdge
{
    public enum EdgeSide { Left, Right }

    // Offsets count UTF-16 code units in the saved plain text.
    public readonly record struct BoldSpan(int Start, int Length);

    public class CheckItem
    {
        public string Text { get; set; } = "";
        public bool Done { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<BoldSpan>? BoldSpans { get; set; }
    }

    public class NoteData
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "text"; // "text" | "check"
        public string Text { get; set; } = "";
        public List<CheckItem> Items { get; set; } = new();
        public string Color { get; set; } = "";
        public double Y { get; set; }
        public double X { get; set; }
        public string? MonitorName { get; set; }
        public double? Width { get; set; }
        public double? Height { get; set; }
        public EdgeSide Side { get; set; } = EdgeSide.Right;
        public bool Pinned { get; set; }
        public string Title { get; set; } = "";
        public double Opacity { get; set; } = 1.0; // whole window, strip included; legacy 0.4 is migrated to 0.95
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Bold { get; set; } // Legacy whole-note formatting, migrated on load.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<BoldSpan>? BoldSpans { get; set; }
    }

    public class WidgetData
    {
        public bool Enabled { get; set; }
        public double Y { get; set; } = 40;
        public double X { get; set; }
        public string? MonitorName { get; set; }
        public EdgeSide Side { get; set; } = EdgeSide.Right;
        public bool Pinned { get; set; }
        public double Opacity { get; set; } = 1.0;
    }

    public class TimerData : WidgetData
    {
        public int Seconds { get; set; } = 300;
    }

    public class ClockData : WidgetData
    {
        public List<string> ZoneIds { get; set; } = new()
        {
            "Korea Standard Time", "Tokyo Standard Time", "Eastern Standard Time", "GMT Standard Time"
        };
    }

    public class AppState
    {
        public List<NoteData> Notes { get; set; } = new();
        public ClockData Clock { get; set; } = new();
        public WidgetData Stopwatch { get; set; } = new();
        public TimerData Timer { get; set; } = new();
    }
}
