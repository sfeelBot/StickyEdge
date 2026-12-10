using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace StickyEdge
{
    public partial class App
    {
        private const string LiveLoading = "글자단위 공유 메모를 불러오는 중입니다.";
        private const string LiveUnavailable = "글자단위 공유 메모를 불러오지 못했습니다. 다시 시도합니다.";
        private const string LiveJournalError = "글자단위 편집 기록을 이 PC에 쓰지 못했습니다. 다시 시도합니다.";
        private const string LiveMoveMessage = "폴더를 변경하려면 먼저 공유+글자단위를 끄세요.";
        private static readonly Dictionary<string, LiveFolder> LiveFolders = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<NoteData, LiveNoteView> RenderedLive = new();
        private static readonly Dictionary<NoteData, string> LiveNotices = new();
        private static readonly HashSet<NoteData> EnablingLive = new();
        private static readonly HashSet<NoteData> DeferredLive = new();
        private DispatcherTimer? _liveTimer;

        private void StartLiveSync()
        {
            _liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _liveTimer.Tick += (_, _) => PumpLive();
            _liveTimer.Start();
            PumpLive();
        }

        private static LiveFolder LiveRoute(string folder)
        {
            string key = NoteSyncRouting.Canonical(folder);
            if (!LiveFolders.TryGetValue(key, out var route)) LiveFolders[key] = route = new(key);
            return route;
        }

        private static string[] ActiveLiveFolders() => _state!.Notes
            .Select(note => NoteSyncRouting.EffectiveFolder(note, _state.SyncFolder))
            .Concat(_state.LiveOutboxFolders.Values)
            .Append(_state.SyncFolder).OfType<string>().Select(NoteSyncRouting.Canonical)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        private static void PumpLive()
        {
            if (EdgeWindow.AppExiting) return;
            var active = ActiveLiveFolders();
            foreach (string folder in active) _ = LiveRoute(folder).Request();
            foreach (string folder in LiveFolders.Keys.Except(active, StringComparer.OrdinalIgnoreCase).ToArray())
            {
                LiveFolders[folder].Stop();
                LiveFolders.Remove(folder);
            }
        }

        private void StopLiveSync()
        {
            _liveTimer?.Stop();
            var routes = LiveFolders.Values.ToArray();
            var saved = Task.WhenAll(routes.Select(route => route.SaveAllLocal())).GetAwaiter().GetResult();
            if (saved.Any(result => !result))
            {
                foreach (var note in RenderedLive.Keys)
                    if (routes.Where((_, index) => !saved[index]).Any(route =>
                        NoteSyncRouting.SameFolder(route.Folder, NoteSyncRouting.EffectiveFolder(note, SyncFolder))))
                        note.LiveJournalFailed = true;
                ShowSyncMessage(null, LiveJournalError);
            }
            foreach (var route in routes) route.Stop();
        }

        internal static void OpenLive(NoteWindow window)
        {
            UpdateLiveNotice(window.Entry, window);
            if (NoteSyncRouting.EffectiveFolder(window.Entry, SyncFolder) is string folder)
                _ = LiveRoute(folder).Request(probe: window.Entry.Id);
        }

        private static NoteWindow? LiveWindow(NoteData note) =>
            Current.Windows.OfType<NoteWindow>().FirstOrDefault(window => window.Entry == note);

        private static void UpdateLiveNotice(NoteData note, NoteWindow? window = null)
        {
            (window ?? LiveWindow(note))?.SetLiveNotice(LiveNotice(note), IsLoadingLive(note));
        }

        private static bool IsLoadingLive(NoteData note) => EnablingLive.Contains(note) ||
            !RenderedLive.ContainsKey(note) && (note.LiveSync || HasLiveReservation(note) && !LiveNotices.ContainsKey(note));

        internal static string? LiveNotice(NoteData note) =>
            LiveNotices.GetValueOrDefault(note) ?? (IsLoadingLive(note) ? LiveLoading : null);

        private static void SaveLiveEdit(NoteData note)
        {
            if (!RenderedLive.TryGetValue(note, out var basis) ||
                NoteSyncRouting.EffectiveFolder(note, SyncFolder) is not string folder) return;
            var route = LiveRoute(folder);
            var next = route.Store?.StageEdit(note.Id, NoteFolderSync.Snapshot(note).Content!, basis);
            if (next == null) return; // A peer deletion is waiting for the editor to finish composing.
            RenderedLive[note] = next;
            route.Edited(note.Id);
        }

        private static bool CloseLive(NoteData note)
        {
            if (!note.LiveSync || NoteSyncRouting.EffectiveFolder(note, SyncFolder) is not string folder) return true;
            var route = LiveRoute(folder);
            bool saved = route.SaveLocal(note.Id).GetAwaiter().GetResult();
            if (!saved) SetLiveError(note, LiveJournalError);
            route.FlushSoon(note.Id);
            return saved;
        }

        private static void SetLiveError(NoteData note, string notice)
        {
            bool changed = LiveNotices.GetValueOrDefault(note) != notice;
            LiveNotices[note] = notice;
            if (notice == LiveJournalError)
            {
                note.LiveJournalFailed = true;
                SaveSoon();
            }
            UpdateLiveNotice(note);
            if (changed) _notesWindow?.Refresh();
        }

        internal static bool HasLiveReservation(NoteData note) => _state?.ReservedLiveNotes.Contains(note.Id) == true;

        internal static async Task ToggleLive(NoteData note, Window owner, bool leaveUnloaded = false)
        {
            if (_state == null || !_state.Notes.Contains(note) || EnablingLive.Contains(note) ||
                _movingNotes.Contains(note) || LiveWindow(note)?.IsComposing == true ||
                NoteSyncRouting.EffectiveFolder(note, SyncFolder) is not string folder) return;
            if (note.LiveSync || leaveUnloaded && HasLiveReservation(note))
            {
                bool saved = CloseLive(note);
                LeaveLive(note);
                if (!saved) ShowSyncMessage(owner, LiveJournalError);
                return;
            }
            EnablingLive.Add(note);
            CloseSnapshotConflict(note.Id);
            UpdateLiveNotice(note);
            var route = LiveRoute(folder);
            await route.Request(probe: note.Id, enable: NoteFolderSync.Snapshot(note).Content);
            if (EnablingLive.Remove(note) && _state.Notes.Contains(note))
            {
                SetLiveError(note, LiveUnavailable);
                if (LiveWindow(note) == null) ShowSyncMessage(owner, LiveUnavailable);
            }
        }

        private static void LeaveLive(NoteData note)
        {
            var state = _state!;
            if (note.LiveSync && NoteSyncRouting.EffectiveFolder(note, SyncFolder) is string folder)
                state.LiveOutboxFolders[note.Id] = folder; // Keep delivering already journaled edits after leaving.
            var window = LiveWindow(note);
            var copy = NoteSyncRouting.MakePersonalCopy(state, note);
            RenderedLive.Remove(note);
            DeferredLive.Remove(note);
            LiveNotices.Remove(note);
            window?.UsePersonalCopy(copy);
            _notesWindow?.Refresh();
            SaveNow();
        }

        private static bool TryDeleteLive(NoteData note, Window owner)
        {
            if (!_state!.Notes.Contains(note) || !note.LiveSync || LiveWindow(note)?.IsComposing == true ||
                NoteSyncRouting.EffectiveFolder(note, SyncFolder) is not string folder ||
                !RenderedLive.ContainsKey(note))
            {
                ShowSyncMessage(owner, LiveUnavailable);
                return false;
            }
            var route = LiveRoute(folder);
            if (route.Store?.StageDelete(note.Id) != true && route.Store?.LoadedView(note.Id)?.Deleted != true) return false;
            // Retain the route across restart so an offline delete can still be delivered.
            _state.LiveOutboxFolders[note.Id] = folder;
            bool durable = route.SaveLocal(note.Id).GetAwaiter().GetResult();
            route.FlushSoon(note.Id);
            if (!durable)
            {
                SetLiveError(note, LiveJournalError);
                ShowSyncMessage(owner, LiveJournalError);
                return false;
            }
            RemoveLive(note);
            return true;
        }

        private static void RemoveLive(NoteData note)
        {
            _state!.LeftLiveNotes.Add(note.Id);
            _state.ReservedLiveNotes.Remove(note.Id);
            _state.Notes.Remove(note);
            RenderedLive.Remove(note);
            DeferredLive.Remove(note);
            LiveNotices.Remove(note);
            LiveWindow(note)?.ForceClose();
            _notesWindow?.Refresh();
            SaveNow();
        }

        internal static void FinishLiveComposition(NoteData note)
        {
            if (DeferredLive.Remove(note) && NoteSyncRouting.EffectiveFolder(note, SyncFolder) is string folder &&
                LiveFolders.TryGetValue(NoteSyncRouting.Canonical(folder), out var route) &&
                route.Store?.LoadedView(note.Id) is LiveNoteView view)
                ReceiveLive(route, note.Id, view, true, false);
        }

        private static void ReceiveLive(LiveFolder route, string id, LiveNoteView? view, bool reserved, bool failed)
        {
            var state = _state!;
            var note = state.Notes.FirstOrDefault(candidate => string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));
            if (note != null && (!NoteSyncRouting.SameFolder(route.Folder, NoteSyncRouting.EffectiveFolder(note, SyncFolder)) ||
                _movingNotes.Contains(note))) return;
            if (note == null && (state.LeftLiveNotes.Contains(id) ||
                !ActiveLiveFolders().Contains(route.Folder, StringComparer.OrdinalIgnoreCase))) return;
            if (reserved && state.ReservedLiveNotes.Add(id))
            {
                CloseSnapshotConflict(id);
                SaveSoon();
            }
            if (note != null && view == null)
            {
                if (!RenderedLive.ContainsKey(note) && (reserved || failed && (note.LiveSync || EnablingLive.Contains(note))))
                    SetLiveError(note, LiveUnavailable);
                return;
            }
            if (view == null) return;
            if (note != null)
            {
                if (LiveWindow(note)?.IsComposing == true)
                {
                    DeferredLive.Add(note);
                    return;
                }
                bool divergent = NoteSyncRouting.ShouldPreserveLiveDraft(note, view.Seed);
                bool unsaved = note.LiveJournalFailed && !RenderedLive.ContainsKey(note) &&
                    LiveNoteDocument.DiffersFromSeed(note, view.Content);
                if (divergent || unsaved)
                {
                    LeaveLive(note);
                    ShowSyncMessage(_notesWindow, "기존 내용과 달라 이 PC에 개인 메모 복사본을 만들었습니다.");
                    return;
                }
                if (view.Deleted)
                {
                    // A locally staged delete must survive a journal write failure before hiding the draft.
                    if (note.LiveJournalFailed && route.Store?.HasPending(id) == true) return;
                    RemoveLive(note);
                    return;
                }
            }
            else
            {
                if (view.Deleted) { state.LeftLiveNotes.Add(id); SaveSoon(); return; }
                note = new NoteData
                {
                    Id = id, Closed = true,
                    SyncFolder = NoteSyncRouting.SameFolder(route.Folder, SyncFolder) ? null : route.Folder
                };
                state.Notes.Add(note);
            }

            bool activating = !note.LiveSync;
            EnablingLive.Remove(note);
            if (LiveNotices.GetValueOrDefault(note) == LiveLoading || LiveNotices.GetValueOrDefault(note) == LiveUnavailable)
                LiveNotices.Remove(note);
            var previous = RenderedLive.GetValueOrDefault(note);
            var window = LiveWindow(note);
            note.LiveSync = true;
            if (note.LiveJournalFailed && previous == null)
            {
                note.LiveJournalFailed = false;
                SaveSoon();
            }
            RenderedLive[note] = view;
            bool changed = !NoteFolderSync.SameContent(note, view.Content);
            if (changed && window != null) window.RenderLive(previous, view);
            else if (changed) NoteFolderSync.Apply(note, view.Content);
            UpdateLiveNotice(note, window);
            if (changed || activating) { SaveSoon(); _notesWindow?.Refresh(); }
        }

        private static void CloseSnapshotConflict(string id)
        {
            if (_activeConflict is { } conflict && string.Equals(conflict.Id, id, StringComparison.OrdinalIgnoreCase))
                conflict.Dialog.Close();
        }

        private sealed class LiveFolder(string folder)
        {
            private sealed record Work(string Id, NoteData? Enable, bool Known, bool Flush, bool Discovered = false);
            private sealed record Result(string Id, LiveNoteView? View, bool Reserved, bool Failed, bool Drained);
            private readonly Dictionary<string, NoteData?> _probes = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, (long First, long Due)> _edits = new(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> _localDirty = new(StringComparer.OrdinalIgnoreCase);
            private Task<bool>? _pass;
            private Task<bool>? _local;
            private bool _discover, _flush;
            private long _nextDiscovery, _nextOpen, _nextLocal;
            private int _hint, _stopped;
            private FileSystemWatcher? _watcher;
            private LiveNoteStore? _store;
            private string? _warning;
            public string Folder { get; } = folder;
            public LiveNoteStore? Store => Volatile.Read(ref _store);

            public void Edited(string id)
            {
                long now = Environment.TickCount64;
                long first = _edits.TryGetValue(id, out var existing) ? existing.First : now;
                _edits[id] = (first, Math.Min(first + 500, now + 250));
                _localDirty.Add(id);
                StartLocal(now);
            }

            public void FlushSoon(string id)
            {
                _edits[id] = (0, 0);
                _ = Request();
            }

            public Task<bool> SaveLocal(string id) => Task.Run(() => WriteLocal(Store, [id]));

            public Task<bool> SaveAllLocal() => Task.Run(() => WriteLocal(Store, Store?.SessionIds ?? []));

            private void StartLocal(long now)
            {
                if (_local != null || _localDirty.Count == 0 || now < _nextLocal) return;
                var ids = _localDirty.ToArray();
                _localDirty.Clear();
                _local = SaveLocalBatch(ids);
            }

            private async Task<bool> SaveLocalBatch(string[] ids)
            {
                await Dispatcher.Yield();
                bool saved = await Task.Run(() => WriteLocal(Store, ids));
                _local = null;
                if (EdgeWindow.AppExiting) return saved;
                foreach (string id in ids)
                {
                    var note = _state!.Notes.FirstOrDefault(note => note.Id == id);
                    if (!saved) _localDirty.Add(id);
                    if (note == null) continue;
                    if (!saved) SetLiveError(note, LiveJournalError);
                    else if (LiveNotices.GetValueOrDefault(note) == LiveJournalError)
                    {
                        LiveNotices.Remove(note);
                        note.LiveJournalFailed = false;
                        SaveSoon();
                        UpdateLiveNotice(note);
                        _notesWindow?.Refresh();
                    }
                }
                if (!saved) _nextLocal = Environment.TickCount64 + 1000;
                StartLocal(Environment.TickCount64);
                return saved;
            }

            private static bool WriteLocal(LiveNoteStore? store, IEnumerable<string> ids)
            {
                bool saved = true;
                foreach (string id in ids)
                {
                    try { store?.PersistPending(id); }
                    catch (Exception error) when (LiveFileError(error)) { saved = false; }
                }
                return saved;
            }

            public Task<bool> Request(bool discover = false, bool flush = false, string? probe = null, NoteData? enable = null)
            {
                _discover |= discover;
                _flush |= flush;
                if (probe != null && (enable != null || !_probes.ContainsKey(probe))) _probes[probe] = enable;
                long now = Environment.TickCount64;
                StartLocal(now);
                if (_pass != null) return _pass;
                if (!_discover && !_flush && _probes.Count == 0 && now < _nextDiscovery && now < _nextOpen &&
                    Volatile.Read(ref _hint) == 0 &&
                    !_edits.Values.Any(edit => edit.Due <= now)) return Task.FromResult(true);
                return _pass = Run();
            }

            private async Task<bool> Run()
            {
                await Dispatcher.Yield();
                bool ok = true;
                try
                {
                    while (!EdgeWindow.AppExiting && Volatile.Read(ref _stopped) == 0)
                    {
                        long now = Environment.TickCount64;
                        bool discover = _discover || now >= _nextDiscovery;
                        bool force = _flush;
                        bool pollOpen = now >= _nextOpen;
                        _discover = _flush = false;
                        if (discover) _nextDiscovery = now + 15_000;
                        if (pollOpen) _nextOpen = now + 1000;
                        bool hint = Interlocked.Exchange(ref _hint, 0) != 0;
                        var state = _state!;
                        var notes = state.Notes.Where(note => NoteSyncRouting.SameFolder(Folder,
                            NoteSyncRouting.EffectiveFolder(note, state.SyncFolder))).ToArray();
                        bool IsKnown(NoteData note) => note.LiveSync || state.ReservedLiveNotes.Contains(note.Id);
                        var work = new Dictionary<string, Work>(StringComparer.OrdinalIgnoreCase);
                        foreach (var note in notes)
                            if (IsKnown(note) && (discover || force || !note.Closed && (pollOpen || hint)))
                                work[note.Id] = new(note.Id, null, true, force || !_edits.ContainsKey(note.Id));
                        foreach (var probe in _probes)
                            work[probe.Key] = new(probe.Key, probe.Value, notes.Any(note => note.Id == probe.Key && IsKnown(note)), force);
                        _probes.Clear();
                        foreach (string id in _edits.Where(pair => force || pair.Value.Due <= now).Select(pair => pair.Key).ToArray())
                        {
                            work[id] = work.TryGetValue(id, out var existing) ? existing with { Flush = true } : new(id, null, true, true);
                            _edits.Remove(id);
                        }
                        foreach (var drain in state.LiveOutboxFolders)
                            if (NoteSyncRouting.SameFolder(Folder, drain.Value) && (discover || force))
                                work.TryAdd(drain.Key, new(drain.Key, null, true, true));
                        if (work.Count == 0 && !discover) break;
                        var suppressed = state.LeftLiveNotes.Where(id => !state.LiveOutboxFolders.ContainsKey(id)).ToArray();
                        var result = await Task.Run(() => SharePass(work.Values.ToArray(), discover, suppressed));
                        ok &= result.Ok;
                        if (EdgeWindow.AppExiting || Volatile.Read(ref _stopped) != 0) break;
                        if (Interlocked.Exchange(ref _warning, null) is string warning)
                            _tray?.ShowBalloonTip(5000, "StickyEdge", warning, System.Windows.Forms.ToolTipIcon.Warning);
                        foreach (var item in result.Notes)
                        {
                            bool current = item.View != null && Store?.IncludesLatestEdit(item.Id, item.View) == true;
                            if (current && item.Drained && Store?.HasPending(item.Id) == false &&
                                state.LiveOutboxFolders.TryGetValue(item.Id, out var pendingFolder) &&
                                NoteSyncRouting.SameFolder(Folder, pendingFolder))
                            {
                                state.LiveOutboxFolders.Remove(item.Id);
                                SaveSoon();
                            }
                            if (item.View == null || current)
                                ReceiveLive(this, item.Id, item.View, item.Reserved, item.Failed);
                        }
                        if (!_discover && !_flush && _probes.Count == 0) break;
                    }
                    return ok;
                }
                finally { _pass = null; }
            }

            private (bool Ok, List<Result> Notes) SharePass(Work[] requests, bool discover, string[] suppressed)
            {
                var results = new List<Result>();
                var work = requests.ToDictionary(item => item.Id, StringComparer.OrdinalIgnoreCase);
                bool ok = true;
                try
                {
                    if (Store == null)
                        Volatile.Write(ref _store, new LiveNoteStore(Folder, diagnostic: message =>
                        {
                            System.Diagnostics.Trace.TraceWarning(message);
                            if (message.StartsWith("Live note log has reached", StringComparison.Ordinal))
                                Interlocked.Exchange(ref _warning, "글자단위 공유 기록이 10 MiB에 도달했습니다.");
                        }));
                    var store = Store!;
                    TryWatch();
                    if (discover)
                        foreach (string id in store.Discover())
                            if (!suppressed.Contains(id, StringComparer.OrdinalIgnoreCase))
                                work[id] = work.TryGetValue(id, out var existing)
                                    ? existing with { Discovered = true } : new(id, null, false, true, Discovered: true);
                    foreach (var item in work.Values)
                    {
                        bool reserved = item.Known;
                        try
                        {
                            if (item.Enable != null) store.Enable(item.Id, item.Enable);
                            reserved |= LiveNoteStore.HasSeed(Folder, item.Id);
                            if (!reserved) continue;
                            var view = store.Load(item.Id);
                            bool flushed = false;
                            if (view != null && item.Flush)
                            {
                                try
                                {
                                    store.Flush(item.Id);
                                    view = store.LoadedView(item.Id);
                                    flushed = true;
                                }
                                catch (Exception error) when (LiveFileError(error)) { ok = false; }
                            }
                            ok &= view != null;
                            results.Add(new(item.Id, view, true, view == null, flushed && !store.HasPending(item.Id)));
                        }
                        catch (Exception error) when (LiveFileError(error))
                        {
                            ok = false;
                            results.Add(new(item.Id, null, reserved || item.Discovered, true, false));
                        }
                    }
                }
                catch (Exception error) when (LiveFileError(error))
                {
                    ok = false;
                    results.AddRange(work.Values.Select(item => new Result(item.Id, null, item.Known, true, false)));
                }
                return (ok, results);
            }

            private void TryWatch()
            {
                if (Volatile.Read(ref _watcher) != null || Volatile.Read(ref _stopped) != 0) return;
                FileSystemWatcher? watcher = null;
                try
                {
                    watcher = new FileSystemWatcher(Path.Combine(Folder, "live")) { IncludeSubdirectories = true };
                    watcher.Changed += (_, _) => Interlocked.Exchange(ref _hint, 1);
                    watcher.Created += (_, _) => Interlocked.Exchange(ref _hint, 1);
                    watcher.Renamed += (_, _) => Interlocked.Exchange(ref _hint, 1);
                    watcher.EnableRaisingEvents = true;
                    Volatile.Write(ref _watcher, watcher);
                    if (Volatile.Read(ref _stopped) != 0) Interlocked.Exchange(ref _watcher, null)?.Dispose();
                }
                catch (Exception error) when (LiveFileError(error) || error is System.ComponentModel.Win32Exception)
                {
                    watcher?.Dispose(); // Polling also works without notifications.
                }
            }

            public void Stop()
            {
                Interlocked.Exchange(ref _stopped, 1);
                _ = Task.Run(() => Interlocked.Exchange(ref _watcher, null)?.Dispose());
            }
        }

        private static bool LiveFileError(Exception error) =>
            error is IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException;
    }
}
