using System.Reflection;
using Xunit;

namespace StickyEdge.Tests
{
    public sealed class NoteExportTests
    {
        [Fact]
        public void HtmlSkipsAttachmentsWithMissingImageData()
        {
            var note = new NoteData
            {
                Text = "saved text",
                Attachments = [new("broken", null!), null!, new("valid", [1, 2, 3])]
            };

            var export = typeof(NoteData).Assembly.GetType("StickyEdge.NoteExport")!;
            var htmlMethod = export.GetMethod("Html", BindingFlags.Static | BindingFlags.NonPublic)!;
            string html = (string)htmlMethod.Invoke(null, [note])!;

            Assert.Contains("saved text", html);
            Assert.Contains("data:image/png;base64,AQID", html);
            Assert.DoesNotContain("broken", html);
        }
    }
}
