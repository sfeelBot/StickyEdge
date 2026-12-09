using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace StickyEdge
{
    internal sealed record NoteSource(IntPtr Handle, string Title, string Application, string? Url)
    {
        internal bool Matches(NoteData note)
        {
            if (Url != null && note.SourceUrl != null) return note.SourceUrl == Url;
            return note.SourceApplication == Application && note.SourceTitle == Title;
        }
    }

    internal static class SourceCapture
    {
        internal static NoteSource? Active() => Describe(GetForegroundWindow(), readUrl: true);

        private static NoteSource? Describe(IntPtr window, bool readUrl)
        {
            if (window == IntPtr.Zero || !IsWindowVisible(window)) return null;
            GetWindowThreadProcessId(window, out var processId);
            if (processId == Environment.ProcessId || processId == 0) return null;
            var title = new StringBuilder(512);
            if (GetWindowText(window, title, title.Capacity) == 0) return null;
            try
            {
                using var process = Process.GetProcessById((int)processId);
                var application = process.ProcessName;
                return new(window, title.ToString(), application,
                    readUrl && application is "msedge" or "chrome" or "firefox" or "brave" ? BrowserUrl(window) : null);
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (System.ComponentModel.Win32Exception) { return null; }
        }

        private static string? BrowserUrl(IntPtr window)
        {
            try
            {
                var root = AutomationElement.FromHandle(window);
                var condition = new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                    new OrCondition(
                        new PropertyCondition(AutomationElement.AutomationIdProperty, "addressEditBox"),
                        new PropertyCondition(AutomationElement.AutomationIdProperty, "urlbar-input"),
                        new PropertyCondition(AutomationElement.NameProperty, "Address and search bar"),
                        new PropertyCondition(AutomationElement.NameProperty, "주소 및 검색창")));
                var input = root.FindFirst(TreeScope.Descendants, condition);
                if (input?.GetCurrentPattern(ValuePattern.Pattern) is ValuePattern address &&
                    Uri.TryCreate(address.Current.Value, UriKind.Absolute, out var url) &&
                    url.Scheme is "http" or "https") return url.AbsoluteUri;
            }
            catch (Exception error) when (error is ElementNotAvailableException or InvalidOperationException or COMException) { }
            return null;
        }

        internal static NoteAttachment? Capture(NoteSource source)
        {
            if (!GetWindowRect(source.Handle, out var native)) return null;
            var rect = Drawing.Rectangle.FromLTRB(native.Left, native.Top, native.Right, native.Bottom);
            rect.Intersect(System.Windows.Forms.SystemInformation.VirtualScreen);
            if (rect.Width <= 0 || rect.Height <= 0 || (long)rect.Width * rect.Height > 48_000_000) return null;
            try
            {
                using var bitmap = new Drawing.Bitmap(rect.Width, rect.Height);
                using (var graphics = Drawing.Graphics.FromImage(bitmap)) graphics.CopyFromScreen(rect.Location, Drawing.Point.Empty, rect.Size);
                using var stream = new MemoryStream();
                bitmap.Save(stream, Drawing.Imaging.ImageFormat.Png);
                stream.Position = 0;
                return NoteMedia.Encode("창 캡처", BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
            }
            catch (Exception error) when (error is ExternalException or ArgumentException or System.ComponentModel.Win32Exception) { return null; }
        }

        internal static bool FocusSource(string application, string? title)
        {
            IntPtr fallback = IntPtr.Zero, exact = IntPtr.Zero;
            EnumWindows((window, _) =>
            {
                if (Describe(window, readUrl: false) is not NoteSource candidate || candidate.Application != application) return true;
                if (fallback == IntPtr.Zero) fallback = window;
                if (candidate.Title != title) return true;
                exact = window;
                return false;
            }, IntPtr.Zero);
            IntPtr handle = exact == IntPtr.Zero ? fallback : exact;
            if (handle == IntPtr.Zero) return false;
            if (IsIconic(handle)) ShowWindow(handle, 9);
            return SetForegroundWindow(handle);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }
        private delegate bool EnumCallback(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder title, int capacity);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rectangle);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, IntPtr parameter);
    }

    public partial class App
    {
        private HwndSource? _hotkeys;
        private const int OpenNotebookHotkey = 1;
        private const int CaptureWindowHotkey = 2;
        private const int NoteFromSourceHotkey = 3;

        private void StartNotebookHotkeys()
        {
            _hotkeys = new HwndSource(new HwndSourceParameters("StickyEdge notebook shortcuts") { ParentWindow = new IntPtr(-3) });
            _hotkeys.AddHook(NotebookHotkey);
            const uint windowsAlt = 0x4009; // MOD_NOREPEAT | MOD_WIN | MOD_ALT
            bool list = RegisterHotKey(_hotkeys.Handle, OpenNotebookHotkey, windowsAlt, 'S');
            bool capture = RegisterHotKey(_hotkeys.Handle, CaptureWindowHotkey, windowsAlt, 'C');
            bool linked = RegisterHotKey(_hotkeys.Handle, NoteFromSourceHotkey, windowsAlt, 'N');
            if (!list || !capture || !linked)
                _tray?.ShowBalloonTip(4000, "StickyEdge", "일부 전역 단축키가 다른 앱에서 사용 중입니다.", System.Windows.Forms.ToolTipIcon.Info);
        }

        private void StopNotebookHotkeys()
        {
            if (_hotkeys == null) return;
            UnregisterHotKey(_hotkeys.Handle, OpenNotebookHotkey);
            UnregisterHotKey(_hotkeys.Handle, CaptureWindowHotkey);
            UnregisterHotKey(_hotkeys.Handle, NoteFromSourceHotkey);
            _hotkeys.Dispose();
            _hotkeys = null;
        }

        private IntPtr NotebookHotkey(IntPtr hwnd, int message, IntPtr argument, IntPtr detail, ref bool handled)
        {
            if (message != 0x0312) return IntPtr.Zero; // WM_HOTKEY
            int action = argument.ToInt32();
            if (action == OpenNotebookHotkey)
                ShowNotes(search: true, source: SourceCapture.Active());
            else if (action is CaptureWindowHotkey or NoteFromSourceHotkey)
            {
                var source = SourceCapture.Active();
                var image = action == CaptureWindowHotkey && source != null ? SourceCapture.Capture(source) : null;
                if (action == CaptureWindowHotkey && image == null)
                    _tray?.ShowBalloonTip(3500, "StickyEdge", "먼저 캡처할 창을 활성화하세요.", System.Windows.Forms.ToolTipIcon.Info);
                else
                    CreateNote("text", note =>
                    {
                        note.SourceTitle = source?.Title;
                        note.SourceApplication = source?.Application;
                        note.SourceUrl = source?.Url;
                        if (image != null) note.Attachments = new() { image };
                    });
            }
            else return IntPtr.Zero;
            handled = true;
            return IntPtr.Zero;
        }

        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    }
}
