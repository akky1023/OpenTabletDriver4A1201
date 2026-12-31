using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Input;

namespace OpenTabletDriver.A1201.UI.Services;

/// <summary>
/// Temporary low-level Windows keyboard hook used ONLY while capturing a key binding.
/// Suppresses OS-level shortcuts (Win, Win+Tab, Win+D, Alt+Tab, etc.) so they can be recorded cleanly.
/// Records all keys pressed until every held key is released.
/// </summary>
public sealed class KeyboardCaptureHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const uint LLKHF_INJECTED = 0x10;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    private readonly LowLevelKeyboardProc _proc;
    private IntPtr _hookId = IntPtr.Zero;
    private readonly HashSet<uint> _heldVks = [];
    private readonly List<string> _recordedKeys = [];
    private bool _continuousMode;

    public bool IsActive => _hookId != IntPtr.Zero;
    public bool IsContinuous => _hookId != IntPtr.Zero && _continuousMode;
    public bool HasRecordedKeys => _recordedKeys.Count > 0;

    public event Action<IReadOnlyList<string>>? CaptureUpdated;
    public event Action<IReadOnlyList<string>>? CaptureCompleted;
    public event Action<string, bool, uint>? RawKeyRecorded;

    public KeyboardCaptureHook()
    {
        _proc = HookCallback;
    }

    public void Start()
    {
        StartInternal(continuous: false);
    }

    public void StartContinuous()
    {
        StartInternal(continuous: true);
    }

    private void StartInternal(bool continuous)
    {
        Stop();
        _continuousMode = continuous;
        _heldVks.Clear();
        _recordedKeys.Clear();

        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        IntPtr hMod = GetModuleHandle(curModule?.ModuleName);
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, hMod, 0);
    }

    public void Stop()
    {
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
        _continuousMode = false;
        _heldVks.Clear();
        _recordedKeys.Clear();
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _hookId != IntPtr.Zero)
        {
            int msg = wParam.ToInt32();
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

            // Let synthetic / injected keys pass through untouched
            if ((info.flags & LLKHF_INJECTED) != 0)
                return CallNextHookEx(_hookId, nCode, wParam, lParam);

            if (_continuousMode)
            {
                var wpfKey = KeyInterop.KeyFromVirtualKey((int)info.vkCode);
                var etoKey = BindingHelper.WpfKeyToEtoKey(wpfKey);

                if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
                {
                    if (_heldVks.Add(info.vkCode) && etoKey != null)
                        RawKeyRecorded?.Invoke(etoKey, true, info.time);
                    return (IntPtr)1;
                }

                if (msg is WM_KEYUP or WM_SYSKEYUP)
                {
                    if (_heldVks.Remove(info.vkCode) && etoKey != null)
                        RawKeyRecorded?.Invoke(etoKey, false, info.time);
                    return (IntPtr)1;
                }

                return CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
            {
                var wpfKey = KeyInterop.KeyFromVirtualKey((int)info.vkCode);
                var etoKey = BindingHelper.WpfKeyToEtoKey(wpfKey);

                _heldVks.Add(info.vkCode);
                if (etoKey != null && !_recordedKeys.Contains(etoKey))
                {
                    _recordedKeys.Add(etoKey);
                    CaptureUpdated?.Invoke(_recordedKeys.ToList());
                }

                // Suppress so OS shortcuts (Win+Tab, Win+D, Alt+Tab, Start menu, etc.) don't fire
                return (IntPtr)1;
            }

            if (msg is WM_KEYUP or WM_SYSKEYUP)
            {
                _heldVks.Remove(info.vkCode);

                if (_heldVks.Count == 0 && _recordedKeys.Count > 0)
                {
                    var result = _recordedKeys.ToList();
                    Stop();
                    CaptureCompleted?.Invoke(result);
                }

                return (IntPtr)1;
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    ~KeyboardCaptureHook() => Stop();

    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }
}
