using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace StickyEdge
{
    public enum EdgeSide { Left, Right }

    // Offsets count UTF-16 code units in the saved plain text.
    public readonly record struct BoldSpan(int Start, int Length);
    public enum NoteTheme { System, Light, Dark }
    [Flags]
    public enum TextStyle { None = 0, Italic = 1, Underline = 2, Strike = 4 }
    public readonly record struct StyledSpan(int Start, int Length, TextStyle Style);
    public sealed record NoteAttachment(string Name, byte[] Png);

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
        public bool Closed { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DateTimeOffset? SyncedVersion { get; set; }
        public string? SourceTitle { get; set; }
        public string? SourceApplication { get; set; }
        public string? SourceUrl { get; set; }
        public List<NoteAttachment>? Attachments { get; set; }
        public byte[]? Ink { get; set; }
        public List<StyledSpan>? StyledSpans { get; set; }
        public List<int>? BulletParagraphs { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? SyncFolder { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool LiveSync { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Personal { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool LiveJournalFailed { get; set; }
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
        public NoteTheme Theme { get; set; }
        public bool ConfirmDeletion { get; set; } = true;
        public bool CheckUpdates { get; set; } = true;
        public bool RevealOnClick { get; set; }
        public HashSet<string> NotifiedUpdateVersions { get; set; } = new();
        public string? LastReleaseExePath { get; set; }
        public HashSet<string> DeclinedReleaseUpgrades { get; set; } = new();
        public string? SyncFolder { get; set; }
        public Dictionary<string, DateTimeOffset> DeletedNotes { get; set; } = new();
        public Dictionary<string, string> DeletedNoteFolders { get; set; } = new();
        public Dictionary<string, DateTimeOffset> DeletedNoteSyncedVersions { get; set; } = new();
        public HashSet<string> LeftLiveNotes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ReservedLiveNotes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> LiveOutboxFolders { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Guid ClientId { get; set; } = Guid.NewGuid();
        public List<NoteData> Notes { get; set; } = new();
        public ClockData Clock { get; set; } = new();
        public WidgetData Stopwatch { get; set; } = new();
        public TimerData Timer { get; set; } = new();
    }
}
