using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using OpenTabletDriver.A1201.UI.Controls;
using OpenTabletDriver.A1201.UI.Services;

namespace OpenTabletDriver.A1201.UI.Overlays;

public partial class ShortcutHelpOverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private bool _isOpen;
    private bool _isToggleMode;

    public bool IsHelpVisible => _isOpen;

    public ShortcutHelpOverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ApplyClickThrough();
        SizeChanged += (_, _) => CenterOnScreen();
    }

    private void ApplyClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    public void ShowHold(ButtonLayer layer, int activeIndex, int totalCount)
    {
        _isToggleMode = false;
        _isOpen = true;
        Populate(layer, activeIndex, totalCount, "長押しで表示中（離すと閉じる）");
        ShowAnimated();
    }

    public void ReleaseHold()
    {
        if (!_isToggleMode && _isOpen)
            HideAnimated();
    }

    public void Toggle(ButtonLayer layer, int activeIndex, int totalCount)
    {
        if (_isOpen)
        {
            HideAnimated();
        }
        else
        {
            _isToggleMode = true;
            _isOpen = true;
            Populate(layer, activeIndex, totalCount, "切り替え表示中（もう一度押すと閉じる）");
            ShowAnimated();
        }
    }

    public void UpdateIfVisible(ButtonLayer layer, int activeIndex, int totalCount)
    {
        if (!_isOpen) return;
        string hint = _isToggleMode ? "切り替え表示中（もう一度押すと閉じる）" : "長押しで表示中（離すと閉じる）";
        Populate(layer, activeIndex, totalCount, hint);
    }

    public void UpdateLiveButtons(bool[]? liveAux, bool[]? livePen)
    {
        if (!_isOpen) return;
        if (liveAux != null) HelpKeysCanvas.LiveAuxButtons = liveAux;
        if (livePen != null) HelpKeysCanvas.LivePenButtons = livePen;
        HelpKeysCanvas.Refresh();
    }

    private void Populate(ButtonLayer layer, int activeIndex, int totalCount, string modeHint)
    {
        bool light = UiSettings.Current.IsLightTheme;
        HelpCard.Background = new SolidColorBrush(light ? Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xEE, 0x16, 0x19, 0x22));
        HelpCard.BorderBrush = new SolidColorBrush(light ? Color.FromArgb(0xAA, 0x25, 0x63, 0xEB) : Color.FromArgb(0x99, 0x4F, 0x8C, 0xFF));

        TxtLayerTitle.Text = layer.Name;
        TxtModeHint.Text = modeHint;

        DotsPanel.Children.Clear();
        int count = Math.Min(totalCount, 12);
        for (int i = 0; i < count; i++)
        {
            bool active = i == activeIndex;
            DotsPanel.Children.Add(new Ellipse
            {
                Width = active ? 9 : 6,
                Height = active ? 9 : 6,
                Margin = new Thickness(2.5, 0, 2.5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = active ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("BorderStrongBrush")
            });
        }

        var labels = new string[26];
        for (int i = 0; i < 24; i++)
        {
            string s = i < layer.AuxButtons.Count ? BindingHelper.FormatBinding(layer.AuxButtons[i]) : "—";
            labels[i] = s == "未割り当て" ? "—" : s;
        }
        for (int i = 0; i < 2; i++)
        {
            string s = i < layer.PenButtons.Count ? BindingHelper.FormatBinding(layer.PenButtons[i]) : "—";
            labels[TabletKeysCanvas.PenButton1Index + i] = s == "未割り当て" ? "—" : s;
        }

        HelpKeysCanvas.Labels = labels;
        HelpKeysCanvas.SelectedIndex = -1;
        HelpKeysCanvas.Refresh();
    }

    private void ShowAnimated()
    {
        BeginAnimation(OpacityProperty, null);
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }
        UpdateLayout();
        CenterOnScreen();

        if (!UiSettings.Current.EnableAnimations)
        {
            Opacity = 1.0;
            return;
        }

        double speed = Math.Clamp(UiSettings.Current.AnimationSpeed, 0.25, 4.0);
        var fadeIn = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(110 / speed))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(OpacityProperty, fadeIn);
    }

    private void HideAnimated()
    {
        _isOpen = false;
        if (!UiSettings.Current.EnableAnimations)
        {
            Hide();
            return;
        }

        double speed = Math.Clamp(UiSettings.Current.AnimationSpeed, 0.25, 4.0);
        var fadeOut = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(160 / speed))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (!_isOpen)
                Hide();
        };
        BeginAnimation(OpacityProperty, fadeOut);
    }

    private void CenterOnScreen()
    {
        double w = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        double h = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - w) / 2.0;
        Top = area.Top + (area.Height - h) / 2.0;
    }
}
