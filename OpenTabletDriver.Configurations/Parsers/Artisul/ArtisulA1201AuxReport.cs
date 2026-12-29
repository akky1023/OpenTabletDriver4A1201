using OpenTabletDriver.Plugin.Tablet;

namespace OpenTabletDriver.Configurations.Parsers.Artisul
{
    /// <summary>
    /// Combined auxiliary button report for Artisul A1201:
    /// - Indices 0..7:  8 physical express keys on the left side
    /// - Indices 8..23: 16 pen-activated soft keys across the top touch bar
    /// </summary>
    public struct ArtisulA1201AuxReport : IAuxReport
    {
        public const int PhysicalButtonCount = 8;
        public const int SoftKeyCount = 16;
        public const int TotalButtonCount = PhysicalButtonCount + SoftKeyCount;

        public ArtisulA1201AuxReport(byte[] raw, bool[] physicalButtons, int? activeSoftKey)
        {
            Raw = raw;
            var buttons = new bool[TotalButtonCount];

            for (int i = 0; i < PhysicalButtonCount && i < physicalButtons.Length; i++)
                buttons[i] = physicalButtons[i];

            if (activeSoftKey is >= 0 and < SoftKeyCount)
                buttons[PhysicalButtonCount + activeSoftKey.Value] = true;

            AuxButtons = buttons;
        }

        public bool[] AuxButtons { set; get; }
        public byte[] Raw { set; get; }
    }
}
