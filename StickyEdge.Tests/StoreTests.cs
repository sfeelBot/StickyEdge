using System;
using System.IO;
using System.Reflection;
using System.Windows.Threading;
using System.Linq;
using StickyEdge;
using Xunit;

namespace StickyEdge.Tests
{
    public class StoreTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "StickyEdgeTests_" + Guid.NewGuid().ToString("N"));
        private string P => Path.Combine(_dir, "state.json");

        public void Dispose()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        [Fact]
        public void RoundTrip()
        {
            var s = new AppState();
            s.Notes.Add(new NoteData
            {
                Id = "n1", Kind = "check", Text = "t", Color = "#FFF", Y = 12.5, Pinned = true,
                Items = { new CheckItem { Text = "a", Done = true }, new CheckItem { Text = "b", Done = false } }
            });
            s.Clock.Y = 99; s.Clock.Pinned = true; s.Clock.Enabled = true;
            s.Clock.ZoneIds = new() { "UTC" };

            new Store(P).Save(s);
            var r = new Store(P).Load();

            var n = Assert.Single(r.Notes);
            Assert.Equal("n1", n.Id); Assert.Equal("check", n.Kind); Assert.Equal("t", n.Text);
            Assert.Equal("#FFF", n.Color); Assert.Equal(12.5, n.Y); Assert.True(n.Pinned);
            Assert.Equal(2, n.Items.Count);
            Assert.Equal("a", n.Items[0].Text); Assert.True(n.Items[0].Done);
            Assert.Equal("b", n.Items[1].Text); Assert.False(n.Items[1].Done);
            Assert.Equal(99, r.Clock.Y); Assert.True(r.Clock.Pinned); Assert.True(r.Clock.Enabled);
            Assert.True(r.Clock.ZoneIds.SequenceEqual(new[] { "UTC" }));
            Assert.False(File.Exists(P + ".tmp"));
        }

        [Fact]
        public void Missing_ReturnsEmpty()
        {
            var r = new Store(P).Load();
            Assert.Empty(r.Notes);
            Assert.False(r.Clock.Enabled);
            Assert.Equal(4, r.Clock.ZoneIds.Count);
        }

        [Fact]
        public void Load_OldStateDefaultsToCheckingForUpdates()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(P, "{\"Notes\":[{\"Id\":\"old\"}]}");

            var state = new Store(P).Load();

            Assert.True(state.CheckUpdates);
            Assert.False(state.RevealOnClick);
            Assert.Null(state.LastReleaseExePath);
            Assert.Empty(state.DeclinedReleaseUpgrades);
            Assert.Equal("old", Assert.Single(state.Notes).Id);
        }

        [Fact]
        public void RoundTrip_KeepsClickToRevealEnabled()
        {
            var store = new Store(P);
            store.Save(new AppState { RevealOnClick = true });

            Assert.True(store.Load().RevealOnClick);
        }

        [Fact]
        public void LiveSyncDefaultsToFalseAndPersistsOnlyWhenEnabled()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(P, """{"Notes":[{"Id":"old"}]}""");
            var store = new Store(P);
            var state = store.Load();
            var note = Assert.Single(state.Notes);
            Assert.False(note.LiveSync);
            store.Save(state);
            Assert.DoesNotContain("LiveSync", File.ReadAllText(P));
            note.LiveSync = true;
            store.Save(state);
            Assert.True(Assert.Single(store.Load().Notes).LiveSync);
            Assert.False(NoteFolderSync.Snapshot(note).Content!.LiveSync);
        }

        [Fact]
        public void RoundTrip_KeepsPublishedPathAndDeclinedPair()
        {
            var store = new Store(P);
            store.Save(new AppState { LastReleaseExePath = @"C:\Apps\StickyEdge.exe", DeclinedReleaseUpgrades = { "pair" } });

            var state = store.Load();
            Assert.Equal(@"C:\Apps\StickyEdge.exe", state.LastReleaseExePath);
            Assert.Equal("pair", Assert.Single(state.DeclinedReleaseUpgrades));
        }

        [Fact]
        public void RoundTrip_KeepsUpdateOptOutAndNotifiedVersions()
        {
            var store = new Store(P);
            store.Save(new AppState { CheckUpdates = false, NotifiedUpdateVersions = { "0.10.0" } });

            var state = store.Load();

            Assert.False(state.CheckUpdates);
            Assert.False(state.NotifiedUpdateVersions.Add("0.10.0"));
            Assert.True(state.NotifiedUpdateVersions.Add("0.11.0"));
        }

        [Fact]
        public void Corrupt_BacksUp()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(P, "{ not json");
            File.WriteAllText(P + ".bad", "old");
            var r = new Store(P).Load();
            Assert.Empty(r.Notes);
            Assert.Equal("{ not json", File.ReadAllText(P + ".bad"));
            Assert.False(File.Exists(P));
        }

        [Fact]
        public void MissingFields_GiveNonNullLists()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(P, "{\"Notes\":[{\"Id\":\"x\"}]}");
            var r = new Store(P).Load();
            Assert.NotNull(r.Notes[0].Items);
            Assert.NotNull(r.Clock.ZoneIds);
            Assert.NotNull(r.DeletedNoteFolders);
        }

        [Fact]
        public void RoundTrip_KeepsDeviceLocalNoteAndTombstoneFolders()
        {
            var state = new AppState { SyncFolder = @"C:\shared\StickyEdge Notes" };
            state.Notes.Add(new NoteData { Id = "n1", SyncFolder = @"D:\private\StickyEdge Notes" });
            state.DeletedNotes["n2"] = DateTimeOffset.UtcNow;
            state.DeletedNoteFolders["n2"] = @"E:\archive\StickyEdge Notes";

            new Store(P).Save(state);
            var restored = new Store(P).Load();

            Assert.Equal(@"D:\private\StickyEdge Notes", Assert.Single(restored.Notes).SyncFolder);
            Assert.Equal(@"E:\archive\StickyEdge Notes", restored.DeletedNoteFolders["n2"]);
        }

        [Fact]
        public void Load_EmptySyncFoldersBecomeNoFolder()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(P, "{\"SyncFolder\":\"\",\"Notes\":[{\"Id\":\"n1\",\"SyncFolder\":\"  \"}]," +
                                 "\"DeletedNoteFolders\":{\"n2\":\"\"}}");

            var restored = new Store(P).Load();

            Assert.Null(restored.SyncFolder);
            Assert.Null(Assert.Single(restored.Notes).SyncFolder);
            Assert.Empty(restored.DeletedNoteFolders);
        }

        [Fact]
        public void Load_OldNoteWithoutTitleOrOpacity_UsesDefaults()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(P, "{\"Notes\":[{\"Id\":\"x\",\"Kind\":\"text\",\"Text\":\"hi\",\"Y\":40,\"Pinned\":true}]," +
                                 "\"Clock\":{\"Y\":10,\"Pinned\":true,\"Enabled\":true,\"ZoneIds\":[\"UTC\"]}}");
            var r = new Store(P).Load();
            var n = Assert.Single(r.Notes);
            Assert.Equal("", n.Title);
            Assert.Equal(1.0, n.Opacity);
            Assert.Equal("hi", n.Text); Assert.True(n.Pinned);
            Assert.Equal(1.0, r.Clock.Opacity);
            Assert.True(r.Clock.Enabled); Assert.Equal(10, r.Clock.Y);
            Assert.Null(n.BoldSpans);
        }

        [Fact]
        public void RoundTrip_KeepsSeparateBoldSpansOnBodyAndChecklistItem()
        {
            var original = new NoteData { Id = "n1", Text = "abc", BoldSpans = new() { new(1, 1) } };
            original.Items.Add(new CheckItem { Text = "가나다", BoldSpans = new() { new(0, 2) }, Done = true });
            var state = new AppState();
            state.Notes.Add(original);

            var store = new Store(P);
            store.Save(state);
            var restored = Assert.Single(store.Load().Notes);
            Assert.Equal(new BoldSpan(1, 1), Assert.Single(restored.BoldSpans!));
            var item = Assert.Single(restored.Items);
            Assert.Equal("가나다", item.Text);
            Assert.True(item.Done);
            Assert.Equal(new BoldSpan(0, 2), Assert.Single(item.BoldSpans!));
        }

        [Fact]
        public void RoundTrip_KeepsMonitorAndNoteSizeWithVirtualCoordinates()
        {
            var state = new AppState();
            state.Notes.Add(new NoteData { X = -550, Y = 120, MonitorName = "left", Width = 360, Height = 280 });
            state.Timer.MonitorName = "upper";
            state.Timer.Y = -600;
            var store = new Store(P);
            store.Save(state);

            var saved = store.Load();
            var note = Assert.Single(saved.Notes);
            Assert.Equal("left", note.MonitorName);
            Assert.Equal(-550, note.X);
            Assert.Equal(360, note.Width);
            Assert.Equal(280, note.Height);
            Assert.Equal("upper", saved.Timer.MonitorName);
            Assert.Equal(-600, saved.Timer.Y);
        }

        [Fact]
        public void Load_MigratesLegacyWholeNoteBoldAndIgnoresOldFontSize()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(P, """{"Notes":[{"Id":"n","Text":"abc","Bold":true,"FontSize":22,"Items":[{"Text":"가나"}]}]}""");
            var store = new Store(P);
            var state = store.Load();
            var note = Assert.Single(state.Notes);
            Assert.Equal(new BoldSpan(0, 3), Assert.Single(note.BoldSpans!));
            Assert.Equal(new BoldSpan(0, 2), Assert.Single(Assert.Single(note.Items).BoldSpans!));
            Assert.False(note.Bold);
            store.Save(state);
            Assert.DoesNotContain("FontSize", File.ReadAllText(P));
        }

        [Fact]
        public void RoundTrip_KeepsTitleAndOpacity()
        {
            var s = new AppState();
            s.Notes.Add(new NoteData { Id = "n1", Title = "장보기", Opacity = 0.55 });
            s.Clock.Opacity = 0.7;
            new Store(P).Save(s);
            var r = new Store(P).Load();
            Assert.Equal("장보기", r.Notes[0].Title);
            Assert.Equal(0.55, r.Notes[0].Opacity);
            Assert.Equal(0.7, r.Clock.Opacity);
        }

        [Fact]
        public void Load_NullTitleAndOutOfRangeOpacity_AreRepaired()
        {
            // Opacity 0 would make the layered window invisible and click-through: unrecoverable.
            Directory.CreateDirectory(_dir);
            File.WriteAllText(P, "{\"Notes\":[{\"Id\":\"a\",\"Title\":null,\"Opacity\":0},{\"Id\":\"b\",\"Opacity\":5}]," +
                                 "\"Clock\":{\"Opacity\":-1}}");
            var r = new Store(P).Load();
            Assert.Equal("", r.Notes[0].Title);
            Assert.Equal(0.95, r.Notes[0].Opacity);
            Assert.Equal(1.0, r.Notes[1].Opacity);
            Assert.Equal(0.95, r.Clock.Opacity);
        }

        [Fact]
        public void Load_V01State_MapsClockAndDefaultsNewWidgets()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(P, "{\"Clock\":{\"Y\":10,\"Pinned\":true,\"Enabled\":true,\"ZoneIds\":[\"UTC\"]}}");

            var r = new Store(P).Load();

            Assert.True(r.Clock.Enabled);
            Assert.Equal(10, r.Clock.Y);
            Assert.True(r.Clock.Pinned);
            Assert.False(r.Stopwatch.Enabled);
            Assert.Equal(40, r.Stopwatch.Y);
            Assert.False(r.Stopwatch.Pinned);
            Assert.Equal(1.0, r.Stopwatch.Opacity);
            Assert.False(r.Timer.Enabled);
            Assert.Equal(300, r.Timer.Seconds);
            Assert.Equal(1.0, r.Timer.Opacity);
        }

        [Fact]
        public void OldRecordsDefaultToRightAndMissingX()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(P, "{\"Notes\":[{\"Id\":\"old\",\"Y\":10}],\"Clock\":{\"Y\":20}}");
            var r = new Store(P).Load();
            Assert.Equal(0, r.Notes[0].X);
            Assert.Equal(EdgeSide.Right, r.Notes[0].Side);
            Assert.Equal(EdgeSide.Right, r.Clock.Side);
        }

        [Fact]
        public void RoundTrip_KeepsWidgetState()
        {
            var s = new AppState
            {
                Stopwatch = new WidgetData { Enabled = true, Y = 80, Pinned = true, Opacity = 0.55 },
                Timer = new TimerData { Enabled = true, Y = 160, Pinned = false, Opacity = 0.7, Seconds = 125 }
            };

            new Store(P).Save(s);
            var r = new Store(P).Load();

            Assert.True(r.Stopwatch.Enabled);
            Assert.Equal(80, r.Stopwatch.Y);
            Assert.True(r.Stopwatch.Pinned);
            Assert.Equal(0.55, r.Stopwatch.Opacity);
            Assert.True(r.Timer.Enabled);
            Assert.Equal(160, r.Timer.Y);
            Assert.Equal(125, r.Timer.Seconds);
        }

        [Fact]
        public void FailedSaveRetriesWithADelayAndWarnsOnceUntilItSucceeds()
        {
            Directory.CreateDirectory(_dir);
            Directory.CreateDirectory(P + ".tmp");
            var store = new Store(P);
            var state = new AppState { Notes = [new NoteData { Text = "unsaved" }] };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            var save = typeof(App).GetMethod("SaveState", BindingFlags.Static | BindingFlags.NonPublic)!;
            int warnings = 0;
            bool Save() => (bool)save.Invoke(null, [store, state, timer, new Action(() => warnings++)])!;
            timer.Start();
            try
            {
                Assert.False(Save());
                Assert.True(timer.IsEnabled);
                Assert.True(timer.Interval > TimeSpan.FromMilliseconds(500));
                Assert.Equal(0, warnings);
                Assert.False(Save());
                Assert.False(Save());
                Assert.Equal(1, warnings);

                Directory.Delete(P + ".tmp");
                Assert.True(Save());
                Assert.False(timer.IsEnabled);
                Assert.Equal("unsaved", Assert.Single(store.Load().Notes).Text);
            }
            finally { timer.Stop(); }
        }

        [Fact]
        public void LoadDropsAttachmentsWithMissingImageData()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(P, """{"Notes":[{"Attachments":[null,{"Name":"broken","Png":null},{"Name":"valid","Png":"AQID"}]}]}""");

            var note = Assert.Single(new Store(P).Load().Notes);

            Assert.Equal("valid", Assert.Single(note.Attachments!).Name);
        }

        [Fact]
        public void Store_Load_DropsNullEntries()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(P, "{\"Notes\":[null,{\"Id\":\"x\",\"Items\":[null,{\"Text\":\"a\"}]}],\"Clock\":{\"ZoneIds\":[null,\"UTC\"]}}");
            var r = new Store(P).Load();
            var n = Assert.Single(r.Notes);
            Assert.Equal("a", Assert.Single(n.Items).Text);
            Assert.Equal("UTC", Assert.Single(r.Clock.ZoneIds));
        }
    }
}
