using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static StickyEdge.LiveNoteDocument;

namespace StickyEdge
{
    public sealed class LiveNoteView
    {
        internal LiveNoteView(NoteData content, bool deleted, EditBase basis, NoteData seed, long editVersion)
        {
            Content = content;
            Deleted = deleted;
            Basis = basis;
            Seed = seed;
            EditVersion = editVersion;
        }

        public NoteData Content { get; }
        public bool Deleted { get; }
        internal EditBase Basis { get; }
        internal NoteData Seed { get; }
        internal long EditVersion { get; }

        internal bool SameBody(LiveNoteView other)
        {
            if (Basis.Body.Length != other.Basis.Body.Length) return false;
            for (int i = 0; i < Basis.Body.Length; i++)
                if (Basis.Body[i].Text != other.Basis.Body[i].Text || Basis.Body[i].Style != other.Basis.Body[i].Style)
                    return false;
            return (Content.BulletParagraphs ?? []).SequenceEqual(other.Content.BulletParagraphs ?? []);
        }

        public static int MapOffset(LiveNoteView from, LiveNoteView to, int offset, bool title)
        {
            var before = title ? from.Basis.Title : from.Basis.Body;
            var after = title ? to.Basis.Title : to.Basis.Body;
            if (before.Length == 0 || after.Length == 0)
                return title && before.Length == 0 && after.Length == 0 ? Math.Min(offset, to.Content.Title.Length) : 0;
            if (offset <= 0) return 0;
            var positions = new Dictionary<LiveAtomId, int>();
            int position = 0;
            foreach (var atom in after)
            {
                position += atom.Text.Length;
                positions.Add(atom.Id, position);
            }
            int boundary = 0;
            while (boundary < before.Length && offset >= before[boundary].Text.Length)
                offset -= before[boundary++].Text.Length;
            for (int distance = 0; distance < before.Length; distance++)
            {
                int left = boundary - 1 - distance;
                if (left >= 0 && positions.TryGetValue(before[left].Id, out position)) return position;
                int right = boundary + distance;
                if (right < before.Length && positions.TryGetValue(before[right].Id, out position))
                    return position - before[right].Text.Length;
            }
            return 0;
        }
    }

    public sealed class LiveNoteStore
    {
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private const long LogWarningBytes = 10 * 1024 * 1024;
        private readonly string _folder;
        private readonly string _outbox;
        private readonly Action<string> _diagnostic;
        private readonly ConcurrentDictionary<string, Session> _notes = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _shareLock = new();
        public Guid WriterId { get; }
        public long LastBytesRead { get; private set; }
        internal string[] SessionIds => _notes.Keys.ToArray();

        internal bool HasPending(string id)
        {
            if (!_notes.TryGetValue(id, out var session)) return false;
            lock (session) return session.Pending.Count != 0;
        }

        public LiveNoteStore(string folder, string? localRoot = null, Action<string>? diagnostic = null)
        {
            _folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            localRoot ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StickyEdge");
            Directory.CreateDirectory(localRoot);
            WriterId = ReadWriterId(Path.Combine(localRoot, "live-writer.json"));
            string routeKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_folder.ToUpperInvariant())));
            _outbox = Path.Combine(localRoot, "live-pending", routeKey);
            _diagnostic = diagnostic ?? (message => System.Diagnostics.Trace.TraceWarning(message));
        }

        // Candidates only. A directory can exist before its seed is ready to load.
        public IReadOnlyList<string> Discover()
        {
            string live = Path.Combine(_folder, "live");
            try
            {
                return Directory.EnumerateDirectories(live).Select(path => Path.GetFileName(path)).Where(IsNoteId).ToArray();
            }
            catch (DirectoryNotFoundException) { return Array.Empty<string>(); }
        }

        public NoteData? Enable(string noteId, NoteData note)
        {
            noteId = NoteId(noteId);
            string directory = NoteDirectory(noteId);
            string path = Path.Combine(directory, "seed.json");
            var snapshot = new LiveNoteDocument(note).Project();
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                snapshot.Kind, snapshot.Title, snapshot.Text, snapshot.BoldSpans, snapshot.StyledSpans,
                snapshot.BulletParagraphs, snapshot.Items, snapshot.Ink, snapshot.Attachments, snapshot.Color,
                snapshot.SourceTitle, snapshot.SourceApplication, snapshot.SourceUrl
            }, Json);
            Directory.CreateDirectory(directory);
            FileStream file;
            try { file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException) when (File.Exists(path)) { return ReadSeed(path); }
            using (file)
            {
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }
            snapshot.Id = noteId;
            return snapshot;
        }

        public LiveNoteView? Load(string noteId)
        {
            noteId = NoteId(noteId);
            lock (_shareLock)
            {
                LastBytesRead = 0;
                string directory = NoteDirectory(noteId);
                if (!_notes.TryGetValue(noteId, out var session))
                {
                    var seed = ReadSeed(Path.Combine(directory, "seed.json"));
                    if (seed == null) return null;
                    session = new Session(seed, ReadPending(noteId));
                    _notes[noteId] = session;
                }
                foreach (string path in Directory.EnumerateFiles(directory, "*.log"))
                {
                    if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "D", out Guid writer)) continue;
                    using var file = OpenLog(path);
                    var operations = ReadLog(session, file, writer);
                    lock (session) session.Document.Merge(operations);
                }
                lock (session)
                {
                    if (!session.Loaded)
                    {
                        session.Document.Merge(session.Pending);
                        session.Loaded = true;
                    }
                    return View(noteId, session);
                }
            }
        }

        public LiveNoteView? LoadedView(string noteId)
        {
            noteId = NoteId(noteId);
            if (!_notes.TryGetValue(noteId, out var session)) return null;
            lock (session) return session.Loaded ? View(noteId, session) : null;
        }

        public LiveNoteView? SaveEdit(string noteId, NoteData edited, LiveNoteView rendered)
        {
            var next = StageEdit(noteId, edited, rendered);
            if (next != null) PersistPending(noteId);
            return next;
        }

        public LiveNoteView? StageEdit(string noteId, NoteData edited, LiveNoteView rendered)
        {
            if (!_notes.TryGetValue(NoteId(noteId), out var session)) return null;
            lock (session)
            {
                if (!session.Loaded || session.Document.Deleted) return null;
                var operations = session.Document.Edit(WriterId, edited, rendered.Basis, out var next);
                Stage(session, operations);
                return new(edited, false, next, session.Seed, session.EditVersion);
            }
        }

        public bool Delete(string noteId)
        {
            if (!StageDelete(noteId)) return false;
            PersistPending(noteId);
            return true;
        }

        internal bool StageDelete(string noteId)
        {
            if (!_notes.TryGetValue(NoteId(noteId), out var session)) return false;
            lock (session)
            {
                if (!session.Loaded || session.Document.Deleted) return false;
                Stage(session, [session.Document.Delete(WriterId)]);
                return true;
            }
        }

        private static void Stage(Session session, IReadOnlyList<LiveNoteOperation> operations)
        {
            if (operations.Count == 0) return;
            session.Pending.AddRange(operations);
            session.Document.Merge(operations);
            session.Revision++;
            session.EditVersion++;
        }

        internal bool IncludesLatestEdit(string id, LiveNoteView view)
        {
            if (!_notes.TryGetValue(id, out var session)) return false;
            lock (session) return view.Basis.Document == session.Document && view.EditVersion == session.EditVersion;
        }

        public void PersistPending(string noteId) => DurablePending(NoteId(noteId));

        private LiveNoteOperation[] DurablePending(string noteId)
        {
            if (!_notes.TryGetValue(noteId, out var session)) return [];
            lock (session.JournalLock)
            {
                LiveNoteOperation[] pending;
                long revision;
                lock (session)
                {
                    pending = session.Pending.ToArray();
                    revision = session.Revision;
                }
                if (revision == session.PersistedRevision) return pending;
                Directory.CreateDirectory(_outbox);
                string path = Path.Combine(_outbox, noteId + ".json");
                if (pending.Length == 0) File.Delete(path);
                else WriteLocal(path, new Journal(_folder, pending), overwrite: true);
                session.PersistedRevision = revision;
                return pending;
            }
        }

        public void Flush(string noteId)
        {
            noteId = NoteId(noteId);
            if (!_notes.TryGetValue(noteId, out var session)) return;
            lock (_shareLock)
            {
                LastBytesRead = 0;
                lock (session) if (!session.Loaded) return;
                var pending = DurablePending(noteId);
                if (pending.Length == 0) return;
                string directory = NoteDirectory(noteId);
                if (!File.Exists(Path.Combine(directory, "seed.json")))
                    throw new IOException("The live note seed is unavailable.");
                string log = Path.Combine(directory, WriterId.ToString("D") + ".log");
                using var file = new FileStream(log, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1);
                var observed = ReadLog(session, file, WriterId);
                lock (session) session.Document.Merge(observed);
                Cursor cursor = session.Cursors[WriterId];
                var unsent = pending.Where(op => !cursor.OwnRecords.Contains(op.Counter)).ToArray();
                if (unsent.Length > 0)
                {
                    file.Position = cursor.Offset;
                    if (cursor.Suffix.Length > 0) file.Write("\0\n"u8);
                    foreach (var op in unsent)
                    {
                        file.Write(JsonSerializer.SerializeToUtf8Bytes(op, Json));
                        file.WriteByte((byte)'\n');
                    }
                    file.Flush(flushToDisk: true);
                    observed = ReadLog(session, file, WriterId);
                    lock (session) session.Document.Merge(observed);
                }
                lock (session)
                {
                    // Match only the batch that was durably queued before opening the share.
                    var confirmed = pending.Where(op => cursor.OwnRecords.Contains(op.Counter)).Select(op => op.Counter).ToHashSet();
                    if (session.Pending.RemoveAll(op => confirmed.Contains(op.Counter)) > 0) session.Revision++;
                }
                PersistPending(noteId);
            }
        }

        private List<LiveNoteOperation> ReadLog(Session session, FileStream file, Guid writer)
        {
            long length = file.Length;
            if (!session.Cursors.TryGetValue(writer, out var cursor) || length < cursor.Offset)
                session.Cursors[writer] = cursor = new Cursor();
            long remaining = length - cursor.Offset;
            var operations = new List<LiveNoteOperation>();
            if (remaining <= 0) return operations;
            if (length >= LogWarningBytes && cursor.Offset < LogWarningBytes)
                _diagnostic($"Live note log has reached 10 MiB: {file.Name}.");
            file.Position = cursor.Offset;
            Span<byte> buffer = stackalloc byte[8192];
            try
            {
                while (remaining > 0)
                {
                    int count = file.Read(buffer[..(int)Math.Min(remaining, buffer.Length)]);
                    if (count == 0) throw new IOException("The live note log changed while reading.");
                    LastBytesRead += count;
                    remaining -= count;
                    cursor.Offset += count;
                    ReadOnlySpan<byte> part = buffer[..count];
                    int lf;
                    while ((lf = part.IndexOf((byte)'\n')) >= 0)
                    {
                        cursor.Suffix.Write(part[..lf]);
                        ReadFrame(cursor, writer, operations, file.Name);
                        cursor.Suffix.SetLength(0);
                        part = part[(lf + 1)..];
                    }
                    cursor.Suffix.Write(part);
                }
                return operations;
            }
            catch
            {
                session.Cursors.Remove(writer);
                throw;
            }
        }

        private void ReadFrame(Cursor cursor, Guid writer, List<LiveNoteOperation> operations, string path)
        {
            try
            {
                var frame = cursor.Suffix.GetBuffer().AsSpan(0, (int)cursor.Suffix.Length);
                StrictUtf8.GetCharCount(frame);
                if (JsonSerializer.Deserialize<LiveNoteOperation>(frame, Json) is { } op &&
                    op.Writer == writer && Valid(op))
                {
                    if (writer == WriterId) cursor.OwnRecords.Add(op.Counter);
                    operations.Add(op);
                    return;
                }
            }
            catch (Exception ex) when (ex is JsonException or DecoderFallbackException) { }
            _diagnostic($"Malformed live note record in {path} at or before byte {cursor.Offset}.");
        }

        private NoteData? ReadSeed(string path)
        {
            try
            {
                using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var json = JsonDocument.Parse(file);
                var root = json.RootElement;
                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String &&
                    kind.GetString() is "text" or "check" && root.TryGetProperty("title", out var title) &&
                    title.ValueKind == JsonValueKind.String && root.TryGetProperty("text", out var text) &&
                    text.ValueKind == JsonValueKind.String)
                {
                    var seed = root.Deserialize<NoteData>(Json)!;
                    seed.Id = Path.GetFileName(Path.GetDirectoryName(path))!;
                    if (seed.Items == null || seed.Items.Any(item => item?.Text == null) ||
                        seed.Attachments?.Any(a => a?.Name == null || a.Png == null) == true)
                        throw new JsonException("Invalid checklist items or attachments.");
                    return seed;
                }
            }
            catch (IOException) { return null; }
            catch (JsonException) { }
            _diagnostic($"Incomplete or invalid live note seed in {path}.");
            return null;
        }

        private List<LiveNoteOperation> ReadPending(string noteId)
        {
            string path = Path.Combine(_outbox, noteId + ".json");
            if (!File.Exists(path)) return new();
            using var file = File.OpenRead(path);
            var journal = JsonSerializer.Deserialize<Journal>(file, Json);
            if (journal == null || !string.Equals(journal.Folder, _folder, StringComparison.OrdinalIgnoreCase) ||
                journal.Operations == null || journal.Operations.Any(op => op == null || op.Writer != WriterId || !Valid(op)))
                throw new IOException($"Invalid live note journal in {path}.");
            return journal.Operations.ToList();
        }

        private static Guid ReadWriterId(string path)
        {
            if (!File.Exists(path))
            {
                try { WriteLocal(path, Guid.NewGuid(), overwrite: false); }
                catch (IOException) when (File.Exists(path)) { }
            }
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Guid id = JsonSerializer.Deserialize<Guid>(file);
            if (id == Guid.Empty) throw new IOException($"Invalid live writer ID in {path}.");
            return id;
        }

        private static void WriteLocal<T>(string path, T value, bool overwrite)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = File.Open(temporary, FileMode.CreateNew, FileAccess.Write))
                {
                    JsonSerializer.Serialize(file, value, Json);
                    file.Flush(flushToDisk: true);
                }
                File.Move(temporary, path, overwrite);
            }
            finally { File.Delete(temporary); }
        }

        private string NoteDirectory(string noteId) => Path.Combine(_folder, "live", noteId);
        internal static bool HasSeed(string folder, string id)
        {
            if (!IsNoteId(id)) return false;
            try
            {
                File.GetAttributes(Path.Combine(folder, "live", id.ToLowerInvariant(), "seed.json"));
                return true;
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }
        private static bool IsNoteId(string id) => Guid.TryParseExact(id, "N", out _) || Guid.TryParseExact(id, "D", out _);
        private static string NoteId(string id) => IsNoteId(id)
            ? id.ToLowerInvariant() : throw new ArgumentException("A GUID note ID is required.", nameof(id));
        private static FileStream OpenLog(string path) =>
            new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        private static LiveNoteView View(string noteId, Session session)
        {
            var projection = session.Document.Project();
            projection.Id = noteId;
            return new(projection, session.Document.Deleted, session.Document.CaptureEditBase(), session.Seed, session.EditVersion);
        }

        private sealed record Journal(string Folder, LiveNoteOperation[] Operations);
        private sealed class Session(NoteData seed, List<LiveNoteOperation> pending)
        {
            public NoteData Seed { get; } = seed;
            public LiveNoteDocument Document { get; } = new(seed);
            public List<LiveNoteOperation> Pending { get; } = pending;
            public Dictionary<Guid, Cursor> Cursors { get; } = new();
            public bool Loaded { get; set; }
            public object JournalLock { get; } = new();
            public long Revision { get; set; }
            public long EditVersion { get; set; }
            public long PersistedRevision { get; set; }
        }

        private sealed class Cursor
        {
            public long Offset { get; set; }
            public MemoryStream Suffix { get; } = new();
            public HashSet<long> OwnRecords { get; } = new();
        }
    }
}
