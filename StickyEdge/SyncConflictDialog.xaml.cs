using System;
using System.Linq;
using System.Windows;

namespace StickyEdge
{
    public partial class SyncConflictDialog : Window
    {
        internal bool? KeepMine { get; private set; }

        internal SyncConflictDialog(NoteRevision local, NoteRevision remote)
        {
            InitializeComponent();
            string? title = local.Content?.Title;
            if (string.IsNullOrWhiteSpace(title)) title = remote.Content?.Title;
            NoteTitle.Text = Shorten(title, "제목 없는 메모", 72);
            Mine.Text = Preview(local.Content);
            Theirs.Text = Preview(remote.Content);
        }

        private void ChooseMine(object sender, RoutedEventArgs e) { KeepMine = true; Close(); }
        private void ChooseTheirs(object sender, RoutedEventArgs e) { KeepMine = false; Close(); }
        private void Defer(object sender, RoutedEventArgs e) => Close();

        private static string Preview(NoteData? note)
        {
            if (note == null) return "삭제된 메모";
            string text = note.Kind == "check"
                ? string.Join(" · ", note.Items?.Where(item => item != null).Select(item =>
                    (item.Done ? "☑ " : "☐ ") + item.Text).Take(5) ?? Enumerable.Empty<string>())
                : note.Text;
            string empty = note.SourceTitle ?? (note.Attachments?.Count > 0 ? "이미지 메모" :
                note.Ink?.Length > 0 ? "손글씨 메모" : "내용 없음");
            return Shorten(text, Shorten(empty, "내용 없음", 120), 120);
        }

        private static string Shorten(string? text, string empty, int length)
        {
            if (string.IsNullOrWhiteSpace(text)) return empty;
            text = text.Trim().Replace('\r', ' ').Replace('\n', ' ');
            return text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)] + "…";
        }
    }
}
