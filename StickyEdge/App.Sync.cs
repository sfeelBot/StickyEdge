using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace StickyEdge
{
    public readonly record struct FolderSyncRequest(bool ReportSuccess = false, bool RetryConflicts = false)
    {
        public FolderSyncRequest Combine(FolderSyncRequest next) =>
            new(ReportSuccess || next.ReportSuccess, RetryConflicts || next.RetryConflicts);

        public string? SuccessMessage(int failedFolders, bool unresolvedConflict) =>
            ReportSuccess && failedFolders == 0 && !unresolvedConflict ? "폴더 동기화를 마쳤습니다." : null;
    }

    public partial class App
    {
        private DispatcherTimer? _syncTimer;
        private static bool _syncRunning;
        private static (Window Owner, FolderSyncRequest Request)? _queuedSync;
        private static readonly Dictionary<(string Folder, string Id), DateTimeOffset> _deferredConflicts = new();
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
            NoteSyncRouting.SetDefaultFolder(_state, Path.Combine(picker.FolderName, "StickyEdge Notes"));
            SaveSoon();
            await SyncNotes(owner, new(ReportSuccess: true));
        }

        internal static void StopFolderSync(Window owner)
        {
            if (_state == null) return;
            if (_syncRunning)
            {
                MessageBox.Show(owner, "동기화가 끝난 뒤 다시 시도해 주세요.", "StickyEdge");
                return;
            }
            NoteSyncRouting.SetDefaultFolder(_state, null);
            SaveSoon();
        }

        internal static async void SaveNoteShortcut(Window owner)
        {
            SaveNow();
            await SyncNotes(owner, new(RetryConflicts: true));
        }

        internal static async Task SyncNotes(Window? reportTo = null, FolderSyncRequest request = default)
        {
            if (_state == null || EdgeWindow.AppExiting) return;
            if (_syncRunning)
            {
                if (reportTo != null)
                {
                    _queuedSync = _queuedSync is { } queued
                        ? (request.ReportSuccess || !queued.Request.ReportSuccess ? reportTo : queued.Owner,
                            queued.Request.Combine(request))
                        : (reportTo, request);
                }
                return;
            }
            _syncRunning = true;
            try
            {
                while (true)
                {
                    _queuedSync = null;
                    if (request.RetryConflicts) _deferredConflicts.Clear();
                    await SyncPass(_state, reportTo, request);
                    if (_queuedSync is not { } queued || EdgeWindow.AppExiting) break;
                    (reportTo, request) = queued;
                }
            }
            finally { _syncRunning = false; }
        }

        private static async Task SyncPass(AppState state, Window? reportTo, FolderSyncRequest request)
        {
            var batches = NoteSyncRouting.Partition(state);
            if (batches.Count == 0) return;
            var results = await Task.Run(() => NoteSyncRouting.ExchangeAll(batches));
            if (EdgeWindow.AppExiting) return;

            bool refresh = false;
            bool unresolvedConflict = false;
            var conflicts = new List<(string Folder, NoteRevision Local, NoteRevision Remote)>();
            foreach (var result in results)
            {
                foreach (var exchange in result.Exchanges)
                {
                    var key = (result.Folder, exchange.Remote.Id);
                    if (exchange.Decision == SyncDecision.Conflict)
                    {
                        if (!_deferredConflicts.TryGetValue(key, out var version) || version != exchange.Remote.Version)
                            conflicts.Add((result.Folder, exchange.Local!, exchange.Remote));
                        else unresolvedConflict = true;
                        continue;
                    }

                    _deferredConflicts.Remove(key);
                    bool received = exchange.Decision == SyncDecision.Receive;
                    bool changed = received
                        ? ReceiveRevision(result.Folder, exchange.Remote, exchange.Local)
                        : NoteSyncRouting.RecordBase(state, result.Folder, exchange.Local!, exchange.Remote.Version);
                    if (changed) SaveSoon();
                    refresh |= received && changed;
                }
            }

            if (refresh) _notesWindow?.Refresh();
            foreach (var conflict in conflicts)
            {
                unresolvedConflict |= !await ResolveConflict(state, conflict.Folder, conflict.Local, conflict.Remote);
                if (EdgeWindow.AppExiting) return;
            }
            int failed = results.Count(result => result.Error != null);
            if (reportTo != null && failed > 0)
                ShowSyncMessage(reportTo, $"{failed}개 공유 폴더를 읽거나 쓰지 못했습니다.");
            else if (request.SuccessMessage(failed, unresolvedConflict) is string message)
                ShowSyncMessage(reportTo, message);
        }

        private static async Task<bool> ResolveConflict(AppState state, string folder, NoteRevision local, NoteRevision remote)
        {
            if (!NoteSyncRouting.MatchesLocal(state, folder, local)) return false;
            var key = (folder, remote.Id);
            var dialog = new SyncConflictDialog(local, remote);
            dialog.ShowDialog();
            if (EdgeWindow.AppExiting) return false;
            _deferredConflicts[key] = remote.Version;
            if (dialog.KeepMine is not bool keepMine || !NoteSyncRouting.MatchesLocal(state, folder, local)) return false;
            try
            {
                var choice = await Task.Run(() => NoteFolderSync.Resolve(folder, local, remote, keepMine, DateTimeOffset.UtcNow));
                if (EdgeWindow.AppExiting || choice == null) return false;
                bool changed = keepMine
                    ? NoteSyncRouting.RecordBase(state, folder, local, choice.Version)
                    : ReceiveRevision(folder, choice, local);
                if (!changed) return false;
                _deferredConflicts.Remove(key);
                SaveSoon();
                _notesWindow?.Refresh();
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
            {
                if (!EdgeWindow.AppExiting) ShowSyncMessage(null, "공유 폴더에 접근하지 못했습니다. 다시 동기화해 주세요.");
                return false;
            }
        }

        private static void ShowSyncMessage(Window? owner, string message)
        {
            if (owner?.IsVisible == true) MessageBox.Show(owner, message, "StickyEdge");
            else MessageBox.Show(message, "StickyEdge");
        }

        private static bool ReceiveRevision(string folder, NoteRevision change, NoteRevision? expected)
        {
            if (_state == null || !NoteSyncRouting.CanApplyIncoming(_state, folder, change, expected)) return false;
            var existing = _state.Notes.FirstOrDefault(note => string.Equals(note.Id, change.Id, StringComparison.OrdinalIgnoreCase));
            var display = Current.Windows.OfType<NoteWindow>().FirstOrDefault(window => window.Entry == existing);
            display?.ForceClose();
            if (!NoteSyncRouting.ApplyIncoming(_state, folder, change, expected)) return false;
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
            finally
            {
                _syncRunning = false;
                if (_queuedSync is { } queued) await SyncNotes(queued.Owner, queued.Request);
            }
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
                        SetNoteFolder(moves[index].Note, moves[index].Source, destination, targetOverride);
                        moved++;
                        break;
                    case NoteMoveResult.SourceCleanupFailed when destination != null:
                        SetNoteFolder(moves[index].Note, moves[index].Source, destination, targetOverride);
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

        private static void SetNoteFolder(NoteData note, string? source, string? destination, string? folderOverride)
        {
            if (!NoteSyncRouting.SameFolder(source, destination)) note.SyncedVersion = null;
            note.SyncFolder = folderOverride;
        }
    }
}
