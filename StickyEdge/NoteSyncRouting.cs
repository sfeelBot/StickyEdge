using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StickyEdge
{
    public sealed record FolderSyncBatch(string Folder, IReadOnlyList<NoteRevision> Revisions);
    public sealed record FolderSyncResult(string Folder, IReadOnlyList<NoteExchange> Exchanges, Exception? Error);

    public static class NoteSyncRouting
    {
        public static bool ShouldPreserveLiveDraft(NoteData note, NoteData seed) =>
            !note.LiveSync && note.SyncedVersion != note.UpdatedAt && LiveNoteDocument.DiffersFromSeed(note, seed);

        public static string? EffectiveFolder(NoteData note, string? globalFolder) =>
            note.Personal ? null : note.SyncFolder ?? globalFolder;

        public static bool IsLiveFenced(AppState state, string id) =>
            state.LeftLiveNotes.Contains(id) || state.ReservedLiveNotes.Contains(id) || Find(state, id)?.LiveSync == true;

        public static bool CanChangeDefaultFolder(AppState state, string? folder) =>
            SameFolder(state.SyncFolder, folder) || !state.Notes.Any(note =>
                !note.Personal && note.SyncFolder == null && IsLiveFenced(state, note.Id));

        public static NoteData MakePersonalCopy(AppState state, NoteData note)
        {
            var copy = NoteFolderSync.Snapshot(note).Content!;
            copy.Id = Guid.NewGuid().ToString("N");
            copy.Personal = true;
            copy.X = note.X;
            copy.Y = note.Y;
            copy.MonitorName = note.MonitorName;
            copy.Width = note.Width;
            copy.Height = note.Height;
            copy.Side = note.Side;
            copy.Pinned = note.Pinned;
            copy.Opacity = note.Opacity;
            copy.Closed = note.Closed;
            copy.UpdatedAt = DateTimeOffset.UtcNow;
            state.LeftLiveNotes.Add(note.Id);
            state.ReservedLiveNotes.Remove(note.Id);
            state.Notes.Remove(note);
            state.Notes.Add(copy);
            return copy;
        }

        public static IReadOnlyList<FolderSyncBatch> Partition(AppState state)
        {
            var revisions = new List<(string Folder, NoteRevision Revision)>();
            foreach (var note in state.Notes)
            {
                if (!IsLiveFenced(state, note.Id) && EffectiveFolder(note, state.SyncFolder) is string folder)
                    revisions.Add((folder, NoteFolderSync.Snapshot(note)));
            }
            foreach (var deleted in state.DeletedNotes)
            {
                string? folder = state.DeletedNoteFolders.TryGetValue(deleted.Key, out var recorded)
                    ? recorded : state.SyncFolder;
                if (folder != null && Guid.TryParse(deleted.Key, out _) && !IsLiveFenced(state, deleted.Key))
                    revisions.Add((folder, new NoteRevision(deleted.Key, deleted.Value, null)
                    {
                        BaseVersion = state.DeletedNoteSyncedVersions.TryGetValue(deleted.Key, out var basis) ? basis : null
                    }));
            }
            var batches = revisions.GroupBy(item => Canonical(item.Folder), StringComparer.OrdinalIgnoreCase)
                .Select(group => new FolderSyncBatch(group.First().Folder, group.Select(item => item.Revision).ToArray()))
                .ToList();
            if (state.SyncFolder is string defaultFolder && !batches.Any(batch => SameFolder(batch.Folder, defaultFolder)))
                batches.Add(new(defaultFolder, Array.Empty<NoteRevision>()));
            return batches;
        }

        public static IReadOnlyList<FolderSyncResult> ExchangeAll(IEnumerable<FolderSyncBatch> batches)
        {
            var results = new List<FolderSyncResult>();
            foreach (var batch in batches)
            {
                var exchanges = new List<NoteExchange>();
                try
                {
                    NoteFolderSync.Exchange(batch.Folder, batch.Revisions, exchanges);
                    results.Add(new(batch.Folder, exchanges, null));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
                {
                    results.Add(new(batch.Folder, exchanges, error));
                }
            }
            return results;
        }

        public static void RecordDeletion(AppState state, NoteData note, DateTimeOffset deletedAt)
        {
            if (IsLiveFenced(state, note.Id)) return;
            string? folder = EffectiveFolder(note, state.SyncFolder);
            state.Notes.Remove(note);
            if (note.Personal || !Guid.TryParse(note.Id, out _)) return;
            state.DeletedNotes[note.Id] = NoteFolderSync.NextVersion(deletedAt, note.UpdatedAt);
            if (note.SyncedVersion is DateTimeOffset basis) state.DeletedNoteSyncedVersions[note.Id] = basis;
            if (folder == null || SameFolder(folder, state.SyncFolder)) state.DeletedNoteFolders.Remove(note.Id);
            else state.DeletedNoteFolders[note.Id] = folder;
        }

        public static void SetDefaultFolder(AppState state, string? folder)
        {
            if (!CanChangeDefaultFolder(state, folder)) return;
            if (!SameFolder(state.SyncFolder, folder))
            {
                foreach (var note in state.Notes.Where(note => note.SyncFolder == null)) note.SyncedVersion = null;
                foreach (string id in state.DeletedNoteSyncedVersions.Keys.ToArray())
                    if (!state.DeletedNoteFolders.ContainsKey(id)) state.DeletedNoteSyncedVersions.Remove(id);
            }
            state.SyncFolder = folder;
        }

        public static bool MatchesLocal(AppState state, string folder, NoteRevision expected)
        {
            if (IsLiveFenced(state, expected.Id)) return false;
            var note = Find(state, expected.Id);
            if (note != null)
                return expected.Content != null && note.UpdatedAt == expected.Version &&
                    note.SyncedVersion == expected.BaseVersion && SameFolder(EffectiveFolder(note, state.SyncFolder), folder);

            return expected.Content == null && state.DeletedNotes.TryGetValue(expected.Id, out var version) &&
                version == expected.Version && SameFolder(DeletedFolder(state, expected.Id), folder) &&
                (state.DeletedNoteSyncedVersions.TryGetValue(expected.Id, out var basis) ? (DateTimeOffset?)basis : null) == expected.BaseVersion;
        }

        public static bool RecordBase(AppState state, string folder, NoteRevision sent, DateTimeOffset version)
        {
            if (IsLiveFenced(state, sent.Id)) return false;
            var note = Find(state, sent.Id);
            bool matches = MatchesLocal(state, folder, sent);
            if (note != null && SameFolder(EffectiveFolder(note, state.SyncFolder), folder))
            {
                if (note.SyncedVersion == version && (!matches || note.UpdatedAt == version)) return false;
                note.SyncedVersion = version;
                if (matches) note.UpdatedAt = version;
                else if (note.UpdatedAt == version) note.UpdatedAt = NoteFolderSync.NextVersion(version, version);
                return true;
            }
            if (!state.DeletedNotes.TryGetValue(sent.Id, out var deleted) || !SameFolder(DeletedFolder(state, sent.Id), folder))
                return false;
            state.DeletedNoteSyncedVersions[sent.Id] = version;
            if (matches) state.DeletedNotes[sent.Id] = version;
            else if (deleted == version) state.DeletedNotes[sent.Id] = NoteFolderSync.NextVersion(version, version);
            return true;
        }

        public static bool CanApplyIncoming(AppState state, string folder, NoteRevision change, NoteRevision? expected = null)
        {
            if (IsLiveFenced(state, change.Id)) return false;
            if (expected != null) return MatchesLocal(state, folder, expected);
            var existing = Find(state, change.Id);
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

        public static bool ApplyIncoming(AppState state, string folder, NoteRevision change, NoteRevision? expected = null)
        {
            if (!CanApplyIncoming(state, folder, change, expected)) return false;
            var existing = Find(state, change.Id);
            if (change.Content == null)
            {
                if (existing != null) state.Notes.Remove(existing);
                state.DeletedNotes[change.Id] = change.Version;
                state.DeletedNoteSyncedVersions[change.Id] = change.Version;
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
            target.SyncedVersion = change.Version;
            state.DeletedNotes.Remove(change.Id);
            state.DeletedNoteFolders.Remove(change.Id);
            state.DeletedNoteSyncedVersions.Remove(change.Id);
            if (existing == null) state.Notes.Add(target);
            return true;
        }

        private static NoteData? Find(AppState state, string id) =>
            state.Notes.FirstOrDefault(note => string.Equals(note.Id, id, StringComparison.OrdinalIgnoreCase));

        private static string? DeletedFolder(AppState state, string id) =>
            state.DeletedNoteFolders.TryGetValue(id, out var folder) ? folder : state.SyncFolder;

        public static bool SameFolder(string? left, string? right) => left == null && right == null ||
            left != null && right != null && string.Equals(Canonical(left), Canonical(right), StringComparison.OrdinalIgnoreCase);

        internal static string Canonical(string folder)
        {
            try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)); }
            catch (ArgumentException) { return folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        }
    }
}
