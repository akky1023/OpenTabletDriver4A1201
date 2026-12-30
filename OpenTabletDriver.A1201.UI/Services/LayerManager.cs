using System.IO;
using Newtonsoft.Json;
using OpenTabletDriver.Configurations.Parsers.Artisul;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;

namespace OpenTabletDriver.A1201.UI.Services;

public sealed class ButtonLayer
{
    [JsonProperty("Id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    [JsonProperty("Name")]
    public string Name { get; set; } = "デフォルト";

    [JsonProperty("AuxButtons")]
    public List<PluginSettingStore?> AuxButtons { get; set; } = [];

    [JsonProperty("PenButtons")]
    public List<PluginSettingStore?> PenButtons { get; set; } = [];

    public void EnsureCapacity()
    {
        while (AuxButtons.Count < ArtisulA1201AuxReport.TotalButtonCount)
            AuxButtons.Add(null);
        while (PenButtons.Count < 2)
            PenButtons.Add(null);
    }
}

public sealed class LayerConfig
{
    [JsonProperty("ActiveLayerId")]
    public string ActiveLayerId { get; set; } = "";

    [JsonProperty("Layers")]
    public List<ButtonLayer> Layers { get; set; } = [];
}

public sealed class LayerManager
{
    private static string LayersPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenTabletDriver", "a1201-layers.json");

    public LayerConfig Config { get; private set; } = new();

    public IReadOnlyList<ButtonLayer> Layers => Config.Layers;

    public ButtonLayer ActiveLayer
    {
        get
        {
            var found = Config.Layers.FirstOrDefault(l => l.Id == Config.ActiveLayerId);
            if (found != null) return found;
            if (Config.Layers.Count == 0)
            {
                var def = new ButtonLayer { Name = "デフォルト" };
                def.EnsureCapacity();
                Config.Layers.Add(def);
            }
            Config.ActiveLayerId = Config.Layers[0].Id;
            return Config.Layers[0];
        }
    }

    public int ActiveLayerIndex
    {
        get
        {
            int idx = Config.Layers.FindIndex(l => l.Id == ActiveLayer.Id);
            return idx >= 0 ? idx : 0;
        }
    }

    public void LoadOrInitialize(Profile? profile)
    {
        LayerConfig? loaded = null;
        try
        {
            if (File.Exists(LayersPath))
                loaded = JsonConvert.DeserializeObject<LayerConfig>(File.ReadAllText(LayersPath));
        }
        catch
        {
            loaded = null;
        }

        if (loaded != null && loaded.Layers.Count > 0)
        {
            Config = loaded;
            foreach (var layer in Config.Layers)
                layer.EnsureCapacity();

            if (!Config.Layers.Any(l => l.Id == Config.ActiveLayerId))
                Config.ActiveLayerId = Config.Layers[0].Id;
        }
        else
        {
            var initial = new ButtonLayer { Name = "デフォルト" };
            if (profile != null)
            {
                initial.AuxButtons = profile.BindingSettings.AuxButtons.Select(CloneStore).ToList();
                initial.PenButtons = profile.BindingSettings.PenButtons.Select(CloneStore).ToList();
            }
            initial.EnsureCapacity();

            Config = new LayerConfig
            {
                ActiveLayerId = initial.Id,
                Layers = [initial]
            };
            Save();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LayersPath)!);
            File.WriteAllText(LayersPath, JsonConvert.SerializeObject(Config, Formatting.Indented));
        }
        catch
        {
        }
    }

    public ButtonLayer? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return Config.Layers.FirstOrDefault(l => l.Id == id);
    }

    public string ResolveLayerName(string? id, string? fallbackName = null)
    {
        var layer = FindById(id);
        if (layer != null) return layer.Name;
        return !string.IsNullOrWhiteSpace(fallbackName) ? $"{fallbackName} (削除済)" : "(不明なレイヤー)";
    }

    public bool SwitchTo(string layerId)
    {
        var target = FindById(layerId);
        if (target == null) return false;
        Config.ActiveLayerId = target.Id;
        return true;
    }

    public ButtonLayer AddLayer(string? name = null, bool copyFromActive = false)
    {
        var src = ActiveLayer;
        var layer = new ButtonLayer
        {
            Name = string.IsNullOrWhiteSpace(name) ? $"レイヤー {Config.Layers.Count + 1}" : name.Trim()
        };

        if (copyFromActive)
        {
            layer.AuxButtons = src.AuxButtons.Select(CloneStore).ToList();
            layer.PenButtons = src.PenButtons.Select(CloneStore).ToList();
        }
        else
        {
            layer.PenButtons = src.PenButtons.Select(CloneStore).ToList();
        }

        layer.EnsureCapacity();
        Config.Layers.Add(layer);
        Config.ActiveLayerId = layer.Id;
        return layer;
    }

    public bool DeleteLayer(string layerId)
    {
        if (Config.Layers.Count <= 1) return false;
        int idx = Config.Layers.FindIndex(l => l.Id == layerId);
        if (idx < 0) return false;

        Config.Layers.RemoveAt(idx);
        if (Config.ActiveLayerId == layerId)
        {
            int nextIdx = Math.Clamp(idx, 0, Config.Layers.Count - 1);
            Config.ActiveLayerId = Config.Layers[nextIdx].Id;
        }
        return true;
    }

    public void ApplyActiveLayerToProfile(Profile profile)
    {
        var layer = ActiveLayer;
        layer.EnsureCapacity();

        profile.BindingSettings.AuxButtons.Clear();
        for (int i = 0; i < ArtisulA1201AuxReport.TotalButtonCount; i++)
            profile.BindingSettings.AuxButtons.Add(CloneStore(layer.AuxButtons[i]));

        profile.BindingSettings.PenButtons.Clear();
        for (int i = 0; i < 2; i++)
            profile.BindingSettings.PenButtons.Add(CloneStore(layer.PenButtons[i]));
    }

    public void SyncActiveLayerFromProfile(Profile profile)
    {
        var layer = ActiveLayer;
        layer.EnsureCapacity();

        for (int i = 0; i < ArtisulA1201AuxReport.TotalButtonCount; i++)
            layer.AuxButtons[i] = i < profile.BindingSettings.AuxButtons.Count
                ? CloneStore(profile.BindingSettings.AuxButtons[i])
                : null;

        for (int i = 0; i < 2; i++)
            layer.PenButtons[i] = i < profile.BindingSettings.PenButtons.Count
                ? CloneStore(profile.BindingSettings.PenButtons[i])
                : null;
    }

    public void ResetToSingleDefault(Profile? profile)
    {
        var initial = new ButtonLayer { Name = "デフォルト" };
        if (profile != null)
        {
            initial.AuxButtons = profile.BindingSettings.AuxButtons.Select(CloneStore).ToList();
            initial.PenButtons = profile.BindingSettings.PenButtons.Select(CloneStore).ToList();
        }
        initial.EnsureCapacity();
        Config = new LayerConfig
        {
            ActiveLayerId = initial.Id,
            Layers = [initial]
        };
        Save();
    }

    public static PluginSettingStore? CloneStore(PluginSettingStore? store)
    {
        if (store == null) return null;
        return JsonConvert.DeserializeObject<PluginSettingStore>(JsonConvert.SerializeObject(store));
    }
}
