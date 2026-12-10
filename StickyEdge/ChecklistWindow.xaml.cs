using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace StickyEdge
{
    public partial class ChecklistWindow : NoteWindow
    {
        private sealed record ItemRow(CheckItem Item, DockPanel Panel, BoldTextBox Editor, CheckBox Check, Action Refresh);
        private readonly List<ItemRow> _rows = new();
        protected override System.Windows.IInputElement Editor => NewItem;

        public ChecklistWindow(NoteData note) : base(note)
        {
            InitializeComponent();
            foreach (var item in note.Items) AddRow(item);
            NewItem.LoadText("");
            NewItem.TextChanged += (_, _) => { UpdateNewItemHint(); if (!ApplyingLive && !LiveReadOnly) MarkEditing(); };
            NewItem.IsKeyboardFocusWithinChanged += (_, _) => UpdateNewItemHint();
            NewItem.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || LiveReadOnly) return;
                var (text, spans) = NewItem.ReadText();
                if (string.IsNullOrWhiteSpace(text)) return;
                var item = CreateItem(text, spans);
                Note.Items.Add(item);
                AddRow(item);
                NewItem.LoadText("");
                e.Handled = true;
                App.NoteChanged(Note);
            };
            WireMedia(MediaHost);
            WireEditingStatus(EditingStatus);
            WireHeader(Header, TitleBox, PinButton, ColorButton, OpacityButton, CloseButton);
        }

        protected override void SetBodyReadOnly(bool readOnly)
        {
            NewItem.IsReadOnly = readOnly;
            ItemsHost.IsEnabled = !readOnly;
        }

        protected override void RenderBody(NoteData previous, LiveNoteView? from, LiveNoteView to)
        {
            var items = Note.Items;
            for (int index = 0; index < items.Count; index++)
            {
                var next = items[index];
                if (index == _rows.Count) { AddRow(next); continue; }
                var row = _rows[index];
                if (row.Item.Text != next.Text || !(row.Item.BoldSpans ?? []).SequenceEqual(next.BoldSpans ?? []))
                    row.Editor.PatchText(next.Text, next.BoldSpans, null, null, offset => Math.Min(offset, next.Text.Length));
                row.Item.Text = next.Text;
                row.Item.BoldSpans = next.BoldSpans;
                if (row.Item.Done != next.Done)
                {
                    row.Item.Done = next.Done;
                    row.Check.IsChecked = next.Done;
                    row.Refresh();
                }
                AutomationProperties.SetName(row.Check, next.Text);
            }
            while (_rows.Count > items.Count)
            {
                ItemsHost.Children.Remove(_rows[^1].Panel);
                _rows.RemoveAt(_rows.Count - 1);
            }
            Note.Items = _rows.Select(row => row.Item).ToList();
        }

        private void UpdateNewItemHint() => NewItemHint.Visibility =
            !NewItem.IsKeyboardFocusWithin && NewItem.ReadText().Text.Length == 0
                ? Visibility.Visible : Visibility.Collapsed;

        private static CheckItem CreateItem(string text, List<BoldSpan> spans)
        {
            string trimmed = text.Trim();
            int start = text.Length - text.TrimStart().Length;
            int end = start + trimmed.Length;
            var item = new CheckItem { Text = trimmed, BoldSpans = new() };
            foreach (var span in spans)
            {
                int first = Math.Max(start, span.Start);
                int last = Math.Min(end, span.Start + span.Length);
                if (last > first) item.BoldSpans.Add(new(first - start, last - first));
            }
            return item;
        }

        private void AddRow(CheckItem item)
        {
            var remove = new Button
            {
                Content = "", Style = (Style)FindResource("HeaderButton"), ToolTip = "항목 삭제",
                VerticalAlignment = VerticalAlignment.Top
            };
            AutomationProperties.SetName(remove, "항목 삭제");
            var check = new CheckBox { IsChecked = item.Done, Width = 26, VerticalAlignment = VerticalAlignment.Top };
            AutomationProperties.SetName(check, item.Text);
            var editor = new BoldTextBox
            {
                Style = (Style)FindResource("NoteEditor"),
                AcceptsReturn = false,
                Margin = new Thickness(0, 5, 4, 3)
            };
            AutomationProperties.SetName(editor, "항목 내용");
            editor.LoadText(item.Text, item.BoldSpans);

            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(check);
            row.Children.Add(editor);
            ItemsHost.Children.Add(row);

            void UpdateCompletion()
            {
                editor.SetResourceReference(ForegroundProperty, item.Done ? "InkMutedBrush" : "InkBrush");
                if (item.Done) editor.Document.Resources[typeof(Paragraph)] = FindResource("CompletedCheckParagraph");
                else editor.Document.Resources.Remove(typeof(Paragraph));
            }
            UpdateCompletion();
            var entry = new ItemRow(item, row, editor, check, UpdateCompletion);
            _rows.Add(entry);
            editor.TextChanged += (_, _) =>
            {
                if (ApplyingLive || LiveReadOnly) return;
                (item.Text, item.BoldSpans) = editor.ReadText();
                AutomationProperties.SetName(check, item.Text);
                App.NoteChanged(Note);
            };
            RoutedEventHandler onCheck = (_, _) =>
            {
                if (ApplyingLive || LiveReadOnly) return;
                item.Done = check.IsChecked == true;
                UpdateCompletion();
                App.NoteChanged(Note);
            };
            check.Checked += onCheck;
            check.Unchecked += onCheck;
            remove.Click += (_, _) =>
            {
                Note.Items.Remove(item);
                _rows.Remove(entry);
                ItemsHost.Children.Remove(row);
                App.NoteChanged(Note);
            };
        }
    }
}
