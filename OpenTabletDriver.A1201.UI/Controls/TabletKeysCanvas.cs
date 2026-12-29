using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace OpenTabletDriver.A1201.UI.Controls;

/// <summary>
/// Interactive Artisul A1201 hardware diagram with clean callout leader lines (no rectangular boxes):
/// - Indices 0..7:   Left 8 physical keys (K1..K8)
/// - Indices 8..23:  Top 16 touch bar keys (T1..T16) in a symmetric wide isosceles triangle
/// - Indices 24..25: Stylus pen side buttons (P1 = closer to pen tip, P2 = farther from pen tip)
/// </summary>
public class TabletKeysCanvas : FrameworkElement
{
    public const int PenButton1Index = 24;
    public const int PenButton2Index = 25;

    private readonly record struct HitTarget(int Index, Rect LabelRect, Rect HardwareRect);
    private readonly List<HitTarget> _hitTargets = [];
    private int _hoveredIndex = -1;

    // 26 labels: 0..7 K1..K8, 8..23 T1..T16, 24..25 P1..P2
    public string[] Labels { get; set; } = Enumerable.Repeat("—", 26).ToArray();
    public int SelectedIndex { get; set; } = -1;
    public bool[]? LiveAuxButtons { get; set; }
    public bool[]? LivePenButtons { get; set; }

    public event Action<int>? KeySelected;

    public TabletKeysCanvas()
    {
        ClipToBounds = true;
    }

    public void Refresh() => InvalidateVisual();

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = HitTest(e.GetPosition(this));
        if (hit != _hoveredIndex)
        {
            _hoveredIndex = hit;
            Cursor = hit >= 0 ? Cursors.Hand : Cursors.Arrow;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Cursor = Cursors.Arrow;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        int hit = HitTest(e.GetPosition(this));
        if (hit >= 0)
        {
            SelectedIndex = hit;
            InvalidateVisual();
            KeySelected?.Invoke(hit);
        }
    }

    private int HitTest(Point p)
    {
        foreach (var t in _hitTargets)
        {
            if (t.LabelRect.Contains(p) || t.HardwareRect.Contains(p))
                return t.Index;
        }
        return -1;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        _hitTargets.Clear();

        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 200 || h < 240) return;

        bool light = Services.UiSettings.Current.IsLightTheme;
        dc.DrawRoundedRectangle(new SolidColorBrush(light ? Color.FromRgb(234, 239, 246) : Color.FromRgb(17, 19, 24)), null, new Rect(0, 0, w, h), 10, 10);

        // Top symmetric isosceles triangle space for T1..T16
        double topMargin = 14;
        double tierStepY = Math.Clamp((h * 0.34) / 8.0, 19, 25);
        double topCalloutH = topMargin + 8 * tierStepY + 12;

        // Bottom strip for stylus pen diagram + P1/P2 callouts
        double penAreaH = 74;
        double sideMargin = Math.Clamp(w * 0.19, 105, 165);

        double availW = Math.Max(140, w - sideMargin * 2);
        double availH = Math.Max(110, h - (topCalloutH + penAreaH + 12));

        double bodyW = TabletAreaCanvas.LeftBezelMm + TabletAreaCanvas.ActiveWidthMm + TabletAreaCanvas.RightBezelMm;
        double bodyH = TabletAreaCanvas.TopBezelMm + TabletAreaCanvas.TouchBarHeightMm + TabletAreaCanvas.ActiveHeightMm + TabletAreaCanvas.BottomBezelMm;

        double scale = Math.Min(availW / bodyW, availH / bodyH);
        double drawW = bodyW * scale;
        double drawH = bodyH * scale;

        double activeOffsetInBody = TabletAreaCanvas.LeftBezelMm * scale;
        double activeW = TabletAreaCanvas.ActiveWidthMm * scale;
        double touchBarCenterOffsetInBody = activeOffsetInBody + activeW / 2.0;

        double canvasCenterX = w / 2.0;
        double bx = canvasCenterX - touchBarCenterOffsetInBody;
        bx = Math.Clamp(bx, sideMargin * 0.72, w - drawW - 24);
        double by = topCalloutH + (availH - drawH) / 2.0;

        // ===== 1. Draw A1201 Tablet Chassis =====
        Rect bodyRect = new(bx, by, drawW, drawH);
        dc.DrawRoundedRectangle(
            new SolidColorBrush(light ? Color.FromRgb(255, 255, 255) : Color.FromRgb(30, 35, 48)),
            new Pen(new SolidColorBrush(light ? Color.FromRgb(148, 163, 184) : Color.FromRgb(71, 82, 106)), 1.5),
            bodyRect, 12, 12);

        double usbH = 18 * scale;
        double usbW = 6 * scale;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(100, 116, 139)), null,
            new Rect(bx - usbW * 0.6, by + drawH * 0.5 - usbH / 2.0, usbW, usbH), 2, 2);

        double activeX = bx + activeOffsetInBody;
        double barY = by + TabletAreaCanvas.TopBezelMm * scale;
        double barH = Math.Max(13, TabletAreaCanvas.TouchBarHeightMm * scale * 1.35);
        double activeY = barY + barH + 2;
        double activeH = (by + drawH - TabletAreaCanvas.BottomBezelMm * scale) - activeY;

        dc.DrawRectangle(
            new SolidColorBrush(light ? Color.FromRgb(241, 245, 249) : Color.FromRgb(22, 26, 36)),
            new Pen(new SolidColorBrush(light ? Color.FromRgb(180, 194, 214) : Color.FromRgb(64, 75, 98)), 1),
            new Rect(activeX, activeY, activeW, Math.Max(20, activeH)));

        double cm = 7 * scale;
        var markPen = new Pen(new SolidColorBrush(Color.FromRgb(100, 116, 139)), 1.2);
        dc.DrawLine(markPen, new Point(activeX, activeY + cm), new Point(activeX, activeY));
        dc.DrawLine(markPen, new Point(activeX, activeY), new Point(activeX + cm, activeY));
        dc.DrawLine(markPen, new Point(activeX + activeW - cm, activeY), new Point(activeX + activeW, activeY));
        dc.DrawLine(markPen, new Point(activeX + activeW, activeY), new Point(activeX + activeW, activeY + cm));

        DrawSimpleText(dc, "Artisul A1201", 13, Color.FromRgb(64, 76, 96),
            new Point(activeX + activeW / 2.0, activeY + activeH / 2.0 - 8), centerX: true, bold: true);

        // ===== 2. Physical Buttons (K1..K8) — Line-shelf labels =====
        double keyW = Math.Max(13, 15 * scale);
        double keyH = Math.Max(11, 14 * scale);
        double keyX = bx + (TabletAreaCanvas.LeftBezelMm * 0.52) * scale - keyW / 2.0;
        double keysStartY = activeY + 5 * scale;
        double keyStep = Math.Max(13, (activeH - 10 * scale) / 8.0);
        double kSlotH = drawH / 8.0;

        for (int i = 0; i < 8; i++)
        {
            double ky = keysStartY + i * keyStep + (i >= 4 ? 2 * scale : 0);
            Rect hwRect = new(keyX, ky, keyW, Math.Min(keyH, Math.Max(9, keyStep - 3)));

            bool pressed = LiveAuxButtons != null && i < LiveAuxButtons.Length && LiveAuxButtons[i];
            bool selected = SelectedIndex == i;
            bool hovered = _hoveredIndex == i;
            var (fill, stroke, lineColor, idColor, textColor) = GetStateColors(pressed, selected, hovered);

            var idFt = MakeText($"K{i + 1}", 10.5, idColor, bold: true);
            var valFt = MakeText(GetLabel(i), 10.5, textColor, bold: selected || pressed);
            double labelW = idFt.Width + 5 + valFt.Width + 6;

            double shelfY = by + i * kSlotH + kSlotH * 0.62;
            double shelfRightX = bx - 18;
            double shelfLeftX = Math.Max(8, shelfRightX - labelW);

            // Clean 2-segment leader line (no overlapping vertical trunk): hardware button -> straight angle -> horizontal shelf
            Point hwLeft = new(hwRect.Left, hwRect.Top + hwRect.Height / 2.0);
            Point elbow = new(shelfRightX, shelfY);
            Point shelfStart = new(shelfLeftX, shelfY);

            var linePen = new Pen(new SolidColorBrush(lineColor), selected || pressed ? 2.0 : (hovered ? 1.5 : 1.0));
            dc.DrawLine(linePen, hwLeft, elbow);
            dc.DrawLine(linePen, elbow, shelfStart);
            dc.DrawEllipse(new SolidColorBrush(lineColor), null, hwLeft, 2.4, 2.4);

            double textTopY = shelfY - Math.Max(idFt.Height, valFt.Height) - 2;
            dc.DrawText(idFt, new Point(shelfLeftX + 2, textTopY));
            dc.DrawText(valFt, new Point(shelfLeftX + 2 + idFt.Width + 5, textTopY));

            dc.DrawRoundedRectangle(new SolidColorBrush(fill), new Pen(new SolidColorBrush(stroke), selected || pressed ? 1.6 : 1.0), hwRect, 3, 3);

            Rect hitLabel = new(shelfLeftX - 2, textTopY - 2, (shelfRightX - shelfLeftX) + 8, Math.Max(idFt.Height, valFt.Height) + 7);
            _hitTargets.Add(new HitTarget(i, hitLabel, hwRect));
        }

        // ===== 3. Top 16 Touch Bar Keys (T1..T16) — Symmetric Wide Isosceles Triangle =====
        Rect barOuter = new(activeX, barY, activeW, barH);
        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(65, 79, 140, 255)),
            new Pen(new SolidColorBrush(Color.FromArgb(140, 79, 140, 255)), 1),
            barOuter, 3, 3);

        double segW = activeW / 16.0;
        double barCenterX = activeX + activeW / 2.0;
        double maxHalfSpread = Math.Min(barCenterX - 12, (w - barCenterX) - 12);
        double apexOffset = segW * 0.6;
        double baseOffset = Math.Min(activeW * 0.56, maxHalfSpread * 0.54);

        for (int i = 0; i < 16; i++)
        {
            int auxIdx = 8 + i;
            Rect hwRect = new(activeX + i * segW, barY, segW, barH);
            double segCenterX = hwRect.Left + hwRect.Width / 2.0;

            bool isLeftHalf = i < 8;
            int tier = isLeftHalf ? (7 - i) : (i - 8);
            double t = tier / 7.0;
            double shelfY = topMargin + (tier + 1) * tierStepY - 3;

            bool pressed = LiveAuxButtons != null && auxIdx < LiveAuxButtons.Length && LiveAuxButtons[auxIdx];
            bool selected = SelectedIndex == auxIdx;
            bool hovered = _hoveredIndex == auxIdx;
            var (_, stroke, lineColor, idColor, textColor) = GetStateColors(pressed, selected, hovered);

            var idFt = MakeText($"T{i + 1}", 10.0, idColor, bold: true);
            var valFt = MakeText(GetLabel(auxIdx), 10.0, textColor, bold: selected || pressed);
            double labelW = idFt.Width + 4 + valFt.Width + 6;
            double textH = Math.Max(idFt.Height, valFt.Height);

            double kneeDist = apexOffset + (baseOffset - apexOffset) * t;
            double kneeX = isLeftHalf
                ? Math.Min(segCenterX, barCenterX - kneeDist)
                : Math.Max(segCenterX, barCenterX + kneeDist);

            double shelfEndX = isLeftHalf ? Math.Max(8, kneeX - labelW) : Math.Min(w - 8, kneeX + labelW);
            double textX = isLeftHalf ? shelfEndX + 2 : kneeX + 4;

            Point segTop = new(segCenterX, hwRect.Top);
            Point knee = new(kneeX, shelfY);
            Point shelfEnd = new(shelfEndX, shelfY);

            var linePen = new Pen(new SolidColorBrush(lineColor), selected || pressed ? 2.0 : (hovered ? 1.5 : 1.0));
            dc.DrawLine(linePen, segTop, knee);
            dc.DrawLine(linePen, knee, shelfEnd);
            dc.DrawEllipse(new SolidColorBrush(lineColor), null, segTop, 2.2, 2.2);

            double textTopY = shelfY - textH - 1.5;
            dc.DrawText(idFt, new Point(textX, textTopY));
            dc.DrawText(valFt, new Point(textX + idFt.Width + 4, textTopY));

            Color segFill = pressed ? Color.FromArgb(215, 52, 211, 153)
                : selected ? Color.FromArgb(190, 79, 140, 255)
                : hovered ? Color.FromArgb(130, 79, 140, 255)
                : Color.FromArgb(40, 79, 140, 255);
            dc.DrawRectangle(new SolidColorBrush(segFill), new Pen(new SolidColorBrush(stroke), selected || pressed ? 1.4 : 0.7), hwRect);

            double hitLeft = Math.Min(kneeX, shelfEndX) - 2;
            double hitW = Math.Abs(shelfEndX - kneeX) + 6;
            _hitTargets.Add(new HitTarget(auxIdx, new Rect(hitLeft, textTopY - 2, hitW, textH + 7), hwRect));
        }

        // ===== 4. Stylus Pen Diagram at Bottom (P1 = closer to tip, P2 = farther from tip) =====
        DrawStylusPen(dc, w, by + drawH + 14, h - 10);
    }

    private void DrawStylusPen(DrawingContext dc, double canvasW, double areaTop, double areaBottom)
    {
        double penCy = areaTop + (areaBottom - areaTop) * 0.42;
        double penLen = Math.Clamp(canvasW * 0.34, 175, 250);
        double penH = 15;
        double penLeft = (canvasW - penLen) / 2.0; // Tip points LEFT so P1 is on left (closer to tip) and P2 is on right
        double penRight = penLeft + penLen;

        // Pen nib (leftmost tip)
        var nibGeo = new StreamGeometry();
        using (var g = nibGeo.Open())
        {
            g.BeginFigure(new Point(penLeft - 14, penCy), true, true);
            g.LineTo(new Point(penLeft, penCy - 3.5), false, false);
            g.LineTo(new Point(penLeft, penCy + 3.5), false, false);
        }
        nibGeo.Freeze();
        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(148, 163, 184)), null, nibGeo);

        // Tapered grip cone
        var coneGeo = new StreamGeometry();
        using (var g = coneGeo.Open())
        {
            g.BeginFigure(new Point(penLeft, penCy - 3.5), true, true);
            g.LineTo(new Point(penLeft + 26, penCy - penH / 2.0), false, false);
            g.LineTo(new Point(penLeft + 26, penCy + penH / 2.0), false, false);
            g.LineTo(new Point(penLeft, penCy + 3.5), false, false);
        }
        coneGeo.Freeze();
        bool light = Services.UiSettings.Current.IsLightTheme;
        dc.DrawGeometry(
            new SolidColorBrush(light ? Color.FromRgb(226, 232, 240) : Color.FromRgb(38, 44, 60)),
            new Pen(new SolidColorBrush(light ? Color.FromRgb(148, 163, 184) : Color.FromRgb(71, 82, 106)), 1.2),
            coneGeo);

        // Main cylindrical barrel
        Rect barrelRect = new(penLeft + 24, penCy - penH / 2.0, penLen - 24, penH);
        dc.DrawRoundedRectangle(
            new SolidColorBrush(light ? Color.FromRgb(255, 255, 255) : Color.FromRgb(30, 35, 48)),
            new Pen(new SolidColorBrush(light ? Color.FromRgb(148, 163, 184) : Color.FromRgb(71, 82, 106)), 1.4),
            barrelRect, 7, 7);

        // Side Button 1 (P1: closer to pen tip) & Side Button 2 (P2: farther from pen tip) on bottom side of barrel
        double btnW = 24;
        double btnH = 7;
        double btnY = penCy + penH / 2.0 - 4.5;
        Rect p1Hw = new(penLeft + 46, btnY, btnW, btnH);
        Rect p2Hw = new(penLeft + 74, btnY, btnW, btnH);

        DrawPenButtonCallout(dc, PenButton1Index, "P1", p1Hw, isLeft: true, canvasW, areaBottom - 4);
        DrawPenButtonCallout(dc, PenButton2Index, "P2", p2Hw, isLeft: false, canvasW, areaBottom - 4);
    }

    private void DrawPenButtonCallout(DrawingContext dc, int idx, string id, Rect hwRect, bool isLeft, double canvasW, double shelfY)
    {
        int penLocal = idx - PenButton1Index;
        bool pressed = LivePenButtons != null && penLocal >= 0 && penLocal < LivePenButtons.Length && LivePenButtons[penLocal];
        bool selected = SelectedIndex == idx;
        bool hovered = _hoveredIndex == idx;
        var (fill, stroke, lineColor, idColor, textColor) = GetStateColors(pressed, selected, hovered);

        // Draw rocker button on pen barrel
        dc.DrawRoundedRectangle(
            new SolidColorBrush(fill),
            new Pen(new SolidColorBrush(stroke), selected || pressed ? 1.6 : 1.0),
            hwRect, 3, 3);

        var idFt = MakeText(id, 10.5, idColor, bold: true);
        var valFt = MakeText(GetLabel(idx), 10.5, textColor, bold: selected || pressed);
        double labelW = idFt.Width + 5 + valFt.Width + 6;
        double textH = Math.Max(idFt.Height, valFt.Height);

        Point anchor = new(hwRect.Left + hwRect.Width / 2.0, hwRect.Bottom + 5);
        double kneeX = isLeft ? anchor.X - 28 : anchor.X + 28;
        double shelfEndX = isLeft ? Math.Max(12, kneeX - labelW) : Math.Min(canvasW - 12, kneeX + labelW);
        double textX = isLeft ? shelfEndX + 2 : kneeX + 4;

        var linePen = new Pen(new SolidColorBrush(lineColor), selected || pressed ? 2.0 : (hovered ? 1.5 : 1.0));
        dc.DrawLine(linePen, new Point(hwRect.Left + hwRect.Width / 2.0, hwRect.Bottom), new Point(kneeX, shelfY));
        dc.DrawLine(linePen, new Point(kneeX, shelfY), new Point(shelfEndX, shelfY));
        dc.DrawEllipse(new SolidColorBrush(lineColor), null, new Point(hwRect.Left + hwRect.Width / 2.0, hwRect.Bottom), 2.3, 2.3);

        double textTopY = shelfY - textH - 2;
        dc.DrawText(idFt, new Point(textX, textTopY));
        dc.DrawText(valFt, new Point(textX + idFt.Width + 5, textTopY));

        double hitLeft = Math.Min(kneeX, shelfEndX) - 2;
        double hitW = Math.Abs(shelfEndX - kneeX) + 6;
        _hitTargets.Add(new HitTarget(idx, new Rect(hitLeft, textTopY - 2, hitW, textH + 7), new Rect(hwRect.X - 3, hwRect.Y - 3, hwRect.Width + 6, hwRect.Height + 6)));
    }

    private string GetLabel(int idx) => idx >= 0 && idx < Labels.Length ? Labels[idx] : "—";

    private static (Color fill, Color stroke, Color line, Color id, Color text) GetStateColors(bool pressed, bool selected, bool hovered)
    {
        bool light = Services.UiSettings.Current.IsLightTheme;
        if (pressed)
            return (
                Color.FromArgb(215, 52, 211, 153),
                Color.FromRgb(5, 150, 105),
                Color.FromRgb(16, 185, 129),
                light ? Color.FromRgb(4, 120, 87) : Color.FromRgb(110, 231, 183),
                light ? Color.FromRgb(6, 95, 70) : Color.FromRgb(209, 250, 229)
            );
        if (selected)
            return (
                Color.FromArgb(185, 79, 140, 255),
                Color.FromRgb(37, 99, 235),
                light ? Color.FromRgb(37, 99, 235) : Color.FromRgb(79, 140, 255),
                light ? Color.FromRgb(29, 78, 216) : Color.FromRgb(130, 177, 255),
                light ? Color.FromRgb(15, 23, 42) : Color.FromRgb(255, 255, 255)
            );
        if (hovered)
            return (
                Color.FromRgb(58, 69, 94),
                Color.FromRgb(130, 155, 205),
                light ? Color.FromRgb(59, 130, 246) : Color.FromRgb(148, 175, 225),
                light ? Color.FromRgb(37, 99, 235) : Color.FromRgb(147, 197, 253),
                light ? Color.FromRgb(15, 23, 42) : Color.FromRgb(241, 245, 249)
            );
        return (
            light ? Color.FromRgb(226, 232, 240) : Color.FromRgb(45, 53, 72),
            light ? Color.FromRgb(148, 163, 184) : Color.FromRgb(82, 96, 124),
            light ? Color.FromArgb(180, 100, 116, 139) : Color.FromArgb(140, 100, 116, 139),
            light ? Color.FromRgb(37, 99, 235) : Color.FromRgb(110, 165, 255),
            light ? Color.FromRgb(30, 41, 59) : Color.FromRgb(203, 213, 225)
        );
    }

    private FormattedText MakeText(string text, double fontSize, Color color, bool bold = false)
    {
        return new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Bizin Gothic Discord"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
            fontSize,
            new SolidColorBrush(color),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    private void DrawSimpleText(DrawingContext dc, string text, double fontSize, Color color, Point pos, bool centerX = false, bool bold = false)
    {
        var ft = MakeText(text, fontSize, color, bold);
        double x = centerX ? pos.X - ft.Width / 2.0 : pos.X;
        dc.DrawText(ft, new Point(x, pos.Y));
    }
}
