using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StickyEdge
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            new TestEdgeWindow().Show(); // TEMP: replaced in Task 4
        }
    }

    // TEMP: replaced in Task 4
    internal sealed class TestEdgeWindow : EdgeWindow
    {
        public TestEdgeWindow() : base(260, 200)
        {
            var title = new Border { Height = 24, Background = Brushes.Goldenrod, Child = new TextBlock { Text = " drag" } };
            var pin = new Button { Content = "pin" };
            AttachPinButton(pin);
            var stack = new StackPanel();
            stack.Children.Add(title);
            stack.Children.Add(pin);
            stack.Children.Add(new TextBox { Height = 120, AcceptsReturn = true });
            Content = stack;
            AttachDragHandle(title);
        }
    }
}
