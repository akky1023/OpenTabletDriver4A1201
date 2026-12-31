using System;
using System.Numerics;
using System.Runtime.InteropServices;
using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Platform.Pointer;

namespace OpenTabletDriver.Desktop.Interop.Input.Absolute
{
    /// <summary>
    /// Native Windows 10/11 Windows Ink pen pointer using Win32 CreateSyntheticPointerDevice (PT_PEN)
    /// and InjectSyntheticPointerInput. Requires no external kernel driver (no VMulti).
    /// Supports position, pressure (0..1024), tilt (-90..90), barrel button, eraser, and hover.
    /// </summary>
    public sealed class WindowsInkPointer : IAbsolutePointer, IPressureHandler, ITiltHandler, IEraserHandler, IPenActionHandler, ISynchronousPointer, IDisposable
    {
        private const uint PT_PEN = 3;
        private const uint POINTER_FEEDBACK_DEFAULT = 1;

        private const uint POINTER_FLAG_NONE = 0x00000000;
        private const uint POINTER_FLAG_NEW = 0x00000001;
        private const uint POINTER_FLAG_INRANGE = 0x00000002;
        private const uint POINTER_FLAG_INCONTACT = 0x00000004;
        private const uint POINTER_FLAG_FIRSTBUTTON = 0x00000010;
        private const uint POINTER_FLAG_PRIMARY = 0x00002000;
        private const uint POINTER_FLAG_DOWN = 0x00010000;
        private const uint POINTER_FLAG_UPDATE = 0x00020000;
        private const uint POINTER_FLAG_UP = 0x00040000;

        private const int POINTER_CHANGE_NONE = 0;
        private const int POINTER_CHANGE_FIRSTBUTTON_DOWN = 1;
        private const int POINTER_CHANGE_FIRSTBUTTON_UP = 2;

        private const uint PEN_FLAG_NONE = 0x00000000;
        private const uint PEN_FLAG_BARREL = 0x00000001;
        private const uint PEN_FLAG_INVERTED = 0x00000002;
        private const uint PEN_FLAG_ERASER = 0x00000004;

        private const uint PEN_MASK_PRESSURE = 0x00000001;
        private const uint PEN_MASK_ROTATION = 0x00000002;
        private const uint PEN_MASK_TILT_X = 0x00000004;
        private const uint PEN_MASK_TILT_Y = 0x00000008;

        private const int SM_XVIRTUALSCREEN = 76;
        private const int SM_YVIRTUALSCREEN = 77;

        private readonly object _sync = new();
        private IntPtr _device;
        private bool _disposed;

        private Vector2 _position;
        private bool _hasPosition;
        private uint _pressure;
        private int _tiltX;
        private int _tiltY;
        private bool _tipActive;
        private bool _barrelActive;
        private bool _eraserActive;
        private bool _isInRange;
        private bool _wasInContact;

        public WindowsInkPointer()
        {
            _device = CreateSyntheticPointerDevice(PT_PEN, 1, POINTER_FEEDBACK_DEFAULT);
            if (_device == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                Log.Write(nameof(WindowsInkPointer), $"CreateSyntheticPointerDevice failed (Win32 error {err})", LogLevel.Error);
            }
            else
            {
                Log.Write(nameof(WindowsInkPointer), "Initialized native Windows Ink synthetic pen device", LogLevel.Info);
            }
        }

        public void SetPosition(Vector2 pos)
        {
            lock (_sync)
            {
                _position = pos;
                _hasPosition = true;
                _isInRange = true;
            }
        }

        public void SetPressure(float percentage)
        {
            lock (_sync)
            {
                _pressure = (uint)Math.Clamp((int)MathF.Round(percentage * 1024f), 0, 1024);
            }
        }

        public void SetTilt(Vector2 tilt)
        {
            lock (_sync)
            {
                _tiltX = Math.Clamp((int)MathF.Round(tilt.X), -90, 90);
                _tiltY = Math.Clamp((int)MathF.Round(tilt.Y), -90, 90);
            }
        }

        public void SetEraser(bool isEraser)
        {
            lock (_sync)
            {
                _eraserActive = isEraser;
            }
        }

        public void Activate(PenAction action)
        {
            lock (_sync)
            {
                switch (action)
                {
                    case PenAction.Tip:
                        _tipActive = true;
                        break;
                    case PenAction.Eraser:
                        _eraserActive = true;
                        _tipActive = true;
                        break;
                    case PenAction.BarrelButton1:
                    case PenAction.BarrelButton2:
                        _barrelActive = true;
                        break;
                }
            }
        }

        public void Deactivate(PenAction action)
        {
            lock (_sync)
            {
                switch (action)
                {
                    case PenAction.Tip:
                        _tipActive = false;
                        break;
                    case PenAction.Eraser:
                        _eraserActive = false;
                        _tipActive = false;
                        break;
                    case PenAction.BarrelButton1:
                    case PenAction.BarrelButton2:
                        _barrelActive = false;
                        break;
                }
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                ResetLocked();
            }
        }

        private void ResetLocked()
        {
            if (_device == IntPtr.Zero || !_isInRange)
                return;

            // Release contact cleanly before leaving range
            if (_wasInContact)
            {
                _tipActive = false;
                _pressure = 0;
                InjectCurrent(inRange: true, inContact: false, isDown: false, isUp: true);
                _wasInContact = false;
            }

            // Leave range
            _barrelActive = false;
            _eraserActive = false;
            _isInRange = false;
            InjectCurrent(inRange: false, inContact: false, isDown: false, isUp: false);
        }

        public void Flush()
        {
            lock (_sync)
            {
                if (_disposed || _device == IntPtr.Zero || !_hasPosition || !_isInRange)
                    return;

                bool inContact = _tipActive;
                bool isDown = inContact && !_wasInContact;
                bool isUp = !inContact && _wasInContact;

                InjectCurrent(inRange: true, inContact: inContact, isDown: isDown, isUp: isUp);
                _wasInContact = inContact;
            }
        }

        private void InjectCurrent(bool inRange, bool inContact, bool isDown, bool isUp)
        {
            uint flags = POINTER_FLAG_NONE;
            int buttonChange = POINTER_CHANGE_NONE;

            if (inRange)
                flags |= POINTER_FLAG_INRANGE;

            if (isDown)
            {
                flags |= POINTER_FLAG_INCONTACT | POINTER_FLAG_DOWN | POINTER_FLAG_FIRSTBUTTON;
                buttonChange = POINTER_CHANGE_FIRSTBUTTON_DOWN;
            }
            else if (isUp)
            {
                flags |= POINTER_FLAG_UP;
                buttonChange = POINTER_CHANGE_FIRSTBUTTON_UP;
            }
            else
            {
                flags |= POINTER_FLAG_UPDATE;
                if (inContact)
                    flags |= POINTER_FLAG_INCONTACT | POINTER_FLAG_FIRSTBUTTON;
            }

            uint penFlags = PEN_FLAG_NONE;
            if (_barrelActive) penFlags |= PEN_FLAG_BARREL;
            if (_eraserActive) penFlags |= PEN_FLAG_INVERTED | PEN_FLAG_ERASER;

            // ptPixelLocation in InjectSyntheticPointerInput is already relative to the virtual screen top-left (0,0),
            // which matches OpenTabletDriver's AbsoluteOutputMode output coordinate space directly!
            int px = (int)MathF.Round(_position.X);
            int py = (int)MathF.Round(_position.Y);

            var info = new POINTER_TYPE_INFO
            {
                type = PT_PEN,
                penInfo = new POINTER_PEN_INFO
                {
                    pointerInfo = new POINTER_INFO
                    {
                        pointerType = PT_PEN,
                        pointerId = 1,
                        pointerFlags = flags,
                        ptPixelLocation = new POINT { x = px, y = py },
                        ptPixelLocationRaw = new POINT { x = px, y = py },
                        ButtonChangeType = buttonChange
                    },
                    penFlags = penFlags,
                    penMask = PEN_MASK_PRESSURE | PEN_MASK_TILT_X | PEN_MASK_TILT_Y,
                    pressure = inContact ? Math.Max(1u, _pressure) : 0u,
                    rotation = 0,
                    tiltX = _tiltX,
                    tiltY = _tiltY
                }
            };

            InjectSyntheticPointerInput(_device, ref info, 1);
        }

        ~WindowsInkPointer()
        {
            if (_device != IntPtr.Zero)
            {
                DestroySyntheticPointerDevice(_device);
                _device = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                ResetLocked();
                if (_device != IntPtr.Zero)
                {
                    DestroySyntheticPointerDevice(_device);
                    _device = IntPtr.Zero;
                }
            }
            GC.SuppressFinalize(this);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINTER_INFO
        {
            public uint pointerType;
            public uint pointerId;
            public uint frameId;
            public uint pointerFlags;
            public IntPtr sourceDevice;
            public IntPtr hwndTarget;
            public POINT ptPixelLocation;
            public POINT ptHimetricLocation;
            public POINT ptPixelLocationRaw;
            public POINT ptHimetricLocationRaw;
            public uint dwTime;
            public uint historyCount;
            public int inputData;
            public uint dwKeyStates;
            public ulong PerformanceCount;
            public int ButtonChangeType;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINTER_PEN_INFO
        {
            public POINTER_INFO pointerInfo;
            public uint penFlags;
            public uint penMask;
            public uint pressure;
            public uint rotation;
            public int tiltX;
            public int tiltY;
        }

        [StructLayout(LayoutKind.Explicit, Size = 152)]
        private struct POINTER_TYPE_INFO
        {
            [FieldOffset(0)]
            public uint type;
            [FieldOffset(8)]
            public POINTER_PEN_INFO penInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CreateSyntheticPointerDevice(uint pointerType, uint maxCount, uint mode);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InjectSyntheticPointerInput(IntPtr device, ref POINTER_TYPE_INFO pointerInfo, uint count);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern void DestroySyntheticPointerDevice(IntPtr device);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);
    }
}
