using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using OpenTabletDriver.Daemon;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Contracts;
using OpenTabletDriver.Desktop.RPC;
using OpenTabletDriver.Plugin.Components;
using OpenTabletDriver.Plugin.Logging;
using OpenTabletDriver.Plugin.Tablet;

namespace OpenTabletDriver.A1201.UI.Services;

public sealed class DaemonClient : IDisposable
{
    private DriverDaemon? _daemon;
    private Instance? _daemonInstanceLock;
    private long _lastReportDispatchTick;
    private int _reportDispatchPending;
    private DebugReportData? _latestReport;
    private bool _disposed;

    public IDriverDaemon Instance => _daemon ?? throw new InvalidOperationException("Daemon is not started.");
    public bool IsConnected => _daemon != null;

    public void UpdateBindingsLive(OpenTabletDriver.Desktop.Profiles.Profile profile)
    {
        _daemon?.UpdateBindingsLive(profile);
    }

    public event EventHandler? Connected;
    public event EventHandler? Disconnected;
    public event EventHandler<LogMessage>? Message;
    public event EventHandler<DebugReportData>? DeviceReport;
    public event EventHandler<IEnumerable<TabletReference>>? TabletsChanged;
    public event EventHandler? Resynchronize;

    public async Task Connect()
    {
        if (_daemon != null) return;

        var instanceLock = new Instance("OpenTabletDriver.Daemon");
        if (instanceLock.AlreadyExists)
        {
            instanceLock.Dispose();
            throw new InvalidOperationException("別の OpenTabletDriver.Daemon が既に起動しています。終了してから再起動してください。");
        }

        _daemonInstanceLock = instanceLock;

        var daemon = await Task.Run(() =>
        {
            var driver = new DriverBuilder()
                .ConfigureServices(services =>
                {
                    services.AddSingleton<IDeviceConfigurationProvider, DesktopDeviceConfigurationProvider>();
                    services.AddSingleton<IReportParserProvider, DesktopReportParserProvider>();
                })
                .Build<Driver>(out _);

            return new DriverDaemon(driver);
        });

        _daemon = daemon;
        WireEvents(daemon);
        Connected?.Invoke(this, EventArgs.Empty);
    }

    private void WireEvents(DriverDaemon daemon)
    {
        daemon.Message += (s, e) =>
            Application.Current?.Dispatcher.BeginInvoke(() => Message?.Invoke(s, e), System.Windows.Threading.DispatcherPriority.Background);

        daemon.DeviceReport += (s, e) =>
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

        daemon.TabletsChanged += (s, e) =>
            Application.Current?.Dispatcher.BeginInvoke(() => TabletsChanged?.Invoke(s, e));

        daemon.Resynchronize += (s, e) =>
            Application.Current?.Dispatcher.BeginInvoke(() => Resynchronize?.Invoke(s, e));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var daemon = _daemon;
        _daemon = null;

        if (daemon != null)
        {
            try
            {
                foreach (var dev in daemon.Driver.InputDevices)
                    dev.OutputMode?.Dispose();
                daemon.Driver.Dispose();
            }
            catch
            {
            }
            Disconnected?.Invoke(this, EventArgs.Empty);
        }

        _daemonInstanceLock?.Dispose();
        _daemonInstanceLock = null;
    }
}
