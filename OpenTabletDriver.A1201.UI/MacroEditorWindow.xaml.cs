using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenTabletDriver.A1201.UI.Services;
using OpenTabletDriver.Desktop.Binding;

namespace OpenTabletDriver.A1201.UI;

public partial class MacroEditorWindow : Window
{
    private readonly IReadOnlyList<ButtonLayer> _layers;
    private readonly KeyboardCaptureHook _captureHook = new();

    private readonly MacroDefinition _macro;
    private bool _editingRelease;
    private bool _isCapturingSingleKey;
    private bool _isRecordingContinuous;
    private uint? _lastRecordedTimestamp;

    public MacroDefinition? Result { get; private set; }

    public MacroEditorWindow(MacroDefinition? initial, IReadOnlyList<ButtonLayer> layers)
    {
        InitializeComponent();
        _layers = layers;
        _macro = initial?.Clone() ?? new MacroDefinition();

        double scale = UiSettings.Current.UiScale;
        RootScale.ScaleX = scale;
        RootScale.ScaleY = scale;
        UiSettings.ApplyTheme(UiSettings.Current.IsLightTheme, this);

        _captureHook.CaptureUpdated += keys => Dispatcher.BeginInvoke(() =>
        {
            if (_isCapturingSingleKey)
                TxtStatus.Text = $"キー入力待機中: {BindingHelper.FormatCapturedPreview(keys)} ...";
        });

        _captureHook.CaptureCompleted += keys => Dispatcher.BeginInvoke(() =>
        {
            if (!_isCapturingSingleKey) return;
            StopAllCapture();

            string canonical = BindingHelper.CanonicalizeKeys(keys);
            if (!string.IsNullOrWhiteSpace(canonical))
            {
                AddStep(new MacroStep
                {
                    Kind = MacroStepKind.KeyTap,
                    Keys = canonical
                });
            }
        });

        _captureHook.RawKeyRecorded += (etoKey, isDown, timestamp) => Dispatcher.BeginInvoke(() =>
        {
            if (!_isRecordingContinuous) return;

            if (ChkRecordDelays.IsChecked == true && _lastRecordedTimestamp.HasValue)
            {
                int delta = unchecked((int)(timestamp - _lastRecordedTimestamp.Value));
                if (delta >= 15 && delta <= 10000)
                {
                    CurrentSteps.Add(new MacroStep
                    {
                        Kind = MacroStepKind.Delay,
                        DelayMs = delta
                    });
                }
            }
            _lastRecordedTimestamp = timestamp;

            CurrentSteps.Add(new MacroStep
            {
                Kind = isDown ? MacroStepKind.KeyDown : MacroStepKind.KeyUp,
                Keys = etoKey
            });

            RefreshStepsList(scrollToBottom: true);
        });

        TxtMacroName.Text = _macro.Name;
        RefreshModeUi();
        RefreshStepsList();
    }

    private List<MacroStep> CurrentSteps =>
        _macro.IsPressRelease && _editingRelease ? _macro.ReleaseSteps : _macro.PressSteps;

    private void Window_Closed(object? sender, EventArgs e)
    {
        StopAllCapture();
        _captureHook.Dispose();
    }

    private void StopAllCapture()
    {
        _isCapturingSingleKey = false;
        _isRecordingContinuous = false;
        _lastRecordedTimestamp = null;
        _captureHook.Stop();

        IconMacroRecDot.Visibility = Visibility.Visible;
        IconMacroRecStop.Visibility = Visibility.Collapsed;
        TxtRecordMacro.Text = "連続記録";
        BtnAddKey.Content = "+ キー入力";
        UpdateStatusSummary();
    }

    // ==================== MODE & TABS ====================
    private void BtnModeOneShot_Click(object sender, RoutedEventArgs e)
    {
        StopAllCapture();
        _macro.Mode = MacroBinding.ModeOneShot;
        _editingRelease = false;
        RefreshModeUi();
        RefreshStepsList();
    }

    private void BtnModePressRelease_Click(object sender, RoutedEventArgs e)
    {
        StopAllCapture();
        _macro.Mode = MacroBinding.ModePressRelease;
        RefreshModeUi();
        RefreshStepsList();
    }

    private void BtnTabPress_Click(object sender, RoutedEventArgs e)
    {
        StopAllCapture();
        _editingRelease = false;
        RefreshModeUi();
        RefreshStepsList();
    }

    private void BtnTabRelease_Click(object sender, RoutedEventArgs e)
    {
        StopAllCapture();
        _editingRelease = true;
        RefreshModeUi();
        RefreshStepsList();
    }

    private void RefreshModeUi()
    {
        bool isPressRelease = _macro.IsPressRelease;

        BtnModeOneShot.Style = (Style)FindResource(isPressRelease ? "SecondaryButton" : "PrimaryButton");
        BtnModeOneShot.BorderThickness = new Thickness(0);
        BtnModePressRelease.Style = (Style)FindResource(isPressRelease ? "PrimaryButton" : "SecondaryButton");
        BtnModePressRelease.BorderThickness = new Thickness(0);

        PressReleaseTabBar.Visibility = isPressRelease ? Visibility.Visible : Visibility.Collapsed;

        if (isPressRelease)
        {
            BtnTabPress.Content = $"押したとき (Press: {_macro.PressSteps.Count})";
            BtnTabRelease.Content = $"離したとき (Release: {_macro.ReleaseSteps.Count})";
            BtnTabPress.Style = (Style)FindResource(_editingRelease ? "SecondaryButton" : "PrimaryButton");
            BtnTabRelease.Style = (Style)FindResource(_editingRelease ? "PrimaryButton" : "SecondaryButton");
            TxtStepsHeader.Text = _editingRelease ? "離したときのステップ" : "押したときのステップ";
        }
        else
        {
            TxtStepsHeader.Text = "ステップ一覧";
        }
    }

    // ==================== STEP LIST RENDERING ====================
    private void RefreshStepsList(bool scrollToBottom = false)
    {
        StepsPanel.Children.Clear();
        var steps = CurrentSteps;

        TxtStepCount.Text = $" ({steps.Count}件)";
        TxtEmptyHint.Visibility = steps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (_macro.IsPressRelease)
        {
            BtnTabPress.Content = $"押したとき (Press: {_macro.PressSteps.Count})";
            BtnTabRelease.Content = $"離したとき (Release: {_macro.ReleaseSteps.Count})";
        }

        for (int i = 0; i < steps.Count; i++)
        {
            StepsPanel.Children.Add(BuildStepRow(steps[i], i, steps.Count));
        }

        if (!_isCapturingSingleKey && !_isRecordingContinuous)
            UpdateStatusSummary();

        if (scrollToBottom)
            StepsScrollViewer.ScrollToEnd();
    }

    private Border BuildStepRow(MacroStep step, int index, int count)
    {
        var rowBorder = new Border
        {
            Background = (Brush)FindResource("BgElevatedBrush"),
            BorderBrush = (Brush)FindResource("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(10, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 5)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Index
        var idxText = new TextBlock
        {
            Text = $"{index + 1}.",
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(idxText, 0);
        grid.Children.Add(idxText);

        // Kind Badge
        var badge = new Border
        {
            Background = GetBadgeBackground(step.Kind),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = BindingHelper.FormatMacroStepBadge(step.Kind),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = GetBadgeForeground(step.Kind)
            }
        };
        Grid.SetColumn(badge, 1);
        grid.Children.Add(badge);

        // Content (inline editable for Delay, cycleable action for Key/Mouse)
        if (step.Kind == MacroStepKind.Delay)
        {
            var delayPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var tb = new TextBox
            {
                Text = Math.Clamp(step.DelayMs ?? 50, 1, 60000).ToString(),
                Width = 62,
                Padding = new Thickness(6, 2, 6, 2),
                FontSize = 12,
                HorizontalContentAlignment = HorizontalAlignment.Right
            };
            tb.LostFocus += (_, _) =>
            {
                if (int.TryParse(tb.Text.Trim(), out int ms))
                    step.DelayMs = Math.Clamp(ms, 1, 60000);
                tb.Text = Math.Clamp(step.DelayMs ?? 50, 1, 60000).ToString();
                UpdateStatusSummary();
            };
            delayPanel.Children.Add(tb);
            delayPanel.Children.Add(new TextBlock
            {
                Text = "ms 待機",
                FontSize = 12,
                Foreground = (Brush)FindResource("TextSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            });
            Grid.SetColumn(delayPanel, 2);
            grid.Children.Add(delayPanel);
        }
        else
        {
            var contentPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            contentPanel.Children.Add(new TextBlock
            {
                Text = BindingHelper.FormatMacroStep(step),
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Foreground = (Brush)FindResource("TextPrimaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            if (step.Kind is MacroStepKind.KeyTap or MacroStepKind.KeyDown or MacroStepKind.KeyUp)
            {
                var btnCycle = new Button
                {
                    Content = "動作切替",
                    Style = (Style)FindResource("SecondaryButton"),
                    Padding = new Thickness(6, 2, 6, 2),
                    FontSize = 10.5,
                    Margin = new Thickness(8, 0, 0, 0),
                    ToolTip = "タップ ⇔ 押す ⇔ 離す を切り替え"
                };
                btnCycle.Click += (_, _) =>
                {
                    step.Kind = step.Kind switch
                    {
                        MacroStepKind.KeyTap => MacroStepKind.KeyDown,
                        MacroStepKind.KeyDown => MacroStepKind.KeyUp,
                        _ => MacroStepKind.KeyTap
                    };
                    RefreshStepsList();
                };
                contentPanel.Children.Add(btnCycle);
            }
            else if (step.Kind is MacroStepKind.MouseClick or MacroStepKind.MouseDown or MacroStepKind.MouseUp)
            {
                var btnCycle = new Button
                {
                    Content = "動作切替",
                    Style = (Style)FindResource("SecondaryButton"),
                    Padding = new Thickness(6, 2, 6, 2),
                    FontSize = 10.5,
                    Margin = new Thickness(8, 0, 0, 0),
                    ToolTip = "クリック ⇔ 押す ⇔ 離す を切り替え"
                };
                btnCycle.Click += (_, _) =>
                {
                    step.Kind = step.Kind switch
                    {
                        MacroStepKind.MouseClick => MacroStepKind.MouseDown,
                        MacroStepKind.MouseDown => MacroStepKind.MouseUp,
                        _ => MacroStepKind.MouseClick
                    };
                    RefreshStepsList();
                };
                contentPanel.Children.Add(btnCycle);
            }

            Grid.SetColumn(contentPanel, 2);
            grid.Children.Add(contentPanel);
        }

        // Action Buttons (Up / Down / Delete)
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var btnUp = new Button
        {
            Content = "↑",
            Style = (Style)FindResource("IconButton"),
            Width = 24,
            Height = 24,
            FontSize = 11,
            Margin = new Thickness(0, 0, 3, 0),
            IsEnabled = index > 0,
            ToolTip = "上へ移動"
        };
        int capturedIdx = index;
        btnUp.Click += (_, _) => MoveStep(capturedIdx, -1);

        var btnDown = new Button
        {
            Content = "↓",
            Style = (Style)FindResource("IconButton"),
            Width = 24,
            Height = 24,
            FontSize = 11,
            Margin = new Thickness(0, 0, 3, 0),
            IsEnabled = index < count - 1,
            ToolTip = "下へ移動"
        };
        btnDown.Click += (_, _) => MoveStep(capturedIdx, 1);

        var btnDel = new Button
        {
            Content = "×",
            Style = (Style)FindResource("IconButton"),
            Width = 24,
            Height = 24,
            FontSize = 12,
            Foreground = (Brush)FindResource("DangerBrush"),
            ToolTip = "削除"
        };
        btnDel.Click += (_, _) =>
        {
            CurrentSteps.RemoveAt(capturedIdx);
            RefreshStepsList();
        };

        actions.Children.Add(btnUp);
        actions.Children.Add(btnDown);
        actions.Children.Add(btnDel);

        Grid.SetColumn(actions, 3);
        grid.Children.Add(actions);

        rowBorder.Child = grid;
        return rowBorder;
    }

    private Brush GetBadgeBackground(MacroStepKind kind) => kind switch
    {
        MacroStepKind.KeyTap or MacroStepKind.KeyDown or MacroStepKind.KeyUp => (Brush)FindResource("AccentMutedBrush"),
        MacroStepKind.MouseClick or MacroStepKind.MouseDown or MacroStepKind.MouseUp or MacroStepKind.MouseScroll =>
            new SolidColorBrush(Color.FromArgb(0x2A, 0x34, 0xD3, 0x99)),
        MacroStepKind.Delay => new SolidColorBrush(Color.FromArgb(0x2A, 0xFB, 0xBF, 0x24)),
        _ => (Brush)FindResource("BgHoverBrush")
    };

    private Brush GetBadgeForeground(MacroStepKind kind) => kind switch
    {
        MacroStepKind.KeyTap or MacroStepKind.KeyDown or MacroStepKind.KeyUp => (Brush)FindResource("AccentBrush"),
        MacroStepKind.MouseClick or MacroStepKind.MouseDown or MacroStepKind.MouseUp or MacroStepKind.MouseScroll =>
            (Brush)FindResource("SuccessBrush"),
        MacroStepKind.Delay => (Brush)FindResource("WarningBrush"),
        _ => (Brush)FindResource("TextPrimaryBrush")
    };

    private void MoveStep(int index, int delta)
    {
        var steps = CurrentSteps;
        int next = index + delta;
        if (next < 0 || next >= steps.Count) return;
        (steps[index], steps[next]) = (steps[next], steps[index]);
        RefreshStepsList();
    }

    private void AddStep(MacroStep step)
    {
        CurrentSteps.Add(step);
        RefreshStepsList(scrollToBottom: true);
    }

    private void UpdateStatusSummary()
    {
        int totalDelay = CurrentSteps
            .Where(s => s.Kind == MacroStepKind.Delay)
            .Sum(s => Math.Clamp(s.DelayMs ?? 50, 1, 60000));

        TxtStatus.Foreground = (Brush)FindResource("TextSecondaryBrush");
        TxtStatus.Text = totalDelay > 0
            ? $"待機合計: {totalDelay} ms"
            : "「動作切替」でタップ / 押す / 離すを変更できます";
    }

    // ==================== RECORDING & ADD ACTIONS ====================
    private void BtnRecordMacro_Click(object sender, RoutedEventArgs e)
    {
        if (_isRecordingContinuous)
        {
            StopAllCapture();
            return;
        }

        StopAllCapture();
        _isRecordingContinuous = true;
        _lastRecordedTimestamp = null;
        IconMacroRecDot.Visibility = Visibility.Collapsed;
        IconMacroRecStop.Visibility = Visibility.Visible;
        TxtRecordMacro.Text = "記録を停止";
        TxtStatus.Foreground = (Brush)FindResource("DangerBrush");
        TxtStatus.Text = "記録中... キーボード操作をそのまま記録します（「記録を停止」で終了）";
        _captureHook.StartContinuous();
    }

    private void BtnClearSteps_Click(object sender, RoutedEventArgs e)
    {
        StopAllCapture();
        if (CurrentSteps.Count == 0) return;
        CurrentSteps.Clear();
        RefreshStepsList();
    }

    private void BtnAddKey_Click(object sender, RoutedEventArgs e)
    {
        if (_isCapturingSingleKey)
        {
            StopAllCapture();
            return;
        }

        StopAllCapture();
        _isCapturingSingleKey = true;
        BtnAddKey.Content = "入力待ち... (キャンセル)";
        TxtStatus.Foreground = (Brush)FindResource("DangerBrush");
        TxtStatus.Text = "追加したいキー（または同時押し）を入力してください...";
        _captureHook.Start();
    }

    private void BtnAddMouse_Click(object sender, RoutedEventArgs e)
    {
        StopAllCapture();
        var menu = new ContextMenu();

        (string Label, string Button)[] buttons =
        [
            ("左クリック", "Left"),
            ("右クリック", "Right"),
            ("中クリック", "Middle"),
            ("戻る (マウス)", "Backward"),
            ("進む (マウス)", "Forward")
        ];

        foreach (var (label, btn) in buttons)
        {
            var capturedBtn = btn;
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => AddStep(new MacroStep { Kind = MacroStepKind.MouseClick, MouseButton = capturedBtn });
            menu.Items.Add(item);
        }

        var downFolder = new MenuItem { Header = "押す (MouseDown)" };
        var upFolder = new MenuItem { Header = "離す (MouseUp)" };
        foreach (var (label, btn) in buttons)
        {
            var capturedBtn = btn;
            var d = new MenuItem { Header = label };
            d.Click += (_, _) => AddStep(new MacroStep { Kind = MacroStepKind.MouseDown, MouseButton = capturedBtn });
            downFolder.Items.Add(d);

            var u = new MenuItem { Header = label };
            u.Click += (_, _) => AddStep(new MacroStep { Kind = MacroStepKind.MouseUp, MouseButton = capturedBtn });
            upFolder.Items.Add(u);
        }
        menu.Items.Add(downFolder);
        menu.Items.Add(upFolder);

        menu.PlacementTarget = BtnAddMouse;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.IsOpen = true;
    }

    private void BtnAddScroll_Click(object sender, RoutedEventArgs e)
    {
        StopAllCapture();
        var menu = new ContextMenu();

        (string Label, string Dir)[] dirs =
        [
            ("スクロール上", "Up"),
            ("スクロール下", "Down"),
            ("スクロール左", "Left"),
            ("スクロール右", "Right")
        ];

        foreach (var (label, dir) in dirs)
        {
            var capturedDir = dir;
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => AddStep(new MacroStep
            {
                Kind = MacroStepKind.MouseScroll,
                ScrollDirection = capturedDir,
                ScrollAmount = 120
            });
            menu.Items.Add(item);
        }

        menu.PlacementTarget = BtnAddScroll;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.IsOpen = true;
    }

    private void BtnAddLayer_Click(object sender, RoutedEventArgs e)
    {
        StopAllCapture();
        var menu = new ContextMenu();

        foreach (var layer in _layers)
        {
            var capturedId = layer.Id;
            var capturedName = layer.Name;
            var item = new MenuItem { Header = $"→ {capturedName}" };
            item.Click += (_, _) => AddStep(new MacroStep
            {
                Kind = MacroStepKind.LayerSwitch,
                LayerId = capturedId,
                LayerName = capturedName
            });
            menu.Items.Add(item);
        }

        menu.PlacementTarget = BtnAddLayer;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.IsOpen = true;
    }

    private void BtnAddDelay_Click(object sender, RoutedEventArgs e)
    {
        StopAllCapture();
        int ms = int.TryParse(TxtDelayMs.Text.Trim(), out int parsed) ? Math.Clamp(parsed, 1, 60000) : 50;
        TxtDelayMs.Text = ms.ToString();
        AddStep(new MacroStep
        {
            Kind = MacroStepKind.Delay,
            DelayMs = ms
        });
    }

    // ==================== SAVE / CANCEL ====================
    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        StopAllCapture();
        _macro.Name = TxtMacroName.Text.Trim();
        Result = _macro.Clone();
        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        StopAllCapture();
        DialogResult = false;
        Close();
    }
}
