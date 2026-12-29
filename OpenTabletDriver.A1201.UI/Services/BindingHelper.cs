using System.Windows.Input;
using OpenTabletDriver.Desktop.Binding;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletDriver.Plugin.Platform.Pointer;
using OtdKeyBinding = OpenTabletDriver.Desktop.Binding.KeyBinding;
using OtdMouseBinding = OpenTabletDriver.Desktop.Binding.MouseBinding;
using OtdMouseButton = OpenTabletDriver.Plugin.Platform.Pointer.MouseButton;

namespace OpenTabletDriver.A1201.UI.Services;

public record BindingPreset(string Label, string Category, Func<PluginSettingStore?> CreateStore);

public static class BindingHelper
{
    public static string FormatBinding(PluginSettingStore? store)
    {
        if (store == null || string.IsNullOrWhiteSpace(store.Path))
            return "未割り当て";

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

    public static PluginSettingStore? FromKeyEvent(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Ignore pure modifier presses so user can hold Ctrl/Shift/Alt and press another key
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return null;

        var etoKey = WpfKeyToEtoKey(key);
        if (etoKey == null)
            return null;

        var mods = new List<string>();
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods.Add("Control");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods.Add("Shift");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods.Add("Alt");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods.Add("Application");

        if (mods.Count > 0)
        {
            mods.Add(etoKey);
            return CreateMultiKey(string.Join("+", mods));
        }

        return CreateKey(etoKey);
    }

    public static string? WpfKeyToEtoKey(Key key)
    {
        if (key >= Key.A && key <= Key.Z) return key.ToString();
        if (key >= Key.D0 && key <= Key.D9) return key.ToString();
        if (key >= Key.F1 && key <= Key.F24) return key.ToString();
        if (key >= Key.NumPad0 && key <= Key.NumPad9) return "Keypad" + (key - Key.NumPad0);

        return key switch
        {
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

    public static readonly List<BindingPreset> CommonPresets =
    [
        new("未割り当て (無効)", "基本", () => null),
        new("元に戻す (Ctrl+Z)", "編集", () => CreateMultiKey("Control+Z")),
        new("やり直し (Ctrl+Y)", "編集", () => CreateMultiKey("Control+Y")),
        new("やり直し (Ctrl+Shift+Z)", "編集", () => CreateMultiKey("Control+Shift+Z")),
        new("保存 (Ctrl+S)", "編集", () => CreateMultiKey("Control+S")),
        new("コピー (Ctrl+C)", "編集", () => CreateMultiKey("Control+C")),
        new("貼り付け (Ctrl+V)", "編集", () => CreateMultiKey("Control+V")),
        new("切り取り (Ctrl+X)", "編集", () => CreateMultiKey("Control+X")),
        new("拡大 (Ctrl++)", "お絵かき", () => CreateMultiKey("Control+Plus")),
        new("縮小 (Ctrl+-)", "お絵かき", () => CreateMultiKey("Control+Minus")),
        new("ブラシサイズ小 ([)", "お絵かき", () => CreateKey("LeftBracket")),
        new("ブラシサイズ大 (])", "お絵かき", () => CreateKey("RightBracket")),
        new("ブラシ (B)", "お絵かき", () => CreateKey("B")),
        new("消しゴム (E)", "お絵かき", () => CreateKey("E")),
        new("手のひら (Space)", "お絵かき", () => CreateKey("Space")),
        new("スポイト (Alt)", "お絵かき", () => CreateKey("Alt")),
        new("Shift (直線など)", "修飾", () => CreateKey("Shift")),
        new("Ctrl", "修飾", () => CreateKey("Control")),
        new("左クリック", "マウス", () => CreateMouse(OtdMouseButton.Left)),
        new("右クリック", "マウス", () => CreateMouse(OtdMouseButton.Right)),
        new("中クリック", "マウス", () => CreateMouse(OtdMouseButton.Middle)),
        new("スクロール上", "マウス", () => CreateScroll("Up")),
        new("スクロール下", "マウス", () => CreateScroll("Down")),
        new("再生 / 一時停止", "メディア", () => CreateKey("PlayPause")),
        new("前の曲", "メディア", () => CreateKey("PreviousSong")),
        new("次の曲", "メディア", () => CreateKey("NextSong")),
        new("ミュート", "メディア", () => CreateKey("Mute")),
        new("音量アップ", "メディア", () => CreateKey("VolumeUp")),
        new("音量ダウン", "メディア", () => CreateKey("VolumeDown")),
        new("タスクビュー (Win+Tab)", "システム", () => CreateMultiKey("Application+Tab")),
        new("デスクトップ表示 (Win+D)", "システム", () => CreateMultiKey("Application+D")),
    ];
}
