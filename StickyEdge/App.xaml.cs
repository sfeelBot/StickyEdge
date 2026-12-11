using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace StickyEdge
{
    public partial class App : Application
    {
        private const double SlotStep = 120;
        private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan SaveRetryDelay = TimeSpan.FromSeconds(2);

        private static Mutex? _instanceMutex;
        private static bool _ownsInstanceMutex;
        private static readonly Store _store = new(Store.DefaultPath);
        private static AppState? _state; // null until loaded: never save what we could not read
        private static DispatcherTimer? _saveTimer;
        private static int _saveFailures;
        private static System.Windows.Forms.NotifyIcon? _tray;

        // Picks the right-sized frame (DPI-aware) from the embedded multi-size icon; falls back to the generic icon.
        private static System.Drawing.Icon TrayIcon()
        {
            using var s = typeof(App).Assembly.GetManifestResourceStream("icon.ico");
            return s == null
                ? System.Drawing.SystemIcons.Application
                : new System.Drawing.Icon(s, System.Windows.Forms.SystemInformation.SmallIconSize);
        }
        private static System.Windows.Forms.ToolStripMenuItem? _clockItem;
        private static ClockWindow? _clock;
        private static System.Windows.Forms.ToolStripMenuItem? _stopwatchItem, _timerItem;
        private static StopwatchWindow? _stopwatch;
        private static TimerWindow? _timer;

        internal static bool RevealOnClick => _state?.RevealOnClick ?? false;

        internal static void SetRevealOnClick(bool enabled)
        {
            if (_state == null || _state.RevealOnClick == enabled) return;
            _state.RevealOnClick = enabled;
            EdgeWindow.RevealOnClick = enabled;
            SaveSoon();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            _runningRelease = GetRunningRelease();
            Version? replacedVersion = null;
            using var handoff = StartupExecutablePath != null && _runningRelease != null
                ? OpenUpgradeHandoff(e.Args, _runningRelease, out replacedVersion) : null;
            if (!PrepareStartup(handoff, out bool firstRun) || _state == null)
            {
                Shutdown();
                return;
            }
            EdgeWindow.RevealOnClick = RevealOnClick;
            if (_runningRelease != null) ListenForUpgradeExit();

            DispatcherUnhandledException += OnCrash;
            SessionEnding += (_, _) => { EdgeWindow.AppExiting = true; SaveNow(); };

            _saveTimer = new DispatcherTimer { Interval = SaveDelay };
            _saveTimer.Tick += (_, _) => SaveNow();

            ApplyTheme();
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
            foreach (var note in _state.Notes.Where(note => !note.Closed)) Open(note);
            if (_state.Clock.Enabled) ShowClock();
            if (_state.Stopwatch.Enabled) ShowStopwatch();
            if (_state.Timer.Enabled) ShowTimer();

            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("메모 모아보기", null, (_, _) => ShowNotes(search: true));
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("새 글 메모", null, (_, _) => AddNote("text"));
            menu.Items.Add("새 체크리스트", null, (_, _) => AddNote("check"));
            _clockItem = new System.Windows.Forms.ToolStripMenuItem("시계 위젯 켜기/끄기", null,
                (_, _) => SetWidgetEnabled("clock", !_state.Clock.Enabled)) { Checked = _state.Clock.Enabled };
            menu.Items.Add(_clockItem);
            _stopwatchItem = new System.Windows.Forms.ToolStripMenuItem("스톱워치 켜기/끄기", null,
                (_, _) => SetWidgetEnabled("stopwatch", !_state.Stopwatch.Enabled)) { Checked = _state.Stopwatch.Enabled };
            menu.Items.Add(_stopwatchItem);
            _timerItem = new System.Windows.Forms.ToolStripMenuItem("타이머 켜기/끄기", null,
                (_, _) => SetWidgetEnabled("timer", !_state.Timer.Enabled)) { Checked = _state.Timer.Enabled };
            menu.Items.Add(_timerItem);
            InitializeUpdates(menu);
            menu.Items.Add("종료", null, (_, _) => { EdgeWindow.AppExiting = true; Shutdown(); });
            _tray = new System.Windows.Forms.NotifyIcon
            {
                Icon = TrayIcon(),
                Text = "StickyEdge",
                ContextMenuStrip = menu,
                Visible = true
            };
            _tray.DoubleClick += (_, _) => ShowNotes(search: true);
            StartNotebookHotkeys();
            StartFolderSync();
            StartPresence();
            if (firstRun)
                _tray.ShowBalloonTip(10000, "StickyEdge",
                    "트레이 아이콘을 오른쪽 클릭해 새 메모나 시계를 추가하세요. 아이콘이 안 보이면 작업 표시줄의 ^ 를 확인하세요.",
                    System.Windows.Forms.ToolTipIcon.Info);
            StartUpdateChecks();
            if (_saveFailures > 0 && !_saveTimer.IsEnabled)
            {
                _saveTimer.Interval = SaveRetryDelay;
                _saveTimer.Start();
            }
            if (handoff != null)
            {
                handoff.Set();
                CleanupAfterUpgrade(StartupExecutablePath!, _runningRelease!, replacedVersion!);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            EdgeWindow.AppExiting = true;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            StopNotebookHotkeys();
            _syncTimer?.Stop();
            StopLiveSync();
            StopPresence();
            StopUpdateChecks();
            _upgradeExitWait?.Unregister(null);
            _upgradeExitEvent?.Dispose();
            FinalSave();
            DisposeTray();
            if (_ownsInstanceMutex) _instanceMutex?.ReleaseMutex();
            _instanceMutex?.Dispose();
            base.OnExit(e);
        }

        private void OnSystemPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (Theme == NoteTheme.System) Dispatcher.BeginInvoke(new Action(ApplyTheme));
        }

        private static bool _finalSaveFailed, _crashed;

        // Try twice at exit, then show an error if this failure has not been reported.
        private static void FinalSave()
        {
            if (_state == null || _finalSaveFailed || SaveNow() || SaveNow()) return;
            _finalSaveFailed = true;
            if (_saveFailures >= 2) return;
            MessageBox.Show($"메모를 저장하지 못했습니다.\n{Store.DefaultPath}", "StickyEdge",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private static void DisposeTray()
        {
            if (_tray == null) return;
            _tray.Visible = false;
            _tray.Dispose();
            _tray = null;
        }

        // Save what we can and exit; a second crash while handling the first is left unhandled.
        private void OnCrash(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            if (_crashed) return;
            _crashed = true;
            e.Handled = true;
            EdgeWindow.AppExiting = true;
            FinalSave();
            DisposeTray();
            MessageBox.Show($"오류가 발생해 StickyEdge를 종료합니다.\n{e.Exception.Message}", "StickyEdge",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }

        public static void AddNote(string kind)
        {
            CreateNote(kind);
        }

        internal static void CreateNote(string kind, Action<NoteData>? initialize = null)
        {
            if (_state == null) return;
            var note = new NoteData
            {
                Id = Guid.NewGuid().ToString("N"),
                Kind = kind,
                Color = NoteColors.All[_state.Notes.Count % NoteColors.All.Length],
                Y = FreeY(),
                X = 0,
                Side = EdgeSide.Right,
                Pinned = true // opens slid out and stays so the user sees what was just created
            };
            initialize?.Invoke(note);
            _state.Notes.Add(note);
            OpenNote(note);
            NoteChanged(note);
        }

        public static void RemoveNote(string id)
        {
            if (_state == null) return;
            var note = _state.Notes.FirstOrDefault(note => note.Id == id);
            if (note != null) NoteSyncRouting.RecordDeletion(_state, note, DateTimeOffset.UtcNow);
            SaveNow();
        }

        // Tray toggle and the clock window's close button.
        public static void SetClockEnabled(bool on) => SetWidgetEnabled("clock", on);

        public static void SetWidgetEnabled(string kind, bool on)
        {
            if (_state == null) return;
            WidgetData data = kind switch { "clock" => _state.Clock, "stopwatch" => _state.Stopwatch, "timer" => _state.Timer, _ => throw new ArgumentException("Unknown widget kind", nameof(kind)) };
            if (data.Enabled == on) return;
            if (on)
            {
                // Allocate a slot only for a widget without a saved horizontal position.
                if (data.X == 0 && data.Side == EdgeSide.Right && data.MonitorName == null)
                {
                    double width = kind switch
                    {
                        "clock" => ClockWindow.ClockWidth,
                        "stopwatch" => StopwatchWindow.WidgetWidth,
                        _ => TimerWindow.WidgetWidth
                    };
                    data.X = EdgeGeometry.DockLeft(EdgeSide.Right, SystemParameters.WorkArea, width);
                    data.Y = FreeY();
                }
                data.Enabled = true;
                if (kind == "clock") ShowClock(); else if (kind == "stopwatch") ShowStopwatch(); else ShowTimer();
            }
            else
            {
                data.Enabled = false;
                if (kind == "clock") _clock?.ForceClose(); else if (kind == "stopwatch") _stopwatch?.ForceClose(); else _timer?.ForceClose();
            }
            if (_clockItem != null && kind == "clock") _clockItem.Checked = on;
            if (_stopwatchItem != null && kind == "stopwatch") _stopwatchItem.Checked = on;
            if (_timerItem != null && kind == "timer") _timerItem.Checked = on;
            SaveNow();
        }

        private static void ShowClock()
        {
            _clock = new ClockWindow(_state!.Clock);
            _clock.Closed += (_, _) => _clock = null;
            _clock.Show();
        }

        private static void ShowStopwatch()
        {
            _stopwatch = new StopwatchWindow(_state!.Stopwatch);
            _stopwatch.Closed += (_, _) => _stopwatch = null;
            _stopwatch.Show();
        }

        private static void ShowTimer()
        {
            _timer = new TimerWindow(_state!.Timer);
            _timer.Closed += (_, _) => _timer = null;
            _timer.Show();
        }

        public static void ShowTimerFinished() => _tray?.ShowBalloonTip(3000, "StickyEdge", "타이머 종료", System.Windows.Forms.ToolTipIcon.Info);

        // Debounced: restart the 500ms timer on every edit.
        public static void SaveSoon()
        {
            if (_saveTimer == null) return;
            if (_saveFailures > 0 && _saveTimer.IsEnabled) return;
            _saveTimer.Stop();
            _saveTimer.Interval = _saveFailures > 0 ? SaveRetryDelay : SaveDelay;
            _saveTimer.Start();
        }

        // False only when a save was attempted and failed.
        private static bool SaveNow()
        {
            if (_state == null)
            {
                _saveTimer?.Stop();
                return true;
            }
            return SaveState(_store, _state, _saveTimer, ShowSaveFailure);
        }

        private static bool SaveState(Store store, AppState state, DispatcherTimer? timer, Action reportFailure)
        {
            timer?.Stop();
            try
            {
                store.Save(state);
                _saveFailures = 0;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!EdgeWindow.AppExiting)
                {
                    if (timer != null)
                    {
                        timer.Interval = SaveRetryDelay;
                        timer.Start();
                    }
                    if (_saveFailures < 2 && ++_saveFailures == 2) reportFailure();
                }
                return false;
            }
        }

        private static void ShowSaveFailure() =>
            _tray?.ShowBalloonTip(10000, "StickyEdge", "메모를 저장하지 못해 다시 시도하고 있습니다.",
                System.Windows.Forms.ToolTipIcon.Warning);

        private static NoteWindow Open(NoteData note)
        {
            NoteWindow w = note.Kind == "check" ? new ChecklistWindow(note) : new TextNoteWindow(note);
            OpenLive(w);
            w.Show();
            return w;
        }

        // First slot (stepping SlotStep down from the top) that no open strip occupies.
        // Uses each open window's displayed Top (already clamped), not the saved Y.
        // ponytail: once windows overflow the work area, the bottom clamp collapses the last slots
        // onto the same Top and those strips overlap; add scrolling/columns if that many notes matter.
        private static double FreeY()
        {
            var primary = MonitorLayout.Read().First(display => display.Primary);
            var taken = Current.Windows.OfType<EdgeWindow>().Where(w => w.MonitorName == primary.Name).Select(w => w.Top).ToList();
            double y = primary.WorkArea.Top + 40;
            while (taken.Any(t => Math.Abs(t - y) < SlotStep)) y += SlotStep;
            return y;
        }
    }
}
