using System;
using System.Linq;

namespace StickyEdge
{
    public partial class TextNoteWindow : NoteWindow
    {
        protected override System.Windows.IInputElement Editor => Body;

        public TextNoteWindow(NoteData note) : base(note, defaultHeight: 220)
        {
            InitializeComponent();
            Body.LoadText(note.Text, note.BoldSpans, note.StyledSpans, note.BulletParagraphs);
            Body.TextChanged += (_, _) =>
            {
                if (ApplyingLive || LiveReadOnly) return;
                (Note.Text, Note.BoldSpans, Note.StyledSpans, Note.BulletParagraphs) = Body.ReadContent();
                App.NoteChanged(Note);
            };
            WireMedia(MediaHost);
            WireEditingStatus(EditingStatus);
            WireHeader(Header, TitleBox, PinButton, ColorButton, OpacityButton, CloseButton);
        }

        protected override void SetBodyReadOnly(bool readOnly) => Body.IsReadOnly = readOnly;

        protected override void RenderBody(NoteData previous, LiveNoteView? from, LiveNoteView to)
        {
            if (from?.SameBody(to) == true) return;
            if (previous.Text.ReplaceLineEndings("\n") == Note.Text &&
                (previous.BoldSpans ?? []).SequenceEqual(Note.BoldSpans ?? []) &&
                (previous.StyledSpans ?? []).SequenceEqual(Note.StyledSpans ?? []) &&
                (previous.BulletParagraphs ?? []).SequenceEqual(Note.BulletParagraphs ?? [])) return;
            Body.PatchText(Note.Text, Note.BoldSpans, Note.StyledSpans, Note.BulletParagraphs,
                offset => from == null ? Math.Min(offset, Note.Text.Length) : LiveNoteView.MapOffset(from, to, offset, title: false));
        }
    }
}
