using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OpenTabletDriver.A1201.UI.Controls;
using OpenTabletDriver.A1201.UI.Overlays;
using OpenTabletDriver.A1201.UI.Services;
using OpenTabletDriver.Configurations.Parsers.Artisul;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Binding;
using OpenTabletDriver.Desktop.Output;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletDriver.Desktop.RPC;
using OpenTabletDriver.Plugin.Logging;
using OpenTabletDriver.Plugin.Platform.Pointer;
using OpenTabletDriver.Plugin.Tablet;

namespace OpenTabletDriver.A1201.UI;

public partial class MainWindow : Window
{
    private readonly DaemonClient _daemon = new();
    private readonly LayerManager _layerManager = new();
    private readonly LayerToastWindow _layerToast = new();
    private readonly ShortcutHelpOverlayWindow _helpOverlay = new();
    private readonly KeyboardCaptureHook _keyCaptureHook = new();
    private readonly Queue<string> _logBuffer = new();
    private DiagnosticsWindow? _diagnosticsWindow;
    private TrayIconService? _tray;
    private Settings? _settings;
    private Profile? _profile;
    private TabletReference? _tablet;
    private readonly List<DisplayInfo> _displays = [];

    private bool _suppressUiEvents;
    private bool _isCapturingKey;
    private bool _tabletUnitIsPx;
    private bool _sidebarExpanded;
    private bool _isVerticalAreaLayout;
    private bool _servicesStarted;
    private bool _isExiting;

    // Unified selection index matching TabletKeysCanvas:
    // 0..7 = physical K1..K8, 8..23 = touch bar T1..T16, 24 = Pen P1 (closer to tip), 25 = Pen P2 (farther from tip)
    private int _selectedIndex = -1;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            UiSettings.ApplyTheme(UiSettings.Current.IsLightTheme, this);
        };

        KeysCanvas.KeySelected += SelectKeyIndex;
        KeysCanvas.SelectedShelfUpdated += OnSelectedShelfUpdated;
        BindingHelper.LayerNameResolver = (id, fallback) => _layerManager.ResolveLayerName(id, fallback);

        _keyCaptureHook.CaptureUpdated += keys =>
            Dispatcher.BeginInvoke(() =>
            {
                if (_isCapturingKey)
                {
                    TxtSelectedKeyCurrent.Text = $"● {BindingHelper.FormatCapturedPreview(keys)}";
                    UpdateSelectedShelfWidth();
                }
            });
        _keyCaptureHook.CaptureCompleted += keys =>
            Dispatcher.BeginInvoke(() =>
            {
                if (!_isCapturingKey) return;
                var store = BindingHelper.FromCapturedKeys(keys);
                ResetCaptureState();
                if (store != null)
                    ApplyBindingToSelected(store);
            });

        LayerSwitchBinding.LayerSwitchRequested += OnLayerSwitchRequested;
        ShortcutHelpBinding.HoldStateChanged += OnShortcutHelpHoldChanged;
        ShortcutHelpBinding.ToggleRequested += OnShortcutHelpToggleRequested;

        TabletCanvas.AreaChanged += TabletCanvas_AreaChanged;
        TabletCanvas.RotationChanged += TabletCanvas_RotationChanged;
        DisplayCanvas.AreaChanged += DisplayCanvas_AreaChanged;
        PressureCanvas.CurveChanged += PressureCanvas_CurveChanged;

        Closing += MainWindow_Closing;
        Closed += MainWindow_Closed;
    }

    public void StartServices(bool startMinimized = false)
    {
        if (_servicesStarted) return;
        _servicesStarted = true;

        ApplySavedUiSettings();
        LoadMonitorInfo();
        InitTrayIcon();

        _ = ConnectDaemonAsync(!startMinimized);
    }

    private void InitTrayIcon()
    {
        _tray = new TrayIconService();
        _tray.ShowRequested += (_, _) => Dispatcher.BeginInvoke(ShowFromTray);
        _tray.RedetectRequested += (_, _) => Dispatcher.BeginInvoke(() => _ = RedetectTabletsAsync());
        _tray.ExitRequested += (_, _) => Dispatcher.BeginInvoke(ExitApplication);
    }

    public void ShowFromTray()
    {
        if (_isExiting) return;

        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();

        _ = SetTabletDebugSafeAsync(true);
    }

    private bool NeedsTabletDebug => IsVisible || (_diagnosticsWindow?.IsVisible == true);

    private void HideToTray()
    {
        Hide();
        _ = SetTabletDebugSafeAsync(NeedsTabletDebug);
    }

    public void ExitApplication()
    {
        if (_isExiting) return;
        _isExiting = true;
        _tray?.Dispose();
        _tray = null;
        Close();
        Application.Current.Shutdown();
    }

    private async Task ConnectDaemonAsync(bool enableDebug)
    {
        _daemon.Connected += async (_, _) => await OnDaemonConnectedAsync();
        _daemon.Disconnected += (_, _) => Dispatcher.Invoke(() => SetStatus("切断", false));
        _daemon.TabletsChanged += async (_, tablets) => await OnTabletsChangedAsync(tablets);
        _daemon.DeviceReport += (_, data) => OnDeviceReport(data);
        _daemon.Message += (_, msg) => AppendLog(msg);

        SetStatus("接続中...", null);

        try
        {
            await _daemon.Connect();
            if (!enableDebug && !IsVisible)
                await SetTabletDebugSafeAsync(false);
        }
        catch (Exception ex)
        {
            SetStatus($"接続失敗: {ex.Message}", false);
        }
    }

    private async Task SetTabletDebugSafeAsync(bool enabled)
    {
        try
        {
            if (_daemon.IsConnected)
                await _daemon.Instance.SetTabletDebug(enabled);
        }
        catch { }
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (!_isExiting && UiSettings.Current.MinimizeToTray)
        {
            e.Cancel = true;
            HideToTray();
        }
    }

    private async void MainWindow_Closed(object? sender, EventArgs e)
    {
        LayerSwitchBinding.LayerSwitchRequested -= OnLayerSwitchRequested;
        ShortcutHelpBinding.HoldStateChanged -= OnShortcutHelpHoldChanged;
        ShortcutHelpBinding.ToggleRequested -= OnShortcutHelpToggleRequested;

        _keyCaptureHook.Dispose();
        _diagnosticsWindow?.Close();
        _diagnosticsWindow = null;
        _layerToast.Close();
        _helpOverlay.Close();

        _tray?.Dispose();
        _tray = null;

        await SetTabletDebugSafeAsync(false);
        _daemon.Dispose();

        if (!_isExiting)
        {
            _isExiting = true;
            Application.Current.Shutdown();
        }
    }

    private async Task OnDaemonConnectedAsync()
    {
        if (!_daemon.IsConnected) return;
        try
        {
            var logs = await _daemon.Instance.GetCurrentLog();
            foreach (var l in logs) AppendLog(l);

            var tablets = (await _daemon.Instance.GetTablets()).ToList();
            if (tablets.Count == 0)
                tablets = (await _daemon.Instance.DetectTablets()).ToList();

            await LoadSettingsAndTabletAsync(tablets);
            await SetTabletDebugSafeAsync(NeedsTabletDebug);
        }
        catch (Exception ex)
        {
            SetStatus($"エラー: {ex.Message}", false);
        }
    }

    private async Task OnTabletsChangedAsync(IEnumerable<TabletReference> tablets)
    {
        await LoadSettingsAndTabletAsync(tablets.ToList());
    }

    private async Task LoadSettingsAndTabletAsync(List<TabletReference> tablets)
    {
        if (!_daemon.IsConnected) return;
        _tablet = tablets.FirstOrDefault();
        _settings = await _daemon.Instance.GetSettings();

        if (_tablet != null)
        {
            SetStatus(_tablet.Properties.Name, true);
            _profile = _settings.Profiles.FirstOrDefault(p => p.Tablet == _tablet.Properties.Name);
            if (_profile == null)
            {
                _profile = Profile.GetDefaults(_tablet);
                _settings.Profiles.Add(_profile);
            }
            _profile.BindingSettings.MatchSpecifications(_tablet.Properties.Specifications);

            if (_profile.BindingSettings.TipButton?.Path?.StartsWith("VoiDPlugins.") == true)
                _profile.BindingSettings.TipButton = BindingHelper.CreateAdaptive(PenAction.Tip);
            for (int i = 0; i < _profile.BindingSettings.PenButtons.Count; i++)
            {
                if (_profile.BindingSettings.PenButtons[i]?.Path?.StartsWith("VoiDPlugins.") == true)
                    _profile.BindingSettings.PenButtons[i] = BindingHelper.CreateAdaptive(
                        i == 0 ? PenAction.BarrelButton1 : PenAction.BarrelButton2);
            }
        }
        else
        {
            SetStatus("未接続", false);
            _profile = _settings.Profiles.FirstOrDefault();
        }

        _layerManager.LoadOrInitialize(_profile);
        if (_profile != null)
        {
            _layerManager.ApplyActiveLayerToProfile(_profile);
            _daemon.UpdateBindingsLive(_profile);
        }

        SyncUiFromProfile();
        RefreshLayerBar();
        SetUnsaved(false);
    }

    private void LoadMonitorInfo()
    {
        _displays.Clear();
        double maxX = SystemParameters.PrimaryScreenWidth;
        double maxY = SystemParameters.PrimaryScreenHeight;

        try
        {
            var vscreen = OpenTabletDriver.Desktop.Interop.DesktopInterop.VirtualScreen;
            if (vscreen != null)
            {
                maxX = vscreen.Width;
                maxY = vscreen.Height;

                var physicalMonitors = vscreen.Displays.Where(d => d.Index > 0).ToList();
                if (physicalMonitors.Count > 0)
                {
                    double minX = physicalMonitors.Min(d => d.Position.X);
                    double minY = physicalMonitors.Min(d => d.Position.Y);

                    int idx = 1;
                    foreach (var d in physicalMonitors)
                    {
                        _displays.Add(new DisplayInfo($"モニター {idx}", d.Position.X - minX, d.Position.Y - minY, d.Width, d.Height));
                        idx++;
                    }
                }
            }
        }
        catch
        {
            _displays.Add(new DisplayInfo("メイン", 0, 0, maxX, maxY));
        }

        DisplayCanvas.Displays = _displays;
        DisplayCanvas.VirtualWidth = maxX;
        DisplayCanvas.VirtualHeight = maxY;
    }

    private void SyncUiFromProfile()
    {
        if (_profile == null) return;
        _suppressUiEvents = true;

        try
        {
            bool isInk = _profile.OutputMode?.Path == typeof(WindowsInkMode).FullName;
            bool isRel = _profile.OutputMode?.Path == typeof(RelativeMode).FullName;
            bool isAbs = !isInk && !isRel;

            BtnModeWindowsInk.Style = (Style)FindResource(isInk ? "PrimaryButton" : "SecondaryButton");
            BtnModeAbsolute.Style = (Style)FindResource(isAbs ? "PrimaryButton" : "SecondaryButton");
            BtnModeRelative.Style = (Style)FindResource(isRel ? "PrimaryButton" : "SecondaryButton");
            if (!isInk) BtnModeWindowsInk.BorderThickness = new Thickness(0);
            if (!isAbs) BtnModeAbsolute.BorderThickness = new Thickness(0);
            if (!isRel) BtnModeRelative.BorderThickness = new Thickness(0);

            var abs = _profile.AbsoluteModeSettings;
            if (abs != null)
            {
                double normRot = TabletAreaCanvas.NormalizeAngle180(abs.Tablet.Rotation);
                TxtTabRot.Text = normRot.ToString("0.##", CultureInfo.InvariantCulture);

                SyncTabletNumericTextBoxes();

                TxtDispW.Text = abs.Display.Width.ToString("0", CultureInfo.InvariantCulture);
                TxtDispH.Text = abs.Display.Height.ToString("0", CultureInfo.InvariantCulture);
                TxtDispX.Text = abs.Display.X.ToString("0", CultureInfo.InvariantCulture);
                TxtDispY.Text = abs.Display.Y.ToString("0", CultureInfo.InvariantCulture);

                ChkLockAspect.IsChecked = abs.LockAspectRatio;
                ChkClipping.IsChecked = abs.EnableClipping;
                ChkAreaLimiting.IsChecked = abs.EnableAreaLimiting;

                SyncCanvasesFromProfile();
            }

            var bind = _profile.BindingSettings;
            SliderTipThreshold.Value = bind.TipActivationThreshold;
            TxtTipThreshold.Text = $"{bind.TipActivationThreshold:0.#}%";
            ChkDisablePressure.IsChecked = !bind.DisablePressure;
            ChkDisableTilt.IsChecked = !bind.DisableTilt;

            var curveFilter = _profile.Filters.FirstOrDefault(f => f?.Path == typeof(PressureCurveFilter).FullName);
            var ptsStr = curveFilter?[nameof(PressureCurveFilter.Points)]?.GetValue<string>();
            PressureCanvas.SetPoints(PressureCurveFilter.ParsePoints(ptsStr));

            RefreshAllDiagramButtons(null, null);
            RefreshSelectedBindingPanel();
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void SyncTabletNumericTextBoxes()
    {
        var t = _profile?.AbsoluteModeSettings?.Tablet;
        if (t == null) return;

        double factor = _tabletUnitIsPx ? TabletAreaCanvas.UnitsPerMm : 1.0;
        string fmt = _tabletUnitIsPx ? "0" : "0.##";

        BtnToggleUnit.Content = _tabletUnitIsPx ? "物理px" : "mm";
        TxtTabW.Text = (t.Width * factor).ToString(fmt, CultureInfo.InvariantCulture);
        TxtTabH.Text = (t.Height * factor).ToString(fmt, CultureInfo.InvariantCulture);
        TxtTabX.Text = (t.X * factor).ToString(fmt, CultureInfo.InvariantCulture);
        TxtTabY.Text = (t.Y * factor).ToString(fmt, CultureInfo.InvariantCulture);
    }

    private void SyncCanvasesFromProfile()
    {
        var abs = _profile?.AbsoluteModeSettings;
        if (abs == null) return;

        TabletCanvas.AreaWidth = abs.Tablet.Width;
        TabletCanvas.AreaHeight = abs.Tablet.Height;
        TabletCanvas.AreaCenterX = abs.Tablet.X;
        TabletCanvas.AreaCenterY = abs.Tablet.Y;
        TabletCanvas.RotationDeg = TabletAreaCanvas.NormalizeAngle180(abs.Tablet.Rotation);
        TabletCanvas.LockAspectRatio = abs.LockAspectRatio;
        TabletCanvas.Refresh();

        DisplayCanvas.AreaWidth = abs.Display.Width;
        DisplayCanvas.AreaHeight = abs.Display.Height;
        DisplayCanvas.AreaCenterX = abs.Display.X;
        DisplayCanvas.AreaCenterY = abs.Display.Y;
        DisplayCanvas.Refresh();
    }

    private void RefreshAllDiagramButtons(bool[]? liveAux, bool[]? livePen)
    {
        var aux = _profile?.BindingSettings.AuxButtons;
        var pen = _profile?.BindingSettings.PenButtons;
        var labels = new string[26];

        for (int i = 0; i < 24; i++)
        {
            string s = aux != null && i < aux.Count ? BindingHelper.FormatBinding(aux[i]) : "—";
            labels[i] = s == "未割り当て" ? "—" : s;
        }
        for (int i = 0; i < 2; i++)
        {
            string s = pen != null && i < pen.Count ? BindingHelper.FormatBinding(pen[i]) : "—";
            labels[TabletKeysCanvas.PenButton1Index + i] = s == "未割り当て" ? "—" : s;
        }

        KeysCanvas.Labels = labels;
        KeysCanvas.SelectedIndex = _selectedIndex;
        if (liveAux != null) KeysCanvas.LiveAuxButtons = liveAux;
        if (livePen != null) KeysCanvas.LivePenButtons = livePen;
        KeysCanvas.Refresh();
    }

    private void SelectKeyIndex(int index)
    {
        _selectedIndex = index;
        ResetCaptureState();
        RefreshAllDiagramButtons(null, null);
        RefreshSelectedBindingPanel();
    }

    private void ResetCaptureState()
    {
        _isCapturingKey = false;
        _keyCaptureHook.Stop();
        UpdateCaptureVisual(false);
        RefreshSelectedBindingPanel();
    }

    private void UpdateCaptureVisual(bool capturing)
    {
        KeysCanvas.IsRecording = capturing;
        IconRecordDot.Visibility = capturing ? Visibility.Collapsed : Visibility.Visible;
        IconRecordStop.Visibility = capturing ? Visibility.Visible : Visibility.Collapsed;
        BtnCaptureKey.Background = capturing
            ? new SolidColorBrush(Color.FromArgb(0x38, 0xEF, 0x44, 0x44))
            : Brushes.Transparent;
        BtnCaptureKey.ToolTip = capturing ? "記録をキャンセル" : "キー・マウス入力を記録";
        TxtSelectedKeyCurrent.Foreground = capturing
            ? new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71))
            : (Brush)FindResource("TextPrimaryBrush");
    }

    private bool _selectedHelpIsToggle;
    private double _cachedInlineBarW = 180;
    private double _cachedInlineBarH = 28;

    private void RefreshSelectedBindingPanel()
    {
        if (_profile == null || _selectedIndex < 0)
        {
            if (!UiSettings.Current.EnableAnimations)
            {
                InlineBarClipHost.Visibility = Visibility.Collapsed;
                InlineKeybindBar.Opacity = 0;
            }
            BtnHelpModeToggleSingle.Visibility = Visibility.Collapsed;
            BtnEditMacro.Visibility = Visibility.Collapsed;
            return;
        }

        InlineBarClipHost.Visibility = Visibility.Visible;

        bool isPen = _selectedIndex >= TabletKeysCanvas.PenButton1Index;

        PluginSettingStore? store;
        if (isPen)
        {
            int penIdx = _selectedIndex - TabletKeysCanvas.PenButton1Index;
            store = penIdx < _profile.BindingSettings.PenButtons.Count
                ? _profile.BindingSettings.PenButtons[penIdx]
                : null;
        }
        else
        {
            store = _selectedIndex < _profile.BindingSettings.AuxButtons.Count
                ? _profile.BindingSettings.AuxButtons[_selectedIndex]
                : null;
        }

        bool isHelp = BindingHelper.IsShortcutHelp(store, out bool isToggle);
        bool isMacro = BindingHelper.IsMacro(store);
        _selectedHelpIsToggle = isToggle;

        if (!_isCapturingKey)
        {
            if (isHelp)
            {
                TxtSelectedKeyCurrent.Text = "ヘルプ";
                TxtSelectedKeyCurrent.Foreground = (Brush)FindResource("SuccessBrush");
            }
            else if (isMacro)
            {
                TxtSelectedKeyCurrent.Text = BindingHelper.FormatBinding(store);
                TxtSelectedKeyCurrent.Foreground = (Brush)FindResource("AccentBrush");
            }
            else
            {
                string formatted = BindingHelper.FormatBinding(store);
                TxtSelectedKeyCurrent.Text = formatted;
                TxtSelectedKeyCurrent.Foreground = formatted == "未割り当て"
                    ? (Brush)FindResource("TextMutedBrush")
                    : (Brush)FindResource("TextPrimaryBrush");
            }
        }

        if (isHelp && !_isCapturingKey)
        {
            BtnHelpModeToggleSingle.Visibility = Visibility.Visible;
            BtnHelpModeToggleSingle.Content = isToggle ? "切り替え" : "長押し";
        }
        else
        {
            BtnHelpModeToggleSingle.Visibility = Visibility.Collapsed;
        }

        BtnEditMacro.Visibility = isMacro && !_isCapturingKey ? Visibility.Visible : Visibility.Collapsed;

        UpdateSelectedShelfWidth();
    }

    private void UpdateSelectedShelfWidth()
    {
        if (InlineBarClipHost.Visibility != Visibility.Visible) return;
        InlineKeybindBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        _cachedInlineBarW = Math.Max(InlineKeybindBar.DesiredSize.Width, 140);
        _cachedInlineBarH = Math.Max(InlineKeybindBar.DesiredSize.Height, 28);

        double neededW = Math.Max(_cachedInlineBarW + 10, 175);
        InlineBarClipHost.Width = neededW;
        InlineBarClipHost.Height = _cachedInlineBarH + 2;

        if (Math.Abs(KeysCanvas.SelectedContentWidth - neededW) > 0.5)
        {
            KeysCanvas.SelectedContentWidth = neededW;
            KeysCanvas.Refresh();
        }
    }

    private void OnSelectedShelfUpdated(double shelfLeft, double shelfY, double shelfWidth, double animProgress, bool extendsLeft)
    {
        if (animProgress <= 0.01)
        {
            InlineBarClipHost.Visibility = Visibility.Collapsed;
            InlineKeybindBar.Opacity = 0;
            return;
        }

        if (InlineBarClipHost.Visibility != Visibility.Visible)
            InlineBarClipHost.Visibility = Visibility.Visible;

        double hostH = _cachedInlineBarH + 2;
        double left = shelfLeft;
        double top = shelfY - hostH - 2;

        // Render-thread TranslateTransform updates immediately without layout invalidation!
        InlineHostPosTransform.X = left;
        InlineHostPosTransform.Y = top;
        if (Math.Abs(InlineBarClipHost.Width - shelfWidth) > 0.5)
            InlineBarClipHost.Width = shelfWidth;

        // Phase 2 (0.32 -> 1.0): smoothly emerge upward from the glowing shelf line below (and retract back down on close!)
        double riseT = Math.Clamp((animProgress - 0.32) / 0.68, 0.0, 1.0);
        double riseEased = 1.0 - Math.Pow(1.0 - riseT, 3.0);

        InlineKeybindBar.Opacity = riseEased;
        InlineBarTranslate.X = 0;
        InlineBarTranslate.Y = (1.0 - riseEased) * (_cachedInlineBarH * 0.78);
    }

    private void KeysCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        KeysCanvas.Refresh();
    }

    private void ApplyBindingToSelected(PluginSettingStore? store)
    {
        if (_profile == null || _selectedIndex < 0) return;

        if (_selectedIndex >= TabletKeysCanvas.PenButton1Index)
        {
            int penIdx = _selectedIndex - TabletKeysCanvas.PenButton1Index;
            while (_profile.BindingSettings.PenButtons.Count <= penIdx)
                _profile.BindingSettings.PenButtons.Add(null);
            _profile.BindingSettings.PenButtons[penIdx] = store;
        }
        else
        {
            while (_profile.BindingSettings.AuxButtons.Count <= _selectedIndex)
                _profile.BindingSettings.AuxButtons.Add(null);
            _profile.BindingSettings.AuxButtons[_selectedIndex] = store;
        }

        _layerManager.SyncActiveLayerFromProfile(_profile);
        _helpOverlay.UpdateIfVisible(_layerManager.ActiveLayer, _layerManager.ActiveLayerIndex, _layerManager.Layers.Count);

        RefreshAllDiagramButtons(null, null);
        RefreshSelectedBindingPanel();
        SetUnsaved(true);
    }

    // ==================== LAYERS & OVERLAYS ====================
    private void OnLayerSwitchRequested(string targetLayerId)
    {
        Dispatcher.BeginInvoke(() => SwitchToLayer(targetLayerId, showToast: true));
    }

    private void OnShortcutHelpHoldChanged(bool pressed)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (pressed)
                _helpOverlay.ShowHold(_layerManager.ActiveLayer, _layerManager.ActiveLayerIndex, _layerManager.Layers.Count);
            else
                _helpOverlay.ReleaseHold();
        });
    }

    private void OnShortcutHelpToggleRequested()
    {
        Dispatcher.BeginInvoke(() =>
            _helpOverlay.Toggle(_layerManager.ActiveLayer, _layerManager.ActiveLayerIndex, _layerManager.Layers.Count));
    }

    private void SwitchToLayer(string targetLayerId, bool showToast)
    {
        if (!_layerManager.SwitchTo(targetLayerId)) return;

        if (_profile != null)
        {
            _layerManager.ApplyActiveLayerToProfile(_profile);
            _daemon.UpdateBindingsLive(_profile);
        }

        _layerManager.Save();

        RefreshLayerBar();
        RefreshAllDiagramButtons(null, null);
        RefreshSelectedBindingPanel();

        if (showToast)
            _layerToast.ShowLayer(_layerManager.ActiveLayer.Name, _layerManager.ActiveLayerIndex, _layerManager.Layers.Count);

        _helpOverlay.UpdateIfVisible(_layerManager.ActiveLayer, _layerManager.ActiveLayerIndex, _layerManager.Layers.Count);
    }

    private void RefreshLayerBar()
    {
        if (LayerTabsPanel == null) return;
        LayerTabsPanel.Children.Clear();

        var activeId = _layerManager.ActiveLayer.Id;
        foreach (var layer in _layerManager.Layers)
        {
            bool isActive = layer.Id == activeId;
            var btn = new Button
            {
                Content = layer.Name,
                Style = (Style)FindResource(isActive ? "PrimaryButton" : "SecondaryButton"),
                Padding = new Thickness(12, 5, 12, 5),
                FontSize = 12,
                Margin = new Thickness(0, 0, 6, 0),
                Tag = layer.Id
            };
            btn.Click += (_, _) => SwitchToLayer(layer.Id, showToast: false);
            LayerTabsPanel.Children.Add(btn);
        }

        _suppressUiEvents = true;
        TxtLayerName.Text = _layerManager.ActiveLayer.Name;
        BtnDeleteLayer.IsEnabled = _layerManager.Layers.Count > 1;
        _suppressUiEvents = false;
    }

    private void BtnPresetKebab_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedIndex < 0) return;
        if (_isCapturingKey) ResetCaptureState();

        var menu = new ContextMenu();
        var currentStore = GetSelectedBindingStore();
        var macroItem = new MenuItem
        {
            Header = BindingHelper.IsMacro(currentStore) ? "⚡ マクロを編集..." : "⚡ マクロを作成..."
        };
        macroItem.Click += (_, _) => OpenMacroEditorForSelected();
        menu.Items.Add(macroItem);

        var folders = BindingHelper.BuildPresetFolders(_layerManager.Layers, _layerManager.ActiveLayer.Id);

        foreach (var folder in folders)
        {
            var folderItem = new MenuItem { Header = folder.Name };
            foreach (var preset in folder.Items)
            {
                var captured = preset;
                var leaf = new MenuItem { Header = captured.Label };
                leaf.Click += (_, _) => ApplyBindingToSelected(captured.CreateStore());
                folderItem.Items.Add(leaf);
            }
            menu.Items.Add(folderItem);
        }

        if (_selectedIndex >= TabletKeysCanvas.PenButton1Index)
        {
            var penDefault = new MenuItem { Header = "ペン標準動作に戻す" };
            penDefault.Click += (_, _) => BtnPenDefaultBinding_Click(this, new RoutedEventArgs());
            menu.Items.Add(penDefault);
        }

        menu.PlacementTarget = BtnPresetKebab;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void CommitActiveLayerRename()
    {
        if (_suppressUiEvents) return;
        string newName = TxtLayerName.Text.Trim();
        if (string.IsNullOrWhiteSpace(newName))
        {
            _suppressUiEvents = true;
            TxtLayerName.Text = _layerManager.ActiveLayer.Name;
            _suppressUiEvents = false;
            return;
        }

        if (_layerManager.ActiveLayer.Name == newName) return;
        _layerManager.ActiveLayer.Name = newName;
        RefreshLayerBar();
        RefreshAllDiagramButtons(null, null);
        RefreshSelectedBindingPanel();
        _helpOverlay.UpdateIfVisible(_layerManager.ActiveLayer, _layerManager.ActiveLayerIndex, _layerManager.Layers.Count);
        SetUnsaved(true);
    }

    private void TxtLayerName_LostFocus(object sender, RoutedEventArgs e) => CommitActiveLayerRename();

    private void TxtLayerName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitActiveLayerRename();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void BtnAddLayer_Click(object sender, RoutedEventArgs e)
    {
        if (_profile != null)
            _layerManager.SyncActiveLayerFromProfile(_profile);

        var created = _layerManager.AddLayer(copyFromActive: false);
        SwitchToLayer(created.Id, showToast: false);
        SetUnsaved(true);
    }

    private void BtnDuplicateLayer_Click(object sender, RoutedEventArgs e)
    {
        if (_profile != null)
            _layerManager.SyncActiveLayerFromProfile(_profile);

        var created = _layerManager.AddLayer($"{_layerManager.ActiveLayer.Name} (コピー)", copyFromActive: true);
        SwitchToLayer(created.Id, showToast: false);
        SetUnsaved(true);
    }

    private void BtnDeleteLayer_Click(object sender, RoutedEventArgs e)
    {
        if (_layerManager.Layers.Count <= 1) return;
        var target = _layerManager.ActiveLayer;
        if (MessageBox.Show($"レイヤー「{target.Name}」を削除しますか？", "確認", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        if (_layerManager.DeleteLayer(target.Id))
        {
            SwitchToLayer(_layerManager.ActiveLayer.Id, showToast: false);
            SetUnsaved(true);
        }
    }

    private void BtnHelpModeToggleSingle_Click(object sender, RoutedEventArgs e) =>
        ApplyBindingToSelected(BindingHelper.CreateShortcutHelp(toggleMode: !_selectedHelpIsToggle));

    private PluginSettingStore? GetSelectedBindingStore()
    {
        if (_profile == null || _selectedIndex < 0) return null;
        if (_selectedIndex >= TabletKeysCanvas.PenButton1Index)
        {
            int penIdx = _selectedIndex - TabletKeysCanvas.PenButton1Index;
            return penIdx < _profile.BindingSettings.PenButtons.Count
                ? _profile.BindingSettings.PenButtons[penIdx]
                : null;
        }
        return _selectedIndex < _profile.BindingSettings.AuxButtons.Count
            ? _profile.BindingSettings.AuxButtons[_selectedIndex]
            : null;
    }

    private void BtnEditMacro_Click(object sender, RoutedEventArgs e) => OpenMacroEditorForSelected();

    private void OpenMacroEditorForSelected()
    {
        if (_profile == null || _selectedIndex < 0) return;
        if (_isCapturingKey) ResetCaptureState();

        var currentStore = GetSelectedBindingStore();
        BindingHelper.TryGetMacro(currentStore, out var existing);

        var editor = new MacroEditorWindow(
            BindingHelper.IsMacro(currentStore) ? existing : null,
            _layerManager.Layers)
        {
            Owner = this
        };

        if (editor.ShowDialog() == true && editor.Result != null)
        {
            ApplyBindingToSelected(BindingHelper.CreateMacro(editor.Result));
        }
    }

    // ==================== LIVE DEVICE REPORTS ====================
    private void OnDeviceReport(DebugReportData data)
    {
        var report = data.ToObject();
        if (report == null) return;

        if (_diagnosticsWindow is { IsVisible: true })
        {
            string? rawHex = report is IDeviceReport devReport
                ? BitConverter.ToString(devReport.Raw).Replace("-", " ")
                : null;
            _diagnosticsWindow.UpdateReport(report.GetType().Name, rawHex);
        }

        if (report is IAuxReport auxReport)
        {
            RefreshAllDiagramButtons(auxReport.AuxButtons, null);
            _helpOverlay.UpdateLiveButtons(auxReport.AuxButtons, null);
            TabletCanvas.LiveAuxButtons = auxReport.AuxButtons;
            if (PageArea.Visibility == Visibility.Visible)
                TabletCanvas.Refresh();

            var activeNames = new List<string>();
            for (int i = 0; i < auxReport.AuxButtons.Length; i++)
            {
                if (auxReport.AuxButtons[i])
                    activeNames.Add(i < 8 ? $"K{i + 1}" : $"T{i - 7}");
            }

            TxtLastTriggeredKey.Text = activeNames.Count > 0 ? $"● {string.Join(", ", activeNames)}" : "";
            if (_diagnosticsWindow is { IsVisible: true })
                _diagnosticsWindow.UpdateAuxState(activeNames.Count > 0 ? $"Buttons: {string.Join(", ", activeNames)}" : "Buttons: (なし)");
        }

        if (report is ITabletReport tabReport)
        {
            float maxX = _tablet?.Properties.Specifications.Digitizer.MaxX ?? 51690f;
            float maxY = _tablet?.Properties.Specifications.Digitizer.MaxY ?? 32310f;
            float maxP = _tablet?.Properties.Specifications.Pen.MaxPressure ?? 8191f;

            if (PageKeys.Visibility == Visibility.Visible)
                RefreshAllDiagramButtons(null, tabReport.PenButtons);
            _helpOverlay.UpdateLiveButtons(null, tabReport.PenButtons);

            if (PageArea.Visibility == Visibility.Visible)
            {
                TabletCanvas.HasLivePen = true;
                TabletCanvas.LivePenNormX = tabReport.Position.X / maxX;
                TabletCanvas.LivePenNormY = tabReport.Position.Y / maxY;
                TabletCanvas.LivePenPressure = tabReport.Pressure / maxP;
                TabletCanvas.Refresh();
            }

            if (PagePen.Visibility == Visibility.Visible)
            {
                double inNorm = tabReport.Pressure / maxP;
                double outNorm = PressureCurveFilter.EvaluateSpline(PressureCanvas.ControlPoints, inNorm);

                BarLivePressure.Maximum = maxP;
                BarLivePressure.Value = outNorm * maxP;
                TxtLivePressure.Text = $"{inNorm * 100:0}% → {outNorm * 100:0}%";
                TxtLivePos.Text = $"{tabReport.Position.X:0}, {tabReport.Position.Y:0}";
                PressureCanvas.LiveInputPressure = inNorm;
                PressureCanvas.Refresh();

                if (report is ITiltReport tilt)
                    TxtLiveTilt.Text = $"{tilt.Tilt.X:0}°, {tilt.Tilt.Y:0}°";

                var btns = new List<string>();
                if (tabReport.Pressure > 0) btns.Add("ペン先");
                for (int i = 0; i < tabReport.PenButtons.Length; i++)
                    if (tabReport.PenButtons[i]) btns.Add($"P{i + 1}");
                TxtLivePenBtns.Text = btns.Count > 0 ? string.Join("+", btns) : "ホバー";
            }
        }
        else if (report is OutOfRangeReport)
        {
            if (TabletCanvas.HasLivePen)
            {
                TabletCanvas.HasLivePen = false;
                TabletCanvas.Refresh();
            }
            if (PageKeys.Visibility == Visibility.Visible)
                RefreshAllDiagramButtons(null, [false, false]);
            if (PagePen.Visibility == Visibility.Visible && PressureCanvas.LiveInputPressure > 0)
            {
                PressureCanvas.LiveInputPressure = 0;
                PressureCanvas.Refresh();
                TxtLivePressure.Text = "0% → 0%";
                BarLivePressure.Value = 0;
            }
        }
    }

    // ==================== APP SETTINGS, THEME, SIDEBAR & SCALE ====================
    private void ApplySavedUiSettings()
    {
        _suppressUiEvents = true;
        try
        {
            var ui = UiSettings.Current;
            ApplyThemeUi(ui.IsLightTheme, save: false);
            ApplyScaleUi(ui.UiScale, save: false);
            ApplyAnimSpeedUi(ui.AnimationSpeed, save: false);
            ChkAlwaysExpandSidebar.IsChecked = ui.AlwaysExpandSidebar;
            ChkEnableAnimations.IsChecked = ui.EnableAnimations;
            PanelAnimSpeed.IsEnabled = ui.EnableAnimations;
            PanelAnimSpeed.Opacity = ui.EnableAnimations ? 1.0 : 0.45;
            ChkMinimizeToTray.IsChecked = ui.MinimizeToTray;
            ChkAutoStart.IsChecked = UiSettings.IsAutoStartEnabled();
            if (ui.AlwaysExpandSidebar)
                SetSidebarExpanded(true, instant: true);
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void Sidebar_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!UiSettings.Current.AlwaysExpandSidebar)
            SetSidebarExpanded(true);
    }

    private void Sidebar_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!UiSettings.Current.AlwaysExpandSidebar)
            SetSidebarExpanded(false);
    }

    private void SetSidebarExpanded(bool expanded, bool instant = false)
    {
        if (_sidebarExpanded == expanded && !instant) return;
        _sidebarExpanded = expanded;

        bool pinMode = UiSettings.Current.AlwaysExpandSidebar;
        MainContentGrid.Margin = new Thickness(pinMode ? 208 : 70, 10, 14, 10);
        double targetW = expanded ? 196 : 58;
        double targetBackdrop = (expanded && !pinMode) ? 1.0 : 0.0;

        if (instant || !UiSettings.Current.EnableAnimations)
        {
            SidebarBorder.BeginAnimation(WidthProperty, null);
            SidebarBorder.Width = targetW;
            SidebarBackdrop.BeginAnimation(OpacityProperty, null);
            SidebarBackdrop.Opacity = targetBackdrop;
        }
        else
        {
            double speed = Math.Clamp(UiSettings.Current.AnimationSpeed, 0.25, 4.0);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(180 / speed);
            SidebarBorder.BeginAnimation(WidthProperty, new DoubleAnimation(targetW, dur) { EasingFunction = ease });
            SidebarBackdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(targetBackdrop, dur) { EasingFunction = ease });
        }

        UnsavedBadge.Text = expanded ? "● 未保存" : "●";
    }

    private void BtnThemeDark_Click(object sender, RoutedEventArgs e) => ApplyThemeUi(false, save: true);
    private void BtnThemeLight_Click(object sender, RoutedEventArgs e) => ApplyThemeUi(true, save: true);

    private void ApplyThemeUi(bool light, bool save)
    {
        UiSettings.ApplyTheme(light, this);
        UiSettings.ApplyTitleBarTheme(light, _diagnosticsWindow);
        SidebarBackdrop.Background = new SolidColorBrush(light ? Color.FromArgb(0x30, 0x0F, 0x17, 0x2A) : Color.FromArgb(0x68, 0x00, 0x00, 0x00));
        BtnThemeDark.Style = (Style)FindResource(light ? "SecondaryButton" : "PrimaryButton");
        BtnThemeLight.Style = (Style)FindResource(light ? "PrimaryButton" : "SecondaryButton");
        if (light) BtnThemeDark.BorderThickness = new Thickness(0);
        else BtnThemeLight.BorderThickness = new Thickness(0);

        TabletCanvas.Refresh();
        DisplayCanvas.Refresh();
        KeysCanvas.Refresh();
        PressureCanvas.Refresh();
        _helpOverlay.UpdateIfVisible(_layerManager.ActiveLayer, _layerManager.ActiveLayerIndex, _layerManager.Layers.Count);

        if (save) UiSettings.Current.Save();
    }

    private void BtnScale_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && double.TryParse(btn.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double scale))
            ApplyScaleUi(scale, save: true);
    }

    private void ApplyScaleUi(double scale, bool save)
    {
        UiSettings.Current.UiScale = scale;
        RootScale.ScaleX = scale;
        RootScale.ScaleY = scale;
        _diagnosticsWindow?.ApplyScale(scale);

        bool s100 = Math.Abs(scale - 1.0) < 0.01;
        bool s115 = Math.Abs(scale - 1.15) < 0.01;
        bool s130 = Math.Abs(scale - 1.3) < 0.01;

        BtnScale100.Style = (Style)FindResource(s100 ? "PrimaryButton" : "SecondaryButton");
        BtnScale115.Style = (Style)FindResource(s115 ? "PrimaryButton" : "SecondaryButton");
        BtnScale130.Style = (Style)FindResource(s130 ? "PrimaryButton" : "SecondaryButton");
        if (!s100) BtnScale100.BorderThickness = new Thickness(0);
        if (!s115) BtnScale115.BorderThickness = new Thickness(0);
        if (!s130) BtnScale130.BorderThickness = new Thickness(0);

        if (save) UiSettings.Current.Save();
        UpdateResponsiveAreaLayout();
    }

    private void BtnAnimSpeed_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && double.TryParse(btn.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double speed))
            ApplyAnimSpeedUi(speed, save: true);
    }

    private void ApplyAnimSpeedUi(double speed, bool save)
    {
        UiSettings.Current.AnimationSpeed = speed;

        bool slow = speed < 0.75;
        bool fast = speed > 1.35;
        bool normal = !slow && !fast;

        BtnAnimSlow.Style = (Style)FindResource(slow ? "PrimaryButton" : "SecondaryButton");
        BtnAnimNormal.Style = (Style)FindResource(normal ? "PrimaryButton" : "SecondaryButton");
        BtnAnimFast.Style = (Style)FindResource(fast ? "PrimaryButton" : "SecondaryButton");
        if (!slow) BtnAnimSlow.BorderThickness = new Thickness(0);
        if (!normal) BtnAnimNormal.BorderThickness = new Thickness(0);
        if (!fast) BtnAnimFast.BorderThickness = new Thickness(0);

        if (save) UiSettings.Current.Save();
    }

    private void UiOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        UiSettings.Current.AlwaysExpandSidebar = ChkAlwaysExpandSidebar.IsChecked == true;
        UiSettings.Current.EnableAnimations = ChkEnableAnimations.IsChecked == true;
        UiSettings.Current.MinimizeToTray = ChkMinimizeToTray.IsChecked == true;
        PanelAnimSpeed.IsEnabled = UiSettings.Current.EnableAnimations;
        PanelAnimSpeed.Opacity = UiSettings.Current.EnableAnimations ? 1.0 : 0.45;
        UiSettings.Current.Save();

        SetSidebarExpanded(UiSettings.Current.AlwaysExpandSidebar);
    }

    private void ChkAutoStart_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        UiSettings.SetAutoStart(ChkAutoStart.IsChecked == true);
    }

    private void BtnOpenConfigFolder_Click(object sender, RoutedEventArgs e)
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenTabletDriver");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    private void BtnOpenDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        if (_diagnosticsWindow != null)
        {
            if (_diagnosticsWindow.WindowState == WindowState.Minimized)
                _diagnosticsWindow.WindowState = WindowState.Normal;
            _diagnosticsWindow.Activate();
            return;
        }

        _diagnosticsWindow = new DiagnosticsWindow();
        _diagnosticsWindow.LoadLogs(_logBuffer);
        _diagnosticsWindow.LogsCleared += () => _logBuffer.Clear();
        _diagnosticsWindow.Closed += (_, _) =>
        {
            _diagnosticsWindow = null;
            _ = SetTabletDebugSafeAsync(NeedsTabletDebug);
        };
        _diagnosticsWindow.Show();
        _ = SetTabletDebugSafeAsync(true);
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateResponsiveAreaLayout();

    private void UpdateResponsiveAreaLayout()
    {
        if (AreaSplitGrid == null) return;
        double effectiveW = (ActualWidth / Math.Max(0.5, RootScale.ScaleX)) - 58;
        bool shouldStack = effectiveW < 780;
        if (shouldStack == _isVerticalAreaLayout) return;

        _isVerticalAreaLayout = shouldStack;
        if (shouldStack)
        {
            AreaCol0.Width = new GridLength(1, GridUnitType.Star);
            AreaColGap.Width = new GridLength(0);
            AreaCol1.Width = new GridLength(0);
            AreaRow0.Height = new GridLength(1.2, GridUnitType.Star);
            AreaRowGap.Height = GridLength.Auto;
            AreaRow1.Height = new GridLength(1, GridUnitType.Star);

            Grid.SetRow(AreaDivider, 1);
            Grid.SetColumn(AreaDivider, 0);
            AreaDivider.Width = double.NaN;
            AreaDivider.Height = 1;
            AreaDivider.Margin = new Thickness(0, 8, 0, 8);

            Grid.SetRow(DisplayCard, 2);
            Grid.SetColumn(DisplayCard, 0);
        }
        else
        {
            AreaCol0.Width = new GridLength(1.28, GridUnitType.Star);
            AreaColGap.Width = GridLength.Auto;
            AreaCol1.Width = new GridLength(1, GridUnitType.Star);
            AreaRow0.Height = new GridLength(1, GridUnitType.Star);
            AreaRowGap.Height = new GridLength(0);
            AreaRow1.Height = new GridLength(0);

            Grid.SetRow(AreaDivider, 0);
            Grid.SetColumn(AreaDivider, 1);
            AreaDivider.Width = 1;
            AreaDivider.Height = double.NaN;
            AreaDivider.Margin = new Thickness(12, 0, 12, 0);

            Grid.SetRow(DisplayCard, 0);
            Grid.SetColumn(DisplayCard, 2);
        }
    }

    // ==================== EVENT HANDLERS ====================
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageArea == null || NavArea == null || NavKeys == null || NavPen == null || NavDiag == null) return;
        PageArea.Visibility = NavArea.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageKeys.Visibility = NavKeys.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PagePen.Visibility = NavPen.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageDiag.Visibility = NavDiag.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_isCapturingKey)
            ResetCaptureState();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_isCapturingKey)
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            _ = ApplyAndSaveAsync();
        }
    }

    private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isCapturingKey || _keyCaptureHook.HasRecordedKeys) return;

        // Clicking the record/stop button itself cancels recording instead of binding Left Click
        if (e.ChangedButton == System.Windows.Input.MouseButton.Left && BtnCaptureKey.IsMouseOver)
        {
            e.Handled = true;
            ResetCaptureState();
            return;
        }

        var mouseBtn = e.ChangedButton switch
        {
            System.Windows.Input.MouseButton.Left => (OpenTabletDriver.Plugin.Platform.Pointer.MouseButton?)OpenTabletDriver.Plugin.Platform.Pointer.MouseButton.Left,
            System.Windows.Input.MouseButton.Right => OpenTabletDriver.Plugin.Platform.Pointer.MouseButton.Right,
            System.Windows.Input.MouseButton.Middle => OpenTabletDriver.Plugin.Platform.Pointer.MouseButton.Middle,
            System.Windows.Input.MouseButton.XButton1 => OpenTabletDriver.Plugin.Platform.Pointer.MouseButton.Backward,
            System.Windows.Input.MouseButton.XButton2 => OpenTabletDriver.Plugin.Platform.Pointer.MouseButton.Forward,
            _ => null
        };

        if (mouseBtn == null) return;

        e.Handled = true;
        ResetCaptureState();
        ApplyBindingToSelected(BindingHelper.CreateMouse(mouseBtn.Value));
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_isCapturingKey || _keyCaptureHook.HasRecordedKeys || e.Delta == 0) return;

        e.Handled = true;
        ResetCaptureState();
        ApplyBindingToSelected(BindingHelper.CreateScroll(e.Delta > 0 ? "Up" : "Down"));
    }

    private void InlineNumeric_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void BtnModeWindowsInk_Click(object sender, RoutedEventArgs e)
    {
        if (_profile == null) return;
        _profile.OutputMode = new PluginSettingStore(typeof(WindowsInkMode));
        SyncUiFromProfile();
        SetUnsaved(true);
    }

    private void BtnModeAbsolute_Click(object sender, RoutedEventArgs e)
    {
        if (_profile == null) return;
        _profile.OutputMode = new PluginSettingStore(typeof(AbsoluteMode));
        SyncUiFromProfile();
        SetUnsaved(true);
    }

    private void BtnModeRelative_Click(object sender, RoutedEventArgs e)
    {
        if (_profile == null) return;
        _profile.OutputMode = new PluginSettingStore(typeof(RelativeMode));
        SyncUiFromProfile();
        SetUnsaved(true);
    }

    private void TabletCanvas_AreaChanged(double w, double h, double cx, double cy)
    {
        if (_profile?.AbsoluteModeSettings == null) return;
        _suppressUiEvents = true;
        var t = _profile.AbsoluteModeSettings.Tablet;
        t.Width = (float)Math.Round(w, 2);
        t.Height = (float)Math.Round(h, 2);
        t.X = (float)Math.Round(cx, 2);
        t.Y = (float)Math.Round(cy, 2);
        SyncTabletNumericTextBoxes();
        _suppressUiEvents = false;
        SetUnsaved(true);
    }

    private void TabletCanvas_RotationChanged(double deg)
    {
        if (_profile?.AbsoluteModeSettings == null) return;
        _suppressUiEvents = true;
        double norm = TabletAreaCanvas.NormalizeAngle180(deg);
        _profile.AbsoluteModeSettings.Tablet.Rotation = (float)norm;
        TxtTabRot.Text = norm.ToString("0.##", CultureInfo.InvariantCulture);
        _suppressUiEvents = false;
        SetUnsaved(true);
    }

    private void DisplayCanvas_AreaChanged(double w, double h, double cx, double cy)
    {
        if (_profile?.AbsoluteModeSettings == null) return;
        _suppressUiEvents = true;
        var d = _profile.AbsoluteModeSettings.Display;
        d.Width = (float)Math.Round(w, 0);
        d.Height = (float)Math.Round(h, 0);
        d.X = (float)Math.Round(cx, 0);
        d.Y = (float)Math.Round(cy, 0);
        TxtDispW.Text = d.Width.ToString("0", CultureInfo.InvariantCulture);
        TxtDispH.Text = d.Height.ToString("0", CultureInfo.InvariantCulture);
        TxtDispX.Text = d.X.ToString("0", CultureInfo.InvariantCulture);
        TxtDispY.Text = d.Y.ToString("0", CultureInfo.InvariantCulture);
        _suppressUiEvents = false;
        SetUnsaved(true);
    }

    private void BtnDisplayFull_Click(object sender, RoutedEventArgs e)
    {
        DisplayCanvas_AreaChanged(DisplayCanvas.VirtualWidth, DisplayCanvas.VirtualHeight,
            DisplayCanvas.VirtualWidth / 2.0, DisplayCanvas.VirtualHeight / 2.0);
        SyncCanvasesFromProfile();
    }

    private void BtnToggleUnit_Click(object sender, RoutedEventArgs e)
    {
        _tabletUnitIsPx = !_tabletUnitIsPx;
        SyncTabletNumericTextBoxes();
    }

    private void BtnTabletFull_Click(object sender, RoutedEventArgs e)
    {
        if (_profile?.AbsoluteModeSettings == null) return;
        var t = _profile.AbsoluteModeSettings.Tablet;
        t.Width = (float)TabletAreaCanvas.ActiveWidthMm;
        t.Height = (float)TabletAreaCanvas.ActiveHeightMm;
        t.X = t.Width / 2f;
        t.Y = t.Height / 2f;
        SyncUiFromProfile();
        SetUnsaved(true);
    }

    private void BtnMatchAspect_Click(object sender, RoutedEventArgs e)
    {
        if (_profile?.AbsoluteModeSettings == null) return;
        var d = _profile.AbsoluteModeSettings.Display;
        var t = _profile.AbsoluteModeSettings.Tablet;
        if (d.Height <= 0) return;

        float ratio = d.Width / d.Height;
        float maxW = (float)TabletAreaCanvas.ActiveWidthMm;
        float maxH = (float)TabletAreaCanvas.ActiveHeightMm;

        if (maxW / maxH > ratio)
        {
            t.Height = maxH;
            t.Width = maxH * ratio;
        }
        else
        {
            t.Width = maxW;
            t.Height = maxW / ratio;
        }
        t.X = maxW / 2f;
        t.Y = maxH / 2f;
        SyncUiFromProfile();
        SetUnsaved(true);
    }

    private void BtnTabletCenter_Click(object sender, RoutedEventArgs e)
    {
        if (_profile?.AbsoluteModeSettings == null) return;
        _profile.AbsoluteModeSettings.Tablet.X = (float)(TabletAreaCanvas.ActiveWidthMm / 2.0);
        _profile.AbsoluteModeSettings.Tablet.Y = (float)(TabletAreaCanvas.ActiveHeightMm / 2.0);
        SyncUiFromProfile();
        SetUnsaved(true);
    }

    private void TabletNumeric_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _profile?.AbsoluteModeSettings == null) return;
        var t = _profile.AbsoluteModeSettings.Tablet;
        double div = _tabletUnitIsPx ? TabletAreaCanvas.UnitsPerMm : 1.0;

        if (double.TryParse(TxtTabW.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double w))
            t.Width = (float)Math.Clamp(w / div, 1, TabletAreaCanvas.ActiveWidthMm);
        if (double.TryParse(TxtTabH.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double h))
            t.Height = (float)Math.Clamp(h / div, 1, TabletAreaCanvas.ActiveHeightMm);
        if (double.TryParse(TxtTabX.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double x))
            t.X = (float)Math.Clamp(x / div, 0, TabletAreaCanvas.ActiveWidthMm);
        if (double.TryParse(TxtTabY.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
            t.Y = (float)Math.Clamp(y / div, 0, TabletAreaCanvas.ActiveHeightMm);

        SyncTabletNumericTextBoxes();
        SyncCanvasesFromProfile();
        SetUnsaved(true);
    }

    private void TabletRotationNumeric_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _profile?.AbsoluteModeSettings == null) return;
        if (double.TryParse(TxtTabRot.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double deg))
        {
            double norm = TabletAreaCanvas.NormalizeAngle180(deg);
            _profile.AbsoluteModeSettings.Tablet.Rotation = (float)norm;
            TxtTabRot.Text = norm.ToString("0.##", CultureInfo.InvariantCulture);
            SyncCanvasesFromProfile();
            SetUnsaved(true);
        }
    }

    private void DisplayNumeric_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _profile?.AbsoluteModeSettings == null) return;
        var d = _profile.AbsoluteModeSettings.Display;
        if (float.TryParse(TxtDispW.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float w)) d.Width = Math.Max(1, w);
        if (float.TryParse(TxtDispH.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float h)) d.Height = Math.Max(1, h);
        if (float.TryParse(TxtDispX.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float x)) d.X = x;
        if (float.TryParse(TxtDispY.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float y)) d.Y = y;
        SyncCanvasesFromProfile();
        SetUnsaved(true);
    }

    private void AreaOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _profile?.AbsoluteModeSettings == null) return;
        _profile.AbsoluteModeSettings.LockAspectRatio = ChkLockAspect.IsChecked == true;
        _profile.AbsoluteModeSettings.EnableClipping = ChkClipping.IsChecked == true;
        _profile.AbsoluteModeSettings.EnableAreaLimiting = ChkAreaLimiting.IsChecked == true;
        TabletCanvas.LockAspectRatio = _profile.AbsoluteModeSettings.LockAspectRatio;
        SetUnsaved(true);
    }

    private void BtnCaptureKey_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedIndex < 0) return;

        if (_isCapturingKey)
        {
            ResetCaptureState();
        }
        else
        {
            _isCapturingKey = true;
            _keyCaptureHook.Start();
            UpdateCaptureVisual(true);
            TxtSelectedKeyCurrent.Text = "● 入力待ち...";
            UpdateSelectedShelfWidth();
        }
    }

    private void BtnPenDefaultBinding_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedIndex == TabletKeysCanvas.PenButton1Index)
            ApplyBindingToSelected(BindingHelper.CreateAdaptive(PenAction.BarrelButton1));
        else if (_selectedIndex == TabletKeysCanvas.PenButton2Index)
            ApplyBindingToSelected(BindingHelper.CreateAdaptive(PenAction.BarrelButton2));
    }

    private void BtnClearBinding_Click(object sender, RoutedEventArgs e) => ApplyBindingToSelected(null);

    private void BtnClearAllTouchBar_Click(object sender, RoutedEventArgs e)
    {
        if (_profile == null) return;
        while (_profile.BindingSettings.AuxButtons.Count < ArtisulA1201AuxReport.TotalButtonCount)
            _profile.BindingSettings.AuxButtons.Add(null);

        for (int i = 0; i < ArtisulA1201AuxReport.SoftKeyCount; i++)
            _profile.BindingSettings.AuxButtons[ArtisulA1201AuxReport.PhysicalButtonCount + i] = null;

        _layerManager.SyncActiveLayerFromProfile(_profile);
        _helpOverlay.UpdateIfVisible(_layerManager.ActiveLayer, _layerManager.ActiveLayerIndex, _layerManager.Layers.Count);
        RefreshAllDiagramButtons(null, null);
        RefreshSelectedBindingPanel();
        SetUnsaved(true);
    }

    private void BtnApplyTouchBarDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (_profile == null) return;
        while (_profile.BindingSettings.AuxButtons.Count < ArtisulA1201AuxReport.TotalButtonCount)
            _profile.BindingSettings.AuxButtons.Add(null);

        PluginSettingStore?[] defaults =
        [
            BindingHelper.CreateMultiKey("Control+S"),
            BindingHelper.CreateMultiKey("Control+Z"),
            BindingHelper.CreateMultiKey("Control+Y"),
            BindingHelper.CreateMultiKey("Control+C"),
            BindingHelper.CreateMultiKey("Control+V"),
            BindingHelper.CreateKey("B"),
            BindingHelper.CreateKey("E"),
            BindingHelper.CreateKey("Space"),
            BindingHelper.CreateMultiKey("Control+Minus"),
            BindingHelper.CreateMultiKey("Control+Plus"),
            BindingHelper.CreateKey("PreviousSong"),
            BindingHelper.CreateKey("PlayPause"),
            BindingHelper.CreateKey("NextSong"),
            BindingHelper.CreateKey("Mute"),
            BindingHelper.CreateKey("VolumeDown"),
            BindingHelper.CreateKey("VolumeUp"),
        ];

        for (int i = 0; i < defaults.Length; i++)
            _profile.BindingSettings.AuxButtons[8 + i] = defaults[i];

        _layerManager.SyncActiveLayerFromProfile(_profile);
        _helpOverlay.UpdateIfVisible(_layerManager.ActiveLayer, _layerManager.ActiveLayerIndex, _layerManager.Layers.Count);
        RefreshAllDiagramButtons(null, null);
        RefreshSelectedBindingPanel();
        SetUnsaved(true);
    }

    private void SliderTipThreshold_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _profile == null) return;
        float val = (float)Math.Round(SliderTipThreshold.Value, 1);
        _profile.BindingSettings.TipActivationThreshold = val;
        TxtTipThreshold.Text = $"{val:0.#}%";
        SetUnsaved(true);
    }

    private void PenOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _profile == null) return;
        _profile.BindingSettings.DisablePressure = ChkDisablePressure.IsChecked != true;
        _profile.BindingSettings.DisableTilt = ChkDisableTilt.IsChecked != true;
        SetUnsaved(true);
    }

    private void PressureCanvas_CurveChanged(IReadOnlyList<(double x, double y)> pts)
    {
        if (_profile == null) return;
        string serialized = PressureCurveFilter.SerializePoints(pts);
        var filter = _profile.Filters.FirstOrDefault(f => f?.Path == typeof(PressureCurveFilter).FullName);
        if (filter == null)
        {
            filter = new PluginSettingStore(typeof(PressureCurveFilter)) { Enable = true };
            _profile.Filters.Add(filter);
        }
        filter.Enable = true;
        var prop = filter[nameof(PressureCurveFilter.Points)];
        if (prop != null) prop.SetValue(serialized);
        else filter.Settings.Add(new PluginSetting(nameof(PressureCurveFilter.Points), serialized));
        SetUnsaved(true);
    }

    private void BtnPressurePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        (double x, double y)[] pts = btn.Tag?.ToString() switch
        {
            "soft" => [(0.0, 0.0), (0.35, 0.62), (1.0, 1.0)],
            "hard" => [(0.0, 0.0), (0.65, 0.35), (1.0, 1.0)],
            "scurve" => [(0.0, 0.0), (0.28, 0.16), (0.72, 0.84), (1.0, 1.0)],
            _ => [(0.0, 0.0), (0.5, 0.5), (1.0, 1.0)]
        };
        PressureCanvas.SetPoints(pts);
        PressureCanvas_CurveChanged(pts);
    }

    private async void BtnApplySave_Click(object sender, RoutedEventArgs e) => await ApplyAndSaveAsync();

    private async Task ApplyAndSaveAsync()
    {
        if (!_daemon.IsConnected || _settings == null) return;
        BtnApplySave.IsEnabled = false;
        try
        {
            if (_profile != null)
                _layerManager.SyncActiveLayerFromProfile(_profile);
            _layerManager.Save();

            await _daemon.Instance.SetTabletDebug(false);
            await _daemon.Instance.SetSettings(_settings);
            await _daemon.Instance.SaveSettings(_settings);
            await _daemon.Instance.SetTabletDebug(NeedsTabletDebug);
            SetUnsaved(false);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"設定の保存に失敗しました:\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BtnApplySave.IsEnabled = true;
        }
    }

    private async void BtnRedetect_Click(object sender, RoutedEventArgs e) => await RedetectTabletsAsync();

    private async Task RedetectTabletsAsync()
    {
        if (!_daemon.IsConnected) return;
        BtnRedetect.IsEnabled = false;
        try
        {
            await _daemon.Instance.SetTabletDebug(false);
            var tablets = (await _daemon.Instance.DetectTablets()).ToList();
            await LoadSettingsAndTabletAsync(tablets);
            if (_settings != null)
                await _daemon.Instance.SetSettings(_settings);
            await SetTabletDebugSafeAsync(NeedsTabletDebug);
        }
        catch (Exception ex)
        {
            SetStatus($"エラー: {ex.Message}", false);
        }
        finally
        {
            BtnRedetect.IsEnabled = true;
        }
    }

    private async void BtnResetSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!_daemon.IsConnected) return;
        if (MessageBox.Show("すべての設定を初期値に戻しますか？", "確認", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await _daemon.Instance.ResetSettings();
        var tablets = (await _daemon.Instance.GetTablets()).ToList();
        _settings = await _daemon.Instance.GetSettings();
        _profile = _settings.Profiles.FirstOrDefault(p => p.Tablet == tablets.FirstOrDefault()?.Properties.Name) ?? _settings.Profiles.FirstOrDefault();
        _layerManager.ResetToSingleDefault(_profile);
        await LoadSettingsAndTabletAsync(tablets);
    }

    private void SetStatus(string text, bool? ok)
    {
        StatusText.Text = text;
        StatusPill.ToolTip = text;
        StatusDot.Fill = ok switch
        {
            true => (Brush)FindResource("SuccessBrush"),
            false => (Brush)FindResource("DangerBrush"),
            null => (Brush)FindResource("WarningBrush")
        };
        _tray?.UpdateStatus(text);
    }

    private void SetUnsaved(bool unsaved)
    {
        UnsavedBadge.Visibility = unsaved ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AppendLog(LogMessage msg)
    {
        string line = $"[{msg.Time:HH:mm:ss}][{msg.Group}] {msg.Message}";
        while (_logBuffer.Count >= 400)
            _logBuffer.Dequeue();
        _logBuffer.Enqueue(line);
        _diagnosticsWindow?.AppendLogLine(line);
    }
}
