using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StickyEdge
{
    public sealed record FolderSyncBatch(string Folder, IReadOnlyList<NoteRevision> Revisions);
    public sealed record FolderSyncResult(string Folder, IReadOnlyList<NoteRevision> Changes, Exception? Error);

    public static class NoteSyncRouting
    {
        public static string? EffectiveFolder(NoteData note, string? globalFolder) => note.SyncFolder ?? globalFolder;

        public static IReadOnlyList<FolderSyncBatch> Partition(AppState state)
        {
            var revisions = new List<(string Folder, NoteRevision Revision)>();
            foreach (var note in state.Notes)
            {
                if (EffectiveFolder(note, state.SyncFolder) is string folder)
                    revisions.Add((folder, NoteFolderSync.Snapshot(note)));
            }
            foreach (var deleted in state.DeletedNotes)
            {
                string? folder = state.DeletedNoteFolders.TryGetValue(deleted.Key, out var recorded)
                    ? recorded : state.SyncFolder;
                if (folder != null && Guid.TryParse(deleted.Key, out _))
                    revisions.Add((folder, new NoteRevision(deleted.Key, deleted.Value, null)));
            }
            return revisions.GroupBy(item => Canonical(item.Folder), StringComparer.OrdinalIgnoreCase)
                .Select(group => new FolderSyncBatch(group.First().Folder, group.Select(item => item.Revision).ToArray()))
                .ToArray();
        }

        public static IReadOnlyList<FolderSyncResult> ExchangeAll(IEnumerable<FolderSyncBatch> batches)
        {
            var results = new List<FolderSyncResult>();
            foreach (var batch in batches)
            {
                try { results.Add(new(batch.Folder, NoteFolderSync.Exchange(batch.Folder, batch.Revisions), null)); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
                {
                    results.Add(new(batch.Folder, Array.Empty<NoteRevision>(), error));
                }
            }
            return results;
        }

        public static void RecordDeletion(AppState state, NoteData note, DateTimeOffset deletedAt)
        {
            string? folder = EffectiveFolder(note, state.SyncFolder);
            state.Notes.Remove(note);
            if (!Guid.TryParse(note.Id, out _)) return;
            state.DeletedNotes[note.Id] = deletedAt;
            if (folder == null || SameFolder(folder, state.SyncFolder)) state.DeletedNoteFolders.Remove(note.Id);
            else state.DeletedNoteFolders[note.Id] = folder;
        }

        public static bool CanApplyIncoming(AppState state, string folder, NoteRevision change)
        {
            var existing = state.Notes.FirstOrDefault(note => string.Equals(note.Id, change.Id, StringComparison.OrdinalIgnoreCase));
            bool wasDeleted = existing == null && state.DeletedNotes.ContainsKey(change.Id);
            string? effective = existing == null
                ? state.DeletedNoteFolders.TryGetValue(change.Id, out var deletedFolder)
                    ? deletedFolder
                    : wasDeleted ? state.SyncFolder : null
                : EffectiveFolder(existing, state.SyncFolder);
            if ((existing != null || wasDeleted) && effective == null) return false;
            if (effective != null && !SameFolder(effective, folder)) return false;
            if (existing == null && !wasDeleted &&
                state.DeletedNoteFolders.Values.Any(recorded => SameFolder(recorded, folder)) &&
                !state.Notes.Any(note => SameFolder(EffectiveFolder(note, state.SyncFolder), folder)) &&
                !SameFolder(state.SyncFolder, folder)) return false;
            if (existing != null && existing.UpdatedAt >= change.Version) return false;
            return !state.DeletedNotes.TryGetValue(change.Id, out var deleted) || deleted < change.Version;
        }

        public static bool ApplyIncoming(AppState state, string folder, NoteRevision change)
        {
            if (!CanApplyIncoming(state, folder, change)) return false;
            var existing = state.Notes.FirstOrDefault(note => string.Equals(note.Id, change.Id, StringComparison.OrdinalIgnoreCase));
            if (change.Content == null)
            {
                if (existing != null) state.Notes.Remove(existing);
                state.DeletedNotes[change.Id] = change.Version;
                if (SameFolder(folder, state.SyncFolder)) state.DeletedNoteFolders.Remove(change.Id);
                else state.DeletedNoteFolders[change.Id] = folder;
                return true;
            }
            var target = existing ?? new NoteData
            {
                Id = change.Id,
                Closed = true,
                SyncFolder = SameFolder(folder, state.SyncFolder) ? null : folder
            };
            NoteFolderSync.Apply(target, change.Content);
            target.UpdatedAt = change.Version;
            state.DeletedNotes.Remove(change.Id);
            state.DeletedNoteFolders.Remove(change.Id);
            if (existing == null) state.Notes.Add(target);
            return true;
        }

        public static bool SameFolder(string? left, string? right) => left == null && right == null ||
            left != null && right != null && string.Equals(Canonical(left), Canonical(right), StringComparison.OrdinalIgnoreCase);

        private static string Canonical(string folder)
        {
            try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)); }
            catch (ArgumentException) { return folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        }
    }
}
