using System;
using System.IO;
using System.Linq;
using Xunit;

namespace StickyEdge.Tests
{
    public sealed class LiveNoteIntegrationTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "StickyEdgeB2_" + Guid.NewGuid().ToString("N"));
        private const string Id = "51123123456789012345678901234567";
        private string Share => Path.Combine(_root, "share");

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Fact]
        public void TwoEditsBeforeReceivingPeerPatchUseTheirOwnVisibleBasis()
        {
            var local = new LiveNoteStore(Share, Path.Combine(_root, "local"));
            var peer = new LiveNoteStore(Share, Path.Combine(_root, "peer"));
            local.Enable(Id, new NoteData { Text = "ab" });
            var basis = local.Load(Id)!;
            var peerBasis = peer.Load(Id)!;
            peer.SaveEdit(Id, new NoteData { Text = "aXb" }, peerBasis);
            peer.Flush(Id);
            Assert.Equal("aXb", local.Load(Id)!.Content.Text);
            var first = local.StageEdit(Id, new NoteData { Text = "ab!" }, basis)!;
            Assert.Equal("ab!", first.Content.Text);
            Assert.Equal(3, LiveNoteView.MapOffset(first, local.LoadedView(Id)!, 2, title: false));
            var second = local.StageEdit(Id, new NoteData { Text = "ab!한" }, first)!;
            Assert.Equal("ab!한", second.Content.Text);
            local.PersistPending(Id);
            local.Flush(Id);
            Assert.Equal("aXb!한", peer.Load(Id)!.Content.Text);
        }

        [Fact]
        public void LocalQueueRetainsOrderedEditsWhenJournalCannotBeWritten()
        {
            string root = Path.Combine(_root, "local");
            var store = new LiveNoteStore(Share, root);
            store.Enable(Id, new NoteData { Text = "ab" });
            var basis = store.Load(Id)!;
            string blocked = Path.Combine(root, "live-pending");
            File.WriteAllText(blocked, "");
            var first = store.StageEdit(Id, new NoteData { Text = "ab!" }, basis)!;
            store.StageEdit(Id, new NoteData { Text = "ab!한" }, first);
            Assert.ThrowsAny<IOException>(() => store.PersistPending(Id));
            Assert.ThrowsAny<IOException>(() => store.Flush(Id));
            File.Delete(blocked);
            store.PersistPending(Id);
            var restart = new LiveNoteStore(Share, root);
            Assert.Equal("ab!한", restart.Load(Id)!.Content.Text);
        }

        [Fact]
        public void IncompleteSeedFencesOrdinarySnapshotAndStaleConflict()
        {
            var note = new NoteData { Id = Id, Text = "draft", UpdatedAt = DateTimeOffset.UtcNow };
            var revision = NoteFolderSync.Snapshot(note);
            NoteFolderSync.Exchange(Share, new[] { revision });
            string path = Path.Combine(Share, Id + ".stickyedge.json");
            string original = File.ReadAllText(path);
            string live = Path.Combine(Share, "live", Id);
            Directory.CreateDirectory(live);
            File.WriteAllText(Path.Combine(live, "seed.json"), "{");
            var state = new AppState { SyncFolder = Share, Notes = [note] };
            state.ReservedLiveNotes.Add(Id);
            var updated = revision with { Version = revision.Version.AddSeconds(1), Content = new() { Text = "new" } };
            Assert.Empty(NoteFolderSync.Exchange(Share, new[] { updated }));
            Assert.Equal(original, File.ReadAllText(path));
            Assert.Null(NoteFolderSync.Resolve(Share, updated, revision, true, DateTimeOffset.UtcNow));
            Assert.False(NoteSyncRouting.CanApplyIncoming(state, Share, revision, revision));
            Assert.False(NoteSyncRouting.RecordBase(state, Share, revision, revision.Version));
            Assert.Equal(NoteMoveResult.LiveNote, NoteFolderSync.Move(Share, Path.Combine(_root, "destination"), updated));
            Assert.Equal(NoteMoveResult.LiveNote, NoteFolderSync.Move(null, Share, updated));
            Assert.Equal("draft", note.Text);
        }

        [Fact]
        public void StaleSyncedNoteAdoptsLiveSeedWithoutPersonalCopy()
        {
            var local = new NoteData { Text = "older shared text", UpdatedAt = DateTimeOffset.UnixEpoch };
            local.SyncedVersion = local.UpdatedAt;

            Assert.False(NoteSyncRouting.ShouldPreserveLiveDraft(local, new NoteData { Text = "new shared text" }));
        }

        [Theory]
        [InlineData(true, "my local draft", true)]
        [InlineData(false, "my local draft", true)]
        [InlineData(true, "shared text", false)]
        public void OnlyDivergentUnsyncedDraftsNeedAPersonalCopy(bool hasBase, string text, bool preserve)
        {
            var local = new NoteData { Text = text, UpdatedAt = DateTimeOffset.UnixEpoch };
            if (hasBase) local.SyncedVersion = local.UpdatedAt.AddMinutes(-1);

            Assert.Equal(preserve, NoteSyncRouting.ShouldPreserveLiveDraft(local, new NoteData { Text = "shared text" }));
        }

        [Fact]
        public void TurnOffKeepsANewPersonalCopyAndRemembersThePreviousId()
        {
            var note = new NoteData { Id = Id, Text = "my draft", LiveSync = true, X = 42 };
            var state = new AppState { SyncFolder = Share, Notes = [note] };
            Assert.False(NoteSyncRouting.CanChangeDefaultFolder(state, null));
            NoteSyncRouting.SetDefaultFolder(state, null);
            Assert.Equal(Share, state.SyncFolder);
            var copy = NoteSyncRouting.MakePersonalCopy(state, note);
            Assert.NotEqual(Id, copy.Id);
            Assert.False(copy.LiveSync);
            Assert.Equal("my draft", copy.Text);
            Assert.Equal(42, copy.X);
            Assert.Null(NoteSyncRouting.EffectiveFolder(copy, Share));
            Assert.Contains(Id, state.LeftLiveNotes);
            Assert.True(NoteSyncRouting.CanChangeDefaultFolder(state, null));
            Assert.Empty(NoteSyncRouting.Partition(state).SelectMany(batch => batch.Revisions));
            var disk = new Store(Path.Combine(_root, "state.json"));
            disk.Save(state);
            var reopened = disk.Load();
            Assert.Contains(Id, reopened.LeftLiveNotes);
            var personal = Assert.Single(reopened.Notes);
            Assert.Null(NoteSyncRouting.EffectiveFolder(personal, Share));
            NoteSyncRouting.RecordDeletion(reopened, personal, DateTimeOffset.UtcNow);
            Assert.Empty(reopened.Notes);
            Assert.Empty(NoteSyncRouting.Partition(reopened).SelectMany(batch => batch.Revisions));
        }

        [Fact]
        public void SelectionMapsToSurvivingAtomsWhenAPeerDeletesAnAnchor()
        {
            var store = new LiveNoteStore(Share, Path.Combine(_root, "local"));
            var peer = new LiveNoteStore(Share, Path.Combine(_root, "peer"));
            store.Enable(Id, new NoteData { Text = "한😀bc" });
            var before = store.Load(Id)!;
            peer.SaveEdit(Id, new NoteData { Text = "한bc" }, peer.Load(Id)!);
            peer.Flush(Id);
            var after = store.Load(Id)!;
            Assert.Equal(1, LiveNoteView.MapOffset(before, after, 3, title: false));
            Assert.Equal(2, LiveNoteView.MapOffset(before, after, 4, title: false));
        }
    }
}
