using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StickyEdge
{
    // Called serially by the presence worker. Elapsed times belong to the caller's local clock.
    public sealed class NotePresence(Guid clientId, string name)
    {
        private sealed record Heartbeat(string Name, Guid Token);
        private sealed record Observation(Guid Token, TimeSpan? ChangedAt);
        private readonly Dictionary<(string Folder, string Note), TimeSpan> _written = new();
        private readonly Dictionary<(string Folder, string Note), Dictionary<Guid, Observation>> _observed = new();
        internal bool HasWrites => _written.Count != 0;

        public void Update(string folder, string noteId, bool editing, TimeSpan now)
        {
            if (!Guid.TryParse(noteId, out _)) return;
            var key = (folder, noteId);
            bool written = _written.TryGetValue(key, out var last);
            string directory = DirectoryFor(folder, noteId);
            string path = Path.Combine(directory, clientId.ToString("N") + ".json");
            try
            {
                if (!editing)
                {
                    if (written) File.Delete(path);
                    _written.Remove(key);
                }
                else if (!written || now - last >= TimeSpan.FromSeconds(3))
                {
                    Directory.CreateDirectory(directory);
                    NoteFolderSync.Write(path, new Heartbeat(name, Guid.NewGuid()));
                    _written[key] = now;
                }
            }
            catch (Exception error) when (IsPresenceError(error)) { }
        }

        public string[] Poll(string folder, string noteId, TimeSpan now)
        {
            if (!Guid.TryParse(noteId, out _)) return Array.Empty<string>();
            var key = (folder, noteId);
            _observed.TryGetValue(key, out var previous);
            var observations = new Dictionary<Guid, Observation>();
            var names = new HashSet<string>();
            try
            {
                foreach (string path in Directory.EnumerateFiles(DirectoryFor(folder, noteId), "*.json"))
                {
                    if (!Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var id) || id == clientId) continue;
                    try
                    {
                        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                        if (file.Length > 4096 || JsonSerializer.Deserialize<Heartbeat>(file) is not { } beat ||
                            beat.Token == Guid.Empty || string.IsNullOrWhiteSpace(beat.Name)) continue;
                        var observation = previous != null && previous.TryGetValue(id, out var last)
                            ? new Observation(beat.Token, last.Token == beat.Token ? last.ChangedAt : now)
                            : new Observation(beat.Token, null);
                        observations[id] = observation;
                        if (observation.ChangedAt is TimeSpan seen && now - seen < TimeSpan.FromSeconds(10))
                            names.Add(beat.Name);
                    }
                    catch (Exception error) when (IsPresenceError(error)) { }
                }
            }
            catch (Exception error) when (IsPresenceError(error)) { }
            _observed[key] = observations;
            return names.OrderBy(editor => editor, StringComparer.CurrentCulture).ToArray();
        }

        internal void ForgetClosed(HashSet<(string Folder, string Note)> open)
        {
            foreach (var key in _written.Keys.ToArray())
                if (!open.Contains(key)) Update(key.Folder, key.Note, editing: false, TimeSpan.Zero);
            foreach (var key in _observed.Keys.ToArray())
                if (!open.Contains(key)) _observed.Remove(key);
        }

        private static string DirectoryFor(string folder, string noteId) => Path.Combine(folder, "presence", noteId.ToLowerInvariant());
        private static bool IsPresenceError(Exception error) => error is IOException or UnauthorizedAccessException or ArgumentException or JsonException;
    }
}
