using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using OpenTabletDriver.A1201.UI.Services;

namespace OpenTabletDriver.A1201.UI.Overlays;

public partial class LayerToastWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private readonly DispatcherTimer _hideTimer;

    public LayerToastWindow()
    {
        InitializeComponent();

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1150) };
        _hideTimer.Tick += (_, _) => BeginFadeOut();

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

    public void ShowLayer(string layerName, int activeIndex, int totalCount)
    {
        bool light = UiSettings.Current.IsLightTheme;
        ToastCard.Background = new SolidColorBrush(light ? Color.FromArgb(0xEE, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xE8, 0x16, 0x19, 0x22));
        ToastCard.BorderBrush = new SolidColorBrush(light ? Color.FromArgb(0xAA, 0x25, 0x63, 0xEB) : Color.FromArgb(0x99, 0x4F, 0x8C, 0xFF));

        TxtLayerName.Text = layerName;
        TxtIndex.Text = $"{activeIndex + 1} / {Math.Max(1, totalCount)}";

        DotsPanel.Children.Clear();
        int count = Math.Min(totalCount, 12);
        for (int i = 0; i < count; i++)
        {
            bool active = i == activeIndex;
            DotsPanel.Children.Add(new Ellipse
            {
                Width = active ? 10 : 7,
                Height = active ? 10 : 7,
                Margin = new Thickness(3, 0, 3, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = active
                    ? (Brush)FindResource("AccentBrush")
                    : (Brush)FindResource("BorderStrongBrush")
            });
        }

        _hideTimer.Stop();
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
        }
        else
        {
            double speed = Math.Clamp(UiSettings.Current.AnimationSpeed, 0.25, 4.0);
            var fadeIn = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(110 / speed))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, fadeIn);
        }

        _hideTimer.Start();
    }

    private void BeginFadeOut()
    {
        _hideTimer.Stop();
        if (!UiSettings.Current.EnableAnimations)
        {
            Hide();
            return;
        }

        double speed = Math.Clamp(UiSettings.Current.AnimationSpeed, 0.25, 4.0);
        var fadeOut = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(240 / speed))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (!_hideTimer.IsEnabled)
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
