using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace StickyEdge
{
    public static class NoteColors
    {
        // Stored in state.json by exact string: changing a value remaps existing notes to index 0.
        // Ink #1F1F1F on these: 14.6 / 11.3 / 13.2 / 12.4 / 12.0 : 1 (WCAG AA needs 4.5).
        public static readonly string[] All = { "#FFF3A6", "#FFC9C9", "#C9F0C9", "#C9E2FF", "#E6D4FF" };

        // Saturated shade of each color for the 12px strip, so strips read on any wallpaper.
        public static readonly string[] Strips = { "#C99A00", "#D9534F", "#3E9A55", "#3B7DD8", "#8A5CD6" };
        public static readonly string[] DarkPaper = { "#393421", "#3E2C30", "#26392F", "#283746", "#362E43" };

        // Unknown/empty stored values fall back to the first color instead of throwing.
        public static int IndexOf(string color) => Math.Max(0, Array.IndexOf(All, color));
    }

    // Shared chrome for note windows: color, pin, delete, drag, persistence of position.
    public abstract class NoteWindow : EdgeWindow
    {
        public const double NoteWidth = 260;

        protected NoteData Note { get; private set; }
        internal NoteData Entry => Note;
        protected virtual IInputElement? Editor => null;
        private Panel? _mediaHost;
        private TextBlock? _editingStatus;
        private TextBlock? _liveStatus;
        private TextBox? _title;
        private Button? _colorButton;
        private TextComposition? _composition;
        private IInputElement? _compositionEditor;
        private readonly DispatcherTimer _compositionTimeout = new() { Interval = TimeSpan.FromSeconds(3) };
        protected bool ApplyingLive { get; private set; }
        protected bool LiveReadOnly { get; private set; }
        internal bool IsComposing => _composition != null;
        private long? _lastEdit;
        internal bool IsEditing => IsActive && _lastEdit is long last &&
            Stopwatch.GetElapsedTime(last) < TimeSpan.FromSeconds(6);
        private bool _toolOpen;
        internal bool IsToolOpen => _toolOpen;
        protected override bool KeepShown => _toolOpen;

        protected NoteWindow(NoteData note, double? defaultHeight = null)
            : base(note.Width is double width && double.IsFinite(width) ? Math.Max(MinimumNoteWidth, width) : NoteWidth,
                note.X, note.Y, note.Side, note.MonitorName)
        {
            Note = note;
            Deactivated += (_, _) => _lastEdit = null;
            _compositionTimeout.Tick += (_, _) => FinishComposition();
            Closed += (_, _) => _compositionTimeout.Stop();
            PreviewKeyDown += (_, e) =>
            {
                if (!LiveReadOnly && e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && ClipboardHasOnlyImage())
                {
                    PasteImage();
                    e.Handled = true;
                    return;
                }
                e.Handled = App.HandleNoteShortcut(this, e);
            };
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

        internal void FocusNote()
        {
            RevealForEditing();
            if (Editor != null) Keyboard.Focus(Editor);
        }

        internal void MarkEditing() => _lastEdit = Stopwatch.GetTimestamp();

        protected void WireEditingStatus(TextBlock status) => _editingStatus = status;

        internal void SetEditors(string[] names)
        {
            if (_editingStatus == null) return;
            _editingStatus.Text = names.Length == 0 ? "" : string.Join(", ", names) + "님이 편집 중";
            _editingStatus.Visibility = names.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        internal void SetLiveNotice(string? message, bool readOnly)
        {
            LiveReadOnly = readOnly;
            if (_liveStatus != null)
            {
                _liveStatus.Text = message ?? "";
                _liveStatus.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
            }
            if (_title != null) _title.IsReadOnly = readOnly;
            if (_colorButton != null) _colorButton.IsEnabled = !readOnly;
            SetBodyReadOnly(readOnly);
        }

        protected virtual void SetBodyReadOnly(bool readOnly) { }
        protected virtual void RenderBody(NoteData previous, LiveNoteView? from, LiveNoteView to) { }

        internal void UsePersonalCopy(NoteData copy)
        {
            copy.Items = Note.Items; // Open checklist rows retain their item references.
            Note = copy;
            SetLiveNotice(null, false);
            SetEditors([]);
        }

        internal void RenderLive(LiveNoteView? from, LiveNoteView to)
        {
            var previous = NoteFolderSync.Snapshot(Note).Content!;
            var content = to.Content;
            ApplyingLive = true;
            try
            {
                NoteFolderSync.Apply(Note, content);
                if (_title is { } title && title.Text != Note.Title)
                {
                    int Map(int offset) => from == null ? Math.Min(offset, Note.Title.Length) :
                        LiveNoteView.MapOffset(from, to, offset, title: true);
                    int start = Map(title.SelectionStart);
                    int end = Map(title.SelectionStart + title.SelectionLength);
                    double horizontal = title.HorizontalOffset;
                    bool undo = title.IsUndoEnabled;
                    title.IsUndoEnabled = false;
                    try
                    {
                        title.Text = Note.Title;
                        title.Select(Math.Min(start, end), Math.Abs(end - start));
                        title.ScrollToHorizontalOffset(horizontal);
                    }
                    finally { title.IsUndoEnabled = undo; }
                }
                RenderBody(previous, from, to);
                if (previous.Color != Note.Color) ApplyColor();
                if (previous.SourceTitle != Note.SourceTitle || previous.SourceApplication != Note.SourceApplication ||
                    previous.SourceUrl != Note.SourceUrl || !BytesEqual(previous.Ink, Note.Ink) ||
                    !(previous.Attachments ?? []).SequenceEqual(Note.Attachments ?? [], AttachmentComparer.Instance))
                    RefreshMedia();
            }
            finally { ApplyingLive = false; }
        }

        private static bool BytesEqual(byte[]? first, byte[]? second) =>
            first.AsSpan().SequenceEqual(second);

        private sealed class AttachmentComparer : System.Collections.Generic.IEqualityComparer<NoteAttachment>
        {
            public static readonly AttachmentComparer Instance = new();
            public bool Equals(NoteAttachment? x, NoteAttachment? y) =>
                x == y || x != null && y != null && x.Name == y.Name && BytesEqual(x.Png, y.Png);
            public int GetHashCode(NoteAttachment item) => item.Name.GetHashCode();
        }

        internal void CompleteComposition()
        {
            if (_composition is not { } composition) return;
            try { TextCompositionManager.CompleteComposition(composition); }
            catch (ArgumentException) { /* Input has already completed and its dispatcher callback is pending. */ }
            FinishComposition();
        }

        private void FinishComposition()
        {
            if (_composition == null) return;
            _compositionTimeout.Stop();
            _composition = null;
            _compositionEditor = null;
            App.FinishLiveComposition(Note);
        }

        private void DeferCompositionEnd(TextComposition composition)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (ReferenceEquals(_composition, composition)) FinishComposition();
            }));
        }

        // The title box takes its own clicks, so a drag never starts from it; its focus keeps the note shown.
        protected void WireHeader(FrameworkElement header, TextBox title, Button pin, Button color, Button opacity, Button close)
        {
            _title = title;
            _colorButton = color;
            AttachDragHandle(header);
            AttachPinButton(pin);
            AttachOpacityButton(opacity);
            title.Text = Note.Title;
            title.TextChanged += (_, _) =>
            {
                if (ApplyingLive || LiveReadOnly) return;
                Note.Title = title.Text;
                App.NoteChanged(Note);
            };
            if (header.Parent is DockPanel parent)
            {
                _liveStatus = new TextBlock
                {
                    Margin = new Thickness(12, 4, 10, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed
                };
                _liveStatus.SetResourceReference(ForegroundProperty, "InkMutedBrush");
                DockPanel.SetDock(_liveStatus, Dock.Top);
                parent.Children.Insert(1, _liveStatus);
            }
            void CompositionStarted(object sender, TextCompositionEventArgs e)
            {
                var editor = e.OriginalSource as IInputElement;
                if (editor is not TextBox and not BoldTextBox) editor = Keyboard.FocusedElement;
                if (editor is not TextBox and not BoldTextBox) return;
                _composition = e.TextComposition;
                _compositionEditor = editor;
                _compositionTimeout.Stop();
                _compositionTimeout.Start();
            }
            AddHandler(TextCompositionManager.PreviewTextInputStartEvent, new TextCompositionEventHandler(CompositionStarted), true);
            AddHandler(TextCompositionManager.PreviewTextInputUpdateEvent, new TextCompositionEventHandler(CompositionStarted), true);
            AddHandler(TextCompositionManager.PreviewTextInputEvent, new TextCompositionEventHandler((_, e) =>
            {
                if (ReferenceEquals(_composition, e.TextComposition)) DeferCompositionEnd(e.TextComposition);
            }), true);
            AddHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
            {
                if (_composition is { } composition && e.OldFocus == _compositionEditor) DeferCompositionEnd(composition);
            }), true);
            color.Click += (_, _) =>
            {
                Note.Color = NoteColors.All[(NoteColors.IndexOf(Note.Color) + 1) % NoteColors.All.Length];
                ApplyColor();
                App.NoteChanged(Note);
            };
            close.Click += (_, _) => App.CloseNote(this);
            var menu = new ContextMenu();
            AddAction(menu, "새 글 메모", () => App.AddNote("text"), "Ctrl+N");
            AddAction(menu, "메모 모아보기", () => App.ShowNotes(), "Ctrl+H");
            AddAction(menu, "메모 복사", () => App.CopyNote(Note, this));
            AddAction(menu, "메모 파일로 내보내기", () => WithNoteOpen(() => NoteExport.Save(Note, this)));
            menu.Items.Add(new Separator());
            AddAction(menu, "이미지 추가", () => WithNoteOpen(() =>
            {
                if (LiveReadOnly) return;
                if (NoteMedia.PickImage(this) is NoteAttachment attachment) AddImage(attachment);
            }));
            AddAction(menu, "클립보드 이미지 붙여넣기", PasteImage);
            AddAction(menu, "손글씨", EditInk);
            AddAction(menu, "출처 링크 편집", () => WithNoteOpen(() =>
            {
                if (LiveReadOnly) return;
                if (!NoteMedia.EditSource(this, Note.SourceUrl, out var url)) return;
                Note.SourceUrl = url;
                if (url != null) Note.SourceTitle ??= new Uri(url).Host;
                RefreshMedia();
                App.NoteChanged(Note);
            }));
            menu.Items.Add(new Separator());
            AddAction(menu, "메모 닫기", () => App.CloseNote(this), "Ctrl+W");
            AddAction(menu, "메모 삭제", () => App.DeleteNote(Note, this), "Ctrl+D");
            header.ContextMenu = menu;
        }

        protected void WireMedia(Panel host)
        {
            _mediaHost = host;
            RefreshMedia();
        }

        private void RefreshMedia()
        {
            if (_mediaHost == null) return;
            _mediaHost.Children.Clear();
            if (Note.SourceTitle is { Length: > 0 } source)
            {
                var button = new Button { Content = "출처 열기", ToolTip = Note.SourceUrl ?? source, Margin = new Thickness(0, 0, 4, 4) };
                button.IsEnabled = Note.SourceUrl != null || Note.SourceApplication != null;
                button.Click += (_, _) => OpenSource();
                _mediaHost.Children.Add(button);
            }
            foreach (var attachment in Note.Attachments ?? Enumerable.Empty<NoteAttachment>())
            {
                if (NoteMedia.Decode(attachment.Png) is not ImageSource image) continue;
                var preview = new Button
                {
                    Width = 44, Height = 34, Padding = new Thickness(2), Margin = new Thickness(0, 0, 4, 4),
                    Content = new Image { Source = image, Stretch = Stretch.Uniform }, ToolTip = attachment.Name
                };
                System.Windows.Automation.AutomationProperties.SetName(preview, attachment.Name);
                preview.Click += (_, _) => WithNoteOpen(() => NoteMedia.Preview(this, attachment));
                var menu = new ContextMenu();
                AddAction(menu, "이미지 삭제", () =>
                {
                    if (LiveReadOnly) return;
                    Note.Attachments?.Remove(attachment);
                    RefreshMedia();
                    App.NoteChanged(Note);
                });
                preview.ContextMenu = menu;
                _mediaHost.Children.Add(preview);
            }
            if (Note.Ink?.Length > 0)
            {
                var ink = new Button { Content = "손글씨", Margin = new Thickness(0, 0, 4, 4) };
                ink.Click += (_, _) => EditInk();
                _mediaHost.Children.Add(ink);
            }
            _mediaHost.Visibility = _mediaHost.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OpenSource()
        {
            if (Uri.TryCreate(Note.SourceUrl, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
            {
                try { Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception)
                {
                    MessageBox.Show(this, "출처 링크를 열 수 없습니다.", "StickyEdge");
                }
            }
            else if (Note.SourceApplication != null && !SourceCapture.FocusSource(Note.SourceApplication, Note.SourceTitle))
                MessageBox.Show(this, "출처 창을 찾을 수 없습니다.", "StickyEdge");
        }

        private void WithNoteOpen(Action action)
        {
            _toolOpen = true;
            try { action(); }
            finally { _toolOpen = false; HideSoon(); }
        }

        private void EditInk() => WithNoteOpen(() =>
        {
            if (LiveReadOnly) return;
            if (!NoteMedia.EditInk(this, Note.Ink, out var strokes)) return;
            Note.Ink = strokes;
            RefreshMedia();
            App.NoteChanged(Note);
        });

        private void AddImage(NoteAttachment attachment)
        {
            if (LiveReadOnly) return;
            Note.Attachments ??= new();
            Note.Attachments.Add(attachment);
            RefreshMedia();
            App.NoteChanged(Note);
        }

        private static bool ClipboardHasOnlyImage()
        {
            try { return Clipboard.ContainsImage() && !Clipboard.ContainsText(); }
            catch (ExternalException) { return false; }
        }

        private void PasteImage()
        {
            try
            {
                if (Clipboard.GetImage() is System.Windows.Media.Imaging.BitmapSource bitmap)
                    AddImage(NoteMedia.Encode("붙여넣은 이미지", bitmap));
            }
            catch (ExternalException) { MessageBox.Show(this, "클립보드를 사용할 수 없습니다.", "StickyEdge"); }
        }

        protected static void AddAction(ContextMenu menu, string label, Action action, string shortcut = "")
        {
            var item = new MenuItem
            {
                Header = label,
                InputGestureText = shortcut
            };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        internal void ApplyColor()
        {
            int index = NoteColors.IndexOf(Note.Color);
            Resources["PanelBackground"] = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(App.DarkTheme ? NoteColors.DarkPaper[index] : NoteColors.All[index]));
            Resources["StripBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(NoteColors.Strips[index]));
        }
    }
}
