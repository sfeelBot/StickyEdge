using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace StickyEdge
{
    public partial class App
    {
        private static NotesWindow? _notesWindow;
        internal static IEnumerable<NoteData> Notes => _state?.Notes ?? Enumerable.Empty<NoteData>();
        internal static NoteTheme Theme => _state?.Theme ?? NoteTheme.System;
        internal static bool ConfirmDeletion => _state?.ConfirmDeletion ?? true;
        internal static bool DarkTheme { get; private set; }

        private static readonly (string Key, string Dark)[] ThemeColors =
        {
            ("LibraryBackground", "#202327"), ("LibraryCard", "#2B3035"), ("PanelBackground", "#2B3035"),
            ("PanelEdgeBrush", "#57616B"), ("InkBrush", "#F2F2EE"), ("InkMutedBrush", "#C4C8CC"),
            ("HeaderFill", "#1FFFFFFF"), ("HoverFill", "#23FFFFFF"), ("PressedFill", "#39FFFFFF"),
            ("ControlFill", "#414850"), ("ControlBorder", "#77838F"), ("PopupFill", "#2B3035"),
            ("FocusRingBrush", "#F2F2EE"), ("AccentBrush", "#E1E9E6"), ("OnAccentBrush", "#242A2C"),
            ("HeaderDangerFill", "#563D40"), ("HeaderDangerInk", "#FFD4CE")
        };

        internal static void ApplyTheme()
        {
            DarkTheme = Theme == NoteTheme.Dark || Theme == NoteTheme.System &&
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1) is 0;
            foreach (var (key, dark) in ThemeColors)
            {
                if (DarkTheme) Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark));
                else Current.Resources.Remove(key);
            }
            foreach (var window in Current.Windows.OfType<NoteWindow>()) window.ApplyColor();
        }

        internal static void ChangeTheme(NoteTheme theme)
        {
            if (_state == null) return;
            _state.Theme = theme;
            ApplyTheme();
            SaveSoon();
        }

        internal static void SetConfirmDeletion(bool enabled)
        {
            if (_state == null) return;
            _state.ConfirmDeletion = enabled;
            SaveSoon();
        }

        internal static void NoteChanged(NoteData note)
        {
            SaveLiveEdit(note);
            note.UpdatedAt = NoteFolderSync.NextVersion(DateTimeOffset.UtcNow, note.UpdatedAt);
            if (NoteSyncRouting.EffectiveFolder(note, SyncFolder) != null)
                Current.Windows.OfType<NoteWindow>().FirstOrDefault(window => window.Entry == note && window.IsActive)?.MarkEditing();
            _notesWindow?.Refresh();
            SaveSoon();
        }

        internal static void ShowNotes(bool search = false, NoteSource? source = null)
        {
            if (_notesWindow == null)
            {
                _notesWindow = new NotesWindow();
                _notesWindow.Closed += (_, _) => _notesWindow = null;
                _notesWindow.Show();
            }
            _notesWindow.SetSource(source);
            if (_notesWindow.WindowState == WindowState.Minimized) _notesWindow.WindowState = WindowState.Normal;
            _notesWindow.Activate();
            if (search) _notesWindow.FocusSearch();
        }

        internal static void OpenNote(NoteData note)
        {
            OpenNotes(new[] { note });
        }

        internal static void OpenNotes(IEnumerable<NoteData> notes)
        {
            foreach (var note in notes.ToArray())
            {
                if (note.Closed)
                {
                    note.Closed = false;
                    SaveSoon();
                }
                var window = Current.Windows.OfType<NoteWindow>().FirstOrDefault(candidate => candidate.Entry == note) ?? Open(note);
                window.FocusNote();
            }
            _notesWindow?.Refresh();
        }

        internal static void CloseNote(NoteWindow window)
        {
            window.CompleteComposition();
            if (_state?.Notes.Contains(window.Entry) != true) return;
            CloseLive(window.Entry);
            window.Entry.Closed = true;
            window.ForceClose();
            SaveSoon();
            _notesWindow?.Refresh();
        }

        internal static async void DeleteNote(NoteData note, Window owner)
        {
            if (await DeleteNotes(new[] { note }, owner)) _notesWindow?.Refresh();
        }

        internal static async Task<bool> DeleteNotes(IEnumerable<NoteData> notes, Window owner)
        {
            if (_state == null) return false;
            var batch = notes.DistinctBy(note => note.Id).Where(_state.Notes.Contains).ToArray();
            if (batch.Length == 0) return false;
            string question = batch.Length == 1 ? "이 메모를 삭제할까요?" : $"선택한 메모 {batch.Length}개를 삭제할까요?";
            if (ConfirmDeletion && MessageBox.Show(owner, question, "StickyEdge",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return false;
            var probes = batch.Where(note => !SnapshotFenced(_state, note.Id)).Select(note =>
                (Note: note, Folder: NoteSyncRouting.EffectiveFolder(note, _state.SyncFolder)))
                .Where(entry => entry.Folder != null).ToArray();
            var found = await Task.WhenAll(probes.Select(entry => Task.Run(() =>
            {
                try { return LiveNoteStore.HasSeed(entry.Folder!, entry.Note.Id); }
                catch (Exception error) when (LiveFileError(error)) { return false; }
            })));
            if (EdgeWindow.AppExiting) return false;
            for (int index = 0; index < probes.Length; index++)
            {
                var probe = probes[index];
                if (!found[index] || !NoteSyncRouting.SameFolder(probe.Folder, NoteSyncRouting.EffectiveFolder(probe.Note, SyncFolder)))
                    continue;
                _state.ReservedLiveNotes.Add(probe.Note.Id);
                _ = LiveRoute(probe.Folder!).Request(probe: probe.Note.Id);
            }
            var deletedAt = DateTimeOffset.UtcNow;
            bool removed = false;
            foreach (var note in batch)
            {
                if (!_state.Notes.Contains(note) || _movingNotes.Contains(note)) continue;
                if (NoteSyncRouting.IsLiveFenced(_state, note.Id) || EnablingLive.Contains(note))
                {
                    removed |= TryDeleteLive(note, owner);
                    continue;
                }
                LiveWindow(note)?.ForceClose();
                NoteSyncRouting.RecordDeletion(_state, note, deletedAt);
                removed = true;
            }
            SaveNow();
            return removed;
        }

        internal static void CopyNote(NoteData note, Window owner) => CopyNotes(new[] { note }, owner);

        internal static void CopyNotes(IEnumerable<NoteData> notes, Window owner)
        {
            var batch = notes.ToArray();
            if (batch.Length == 0) return;
            var data = new DataObject(DataFormats.UnicodeText, NoteBatch.PlainText(batch));
            data.SetData(DataFormats.Html, NoteBatch.ClipboardHtml(batch));
            if (batch.Length == 1 && batch[0].Attachments?.FirstOrDefault() is NoteAttachment attachment &&
                NoteMedia.Decode(attachment.Png) is BitmapSource bitmap)
                data.SetImage(bitmap);
            try { Clipboard.SetDataObject(data, true); }
            catch (ExternalException)
            {
                MessageBox.Show(owner, "클립보드를 사용할 수 없습니다. 잠시 후 다시 시도하세요.", "StickyEdge");
            }
        }

        internal static bool HandleNoteShortcut(Window window, KeyEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return false;
            if (e.Key == Key.Tab && (Keyboard.Modifiers & ModifierKeys.Alt) == 0)
            {
                ShowNotesIfAbsent();
                var windows = Current.Windows.OfType<NoteWindow>().Cast<Window>().Append(_notesWindow!).ToArray();
                int index = Array.IndexOf(windows, window);
                int direction = (Keyboard.Modifiers & ModifierKeys.Shift) == 0 ? 1 : -1;
                var target = windows[(index + direction + windows.Length) % windows.Length];
                if (target is NoteWindow note) note.FocusNote();
                else ShowNotes();
                return true;
            }
            if (Keyboard.Modifiers != ModifierKeys.Control) return false;
            switch (e.Key)
            {
                case Key.N: AddNote("text"); return true;
                case Key.H: ShowNotes(); return true;
                case Key.F: ShowNotes(search: true); return true;
                case Key.S:
                    if (!e.IsRepeat) SaveNoteShortcut(window);
                    return true;
                case Key.W when window is NoteWindow note: CloseNote(note); return true;
                case Key.W: window.Close(); return true;
                case Key.D when window is NoteWindow note: DeleteNote(note.Entry, window); return true;
                default: return false;
            }
        }

        private static void ShowNotesIfAbsent()
        {
            if (_notesWindow == null) ShowNotes();
        }
    }
}
