using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace StickyEdge
{
    public sealed class BoldTextBox : RichTextBox
    {
        private static readonly Regex NewLine = new(@"\r\n|[\r\n]");

        public bool FullFormatting { get; set; }

        public BoldTextBox()
        {
            InputBindings.Add(new KeyBinding(EditingCommands.ToggleBold, Key.B, ModifierKeys.Control));
            InputBindings.Add(new KeyBinding(EditingCommands.ToggleItalic, Key.I, ModifierKeys.Control));
            InputBindings.Add(new KeyBinding(EditingCommands.ToggleBullets, Key.L, ModifierKeys.Control | ModifierKeys.Shift));
            PreviewKeyDown += (_, e) =>
            {
                if (FullFormatting && Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.U or Key.T)
                {
                    ToggleDecoration(e.Key == Key.U ? TextStyle.Underline : TextStyle.Strike);
                    e.Handled = true;
                    return;
                }
                if (Keyboard.Modifiers != ModifierKeys.Control || !Selection.IsEmpty ||
                    CaretPosition.Paragraph is not Paragraph paragraph ||
                    new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text.Length != 0) return;

                // WPF cannot retain insertion styling in an empty paragraph with no text run.
                if (e.Key == Key.B)
                    paragraph.FontWeight = paragraph.FontWeight == FontWeights.Bold ? FontWeights.Normal : FontWeights.Bold;
                else if (FullFormatting && e.Key == Key.I)
                    paragraph.FontStyle = paragraph.FontStyle == FontStyles.Italic ? FontStyles.Normal : FontStyles.Italic;
                else return;
                e.Handled = true;
            };
            CommandManager.AddPreviewExecutedHandler(this, (_, e) =>
            {
                if (e.Command is not RoutedCommand command || command.OwnerType != typeof(EditingCommands)) return;
                string name = command.Name;
                if (FullFormatting && name is nameof(EditingCommands.ToggleItalic) or nameof(EditingCommands.ToggleBullets)) return;
                if (name != nameof(EditingCommands.ToggleBold) &&
                    (name.StartsWith("Toggle", StringComparison.Ordinal) || name.StartsWith("Align", StringComparison.Ordinal) ||
                     name.StartsWith("Apply", StringComparison.Ordinal) || name.EndsWith("FontSize", StringComparison.Ordinal) ||
                     name.EndsWith("Indentation", StringComparison.Ordinal)))
                    e.Handled = true;
            });
            DataObject.AddPastingHandler(this, (_, e) =>
            {
                if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText))
                {
                    e.CancelCommand();
                    return;
                }
                if (!AcceptsReturn && e.DataObject.GetData(DataFormats.UnicodeText) is string text && NewLine.IsMatch(text))
                {
                    e.CancelCommand();
                    Selection.Text = NewLine.Replace(text, " ");
                    return;
                }
                e.FormatToApply = DataFormats.UnicodeText;
            });
        }

        private void ToggleDecoration(TextStyle style)
        {
            if (Selection.IsEmpty)
            {
                var current = Selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
                var next = MakeDecorations(DecorationStyles(current) ^ style);
                if (CaretPosition.Paragraph is Paragraph paragraph &&
                    new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text.Length == 0)
                    paragraph.TextDecorations = next;
                else Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, next);
                return;
            }

            // Keep the other decoration on every run, including in a mixed selection.
            var segments = new List<(TextRange Range, TextStyle Style)>();
            var end = Selection.End;
            var position = Selection.Start;
            while (position.CompareTo(end) < 0)
            {
                var next = position.GetNextContextPosition(LogicalDirection.Forward);
                if (next == null || next.CompareTo(end) > 0) next = end;
                if (position.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
                {
                    var range = new TextRange(position, next);
                    segments.Add((range, DecorationStyles(range.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection)));
                }
                position = next;
            }
            bool apply = segments.Any(segment => (segment.Style & style) == 0);
            BeginChange();
            try
            {
                foreach (var (range, existing) in segments)
                    range.ApplyPropertyValue(Inline.TextDecorationsProperty, MakeDecorations(apply ? existing | style : existing & ~style));
            }
            finally { EndChange(); }
        }

        private static TextStyle DecorationStyles(TextDecorationCollection? decorations)
        {
            var style = TextStyle.None;
            if (decorations == null) return style;
            foreach (var decoration in decorations)
                style |= decoration.Location switch
                {
                    TextDecorationLocation.Underline => TextStyle.Underline,
                    TextDecorationLocation.Strikethrough => TextStyle.Strike,
                    _ => TextStyle.None
                };
            return style;
        }

        private static TextDecorationCollection MakeDecorations(TextStyle style)
        {
            var decorations = new TextDecorationCollection();
            if ((style & TextStyle.Underline) != 0) decorations.Add(TextDecorations.Underline[0]);
            if ((style & TextStyle.Strike) != 0) decorations.Add(TextDecorations.Strikethrough[0]);
            return decorations;
        }

        public void LoadText(string text, IReadOnlyList<BoldSpan>? spans = null,
            IReadOnlyList<StyledSpan>? formatting = null, IReadOnlyList<int>? bullets = null)
        {
            var bold = new bool[text.Length];
            foreach (var span in spans ?? Array.Empty<BoldSpan>())
            {
                int start = Math.Clamp(span.Start, 0, text.Length);
                int end = (int)Math.Clamp((long)span.Start + span.Length, start, text.Length);
                Array.Fill(bold, true, start, end - start);
            }
            var styles = new TextStyle[text.Length];
            foreach (var span in formatting ?? Array.Empty<StyledSpan>())
            {
                int start = Math.Clamp(span.Start, 0, text.Length);
                int end = (int)Math.Clamp((long)span.Start + span.Length, start, text.Length);
                for (int index = start; index < end; index++) styles[index] |= span.Style;
            }

            var document = new FlowDocument { PagePadding = new Thickness(0) };
            var bulletedLines = bullets == null ? new HashSet<int>() : new HashSet<int>(bullets);
            List? list = null;
            int line = 0;
            void AddParagraph(int start, int end)
            {
                var paragraph = CreateParagraph(text, bold, styles, start, end);
                if (bulletedLines.Contains(line++))
                {
                    if (list == null)
                    {
                        list = new List { MarkerStyle = TextMarkerStyle.Disc, Margin = new Thickness(0), Padding = new Thickness(18, 0, 0, 0) };
                        document.Blocks.Add(list);
                    }
                    list.ListItems.Add(new ListItem(paragraph));
                }
                else
                {
                    document.Blocks.Add(paragraph);
                    list = null;
                }
            }

            int offset = 0;
            foreach (Match newline in NewLine.Matches(text))
            {
                AddParagraph(offset, newline.Index);
                offset = newline.Index + newline.Length;
            }
            AddParagraph(offset, text.Length);
            Document = document;
        }

        public void PatchText(string text, IReadOnlyList<BoldSpan>? bold, IReadOnlyList<StyledSpan>? styles,
            IReadOnlyList<int>? bullets, Func<int, int> mapOffset)
        {
            int start = mapOffset(TextOffset(Selection.Start));
            int end = mapOffset(TextOffset(Selection.End));
            bool backwards = !Selection.IsEmpty && CaretPosition.CompareTo(Selection.Start) == 0;
            double vertical = VerticalOffset, horizontal = HorizontalOffset;
            bool undo = IsUndoEnabled;
            IsUndoEnabled = false;
            try
            {
                LoadText(text, bold, styles, bullets);
                var first = PointerAt(start);
                var last = PointerAt(end);
                Selection.Select(backwards ? last : first, backwards ? first : last);
                ScrollToHorizontalOffset(horizontal);
                ScrollToVerticalOffset(vertical);
            }
            finally { IsUndoEnabled = undo; }
        }

        private static int TextLength(TextPointer start, TextPointer end) =>
            new TextRange(start, end).Text.ReplaceLineEndings("\n").Length;

        private int TextOffset(TextPointer pointer)
        {
            int offset = 0;
            foreach (var (paragraph, _) in Paragraphs(Document.Blocks))
            {
                if (pointer.CompareTo(paragraph.ContentStart) <= 0) break;
                if (pointer.CompareTo(paragraph.ContentEnd) <= 0)
                    return offset + TextLength(paragraph.ContentStart, pointer);
                offset += TextLength(paragraph.ContentStart, paragraph.ContentEnd) + 1;
            }
            return offset;
        }

        private TextPointer PointerAt(int offset)
        {
            foreach (var (paragraph, _) in Paragraphs(Document.Blocks))
            {
                var start = paragraph.ContentStart;
                var end = paragraph.ContentEnd;
                int length = TextLength(start, end);
                if (offset > length) { offset -= length + 1; continue; }
                int low = 0, high = start.GetOffsetToPosition(end);
                while (low < high)
                {
                    int middle = low + (high - low) / 2;
                    if (TextLength(start, start.GetPositionAtOffset(middle)!) < offset) low = middle + 1;
                    else high = middle;
                }
                return start.GetPositionAtOffset(low)!.GetInsertionPosition(LogicalDirection.Forward);
            }
            return Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
        }

        private static Paragraph CreateParagraph(string text, bool[] bold, TextStyle[] styles, int start, int end)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0) };
            int runStart = start;
            while (runStart < end)
            {
                int runEnd = runStart + 1;
                while (runEnd < end && bold[runEnd] == bold[runStart] && styles[runEnd] == styles[runStart]) runEnd++;
                var run = new Run(text[runStart..runEnd]);
                if (bold[runStart]) run.FontWeight = FontWeights.Bold;
                if ((styles[runStart] & TextStyle.Italic) != 0) run.FontStyle = FontStyles.Italic;
                if ((styles[runStart] & (TextStyle.Underline | TextStyle.Strike)) != 0)
                    run.TextDecorations = MakeDecorations(styles[runStart]);
                paragraph.Inlines.Add(run);
                runStart = runEnd;
            }
            return paragraph;
        }

        public (string Text, List<BoldSpan> Spans) ReadText()
        {
            var (text, bold, _, _) = ReadContent();
            return (text, bold);
        }

        public (string Text, List<BoldSpan> Bold, List<StyledSpan> Styles, List<int> Bullets) ReadContent()
        {
            var text = new StringBuilder();
            var bold = new List<BoldSpan>();
            var styles = new List<StyledSpan>();
            var bullets = new List<int>();
            int line = 0;
            foreach (var (paragraph, bullet) in Paragraphs(Document.Blocks))
            {
                if (line > 0) text.Append("\r\n");
                if (bullet) bullets.Add(line);
                int start = text.Length;
                AppendInlines(paragraph.Inlines, text, bold, styles);
                // The persisted text also contains inline breaks, which LoadText reads as separate lines.
                line += 1 + NewLine.Count(text.ToString(start, text.Length - start));
            }
            return (text.ToString(), bold, styles, bullets);
        }

        private static IEnumerable<(Paragraph Paragraph, bool Bullet)> Paragraphs(BlockCollection blocks, bool bullet = false)
        {
            foreach (var block in blocks)
            {
                if (block is Paragraph paragraph) yield return (paragraph, bullet);
                else if (block is List list)
                    foreach (ListItem item in list.ListItems)
                        foreach (var child in Paragraphs(item.Blocks, true)) yield return child;
            }
        }

        private static void AppendInlines(InlineCollection inlines, StringBuilder text, List<BoldSpan> bold, List<StyledSpan> styles)
        {
            foreach (Inline inline in inlines)
            {
                switch (inline)
                {
                    case Run run:
                        int start = text.Length;
                        text.Append(run.Text);
                        if (text.Length == start) break;
                        if (run.FontWeight.ToOpenTypeWeight() >= FontWeights.Bold.ToOpenTypeWeight())
                        {
                            if (bold.Count > 0 && bold[^1].Start + bold[^1].Length == start)
                            {
                                var previous = bold[^1];
                                bold[^1] = new(previous.Start, text.Length - previous.Start);
                            }
                            else bold.Add(new(start, text.Length - start));
                        }
                        var style = DecorationStyles(run.TextDecorations);
                        if (run.FontStyle == FontStyles.Italic || run.FontStyle == FontStyles.Oblique) style |= TextStyle.Italic;
                        if (style != TextStyle.None) styles.Add(new(start, text.Length - start, style));
                        break;
                    case LineBreak:
                        text.Append("\r\n");
                        break;
                    case Span span:
                        AppendInlines(span.Inlines, text, bold, styles);
                        break;
                }
            }
        }
    }
}
