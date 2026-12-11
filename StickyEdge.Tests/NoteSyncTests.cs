using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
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
        public void CompletionFeedbackSurvivesQueuedSilentRequestsAndRequiresSuccessfulPass()
        {
            var silent = new FolderSyncRequest(RetryConflicts: true);
            var manual = new FolderSyncRequest(ReportSuccess: true, RetryConflicts: true);
            var picker = new FolderSyncRequest(ReportSuccess: true);
            foreach (var request in new[] { manual.Combine(silent), picker.Combine(silent), silent.Combine(manual) })
            {
                Assert.Equal("폴더 동기화를 마쳤습니다.", request.SuccessMessage(0, false));
                Assert.Null(request.SuccessMessage(1, false));
                Assert.Null(request.SuccessMessage(0, true));
                Assert.True(request.RetryConflicts);
            }
            Assert.Null(silent.SuccessMessage(0, false));
            Assert.Null(default(FolderSyncRequest).SuccessMessage(0, false));
        }

        [Fact]
        public void OrdinaryExchangeIgnoresNestedLiveAndPresenceSnapshots()
        {
            string folder = Folder("nested");
            foreach (string subtree in new[] { "live", "presence" })
            {
                var note = Note(subtree);
                string nested = Path.Combine(folder, subtree, note.Id);
                Directory.CreateDirectory(nested);
                string path = Path.Combine(nested, note.Id + ".stickyedge.json");
                File.WriteAllText(path, JsonSerializer.Serialize(NoteFolderSync.Snapshot(note)));
            }

            Assert.Empty(NoteFolderSync.Exchange(folder, Array.Empty<NoteRevision>()));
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
            var batches = NoteSyncRouting.Partition(state);
            Assert.Empty(batches.Single(batch => batch.Folder == global).Revisions);
            Assert.Null(Assert.Single(batches.Single(batch => batch.Folder == alternate).Revisions).Content);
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
        public void IncomingSharedNoteDropsAttachmentsWithMissingImageData()
        {
            string folder = Folder("share");
            var note = Note("shared note");
            Directory.CreateDirectory(folder);
            note.Attachments = [new("broken", null!), null!, new("valid", [1, 2, 3])];
            File.WriteAllText(NotePath(folder, note.Id), JsonSerializer.Serialize(new NoteRevision(note.Id, note.UpdatedAt, note)));
            var state = new AppState { SyncFolder = folder };

            var revision = Assert.Single(NoteFolderSync.Exchange(folder, []));
            Assert.Equal("valid", Assert.Single(revision.Content!.Attachments!).Name);
            Assert.True(NoteSyncRouting.ApplyIncoming(state, folder, revision));

            Assert.Equal("valid", Assert.Single(Assert.Single(state.Notes).Attachments!).Name);
        }

        [Fact]
        public void ExchangeRechecksTheSharedRevisionImmediatelyBeforeReplacingIt()
        {
            string folder = Folder("race");
            var note = Note("base");
            var basis = NoteFolderSync.Snapshot(note);
            NoteFolderSync.Exchange(folder, [basis]);
            note.SyncedVersion = basis.Version;
            note.UpdatedAt = basis.Version.AddSeconds(1);
            note.Text = "local edit";
            var local = NoteFolderSync.Snapshot(note);
            var peer = basis with { Version = basis.Version.AddSeconds(2), Content = new NoteData { Text = "peer edit" } };
            string path = NotePath(folder, note.Id);
            var exchange = typeof(NoteFolderSync).GetMethod("Exchange", BindingFlags.Static | BindingFlags.NonPublic)!;
            var exchanges = new List<NoteExchange>();

            exchange.Invoke(null, [folder, new[] { local }, exchanges,
                new Action(() => File.WriteAllText(path, JsonSerializer.Serialize(peer)))]);

            Assert.Equal("peer edit", JsonSerializer.Deserialize<NoteRevision>(File.ReadAllText(path))!.Content!.Text);
            Assert.Equal(SyncDecision.Conflict, Assert.Single(exchanges).Decision);
        }

        [Fact]
        public void MoveKeepsSourceWhenTheSameIdDestinationIsTruncated()
        {
            string source = Folder("source");
            string destination = Folder("destination");
            var note = Note("only valid copy");
            var revision = NoteFolderSync.Snapshot(note);
            NoteFolderSync.Exchange(source, [revision]);
            Directory.CreateDirectory(destination);
            File.WriteAllText(NotePath(destination, note.Id), "{");

            Assert.Equal(NoteMoveResult.DestinationUnavailable, NoteFolderSync.Move(source, destination, revision));
            Assert.True(File.Exists(NotePath(source, note.Id)));
            Assert.Equal("{", File.ReadAllText(NotePath(destination, note.Id)));
        }

        [Fact]
        public void MoveDoesNotReportSourceCleanupFailureBeforeWritingTheDestination()
        {
            string source = Folder("source");
            string destination = Folder("destination");
            var note = Note("local");
            Directory.CreateDirectory(source);
            File.WriteAllText(NotePath(source, note.Id), "{");

            var result = NoteFolderSync.Move(source, destination, NoteFolderSync.Snapshot(note));

            Assert.Equal(NoteMoveResult.SourceUnavailable, result);
            Assert.False(File.Exists(NotePath(destination, note.Id)));
            Assert.Equal("{", File.ReadAllText(NotePath(source, note.Id)));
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

        [Fact]
        public void Exchange_AcceptsAnOlderFolderEditWhenLocalMatchesTheBase()
        {
            string folder = Folder("clock-skew");
            var note = Note("base", folder);
            var state = new AppState();
            state.Notes.Add(note);
            var remote = NoteFolderSync.Snapshot(note) with
            {
                Version = note.UpdatedAt.AddHours(-1),
                Content = new NoteData { Text = "other PC" }
            };
            NoteFolderSync.Exchange(folder, new[] { remote });

            note.SyncedVersion = note.UpdatedAt;
            var batch = Assert.Single(NoteSyncRouting.Partition(state));
            var result = Assert.Single(NoteSyncRouting.ExchangeAll(new[] { batch }));
            var exchange = Assert.Single(result.Exchanges);
            Assert.True(NoteSyncRouting.ApplyIncoming(state, folder, exchange.Remote, exchange.Local));
            Assert.Equal("other PC", note.Text);
            Assert.Equal(remote.Version, note.SyncedVersion);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void Exchange_LeavesBothVersionsAloneWhenEditsConflict(bool deleteLocally, bool deleteRemotely)
        {
            string folder = Folder("conflict");
            var note = Note("ours", folder);
            note.SyncedVersion = note.UpdatedAt.AddSeconds(-2);
            var local = NoteFolderSync.Snapshot(note);
            if (deleteLocally) local = local with { Content = null };
            var remote = local with
            {
                Version = local.Version.AddSeconds(-1),
                Content = deleteRemotely ? null : new NoteData { Text = "theirs" }
            };
            NoteFolderSync.Exchange(folder, new[] { remote });
            string path = NotePath(folder, local.Id);
            string before = File.ReadAllText(path);
            var result = Assert.Single(NoteSyncRouting.ExchangeAll(new[] { new FolderSyncBatch(folder, new[] { local }) }));
            Assert.Equal(before, File.ReadAllText(path));
            Assert.Equal(SyncDecision.Conflict, Assert.Single(result.Exchanges).Decision);
        }

        [Theory]
        [InlineData(0, 0, "same", SyncDecision.Unchanged)]
        [InlineData(1, 0, "different", SyncDecision.Publish)]
        [InlineData(0, -1, "different", SyncDecision.Receive)]
        [InlineData(1, 2, "same", SyncDecision.RecordBase)]
        [InlineData(1, 2, "different", SyncDecision.Conflict)]
        [InlineData(1, 1, "different", SyncDecision.Conflict)]
        public void Decide_UsesChangesSinceTheLastExchange(int localOffset, int remoteOffset, string remoteText, SyncDecision expected)
        {
            var basis = DateTimeOffset.UnixEpoch;
            var note = Note("same");
            var local = NoteFolderSync.Snapshot(note) with { Version = basis.AddTicks(localOffset), BaseVersion = basis };
            var remote = local with { Version = basis.AddTicks(remoteOffset), Content = new NoteData { Text = remoteText } };
            Assert.Equal(expected, NoteFolderSync.Decide(local, remote));
        }

        [Fact]
        public void Decide_WithoutABaseUsesNewerVersionEvenForDeletion()
        {
            var local = NoteFolderSync.Snapshot(Note("mine"));
            var remote = local with { Version = local.Version.AddTicks(1), Content = null };
            Assert.Equal(SyncDecision.Receive, NoteFolderSync.Decide(local, remote));
            Assert.Equal(SyncDecision.Publish, NoteFolderSync.Decide(remote, local));
        }

        [Fact]
        public void KeepMine_AdvancesPastTheRemoteVersionAndGuardsAgainstAnotherFolderEdit()
        {
            string folder = Folder("resolve");
            var local = NoteFolderSync.Snapshot(Note("mine"));
            var remote = local with { Version = local.Version.AddHours(2), Content = null };
            NoteFolderSync.Exchange(folder, new[] { remote });
            Assert.Null(NoteFolderSync.Resolve(folder, local, local, keepMine: true, local.Version));
            var written = NoteFolderSync.Resolve(folder, local, remote, keepMine: true, local.Version);
            Assert.NotNull(written);
            Assert.Equal(remote.Version.AddTicks(1), written.Version);
            Assert.Equal("mine", written.Content?.Text);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void UseTheFolderVersion_AppliesAnOlderEditOrDeletionAndRecordsItsBase(bool deleteLocally)
        {
            string folder = Folder("choose-folder");
            var note = Note("mine", folder);
            note.SyncedVersion = note.UpdatedAt.AddMinutes(-2);
            var state = new AppState();
            state.Notes.Add(note);
            if (deleteLocally) NoteSyncRouting.RecordDeletion(state, note, note.UpdatedAt);
            var local = Assert.Single(Assert.Single(NoteSyncRouting.Partition(state)).Revisions);
            var remote = local with
            {
                Version = note.UpdatedAt.AddMinutes(-1),
                Content = deleteLocally ? new NoteData { Text = "theirs" } : null
            };
            NoteFolderSync.Exchange(folder, new[] { remote });
            string path = NotePath(folder, note.Id);
            string before = File.ReadAllText(path);

            var received = NoteFolderSync.Resolve(folder, local, remote, keepMine: false, note.UpdatedAt);
            Assert.NotNull(received);
            Assert.True(NoteSyncRouting.ApplyIncoming(state, folder, received, local));
            Assert.Equal(before, File.ReadAllText(path));
            var rebased = Assert.Single(Assert.Single(NoteSyncRouting.Partition(state)).Revisions);
            Assert.Equal(remote.Version, rebased.BaseVersion);
            Assert.Equal(remote.Version, rebased.Version);
            Assert.Equal(remote.Content?.Text, rebased.Content?.Text);
        }

        [Fact]
        public void DeletionCarriesTheBaseAndFolderChangeClearsBases()
        {
            var state = new AppState { SyncFolder = Folder("old") };
            var note = Note("deleted");
            var remaining = Note("remaining");
            note.SyncedVersion = note.UpdatedAt;
            remaining.SyncedVersion = remaining.UpdatedAt;
            state.Notes.AddRange(new[] { note, remaining });
            NoteSyncRouting.RecordDeletion(state, note, note.UpdatedAt);
            var deletion = Assert.Single(NoteSyncRouting.Partition(state)).Revisions.Single(revision => revision.Id == note.Id);
            Assert.Equal(note.SyncedVersion, deletion.BaseVersion);
            Assert.True(deletion.Version > note.UpdatedAt);

            NoteSyncRouting.SetDefaultFolder(state, Folder("new"));
            Assert.All(Assert.Single(NoteSyncRouting.Partition(state)).Revisions, revision => Assert.Null(revision.BaseVersion));
        }

        [Fact]
        public void EmptyInstallation_CanPullNotesFromItsDefaultFolder()
        {
            string folder = Folder("first-sync");
            var remote = NoteFolderSync.Snapshot(Note("new to this PC"));
            NoteFolderSync.Exchange(folder, new[] { remote });
            var state = new AppState { SyncFolder = folder };
            var result = Assert.Single(NoteSyncRouting.ExchangeAll(NoteSyncRouting.Partition(state)));
            var exchange = Assert.Single(result.Exchanges);
            Assert.Equal(SyncDecision.Receive, exchange.Decision);
            Assert.True(NoteSyncRouting.ApplyIncoming(state, folder, exchange.Remote, exchange.Local));
            Assert.Equal(remote.Version, Assert.Single(state.Notes).SyncedVersion);
        }

        [Fact]
        public void Move_RefusesAnOlderButDivergentSourceRevision()
        {
            string source = Folder("source");
            string destination = Folder("destination");
            var local = NoteFolderSync.Snapshot(Note("edited here"));
            local = local with { BaseVersion = local.Version.AddMinutes(-1) };
            var remote = local with { Version = local.Version.AddMinutes(-2), Content = new NoteData { Text = "edited there" } };
            NoteFolderSync.Exchange(source, new[] { remote });
            Assert.Equal(NoteMoveResult.SourceIsNewer, NoteFolderSync.Move(source, destination, local));
            Assert.True(File.Exists(NotePath(source, local.Id)));
            Assert.False(File.Exists(NotePath(destination, local.Id)));
        }

        [Fact]
        public void PublishCompletion_PreservesAnEditMadeWhileSyncWasRunning()
        {
            var note = Note("first edit", Folder("queued"));
            var state = new AppState();
            state.Notes.Add(note);
            var sent = NoteFolderSync.Snapshot(note);
            note.UpdatedAt = sent.Version.AddTicks(1);
            note.Text = "latest edit";

            Assert.True(NoteSyncRouting.RecordBase(state, note.SyncFolder!, sent, sent.Version));
            Assert.Equal(sent.Version, note.SyncedVersion);
            Assert.Equal("latest edit", note.Text);
            Assert.Equal(SyncDecision.Publish, NoteFolderSync.Decide(NoteFolderSync.Snapshot(note), sent));
        }

        [Fact]
        public void Presence_ExpiresUnchangedHeartbeatsOnReaderClockAndRemovesStoppedClients()
        {
            string folder = Folder("presence");
            string note = Guid.NewGuid().ToString("N");
            var writer = new NotePresence(Guid.NewGuid(), "Kim");
            var reader = new NotePresence(Guid.NewGuid(), "Lee");
            writer.Update(folder, note, editing: true, TimeSpan.Zero);
            Assert.Empty(reader.Poll(folder, note, TimeSpan.FromHours(42)));
            writer.Update(folder, note, editing: true, TimeSpan.FromSeconds(3));
            var refreshed = TimeSpan.FromHours(42) + TimeSpan.FromSeconds(8);
            Assert.Equal("Kim", Assert.Single(reader.Poll(folder, note, refreshed)));
            Assert.Empty(reader.Poll(folder, note, refreshed + TimeSpan.FromSeconds(12)));

            writer.Update(folder, note, editing: true, TimeSpan.FromSeconds(6));
            Assert.Equal("Kim", Assert.Single(reader.Poll(folder, note, refreshed + TimeSpan.FromSeconds(13))));
            writer.Update(folder, note, editing: false, TimeSpan.FromSeconds(7));
            Assert.Empty(reader.Poll(folder, note, refreshed + TimeSpan.FromSeconds(14)));
            Assert.Empty(Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories));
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
