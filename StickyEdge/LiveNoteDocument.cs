using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StickyEdge
{
    public readonly record struct LiveAtomId(long Counter, Guid Writer, int Index);
    public readonly record struct LiveAtomRange(LiveAtomId Start, int Length);
    public sealed record LiveNoteOperation(long Counter, Guid Writer, string Kind, string? Field = null,
        LiveAtomId? After = null, string? Text = null, LiveAtomRange[]? Ranges = null, int[]? Styles = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Flag = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Enabled = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] JsonElement Value = default)
    {
        internal (long Counter, Guid Writer) Id => (Counter, Writer);
    }

    public sealed class LiveNoteDocument
    {
        private const int Bold = 1;
        private const int AllStyles = 15;
        internal static readonly JsonSerializerOptions Json = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        private static readonly LiveAtomId Start = new(0, Guid.Empty, -1);
        private readonly bool _checklist;
        private readonly Sequence _title = new();
        private readonly Sequence _body = new();
        private readonly Dictionary<LiveAtomId, (bool Enabled, (long, Guid) Id)> _bullets = new();
        private readonly Dictionary<string, (JsonElement Value, (long, Guid) Id)> _fields = new();
        private readonly HashSet<(long, Guid)> _seen = new();
        private readonly List<LiveNoteOperation> _waiting = new();
        private long _clock;
        public bool Deleted { get; private set; }

        internal static bool DiffersFromSeed(NoteData note, NoteData seed) =>
            !NoteFolderSync.SameContent(new LiveNoteDocument(note).Project(), new LiveNoteDocument(seed).Project());

        public LiveNoteDocument(NoteData seed)
        {
            _checklist = seed.Kind == "check";
            if (!_checklist)
            {
                _title.Insert(Start, (0, Guid.Empty), Scalars(seed.Title));
                var body = Scalars(seed.Text, seed.BoldSpans, seed.StyledSpans);
                var ids = _body.Insert(Start, (0, Guid.Empty), body);
                foreach (var anchor in BulletAnchors(body, ids, seed.BulletParagraphs))
                    _bullets[anchor] = (true, default);
            }
            foreach (var (field, value) in Fields(seed))
                _fields[field] = (value, default);
        }

        public void Merge(IEnumerable<LiveNoteOperation> operations)
        {
            bool inserted = false;
            foreach (var operation in operations)
            {
                if (!Valid(operation) || !_seen.Add(operation.Id)) continue;
                _clock = Math.Max(_clock, operation.Counter);
                if (!Apply(operation)) _waiting.Add(operation);
                else inserted |= operation.Kind == "insert";
            }
            while (inserted && _waiting.Count > 0)
            {
                inserted = false;
                for (int i = _waiting.Count - 1; i >= 0; i--)
                {
                    if (!Apply(_waiting[i])) continue;
                    inserted |= _waiting[i].Kind == "insert";
                    _waiting.RemoveAt(i);
                }
            }
        }

        internal readonly record struct VisibleAtom(LiveAtomId Id, string Text, int Style);
        internal sealed record EditBase(LiveNoteDocument Document, VisibleAtom[] Title, VisibleAtom[] Body,
            HashSet<LiveAtomId> Bullets, Dictionary<string, JsonElement> Fields);

        internal EditBase CaptureEditBase() => new(this, Visible(_title), Visible(_body),
            _bullets.Where(entry => entry.Value.Enabled).Select(entry => entry.Key).ToHashSet(),
            _fields.ToDictionary(entry => entry.Key, entry => entry.Value.Value));

        private static VisibleAtom[] Visible(Sequence sequence) =>
            sequence.Visible().Select(atom => new VisibleAtom(atom.Id, atom.Text, atom.Style)).ToArray();

        public IReadOnlyList<LiveNoteOperation> Edit(Guid writer, NoteData edited) =>
            Edit(writer, edited, CaptureEditBase());

        internal IReadOnlyList<LiveNoteOperation> Edit(Guid writer, NoteData edited, EditBase basis) =>
            Edit(writer, edited, basis, out _);

        internal IReadOnlyList<LiveNoteOperation> Edit(Guid writer, NoteData edited, EditBase basis, out EditBase next)
        {
            if (writer == Guid.Empty) throw new ArgumentException("A writer ID is required.", nameof(writer));
            if (basis.Document != this) throw new ArgumentException("The view belongs to a different live session.", nameof(basis));
            var operations = new List<LiveNoteOperation>();
            next = basis;
            if (Deleted) return operations;
            long counter = _clock;
            if (!_checklist)
            {
                var title = EditSequence(basis.Title, "title", Scalars(edited.Title));
                var body = Scalars(edited.Text, edited.BoldSpans, edited.StyledSpans);
                var visible = EditSequence(basis.Body, "text", body);
                var ids = visible.Select(atom => atom.Id).ToArray();
                var bullets = BulletAnchors(body, ids, edited.BulletParagraphs).ToHashSet();
                next = new(this, title, visible, bullets, basis.Fields);
                foreach (var anchor in ids.Prepend(Start))
                {
                    bool wanted = bullets.Contains(anchor);
                    if (wanted != basis.Bullets.Contains(anchor))
                        operations.Add(new(Next(), writer, "bullet", After: anchor, Enabled: wanted));
                }
            }
            var fields = Fields(edited).ToDictionary(entry => entry.Item1, entry => entry.Item2);
            foreach (var (field, value) in fields)
            {
                if (!JsonElement.DeepEquals(value, basis.Fields[field]))
                    operations.Add(new(Next(), writer, "set", field, Value: value));
            }
            next = next with { Fields = fields };
            return operations;

            long Next() => checked(++counter);

            VisibleAtom[] EditSequence(VisibleAtom[] current, string field, Scalar[] desired)
            {
                int prefix = 0;
                while (prefix < Math.Min(current.Length, desired.Length) &&
                    current[prefix].Text == desired[prefix].Text) prefix++;
                int suffix = 0;
                while (suffix < Math.Min(current.Length, desired.Length) - prefix &&
                    current[^(suffix + 1)].Text == desired[^(suffix + 1)].Text) suffix++;
                int removed = current.Length - prefix - suffix;
                if (removed > 0)
                    operations.Add(new(Next(), writer, "delete", field,
                        Ranges: Compress(current.Skip(prefix).Take(removed).Select(atom => atom.Id))));
                var ids = new LiveAtomId[desired.Length];
                int added = desired.Length - prefix - suffix;
                if (added > 0)
                {
                    var run = desired.AsSpan(prefix, added).ToArray();
                    int[] styles = run.Select(scalar => scalar.Style).ToArray();
                    var insert = new LiveNoteOperation(Next(), writer, "insert", field,
                        prefix == 0 ? null : current[prefix - 1].Id, string.Concat(run.Select(scalar => scalar.Text)),
                        Styles: styles.Any(style => style != 0) ? styles : null);
                    operations.Add(insert);
                    for (int i = 0; i < added; i++)
                        ids[prefix + i] = new(insert.Counter, writer, i);
                }
                var retained = current.Take(prefix).Concat(current.Skip(current.Length - suffix)).ToArray();
                for (int i = 0; i < retained.Length; i++)
                    ids[i < prefix ? i : i + added] = retained[i].Id;
                if (field == "text")
                {
                    for (int flag = Bold; flag <= 8; flag <<= 1)
                    foreach (bool enabled in new[] { false, true })
                    {
                        var changed = retained.Where((atom, i) =>
                            ((atom.Style & flag) != 0) != enabled &&
                            ((desired[i < prefix ? i : i + added].Style & flag) != 0) == enabled)
                            .Select(atom => atom.Id);
                        var ranges = Compress(changed);
                        if (ranges.Length > 0)
                            operations.Add(new(Next(), writer, "style", field, Ranges: ranges, Flag: flag, Enabled: enabled));
                    }
                }
                return desired.Select((scalar, i) => new VisibleAtom(ids[i], scalar.Text, scalar.Style)).ToArray();
            }
        }

        internal LiveNoteOperation Delete(Guid writer) => new(checked(_clock + 1), writer, "deleted");

        public NoteData Project()
        {
            var note = new NoteData
            {
                Kind = _checklist ? "check" : "text",
                Title = _checklist ? Get<string>("title")! : string.Concat(_title.Visible().Select(atom => atom.Text)),
                Items = _checklist ? Get<List<CheckItem>>("items")! : new(),
                Color = Get<string>("color")!,
                Ink = Get<byte[]>("ink"),
                Attachments = Get<List<NoteAttachment>>("attachments"),
                SourceTitle = Get<string>("sourceTitle"),
                SourceApplication = Get<string>("sourceApplication"),
                SourceUrl = Get<string>("sourceUrl")
            };
            var body = new StringBuilder();
            var bold = new List<BoldSpan>();
            var styled = new List<StyledSpan>();
            var bullets = new List<int>();
            int paragraph = 0;
            if (IsBullet(Start)) bullets.Add(0);
            foreach (var atom in _body.Visible())
            {
                int offset = body.Length;
                int width = atom.Text.Length;
                body.Append(atom.Text);
                if ((atom.Style & Bold) != 0)
                {
                    if (bold.Count > 0 && bold[^1].Start + bold[^1].Length == offset)
                        bold[^1] = bold[^1] with { Length = bold[^1].Length + width };
                    else bold.Add(new(offset, width));
                }
                var style = (TextStyle)(atom.Style >> 1);
                if (style != TextStyle.None)
                {
                    if (styled.Count > 0 && styled[^1].Style == style && styled[^1].Start + styled[^1].Length == offset)
                        styled[^1] = styled[^1] with { Length = styled[^1].Length + width };
                    else styled.Add(new(offset, width, style));
                }
                if (atom.Text == "\n")
                {
                    paragraph++;
                    if (IsBullet(atom.Id)) bullets.Add(paragraph);
                }
            }
            note.Text = body.ToString();
            if (bold.Count > 0) note.BoldSpans = bold;
            if (styled.Count > 0) note.StyledSpans = styled;
            if (bullets.Count > 0) note.BulletParagraphs = bullets;
            return note;

            T? Get<T>(string field) => _fields[field].Value.Deserialize<T>(Json);
        }

        private bool Apply(LiveNoteOperation operation)
        {
            var anchor = operation.After ?? Start;
            var sequence = operation.Field == "title" ? _title : _body;
            switch (operation.Kind)
            {
                case "deleted":
                    Deleted = true;
                    break;
                case "set":
                    if (_fields.TryGetValue(operation.Field!, out var field) && operation.Id.CompareTo(field.Id) > 0)
                        _fields[operation.Field!] = (operation.Value, operation.Id);
                    break;
                case "insert" when !_checklist:
                    if (!sequence.Contains(anchor)) return false;
                    var run = Scalars(operation.Text!);
                    if (operation.Styles is int[] styles)
                        for (int i = 0; i < run.Length; i++) run[i] = run[i] with { Style = styles[i] };
                    sequence.Insert(anchor, operation.Id, run);
                    break;
                case "delete" or "style" when !_checklist:
                    var ranges = operation.Ranges!;
                    if (ranges.Any(range => !sequence.Contains(range))) return false;
                    foreach (var range in ranges)
                    for (int i = 0; i < range.Length; i++)
                    {
                        var atom = sequence.Atoms[range.Start with { Index = range.Start.Index + i }];
                        if (operation.Kind == "delete") atom.Deleted = true;
                        else atom.SetStyle(operation.Flag, operation.Enabled, operation.Id);
                    }
                    break;
                case "bullet" when !_checklist:
                    if (!_body.Contains(anchor)) return false;
                    if ((anchor == Start || _body.Atoms[anchor].Text == "\n") &&
                        (!_bullets.TryGetValue(anchor, out var bullet) || operation.Id.CompareTo(bullet.Id) > 0))
                        _bullets[anchor] = (operation.Enabled, operation.Id);
                    break;
            }
            return true;
        }

        internal static bool Valid(LiveNoteOperation operation)
        {
            if (operation.Counter <= 0 || operation.Writer == Guid.Empty) return false;
            bool text = operation.Field is "title" or "text";
            return operation.Kind switch
            {
                "insert" => text && !string.IsNullOrEmpty(operation.Text) && !operation.Text.Contains('\r') &&
                    (operation.After is not LiveAtomId after || ValidAtom(after)) &&
                    (operation.Styles == null || operation.Field == "text" &&
                        operation.Styles.Length == operation.Text.EnumerateRunes().Count() &&
                        operation.Styles.All(style => style >= 0 && style <= AllStyles)),
                "delete" => text && ValidRanges(operation.Ranges),
                "style" => operation.Field == "text" && operation.Flag is 1 or 2 or 4 or 8 && ValidRanges(operation.Ranges),
                "bullet" => operation.After is not LiveAtomId anchor || anchor == Start || ValidAtom(anchor),
                "set" => ValidValue(operation.Field, operation.Value),
                "deleted" => true,
                _ => false
            };
        }

        private static bool ValidAtom(LiveAtomId id) =>
            id.Index >= 0 && (id.Counter == 0 ? id.Writer == Guid.Empty : id.Counter > 0 && id.Writer != Guid.Empty);

        private static bool ValidRanges(LiveAtomRange[]? ranges) => ranges is { Length: > 0 } &&
            ranges.All(range => ValidAtom(range.Start) && range.Length > 0 && range.Start.Index <= int.MaxValue - range.Length);

        private static bool ValidValue(string? field, JsonElement value)
        {
            try
            {
                return field switch
                {
                    "title" or "color" => value.ValueKind == JsonValueKind.String,
                    "sourceTitle" or "sourceApplication" or "sourceUrl" => value.ValueKind is JsonValueKind.Null or JsonValueKind.String,
                    "ink" => value.ValueKind is JsonValueKind.Null ||
                        value.ValueKind == JsonValueKind.String && value.Deserialize<byte[]>(Json) != null,
                    "attachments" => value.ValueKind is JsonValueKind.Null ||
                        value.ValueKind == JsonValueKind.Array &&
                        value.Deserialize<NoteAttachment[]>(Json)?.All(a => a?.Name != null && a.Png != null) == true,
                    "items" => value.ValueKind == JsonValueKind.Array &&
                        value.Deserialize<CheckItem[]>(Json)?.All(item => item?.Text != null) == true,
                    _ => false
                };
            }
            catch (JsonException) { return false; }
        }

        private IEnumerable<(string Field, JsonElement Value)> Fields(NoteData note)
        {
            if (_checklist)
            {
                yield return ("title", JsonSerializer.SerializeToElement(Normalize(note.Title), Json));
                yield return ("items", JsonSerializer.SerializeToElement(note.Items ?? new(), Json));
            }
            yield return ("color", JsonSerializer.SerializeToElement(note.Color ?? "", Json));
            yield return ("ink", JsonSerializer.SerializeToElement(note.Ink, Json));
            yield return ("attachments", JsonSerializer.SerializeToElement(note.Attachments, Json));
            yield return ("sourceTitle", JsonSerializer.SerializeToElement(note.SourceTitle, Json));
            yield return ("sourceApplication", JsonSerializer.SerializeToElement(note.SourceApplication, Json));
            yield return ("sourceUrl", JsonSerializer.SerializeToElement(note.SourceUrl, Json));
        }

        private bool IsBullet(LiveAtomId anchor) => _bullets.TryGetValue(anchor, out var bullet) && bullet.Enabled;

        private static IEnumerable<LiveAtomId> BulletAnchors(Scalar[] body, LiveAtomId[] ids, List<int>? bullets)
        {
            if (bullets == null || bullets.Count == 0) yield break;
            var marked = bullets.ToHashSet();
            if (marked.Contains(0)) yield return Start;
            int paragraph = 0;
            for (int i = 0; i < body.Length; i++)
                if (body[i].Text == "\n" && marked.Contains(++paragraph)) yield return ids[i];
        }

        private static LiveAtomRange[] Compress(IEnumerable<LiveAtomId> ids)
        {
            var ranges = new List<LiveAtomRange>();
            foreach (var id in ids)
            {
                if (ranges.Count > 0 && ranges[^1].Start with { Index = ranges[^1].Start.Index + ranges[^1].Length } == id)
                    ranges[^1] = ranges[^1] with { Length = ranges[^1].Length + 1 };
                else ranges.Add(new(id, 1));
            }
            return ranges.ToArray();
        }

        private static string Normalize(string? text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

        private readonly record struct Scalar(string Text, int Style);

        private static Scalar[] Scalars(string? text, List<BoldSpan>? bold = null, List<StyledSpan>? styled = null)
        {
            text ??= "";
            int[]? flags = bold == null && styled == null ? null : new int[text.Length];
            if (bold != null)
                foreach (var span in bold) Set(span.Start, span.Length, Bold);
            if (styled != null)
                foreach (var span in styled) Set(span.Start, span.Length, ((int)span.Style << 1) & AllStyles);
            var scalars = new List<Scalar>();
            for (int i = 0; i < text.Length;)
            {
                var rune = Rune.TryGetRuneAt(text, i, out var valid) ? valid : Rune.ReplacementChar;
                int width = rune.Utf16SequenceLength;
                if (rune.Value == '\r' && i + 1 < text.Length && text[i + 1] == '\n') width++;
                int style = flags == null ? 0 : flags[i] | flags[i + width - 1];
                scalars.Add(new(rune.Value == '\r' ? "\n" : rune.ToString(), style));
                i += width;
            }
            return scalars.ToArray();

            void Set(int start, int length, int flag)
            {
                int end = (int)Math.Clamp((long)start + length, 0, text.Length);
                for (int i = Math.Max(0, start); i < end; i++) flags![i] |= flag;
            }
        }

        private sealed class Atom(LiveAtomId id, Scalar scalar)
        {
            private (long, Guid)[]? _styles;
            public LiveAtomId Id { get; } = id;
            public string Text { get; } = scalar.Text;
            public int Style { get; private set; } = scalar.Style;
            public bool Deleted { get; set; }
            public List<Atom> Children { get; } = new();
            public Atom? Next { get; set; }

            public void SetStyle(int flag, bool enabled, (long, Guid) stamp)
            {
                if (stamp.CompareTo((Id.Counter, Id.Writer)) <= 0) return;
                _styles ??= new (long, Guid)[4];
                int index = System.Numerics.BitOperations.TrailingZeroCount((uint)flag);
                if (stamp.CompareTo(_styles[index]) <= 0) return;
                _styles[index] = stamp;
                Style = enabled ? Style | flag : Style & ~flag;
            }
        }

        private sealed class Sequence
        {
            private readonly Atom _root = new(Start, new("", 0));
            public Dictionary<LiveAtomId, Atom> Atoms { get; } = new();
            public bool Contains(LiveAtomId id) => id == Start || Atoms.ContainsKey(id);
            public bool Contains(LiveAtomRange range)
            {
                for (int i = 0; i < range.Length; i++)
                    if (!Contains(range.Start with { Index = range.Start.Index + i })) return false;
                return true;
            }

            public LiveAtomId[] Insert(LiveAtomId after, (long Counter, Guid Writer) stamp, Scalar[] run)
            {
                var ids = new LiveAtomId[run.Length];
                var parent = after == Start ? _root : Atoms[after];
                for (int i = 0; i < run.Length; i++)
                {
                    var id = new LiveAtomId(stamp.Counter, stamp.Writer, i);
                    var atom = new Atom(id, run[i]);
                    Atoms.Add(id, atom);
                    ids[i] = id;
                    if (i == 0)
                    {
                        parent.Children.Add(atom);
                        parent.Children.Sort((left, right) =>
                            (left.Id.Counter, left.Id.Writer).CompareTo((right.Id.Counter, right.Id.Writer)));
                    }
                    else parent.Next = atom;
                    parent = atom;
                }
                return ids;
            }

            public IEnumerable<Atom> Visible()
            {
                var stack = new Stack<Atom>();
                stack.Push(_root);
                while (stack.TryPop(out var atom))
                {
                    if (atom != _root && !atom.Deleted) yield return atom;
                    if (atom.Next != null) stack.Push(atom.Next);
                    foreach (var child in atom.Children) stack.Push(child);
                }
            }
        }
    }
}
