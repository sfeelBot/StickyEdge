using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace StickyEdge
{
    public partial class NotesWindow : Window
    {
        private sealed record Card(NoteData Note, string Title, string Preview, string Status, Brush Accent);
        private Card? Selected => Notes.SelectedItem as Card;
        private NoteSource? _source;

        public NotesWindow()
        {
            InitializeComponent();
            Refresh();
        }

        internal void SetSource(NoteSource? source)
        {
            _source = source;
            Refresh();
        }

        internal void FocusSearch()
        {
            Activate();
            Search.Focus();
            Search.SelectAll();
        }

        internal void Refresh()
        {
            if (Notes == null || Search == null) return;
            var current = Selected?.Note.Id;
            var cards = App.Notes.Where(note => NoteSearch.Matches(note, Search.Text))
                .OrderByDescending(note => _source?.Matches(note) == true)
                .ThenByDescending(note => note.UpdatedAt)
                .Select(note =>
                {
                    string content = note.Kind == "check" ? string.Join(" · ", note.Items.Select(item => item.Text)) : note.Text;
                    var preview = string.Join(" ", content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
                    var title = string.IsNullOrWhiteSpace(note.Title) ? note.Kind == "check" ? "체크리스트" : "글 메모" : note.Title;
                    if (preview.Length == 0) preview = note.SourceTitle ?? (note.Attachments?.Count > 0 ? "이미지 메모" : note.Ink?.Length > 0 ? "손글씨 메모" : "내용 없음");
                    var accent = new SolidColorBrush((Color)ColorConverter.ConvertFromString(NoteColors.Strips[NoteColors.IndexOf(note.Color)]));
                    return new Card(note, title, preview, note.Closed ? "보관됨" : "화면에 표시", accent);
                }).ToArray();
            Notes.ItemsSource = cards;
            Notes.SelectedItem = cards.FirstOrDefault(card => card.Note.Id == current) ?? cards.FirstOrDefault();
            Count.Text = $"메모 {cards.Length}개";
            Empty.Text = string.IsNullOrWhiteSpace(Search.Text) ? "아직 메모가 없습니다." : "일치하는 메모가 없습니다.";
            Empty.Visibility = cards.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateSelection();
        }

        private void SearchChanged(object sender, TextChangedEventArgs e) => Refresh();
        private void SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelection();
        private void UpdateSelection()
        {
            if (OpenButton == null) return;
            OpenButton.IsEnabled = CopyButton.IsEnabled = DeleteButton.IsEnabled = Selected != null;
        }
        private void NewNote(object sender, RoutedEventArgs e) => App.AddNote("text");
        private void OpenSelected(object sender, RoutedEventArgs e)
        {
            if (Selected is Card card) App.OpenNote(card.Note);
        }
        private void DeleteSelected(object sender, RoutedEventArgs e)
        {
            if (Selected is Card card) App.DeleteNote(card.Note, this);
        }
        private void CopySelected(object sender, RoutedEventArgs e)
        {
            if (Selected is Card card) App.CopyNote(card.Note, this);
        }

        private void ShowSettings(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = SettingsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var (theme, label) in new[] { (NoteTheme.System, "Windows 설정 사용"), (NoteTheme.Light, "밝게"), (NoteTheme.Dark, "어둡게") })
            {
                var choice = new MenuItem { Header = label, IsCheckable = true, IsChecked = App.Theme == theme };
                choice.Click += (_, _) => App.ChangeTheme(theme);
                menu.Items.Add(choice);
            }
            menu.Items.Add(new Separator());
            var confirm = new MenuItem { Header = "삭제 전에 확인", IsCheckable = true, IsChecked = App.ConfirmDeletion };
            confirm.Click += (_, _) => App.SetConfirmDeletion(confirm.IsChecked);
            menu.Items.Add(confirm);
            menu.Items.Add(new Separator());
            var folder = new MenuItem { Header = "동기화 폴더 선택", ToolTip = App.SyncFolder };
            folder.Click += (_, _) => App.PickSyncFolder(this);
            var sync = new MenuItem { Header = "지금 동기화", IsEnabled = App.SyncFolder != null };
            sync.Click += async (_, _) => await App.SyncNotes(this);
            var disconnect = new MenuItem { Header = "폴더 동기화 끄기", IsEnabled = App.SyncFolder != null };
            disconnect.Click += (_, _) => App.StopFolderSync();
            menu.Items.Add(folder);
            menu.Items.Add(sync);
            menu.Items.Add(disconnect);
            menu.IsOpen = true;
        }

        private void OnKeys(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
            {
                FocusSearch();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && Search.IsKeyboardFocusWithin)
            {
                Search.Clear();
                Notes.Focus();
                if (Notes.ItemContainerGenerator.ContainerFromItem(Selected) is ListBoxItem selected) selected.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && (Notes.IsKeyboardFocusWithin || Search.IsKeyboardFocusWithin))
            {
                OpenSelected(sender, e);
                e.Handled = true;
            }
            else if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control && Selected != null)
            {
                DeleteSelected(sender, e);
                e.Handled = true;
            }
            else e.Handled = App.HandleNoteShortcut(this, e);
        }
    }
}
