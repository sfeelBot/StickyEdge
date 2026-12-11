using System;
using System.IO;
using System.Reflection;
using System.Threading;
using Xunit;

namespace StickyEdge.Tests
{
    public sealed class ReleaseUpgradeTests : IDisposable
    {
        private readonly string _folder = Directory.CreateTempSubdirectory("StickyEdgeUpgrade_").FullName;
        private string Source => Path.Combine(_folder, "new.exe");
        private string Target => Path.Combine(_folder, "installed.exe");

        public void Dispose() => Directory.Delete(_folder, recursive: true);

        [Fact]
        public void HandoffStopsWaitingAtTheDeadlineWhenTheChildIsStillRunning()
        {
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset);
            int exitChecks = 0;
            var wait = typeof(App).GetMethod("WaitForUpgradeReady", BindingFlags.Static | BindingFlags.NonPublic)!;

            wait.Invoke(null, [ready, new Func<bool>(() => ++exitChecks > 1), TimeSpan.Zero]);

            Assert.Equal(1, exitChecks);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void HandoffAllowsAnExitedChildOnlyAfterItSignalsReady(bool signaled)
        {
            using var ready = new EventWaitHandle(signaled, EventResetMode.ManualReset);
            var wait = typeof(App).GetMethod("WaitForUpgradeReady", BindingFlags.Static | BindingFlags.NonPublic)!;
            void Wait() => wait.Invoke(null, BindingFlags.DoNotWrapExceptions, null,
                [ready, new Func<bool>(() => true), TimeSpan.Zero], null);

            if (signaled) Wait();
            else Assert.Throws<IOException>(Wait);
        }

        [Theory]
        [InlineData("0.10.0", "0.9.0", false, false, true)]
        [InlineData("0.9.0", "0.10.0", false, false, false)]
        [InlineData("0.9.0", "0.9.0", false, false, false)]
        [InlineData("0.10.0", null, false, false, false)]
        [InlineData(null, "0.9.0", false, false, false)]
        [InlineData("0.10.0", "0.9.0", true, false, false)]
        [InlineData("0.10.0", "0.9.0", false, true, false)]
        public void OffersOnlyOlderDistinctPaths(string? current, string? previous, bool samePath, bool declined, bool expected)
        {
            var target = samePath ? Path.Combine(_folder, ".", "NEW.EXE") : Target;
            var newer = current == null ? null : Version.Parse(current);
            var older = previous == null ? null : Version.Parse(previous);
            var declines = declined ? new[] { ReleaseUpgrade.PairKey(Source.ToUpperInvariant(), newer!, Target, older!) } : [];
            Assert.Equal(expected, ReleaseUpgrade.ShouldOffer(Source, newer, target, older, declines));
        }

        [Fact]
        public void ProtectsAppDataAndRejectsMissingOrNonStickyEdgeFiles()
        {
            Assert.False(ReleaseUpgrade.IsSafeTarget(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StickyEdge.exe")));
            Assert.Null(ReleaseUpgrade.ReadVersion(Target));
            File.WriteAllText(Target, "unrelated");
            Assert.Null(ReleaseUpgrade.ReadVersion(Target));
            Assert.True(ReleaseUpgrade.IsSafeTarget(Target));
            Assert.False(ReleaseUpgrade.IsSafeTarget("StickyEdge.exe"));
        }

        [Fact]
        public void SwapStartsNewExeAtPreviousPathAndPreservesBackup()
        {
            File.WriteAllText(Source, "new");
            File.WriteAllText(Target, "old");

            ReleaseUpgrade.Swap(Source, Target, path =>
            {
                Assert.Equal(Target, path);
                Assert.Equal("new", File.ReadAllText(path));
                Assert.Equal("old", File.ReadAllText(path + ".old"));
            });

            Assert.Equal("new", File.ReadAllText(Source));
            Assert.Equal(3, Directory.GetFiles(_folder).Length);
        }

        [Fact]
        public void SwapRestoresOldExeWhenLaunchFails()
        {
            File.WriteAllText(Source, "new");
            File.WriteAllText(Target, "old");

            Assert.Throws<IOException>(() => ReleaseUpgrade.Swap(Source, Target, _ => throw new IOException("launch failed")));

            Assert.Equal("old", File.ReadAllText(Target));
            Assert.Equal("new", File.ReadAllText(Source));
            Assert.Equal(2, Directory.GetFiles(_folder).Length);
        }

        [Fact]
        public void SwapRollsBackWhenTheDownloadedFileIsReadOnly()
        {
            File.WriteAllText(Source, "new");
            File.WriteAllText(Target, "old");
            File.SetAttributes(Source, FileAttributes.ReadOnly);
            try
            {
                Assert.Throws<IOException>(() => ReleaseUpgrade.Swap(Source, Target, _ => throw new IOException("launch failed")));
                Assert.Equal("old", File.ReadAllText(Target));
                Assert.False(File.Exists(Target + ".old"));
                Assert.True((File.GetAttributes(Source) & FileAttributes.ReadOnly) != 0);
            }
            finally
            {
                File.SetAttributes(Source, FileAttributes.Normal);
                if (File.Exists(Target)) File.SetAttributes(Target, FileAttributes.Normal);
            }
        }

        [Fact]
        public void SwapLeavesExistingBackupAndTargetWhenMoveFails()
        {
            File.WriteAllText(Source, "new");
            File.WriteAllText(Target, "old");
            File.WriteAllText(Target + ".old", "existing");

            Assert.Throws<IOException>(() => ReleaseUpgrade.Swap(Source, Target, _ => throw new InvalidOperationException()));

            Assert.Equal("old", File.ReadAllText(Target));
            Assert.Equal("existing", File.ReadAllText(Target + ".old"));
            Assert.Equal(3, Directory.GetFiles(_folder).Length);
        }

        [Fact]
        public void CleanupDeletesOnlyBackupAndOlderGuidesNextToTarget()
        {
            var nested = Directory.CreateDirectory(Path.Combine(_folder, "nested")).FullName;
            var older = Path.Combine(_folder, "StickyEdge-v0.9.0-user-guide-ko.pptx");
            var backup = Target + ".old";
            string[] keep = [Target, Source, Path.Combine(_folder, "another.exe.old"),
                Path.Combine(_folder, "StickyEdge-v0.10.0-user-guide-ko.pptx"),
                Path.Combine(_folder, "StickyEdge-v0.11.0-user-guide-ko.pptx"),
                Path.Combine(_folder, "StickyEdge-v0.8.0-user-guide-ko.pptx.bak"),
                Path.Combine(nested, Path.GetFileName(older))];
            foreach (var path in keep) File.WriteAllText(path, "keep");
            File.WriteAllText(older, "delete");
            File.WriteAllText(backup, "delete");

            ReleaseUpgrade.RemoveReplacedFiles(Target, new Version(0, 10, 0));

            Assert.False(File.Exists(backup));
            Assert.False(File.Exists(older));
            Assert.All(keep, path => Assert.Equal("keep", File.ReadAllText(path)));
        }
    }
}
