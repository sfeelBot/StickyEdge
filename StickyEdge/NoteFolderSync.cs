using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StickyEdge
{
    public sealed record NoteRevision(string Id, DateTimeOffset Version, NoteData? Content);

    public static class NoteFolderSync
    {
        public static NoteRevision Snapshot(NoteData note)
        {
            var content = new NoteData { Id = note.Id };
            Apply(content, note);
            content.Items = note.Items.Select(item => new CheckItem { Text = item.Text, Done = item.Done, BoldSpans = item.BoldSpans }).ToList();
            content.Attachments = note.Attachments?.ToList();
            return new(note.Id, note.UpdatedAt, content);
        }

        public static void Apply(NoteData target, NoteData content)
        {
            target.Kind = content.Kind == "check" ? "check" : "text";
            target.Title = content.Title ?? "";
            target.Text = content.Text ?? "";
            target.Color = NoteColors.All[NoteColors.IndexOf(content.Color)];
            target.Items = content.Items?.Where(item => item != null).ToList() ?? new();
            foreach (var item in target.Items) item.Text ??= "";
            target.BoldSpans = content.BoldSpans;
            target.StyledSpans = content.StyledSpans;
            target.BulletParagraphs = content.BulletParagraphs;
            target.Attachments = content.Attachments?.Where(attachment => attachment != null).ToList();
            target.Ink = content.Ink;
            target.SourceTitle = content.SourceTitle;
            target.SourceApplication = content.SourceApplication;
            target.SourceUrl = content.SourceUrl;
        }

        public static IReadOnlyList<NoteRevision> Exchange(string folder, IEnumerable<NoteRevision> revisions)
        {
            const long maxBytes = 96 * 1024 * 1024;
            Directory.CreateDirectory(folder);
            var local = revisions.Where(revision => Guid.TryParse(revision.Id, out _)).ToDictionary(revision => revision.Id, StringComparer.OrdinalIgnoreCase);
            var incoming = new List<NoteRevision>();
            foreach (var path in Directory.EnumerateFiles(folder, "*.stickyedge.json"))
            {
                string id = Path.GetFileName(path)[..^".stickyedge.json".Length];
                if (!Guid.TryParse(id, out _)) continue;
                local.TryGetValue(id, out var ours);
                local.Remove(id);
                // Give the cloud provider time to finish downloading a remote file before treating it as usable.
                NoteRevision? remote;
                try
                {
                    using var file = File.OpenRead(path);
                    if (file.Length > maxBytes) continue;
                    remote = JsonSerializer.Deserialize<NoteRevision>(file);
                }
                catch (JsonException) { continue; }
                catch (FileNotFoundException) { continue; }
                if (remote == null || !string.Equals(id, remote.Id, StringComparison.OrdinalIgnoreCase)) continue;
                if (ours == null || remote.Version > ours.Version) incoming.Add(remote);
                else if (ours.Version > remote.Version) Write(path, ours);
            }
            foreach (var ours in local.Values) Write(Path.Combine(folder, ours.Id + ".stickyedge.json"), ours);
            return incoming;
        }

        private static void Write(string destination, NoteRevision revision)
        {
            var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = File.Open(temporary, FileMode.CreateNew, FileAccess.Write))
                    JsonSerializer.Serialize(file, revision);
                File.Move(temporary, destination, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
