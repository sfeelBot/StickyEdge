using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StickyEdge
{
    public sealed record NoteRevision(string Id, DateTimeOffset Version, NoteData? Content);
    public enum NoteMoveResult { Moved, SourceIsNewer, DestinationIsNewer, DestinationUnavailable, SourceCleanupFailed }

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

        public static NoteMoveResult Move(string? source, string? destination, NoteRevision revision)
        {
            if (SameFolder(source, destination)) return NoteMoveResult.Moved;
            if (source != null)
            {
                try
                {
                    var sourceRevision = Read(Path.Combine(source, revision.Id + ".stickyedge.json"));
                    if (sourceRevision?.Version > revision.Version) return NoteMoveResult.SourceIsNewer;
                }
                catch (Exception error) when (IsFileError(error)) { return NoteMoveResult.SourceCleanupFailed; }
            }
            if (destination != null)
            {
                try
                {
                    if (Exchange(destination, new[] { revision }).Any(change =>
                        string.Equals(change.Id, revision.Id, StringComparison.OrdinalIgnoreCase) &&
                        change.Version > revision.Version))
                        return NoteMoveResult.DestinationIsNewer;
                }
                catch (Exception error) when (IsFileError(error)) { return NoteMoveResult.DestinationUnavailable; }
            }
            if (source == null) return NoteMoveResult.Moved;
            try
            {
                string path = Path.Combine(source, revision.Id + ".stickyedge.json");
                var sourceRevision = Read(path);
                if (sourceRevision?.Version > revision.Version)
                    return destination == null ? NoteMoveResult.SourceIsNewer : NoteMoveResult.SourceCleanupFailed;
                if (File.Exists(path)) File.Delete(path);
                return NoteMoveResult.Moved;
            }
            catch (Exception error) when (IsFileError(error)) { return NoteMoveResult.SourceCleanupFailed; }
        }

        private static NoteRevision? Read(string path)
        {
            if (!File.Exists(path)) return null;
            using var file = File.OpenRead(path);
            var revision = JsonSerializer.Deserialize<NoteRevision>(file) ?? throw new JsonException("Null note revision");
            string id = Path.GetFileName(path)[..^".stickyedge.json".Length];
            return string.Equals(id, revision.Id, StringComparison.OrdinalIgnoreCase)
                ? revision : throw new JsonException("Mismatched note revision id");
        }

        private static bool SameFolder(string? left, string? right)
        {
            if (left == null || right == null) return left == right;
            try
            {
                return string.Equals(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException) { return false; }
        }

        private static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException or ArgumentException or JsonException;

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
