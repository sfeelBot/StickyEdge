using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;

namespace StickyEdge
{
    public partial class App
    {
        private const string UpgradeArgument = "--stickyedge-upgrade";
        private static readonly Version FirstSignallableRelease = new(0, 6, 0);
        private static EventWaitHandle? _upgradeExitEvent;
        private static RegisteredWaitHandle? _upgradeExitWait;

        internal static string? StartupExecutablePath => _runningRelease == null ? null : Environment.ProcessPath;

        private bool PrepareStartup(EventWaitHandle? handoff, out bool firstRun)
        {
            firstRun = false;
            string? source = StartupExecutablePath;
            var current = _runningRelease;
            bool published = current != null && source != null;
            using var startupGate = published && handoff == null ? new Mutex(false, @"Local\StickyEdge.ReleaseStartup") : null;
            if (startupGate != null && !TakeMutex(startupGate, 0)) return AlreadyRunning();
            try
            {
                _instanceMutex = new Mutex(false, @"Local\StickyEdge.SingleInstance");
                _ownsInstanceMutex = TakeMutex(_instanceMutex, handoff != null ? 10000 : 0);
                if (!_ownsInstanceMutex)
                    return published && handoff == null
                        ? UpgradeRunningInstance(source!, current!) : AlreadyRunning();

                firstRun = !File.Exists(Store.DefaultPath);
                try { _state = _store.Load(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    MessageBox.Show($"state.json 파일을 읽을 수 없어 종료합니다.\n{ex.Message}", "StickyEdge",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                if (!published) return true;
                if (handoff == null && _state.LastReleaseExePath is { } target && ReleaseUpgrade.IsSafeTarget(target) &&
                    ReleaseUpgrade.ReadVersion(target) is { } older &&
                    ReleaseUpgrade.ShouldOffer(source!, current, target, older, _state.DeclinedReleaseUpgrades))
                {
                    if (ConfirmUpgrade(target, current!, older))
                    {
                        ReplaceAndRestart(source!, target, older);
                        return false;
                    }
                    _state.DeclinedReleaseUpgrades.Add(ReleaseUpgrade.PairKey(source!, current!, target, older));
                }

                bool pathChanged = _state.LastReleaseExePath != source;
                _state.LastReleaseExePath = source;
                if (pathChanged) SaveNow();
                StartupRegistration.RefreshExisting(source!);
                return true;
            }
            finally { startupGate?.ReleaseMutex(); }
        }

        private bool UpgradeRunningInstance(string source, Version current)
        {
            using var process = FindRunningRelease(out string? target, out Version? older);
            if (process == null || target == null || older == null || !ReleaseUpgrade.IsSafeTarget(target) ||
                !ReleaseUpgrade.ShouldOffer(source, current, target, older, []))
                return AlreadyRunning();
            if (!ConfirmUpgrade(target, current, older) || !WaitForPreviousRelease(process, older))
                return false;

            _ownsInstanceMutex = TakeMutex(_instanceMutex!, 0);
            if (!_ownsInstanceMutex) return AlreadyRunning();
            ReplaceAndRestart(source, target, older);
            return false;
        }

        private static Process? FindRunningRelease(out string? target, out Version? version)
        {
            target = null;
            version = null;
            using var current = Process.GetCurrentProcess();
            Process? result = null;
            bool ambiguous = false;
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    if (process.Id == current.Id || process.SessionId != current.SessionId ||
                        process.MainModule?.FileName is not { } path ||
                        !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                        ReleaseUpgrade.ReadVersion(path) is not { } candidate)
                        continue;
                    if (result != null)
                    {
                        ambiguous = true;
                        continue;
                    }
                    result = process;
                    target = path;
                    version = candidate;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }
                finally { if (process != result) process.Dispose(); }
            }
            if (!ambiguous) return result;
            result?.Dispose();
            return null;
        }

        private static bool TakeMutex(Mutex mutex, int milliseconds)
        {
            try { return mutex.WaitOne(milliseconds); }
            catch (AbandonedMutexException) { return true; }
        }

        private static bool ConfirmUpgrade(string target, Version current, Version older) =>
            MessageBox.Show($"StickyEdge v{older}을(를) v{current}(으)로 교체할까요?\n\n기존 실행 파일: {target}",
                "StickyEdge", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

        private static bool AlreadyRunning()
        {
            MessageBox.Show("이미 실행 중입니다. 트레이 아이콘(^)을 확인하세요.", "StickyEdge",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        private static string ExitEventName(int pid) => $@"Local\StickyEdge.UpgradeExit.{pid}";
        private static string HandoffEventName(Guid id) => $@"Local\StickyEdge.UpgradeReady.{id:N}";

        private static EventWaitHandle? OpenUpgradeHandoff(string[] args, Version current, out Version? previous)
        {
            previous = null;
            if (args is [UpgradeArgument, var token, var oldVersion] && Guid.TryParseExact(token, "N", out var id) &&
                ReleaseUpdates.RunningVersion(true, oldVersion) is { } older && older < current &&
                EventWaitHandle.TryOpenExisting(HandoffEventName(id), out var ready))
            {
                previous = older;
                return ready;
            }
            return null;
        }

        private static void CleanupAfterUpgrade(string source, Version current, Version previous)
        {
            if (ReleaseUpgrade.ReadVersion(source + ".old") != previous) return;
            try { ReleaseUpgrade.RemoveReplacedFiles(source, current); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show($"이전 파일을 정리하지 못했습니다.\n{ex.Message}", "StickyEdge",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ListenForUpgradeExit()
        {
            _upgradeExitEvent = new EventWaitHandle(false, EventResetMode.ManualReset, ExitEventName(Environment.ProcessId));
            _upgradeExitWait = ThreadPool.RegisterWaitForSingleObject(_upgradeExitEvent, (_, _) =>
                Dispatcher.BeginInvoke(new Action(() => { EdgeWindow.AppExiting = true; Shutdown(); })),
                null, Timeout.Infinite, executeOnlyOnce: true);
        }

        private static bool WaitForPreviousRelease(Process process, Version version)
        {
            try
            {
                if (process.HasExited) return true;
                if (version >= FirstSignallableRelease &&
                    EventWaitHandle.TryOpenExisting(ExitEventName(process.Id), out var exitEvent))
                {
                    using (exitEvent) exitEvent.Set();
                    if (process.WaitForExit(5000)) return true;
                }

                while (!process.HasExited)
                {
                    if (System.Windows.Forms.MessageBox.Show(
                        "트레이의 StickyEdge 메뉴에서 ‘종료’를 선택한 뒤 ‘다시 시도’를 눌러 주세요.",
                        "StickyEdge", System.Windows.Forms.MessageBoxButtons.RetryCancel,
                        System.Windows.Forms.MessageBoxIcon.Information) != System.Windows.Forms.DialogResult.Retry)
                        return false;
                    if (process.WaitForExit(1000)) return true;
                }
                return true;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
            {
                MessageBox.Show($"기존 StickyEdge가 종료되었는지 확인할 수 없습니다.\n{ex.Message}", "StickyEdge",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private static void ReplaceAndRestart(string source, string target, Version older)
        {
            try
            {
                if (ReleaseUpgrade.ReadVersion(target) != older)
                    throw new IOException("확인한 이전 실행 파일이 변경되었습니다.");
                var token = Guid.NewGuid();
                using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, HandoffEventName(token));
                var info = new ProcessStartInfo(target)
                {
                    WorkingDirectory = Path.GetDirectoryName(target)!,
                    UseShellExecute = false
                };
                info.ArgumentList.Add(UpgradeArgument);
                info.ArgumentList.Add(token.ToString("N"));
                info.ArgumentList.Add(older.ToString());
                ReleaseUpgrade.Swap(source, target, _ =>
                {
                    using var replacement = Process.Start(info) ?? throw new IOException("새 StickyEdge를 시작하지 못했습니다.");
                    // The child takes the instance mutex and finishes startup before acknowledging the swap.
                    _state = null;
                    _instanceMutex!.ReleaseMutex();
                    _ownsInstanceMutex = false;
                    WaitForUpgradeReady(ready, () => replacement.WaitForExit(0), TimeSpan.FromSeconds(30));
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
            {
                MessageBox.Show($"StickyEdge를 교체하지 못했습니다. 기존 앱을 종료한 뒤 새 실행 파일을 아래 경로에 직접 복사할 수 있습니다.\n\n{target}\n\n{ex.Message}",
                    "StickyEdge", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static void WaitForUpgradeReady(EventWaitHandle ready, Func<bool> hasExited, TimeSpan timeout)
        {
            var elapsed = Stopwatch.StartNew();
            while (!ready.WaitOne(0))
            {
                if (hasExited() && !ready.WaitOne(0))
                    throw new IOException("새 StickyEdge가 시작을 마치기 전에 종료되었습니다.");
                // A running child owns the installed executable. Keep its backup for late cleanup.
                var remaining = timeout - elapsed.Elapsed;
                if (remaining <= TimeSpan.Zero || ready.WaitOne(remaining < TimeSpan.FromMilliseconds(100)
                    ? remaining : TimeSpan.FromMilliseconds(100))) return;
            }
        }
    }
}
