using System;
using System.Diagnostics.CodeAnalysis;
using OpenTabletDriver.Desktop.Interop.Input.Absolute;
using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Attributes;
using OpenTabletDriver.Plugin.Output;
using OpenTabletDriver.Plugin.Platform.Pointer;

namespace OpenTabletDriver.Desktop.Output
{
    [PluginName("Windows Ink Mode"), SupportedPlatform(PluginPlatform.Windows)]
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public class WindowsInkMode : AbsoluteOutputMode
    {
        private WindowsInkPointer? _inkPointer;

        public override IAbsolutePointer? Pointer
        {
            set => throw new NotSupportedException();
            get => _inkPointer ??= new WindowsInkPointer();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inkPointer?.Dispose();
                _inkPointer = null;
            }
            base.Dispose(disposing);
        }
    }
}
