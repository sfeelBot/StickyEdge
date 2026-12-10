using System;
using System.Collections.Generic;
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
        internal static bool HasSyncFolders => _state != null && (_state.SyncFolder != null ||
            _state.Notes.Any(note => note.SyncFolder != null) || _state.DeletedNoteFolders.Count > 0);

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
            if (_syncRunning)
            {
                MessageBox.Show(owner, "동기화가 끝난 뒤 다시 시도해 주세요.", "StickyEdge");
                return;
            }
            _state.SyncFolder = Path.Combine(picker.FolderName, "StickyEdge Notes");
            SaveSoon();
            await SyncNotes(owner);
        }

        internal static void StopFolderSync(Window owner)
        {
            if (_state == null) return;
            if (_syncRunning)
            {
                MessageBox.Show(owner, "동기화가 끝난 뒤 다시 시도해 주세요.", "StickyEdge");
                return;
            }
            _state.SyncFolder = null;
            SaveSoon();
        }

        internal static async Task SyncNotes(Window? reportTo = null)
        {
            if (_state == null || _syncRunning) return;
            var batches = NoteSyncRouting.Partition(_state);
            if (batches.Count == 0)
            {
                if (reportTo?.IsVisible == true)
                    MessageBox.Show(reportTo, "동기화할 폴더가 없습니다.", "StickyEdge");
                return;
            }
            _syncRunning = true;
            try
            {
                var results = await Task.Run(() => NoteSyncRouting.ExchangeAll(batches));
                if (EdgeWindow.AppExiting || _state == null) return;
                int changed = 0;
                foreach (var result in results.Where(result => result.Error == null))
                    foreach (var change in result.Changes)
                        if (ReceiveRevision(result.Folder, change)) changed++;
                if (changed > 0)
                {
                    SaveSoon();
                    _notesWindow?.Refresh();
                }
                if (reportTo?.IsVisible == true)
                {
                    int failed = results.Count(result => result.Error != null);
                    string message = failed == 0
                        ? "폴더 동기화를 마쳤습니다."
                        : $"{results.Count - failed}개 폴더는 동기화했고, {failed}개 폴더는 읽거나 쓰지 못했습니다.";
                    MessageBox.Show(reportTo, message, "StickyEdge");
                }
            }
            finally { _syncRunning = false; }
        }

        private static bool ReceiveRevision(string folder, NoteRevision change)
        {
            if (_state == null || !NoteSyncRouting.CanApplyIncoming(_state, folder, change)) return false;
            var existing = _state.Notes.FirstOrDefault(note => string.Equals(note.Id, change.Id, StringComparison.OrdinalIgnoreCase));
            var display = Current.Windows.OfType<NoteWindow>().FirstOrDefault(window => window.Entry == existing);
            display?.ForceClose();
            if (!NoteSyncRouting.ApplyIncoming(_state, folder, change)) return false;
            var target = _state.Notes.FirstOrDefault(note => string.Equals(note.Id, change.Id, StringComparison.OrdinalIgnoreCase));
            if (display != null && target != null && !target.Closed) Open(target);
            return true;
        }

        internal static async void PickNoteSyncFolder(Window owner, IEnumerable<NoteData> notes)
        {
            if (_state == null) return;
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "선택한 메모를 동기화할 폴더" };
            if (picker.ShowDialog(owner) != true) return;
            await ChangeNoteSyncFolders(owner, notes, Path.Combine(picker.FolderName, "StickyEdge Notes"));
        }

        internal static async Task UseDefaultNoteSyncFolder(Window owner, IEnumerable<NoteData> notes)
        {
            await ChangeNoteSyncFolders(owner, notes, null);
        }

        private static async Task ChangeNoteSyncFolders(Window owner, IEnumerable<NoteData> notes, string? requestedOverride)
        {
            if (_syncRunning)
            {
                MessageBox.Show(owner, "동기화가 끝난 뒤 다시 시도해 주세요.", "StickyEdge");
                return;
            }
            _syncRunning = true;
            try { await ChangeNoteSyncFoldersCore(owner, notes, requestedOverride); }
            finally { _syncRunning = false; }
        }

        private static async Task ChangeNoteSyncFoldersCore(Window owner, IEnumerable<NoteData> notes, string? requestedOverride)
        {
            if (_state == null) return;
            var selected = notes.DistinctBy(note => note.Id).Where(note => _state.Notes.Contains(note)).ToArray();
            if (selected.Length == 0) return;
            string? targetOverride = NoteSyncRouting.SameFolder(requestedOverride, _state.SyncFolder) ? null : requestedOverride;
            string? destination = targetOverride ?? _state.SyncFolder;
            var moves = selected.Select(note => new
            {
                Note = note,
                Source = NoteSyncRouting.EffectiveFolder(note, _state.SyncFolder),
                Revision = NoteFolderSync.Snapshot(note)
            }).ToArray();
            var results = await Task.Run(() => moves.Select(move =>
                NoteFolderSync.Move(move.Source, destination, move.Revision)).ToArray());
            int moved = 0, failed = 0, leftovers = 0;
            for (int index = 0; index < moves.Length; index++)
            {
                switch (results[index])
                {
                    case NoteMoveResult.Moved:
                        moves[index].Note.SyncFolder = targetOverride;
                        moved++;
                        break;
                    case NoteMoveResult.SourceCleanupFailed when destination != null:
                        moves[index].Note.SyncFolder = targetOverride;
                        moved++;
                        leftovers++;
                        break;
                    default:
                        failed++;
                        break;
                }
            }
            SaveSoon();
            _notesWindow?.Refresh();
            string message = failed == 0 && leftovers == 0
                ? $"선택한 메모 {moved}개의 동기화 폴더를 변경했습니다."
                : $"{moved}개를 변경했고, {failed}개는 최신 파일 또는 폴더 오류 때문에 기존 설정을 유지했습니다." +
                  (leftovers > 0 ? $" 이전 폴더에 지우지 못한 파일 {leftovers}개가 남았습니다." : "");
            MessageBox.Show(owner, message, "StickyEdge");
        }
    }
}
