using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace OpenTabletDriver.A1201.UI.Services;

public sealed class UiSettings
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "OpenTabletDriver.A1201";

    public static UiSettings Current { get; private set; } = Load();

    public bool IsLightTheme { get; set; } = false;
    public double UiScale { get; set; } = 1.0;
    public bool AlwaysExpandSidebar { get; set; } = false;
    public bool MinimizeToTray { get; set; } = true;
    public bool StopDaemonOnClose { get; set; } = false;

    private static string SettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenTabletDriver", "a1201-ui.json");

    public static UiSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(SettingsPath));
                if (loaded != null) return loaded;
            }
        }
        catch { }
        return new UiSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(RunValueName) is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch { return false; }
    }

    public static void SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            if (key == null) return;
            if (enabled)
            {
                string exe = Path.Combine(AppContext.BaseDirectory, "OpenTabletDriver.Daemon.exe");
                if (!File.Exists(exe))
                    exe = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "OpenTabletDriver.Daemon", "bin", "Debug", "net10.0", "OpenTabletDriver.Daemon.exe"));
                if (File.Exists(exe))
                    key.SetValue(RunValueName, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(RunValueName, false);
            }
        }
        catch { }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void ApplyTheme(bool light, Window? window)
    {
        Current.IsLightTheme = light;
        var res = Application.Current.Resources;

        static void SetBrush(ResourceDictionary r, object key, byte R, byte G, byte B, byte A = 255)
        {
            var brush = new SolidColorBrush(Color.FromArgb(A, R, G, B));
            brush.Freeze();
            r[key] = brush;
        }

        if (light)
        {
            SetBrush(res, "BgBaseBrush", 0xF1, 0xF5, 0xF9);
            SetBrush(res, "BgSidebarBrush", 0xE8, 0xEE, 0xF6);
            SetBrush(res, "BgCardBrush", 0xFF, 0xFF, 0xFF);
            SetBrush(res, "BgElevatedBrush", 0xF1, 0xF5, 0xF9);
            SetBrush(res, "BgHoverBrush", 0xE2, 0xE8, 0xF0);
            SetBrush(res, "BorderSubtleBrush", 0xD6, 0xDF, 0xEC);
            SetBrush(res, "BorderStrongBrush", 0xB4, 0xC2, 0xD6);
            SetBrush(res, "AccentBrush", 0x25, 0x63, 0xEB);
            SetBrush(res, "AccentHoverBrush", 0x3B, 0x82, 0xF6);
            SetBrush(res, "AccentMutedBrush", 0x25, 0x63, 0xEB, 0x22);
            SetBrush(res, "SuccessBrush", 0x05, 0x96, 0x69);
            SetBrush(res, "WarningBrush", 0xD9, 0x77, 0x06);
            SetBrush(res, "DangerBrush", 0xDC, 0x26, 0x26);
            SetBrush(res, "TextPrimaryBrush", 0x1E, 0x29, 0x3B);
            SetBrush(res, "TextSecondaryBrush", 0x47, 0x55, 0x69);
            SetBrush(res, "TextMutedBrush", 0x64, 0x74, 0x8B);

            SetBrush(res, SystemColors.WindowBrushKey, 0xFF, 0xFF, 0xFF);
            SetBrush(res, SystemColors.WindowTextBrushKey, 0x0F, 0x17, 0x2A);
            SetBrush(res, SystemColors.ControlBrushKey, 0xF1, 0xF5, 0xF9);
            SetBrush(res, SystemColors.HighlightBrushKey, 0x25, 0x63, 0xEB);
            SetBrush(res, SystemColors.InactiveSelectionHighlightBrushKey, 0xE2, 0xE8, 0xF0);
        }
        else
        {
            SetBrush(res, "BgBaseBrush", 0x11, 0x13, 0x18);
            SetBrush(res, "BgSidebarBrush", 0x16, 0x19, 0x22);
            SetBrush(res, "BgCardBrush", 0x1C, 0x20, 0x2B);
            SetBrush(res, "BgElevatedBrush", 0x25, 0x2A, 0x38);
            SetBrush(res, "BgHoverBrush", 0x2D, 0x34, 0x46);
            SetBrush(res, "BorderSubtleBrush", 0x2B, 0x31, 0x42);
            SetBrush(res, "BorderStrongBrush", 0x3E, 0x47, 0x5E);
            SetBrush(res, "AccentBrush", 0x4F, 0x8C, 0xFF);
            SetBrush(res, "AccentHoverBrush", 0x6A, 0xA0, 0xFF);
            SetBrush(res, "AccentMutedBrush", 0x4F, 0x8C, 0xFF, 0x2A);
            SetBrush(res, "SuccessBrush", 0x34, 0xD3, 0x99);
            SetBrush(res, "WarningBrush", 0xFB, 0xBF, 0x24);
            SetBrush(res, "DangerBrush", 0xF8, 0x71, 0x71);
            SetBrush(res, "TextPrimaryBrush", 0xF1, 0xF5, 0xF9);
            SetBrush(res, "TextSecondaryBrush", 0x94, 0xA3, 0xB8);
            SetBrush(res, "TextMutedBrush", 0x64, 0x74, 0x8B);

            SetBrush(res, SystemColors.WindowBrushKey, 0x25, 0x2A, 0x38);
            SetBrush(res, SystemColors.WindowTextBrushKey, 0xF1, 0xF5, 0xF9);
            SetBrush(res, SystemColors.ControlBrushKey, 0x1C, 0x20, 0x2B);
            SetBrush(res, SystemColors.HighlightBrushKey, 0x4F, 0x8C, 0xFF);
            SetBrush(res, SystemColors.InactiveSelectionHighlightBrushKey, 0x2D, 0x34, 0x46);
        }

        if (window != null)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd != IntPtr.Zero)
            {
                int darkVal = light ? 0 : 1;
                if (DwmSetWindowAttribute(hwnd, 20, ref darkVal, sizeof(int)) != 0)
                    DwmSetWindowAttribute(hwnd, 19, ref darkVal, sizeof(int));
            }
        }
    }
}
