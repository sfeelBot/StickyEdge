using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StickyEdge
{
    public static class NoteColors
    {
        // Pastel placeholders; Task 6 retunes the look.
        public static readonly string[] All = { "#FFF3A6", "#FFC9C9", "#C9F0C9", "#C9E2FF", "#E6D4FF" };

        // Unknown/empty stored values fall back to the first color instead of throwing.
        public static int IndexOf(string color) => Math.Max(0, Array.IndexOf(All, color));
    }

    // Shared chrome for note windows: color, pin, delete, drag, persistence of Y/Pinned.
    public abstract class NoteWindow : EdgeWindow
    {
        public const double NoteWidth = 260;

        protected NoteData Note { get; }
        private Button? _pin;

        protected NoteWindow(NoteData note) : base(NoteWidth, note.Y)
        {
            Note = note;
            Note.Color = NoteColors.All[NoteColors.IndexOf(note.Color)];
            ApplyColor();
            if (note.Pinned) TogglePin();
            LayoutChanged += (_, _) =>
            {
                Note.Y = Y;
                Note.Pinned = Pinned;
                UpdatePinLook();
                App.SaveSoon();
            };
        }

        protected void WireHeader(FrameworkElement header, Button pin, Button color, Button delete)
        {
            AttachDragHandle(header);
            _pin = pin;
            AttachPinButton(pin);
            UpdatePinLook();
            color.Click += (_, _) =>
            {
                Note.Color = NoteColors.All[(NoteColors.IndexOf(Note.Color) + 1) % NoteColors.All.Length];
                ApplyColor();
                App.SaveSoon();
            };
            delete.Click += (_, _) =>
            {
                if (MessageBox.Show(this, "이 메모를 삭제할까요?", "StickyEdge",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                App.RemoveNote(Note.Id);
                Close();
            };
        }

        private void ApplyColor()
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Note.Color));
            Resources["StripBrush"] = brush;
            Resources["PanelBackground"] = brush;
        }

        private void UpdatePinLook()
        {
            if (_pin != null) _pin.Opacity = Pinned ? 1.0 : 0.4;
        }
    }
}
