using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using StickyEdge;
using Xunit;

namespace StickyEdge.Tests
{
    public sealed class NoteSyncTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "StickyEdgeSyncTests_" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }

        [Fact]
        public void Partition_UsesOnlyEachNotesEffectiveFolder_AndKeepsOverridesActiveWithoutGlobalSync()
        {
            string global = Folder("global");
            string alternate = Folder("alternate");
            var state = new AppState { SyncFolder = global };
            var defaultNote = Note("default");
            var overridden = Note("overridden", alternate);
            state.Notes.Add(defaultNote);
            state.Notes.Add(overridden);

            var batches = NoteSyncRouting.Partition(state).ToDictionary(batch => batch.Folder);

            Assert.Equal(defaultNote.Id, Assert.Single(batches[global].Revisions).Id);
            Assert.Equal(overridden.Id, Assert.Single(batches[alternate].Revisions).Id);

            state.SyncFolder = null;
            var withoutGlobal = Assert.Single(NoteSyncRouting.Partition(state));
            Assert.Equal(alternate, withoutGlobal.Folder);
            Assert.Equal(overridden.Id, Assert.Single(withoutGlobal.Revisions).Id);
        }

        [Fact]
        public void IncomingRevision_FromWrongFolder_CannotChangeExistingNote()
        {
            string global = Folder("global");
            string wrong = Folder("wrong");
            var now = DateTimeOffset.UtcNow;
            var state = new AppState { SyncFolder = global };
            var local = Note("local");
            local.Text = "local";
            local.UpdatedAt = now;
            state.Notes.Add(local);
            var remote = NoteFolderSync.Snapshot(new NoteData
            {
                Id = local.Id,
                Text = "wrong folder",
                UpdatedAt = now.AddMinutes(1)
            });

            Assert.False(NoteSyncRouting.ApplyIncoming(state, wrong, remote));
            Assert.Equal("local", local.Text);
            Assert.Null(local.SyncFolder);
        }

        [Fact]
        public void IncomingNewNote_FromNonGlobalFolder_KeepsThatFolderAsOverride()
        {
            string global = Folder("global");
            string alternate = Folder("alternate");
            var state = new AppState { SyncFolder = global };
            var remote = Note("remote");
            remote.Text = "received";

            Assert.True(NoteSyncRouting.ApplyIncoming(state, alternate, NoteFolderSync.Snapshot(remote)));

            var received = Assert.Single(state.Notes);
            Assert.Equal("received", received.Text);
            Assert.Equal(alternate, received.SyncFolder);
        }

        [Fact]
        public void DeletedOverride_RoutesTombstoneToItsFolder_AndRejectsOlderContent()
        {
            string global = Folder("global");
            string alternate = Folder("alternate");
            var deletedAt = DateTimeOffset.UtcNow;
            var state = new AppState { SyncFolder = global };
            var note = Note("delete me", alternate);
            note.UpdatedAt = deletedAt.AddMinutes(-1);
            state.Notes.Add(note);
            var oldContent = NoteFolderSync.Snapshot(note);

            NoteSyncRouting.RecordDeletion(state, note, deletedAt);

            Assert.Empty(state.Notes);
            var batch = Assert.Single(NoteSyncRouting.Partition(state));
            Assert.Equal(alternate, batch.Folder);
            Assert.Null(Assert.Single(batch.Revisions).Content);
            Assert.False(NoteSyncRouting.ApplyIncoming(state, alternate, oldContent));
            Assert.Empty(state.Notes);
        }

        [Fact]
        public void LegacyTombstoneWithoutFolder_OnlyAcceptsItsGlobalFolder()
        {
            string global = Folder("global");
            string wrong = Folder("wrong");
            var deletedAt = DateTimeOffset.UtcNow;
            var state = new AppState { SyncFolder = global };
            var remote = Note("same id");
            state.DeletedNotes[remote.Id] = deletedAt;
            remote.UpdatedAt = deletedAt.AddMinutes(1);

            Assert.False(NoteSyncRouting.ApplyIncoming(state, wrong, NoteFolderSync.Snapshot(remote)));
            Assert.Empty(state.Notes);
        }

        [Fact]
        public void Snapshot_DoesNotPutDeviceLocalFolderInSharedJson()
        {
            var note = Note("private path", Folder("private"));

            string json = JsonSerializer.Serialize(NoteFolderSync.Snapshot(note));

            Assert.DoesNotContain("SyncFolder", json, StringComparison.Ordinal);
            Assert.DoesNotContain(note.SyncFolder!, json, StringComparison.Ordinal);
        }

        [Fact]
        public void Move_WritesDestinationBeforeRemovingSource()
        {
            string source = Folder("source");
            string destination = Folder("destination");
            var note = Note("move");
            var revision = NoteFolderSync.Snapshot(note);
            Assert.Empty(NoteFolderSync.Exchange(source, new[] { revision }));

            Assert.Equal(NoteMoveResult.Moved, NoteFolderSync.Move(source, destination, revision));

            Assert.False(File.Exists(NotePath(source, note.Id)));
            Assert.True(File.Exists(NotePath(destination, note.Id)));
        }

        [Fact]
        public void Move_KeepsSourceWhenDestinationCannotBeWritten()
        {
            string source = Folder("source");
            string destinationFile = Path.Combine(_root, "not-a-folder");
            Directory.CreateDirectory(_root);
            File.WriteAllText(destinationFile, "occupied");
            var note = Note("move");
            var revision = NoteFolderSync.Snapshot(note);
            Assert.Empty(NoteFolderSync.Exchange(source, new[] { revision }));

            Assert.Equal(NoteMoveResult.DestinationUnavailable, NoteFolderSync.Move(source, destinationFile, revision));
            Assert.True(File.Exists(NotePath(source, note.Id)));
        }

        [Fact]
        public void Move_RefusesToOverwriteOrRemoveANewerRevision()
        {
            string source = Folder("source");
            string destination = Folder("destination");
            var now = DateTimeOffset.UtcNow;
            var note = Note("move");
            note.UpdatedAt = now;
            var current = NoteFolderSync.Snapshot(note);
            var newer = current with { Version = now.AddMinutes(1) };
            Assert.Empty(NoteFolderSync.Exchange(source, new[] { newer }));

            Assert.Equal(NoteMoveResult.SourceIsNewer, NoteFolderSync.Move(source, destination, current));
            Assert.True(File.Exists(NotePath(source, note.Id)));
            Assert.False(File.Exists(NotePath(destination, note.Id)));
        }

        [Fact]
        public void Move_RefusesANewerDestinationAndKeepsTheSourceAssignmentSafe()
        {
            string source = Folder("source");
            string destination = Folder("destination");
            var now = DateTimeOffset.UtcNow;
            var note = Note("move");
            note.UpdatedAt = now;
            var current = NoteFolderSync.Snapshot(note);
            Assert.Empty(NoteFolderSync.Exchange(source, new[] { current }));
            Assert.Empty(NoteFolderSync.Exchange(destination, new[] { current with { Version = now.AddMinutes(1) } }));

            Assert.Equal(NoteMoveResult.DestinationIsNewer, NoteFolderSync.Move(source, destination, current));
            Assert.True(File.Exists(NotePath(source, note.Id)));
        }

        [Fact]
        public void Move_IgnoresANewerUnrelatedNoteInTheDestination()
        {
            string source = Folder("source");
            string destination = Folder("destination");
            var now = DateTimeOffset.UtcNow;
            var note = Note("move");
            note.UpdatedAt = now;
            var current = NoteFolderSync.Snapshot(note);
            Assert.Empty(NoteFolderSync.Exchange(source, new[] { current }));
            var unrelated = NoteFolderSync.Snapshot(Note("unrelated")) with { Version = now.AddMinutes(1) };
            Assert.Empty(NoteFolderSync.Exchange(destination, new[] { unrelated }));

            Assert.Equal(NoteMoveResult.Moved, NoteFolderSync.Move(source, destination, current));

            Assert.False(File.Exists(NotePath(source, note.Id)));
            Assert.True(File.Exists(NotePath(destination, note.Id)));
        }

        [Fact]
        public void DefaultTombstone_FollowsAChangedDefaultFolder_AndStopsWhenDefaultSyncStops()
        {
            string original = Folder("original");
            string replacement = Folder("replacement");
            var deletedAt = DateTimeOffset.UtcNow;
            var state = new AppState { SyncFolder = original };
            var note = Note("default");
            state.Notes.Add(note);

            NoteSyncRouting.RecordDeletion(state, note, deletedAt);

            Assert.False(state.DeletedNoteFolders.ContainsKey(note.Id));
            Assert.Equal(original, Assert.Single(NoteSyncRouting.Partition(state)).Folder);

            state.SyncFolder = replacement;
            Assert.Equal(replacement, Assert.Single(NoteSyncRouting.Partition(state)).Folder);
            var newer = NoteFolderSync.Snapshot(note) with { Version = deletedAt.AddMinutes(1) };
            Assert.False(NoteSyncRouting.ApplyIncoming(state, original, newer));

            state.SyncFolder = null;
            Assert.Empty(NoteSyncRouting.Partition(state));
            Assert.False(NoteSyncRouting.ApplyIncoming(state, replacement, newer));
        }

        [Fact]
        public void IncomingDefaultFolderDeletion_DoesNotBecomeAPerNoteOverride()
        {
            string global = Folder("global");
            var state = new AppState { SyncFolder = global };
            var note = Note("default");
            state.Notes.Add(note);

            Assert.True(NoteSyncRouting.ApplyIncoming(
                state, global, new NoteRevision(note.Id, note.UpdatedAt.AddMinutes(1), null)));

            Assert.False(state.DeletedNoteFolders.ContainsKey(note.Id));
            state.SyncFolder = null;
            Assert.Empty(NoteSyncRouting.Partition(state));
        }

        [Fact]
        public void TombstoneOnlyOverrideFolder_DoesNotImportUnknownNotes()
        {
            string alternate = Folder("alternate");
            var state = new AppState();
            var deleted = Note("deleted", alternate);
            NoteSyncRouting.RecordDeletion(state, deleted, DateTimeOffset.UtcNow);
            var batch = Assert.Single(NoteSyncRouting.Partition(state));
            Assert.Equal(alternate, batch.Folder);
            Assert.Equal(deleted.Id, Assert.Single(batch.Revisions).Id);
            var unknown = NoteFolderSync.Snapshot(Note("unknown"));

            Assert.False(NoteSyncRouting.ApplyIncoming(state, alternate, unknown));
            Assert.Empty(state.Notes);
        }

        [Fact]
        public void UnsyncedExistingOrDeletedNote_CannotBeChangedFromAnotherFolder()
        {
            string other = Folder("other");
            var now = DateTimeOffset.UtcNow;
            var state = new AppState();
            var existing = Note("existing");
            existing.UpdatedAt = now;
            state.Notes.Add(existing);
            var incomingExisting = NoteFolderSync.Snapshot(existing) with { Version = now.AddMinutes(1) };
            var deleted = Note("deleted");
            state.DeletedNotes[deleted.Id] = now;
            var incomingDeleted = NoteFolderSync.Snapshot(deleted) with { Version = now.AddMinutes(1) };

            Assert.False(NoteSyncRouting.ApplyIncoming(state, other, incomingExisting));
            Assert.False(NoteSyncRouting.ApplyIncoming(state, other, incomingDeleted));
            Assert.Same(existing, Assert.Single(state.Notes));
            Assert.True(state.DeletedNotes.ContainsKey(deleted.Id));
        }

        [Fact]
        public void ExchangeAll_ContinuesOtherFoldersWhenOneFolderIsUnavailable()
        {
            string good = Folder("good");
            string unavailable = Path.Combine(_root, "not-a-folder");
            Directory.CreateDirectory(_root);
            File.WriteAllText(unavailable, "occupied");
            var goodRevision = NoteFolderSync.Snapshot(Note("good"));
            var badRevision = NoteFolderSync.Snapshot(Note("bad"));

            var results = NoteSyncRouting.ExchangeAll(new[]
            {
                new FolderSyncBatch(unavailable, new[] { badRevision }),
                new FolderSyncBatch(good, new[] { goodRevision })
            });

            Assert.NotNull(results.Single(result => result.Folder == unavailable).Error);
            Assert.Null(results.Single(result => result.Folder == good).Error);
            Assert.True(File.Exists(NotePath(good, goodRevision.Id)));
        }

        private NoteData Note(string text, string? syncFolder = null) => new()
        {
            Id = Guid.NewGuid().ToString("N"),
            Text = text,
            UpdatedAt = DateTimeOffset.UtcNow,
            SyncFolder = syncFolder
        };

        private string Folder(string name) => Path.Combine(_root, name, "StickyEdge Notes");
        private static string NotePath(string folder, string id) => Path.Combine(folder, id + ".stickyedge.json");
    }
}
