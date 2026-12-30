using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using OpenTabletDriver.Desktop.Interop;
using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Attributes;
using OpenTabletDriver.Plugin.DependencyInjection;
using OpenTabletDriver.Plugin.Platform.Keyboard;
using OpenTabletDriver.Plugin.Platform.Pointer;
using OpenTabletDriver.Plugin.Tablet;

namespace OpenTabletDriver.Desktop.Binding
{
    public enum MacroStepKind
    {
        KeyTap,
        KeyDown,
        KeyUp,
        MouseClick,
        MouseDown,
        MouseUp,
        MouseScroll,
        Delay,
        LayerSwitch
    }

    public sealed class MacroStep
    {
        [JsonProperty("Kind")]
        public MacroStepKind Kind { get; set; }

        /// <summary>Key or '+'-separated keys (Eto key names, e.g. "Control+C").</summary>
        [JsonProperty("Keys", NullValueHandling = NullValueHandling.Ignore)]
        public string? Keys { get; set; }

        /// <summary>Mouse button name ("Left", "Right", "Middle", "Backward", "Forward").</summary>
        [JsonProperty("MouseButton", NullValueHandling = NullValueHandling.Ignore)]
        public string? MouseButton { get; set; }

        /// <summary>Scroll direction ("Up", "Down", "Left", "Right").</summary>
        [JsonProperty("ScrollDirection", NullValueHandling = NullValueHandling.Ignore)]
        public string? ScrollDirection { get; set; }

        /// <summary>Scroll amount in wheel units (default 120 = 1 notch).</summary>
        [JsonProperty("ScrollAmount", NullValueHandling = NullValueHandling.Ignore)]
        public int? ScrollAmount { get; set; }

        /// <summary>Delay duration in milliseconds (for Delay, or tap hold duration).</summary>
        [JsonProperty("DelayMs", NullValueHandling = NullValueHandling.Ignore)]
        public int? DelayMs { get; set; }

        /// <summary>Target layer ID for LayerSwitch.</summary>
        [JsonProperty("LayerId", NullValueHandling = NullValueHandling.Ignore)]
        public string? LayerId { get; set; }

        /// <summary>Fallback display name for LayerSwitch.</summary>
        [JsonProperty("LayerName", NullValueHandling = NullValueHandling.Ignore)]
        public string? LayerName { get; set; }

        public MacroStep Clone() => new()
        {
            Kind = Kind,
            Keys = Keys,
            MouseButton = MouseButton,
            ScrollDirection = ScrollDirection,
            ScrollAmount = ScrollAmount,
            DelayMs = DelayMs,
            LayerId = LayerId,
            LayerName = LayerName
        };
    }

    [PluginName(PLUGIN_NAME)]
    public class MacroBinding : IStateBinding
    {
        private const string PLUGIN_NAME = "Macro Binding";
        private const int DefaultTapHoldMs = 15;
        private const int DefaultScrollAmount = 120;

        public const string ModeOneShot = "OneShot";
        public const string ModePressRelease = "PressRelease";

        private readonly SemaphoreSlim _executionLock = new(1, 1);
        private List<MacroStep> _pressSteps = [];
        private List<MacroStep> _releaseSteps = [];
        private string? _pressStepsJson;
        private string? _releaseStepsJson;

        private IMouseButtonHandler? _fallbackMouseButton;
        private IMouseScrollHandler? _fallbackMouseScroll;

        [Resolved]
        public IVirtualKeyboard? Keyboard { set; get; }

        [Resolved]
        public IMouseButtonHandler? MousePointer { set; get; }

        [Resolved]
        public IMouseScrollHandler? ScrollPointer { set; get; }

        [Property("Name")]
        public string? Name { set; get; }

        [Property("Mode")]
        public string? Mode { set; get; } = ModeOneShot;

        [Property("PressSteps")]
        public string? PressStepsJson
        {
            get => _pressStepsJson;
            set
            {
                _pressStepsJson = value;
                _pressSteps = DeserializeSteps(value);
            }
        }

        [Property("ReleaseSteps")]
        public string? ReleaseStepsJson
        {
            get => _releaseStepsJson;
            set
            {
                _releaseStepsJson = value;
                _releaseSteps = DeserializeSteps(value);
            }
        }

        public void Press(TabletReference tablet, IDeviceReport report)
        {
            if (_pressSteps.Count == 0)
                return;

            var steps = _pressSteps.ToList();
            _ = ExecuteStepsAsync(steps);
        }

        public void Release(TabletReference tablet, IDeviceReport report)
        {
            if (!string.Equals(Mode, ModePressRelease, StringComparison.OrdinalIgnoreCase))
                return;

            if (_releaseSteps.Count == 0)
                return;

            var steps = _releaseSteps.ToList();
            _ = ExecuteStepsAsync(steps);
        }

        private async Task ExecuteStepsAsync(List<MacroStep> steps)
        {
            await _executionLock.WaitAsync().ConfigureAwait(false);
            try
            {
                foreach (var step in steps)
                {
                    await ExecuteStepAsync(step).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                Log.Write(nameof(MacroBinding), $"Macro execution error: {ex.Message}", LogLevel.Error);
            }
            finally
            {
                _executionLock.Release();
            }
        }

        private async Task ExecuteStepAsync(MacroStep step)
        {
            switch (step.Kind)
            {
                case MacroStepKind.KeyTap:
                {
                    var keys = ParseKeys(step.Keys);
                    if (keys.Length > 0 && Keyboard != null)
                    {
                        Keyboard.Press(keys);
                        try
                        {
                            int holdMs = Math.Clamp(step.DelayMs ?? DefaultTapHoldMs, 1, 5000);
                            await Task.Delay(holdMs).ConfigureAwait(false);
                        }
                        finally
                        {
                            Keyboard.Release(keys);
                        }
                    }
                    break;
                }

                case MacroStepKind.KeyDown:
                {
                    var keys = ParseKeys(step.Keys);
                    if (keys.Length > 0)
                        Keyboard?.Press(keys);
                    break;
                }

                case MacroStepKind.KeyUp:
                {
                    var keys = ParseKeys(step.Keys);
                    if (keys.Length > 0)
                        Keyboard?.Release(keys);
                    break;
                }

                case MacroStepKind.MouseClick:
                {
                    var handler = ResolveMouseButtonHandler();
                    if (handler != null && Enum.TryParse<MouseButton>(step.MouseButton, true, out var btn))
                    {
                        handler.MouseDown(btn);
                        FlushPointer(handler);
                        try
                        {
                            int holdMs = Math.Clamp(step.DelayMs ?? DefaultTapHoldMs, 1, 5000);
                            await Task.Delay(holdMs).ConfigureAwait(false);
                        }
                        finally
                        {
                            handler.MouseUp(btn);
                            FlushPointer(handler);
                        }
                    }
                    break;
                }

                case MacroStepKind.MouseDown:
                {
                    var handler = ResolveMouseButtonHandler();
                    if (handler != null && Enum.TryParse<MouseButton>(step.MouseButton, true, out var btn))
                    {
                        handler.MouseDown(btn);
                        FlushPointer(handler);
                    }
                    break;
                }

                case MacroStepKind.MouseUp:
                {
                    var handler = ResolveMouseButtonHandler();
                    if (handler != null && Enum.TryParse<MouseButton>(step.MouseButton, true, out var btn))
                    {
                        handler.MouseUp(btn);
                        FlushPointer(handler);
                    }
                    break;
                }

                case MacroStepKind.MouseScroll:
                {
                    var handler = ResolveMouseScrollHandler();
                    if (handler != null)
                    {
                        int amount = Math.Max(1, Math.Abs(step.ScrollAmount ?? DefaultScrollAmount));
                        switch (step.ScrollDirection)
                        {
                            case "Up":
                                handler.ScrollVertically(amount);
                                break;
                            case "Down":
                                handler.ScrollVertically(-amount);
                                break;
                            case "Right":
                                handler.ScrollHorizontally(amount);
                                break;
                            case "Left":
                                handler.ScrollHorizontally(-amount);
                                break;
                        }
                        FlushPointer(handler);
                    }
                    break;
                }

                case MacroStepKind.Delay:
                {
                    int ms = Math.Clamp(step.DelayMs ?? 50, 1, 60000);
                    await Task.Delay(ms).ConfigureAwait(false);
                    break;
                }

                case MacroStepKind.LayerSwitch:
                {
                    if (!string.IsNullOrWhiteSpace(step.LayerId))
                        LayerSwitchBinding.RequestSwitch(step.LayerId);
                    break;
                }
            }
        }

        private IMouseButtonHandler? ResolveMouseButtonHandler()
        {
            if (MousePointer != null)
                return MousePointer;

            return _fallbackMouseButton ??= DesktopInterop.AbsolutePointer as IMouseButtonHandler;
        }

        private IMouseScrollHandler? ResolveMouseScrollHandler()
        {
            if (ScrollPointer != null)
                return ScrollPointer;

            return _fallbackMouseScroll ??= DesktopInterop.AbsolutePointer as IMouseScrollHandler;
        }

        private static void FlushPointer(object pointer)
        {
            if (pointer is ISynchronousPointer sync)
                sync.Flush();
        }

        private string[] ParseKeys(string? str)
        {
            if (string.IsNullOrWhiteSpace(str) || Keyboard == null)
                return [];

            var parsed = str.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            return parsed.Where(k => Keyboard.SupportedKeys.Contains(k)).ToArray();
        }

        public static List<MacroStep> DeserializeSteps(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return [];

            try
            {
                return JsonConvert.DeserializeObject<List<MacroStep>>(json) ?? [];
            }
            catch
            {
                return [];
            }
        }

        public static string SerializeSteps(IReadOnlyList<MacroStep> steps)
        {
            return JsonConvert.SerializeObject(steps);
        }

        public override string ToString()
        {
            string label = string.IsNullOrWhiteSpace(Name) ? "Macro" : Name;
            return $"{PLUGIN_NAME}: {label} ({Mode})";
        }
    }
}
