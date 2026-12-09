namespace StickyEdge
{
    public partial class TextNoteWindow : NoteWindow
    {
        public TextNoteWindow(NoteData note) : base(note, defaultHeight: 220)
        {
            InitializeComponent();
            Body.LoadText(note.Text, note.BoldSpans);
            Body.TextChanged += (_, _) =>
            {
                (Note.Text, Note.BoldSpans) = Body.ReadText();
                App.SaveSoon();
            };
            WireHeader(Header, TitleBox, PinButton, ColorButton, OpacityButton, DeleteButton);
        }
    }
}
