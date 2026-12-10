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
                (Note.Text, Note.BoldSpans, Note.StyledSpans, Note.BulletParagraphs) = Body.ReadContent();
                App.NoteChanged(Note);
            };
            WireMedia(MediaHost);
            WireEditingStatus(EditingStatus);
            WireHeader(Header, TitleBox, PinButton, ColorButton, OpacityButton, CloseButton);
        }
    }
}
