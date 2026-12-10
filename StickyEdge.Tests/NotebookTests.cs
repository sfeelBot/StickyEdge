using System;
using System.Collections.Generic;
using System.IO;
using StickyEdge;
using Xunit;

namespace StickyEdge.Tests
{
    public class NotebookTests
    {
        [Theory]
        [InlineData(" work   세계 ", true)]
        [InlineData("CHECKLIST", true)]
        [InlineData("외부", false)]
        [InlineData("", true)]
        public void SearchMatchesTitleBodyAndChecklist(string query, bool expected)
        {
            var note = new NoteData { Title = "Work", Text = "세계 시계", Closed = true };
            note.Items.Add(new CheckItem { Text = "checklist entry" });
            Assert.Equal(expected, NoteSearch.Matches(note, query));
        }

        [Fact]
        public void BatchCopyUsesListOrderAndSeparatesCompleteNoteBlocks()
        {
            var first = new NoteData { Title = "First", Text = "alpha", SourceUrl = "https://example.com/first" };
            var second = new NoteData { Kind = "check", Title = "Second" };
            second.Items.Add(new CheckItem { Text = "todo" });
            second.Items.Add(new CheckItem { Text = "done", Done = true });

            string text = NoteBatch.PlainText(new[] { first, second });

            Assert.Equal("First\r\nalpha\r\nhttps://example.com/first\r\n\r\n---\r\n\r\nSecond\r\n☐ todo\r\n☑ done", text);
            string html = NoteBatch.ClipboardHtml(new[] { first, second });
            Assert.True(html.IndexOf("First", StringComparison.Ordinal) < html.IndexOf("<hr>", StringComparison.Ordinal));
            Assert.True(html.IndexOf("<hr>", StringComparison.Ordinal) < html.IndexOf("Second", StringComparison.Ordinal));
        }

        [Theory]
        [InlineData(new[] { "a", "b", "c", "d" }, new[] { "b", "c" }, "d")]
        [InlineData(new[] { "a", "b", "c", "d" }, new[] { "a", "c" }, "b")]
        [InlineData(new[] { "a", "b", "c", "d" }, new[] { "c", "d" }, null)]
        public void NextSelectionUsesEarliestDeletedSlotOrNothing(
            string[] orderedIds, string[] deletedIds, string? expected)
        {
            Assert.Equal(expected, NoteBatch.NextSelectionId(orderedIds, new HashSet<string>(deletedIds)));
        }

        [Fact]
        public void FolderSyncSharesContentButKeepsLocalLayoutAndHonorsDeletion()
        {
            var folder = Path.Combine(Path.GetTempPath(), "StickyEdge-" + Guid.NewGuid());
            try
            {
                var now = DateTimeOffset.UtcNow;
                var original = new NoteData
                {
                    Id = Guid.NewGuid().ToString("N"), Title = "첫 메모", Text = "hello",
                    X = -480, Pinned = true, Closed = true, UpdatedAt = now,
                    StyledSpans = new() { new(1, 2, TextStyle.Italic | TextStyle.Underline) },
                    BulletParagraphs = new() { 0 }
                };
                Assert.Empty(NoteFolderSync.Exchange(folder, new[] { NoteFolderSync.Snapshot(original) }));
                var received = Assert.Single(NoteFolderSync.Exchange(folder, Array.Empty<NoteRevision>()));
                var local = new NoteData { X = 300, Closed = false };
                NoteFolderSync.Apply(local, received.Content!);
                Assert.Equal(300, local.X);
                Assert.False(local.Pinned);
                Assert.False(local.Closed);
                Assert.Equal("hello", local.Text);
                Assert.Equal(new StyledSpan(1, 2, TextStyle.Italic | TextStyle.Underline), Assert.Single(local.StyledSpans!));
                Assert.Equal(0, Assert.Single(local.BulletParagraphs!));
                Assert.Empty(NoteFolderSync.Exchange(folder, new[] { new NoteRevision(original.Id, now.AddSeconds(1), null) }));
                Assert.Null(Assert.Single(NoteFolderSync.Exchange(folder, new[] { NoteFolderSync.Snapshot(original) })).Content);
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        }
    }
}
