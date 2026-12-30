using System;
using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Attributes;
using OpenTabletDriver.Plugin.Tablet;

namespace OpenTabletDriver.Desktop.Binding
{
    [PluginName(PLUGIN_NAME)]
    public class LayerSwitchBinding : IStateBinding
    {
        private const string PLUGIN_NAME = "Layer Switch Binding";

        public static event Action<string>? LayerSwitchRequested;

        public static void RequestSwitch(string layerId)
        {
            if (!string.IsNullOrWhiteSpace(layerId))
                LayerSwitchRequested?.Invoke(layerId);
        }

        [Property("LayerId")]
        public string? LayerId { set; get; }

        [Property("LayerName")]
        public string? LayerName { set; get; }

        public void Press(TabletReference tablet, IDeviceReport report)
        {
            if (!string.IsNullOrWhiteSpace(LayerId))
                LayerSwitchRequested?.Invoke(LayerId);
        }

        public void Release(TabletReference tablet, IDeviceReport report)
        {
        }

        public override string ToString() => $"{PLUGIN_NAME}: {LayerName ?? LayerId}";
    }
}
