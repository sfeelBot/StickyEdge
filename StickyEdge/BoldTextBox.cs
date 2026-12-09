using System;
using System.Collections.Generic;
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

        public BoldTextBox()
        {
            InputBindings.Add(new KeyBinding(EditingCommands.ToggleBold, Key.B, ModifierKeys.Control));
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.B || Keyboard.Modifiers != ModifierKeys.Control || !Selection.IsEmpty ||
                    CaretPosition.Paragraph is not Paragraph paragraph ||
                    new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text.Length != 0) return;

                // WPF cannot retain the insertion weight in an empty paragraph with no text run.
                paragraph.FontWeight = paragraph.FontWeight == FontWeights.Bold ? FontWeights.Normal : FontWeights.Bold;
                e.Handled = true;
            };
            CommandManager.AddPreviewExecutedHandler(this, (_, e) =>
            {
                if (e.Command is not RoutedCommand command || command.OwnerType != typeof(EditingCommands)) return;
                string name = command.Name;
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

        public void LoadText(string text, IReadOnlyList<BoldSpan>? spans = null)
        {
            var bold = new bool[text.Length];
            if (spans != null)
            {
                foreach (var span in spans)
                {
                    int start = Math.Clamp(span.Start, 0, text.Length);
                    int end = (int)Math.Clamp((long)span.Start + span.Length, start, text.Length);
                    Array.Fill(bold, true, start, end - start);
                }
            }

            var document = new FlowDocument { PagePadding = new Thickness(0) };
            int offset = 0;
            foreach (Match newline in NewLine.Matches(text))
            {
                document.Blocks.Add(CreateParagraph(text, bold, offset, newline.Index));
                offset = newline.Index + newline.Length;
            }
            document.Blocks.Add(CreateParagraph(text, bold, offset, text.Length));
            Document = document;
        }

        private static Paragraph CreateParagraph(string text, bool[] bold, int start, int end)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0) };
            int runStart = start;
            while (runStart < end)
            {
                int runEnd = runStart + 1;
                while (runEnd < end && bold[runEnd] == bold[runStart]) runEnd++;
                var run = new Run(text[runStart..runEnd]);
                if (bold[runStart]) run.FontWeight = FontWeights.Bold;
                paragraph.Inlines.Add(run);
                runStart = runEnd;
            }
            return paragraph;
        }

        public (string Text, List<BoldSpan> Spans) ReadText()
        {
            var text = new StringBuilder();
            var spans = new List<BoldSpan>();
            bool first = true;
            foreach (Block block in Document.Blocks)
            {
                if (!first) text.Append("\r\n");
                first = false;
                if (block is Paragraph paragraph) AppendInlines(paragraph.Inlines, text, spans);
            }
            return (text.ToString(), spans);
        }

        private static void AppendInlines(InlineCollection inlines, StringBuilder text, List<BoldSpan> spans)
        {
            foreach (Inline inline in inlines)
            {
                switch (inline)
                {
                    case Run run:
                        int start = text.Length;
                        text.Append(run.Text);
                        if (run.FontWeight.ToOpenTypeWeight() < FontWeights.Bold.ToOpenTypeWeight() || text.Length == start) break;
                        if (spans.Count > 0 && spans[^1].Start + spans[^1].Length == start)
                        {
                            var previous = spans[^1];
                            spans[^1] = new(previous.Start, text.Length - previous.Start);
                        }
                        else spans.Add(new(start, text.Length - start));
                        break;
                    case LineBreak:
                        text.Append("\r\n");
                        break;
                    case Span span:
                        AppendInlines(span.Inlines, text, spans);
                        break;
                }
            }
        }
    }
}
