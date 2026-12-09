using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace StickyEdge
{
    public partial class App
    {
        private DispatcherTimer? _syncTimer;
        private static bool _syncRunning;
        internal static string? SyncFolder => _state?.SyncFolder;

        private void StartFolderSync()
        {
            _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            _syncTimer.Tick += async (_, _) => await SyncNotes();
            _syncTimer.Start();
        }

        internal static async void PickSyncFolder(Window owner)
        {
            if (_state == null) return;
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "메모 파일을 동기화할 폴더" };
            if (picker.ShowDialog(owner) != true) return;
            _state.SyncFolder = Path.Combine(picker.FolderName, "StickyEdge Notes");
            SaveSoon();
            await SyncNotes(owner);
        }

        internal static void StopFolderSync()
        {
            if (_state == null) return;
            _state.SyncFolder = null;
            SaveSoon();
        }

        internal static async Task SyncNotes(Window? reportTo = null)
        {
            if (_state?.SyncFolder is not string directory || _syncRunning) return;
            _syncRunning = true;
            try
            {
                var snapshot = _state.Notes.Select(NoteFolderSync.Snapshot)
                    .Concat(_state.DeletedNotes.Select(item => new NoteRevision(item.Key, item.Value, null))).ToArray();
                var changes = await Task.Run(() => NoteFolderSync.Exchange(directory, snapshot));
                if (EdgeWindow.AppExiting || _state.SyncFolder != directory) return;
                foreach (var change in changes) ReceiveRevision(change);
                if (changes.Count > 0)
                {
                    SaveSoon();
                    _notesWindow?.Refresh();
                }
                if (reportTo?.IsVisible == true)
                    MessageBox.Show(reportTo, "폴더 동기화를 마쳤습니다.", "StickyEdge");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
            {
                if (reportTo?.IsVisible == true)
                    MessageBox.Show(reportTo, "동기화 폴더를 읽거나 쓸 수 없습니다.", "StickyEdge");
            }
            finally { _syncRunning = false; }
        }

        private static void ReceiveRevision(NoteRevision change)
        {
            if (_state == null) return;
            var existing = _state.Notes.FirstOrDefault(note => string.Equals(note.Id, change.Id, StringComparison.OrdinalIgnoreCase));
            if (existing != null && existing.UpdatedAt >= change.Version) return;
            if (_state.DeletedNotes.TryGetValue(change.Id, out var deleted) && deleted >= change.Version) return;
            var display = Current.Windows.OfType<NoteWindow>().FirstOrDefault(window => window.Entry == existing);
            display?.ForceClose();
            if (change.Content == null)
            {
                if (existing != null) _state.Notes.Remove(existing);
                _state.DeletedNotes[change.Id] = change.Version;
                return;
            }
            var target = existing ?? new NoteData { Id = change.Id, Closed = true };
            NoteFolderSync.Apply(target, change.Content);
            target.UpdatedAt = change.Version;
            _state.DeletedNotes.Remove(change.Id);
            if (existing == null) _state.Notes.Add(target);
            if (display != null && !target.Closed) Open(target);
        }
    }
}
