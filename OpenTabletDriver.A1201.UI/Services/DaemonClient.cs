using System.Diagnostics;
using System.IO;
using System.Windows;
using OpenTabletDriver.Desktop.Contracts;
using OpenTabletDriver.Desktop.RPC;
using OpenTabletDriver.Plugin.Logging;
using OpenTabletDriver.Plugin.Tablet;

namespace OpenTabletDriver.A1201.UI.Services;

public sealed class DaemonClient : RpcClient<IDriverDaemon>
{
    private Process? _startedDaemon;

    public DaemonClient() : base("OpenTabletDriver.Daemon")
    {
    }

    public event EventHandler<LogMessage>? Message;
    public event EventHandler<DebugReportData>? DeviceReport;
    public event EventHandler<IEnumerable<TabletReference>>? TabletsChanged;
    public event EventHandler? Resynchronize;

    public bool TryStartDaemonIfNeeded()
    {
        if (Process.GetProcessesByName("OpenTabletDriver.Daemon").Length > 0)
            return true;

        string? exePath = FindDaemonExecutable();
        if (exePath == null)
            return false;

        try
        {
            _startedDaemon = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = Path.GetDirectoryName(exePath)!,
                    CreateNoWindow = true,
                    UseShellExecute = false
                }
            };
            _startedDaemon.Start();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindDaemonExecutable()
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "OpenTabletDriver.Daemon.exe"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "OpenTabletDriver.Daemon", "bin", "Debug", "net10.0", "OpenTabletDriver.Daemon.exe")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "OpenTabletDriver.Daemon", "bin", "Release", "net10.0", "OpenTabletDriver.Daemon.exe"))
        ];

        return candidates.FirstOrDefault(File.Exists);
    }

    private long _lastReportDispatchTick;
    private int _reportDispatchPending;
    private DebugReportData? _latestReport;

    protected override void OnConnected()
    {
        if (Instance == null) return;
        Instance.Message += (s, e) =>
            Application.Current?.Dispatcher.BeginInvoke(() => Message?.Invoke(s, e), System.Windows.Threading.DispatcherPriority.Background);
        Instance.DeviceReport += (s, e) =>
        {
            // Always coalesce high-frequency (266-400Hz) HID reports so the WPF UI thread never floods or freezes
            _latestReport = e;
            long now = Environment.TickCount64;
            bool isAux = e.Path != null && e.Path.Contains("Aux", StringComparison.OrdinalIgnoreCase);
            if (!isAux && now - _lastReportDispatchTick < 33)
                return;

            if (Interlocked.Exchange(ref _reportDispatchPending, 1) == 0)
            {
                _lastReportDispatchTick = now;
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    Interlocked.Exchange(ref _reportDispatchPending, 0);
                    var latest = _latestReport;
                    if (latest != null)
                        DeviceReport?.Invoke(s, latest);
                }, System.Windows.Threading.DispatcherPriority.Background);
            }
        };
        Instance.TabletsChanged += (s, e) =>
            Application.Current?.Dispatcher.BeginInvoke(() => TabletsChanged?.Invoke(s, e));
        Instance.Resynchronize += (s, e) =>
            Application.Current?.Dispatcher.BeginInvoke(() => Resynchronize?.Invoke(s, e));

        base.OnConnected();
    }
}
