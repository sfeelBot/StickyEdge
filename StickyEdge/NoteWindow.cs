using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StickyEdge
{
    public static class NoteColors
    {
        // Stored in state.json by exact string: changing a value remaps existing notes to index 0.
        // Ink #1F1F1F on these: 14.6 / 11.3 / 13.2 / 12.4 / 12.0 : 1 (WCAG AA needs 4.5).
        public static readonly string[] All = { "#FFF3A6", "#FFC9C9", "#C9F0C9", "#C9E2FF", "#E6D4FF" };

        // Saturated shade of each color for the 12px strip, so strips read on any wallpaper.
        public static readonly string[] Strips = { "#C99A00", "#D9534F", "#3E9A55", "#3B7DD8", "#8A5CD6" };

        // Unknown/empty stored values fall back to the first color instead of throwing.
        public static int IndexOf(string color) => Math.Max(0, Array.IndexOf(All, color));
    }

    // Shared chrome for note windows: color, pin, delete, drag, persistence of position.
    public abstract class NoteWindow : EdgeWindow
    {
        public const double NoteWidth = 260;

        protected NoteData Note { get; }

        protected NoteWindow(NoteData note, double? defaultHeight = null)
            : base(note.Width is double width && double.IsFinite(width) ? Math.Max(MinimumNoteWidth, width) : NoteWidth,
                note.X, note.Y, note.Side, note.MonitorName)
        {
            Note = note;
            Note.Color = NoteColors.All[NoteColors.IndexOf(note.Color)];
            ApplyColor();
            WindowOpacity = note.Opacity;
            EnableNoteResize(note.Height ?? defaultHeight, (width, height) =>
            {
                Note.Width = width;
                Note.Height = height;
            });
            if (note.Pinned) TogglePin();
            LayoutChanged += (_, _) =>
            {
                Note.Y = Y;
                Note.X = X;
                Note.Side = Side;
                Note.MonitorName = MonitorName;
                Note.Pinned = Pinned;
                Note.Opacity = WindowOpacity;
                App.SaveSoon();
            };
        }

        // The title box takes its own clicks, so a drag never starts from it; its focus keeps the note shown.
        protected void WireHeader(FrameworkElement header, TextBox title, Button pin, Button color, Button opacity, Button delete)
        {
            AttachDragHandle(header);
            AttachPinButton(pin);
            AttachOpacityButton(opacity);
            title.Text = Note.Title;
            title.TextChanged += (_, _) => { Note.Title = title.Text; App.SaveSoon(); };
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
                ForceClose();
            };
        }

        private void ApplyColor()
        {
            Resources["PanelBackground"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Note.Color));
            Resources["StripBrush"] = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(NoteColors.Strips[NoteColors.IndexOf(Note.Color)]));
        }
    }
}
