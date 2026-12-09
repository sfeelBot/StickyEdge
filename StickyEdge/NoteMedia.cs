using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace StickyEdge
{
    internal static class NoteMedia
    {
        internal static NoteAttachment? PickImage(Window owner)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "이미지 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.webp",
                Title = "메모에 넣을 이미지"
            };
            if (dialog.ShowDialog(owner) != true) return null;
            try
            {
                using var file = File.OpenRead(dialog.FileName);
                var image = BitmapFrame.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                return Encode(Path.GetFileName(dialog.FileName), image);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
            {
                MessageBox.Show(owner, "이미지 파일을 열 수 없습니다.", "StickyEdge");
                return null;
            }
        }

        internal static NoteAttachment Encode(string name, BitmapSource source)
        {
            const int maxPixels = 1800;
            double scale = Math.Min(1, (double)maxPixels / Math.Max(source.PixelWidth, source.PixelHeight));
            if (scale < 1) source = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var buffer = new MemoryStream();
            encoder.Save(buffer);
            return new(name, buffer.ToArray());
        }

        internal static BitmapSource? Decode(byte[]? data)
        {
            if (data is not { Length: > 0 }) return null;
            try
            {
                using var stream = new MemoryStream(data);
                var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                bitmap.Freeze();
                return bitmap;
            }
            catch (Exception error) when (error is IOException or NotSupportedException or FileFormatException) { return null; }
        }

        internal static void Preview(Window owner, NoteAttachment attachment)
        {
            if (Decode(attachment.Png) is not BitmapSource bitmap) return;
            var window = NewDialog(owner, attachment.Name);
            window.Content = new Image { Source = bitmap, Stretch = Stretch.Uniform, Margin = new Thickness(12) };
            window.ShowDialog();
        }

        internal static bool EditInk(Window owner, byte[]? saved, out byte[]? result)
        {
            var dialog = NewDialog(owner, "손글씨");
            var canvas = new InkCanvas { Background = Brushes.White, Margin = new Thickness(10) };
            if (saved?.Length > 0)
            {
                try
                {
                    using var stream = new MemoryStream(saved);
                    canvas.Strokes = new StrokeCollection(stream);
                }
                catch (ArgumentException)
                {
                    result = saved;
                    MessageBox.Show(owner, "저장된 손글씨를 읽을 수 없습니다.", "StickyEdge");
                    return false;
                }
            }
            var root = new DockPanel();
            var actions = new WrapPanel { Margin = new Thickness(10, 10, 10, 0) };
            DockPanel.SetDock(actions, Dock.Top);
            root.Children.Add(actions);
            root.Children.Add(canvas);
            void Add(string label, Action action)
            {
                var button = new Button { Content = label, Margin = new Thickness(0, 0, 6, 0) };
                button.Click += (_, _) => action();
                actions.Children.Add(button);
            }
            Add("펜", () => canvas.EditingMode = InkCanvasEditingMode.Ink);
            Add("지우개", () => canvas.EditingMode = InkCanvasEditingMode.EraseByStroke);
            Add("저장", () => dialog.DialogResult = true);
            Add("취소", () => dialog.DialogResult = false);
            dialog.Content = root;
            result = saved;
            if (dialog.ShowDialog() != true) return false;
            if (canvas.Strokes.Count == 0) result = null;
            else
            {
                using var stream = new MemoryStream();
                canvas.Strokes.Save(stream);
                result = stream.ToArray();
            }
            return true;
        }

        internal static bool EditSource(Window owner, string? current, out string? source)
        {
            var dialog = NewDialog(owner, "출처 링크");
            dialog.Height = dialog.MinHeight = 170;
            dialog.Width = 450;
            var root = new DockPanel { Margin = new Thickness(14) };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var input = new TextBox { Text = current ?? "", Tag = "https://", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0) };
            var save = new Button { Content = "저장", IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = "취소", IsCancel = true };
            string? chosen = current;
            save.Click += (_, _) =>
            {
                string text = input.Text.Trim();
                if (text.Length == 0) chosen = null;
                else if (Uri.TryCreate(text, UriKind.Absolute, out var address) && address.Scheme is "http" or "https")
                    chosen = address.AbsoluteUri;
                else
                {
                    MessageBox.Show(dialog, "http:// 또는 https://로 시작하는 주소를 입력하세요.", "StickyEdge");
                    return;
                }
                dialog.DialogResult = true;
            };
            actions.Children.Add(save);
            actions.Children.Add(cancel);
            DockPanel.SetDock(actions, Dock.Bottom);
            root.Children.Add(actions);
            root.Children.Add(input);
            dialog.Content = root;
            dialog.Loaded += (_, _) => input.Focus();
            bool accepted = dialog.ShowDialog() == true;
            source = chosen;
            return accepted;
        }

        internal static BitmapSource? InkImage(byte[]? saved)
        {
            if (saved?.Length is not > 0) return null;
            try
            {
                using var data = new MemoryStream(saved);
                var strokes = new StrokeCollection(data);
                if (strokes.Count == 0) return null;
                var bounds = strokes.GetBounds();
                double width = Math.Max(1, bounds.Width), height = Math.Max(1, bounds.Height);
                double scale = Math.Min(1, 1760 / Math.Max(width, height));
                var visual = new DrawingVisual();
                using (var draw = visual.RenderOpen())
                {
                    draw.DrawRectangle(Brushes.White, null, new Rect(0, 0, width * scale + 20, height * scale + 20));
                    draw.PushTransform(new MatrixTransform(scale, 0, 0, scale, 10 - bounds.Left * scale, 10 - bounds.Top * scale));
                    strokes.Draw(draw);
                    draw.Pop();
                }
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale) + 20, (int)Math.Ceiling(height * scale) + 20, 96, 96,
                    PixelFormats.Pbgra32);
                bitmap.Render(visual);
                return bitmap;
            }
            catch (ArgumentException) { return null; }
        }

        private static Window NewDialog(Window owner, string title)
        {
            var window = new Window
            {
                Owner = owner, Title = title, Width = 560, Height = 400, MinWidth = 300, MinHeight = 220,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
            };
            window.SetResourceReference(Control.BackgroundProperty, "LibraryBackground");
            return window;
        }
    }
}
