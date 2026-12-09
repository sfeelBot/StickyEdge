using System;
using System.IO;
using System.Text.Json;

namespace StickyEdge
{
    public class Store
    {
        private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };
        private readonly string _path;

        public Store(string path) { _path = path; }

        public static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StickyEdge", "state.json");

        public AppState Load()
        {
            if (!File.Exists(_path)) return new AppState();
            try
            {
                var s = JsonSerializer.Deserialize<AppState>(File.ReadAllText(_path)) ?? throw new JsonException("null");
                // explicit JSON nulls bypass property initializers
                s.Notes ??= new();
                s.Clock ??= new();
                s.Stopwatch ??= new();
                s.Timer ??= new();
                s.Clock.ZoneIds ??= new();
                // ... and so do null array entries ([null] would crash window creation)
                s.Notes.RemoveAll(n => n == null);
                s.Clock.ZoneIds.RemoveAll(z => z == null);
                foreach (var n in s.Notes)
                {
                    n.Items ??= new();
                    n.Items.RemoveAll(i => i == null);
                    n.Title ??= "";
                    n.Opacity = ClampOpacity(n.Opacity);
                    n.FontSize = ClampFontSize(n.FontSize);
                }
                // X was added after the original right-edge-only format. Zero is the
                // missing-field sentinel; EdgeWindow derives the old right-edge position.
                s.Clock.Opacity = ClampOpacity(s.Clock.Opacity);
                s.Stopwatch.Opacity = ClampOpacity(s.Stopwatch.Opacity);
                s.Timer.Opacity = ClampOpacity(s.Timer.Opacity);
                if (s.Timer.Seconds < 1) s.Timer.Seconds = 300;
                return s;
            }
            catch (JsonException)
            {
                File.Move(_path, _path + ".bad", overwrite: true);
                return new AppState();
            }
        }

        // A hand-edited 0 would make a layered window invisible and click-through, so unrecoverable.
        // 40% whole-window opacity failed WCAG AA for note text over a white desktop.
        // Migrate the old lowest saved value to the accessible floor while keeping
        // intermediate and normal values unchanged.
        public static double ClampOpacity(double o) => double.IsNaN(o) ? 1.0 : Math.Clamp(o <= 0.4 ? 0.95 : o, 0.4, 1.0);
        public static double ClampFontSize(double size) => double.IsNaN(size) ? 14 : Math.Clamp(size, 10, 32);

        public void Save(AppState s)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            var tmp = _path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            {
                JsonSerializer.Serialize(fs, s, Opts);
                fs.Flush(true); // fsync before the rename so a power cut cannot leave an empty state.json
            }
            File.Move(tmp, _path, overwrite: true);
        }
    }
}
