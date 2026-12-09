using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Xunit;

namespace StickyEdge.Tests
{
    public sealed class EdgeWindowInteractionTests
    {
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

        private static void RunInSta(Action action)
        {
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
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
