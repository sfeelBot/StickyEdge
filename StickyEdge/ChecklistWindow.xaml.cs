using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Linq;

namespace StickyEdge
{
    public partial class ChecklistWindow : NoteWindow
    {
        public ChecklistWindow(NoteData note) : base(note)
        {
            InitializeComponent();
            foreach (var item in note.Items) AddRow(item);
            NewItem.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || string.IsNullOrWhiteSpace(NewItem.Text)) return;
                var item = new CheckItem { Text = NewItem.Text.Trim() };
                Note.Items.Add(item);
                AddRow(item);
                NewItem.Clear();
                e.Handled = true;
                App.SaveSoon();
            };
            WireHeader(Header, TitleBox, PinButton, ColorButton, OpacityButton, DeleteButton);
            WireFormatting(BoldButton, FontSizeBox);
        }

        private void AddRow(CheckItem item)
        {
            var remove = new Button
            {
                Content = "", Style = (Style)FindResource("HeaderButton"), ToolTip = "항목 삭제",
                VerticalAlignment = VerticalAlignment.Top
            };
            System.Windows.Automation.AutomationProperties.SetName(remove, "항목 삭제");
            var check = new CheckBox
            {
                Content = new TextBlock { Text = item.Text, Style = (Style)FindResource("CheckItemText"), FontSize = Store.ClampFontSize(Note.FontSize), FontWeight = Note.Bold ? FontWeights.Bold : FontWeights.Normal },
                IsChecked = item.Done,
                Focusable = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            System.Windows.Automation.AutomationProperties.SetName(check, item.Text);
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(check);
            ItemsHost.Children.Add(row);

            RoutedEventHandler onCheck = (_, _) => { item.Done = check.IsChecked == true; App.SaveSoon(); };
            check.Checked += onCheck;
            check.Unchecked += onCheck;
            remove.Click += (_, _) =>
            {
                Note.Items.Remove(item);
                ItemsHost.Children.Remove(row);
                App.SaveSoon();
            };
        }

        protected override void ApplyFormatting()
        {
            foreach (var row in ItemsHost.Children.OfType<DockPanel>())
                if (row.Children.OfType<CheckBox>().FirstOrDefault()?.Content is TextBlock text)
                { text.FontSize = Store.ClampFontSize(Note.FontSize); text.FontWeight = Note.Bold ? FontWeights.Bold : FontWeights.Normal; }
        }
    }
}
