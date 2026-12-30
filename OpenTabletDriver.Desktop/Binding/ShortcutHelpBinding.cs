using System;
using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Attributes;
using OpenTabletDriver.Plugin.Tablet;

namespace OpenTabletDriver.Desktop.Binding
{
    [PluginName(PLUGIN_NAME)]
    public class ShortcutHelpBinding : IStateBinding
    {
        private const string PLUGIN_NAME = "Shortcut Help Binding";

        public const string ModeHold = "Hold";
        public const string ModeToggle = "Toggle";

        public static event Action<bool>? HoldStateChanged;
        public static event Action? ToggleRequested;

        [Property("Mode")]
        public string? Mode { set; get; } = ModeHold;

        public void Press(TabletReference tablet, IDeviceReport report)
        {
            if (string.Equals(Mode, ModeToggle, StringComparison.OrdinalIgnoreCase))
                ToggleRequested?.Invoke();
            else
                HoldStateChanged?.Invoke(true);
        }

        public void Release(TabletReference tablet, IDeviceReport report)
        {
            if (!string.Equals(Mode, ModeToggle, StringComparison.OrdinalIgnoreCase))
                HoldStateChanged?.Invoke(false);
        }

        public override string ToString() => $"{PLUGIN_NAME}: {Mode}";
    }
}
