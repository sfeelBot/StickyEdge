using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace StickyEdge
{
    public partial class NotesWindow : Window
    {
        private sealed record Card(NoteData Note, string Title, string Preview, string Status, string Folder, string? FolderPath, Brush Accent);
        private Card[] SelectedCards => Notes.Items.OfType<Card>()
            .Where(card => Notes.SelectedItems.Contains(card)).ToArray();
        private NoteSource? _source;

        public NotesWindow()
        {
            InitializeComponent();
            Refresh(selectFirst: true);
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

        internal void Refresh(IReadOnlyCollection<string>? selectionIds = null, bool selectFirst = false)
        {
            if (Notes == null || Search == null) return;
            var selected = selectionIds == null
                ? new HashSet<string>(SelectedCards.Select(card => card.Note.Id))
                : new HashSet<string>(selectionIds);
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
                    string? effective = NoteSyncRouting.EffectiveFolder(note, App.SyncFolder);
                    string mode = effective == null ? "개인" : note.LiveSync ? "공유+글자단위" : "공유";
                    string folder = note.SyncFolder == null ? mode : mode + " · " + FolderLabel(note.SyncFolder);
                    return new Card(note, title, preview, App.LiveNotice(note) ?? (note.Closed ? "보관됨" : "화면에 표시"),
                        folder, effective, accent);
                }).ToArray();
            Notes.ItemsSource = cards;
            foreach (var card in cards.Where(card => selected.Contains(card.Note.Id))) Notes.SelectedItems.Add(card);
            if (selectFirst && Notes.SelectedItems.Count == 0 && cards.Length > 0) Notes.SelectedItem = cards[0];
            Empty.Text = string.IsNullOrWhiteSpace(Search.Text) ? "아직 메모가 없습니다." : "일치하는 메모가 없습니다.";
            Empty.Visibility = cards.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateSelection();
        }

        private void SearchChanged(object sender, TextChangedEventArgs e) => Refresh(selectFirst: true);
        private void SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelection();
        private void UpdateSelection()
        {
            if (OpenButton == null) return;
            int selected = SelectedCards.Length;
            OpenButton.IsEnabled = CopyButton.IsEnabled = DeleteButton.IsEnabled = selected > 0;
            FolderButton.IsEnabled = selected > 0;
            Count.Text = $"전체 {Notes.Items.Count}개 · 선택 {selected}개";
        }
        private static string FolderLabel(string folder)
        {
            string path = Path.TrimEndingDirectorySeparator(folder);
            string? parent = Path.GetDirectoryName(path);
            return parent == null ? path : Path.GetFileName(parent);
        }
        private void NewNote(object sender, RoutedEventArgs e) => App.AddNote("text");
        private void OpenSelected(object sender, RoutedEventArgs e)
        {
            App.OpenNotes(SelectedCards.Select(card => card.Note));
        }
        private void OpenDoubleClicked(object sender, MouseButtonEventArgs e)
        {
            if (ItemsControl.ContainerFromElement(Notes, e.OriginalSource as DependencyObject) is ListBoxItem)
                OpenSelected(sender, e);
        }
        private async void DeleteSelected(object sender, RoutedEventArgs e)
        {
            var cards = SelectedCards;
            if (cards.Length == 0) return;
            var deleted = new HashSet<string>(cards.Select(card => card.Note.Id));
            string? next = NoteBatch.NextSelectionId(Notes.Items.OfType<Card>().Select(card => card.Note.Id).ToArray(), deleted);
            if (!await App.DeleteNotes(cards.Select(card => card.Note), this) || !IsVisible) return;
            Refresh(next == null ? Array.Empty<string>() : new[] { next });
            Notes.Focus();
            if (next != null && Notes.SelectedItem is Card selected &&
                Notes.ItemContainerGenerator.ContainerFromItem(selected) is ListBoxItem item) item.Focus();
        }
        private void CopySelected(object sender, RoutedEventArgs e)
        {
            App.CopyNotes(SelectedCards.Select(card => card.Note), this);
        }

        private void ShowNoteFolderMenu(object sender, RoutedEventArgs e)
        {
            var selected = SelectedCards.Select(card => card.Note).ToArray();
            if (selected.Length == 0) return;
            var menu = new ContextMenu { PlacementTarget = FolderButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var choose = new MenuItem { Header = "선택 메모 공유 폴더 지정" };
            choose.Click += (_, _) => App.PickNoteSyncFolder(this, selected);
            var useDefault = new MenuItem { Header = App.SyncFolder == null ? "기본 폴더 사용 (동기화 끔)" : "기본 폴더 사용" };
            useDefault.Click += async (_, _) => await App.UseDefaultNoteSyncFolder(this, selected);
            menu.Items.Add(choose);
            menu.Items.Add(useDefault);
            if (selected.Length == 1)
            {
                var note = selected[0];
                var live = new MenuItem
                {
                    Header = "공유+글자단위",
                    IsCheckable = true,
                    IsChecked = note.LiveSync,
                    IsEnabled = NoteSyncRouting.EffectiveFolder(note, App.SyncFolder) != null
                };
                live.Click += async (_, _) => await App.ToggleLive(note, this);
                menu.Items.Add(new Separator());
                menu.Items.Add(live);
                if (!note.LiveSync && live.IsEnabled && App.HasLiveReservation(note))
                {
                    var leave = new MenuItem { Header = "개인 복사본으로 전환" };
                    leave.Click += async (_, _) => await App.ToggleLive(note, this, leaveUnloaded: true);
                    menu.Items.Add(leave);
                }
            }
            menu.IsOpen = true;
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
            var updates = new MenuItem { Header = "업데이트 알림", IsCheckable = true, IsChecked = App.CheckUpdates };
            updates.Click += (_, _) => App.SetCheckUpdates(updates.IsChecked);
            menu.Items.Add(updates);
            if (App.StartupExecutablePath is { } executablePath)
            {
                const string unreadable = "자동 실행 설정을 읽을 수 없습니다.";
                bool? enabled = StartupRegistration.ReadEnabled();
                var startup = new MenuItem
                {
                    Header = "Windows 시작 시 실행", IsCheckable = true,
                    IsChecked = enabled == true, IsEnabled = enabled.HasValue,
                    ToolTip = enabled == null ? unreadable : null
                };
                ToolTipService.SetShowOnDisabled(startup, true);
                startup.Click += (_, _) =>
                {
                    bool requested = startup.IsChecked;
                    bool saved = StartupRegistration.TrySetEnabled(executablePath, requested);
                    bool? actual = StartupRegistration.ReadEnabled();
                    startup.IsChecked = actual ?? (enabled == true);
                    if (!saved || actual != requested)
                        MessageBox.Show(this, "자동 실행 설정을 변경하지 못했습니다.", "StickyEdge",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                };
                menu.Items.Add(startup);
            }
            var revealOnClick = new MenuItem { Header = "클릭해야 열기", IsCheckable = true, IsChecked = App.RevealOnClick };
            revealOnClick.Click += (_, _) => App.SetRevealOnClick(revealOnClick.IsChecked);
            menu.Items.Add(revealOnClick);
            menu.Items.Add(new Separator());
            var folder = new MenuItem { Header = "기본 동기화 폴더 선택", ToolTip = App.SyncFolder };
            folder.Click += (_, _) => App.PickSyncFolder(this);
            var sync = new MenuItem { Header = "지금 동기화", IsEnabled = App.HasSyncFolders };
            sync.Click += async (_, _) => await App.SyncNotes(this, new(ReportSuccess: true, RetryConflicts: true));
            var disconnect = new MenuItem { Header = "기본 폴더 동기화 끄기", IsEnabled = App.SyncFolder != null };
            disconnect.Click += (_, _) => App.StopFolderSync(this);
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
                if (Notes.SelectedItem is Card card && Notes.ItemContainerGenerator.ContainerFromItem(card) is ListBoxItem selected)
                    selected.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && Notes.IsKeyboardFocusWithin)
            {
                Notes.UnselectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && (Notes.IsKeyboardFocusWithin || Search.IsKeyboardFocusWithin))
            {
                OpenSelected(sender, e);
                e.Handled = true;
            }
            else if (e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None && Notes.IsKeyboardFocusWithin)
            {
                DeleteSelected(sender, e);
                e.Handled = true;
            }
            else if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control && Notes.IsKeyboardFocusWithin)
            {
                Notes.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && Notes.IsKeyboardFocusWithin)
            {
                CopySelected(sender, e);
                e.Handled = true;
            }
            else if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control && SelectedCards.Length > 0)
            {
                DeleteSelected(sender, e);
                e.Handled = true;
            }
            else e.Handled = App.HandleNoteShortcut(this, e);
        }
    }
}
