using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace StickyEdge
{
    public partial class App
    {
        private readonly Stopwatch _presenceClock = Stopwatch.StartNew();
        private DispatcherTimer? _presenceTimer;
        private NotePresence? _presence;
        private Task? _presenceWork;
        private TimeSpan _lastPresencePoll = TimeSpan.FromSeconds(-2);

        private void StartPresence()
        {
            _presence = new NotePresence(_state!.ClientId, Environment.UserName);
            SaveSoon(); // Persist the generated ID even when an older state has no other changes.
            _presenceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _presenceTimer.Tick += async (_, _) => await UpdatePresence();
            _presenceTimer.Start();
        }

        private async Task UpdatePresence()
        {
            if (EdgeWindow.AppExiting || _presence == null || _presenceWork != null) return;
            var windows = Windows.OfType<NoteWindow>()
                .Select(window => (Window: window, Folder: NoteSyncRouting.EffectiveFolder(window.Entry, SyncFolder)))
                .ToArray();
            foreach (var entry in windows)
                if (entry.Folder == null) entry.Window.SetEditors(Array.Empty<string>());
            var open = windows.Where(entry => entry.Folder != null)
                .Select(entry => (entry.Window, Folder: entry.Folder!, Note: entry.Window.Entry.Id, entry.Window.IsEditing))
                .ToArray();
            if (open.Length == 0 && !_presence.HasWrites)
            {
                _presence.ForgetClosed(new HashSet<(string Folder, string Note)>());
                return;
            }
            var now = _presenceClock.Elapsed;
            bool poll = now - _lastPresencePoll >= TimeSpan.FromSeconds(2);
            if (poll) _lastPresencePoll = now;
            var presence = _presence;
            var work = Task.Run(() =>
            {
                presence.ForgetClosed(open.Select(entry => (entry.Folder, entry.Note)).ToHashSet());
                var names = new string[open.Length][];
                for (int i = 0; i < open.Length; i++)
                {
                    var entry = open[i];
                    presence.Update(entry.Folder, entry.Note, entry.IsEditing, now);
                    if (poll) names[i] = presence.Poll(entry.Folder, entry.Note, now);
                }
                return names;
            });
            _presenceWork = work;
            string[][] editors;
            try { editors = await work; }
            finally { _presenceWork = null; }
            if (!poll || EdgeWindow.AppExiting) return;
            for (int i = 0; i < open.Length; i++)
            {
                var entry = open[i];
                if (entry.Window.IsVisible &&
                    NoteSyncRouting.SameFolder(entry.Folder, NoteSyncRouting.EffectiveFolder(entry.Window.Entry, SyncFolder)))
                    entry.Window.SetEditors(editors[i]);
            }
        }

        private void StopPresence()
        {
            _presenceTimer?.Stop();
            if (_presence == null) return;
            var presence = _presence;
            var pending = _presenceWork ?? Task.CompletedTask;
            // A lost network connection must not block application exit indefinitely.
            Task.Run(async () =>
            {
                await pending;
                presence.ForgetClosed(new HashSet<(string Folder, string Note)>());
            }).Wait(TimeSpan.FromSeconds(1));
        }
    }
}
