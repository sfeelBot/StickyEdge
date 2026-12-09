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

        private static Mutex? _instanceMutex;
        private static readonly Store _store = new(Store.DefaultPath);
        private static AppState? _state; // null until loaded: never save what we could not read
        private static DispatcherTimer? _saveTimer;
        private static System.Windows.Forms.NotifyIcon? _tray;
        private static System.Windows.Forms.ToolStripMenuItem? _clockItem;
        private static ClockWindow? _clock;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            _instanceMutex = new Mutex(true, @"Local\StickyEdge.SingleInstance", out bool first);
            if (!first) { Shutdown(); return; }

            try { _state = _store.Load(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show($"state.json 파일을 읽을 수 없어 종료합니다.\n{ex.Message}", "StickyEdge",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _saveTimer.Tick += (_, _) => SaveNow();

            foreach (var note in _state.Notes) Open(note);
            if (_state.Clock.Enabled) ShowClock();

            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("새 글 메모", null, (_, _) => AddNote("text"));
            menu.Items.Add("새 체크리스트", null, (_, _) => AddNote("check"));
            _clockItem = new System.Windows.Forms.ToolStripMenuItem("시계 위젯 켜기/끄기", null,
                (_, _) => SetClockEnabled(!_state.Clock.Enabled)) { Checked = _state.Clock.Enabled };
            menu.Items.Add(_clockItem);
            menu.Items.Add("종료", null, (_, _) => Shutdown());
            _tray = new System.Windows.Forms.NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Application,
                Text = "StickyEdge",
                ContextMenuStrip = menu,
                Visible = true
            };
        }

        protected override void OnExit(ExitEventArgs e)
        {
            SaveNow();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            _instanceMutex?.Dispose();
            base.OnExit(e);
        }

        public static void AddNote(string kind)
        {
            if (_state == null) return;
            var note = new NoteData
            {
                Id = Guid.NewGuid().ToString("N"),
                Kind = kind,
                Color = NoteColors.All[_state.Notes.Count % NoteColors.All.Length],
                Y = FreeY()
            };
            _state.Notes.Add(note);
            Open(note);
            SaveSoon();
        }

        public static void RemoveNote(string id)
        {
            if (_state == null) return;
            _state.Notes.RemoveAll(n => n.Id == id);
            SaveNow();
        }

        // Tray toggle and the clock window's close button.
        public static void SetClockEnabled(bool on)
        {
            if (_state == null || _state.Clock.Enabled == on) return;
            if (on)
            {
                _state.Clock.Y = FreeY(); // re-enabling finds a slot not covered by a note
                _state.Clock.Enabled = true;
                ShowClock();
            }
            else
            {
                _state.Clock.Enabled = false;
                _clock?.Close();
            }
            if (_clockItem != null) _clockItem.Checked = on;
            SaveNow();
        }

        private static void ShowClock()
        {
            _clock = new ClockWindow(_state!.Clock);
            _clock.Closed += (_, _) => _clock = null;
            _clock.Show();
        }

        // Debounced: restart the 500ms timer on every edit.
        public static void SaveSoon()
        {
            if (_saveTimer == null) return;
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private static void SaveNow()
        {
            _saveTimer?.Stop();
            if (_state == null) return;
            // ponytail: a failed save is retried on the next edit/exit; add user-visible error if it matters.
            try { _store.Save(_state); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        private static void Open(NoteData note)
        {
            NoteWindow w = note.Kind == "check" ? new ChecklistWindow(note) : new TextNoteWindow(note);
            w.Show();
        }

        // First slot (stepping SlotStep down from the top) that no existing strip occupies.
        // ponytail: once the screen is full, new notes stack at the bottom (EdgeWindow clamps).
        private static double FreeY()
        {
            var taken = _state!.Notes.Select(n => n.Y).ToList();
            if (_state.Clock.Enabled) taken.Add(_state.Clock.Y);
            double y = SystemParameters.WorkArea.Top + 40;
            while (taken.Any(t => Math.Abs(t - y) < SlotStep)) y += SlotStep;
            return y;
        }
    }
}
