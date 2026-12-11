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
        private static readonly HashSet<NoteData> _movingNotes = new();
        private static (string Id, SyncConflictDialog Dialog)? _activeConflict;
        internal static string? SyncFolder => _state?.SyncFolder;
        internal static bool HasSyncFolders => _state != null && (_state.SyncFolder != null ||
            _state.Notes.Any(note => note.SyncFolder != null) || _state.DeletedNoteFolders.Count > 0 ||
            _state.LiveOutboxFolders.Count > 0);

        private void StartFolderSync()
        {
            StartLiveSync();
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
            if (await ChangeDefaultFolder(owner, Path.Combine(picker.FolderName, "StickyEdge Notes")))
                await SyncNotes(owner, new FolderSyncRequest(ReportSuccess: true).Combine(_queuedSync?.Request ?? default));
            else if (_queuedSync is { } queued)
                await SyncNotes(queued.Owner, queued.Request);
        }

        internal static async void StopFolderSync(Window owner)
        {
            if (_state == null) return;
            if (_syncRunning)
            {
                MessageBox.Show(owner, "동기화가 끝난 뒤 다시 시도해 주세요.", "StickyEdge");
                return;
            }
            await ChangeDefaultFolder(owner, null);
            if (_queuedSync is { } queued)
                await SyncNotes(queued.Owner, queued.Request);
        }

        private static async Task<bool> ChangeDefaultFolder(Window owner, string? destination)
        {
            var state = _state!;
            string? source = state.SyncFolder;
            if (NoteSyncRouting.SameFolder(source, destination)) return true;
            if (!NoteSyncRouting.CanChangeDefaultFolder(state, destination) ||
                EnablingLive.Any(note => note.SyncFolder == null))
            {
                ShowSyncMessage(owner, LiveMoveMessage);
                return false;
            }
            if (source != null)
            {
                var inherited = state.Notes.Where(note => !note.Personal && note.SyncFolder == null).ToArray();
                var ids = inherited.Select(note => note.Id).ToArray();
                _movingNotes.UnionWith(inherited);
                _syncRunning = true;
                try
                {
                    if (await Task.Run(() => ids.Any(id => LiveNoteStore.HasSeed(source, id))))
                    {
                        ShowSyncMessage(owner, LiveMoveMessage);
                        return false;
                    }
                }
                catch (Exception error) when (LiveFileError(error))
                {
                    ShowSyncMessage(owner, "공유 폴더를 확인할 수 없습니다. 기존 폴더를 유지합니다.");
                    return false;
                }
                finally
                {
                    _syncRunning = false;
                    _movingNotes.ExceptWith(inherited);
                }
            }
            if (EdgeWindow.AppExiting) return false;
            if (!NoteSyncRouting.CanChangeDefaultFolder(state, destination))
            {
                ShowSyncMessage(owner, LiveMoveMessage);
                return false;
            }
            NoteSyncRouting.SetDefaultFolder(state, destination);
            SaveSoon();
            _notesWindow?.Refresh();
            PumpLive();
            return true;
        }

        internal static async void SaveNoteShortcut(Window owner)
        {
            SaveNow();
            foreach (string folder in ActiveLiveFolders())
                _ = LiveRoute(folder).Request(flush: true);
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
            var batches = NoteSyncRouting.Partition(state).Select(batch => new FolderSyncBatch(batch.Folder,
                batch.Revisions.Where(revision => !SnapshotFenced(state, revision.Id)).ToArray())).ToArray();
            var liveFolders = reportTo == null ? Array.Empty<string>() : ActiveLiveFolders();
            var live = liveFolders.Select(folder => LiveRoute(folder).Request(discover: true, flush: true)).ToArray();
            if (batches.Length == 0 && live.Length == 0) return;
            var results = await Task.WhenAll(batches.Select(batch => Task.Run(() => NoteSyncRouting.ExchangeAll([batch]).Single())));
            var liveResults = await Task.WhenAll(live);
            if (EdgeWindow.AppExiting) return;

            bool refresh = false;
            bool unresolvedConflict = false;
            var conflicts = new List<(string Folder, NoteRevision Local, NoteRevision Remote)>();
            foreach (var result in results)
            {
                foreach (var exchange in result.Exchanges)
                {
                    if (SnapshotFenced(state, exchange.Remote.Id)) continue;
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
                    else if (received) unresolvedConflict = true;
                    refresh |= received && changed;
                }
            }

            if (refresh) _notesWindow?.Refresh();
            foreach (var conflict in conflicts)
            {
                unresolvedConflict |= !await ResolveConflict(state, conflict.Folder, conflict.Local, conflict.Remote);
                if (EdgeWindow.AppExiting) return;
            }
            int failed = results.Where(result => result.Error != null).Select(result => NoteSyncRouting.Canonical(result.Folder))
                .Concat(liveFolders.Where((_, index) => !liveResults[index])).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (reportTo != null && failed > 0)
                ShowSyncMessage(reportTo, $"{failed}개 공유 폴더를 읽거나 쓰지 못했습니다.");
            else if (request.SuccessMessage(failed, unresolvedConflict) is string message)
                ShowSyncMessage(reportTo, message);
        }

        private static async Task<bool> ResolveConflict(AppState state, string folder, NoteRevision local, NoteRevision remote)
        {
            if (SnapshotFenced(state, remote.Id)) return true;
            try
            {
                if (await Task.Run(() => LiveNoteStore.HasSeed(folder, remote.Id))) return true;
            }
            catch (Exception error) when (LiveFileError(error)) { return false; }
            if (EdgeWindow.AppExiting) return false;
            if (SnapshotFenced(state, remote.Id)) return true;
            if (FindNoteWindow(remote.Id)?.IsToolOpen == true || !NoteSyncRouting.MatchesLocal(state, folder, local)) return false;
            var key = (folder, remote.Id);
            var dialog = new SyncConflictDialog(local, remote);
            _activeConflict = (remote.Id, dialog);
            try { dialog.ShowDialog(); }
            finally { _activeConflict = null; }
            if (EdgeWindow.AppExiting) return false;
            if (SnapshotFenced(state, remote.Id)) return true;
            _deferredConflicts[key] = remote.Version;
            if (dialog.KeepMine is not bool keepMine || !NoteSyncRouting.MatchesLocal(state, folder, local)) return false;
            try
            {
                var choice = await Task.Run(() => NoteFolderSync.Resolve(folder, local, remote, keepMine, DateTimeOffset.UtcNow));
                if (EdgeWindow.AppExiting || choice == null) return false;
                if (SnapshotFenced(state, remote.Id)) return true;
                if (!keepMine && FindNoteWindow(remote.Id)?.IsToolOpen == true)
                {
                    _deferredConflicts.Remove(key);
                    return false;
                }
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
            if (_state == null || SnapshotFenced(_state, change.Id) ||
                !NoteSyncRouting.CanApplyIncoming(_state, folder, change, expected)) return false;
            var display = FindNoteWindow(change.Id);
            if (display?.IsToolOpen == true) return false;
            display?.ForceClose();
            if (!NoteSyncRouting.ApplyIncoming(_state, folder, change, expected)) return false;
            var target = _state.Notes.FirstOrDefault(note => string.Equals(note.Id, change.Id, StringComparison.OrdinalIgnoreCase));
            if (display != null && target != null && !target.Closed) Open(target);
            return true;
        }

        private static NoteWindow? FindNoteWindow(string id) => Current.Windows.OfType<NoteWindow>()
            .FirstOrDefault(window => string.Equals(window.Entry.Id, id, StringComparison.OrdinalIgnoreCase));

        private static bool SnapshotFenced(AppState state, string id) => NoteSyncRouting.IsLiveFenced(state, id) ||
            EnablingLive.Any(note => string.Equals(note.Id, id, StringComparison.OrdinalIgnoreCase));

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
            var blocked = selected.Where(note => SnapshotFenced(_state, note.Id) &&
                !NoteSyncRouting.SameFolder(NoteSyncRouting.EffectiveFolder(note, _state.SyncFolder), destination)).ToArray();
            var moves = selected.Except(blocked).Select(note => new
            {
                Note = note,
                Source = NoteSyncRouting.EffectiveFolder(note, _state.SyncFolder),
                Revision = NoteFolderSync.Snapshot(note)
            }).ToArray();
            NoteMoveResult[] results;
            _movingNotes.UnionWith(moves.Select(move => move.Note));
            try
            {
                results = await Task.Run(() => moves.Select(move =>
                    NoteFolderSync.Move(move.Source, destination, move.Revision)).ToArray());
            }
            finally { _movingNotes.ExceptWith(moves.Select(move => move.Note)); }
            int moved = 0, failed = 0, leftovers = 0, live = blocked.Length;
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
                    case NoteMoveResult.LiveNote:
                        live++;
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
            if (live > 0) ShowSyncMessage(owner, $"{live}개 메모: {LiveMoveMessage}");
        }

        private static void SetNoteFolder(NoteData note, string? source, string? destination, string? folderOverride)
        {
            if (!NoteSyncRouting.SameFolder(source, destination)) note.SyncedVersion = null;
            note.SyncFolder = folderOverride;
            note.Personal = false;
        }
    }
}
