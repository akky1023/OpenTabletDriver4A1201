using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using OpenTabletDriver.Plugin.Tablet;

namespace OpenTabletDriver.Configurations.Parsers.Artisul
{
    /// <summary>
    /// Report parser for Artisul A1201 supporting:
    /// - Pen position, pressure (8191), tilt (±60°), and 2 side buttons in the active drawing area (Y >= 2000)
    /// - 8 physical express keys (0xE0 HID reports -> AuxButtons[0..7])
    /// - 16 top soft keys / touch bar (pen tip down in Y &lt; 2000 -> AuxButtons[8..23])
    /// </summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public class ArtisulA1201ReportParser : IReportParser<IDeviceReport>
    {
        public const float DigitizerMaxX = 51690f;
        public const float SoftKeyBarHeight = 2000f; // Top 10.00 mm (171.55 mm total - 161.55 mm active)
        public const int SoftKeyCount = ArtisulA1201AuxReport.SoftKeyCount;

        private readonly bool[] _physicalButtons = new bool[ArtisulA1201AuxReport.PhysicalButtonCount];
        private int? _activeSoftKey;
        private bool _isDrawingStroke;

        public IDeviceReport Parse(byte[] data)
        {
            if (data.Length < 12)
                return new DeviceReport(data);

            byte status = data[1];

            // Physical express keys (bit 6 set, typically 0xE0)
            if (status.IsBitSet(6))
            {
                byte btnByte = data[4];
                for (int i = 0; i < _physicalButtons.Length; i++)
                    _physicalButtons[i] = btnByte.IsBitSet(i);

                return new ArtisulA1201AuxReport(data, _physicalButtons, _activeSoftKey);
            }

            // Pen out of range (0x00)
            if (!status.IsBitSet(7))
            {
                _isDrawingStroke = false;
                if (_activeSoftKey != null)
                {
                    _activeSoftKey = null;
                    return new ArtisulA1201AuxReport(data, _physicalButtons, null);
                }
                return new OutOfRangeReport(data);
            }

            ushort rawX = Unsafe.ReadUnaligned<ushort>(ref data[2]);
            ushort rawY = Unsafe.ReadUnaligned<ushort>(ref data[4]);
            ushort pressure = Unsafe.ReadUnaligned<ushort>(ref data[6]);
            bool tipDown = status.IsBitSet(0) || pressure > 0;

            // Top soft-key bar (Y < SoftKeyBarHeight), unless currently continuing a drawing stroke
            if (rawY < SoftKeyBarHeight && !_isDrawingStroke)
            {
                if (tipDown)
                {
                    // Latch the soft key index on initial press so slight pen wobble doesn't misfire adjacent keys
                    _activeSoftKey ??= Math.Clamp((int)(rawX * SoftKeyCount / DigitizerMaxX), 0, SoftKeyCount - 1);
                    return new ArtisulA1201AuxReport(data, _physicalButtons, _activeSoftKey);
                }
                else
                {
                    if (_activeSoftKey != null)
                    {
                        _activeSoftKey = null;
                        return new ArtisulA1201AuxReport(data, _physicalButtons, null);
                    }
                    // Hovering over the soft-key bar: suppress cursor movement
                    return new DeviceReport(data);
                }
            }

            // Inside active drawing area (Y >= SoftKeyBarHeight), or continuing a stroke that started there
            if (tipDown && rawY >= SoftKeyBarHeight)
                _isDrawingStroke = true;
            else if (!tipDown)
                _isDrawingStroke = false;

            if (_activeSoftKey != null)
            {
                _activeSoftKey = null;
                return new ArtisulA1201AuxReport(data, _physicalButtons, null);
            }

            var report = new TiltTabletReport(data, false, true);
            report.Position = new Vector2(rawX, MathF.Max(0f, rawY - SoftKeyBarHeight));
            return report;
        }
    }
}
