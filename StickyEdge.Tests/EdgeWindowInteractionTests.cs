using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Xunit;

namespace StickyEdge.Tests
{
    public sealed class EdgeWindowInteractionTests(EdgeWindowInteractionTests.WpfFixture wpf)
        : IClassFixture<EdgeWindowInteractionTests.WpfFixture>
    {
        [Fact]
        public void IncomingDeletionWaitsForTheNoteToolAndRechecksTheLocalEdit()
        {
            RunInSta(() =>
            {
                const BindingFlags privateStatic = BindingFlags.NonPublic | BindingFlags.Static;
                var stateField = typeof(App).GetField("_state", privateStatic)!;
                var receive = typeof(App).GetMethod("ReceiveRevision", privateStatic)!;
                const BindingFlags privateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
                var withNoteOpen = typeof(NoteWindow).GetMethod("WithNoteOpen", privateInstance)!;
                string folder = Path.Combine(Path.GetTempPath(), "StickyEdge-test-share");
                var note = new NoteData { Id = Guid.NewGuid().ToString("N"), UpdatedAt = DateTimeOffset.UtcNow };
                note.SyncedVersion = note.UpdatedAt;
                var local = NoteFolderSync.Snapshot(note);
                var deleted = new NoteRevision(note.Id, note.UpdatedAt.AddSeconds(1), null);
                var state = new AppState { Notes = [note], SyncFolder = folder };
                var window = new TextNoteWindow(note);
                var previousState = stateField.GetValue(null);
                stateField.SetValue(null, state);
                try
                {
                    bool Receive() => (bool)receive.Invoke(null, [folder, deleted, local])!;
                    withNoteOpen.Invoke(window, [new Action(() => Assert.False(Receive()))]);
                    Assert.Same(note, Assert.Single(state.Notes));

                    note.UpdatedAt = note.UpdatedAt.AddSeconds(2);
                    Assert.False(Receive());
                    Assert.Equal(SyncDecision.Conflict, NoteFolderSync.Decide(NoteFolderSync.Snapshot(note), deleted));
                }
                finally
                {
                    stateField.SetValue(null, previousState);
                    window.ForceClose();
                }
            });
        }

        [Fact]
        public void UnterminatedCompositionDoesNotStopSavingPersonalNoteEdits()
        {
            RunInSta(() =>
            {
                var text = new NoteData { Personal = true };
                var checklist = new NoteData { Kind = "check", Personal = true, Items = [new()] };
                var textWindow = new TextNoteWindow(text);
                var checklistWindow = new ChecklistWindow(checklist);
                string path = Path.Combine(Path.GetTempPath(), $"StickyEdge-{Guid.NewGuid():N}.json");
                try
                {
                    var title = Assert.IsType<TextBox>(textWindow.FindName("TitleBox"));
                    var body = Assert.IsType<BoldTextBox>(textWindow.FindName("Body"));
                    var items = Assert.IsType<StackPanel>(checklistWindow.FindName("ItemsHost"));
                    var row = Assert.IsType<DockPanel>(Assert.Single(items.Children));
                    var itemEditor = Assert.IsType<BoldTextBox>(row.Children[2]);

                    StartComposition(textWindow, title);
                    title.Text = "edited title";
                    StartComposition(textWindow, body);
                    body.AppendText("edited body");
                    StartComposition(checklistWindow, itemEditor);
                    itemEditor.AppendText("edited item");

                    var store = new Store(path);
                    store.Save(new AppState { Notes = [text, checklist] });
                    var saved = store.Load().Notes;
                    Assert.Equal("edited title", saved[0].Title);
                    Assert.Equal("edited body", saved[0].Text);
                    Assert.Equal("edited item", Assert.Single(saved[1].Items).Text);
                }
                finally
                {
                    textWindow.ForceClose();
                    checklistWindow.ForceClose();
                    File.Delete(path);
                }
            });
        }

        private static void StartComposition(NoteWindow window, UIElement editor) =>
            window.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice,
                new TextComposition(InputManager.Current, editor, ""))
            {
                RoutedEvent = TextCompositionManager.PreviewTextInputStartEvent,
                Source = editor
            });

        [Fact]
        public void ClockRestoresLabeledRowsAndRemovesOnlyTheClickedCity()
        {
            RunInSta(() =>
            {
                string path = Path.Combine(Path.GetTempPath(), $"StickyEdge-{Guid.NewGuid():N}.json");
                try
                {
                    var store = new Store(path);
                    store.Save(new AppState
                    {
                        Clock = new ClockData
                        {
                            ZoneIds = ["Singapore Standard Time|싱가포르", "Singapore Standard Time|쿠알라룸푸르"]
                        }
                    });
                    var data = store.Load().Clock;
                    var window = new ClockWindow(data);
                    try
                    {
                        var host = Assert.IsType<StackPanel>(window.FindName("ZonesHost"));
                        Assert.Equal(2, host.Children.Count);
                        var second = Assert.IsType<DockPanel>(host.Children[1]);
                        Assert.Equal("쿠알라룸푸르", Assert.IsType<TextBlock>(second.Children[2]).Text);
                        Click(Assert.IsType<Button>(second.Children[0]));
                        Assert.Equal("Singapore Standard Time|싱가포르", Assert.Single(data.ZoneIds));
                        Assert.Single(host.Children);
                    }
                    finally { window.ForceClose(); }
                }
                finally { File.Delete(path); }
            });
        }

        [Theory]
        [InlineData("kuala", "Singapore Standard Time|쿠알라룸푸르")]
        [InlineData("서울", null)]
        public void ClockAddsFirstMatchingCityWithoutSelection(string query, string? expected)
        {
            RunInSta(() =>
            {
                var data = new ClockData { ZoneIds = ["Korea Standard Time", "Singapore Standard Time|싱가포르"] };
                var window = new ClockWindow(data);
                try
                {
                    var search = Assert.IsType<TextBox>(window.FindName("CitySearch"));
                    search.Text = query;
                    search.CaretIndex = 1;
                    var results = Assert.IsType<ListBox>(window.FindName("CityResults"));
                    if (expected == null) Assert.Empty(results.Items);
                    else Assert.Single(results.Items);
                    Click(Assert.IsType<Button>(window.FindName("AddButton")));
                    // A successful add clears the box, so a second Enter cannot add another city.
                    Assert.Equal(expected == null ? query : "", search.Text);
                    if (expected == null) Assert.Equal(2, data.ZoneIds.Count);
                    else Assert.Contains(expected, data.ZoneIds);
                }
                finally { window.ForceClose(); }
            });
        }

        [Theory]
        [InlineData(false, "Eastern Standard Time|뉴욕")]
        [InlineData(true, "Alaskan Standard Time|앵커리지")]
        public void ClockKeyboardAddsTheFirstOrHighlightedCity(bool moveSelection, string expected)
        {
            RunInSta(() =>
            {
                var data = new ClockData { ZoneIds = [] };
                var window = new ClockWindow(data);
                try
                {
                    var search = Assert.IsType<TextBox>(window.FindName("CitySearch"));
                    var source = new TestPresentationSource();
                    search.Text = moveSelection ? "United States" : "newyork";
                    if (moveSelection)
                    {
                        Press(Key.Down);
                        Press(Key.Down);
                        Press(Key.Down);
                        Press(Key.Up);
                    }
                    Press(Key.Enter);
                    Assert.Equal(expected, Assert.Single(data.ZoneIds));

                    void Press(Key key)
                    {
                        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
                        {
                            RoutedEvent = Keyboard.PreviewKeyDownEvent
                        };
                        search.RaiseEvent(args);
                        Assert.True(args.Handled);
                    }
                }
                finally { window.ForceClose(); }
            });
        }

        private sealed class TestPresentationSource : PresentationSource
        {
            public override Visual? RootVisual { get; set; }
            public override bool IsDisposed => false;
            protected override CompositionTarget? GetCompositionTargetCore() => null;
        }

        [Theory]
        [InlineData("00:60", false)]
        [InlineData("01:23", true)]
        public void TimerStartUsesTheDurationInput(string input, bool valid)
        {
            RunInSta(() =>
            {
                var data = new TimerData { Seconds = 300 };
                var window = new TimerWindow(data);
                try
                {
                    Assert.IsType<TextBox>(window.FindName("DurationBox")).Text = input;
                    var start = Assert.IsType<Button>(window.FindName("StartButton"));
                    Click(start);
                    Assert.Equal(valid ? "일시정지" : "시작", start.Content);
                    Assert.Equal(valid ? 83 : 300, data.Seconds);
                    Assert.Equal(valid ? Visibility.Collapsed : Visibility.Visible,
                        Assert.IsType<TextBlock>(window.FindName("DurationError")).Visibility);
                }
                finally { window.ForceClose(); }
            });
        }

        [Fact]
        public void BoldTextKeepsBulletOnTheRightLineAfterASoftBreak()
        {
            RunInSta(() =>
            {
                var editor = new BoldTextBox();
                editor.Document.Blocks.Clear();
                var first = new Paragraph(new Run("first"));
                first.Inlines.Add(new LineBreak());
                first.Inlines.Add(new Run("continuation"));
                editor.Document.Blocks.Add(first);
                editor.Document.Blocks.Add(new List(new ListItem(new Paragraph(new Run("bullet")))));

                var saved = editor.ReadContent();
                Assert.Equal("first\r\ncontinuation\r\nbullet", saved.Text);
                Assert.Equal(2, Assert.Single(saved.Bullets));
                editor.LoadText(saved.Text, saved.Bold, saved.Styles, saved.Bullets);
                Assert.Equal(saved.Bullets, editor.ReadContent().Bullets);
            });
        }

        private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        [Fact]
        public void LiveRichTextPatchKeepsMultilineSelectionAndStartsFreshUndo()
        {
            RunInSta(() =>
            {
                var editor = new BoldTextBox();
                var window = new Window { Content = editor, ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    editor.LoadText("ab\n한😀");
                    window.Show();
                    var top = Assert.IsType<Paragraph>(editor.Document.Blocks.FirstBlock);
                    var bottom = Assert.IsType<Paragraph>(editor.Document.Blocks.LastBlock);
                    var topRun = Assert.IsType<Run>(top.Inlines.FirstInline);
                    var end = Assert.IsType<Run>(bottom.Inlines.LastInline);
                    end.Text = "한😀!";
                    Assert.True(editor.CanUndo);
                    editor.Selection.Select(topRun.ContentStart.GetPositionAtOffset(1), end.ContentStart.GetPositionAtOffset(3));
                    editor.PatchText("aXb\n한😀!", null, null, null, offset => offset > 1 ? offset + 1 : offset);
                    Assert.Equal("Xb\r\n한😀", editor.Selection.Text);
                    Assert.False(editor.CanUndo);
                    editor.BeginChange();
                    try { editor.Selection.Text = "local"; }
                    finally { editor.EndChange(); }
                    Assert.True(editor.CanUndo);
                    editor.Undo();
                    Assert.Equal("aXb\r\n한😀!", editor.ReadText().Text);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void HeaderClickResumesInterruptedSlide()
        {
            RunInSta(() =>
            {
                var handle = new Border();
                var window = new TestWindow();
                window.AttachHandle(handle);
                window.Show();
                window.BeginSlide();

                var slide = Assert.IsType<TranslateTransform>(window.Panel.RenderTransform);
                StartInterruptedSlide(slide);
                RaiseMouseButton(handle, UIElement.MouseLeftButtonDownEvent);
                Assert.False(slide.HasAnimatedProperties);
                handle.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
                {
                    RoutedEvent = Mouse.LostMouseCaptureEvent
                });

                AssertMotionResumed(window, slide);
                window.ForceClose();
            });
        }

        [Fact]
        public void ResizeClickResumesInterruptedSlide()
        {
            RunInSta(() =>
            {
                var window = new TestWindow();
                var grip = window.AttachResizeGrip();
                window.Show();
                window.BeginSlide();

                var slide = Assert.IsType<TranslateTransform>(window.Panel.RenderTransform);
                StartInterruptedSlide(slide);
                grip.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                Assert.False(slide.HasAnimatedProperties);
                grip.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });

                AssertMotionResumed(window, slide);
                window.ForceClose();
            });
        }

        private static void StartInterruptedSlide(TranslateTransform slide)
        {
            slide.BeginAnimation(TranslateTransform.XProperty, null);
            double partialOffset = slide.X + 100;
            slide.X = partialOffset;
            slide.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(partialOffset, partialOffset, TimeSpan.FromMinutes(1)));
        }

        private static void AssertMotionResumed(TestWindow window, TranslateTransform slide)
        {
            bool reachedTarget = Math.Abs(window.Left + slide.X - window.X) < 0.5;
            Assert.True(slide.HasAnimatedProperties || reachedTarget);
        }

        private static void RaiseMouseButton(UIElement target, RoutedEvent routedEvent)
        {
            target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = routedEvent
            });
        }

        private void RunInSta(Action action) => wpf.Invoke(action);

        public sealed class WpfFixture : IDisposable
        {
            private readonly Thread _thread;
            private readonly Application _app;

            public WpfFixture()
            {
                var ready = new TaskCompletionSource<Application>();
                _thread = new Thread(() =>
                {
                    try
                    {
                        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        app.Resources.MergedDictionaries.Add(new ResourceDictionary
                        {
                            Source = new Uri("pack://application:,,,/StickyEdge;component/Theme.xaml")
                        });
                        ready.SetResult(app);
                        app.Run();
                    }
                    catch (Exception ex) when (!ready.Task.IsCompleted) { ready.SetException(ex); }
                }) { IsBackground = true };
                _thread.SetApartmentState(ApartmentState.STA);
                _thread.Start();
                _app = ready.Task.GetAwaiter().GetResult();
            }

            public void Invoke(Action action) => _app.Dispatcher.Invoke(action);

            public void Dispose()
            {
                _app.Dispatcher.Invoke(_app.Shutdown);
                _thread.Join();
            }
        }

        private sealed class TestWindow : EdgeWindow
        {
            public TestWindow() : base(280, 500, 100)
            {
                Resources["NoteResizeGrip"] = new Style(typeof(Thumb));
            }

            public void AttachHandle(UIElement handle)
            {
                AttachDragHandle(handle);
                ((System.Windows.Controls.Panel)Panel).Children.Add(handle);
            }

            public Thumb AttachResizeGrip()
            {
                EnableNoteResize(null, (_, _) => { });
                return FindGrip(Panel) ?? throw new InvalidOperationException("Resize grip was not created.");
            }

            public void BeginSlide() => RevealForEditing();

            private static Thumb? FindGrip(DependencyObject parent)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                {
                    var child = VisualTreeHelper.GetChild(parent, i);
                    if (child is Thumb grip) return grip;
                    var nested = FindGrip(child);
                    if (nested != null) return nested;
                }
                return null;
            }
        }
    }
}
