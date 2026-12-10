using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace StickyEdge
{
    public partial class App
    {
        private static readonly HttpClient UpdateClient = new(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        })
        {
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 1024 * 1024
        };

        private static DispatcherTimer? _updateTimer;
        private static CancellationTokenSource? _updateRequest;
        private static System.Windows.Forms.ToolStripMenuItem? _updateItem;
        private static Version? _runningRelease;
        private static Version? _availableUpdate;

        internal static bool CheckUpdates => _state?.CheckUpdates ?? true;

        private static void StartUpdateChecks()
        {
            if (!CheckUpdates || _runningRelease == null) return;
            if (_updateTimer == null)
            {
                _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(24) };
                _updateTimer.Tick += (_, _) => _ = CheckForUpdateAsync();
            }
            _updateTimer.Start();
            _ = CheckForUpdateAsync();
        }

        private static Version? GetRunningRelease()
        {
            var assembly = typeof(App).Assembly;
            bool isRelease = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Any(attribute => attribute.Key == "StickyEdgeReleaseBuild" && attribute.Value == "true");
            return ReleaseUpdates.RunningVersion(isRelease,
                assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
        }

        private static void InitializeUpdates(System.Windows.Forms.ContextMenuStrip trayMenu)
        {
            _updateItem = new System.Windows.Forms.ToolStripMenuItem { Visible = false };
            _updateItem.Click += (_, _) => OpenUpdatePage();
            trayMenu.Items.Add(_updateItem);
        }

        internal static void SetCheckUpdates(bool enabled)
        {
            if (_state == null || _state.CheckUpdates == enabled) return;
            _state.CheckUpdates = enabled;
            SaveSoon();
            if (enabled) StartUpdateChecks();
            else StopUpdateChecks();
        }

        private static void StopUpdateChecks()
        {
            _updateTimer?.Stop();
            _updateRequest?.Cancel();
            _updateRequest = null;
            _availableUpdate = null;
            if (_updateItem != null) _updateItem.Visible = false;
        }

        private static async Task CheckForUpdateAsync()
        {
            if (_state is not { CheckUpdates: true } state || _runningRelease is not { } runningVersion
                || _updateRequest != null || EdgeWindow.AppExiting) return;

            using var request = new CancellationTokenSource();
            _updateRequest = request;
            try
            {
                var latest = await Task.Run(() => ReleaseUpdates.CheckAsync(UpdateClient, runningVersion, request.Token));
                if (request.IsCancellationRequested || EdgeWindow.AppExiting || latest == null
                    || _tray == null || _updateItem == null) return;

                _availableUpdate = latest;
                _updateItem.Text = $"새 버전 v{latest} 받기";
                _updateItem.Visible = true;
                if (state.NotifiedUpdateVersions.Add(latest.ToString()))
                {
                    SaveSoon();
                    _tray.ShowBalloonTip(10000, "StickyEdge",
                        $"새 버전 v{latest}이 있습니다. 트레이 메뉴에서 받을 수 있습니다.",
                        System.Windows.Forms.ToolTipIcon.Info);
                }
            }
            finally
            {
                if (_updateRequest == request) _updateRequest = null;
            }
        }

        private static void OpenUpdatePage()
        {
            if (_availableUpdate is not { } version) return;
            try { Process.Start(new ProcessStartInfo(ReleaseUpdates.ReleaseUrl(version)) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
        }
    }
}
