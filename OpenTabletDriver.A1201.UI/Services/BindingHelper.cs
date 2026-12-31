using System.Windows.Input;
using OpenTabletDriver.Desktop.Binding;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletDriver.Plugin.Platform.Pointer;
using OtdKeyBinding = OpenTabletDriver.Desktop.Binding.KeyBinding;
using OtdMouseBinding = OpenTabletDriver.Desktop.Binding.MouseBinding;
using OtdMouseButton = OpenTabletDriver.Plugin.Platform.Pointer.MouseButton;

namespace OpenTabletDriver.A1201.UI.Services;

public record BindingPreset(string Label, string Category, Func<PluginSettingStore?> CreateStore);
public record BindingPresetFolder(string Name, List<BindingPreset> Items);

public sealed class MacroDefinition
{
    public string Name { get; set; } = "";
    public string Mode { get; set; } = MacroBinding.ModeOneShot;
    public List<MacroStep> PressSteps { get; set; } = [];
    public List<MacroStep> ReleaseSteps { get; set; } = [];

    public bool IsPressRelease =>
        string.Equals(Mode, MacroBinding.ModePressRelease, StringComparison.OrdinalIgnoreCase);

    public MacroDefinition Clone() => new()
    {
        Name = Name,
        Mode = Mode,
        PressSteps = PressSteps.Select(s => s.Clone()).ToList(),
        ReleaseSteps = ReleaseSteps.Select(s => s.Clone()).ToList()
    };
}

public static class BindingHelper
{
    public static Func<string?, string?, string>? LayerNameResolver { get; set; }

    public static string FormatBinding(PluginSettingStore? store)
    {
        if (store == null || string.IsNullOrWhiteSpace(store.Path))
            return "未割り当て";

        if (store.Path == typeof(MacroBinding).FullName)
        {
            var name = store[nameof(MacroBinding.Name)]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(name))
                return $"⚡ {name.Trim()}";

            var pressSteps = MacroBinding.DeserializeSteps(store[nameof(MacroBinding.PressStepsJson)]?.GetValue<string>());
            var releaseSteps = MacroBinding.DeserializeSteps(store[nameof(MacroBinding.ReleaseStepsJson)]?.GetValue<string>());
            int total = pressSteps.Count + releaseSteps.Count;
            return total > 0 ? $"⚡ マクロ ({total})" : "⚡ マクロ";
        }

        if (store.Path == typeof(LayerSwitchBinding).FullName)
        {
            var id = store[nameof(LayerSwitchBinding.LayerId)]?.GetValue<string>();
            var fallback = store[nameof(LayerSwitchBinding.LayerName)]?.GetValue<string>();
            var name = LayerNameResolver?.Invoke(id, fallback) ?? fallback ?? id ?? "?";
            return $"→ {name}";
        }

        if (store.Path == typeof(ShortcutHelpBinding).FullName)
        {
            var mode = store[nameof(ShortcutHelpBinding.Mode)]?.GetValue<string>();
            bool isToggle = string.Equals(mode, ShortcutHelpBinding.ModeToggle, StringComparison.OrdinalIgnoreCase);
            return isToggle ? "ヘルプ (切替)" : "ヘルプ (長押し)";
        }

        if (store.Path == typeof(OtdKeyBinding).FullName)
        {
            var key = store[nameof(OtdKeyBinding.Key)]?.GetValue<string>();
            return string.IsNullOrWhiteSpace(key) ? "未割り当て" : FormatKeyName(key);
        }

        if (store.Path == typeof(MultiKeyBinding).FullName)
        {
            var keys = store[nameof(MultiKeyBinding.Keys)]?.GetValue<string>();
            return string.IsNullOrWhiteSpace(keys) ? "未割り当て" : FormatMultiKey(keys);
        }

        if (store.Path == typeof(OtdMouseBinding).FullName)
        {
            var btn = store[nameof(OtdMouseBinding.Button)]?.GetValue<string>();
            return btn switch
            {
                "Left" => "左クリック",
                "Right" => "右クリック",
                "Middle" => "中クリック",
                "Backward" => "戻る (マウス)",
                "Forward" => "進む (マウス)",
                _ => $"マウス: {btn}"
            };
        }

        if (store.Path == typeof(MouseScrollBinding).FullName)
        {
            var dir = store[nameof(MouseScrollBinding.Direction)]?.GetValue<string>();
            return dir switch
            {
                "Up" => "スクロール上",
                "Down" => "スクロール下",
                "Left" => "スクロール左",
                "Right" => "スクロール右",
                _ => $"スクロール: {dir}"
            };
        }

        if (store.Path == typeof(AdaptiveBinding).FullName)
        {
            var action = store[nameof(AdaptiveBinding.Binding)]?.GetValue<string>();
            return action switch
            {
                "Tip" => "ペン先 (標準)",
                "Eraser" => "消しゴム (標準)",
                "BarrelButton1" => "ペンボタン1 (標準)",
                "BarrelButton2" => "ペンボタン2 (標準)",
                _ => $"標準: {action}"
            };
        }

        return store.Path.Split('.').Last();
    }

    public static string FormatShort(PluginSettingStore? store)
    {
        var full = FormatBinding(store);
        if (full == "未割り当て") return "—";
        return full.Length > 10 ? full[..9] + "…" : full;
    }

    private static string FormatMultiKey(string keys)
    {
        return string.Join("+", keys.Split('+').Select(k => FormatKeyName(k.Trim())));
    }

    private static string FormatKeyName(string key) => key switch
    {
        "Control" or "LeftControl" or "RightControl" => "Ctrl",
        "Shift" or "LeftShift" or "RightShift" => "Shift",
        "Alt" or "LeftAlt" or "RightAlt" => "Alt",
        "Application" or "LeftApplication" or "RightApplication" => "Win",
        "PlayPause" => "再生/一時停止",
        "PreviousSong" => "前の曲",
        "NextSong" => "次の曲",
        "StopSong" => "停止",
        "Mute" => "ミュート",
        "VolumeUp" => "音量+",
        "VolumeDown" => "音量-",
        "LeftBracket" => "[",
        "RightBracket" => "]",
        "Plus" or "Equal" => "+",
        "Minus" => "-",
        "Space" => "Space",
        "Backspace" => "BS",
        "Delete" => "Del",
        "Escape" => "Esc",
        "Enter" => "Enter",
        _ when key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1]) => key[1].ToString(),
        _ => key
    };

    private static void SetStoreProperty(PluginSettingStore store, string propertyName, object? value)
    {
        var existing = store[propertyName];
        if (existing != null)
            existing.SetValue(value);
        else
            store.Settings.Add(new PluginSetting(propertyName, value));
    }

    public static PluginSettingStore CreateKey(string etoKey)
    {
        var store = new PluginSettingStore(typeof(OtdKeyBinding));
        SetStoreProperty(store, nameof(OtdKeyBinding.Key), etoKey);
        return store;
    }

    public static PluginSettingStore CreateMultiKey(string keys)
    {
        var store = new PluginSettingStore(typeof(MultiKeyBinding));
        SetStoreProperty(store, nameof(MultiKeyBinding.Keys), keys);
        return store;
    }

    public static PluginSettingStore CreateMouse(OtdMouseButton button)
    {
        var store = new PluginSettingStore(typeof(OtdMouseBinding));
        SetStoreProperty(store, nameof(OtdMouseBinding.Button), button.ToString());
        return store;
    }

    public static PluginSettingStore CreateScroll(string direction)
    {
        var store = new PluginSettingStore(typeof(MouseScrollBinding));
        SetStoreProperty(store, nameof(MouseScrollBinding.Direction), direction);
        return store;
    }

    public static PluginSettingStore CreateAdaptive(PenAction action)
    {
        return new PluginSettingStore(new AdaptiveBinding(action));
    }

    public static PluginSettingStore CreateLayerSwitch(string layerId, string layerName)
    {
        var store = new PluginSettingStore(typeof(LayerSwitchBinding));
        SetStoreProperty(store, nameof(LayerSwitchBinding.LayerId), layerId);
        SetStoreProperty(store, nameof(LayerSwitchBinding.LayerName), layerName);
        return store;
    }

    public static PluginSettingStore CreateShortcutHelp(bool toggleMode)
    {
        var store = new PluginSettingStore(typeof(ShortcutHelpBinding));
        SetStoreProperty(store, nameof(ShortcutHelpBinding.Mode),
            toggleMode ? ShortcutHelpBinding.ModeToggle : ShortcutHelpBinding.ModeHold);
        return store;
    }

    public static bool IsShortcutHelp(PluginSettingStore? store, out bool isToggle)
    {
        isToggle = false;
        if (store == null || store.Path != typeof(ShortcutHelpBinding).FullName)
            return false;
        var mode = store[nameof(ShortcutHelpBinding.Mode)]?.GetValue<string>();
        isToggle = string.Equals(mode, ShortcutHelpBinding.ModeToggle, StringComparison.OrdinalIgnoreCase);
        return true;
    }

    public static bool IsLayerSwitch(PluginSettingStore? store) =>
        store?.Path == typeof(LayerSwitchBinding).FullName;

    public static bool IsMacro(PluginSettingStore? store) =>
        store?.Path == typeof(MacroBinding).FullName;

    public static PluginSettingStore CreateMacro(MacroDefinition def)
    {
        var store = new PluginSettingStore(typeof(MacroBinding));
        SetStoreProperty(store, nameof(MacroBinding.Name), def.Name?.Trim() ?? "");
        SetStoreProperty(store, nameof(MacroBinding.Mode),
            def.IsPressRelease ? MacroBinding.ModePressRelease : MacroBinding.ModeOneShot);
        SetStoreProperty(store, nameof(MacroBinding.PressStepsJson), MacroBinding.SerializeSteps(def.PressSteps));
        SetStoreProperty(store, nameof(MacroBinding.ReleaseStepsJson), MacroBinding.SerializeSteps(def.ReleaseSteps));
        return store;
    }

    public static bool TryGetMacro(PluginSettingStore? store, out MacroDefinition def)
    {
        if (store == null || store.Path != typeof(MacroBinding).FullName)
        {
            def = new MacroDefinition();
            return false;
        }

        var name = store[nameof(MacroBinding.Name)]?.GetValue<string>() ?? "";
        var mode = store[nameof(MacroBinding.Mode)]?.GetValue<string>() ?? MacroBinding.ModeOneShot;
        var pressJson = store[nameof(MacroBinding.PressStepsJson)]?.GetValue<string>();
        var releaseJson = store[nameof(MacroBinding.ReleaseStepsJson)]?.GetValue<string>();

        def = new MacroDefinition
        {
            Name = name,
            Mode = string.Equals(mode, MacroBinding.ModePressRelease, StringComparison.OrdinalIgnoreCase)
                ? MacroBinding.ModePressRelease
                : MacroBinding.ModeOneShot,
            PressSteps = MacroBinding.DeserializeSteps(pressJson),
            ReleaseSteps = MacroBinding.DeserializeSteps(releaseJson)
        };
        return true;
    }

    public static string FormatMouseButtonName(string? btn) => btn switch
    {
        "Left" => "左クリック",
        "Right" => "右クリック",
        "Middle" => "中クリック",
        "Backward" => "戻る (マウス)",
        "Forward" => "進む (マウス)",
        _ => $"マウス: {btn}"
    };

    public static string FormatScrollDirectionName(string? dir) => dir switch
    {
        "Up" => "スクロール上",
        "Down" => "スクロール下",
        "Left" => "スクロール左",
        "Right" => "スクロール右",
        _ => $"スクロール: {dir}"
    };

    public static string FormatMacroStepBadge(MacroStepKind kind) => kind switch
    {
        MacroStepKind.KeyTap => "キー",
        MacroStepKind.KeyDown => "キー押下",
        MacroStepKind.KeyUp => "キー解放",
        MacroStepKind.MouseClick => "マウス",
        MacroStepKind.MouseDown => "マウス押下",
        MacroStepKind.MouseUp => "マウス解放",
        MacroStepKind.MouseScroll => "スクロール",
        MacroStepKind.Delay => "待機",
        MacroStepKind.LayerSwitch => "レイヤー",
        _ => "操作"
    };

    public static string FormatMacroStep(MacroStep step) => step.Kind switch
    {
        MacroStepKind.KeyTap => string.IsNullOrWhiteSpace(step.Keys)
            ? "(未設定)"
            : $"{FormatMultiKey(step.Keys)} (タップ)",
        MacroStepKind.KeyDown => string.IsNullOrWhiteSpace(step.Keys)
            ? "(未設定)"
            : $"{FormatMultiKey(step.Keys)} を押す",
        MacroStepKind.KeyUp => string.IsNullOrWhiteSpace(step.Keys)
            ? "(未設定)"
            : $"{FormatMultiKey(step.Keys)} を離す",
        MacroStepKind.MouseClick => $"{FormatMouseButtonName(step.MouseButton)}",
        MacroStepKind.MouseDown => $"{FormatMouseButtonName(step.MouseButton)} を押す",
        MacroStepKind.MouseUp => $"{FormatMouseButtonName(step.MouseButton)} を離す",
        MacroStepKind.MouseScroll => step.ScrollAmount is int amt && amt != 120
            ? $"{FormatScrollDirectionName(step.ScrollDirection)} ({amt})"
            : FormatScrollDirectionName(step.ScrollDirection),
        MacroStepKind.Delay => $"{Math.Clamp(step.DelayMs ?? 50, 1, 60000)} ms",
        MacroStepKind.LayerSwitch =>
            $"→ {LayerNameResolver?.Invoke(step.LayerId, step.LayerName) ?? step.LayerName ?? step.LayerId ?? "?"}",
        _ => step.Kind.ToString()
    };

    public static string CanonicalizeKeys(IReadOnlyList<string> keys)
    {
        static int KeyOrder(string k) => k switch
        {
            "Control" => 0,
            "Shift" => 1,
            "Alt" => 2,
            "Application" => 3,
            _ => 4
        };

        var ordered = keys
            .Distinct()
            .Select((k, i) => (Key: k, Order: KeyOrder(k), Index: i))
            .OrderBy(x => x.Order)
            .ThenBy(x => x.Index)
            .Select(x => x.Key);

        return string.Join("+", ordered);
    }

    public static List<BindingPresetFolder> BuildPresetFolders(IReadOnlyList<ButtonLayer> layers, string? currentLayerId)
    {
        var layerItems = new List<BindingPreset>();
        foreach (var layer in layers)
        {
            var capturedId = layer.Id;
            var capturedName = layer.Name;
            string suffix = layer.Id == currentLayerId ? " (現在)" : "";
            layerItems.Add(new BindingPreset($"→ {capturedName}{suffix}", "レイヤー移動", () => CreateLayerSwitch(capturedId, capturedName)));
        }

        var mediaItems = new List<BindingPreset>
        {
            new("再生 / 一時停止", "メディア", () => CreateKey("PlayPause")),
            new("前の曲", "メディア", () => CreateKey("PreviousSong")),
            new("次の曲", "メディア", () => CreateKey("NextSong")),
            new("ミュート", "メディア", () => CreateKey("Mute")),
            new("音量アップ", "メディア", () => CreateKey("VolumeUp")),
            new("音量ダウン", "メディア", () => CreateKey("VolumeDown")),
        };

        var otherItems = new List<BindingPreset>
        {
            new("ヘルプ表示", "その他", () => CreateShortcutHelp(toggleMode: false)),
        };

        return
        [
            new BindingPresetFolder("レイヤー移動", layerItems),
            new BindingPresetFolder("メディア", mediaItems),
            new BindingPresetFolder("その他", otherItems),
        ];
    }

    public static PluginSettingStore? FromCapturedKeys(IReadOnlyList<string> capturedKeys)
    {
        if (capturedKeys.Count == 0)
            return null;

        // Place modifier keys first in canonical order, then remaining keys in press order
        static int KeyOrder(string k) => k switch
        {
            "Control" => 0,
            "Shift" => 1,
            "Alt" => 2,
            "Application" => 3,
            _ => 4
        };

        var ordered = capturedKeys
            .Distinct()
            .Select((k, i) => (Key: k, Order: KeyOrder(k), Index: i))
            .OrderBy(x => x.Order)
            .ThenBy(x => x.Index)
            .Select(x => x.Key)
            .ToList();

        return ordered.Count == 1
            ? CreateKey(ordered[0])
            : CreateMultiKey(string.Join("+", ordered));
    }

    public static string FormatCapturedPreview(IReadOnlyList<string> capturedKeys)
    {
        return string.Join("+", capturedKeys.Distinct().Select(FormatKeyName));
    }

    public static string? WpfKeyToEtoKey(Key key)
    {
        if (key >= Key.A && key <= Key.Z) return key.ToString();
        if (key >= Key.D0 && key <= Key.D9) return key.ToString();
        if (key >= Key.F1 && key <= Key.F24) return key.ToString();
        if (key >= Key.NumPad0 && key <= Key.NumPad9) return "Keypad" + (key - Key.NumPad0);

        return key switch
        {
            Key.LeftCtrl or Key.RightCtrl => "Control",
            Key.LeftShift or Key.RightShift => "Shift",
            Key.LeftAlt or Key.RightAlt => "Alt",
            Key.LWin or Key.RWin => "Application",
            Key.Space => "Space",
            Key.Enter => "Enter",
            Key.Escape => "Escape",
            Key.Tab => "Tab",
            Key.Back => "Backspace",
            Key.Delete => "Delete",
            Key.Insert => "Insert",
            Key.Home => "Home",
            Key.End => "End",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Left => "Left",
            Key.Right => "Right",
            Key.OemMinus => "Minus",
            Key.OemPlus => "Plus",
            Key.OemOpenBrackets => "LeftBracket",
            Key.OemCloseBrackets => "RightBracket",
            Key.OemComma => "Comma",
            Key.OemPeriod => "Period",
            Key.OemQuestion => "Slash",
            Key.OemSemicolon => "Semicolon",
            Key.OemQuotes => "Quote",
            Key.OemPipe => "Backslash",
            Key.OemTilde => "Grave",
            Key.VolumeMute => "Mute",
            Key.VolumeDown => "VolumeDown",
            Key.VolumeUp => "VolumeUp",
            Key.MediaPlayPause => "PlayPause",
            Key.MediaPreviousTrack => "PreviousSong",
            Key.MediaNextTrack => "NextSong",
            Key.MediaStop => "StopSong",
            _ => null
        };
    }

    public static readonly List<BindingPreset> CommonPresets = [];
}
