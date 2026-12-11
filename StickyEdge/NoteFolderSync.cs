using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StickyEdge
{
    public sealed record NoteRevision(string Id, DateTimeOffset Version, NoteData? Content)
    {
        [JsonIgnore]
        public DateTimeOffset? BaseVersion { get; init; }
    }

    public enum SyncDecision { Unchanged, Publish, Receive, RecordBase, Conflict }
    public sealed record NoteExchange(NoteRevision? Local, NoteRevision Remote, SyncDecision Decision);
    public enum NoteMoveResult { Moved, SourceIsNewer, DestinationIsNewer, DestinationUnavailable, SourceCleanupFailed, LiveNote, SourceUnavailable }

    public static class NoteFolderSync
    {
        public static NoteRevision Snapshot(NoteData note)
        {
            var content = CopyContent(note);
            content.Id = note.Id;
            return new(note.Id, note.UpdatedAt, content) { BaseVersion = note.SyncedVersion };
        }

        private static NoteData CopyContent(NoteData note)
        {
            var content = new NoteData();
            Apply(content, note);
            content.BoldSpans = note.BoldSpans?.ToList();
            content.StyledSpans = note.StyledSpans?.ToList();
            content.BulletParagraphs = note.BulletParagraphs?.ToList();
            return content;
        }

        public static void Apply(NoteData target, NoteData content)
        {
            target.Kind = content.Kind == "check" ? "check" : "text";
            target.Title = content.Title ?? "";
            target.Text = content.Text ?? "";
            target.Color = NoteColors.All[NoteColors.IndexOf(content.Color)];
            target.Items = content.Items?.Where(item => item != null).Select(item => new CheckItem
            {
                Text = item.Text ?? "", Done = item.Done, BoldSpans = item.BoldSpans?.ToList()
            }).ToList() ?? new();
            target.BoldSpans = content.BoldSpans;
            target.StyledSpans = content.StyledSpans;
            target.BulletParagraphs = content.BulletParagraphs;
            target.Attachments = content.Attachments?.Where(attachment => attachment?.Png is { Length: > 0 }).ToList();
            target.Ink = content.Ink;
            target.SourceTitle = content.SourceTitle;
            target.SourceApplication = content.SourceApplication;
            target.SourceUrl = content.SourceUrl;
        }

        public static SyncDecision Decide(NoteRevision local, NoteRevision remote)
        {
            if (local.BaseVersion is not DateTimeOffset basis)
            {
                if (local.Version > remote.Version) return SyncDecision.Publish;
                return local.Version < remote.Version ? SyncDecision.Receive : SyncDecision.RecordBase;
            }

            bool localChanged = local.Version != basis;
            bool remoteChanged = remote.Version != basis;
            if (!localChanged) return remoteChanged ? SyncDecision.Receive : SyncDecision.Unchanged;
            if (!remoteChanged) return SyncDecision.Publish;
            return SameContent(local.Content, remote.Content) ? SyncDecision.RecordBase : SyncDecision.Conflict;
        }

        internal static bool SameContent(NoteData? left, NoteData? right)
        {
            if (left == null || right == null) return left == right;
            return JsonSerializer.SerializeToUtf8Bytes(CopyContent(left)).AsSpan()
                .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(CopyContent(right)));
        }

        internal static DateTimeOffset NextVersion(DateTimeOffset now, DateTimeOffset previous) =>
            now > previous ? now : previous.ToUniversalTime().AddTicks(1);

        public static NoteRevision? Resolve(string folder, NoteRevision local, NoteRevision remote, bool keepMine, DateTimeOffset now)
        {
            if (LiveNoteStore.HasSeed(folder, local.Id)) return null;
            string path = Path.Combine(folder, local.Id + ".stickyedge.json");
            var current = Read(path);
            if (current?.Version != remote.Version || !SameContent(current.Content, remote.Content)) return null;
            if (!keepMine) return LiveNoteStore.HasSeed(folder, local.Id) ? null : current;
            var chosen = local with { Version = NextVersion(now, remote.Version) };
            return PublishSnapshot(folder, path, chosen, current.Version) ? chosen : null;
        }

        public static IReadOnlyList<NoteRevision> Exchange(string folder, IEnumerable<NoteRevision> revisions)
        {
            var exchanges = new List<NoteExchange>();
            Exchange(folder, revisions, exchanges);
            return exchanges.Where(exchange => exchange.Decision == SyncDecision.Receive).Select(exchange => exchange.Remote).ToArray();
        }

        internal static void Exchange(string folder, IEnumerable<NoteRevision> revisions, List<NoteExchange> exchanges,
            Action? beforeReplace = null)
        {
            Directory.CreateDirectory(folder);
            var local = revisions.Where(revision => Guid.TryParse(revision.Id, out _)).ToDictionary(revision => revision.Id, StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.EnumerateFiles(folder, "*.stickyedge.json"))
            {
                string id = Path.GetFileName(path)[..^".stickyedge.json".Length];
                if (!Guid.TryParse(id, out _)) continue;
                local.TryGetValue(id, out var ours);
                local.Remove(id);
                ExchangeOne(id, path, ours);
            }
            foreach (var ours in local.Values)
                ExchangeOne(ours.Id, Path.Combine(folder, ours.Id + ".stickyedge.json"), ours);

            void ExchangeOne(string id, string path, NoteRevision? ours)
            {
                // A second pass re-decides against a late writer. Further churn waits for the next sync.
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (LiveNoteStore.HasSeed(folder, id)) return;
                    NoteRevision? remote;
                    try { remote = Read(path); }
                    // Give the cloud provider time to finish downloading an invalid or incomplete file.
                    catch (JsonException) { return; }
                    if (remote == null && ours == null) return;
                    var decision = remote == null ? SyncDecision.Publish
                        : ours == null ? SyncDecision.Receive : Decide(ours, remote);
                    if (decision == SyncDecision.Unchanged) return;
                    if (decision == SyncDecision.Publish && ours != null)
                    {
                        var outgoing = remote == null ? ours : ours with { Version = NextVersion(ours.Version, remote.Version) };
                        if (!PublishSnapshot(folder, path, outgoing, remote?.Version, beforeReplace)) continue;
                        remote = outgoing;
                    }
                    else if (LiveNoteStore.HasSeed(folder, id)) return;
                    exchanges.Add(new(ours, remote!, decision));
                    return;
                }
            }
        }

        public static NoteMoveResult Move(string? source, string? destination, NoteRevision revision)
        {
            if (SameFolder(source, destination)) return NoteMoveResult.Moved;
            try
            {
                if (source != null && LiveNoteStore.HasSeed(source, revision.Id) ||
                    destination != null && LiveNoteStore.HasSeed(destination, revision.Id)) return NoteMoveResult.LiveNote;
            }
            catch (Exception error) when (IsFileError(error)) { return NoteMoveResult.DestinationUnavailable; }
            if (source != null)
            {
                try
                {
                    var sourceRevision = Read(Path.Combine(source, revision.Id + ".stickyedge.json"));
                    if (sourceRevision != null && Decide(revision, sourceRevision) is SyncDecision.Receive or SyncDecision.Conflict)
                        return NoteMoveResult.SourceIsNewer;
                }
                catch (Exception error) when (IsFileError(error)) { return NoteMoveResult.SourceUnavailable; }
            }
            if (destination != null)
            {
                try
                {
                    Exchange(destination, new[] { revision with { BaseVersion = null } });
                    if (LiveNoteStore.HasSeed(destination, revision.Id)) return NoteMoveResult.LiveNote;
                    var copy = Read(Path.Combine(destination, revision.Id + ".stickyedge.json"));
                    if (copy != null && copy.Version > revision.Version) return NoteMoveResult.DestinationIsNewer;
                    if (copy?.Version != revision.Version || !SameContent(copy.Content, revision.Content))
                        return NoteMoveResult.DestinationUnavailable;
                }
                catch (Exception error) when (IsFileError(error)) { return NoteMoveResult.DestinationUnavailable; }
            }
            if (source == null) return NoteMoveResult.Moved;
            try
            {
                string path = Path.Combine(source, revision.Id + ".stickyedge.json");
                var sourceRevision = Read(path);
                if (sourceRevision != null && Decide(revision, sourceRevision) is SyncDecision.Receive or SyncDecision.Conflict)
                    return destination == null ? NoteMoveResult.SourceIsNewer : NoteMoveResult.SourceCleanupFailed;
                if (LiveNoteStore.HasSeed(source, revision.Id)) return NoteMoveResult.LiveNote;
                if (File.Exists(path)) File.Delete(path);
                return NoteMoveResult.Moved;
            }
            catch (Exception error) when (IsFileError(error)) { return NoteMoveResult.SourceCleanupFailed; }
        }

        private static NoteRevision? Read(string path)
        {
            const long maxBytes = 96 * 1024 * 1024;
            try
            {
                using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (file.Length > maxBytes) throw new JsonException("Note revision exceeds size limit");
                var revision = JsonSerializer.Deserialize<NoteRevision>(file) ?? throw new JsonException("Null note revision");
                string id = Path.GetFileName(path)[..^".stickyedge.json".Length];
                if (!string.Equals(id, revision.Id, StringComparison.OrdinalIgnoreCase))
                    throw new JsonException("Mismatched note revision id");
                revision.Content?.Attachments?.RemoveAll(attachment => attachment?.Png is not { Length: > 0 });
                return revision;
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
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

        private static bool PublishSnapshot(string folder, string destination, NoteRevision revision,
            DateTimeOffset? expectedVersion, Action? beforeReplace = null) =>
            Write(destination, revision, () =>
            {
                beforeReplace?.Invoke();
                if (LiveNoteStore.HasSeed(folder, revision.Id)) return false;
                try { return Read(destination)?.Version == expectedVersion; }
                catch (JsonException) { return false; }
            }, overwrite: expectedVersion != null);

        internal static bool Write<T>(string destination, T revision, Func<bool>? canPublish = null, bool overwrite = true)
        {
            var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = File.Open(temporary, FileMode.CreateNew, FileAccess.Write))
                    JsonSerializer.Serialize(file, revision);
                if (canPublish?.Invoke() == false) return false;
                try { File.Move(temporary, destination, overwrite); }
                catch (IOException) when (!overwrite && File.Exists(destination)) { return false; }
                return true;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
