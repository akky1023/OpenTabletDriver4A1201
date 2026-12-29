using System.Drawing;
using System.Windows;
using System.Windows.Forms;

namespace OpenTabletDriver.A1201.UI.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Icon? _icon;
    private bool _disposed;

    public event EventHandler? ShowRequested;
    public event EventHandler? RedetectRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        _icon = LoadAppIcon();
        _menu = new ContextMenuStrip();

        var openItem = new ToolStripMenuItem("ウィンドウを開く");
        openItem.Font = new Font(openItem.Font, System.Drawing.FontStyle.Bold);
        openItem.Click += (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty);

        var redetectItem = new ToolStripMenuItem("タブレット再検出");
        redetectItem.Click += (_, _) => RedetectRequested?.Invoke(this, EventArgs.Empty);

        var exitItem = new ToolStripMenuItem("終了");
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _menu.Items.Add(openItem);
        _menu.Items.Add(redetectItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon ?? SystemIcons.Application,
            Text = "Artisul A1201",
            ContextMenuStrip = _menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                ShowRequested?.Invoke(this, EventArgs.Empty);
        };
    }

    public void UpdateStatus(string statusText)
    {
        if (_disposed) return;
        string full = string.IsNullOrWhiteSpace(statusText)
            ? "Artisul A1201"
            : $"Artisul A1201 - {statusText}";
        // NotifyIcon.Text has a 63-character limit on Windows
        _notifyIcon.Text = full.Length > 63 ? full[..63] : full;
    }

    private static Icon? LoadAppIcon()
    {
        try
        {
            var streamInfo = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/a1201.ico"));
            if (streamInfo?.Stream != null)
            {
                using var stream = streamInfo.Stream;
                return new Icon(stream);
            }
        }
        catch
        {
        }
        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon?.Dispose();
    }
}
