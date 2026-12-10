using System;
using System.Linq;
using StickyEdge;
using Xunit;

namespace StickyEdge.Tests
{
    public sealed class LiveNoteDocumentTests
    {
        private static readonly Guid A = Guid.Parse("10000000-0000-0000-0000-000000000000");
        private static readonly Guid B = Guid.Parse("20000000-0000-0000-0000-000000000000");

        [Fact]
        public void ConcurrentInteriorInsertsAndOverlappingDeletesConvergeWithMissingDependencies()
        {
            var seed = new NoteData { Title = "title", Text = "가😀abc" };
            var a = new LiveNoteDocument(seed);
            var b = new LiveNoteDocument(seed);
            var first = a.Edit(A, new NoteData { Title = "title", Text = "가X😀abc" });
            a.Merge(first);
            var dependent = a.Edit(A, new NoteData { Title = "title", Text = "가XZ😀abc" });
            a.Merge(dependent);
            var delete = a.Edit(A, new NoteData { Title = "title", Text = "가XZ😀ac" });
            var other = b.Edit(B, new NoteData { Title = "title", Text = "가Y😀abc" });
            b.Merge(other);
            var otherDelete = b.Edit(B, new NoteData { Title = "title", Text = "가Y😀c" });

            a.Merge(delete.Concat(otherDelete).Concat(other));
            b.Merge(dependent.Concat(otherDelete).Concat(delete).Concat(first).Concat(first));

            Assert.Equal("가YXZ😀c", a.Project().Text);
            Assert.Equal(a.Project().Text, b.Project().Text);
            Assert.Equal("title", b.Project().Title);
            Assert.True(b.Edit(B, new NoteData { Title = "next", Text = b.Project().Text }).First().Counter >
                dependent.Max(op => op.Counter));
        }

        [Fact]
        public void Utf16SpansIndependentFlagsAndParagraphJoinSurviveReplay()
        {
            var seed = new NoteData
            {
                Text = "😀가\r\n나\r다",
                BoldSpans = [new(0, 2)],
                StyledSpans = [new(5, 1, TextStyle.Strike)],
                BulletParagraphs = [0, 1, 2]
            };
            var doc = new LiveNoteDocument(seed);
            var initial = doc.Project();
            Assert.Equal("😀가\n나\n다", initial.Text);
            Assert.Equal(new StyledSpan(4, 1, TextStyle.Strike), Assert.Single(initial.StyledSpans!));

            var left = doc.Project();
            left.Text = "😀가나\n다";
            left.BoldSpans = [new(0, 3)];
            left.StyledSpans = [new(3, 1, TextStyle.Strike)];
            left.BulletParagraphs = [0, 1];
            var right = doc.Project();
            right.StyledSpans = [new(0, 3, TextStyle.Italic), new(4, 1, TextStyle.Strike)];
            doc.Merge(doc.Edit(A, left).Concat(doc.Edit(B, right)).Reverse());

            var merged = doc.Project();
            Assert.Equal(left.Text, merged.Text);
            Assert.Equal(new BoldSpan(0, 3), Assert.Single(merged.BoldSpans!));
            Assert.Equal(new[] { new StyledSpan(0, 3, TextStyle.Italic), new StyledSpan(3, 1, TextStyle.Strike) },
                merged.StyledSpans);
            Assert.Equal(new[] { 0, 1 }, merged.BulletParagraphs);
            Assert.Empty(doc.Edit(A, merged));
        }

        [Fact]
        public void InsertCarriesFormattingAndBulletsCanArriveBeforeTheirAnchor()
        {
            var doc = new LiveNoteDocument(new NoteData { Text = "가" });
            var edited = new NoteData
            {
                Text = "가\n😀", BoldSpans = [new(2, 2)], StyledSpans = [new(2, 2, TextStyle.Underline)],
                BulletParagraphs = [1]
            };
            doc.Merge(doc.Edit(A, edited).Reverse());

            Assert.Equal(edited.Text, doc.Project().Text);
            Assert.Equal(edited.BoldSpans, doc.Project().BoldSpans);
            Assert.Equal(edited.StyledSpans, doc.Project().StyledSpans);
            Assert.Equal(edited.BulletParagraphs, doc.Project().BulletParagraphs);
        }

        [Fact]
        public void ChecklistFieldsAndMetadataMergeIndependentlyAndExplicitClearWins()
        {
            var doc = new LiveNoteDocument(new NoteData { Kind = "check", SourceUrl = "original", Ink = [1] });
            var left = doc.Project();
            left.Title = "제목";
            left.SourceUrl = "changed";
            var right = doc.Project();
            right.Items = [new CheckItem { Text = "😀", Done = true, BoldSpans = [new(0, 2)] }];
            right.SourceApplication = "app";
            right.SourceUrl = null;
            right.Ink = null;
            doc.Merge(doc.Edit(A, left).Concat(doc.Edit(B, right)).Reverse());

            var merged = doc.Project();
            Assert.Equal("제목", merged.Title);
            var item = Assert.Single(merged.Items);
            Assert.True(item.Done);
            Assert.Equal(new BoldSpan(0, 2), Assert.Single(item.BoldSpans!));
            Assert.Equal("app", merged.SourceApplication);
            Assert.Null(merged.SourceUrl);
            Assert.Null(merged.Ink);
            Assert.Empty(doc.Edit(A, merged));
        }
    }
}
