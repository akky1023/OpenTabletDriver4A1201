using System.Windows;

namespace OpenTabletDriver.A1201.UI;

public partial class App : Application
{
    private const string SingleInstanceMutexName = "OpenTabletDriver.A1201.UI.SingleInstance";
    private const string ShowWindowEventName = "OpenTabletDriver.A1201.UI.ShowWindow";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showWindowEvent;
    private CancellationTokenSource? _eventListenerCts;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool startMinimized = e.Args.Any(a =>
            a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--tray", StringComparison.OrdinalIgnoreCase));

        _instanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            if (!startMinimized)
            {
                try
                {
                    using var showEvent = EventWaitHandle.OpenExisting(ShowWindowEventName);
                    showEvent.Set();
                }
                catch
                {
                }
            }

            Shutdown();
            return;
        }

        _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
        _eventListenerCts = new CancellationTokenSource();

        _mainWindow = new MainWindow();
        MainWindow = _mainWindow;

        StartShowWindowListener(_eventListenerCts.Token);

        SessionEnding += (_, _) => _mainWindow?.ExitApplication();

        _mainWindow.StartServices(startMinimized);
        if (!startMinimized)
            _mainWindow.Show();
    }

    private void StartShowWindowListener(CancellationToken token)
    {
        var waitHandle = _showWindowEvent;
        if (waitHandle == null) return;

        Task.Run(() =>
        {
            WaitHandle[] handles = [waitHandle, token.WaitHandle];
            while (!token.IsCancellationRequested)
            {
                int index = WaitHandle.WaitAny(handles);
                if (index == 0)
                    Dispatcher.BeginInvoke(() => _mainWindow?.ShowFromTray());
                else
                    break;
            }
        }, token);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _eventListenerCts?.Cancel();
        _eventListenerCts?.Dispose();
        _showWindowEvent?.Dispose();
        if (_instanceMutex != null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            _instanceMutex.Dispose();
        }
        base.OnExit(e);
    }
}
