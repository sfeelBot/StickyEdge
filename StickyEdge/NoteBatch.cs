using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace StickyEdge
{
    public static class NoteBatch
    {
        public static string PlainText(IEnumerable<NoteData> notes)
        {
            return string.Join("\r\n\r\n---\r\n\r\n", notes.Select(note =>
            {
                string content = note.Kind == "check"
                    ? string.Join("\r\n", note.Items.Select(item => $"{(item.Done ? "☑" : "☐")} {item.Text}"))
                    : note.Text;
                return string.Join("\r\n", new[] { note.Title, content, note.SourceUrl }
                    .Where(part => !string.IsNullOrWhiteSpace(part)));
            }));
        }

        public static string ClipboardHtml(IEnumerable<NoteData> notes)
        {
            string fragment = string.Join("<hr>", notes.Select(note =>
            {
                string document = NoteExport.Html(note);
                int start = document.IndexOf("<article>", StringComparison.Ordinal);
                int end = document.IndexOf("</article>", StringComparison.Ordinal) + "</article>".Length;
                return document[start..end];
            }));
            return ClipboardFormat(fragment);
        }

        public static string? NextSelectionId(IReadOnlyList<string> orderedIds, ISet<string> deletedIds)
        {
            int firstDeleted = -1;
            for (int i = 0; i < orderedIds.Count; i++)
            {
                if (!deletedIds.Contains(orderedIds[i])) continue;
                firstDeleted = i;
                break;
            }
            if (firstDeleted < 0) return null;
            return orderedIds.Skip(firstDeleted).FirstOrDefault(id => !deletedIds.Contains(id));
        }

        private static string ClipboardFormat(string fragment)
        {
            const string start = "<html><body><!--StartFragment-->";
            const string end = "<!--EndFragment--></body></html>";
            const string template = "Version:1.0\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
            int headerLength = Encoding.UTF8.GetByteCount(string.Format(System.Globalization.CultureInfo.InvariantCulture, template, 0, 0, 0, 0));
            int fragmentStart = headerLength + Encoding.UTF8.GetByteCount(start);
            int fragmentEnd = fragmentStart + Encoding.UTF8.GetByteCount(fragment);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, template, headerLength,
                fragmentEnd + Encoding.UTF8.GetByteCount(end), fragmentStart, fragmentEnd) + start + fragment + end;
        }
    }
}
