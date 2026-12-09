using System.Windows;

namespace StickyEdge
{
    public partial class TextNoteWindow : NoteWindow
    {
        public TextNoteWindow(NoteData note) : base(note)
        {
            InitializeComponent();
            Body.Text = note.Text;
            Body.TextChanged += (_, _) => { Note.Text = Body.Text; App.SaveSoon(); };
            Body.FontSize = Store.ClampFontSize(Note.FontSize); Body.FontWeight = Note.Bold ? FontWeights.Bold : FontWeights.Normal;
            WireHeader(Header, TitleBox, PinButton, ColorButton, OpacityButton, DeleteButton);
            WireFormatting(BoldButton, FontSizeBox);
        }

        protected override void ApplyFormatting()
        {
            Body.FontSize = Store.ClampFontSize(Note.FontSize);
            Body.FontWeight = Note.Bold ? FontWeights.Bold : FontWeights.Normal;
        }
    }
}
