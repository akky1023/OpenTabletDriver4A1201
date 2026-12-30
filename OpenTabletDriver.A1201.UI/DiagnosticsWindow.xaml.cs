using System.Text;
using System.Windows;
using OpenTabletDriver.A1201.UI.Services;

namespace OpenTabletDriver.A1201.UI;

public partial class DiagnosticsWindow : Window
{
    private const int MaxLogLines = 400;

    public event Action? LogsCleared;

    public DiagnosticsWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => UiSettings.ApplyTitleBarTheme(UiSettings.Current.IsLightTheme, this);
        ApplyScale(UiSettings.Current.UiScale);
    }

    public void ApplyScale(double scale)
    {
        RootScale.ScaleX = scale;
        RootScale.ScaleY = scale;
    }

    public void LoadLogs(IEnumerable<string> lines)
    {
        var sb = new StringBuilder();
        foreach (var line in lines)
            sb.AppendLine(line);
        TxtLogs.Text = sb.ToString();
        TxtLogs.ScrollToEnd();
    }

    public void AppendLogLine(string line)
    {
        if (TxtLogs.LineCount > MaxLogLines)
            TxtLogs.Clear();
        TxtLogs.AppendText(line + Environment.NewLine);
        TxtLogs.ScrollToEnd();
    }

    public void UpdateReport(string reportType, string? rawHex)
    {
        TxtDiagReportType.Text = $"Type: {reportType}";
        if (rawHex != null)
            TxtDiagRawHex.Text = $"Raw:  {rawHex}";
    }

    public void UpdateAuxState(string state)
    {
        TxtDiagAuxState.Text = state;
    }

    private void BtnCopyLogs_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(TxtLogs.Text))
            Clipboard.SetText(TxtLogs.Text);
    }

    private void BtnClearLogs_Click(object sender, RoutedEventArgs e)
    {
        TxtLogs.Clear();
        LogsCleared?.Invoke();
    }
}
