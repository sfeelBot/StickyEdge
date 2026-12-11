using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Microsoft.Win32;

namespace StickyEdge
{
    internal static class NoteExport
    {
        internal static void Save(NoteData note, Window owner)
        {
            var dialog = new SaveFileDialog
            {
                FileName = string.IsNullOrWhiteSpace(note.Title) ? "StickyEdge 메모" : string.Concat(note.Title.Split(Path.GetInvalidFileNameChars())),
                Filter = "공유용 메모 (*.html)|*.html",
                DefaultExt = ".html"
            };
            if (dialog.ShowDialog(owner) != true) return;
            try { File.WriteAllText(dialog.FileName, Html(note)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(owner, "메모 파일을 저장할 수 없습니다.", "StickyEdge");
            }
        }

        internal static string Html(NoteData note)
        {
            var html = new StringBuilder("<!doctype html><html lang=\"ko\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>StickyEdge 메모</title><style>body{font:16px/1.55 system-ui;max-width:720px;margin:3rem auto;padding:0 1rem;color:#252626;background:#faf9f5}article{padding:1.5rem;border:1px solid #e0dfd6;border-radius:12px;background:#fff}p,li{white-space:pre-wrap;overflow-wrap:anywhere}p{margin:.4rem 0}img{max-width:100%;height:auto}small{color:#444}</style><article><h1>");
            html.Append(WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(note.Title) ? "메모" : note.Title)).Append("</h1>");
            if (note.Kind == "check")
            {
                html.Append("<ul>");
                foreach (var item in note.Items)
                {
                    html.Append("<li>").Append(item.Done ? "✓ " : "□ ");
                    AppendFormatted(html, item.Text, 0, item.Text.Length, item.BoldSpans, null);
                    html.Append("</li>");
                }
                html.Append("</ul>");
            }
            else
            {
                int start = 0, line = 0;
                bool list = false;
                void Paragraph(int end)
                {
                    bool bullet = note.BulletParagraphs?.Contains(line) == true;
                    line++;
                    if (bullet != list) html.Append(bullet ? "<ul>" : "</ul>");
                    list = bullet;
                    html.Append(bullet ? "<li>" : "<p>");
                    AppendFormatted(html, note.Text, start, end, note.BoldSpans, note.StyledSpans);
                    html.Append(bullet ? "</li>" : "</p>");
                }
                foreach (Match newline in Regex.Matches(note.Text, @"\r\n|[\r\n]"))
                {
                    Paragraph(newline.Index);
                    start = newline.Index + newline.Length;
                }
                Paragraph(note.Text.Length);
                if (list) html.Append("</ul>");
            }

            void AddImage(NoteAttachment? item)
            {
                if (item?.Png is not { Length: > 0 }) return;
                html.Append("<p><img alt=\"").Append(WebUtility.HtmlEncode(item.Name)).Append("\" src=\"data:image/png;base64,")
                    .Append(Convert.ToBase64String(item.Png)).Append("\"></p>");
            }
            foreach (var attachment in note.Attachments ?? Enumerable.Empty<NoteAttachment>()) AddImage(attachment);
            if (NoteMedia.InkImage(note.Ink) is System.Windows.Media.Imaging.BitmapSource ink)
                AddImage(NoteMedia.Encode("손글씨", ink));
            if (Uri.TryCreate(note.SourceUrl, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
                html.Append("<small><a href=\"").Append(WebUtility.HtmlEncode(url.AbsoluteUri)).Append("\">")
                    .Append(WebUtility.HtmlEncode(note.SourceTitle ?? url.Host)).Append("</a></small>");
            else if (note.SourceTitle != null) html.Append("<small>").Append(WebUtility.HtmlEncode(note.SourceTitle)).Append("</small>");
            return html.Append("</article></html>").ToString();
        }

        internal static string ClipboardHtml(NoteData note)
        {
            string document = Html(note);
            int article = document.IndexOf("<article>", StringComparison.Ordinal);
            int afterArticle = document.IndexOf("</article>", StringComparison.Ordinal) + "</article>".Length;
            const string start = "<html><body><!--StartFragment-->";
            const string end = "<!--EndFragment--></body></html>";
            const string template = "Version:1.0\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
            string fragment = document[article..afterArticle];
            int headerLength = Encoding.UTF8.GetByteCount(string.Format(System.Globalization.CultureInfo.InvariantCulture, template, 0, 0, 0, 0));
            int fragmentStart = headerLength + Encoding.UTF8.GetByteCount(start);
            int fragmentEnd = fragmentStart + Encoding.UTF8.GetByteCount(fragment);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, template, headerLength,
                fragmentEnd + Encoding.UTF8.GetByteCount(end), fragmentStart, fragmentEnd) + start + fragment + end;
        }

        private static void AppendFormatted(StringBuilder html, string text, int start, int end,
            System.Collections.Generic.List<BoldSpan>? bold, System.Collections.Generic.List<StyledSpan>? styles)
        {
            var cuts = new System.Collections.Generic.SortedSet<int> { start, end };
            void Add(int offset, int length)
            {
                cuts.Add(Math.Clamp(offset, start, end));
                cuts.Add((int)Math.Clamp((long)offset + length, start, end));
            }
            if (bold != null) foreach (var span in bold) Add(span.Start, span.Length);
            if (styles != null) foreach (var span in styles) Add(span.Start, span.Length);
            var boundaries = cuts.ToArray();
            for (int i = 0; i < boundaries.Length - 1; i++)
            {
                int offset = boundaries[i];
                bool strong = bold?.Any(span => span.Start <= offset && (long)span.Start + span.Length > offset) == true;
                var flags = TextStyle.None;
                if (styles != null)
                    foreach (var span in styles)
                        if (span.Start <= offset && (long)span.Start + span.Length > offset) flags |= span.Style;
                if (strong) html.Append("<b>");
                if ((flags & TextStyle.Italic) != 0) html.Append("<i>");
                if ((flags & TextStyle.Underline) != 0) html.Append("<u>");
                if ((flags & TextStyle.Strike) != 0) html.Append("<s>");
                html.Append(WebUtility.HtmlEncode(text[offset..boundaries[i + 1]]));
                if ((flags & TextStyle.Strike) != 0) html.Append("</s>");
                if ((flags & TextStyle.Underline) != 0) html.Append("</u>");
                if ((flags & TextStyle.Italic) != 0) html.Append("</i>");
                if (strong) html.Append("</b>");
            }
        }
    }
}
