using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace StickyEdge
{
    public partial class ChecklistWindow : NoteWindow
    {
        protected override System.Windows.IInputElement Editor => NewItem;

        public ChecklistWindow(NoteData note) : base(note)
        {
            InitializeComponent();
            foreach (var item in note.Items) AddRow(item);
            NewItem.LoadText("");
            NewItem.TextChanged += (_, _) => { UpdateNewItemHint(); MarkEditing(); };
            NewItem.IsKeyboardFocusWithinChanged += (_, _) => UpdateNewItemHint();
            NewItem.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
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
            editor.TextChanged += (_, _) =>
            {
                (item.Text, item.BoldSpans) = editor.ReadText();
                AutomationProperties.SetName(check, item.Text);
                App.NoteChanged(Note);
            };
            RoutedEventHandler onCheck = (_, _) => { item.Done = check.IsChecked == true; UpdateCompletion(); App.NoteChanged(Note); };
            check.Checked += onCheck;
            check.Unchecked += onCheck;
            remove.Click += (_, _) =>
            {
                Note.Items.Remove(item);
                ItemsHost.Children.Remove(row);
                App.NoteChanged(Note);
            };
        }
    }
}
