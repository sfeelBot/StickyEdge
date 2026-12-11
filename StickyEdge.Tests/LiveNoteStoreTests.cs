using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using StickyEdge;
using Xunit;

namespace StickyEdge.Tests
{
    public sealed class LiveNoteStoreTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "StickyEdgeLive_" + Guid.NewGuid().ToString("N"));
        private const string Id = "51123123456789012345678901234567";
        private const string Peer = "20000000-0000-0000-0000-000000000000";
        private const string Insert = """{"counter":1,"writer":"20000000-0000-0000-0000-000000000000","kind":"insert","field":"text","text":"한😀"}""";
        private string Share => Path.Combine(_root, "share");
        private string Local => Path.Combine(_root, "local");
        private string Live => Path.Combine(Share, "live", Id);

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }

        private static bool SaveFromCurrent(LiveNoteStore store, NoteData edit) =>
            store.LoadedView(Id) is LiveNoteView basis && store.SaveEdit(Id, edit, basis) != null;

        [Fact]
        public void FirstSeedWinsAndHalfWrittenSeedStaysReservedButUnreadable()
        {
            var a = new LiveNoteStore(Share, Local);
            var b = new LiveNoteStore(Share, Path.Combine(_root, "another-machine"));
            Assert.Empty(a.Discover());
            Directory.CreateDirectory(Live);
            Assert.Equal(Id, Assert.Single(a.Discover()));
            Assert.Null(a.Load(Id));
            string legacy = Path.Combine(Share, Id + ".stickyedge.json");
            File.WriteAllText(legacy, "legacy");
            Assert.Equal("first", a.Enable(Id, new NoteData { Text = "first" })!.Text);
            Assert.Equal("first", b.Enable(Id, new NoteData { Text = "second" })!.Text);
            Assert.Equal("legacy", File.ReadAllText(legacy));
            Assert.Equal(Id, Assert.Single(a.Discover()));
            string seed = Path.Combine(Live, "seed.json");
            Assert.DoesNotContain("syncFolder", File.ReadAllText(seed));
            File.WriteAllText(seed, "{");
            var fresh = new LiveNoteStore(Share, Local);
            Assert.Contains(Id, fresh.Discover());
            Assert.Null(fresh.Enable(Id, new NoteData { Text = "replacement" }));
            Assert.Null(fresh.Load(Id));
            Assert.False(SaveFromCurrent(fresh, new NoteData { Text = "offline" }));
            Assert.Equal("{", File.ReadAllText(seed));
        }

        [Fact]
        public void EnablingLiveNoteKeepsTheSeedHiddenUntilItsContentsAreWritten()
        {
            var store = new LiveNoteStore(Share, Local);
            string seed = Path.Combine(Live, "seed.json");
            var enable = typeof(LiveNoteStore).GetMethod("Enable", BindingFlags.Instance | BindingFlags.NonPublic)!;

            enable.Invoke(store, [Id, new NoteData { Text = "complete" }, new Action(() => Assert.False(File.Exists(seed)))]);

            Assert.Equal("complete", store.Load(Id)!.Content.Text);
            Assert.Empty(Directory.GetFiles(Live, "*.tmp"));
        }

        [Fact]
        public async Task RacingEnablesAdoptTheSameSeed()
        {
            var a = new LiveNoteStore(Share, Local);
            var b = new LiveNoteStore(Share, Path.Combine(_root, "other-local"));
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = Enable(a, "first");
            var second = Enable(b, "second");
            start.SetResult();
            var attempts = await Task.WhenAll(first, second);

            string winner = a.Load(Id)!.Content.Text;
            Assert.Contains(winner, new[] { "first", "second" });
            Assert.Equal(winner, b.Load(Id)!.Content.Text);
            Assert.All(attempts.Where(attempt => attempt != null), attempt => Assert.Equal(winner, attempt!.Text));
            Assert.NotEmpty(attempts.OfType<NoteData>());
            Assert.Empty(Directory.GetFiles(Live, "*.log"));

            async Task<NoteData?> Enable(LiveNoteStore store, string content)
            {
                await start.Task.ConfigureAwait(false);
                return store.Enable(Id, new NoteData { Text = content });
            }
        }

        [Fact]
        public void ReadsOnlyNewBytesAndWaitsForLfAcrossSplitUnicode()
        {
            var diagnostics = new System.Collections.Generic.List<string>();
            var store = new LiveNoteStore(Share, Local, diagnostics.Add);
            store.Enable(Id, new NoteData());
            string path = Path.Combine(Live, Peer + ".log");
            byte[] bytes = Encoding.UTF8.GetBytes(Insert);
            int split = Array.IndexOf(bytes, (byte)0xf0) + 2;
            File.WriteAllBytes(path, bytes[..split]);

            Assert.Equal("", store.Load(Id)!.Content.Text);
            Assert.Equal(split, store.LastBytesRead);
            Assert.Equal("", store.Load(Id)!.Content.Text);
            Assert.Equal(0, store.LastBytesRead);
            using (var file = File.Open(path, FileMode.Append)) file.Write(bytes[split..]);
            Assert.Equal("", store.Load(Id)!.Content.Text);
            Assert.Equal(bytes.Length - split, store.LastBytesRead);
            File.AppendAllText(path, "\n{broken}\n");
            Assert.Equal("한😀", store.Load(Id)!.Content.Text);
            Assert.Equal(10, store.LastBytesRead);
            Assert.Single(diagnostics);
            File.WriteAllText(path, Insert + "\n");
            Assert.Equal("한😀", store.Load(Id)!.Content.Text);
            Assert.Equal(bytes.Length + 1, store.LastBytesRead);
        }

        [Fact]
        public void PendingEditsSurviveRestartAndAnUncertainAppendWithoutDuplication()
        {
            var store = new LiveNoteStore(Share, Local);
            store.Enable(Id, new NoteData { Text = "seed" });
            Assert.False(SaveFromCurrent(store, new NoteData { Text = "seed!" }));
            Assert.NotNull(store.Load(Id));
            string log = Path.Combine(Live, store.WriterId.ToString("D") + ".log");
            Directory.Move(Share, Share + ".offline");
            var edit = store.LoadedView(Id)!.Content;
            edit.Text = "seed!";
            Assert.True(SaveFromCurrent(store, edit));
            var restart = new LiveNoteStore(Share, Local);
            Assert.Equal(store.WriterId, restart.WriterId);
            Assert.False(SaveFromCurrent(restart, edit));
            Assert.Null(restart.Load(Id));
            Directory.Move(Share + ".offline", Share);
            Assert.Equal("seed!", restart.Load(Id)!.Content.Text);

            File.WriteAllText(log, """{"counter":1,"writer":""");
            restart.Flush(Id);
            Assert.Equal(2, File.ReadAllLines(log).Length);
            restart.Flush(Id);
            Assert.Equal(2, File.ReadAllLines(log).Length);
            var peer = new LiveNoteStore(Share, Path.Combine(_root, "peer"));
            Assert.Equal("seed!", peer.Load(Id)!.Content.Text);
            Assert.True(restart.Delete(Id));
            restart.Flush(Id);
            Assert.True(peer.Load(Id)!.Deleted);
            Assert.False(SaveFromCurrent(peer, edit));
        }

        [Fact]
        public void CompleteUnacknowledgedRecordIsReusedOnRestart()
        {
            var store = new LiveNoteStore(Share, Local);
            store.Enable(Id, new NoteData());
            store.Load(Id);
            Assert.True(SaveFromCurrent(store, new NoteData { Text = "한😀" }));
            string log = Path.Combine(Live, store.WriterId.ToString("D") + ".log");
            File.WriteAllText(log, Insert.Replace(Peer, store.WriterId.ToString("D")) + "\n");
            var restart = new LiveNoteStore(Share, Local);
            Assert.Equal("한😀", restart.Load(Id)!.Content.Text);
            restart.Flush(Id);
            Assert.Single(File.ReadAllLines(log));
        }

        [Fact]
        public void JournalFailureKeepsEditInMemoryAndPreventsShareAppendUntilLocalRetry()
        {
            var store = new LiveNoteStore(Share, Local);
            store.Enable(Id, new NoteData());
            store.Load(Id);
            string block = Path.Combine(Local, "live-pending");
            File.WriteAllText(block, "");

            Assert.ThrowsAny<IOException>(() => SaveFromCurrent(store, new NoteData { Text = "held" }));
            Assert.Equal("held", store.LoadedView(Id)!.Content.Text);
            Assert.ThrowsAny<IOException>(() => store.Flush(Id));
            Assert.Empty(Directory.GetFiles(Live, "*.log"));

            File.Delete(block);
            store.Flush(Id);
            Assert.Equal("held", new LiveNoteStore(Share, Local).Load(Id)!.Content.Text);
        }

        [Fact]
        public void FlushDoesNotDiscardPreviouslyUnseenOwnLogRecords()
        {
            var store = new LiveNoteStore(Share, Local);
            store.Enable(Id, new NoteData());
            store.Load(Id);
            Assert.True(SaveFromCurrent(store, new NoteData { Text = "local" }));
            string log = Path.Combine(Live, store.WriterId.ToString("D") + ".log");
            File.WriteAllText(log, Insert.Replace(Peer, store.WriterId.ToString("D"))
                .Replace("\"counter\":1", "\"counter\":10") + "\n");
            store.Flush(Id);

            Assert.Equal("한😀local", store.Load(Id)!.Content.Text);
        }

        [Fact]
        public async Task StalledShareReadDoesNotStopOtherFoldersOrLocalJournal()
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var resume = new ManualResetEventSlim();
            var a = new LiveNoteStore(Share, Local, _ =>
            {
                entered.TrySetResult();
                resume.Wait();
            });
            var b = new LiveNoteStore(Path.Combine(_root, "second-share"), Local);
            a.Enable(Id, new NoteData());
            a.Load(Id);
            b.Enable(Id, new NoteData());
            b.Load(Id);
            File.WriteAllText(Path.Combine(Live, Peer + ".log"), "{invalid}\n");
            var blocked = Task.Run(() => a.Load(Id));
            LiveNoteView? loaded;
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await Task.Run(() =>
                {
                    Assert.True(SaveFromCurrent(a, new NoteData { Text = "offline" }));
                    Assert.True(SaveFromCurrent(b, new NoteData { Text = "second folder" }));
                    b.Flush(Id);
                    Assert.Equal("second folder", b.Load(Id)!.Content.Text);
                }).WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                resume.Set();
                loaded = await blocked;
            }
            Assert.Equal("offline", loaded!.Content.Text);
        }

        [Fact]
        public void JournaledClearIsWrittenAsAnExplicitNullAfterRestart()
        {
            var store = new LiveNoteStore(Share, Local);
            store.Enable(Id, new NoteData { SourceUrl = "original", Attachments = [new("image", [1, 2])] });
            var edited = store.Load(Id)!.Content;
            edited.SourceUrl = null;
            edited.Attachments = null;
            Assert.True(SaveFromCurrent(store, edited));

            var restart = new LiveNoteStore(Share, Local);
            Assert.Null(restart.Load(Id)!.Content.SourceUrl);
            restart.Flush(Id);
            string log = Path.Combine(Live, store.WriterId.ToString("D") + ".log");
            Assert.All(File.ReadAllLines(log), line => Assert.Contains("\"value\":null", line));
            var peer = new LiveNoteStore(Share, Path.Combine(_root, "peer"));
            var projection = peer.Load(Id)!.Content;
            Assert.Null(projection.SourceUrl);
            Assert.Null(projection.Attachments);
        }

        [Fact]
        public void EditFromAnEarlierViewKeepsPeerTextMergedSinceItWasRendered()
        {
            var store = new LiveNoteStore(Share, Local);
            var peer = new LiveNoteStore(Share, Path.Combine(_root, "peer"));
            store.Enable(Id, new NoteData { Text = "ab" });
            var rendered = store.Load(Id)!;
            var peerEdit = peer.Load(Id)!.Content;
            peerEdit.Text = "aXb";
            Assert.True(SaveFromCurrent(peer, peerEdit));
            peer.Flush(Id);
            Assert.Equal("aXb", store.Load(Id)!.Content.Text);

            rendered.Content.Text = "ab!";
            Assert.NotNull(store.SaveEdit(Id, rendered.Content, rendered));
            store.Flush(Id);
            Assert.Equal("aXb!", peer.Load(Id)!.Content.Text);
        }
    }
}
