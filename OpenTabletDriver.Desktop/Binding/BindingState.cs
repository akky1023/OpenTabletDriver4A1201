using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Tablet;

namespace OpenTabletDriver.Desktop.Binding
{
    public class BindingState
    {
        public IBinding? Binding { set; get; }

        protected bool PreviousState { set; get; }

        public bool IsPressed => PreviousState;

        public bool SuppressUntilRelease { set; get; }

        public bool RequiresPenPressure { set; get; } // "drag bindings"

        public virtual void Invoke(TabletReference tablet, IDeviceReport report, bool newState)
        {
            if (SuppressUntilRelease)
            {
                if (!newState)
                {
                    SuppressUntilRelease = false;
                    PreviousState = false;
                }
                return;
            }

            // Check if drag binding is needed or unnecessary
            // NOTE: report _must_ include pressure to work properly
            bool pressureThresholdIsMetOrUnneeded =
                !RequiresPenPressure || (RequiresPenPressure && report is ITabletReport { Pressure: > 0 });

            if (Binding is IStateBinding stateBinding)
            {
                if (newState && !PreviousState)
                {
                    if (pressureThresholdIsMetOrUnneeded)
                    {
                        PreviousState = true;
                        stateBinding.Press(tablet, report);
                    }
                    return;
                }
                else if (!newState && PreviousState)
                {
                    PreviousState = false;
                    stateBinding.Release(tablet, report);
                    return;
                }
            }

            if (!newState || pressureThresholdIsMetOrUnneeded) // don't update state to true without threshold
                PreviousState = newState;
        }

        public void ForceRelease(TabletReference tablet)
        {
            if (PreviousState)
            {
                PreviousState = false;
                if (Binding is IStateBinding stateBinding)
                    stateBinding.Release(tablet, new DeviceReport([]));
            }
        }
    }
}
