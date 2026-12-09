namespace StickyEdge
{
    public partial class TextNoteWindow : NoteWindow
    {
        public TextNoteWindow(NoteData note) : base(note)
        {
            InitializeComponent();
            Body.Text = note.Text;
            Body.TextChanged += (_, _) => { Note.Text = Body.Text; App.SaveSoon(); };
            WireHeader(Header, TitleBox, PinButton, ColorButton, OpacityButton, DeleteButton);
        }
    }
}
