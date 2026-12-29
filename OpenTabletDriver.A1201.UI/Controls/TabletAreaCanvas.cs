using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace OpenTabletDriver.A1201.UI.Controls;

/// <summary>
/// Interactive visual preview of the Artisul A1201 tablet body:
/// - Outer rotation handle around the tablet body (drag to rotate; snaps to 90° steps in (-180, 180], hold Shift for free angle)
/// - Blue mapped area with 4 corner resize handles + center move handle
/// - Live pen cursor + live green highlight on physical buttons (0..7) and touch bar (8..23)
/// </summary>
public class TabletAreaCanvas : FrameworkElement
{
    public const double ActiveWidthMm = 258.45;
    public const double ActiveHeightMm = 161.55;
    public const double MaxRawX = 51690.0;
    public const double MaxRawY = 32310.0;
    public const double UnitsPerMm = 200.0;

    public const double TouchBarHeightMm = 10.0;
    public const double LeftBezelMm = 48.0;
    public const double RightBezelMm = 22.0;
    public const double TopBezelMm = 18.0;
    public const double BottomBezelMm = 18.0;

    private enum DragMode { None, MoveArea, ResizeTL, ResizeTR, ResizeBL, ResizeBR, Rotate }

    private DragMode _dragMode = DragMode.None;
    private Point _dragStartMouse;
    private double _dragStartW, _dragStartH, _dragStartCx, _dragStartCy;
    private double _dragStartRot;
    private double _dragStartAngle;

    // Cached render geometry for hit testing
    private double _lastScale = 1.0;
    private Point _lastCenter;
    private Point _lastActiveOrigin;
    private Point _lastRotateKnobPos;
    private Point _handleTL, _handleTR, _handleBL, _handleBR, _handleCenter;
    private Point[] _areaPoly = new Point[4];

    public double AreaWidth { get; set; } = ActiveWidthMm;
    public double AreaHeight { get; set; } = ActiveHeightMm;
    public double AreaCenterX { get; set; } = ActiveWidthMm / 2.0;
    public double AreaCenterY { get; set; } = ActiveHeightMm / 2.0;
    public double RotationDeg { get; set; } = 0.0; // Stored in (-180, 180]
    public bool LockAspectRatio { get; set; }

    public bool HasLivePen { get; set; }
    public double LivePenNormX { get; set; }
    public double LivePenNormY { get; set; }
    public double LivePenPressure { get; set; }
    public bool[]? LiveAuxButtons { get; set; }

    public event Action<double, double, double, double>? AreaChanged;
    public event Action<double>? RotationChanged;

    public TabletAreaCanvas()
    {
        ClipToBounds = true;
    }

    public static double NormalizeAngle180(double deg)
    {
        double a = ((deg % 360.0) + 360.0) % 360.0; // [0, 360)
        if (a > 180.0) a -= 360.0;                  // (-180, 180]
        if (Math.Abs(a) < 0.001) a = 0.0;
        return a;
    }

    public void Refresh() => InvalidateVisual();

    private DragMode HitTest(Point p)
    {
        const double hr = 11.0;
        if ((p - _handleTL).Length <= hr) return DragMode.ResizeTL;
        if ((p - _handleTR).Length <= hr) return DragMode.ResizeTR;
        if ((p - _handleBL).Length <= hr) return DragMode.ResizeBL;
        if ((p - _handleBR).Length <= hr) return DragMode.ResizeBR;
        if ((p - _lastRotateKnobPos).Length <= 15.0) return DragMode.Rotate;

        if ((p - _handleCenter).Length <= 14.0 || IsPointInQuad(p, _areaPoly))
            return DragMode.MoveArea;

        return DragMode.None;
    }

    private static bool IsPointInQuad(Point p, Point[] q)
    {
        if (q.Length != 4) return false;
        bool hasNeg = false, hasPos = false;
        for (int i = 0; i < 4; i++)
        {
            var a = q[i];
            var b = q[(i + 1) % 4];
            double cross = (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
            if (cross < 0) hasNeg = true;
            if (cross > 0) hasPos = true;
        }
        return !(hasNeg && hasPos);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var pos = e.GetPosition(this);
        _dragMode = HitTest(pos);
        if (_dragMode == DragMode.None) return;

        _dragStartMouse = pos;
        _dragStartW = AreaWidth;
        _dragStartH = AreaHeight;
        _dragStartCx = AreaCenterX;
        _dragStartCy = AreaCenterY;
        _dragStartRot = RotationDeg;
        _dragStartAngle = Math.Atan2(pos.Y - _lastCenter.Y, pos.X - _lastCenter.X) * 180.0 / Math.PI;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pos = e.GetPosition(this);

        if (_dragMode == DragMode.None)
        {
            var hit = HitTest(pos);
            Cursor = hit switch
            {
                DragMode.Rotate => Cursors.Hand,
                DragMode.MoveArea => Cursors.SizeAll,
                DragMode.ResizeTL or DragMode.ResizeBR => Cursors.SizeNWSE,
                DragMode.ResizeTR or DragMode.ResizeBL => Cursors.SizeNESW,
                _ => Cursors.Arrow
            };
            return;
        }

        if (_dragMode == DragMode.Rotate)
        {
            double curAngle = Math.Atan2(pos.Y - _lastCenter.Y, pos.X - _lastCenter.X) * 180.0 / Math.PI;
            double delta = curAngle - _dragStartAngle;
            double rawRot = NormalizeAngle180(_dragStartRot + delta);

            // Default: snap to 90° steps (-90, 0, 90, 180). Hold Shift for free rotation!
            double finalRot = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
                ? Math.Round(rawRot, 1)
                : NormalizeAngle180(Math.Round(rawRot / 90.0) * 90.0);

            if (Math.Abs(finalRot - RotationDeg) > 0.01)
            {
                RotationDeg = finalRot;
                InvalidateVisual();
                RotationChanged?.Invoke(finalRot);
            }
            return;
        }

        if (_lastScale <= 0) return;

        // Convert screen-space drag into tablet-local mm delta
        double dxScreen = (pos.X - _dragStartMouse.X) / _lastScale;
        double dyScreen = (pos.Y - _dragStartMouse.Y) / _lastScale;
        double rad = -RotationDeg * Math.PI / 180.0;
        double dx = dxScreen * Math.Cos(rad) - dyScreen * Math.Sin(rad);
        double dy = dxScreen * Math.Sin(rad) + dyScreen * Math.Cos(rad);

        if (_dragMode == DragMode.MoveArea)
        {
            AreaCenterX = Math.Clamp(_dragStartCx + dx, 0, ActiveWidthMm);
            AreaCenterY = Math.Clamp(_dragStartCy + dy, 0, ActiveHeightMm);
        }
        else
        {
            // Resize from opposite corner anchored
            double left = _dragStartCx - _dragStartW / 2.0;
            double right = _dragStartCx + _dragStartW / 2.0;
            double top = _dragStartCy - _dragStartH / 2.0;
            double bottom = _dragStartCy + _dragStartH / 2.0;

            switch (_dragMode)
            {
                case DragMode.ResizeTL: left += dx; top += dy; break;
                case DragMode.ResizeTR: right += dx; top += dy; break;
                case DragMode.ResizeBL: left += dx; bottom += dy; break;
                case DragMode.ResizeBR: right += dx; bottom += dy; break;
            }

            double newW = Math.Clamp(right - left, 10.0, ActiveWidthMm);
            double newH = Math.Clamp(bottom - top, 10.0, ActiveHeightMm);

            if (LockAspectRatio && _dragStartH > 0)
            {
                double ratio = _dragStartW / _dragStartH;
                newH = Math.Clamp(newW / ratio, 10.0, ActiveHeightMm);
                newW = Math.Clamp(newH * ratio, 10.0, ActiveWidthMm);
            }

            // Re-anchor opposite corner
            double newCx = _dragMode is DragMode.ResizeTL or DragMode.ResizeBL
                ? (_dragStartCx + _dragStartW / 2.0) - newW / 2.0
                : (_dragStartCx - _dragStartW / 2.0) + newW / 2.0;
            double newCy = _dragMode is DragMode.ResizeTL or DragMode.ResizeTR
                ? (_dragStartCy + _dragStartH / 2.0) - newH / 2.0
                : (_dragStartCy - _dragStartH / 2.0) + newH / 2.0;

            AreaWidth = Math.Round(newW, 2);
            AreaHeight = Math.Round(newH, 2);
            AreaCenterX = Math.Round(Math.Clamp(newCx, 0, ActiveWidthMm), 2);
            AreaCenterY = Math.Round(Math.Clamp(newCy, 0, ActiveHeightMm), 2);
        }

        InvalidateVisual();
        AreaChanged?.Invoke(AreaWidth, AreaHeight, AreaCenterX, AreaCenterY);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            ReleaseMouseCapture();
        }
    }

    private Point TransformLocalToScreen(Point local)
    {
        double rad = RotationDeg * Math.PI / 180.0;
        double dx = local.X - _lastCenter.X;
        double dy = local.Y - _lastCenter.Y;
        return new Point(
            _lastCenter.X + dx * Math.Cos(rad) - dy * Math.Sin(rad),
            _lastCenter.Y + dx * Math.Sin(rad) + dy * Math.Cos(rad));
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 40 || h < 40) return;

        bool light = Services.UiSettings.Current.IsLightTheme;
        dc.DrawRoundedRectangle(new SolidColorBrush(light ? Color.FromRgb(234, 239, 246) : Color.FromRgb(17, 19, 24)), null, new Rect(0, 0, w, h), 10, 10);

        double bodyW = LeftBezelMm + ActiveWidthMm + RightBezelMm;
        double bodyH = TopBezelMm + TouchBarHeightMm + ActiveHeightMm + BottomBezelMm;

        // Rotation-invariant scale based on max(bodyW, bodyH) so 0°/90°/180°/-90° NEVER changes size,
        // while keeping the tablet body much larger and easier to manipulate than diagonal-based scaling!
        double maxSpan = Math.Max(bodyW, bodyH);
        double pad = 26;
        double scale = Math.Min((w - pad * 2) / maxSpan, (h - pad * 2) / maxSpan);
        _lastScale = scale;

        Point center = new(w / 2.0, h / 2.0 + 4);
        _lastCenter = center;

        // Subtle screen-top vector triangle mark (fixed)
        var triGeo = new StreamGeometry();
        using (var tg = triGeo.Open())
        {
            tg.BeginFigure(new Point(w / 2.0, 6), true, true);
            tg.LineTo(new Point(w / 2.0 - 4.5, 13), false, false);
            tg.LineTo(new Point(w / 2.0 + 4.5, 13), false, false);
        }
        triGeo.Freeze();
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(140, 148, 163, 184)), null, triGeo);

        // ===== Rotated Tablet Body =====
        dc.PushTransform(new RotateTransform(RotationDeg, center.X, center.Y));

        double bx = center.X - (bodyW * scale) / 2.0;
        double by = center.Y - (bodyH * scale) / 2.0;
        Rect bodyRect = new(bx, by, bodyW * scale, bodyH * scale);

        // Crop-style rotation handle attached just above the top-center of the tablet body
        Point stemStartLocal = new(center.X, by);
        Point knobLocal = new(center.X, by - 20);
        _lastRotateKnobPos = TransformLocalToScreen(knobLocal);
        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(79, 140, 255)), 1.6), stemStartLocal, knobLocal);

        dc.DrawRoundedRectangle(
            new SolidColorBrush(light ? Color.FromRgb(255, 255, 255) : Color.FromRgb(30, 35, 48)),
            new Pen(new SolidColorBrush(light ? Color.FromRgb(148, 163, 184) : Color.FromRgb(71, 82, 106)), 1.5),
            bodyRect, 11, 11);

        // USB-C port
        double usbH = 18 * scale;
        double usbW = 6 * scale;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(100, 116, 139)), null,
            new Rect(bx - usbW * 0.6, by + (bodyH * scale) * 0.5 - usbH / 2.0, usbW, usbH), 2, 2);

        // 8 physical express keys
        double keyW = 14 * scale;
        double keyH = 15 * scale;
        double keyX = bx + (LeftBezelMm * 0.5 - 7) * scale;
        double keysStartY = by + (TopBezelMm + TouchBarHeightMm + 8) * scale;
        double keyStep = ((ActiveHeightMm - 16) / 8.0) * scale;

        var keyFill = new SolidColorBrush(light ? Color.FromRgb(226, 232, 240) : Color.FromRgb(45, 53, 72));
        var keyPen = new Pen(new SolidColorBrush(light ? Color.FromRgb(148, 163, 184) : Color.FromRgb(94, 109, 140)), 1);
        var activeFill = new SolidColorBrush(Color.FromArgb(215, 52, 211, 153));
        var activePen = new Pen(new SolidColorBrush(Color.FromRgb(52, 211, 153)), 1.5);
        for (int i = 0; i < 8; i++)
        {
            double ky = keysStartY + i * keyStep + (i >= 4 ? 3 * scale : 0);
            Rect kr = new(keyX, ky, keyW, Math.Min(keyH, keyStep - 2));
            bool pressed = LiveAuxButtons != null && i < LiveAuxButtons.Length && LiveAuxButtons[i];
            dc.DrawRoundedRectangle(pressed ? activeFill : keyFill, pressed ? activePen : keyPen, kr, 3, 3);
        }

        // Top 16 soft-key touch bar
        double activeX = bx + LeftBezelMm * scale;
        double barY = by + TopBezelMm * scale;
        double barH = TouchBarHeightMm * scale;
        double activeW = ActiveWidthMm * scale;
        double activeH = ActiveHeightMm * scale;
        double activeY = barY + barH;
        _lastActiveOrigin = new Point(activeX, activeY);

        bool anyTouchBarPressed = false;
        if (LiveAuxButtons != null)
        {
            for (int i = 8; i < Math.Min(24, LiveAuxButtons.Length); i++)
                if (LiveAuxButtons[i]) { anyTouchBarPressed = true; break; }
        }

        Rect barRect = new(activeX, barY, activeW, barH);
        dc.DrawRoundedRectangle(
            new SolidColorBrush(anyTouchBarPressed ? Color.FromArgb(75, 52, 211, 153) : Color.FromArgb(90, 79, 140, 255)),
            new Pen(new SolidColorBrush(anyTouchBarPressed ? Color.FromRgb(52, 211, 153) : Color.FromArgb(160, 79, 140, 255)), anyTouchBarPressed ? 1.5 : 1),
            barRect, 2, 2);

        if (LiveAuxButtons != null)
        {
            double segW = activeW / 16.0;
            for (int i = 0; i < 16; i++)
            {
                int idx = 8 + i;
                if (idx < LiveAuxButtons.Length && LiveAuxButtons[idx])
                    dc.DrawRoundedRectangle(activeFill, activePen, new Rect(activeX + i * segW, barY, segW, barH), 2, 2);
            }
        }

        var divPen = new Pen(new SolidColorBrush(Color.FromArgb(100, 148, 163, 184)), 0.7);
        for (int i = 1; i < 16; i++)
        {
            double dx = activeX + activeW * (i / 16.0);
            dc.DrawLine(divPen, new Point(dx, barY + 1), new Point(dx, barY + barH - 1));
        }

        // Active drawing surface
        dc.DrawRectangle(
            new SolidColorBrush(light ? Color.FromRgb(241, 245, 249) : Color.FromRgb(22, 26, 36)),
            new Pen(new SolidColorBrush(light ? Color.FromRgb(180, 194, 214) : Color.FromRgb(64, 75, 98)), 1),
            new Rect(activeX, activeY, activeW, activeH));

        // Mapped blue area
        double mapW = Math.Max(4, AreaWidth * scale);
        double mapH = Math.Max(4, AreaHeight * scale);
        double mapCx = activeX + AreaCenterX * scale;
        double mapCy = activeY + AreaCenterY * scale;
        Rect mapRect = new(mapCx - mapW / 2.0, mapCy - mapH / 2.0, mapW, mapH);

        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(75, 79, 140, 255)),
            new Pen(new SolidColorBrush(Color.FromRgb(79, 140, 255)), 2),
            mapRect, 3, 3);

        // Cache screen-space coordinates of the 4 corners & center for hit testing
        _handleTL = TransformLocalToScreen(mapRect.TopLeft);
        _handleTR = TransformLocalToScreen(mapRect.TopRight);
        _handleBL = TransformLocalToScreen(mapRect.BottomLeft);
        _handleBR = TransformLocalToScreen(mapRect.BottomRight);
        _handleCenter = TransformLocalToScreen(new Point(mapCx, mapCy));
        _areaPoly = [_handleTL, _handleTR, _handleBR, _handleBL];

        // Live pen cursor
        if (HasLivePen)
        {
            double px = activeX + Math.Clamp(LivePenNormX, 0, 1) * activeW;
            double py = activeY + Math.Clamp(LivePenNormY, 0, 1) * activeH;
            double r = 4.0 + LivePenPressure * 4.5;
            dc.DrawEllipse(
                new SolidColorBrush(Color.FromArgb(115, 52, 211, 153)),
                new Pen(new SolidColorBrush(Color.FromRgb(52, 211, 153)), 1.5),
                new Point(px, py), r, r);
        }

        dc.Pop();

        // ===== Unrotated Handles (drawn crisp on top) =====
        var handleFill = new SolidColorBrush(Color.FromRgb(241, 245, 249));
        var handlePen = new Pen(new SolidColorBrush(Color.FromRgb(79, 140, 255)), 2);
        foreach (var hp in new[] { _handleTL, _handleTR, _handleBL, _handleBR })
            dc.DrawEllipse(handleFill, handlePen, hp, 4.5, 4.5);

        // Center move handle
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(190, 79, 140, 255)), new Pen(Brushes.White, 1.4), _handleCenter, 5.5, 5.5);

        // Outer Rotation Knob (vector SVG circular arrow icon)
        Color knobBg = _dragMode == DragMode.Rotate
            ? Color.FromRgb(79, 140, 255)
            : (light ? Color.FromRgb(255, 255, 255) : Color.FromRgb(37, 42, 56));
        Color knobIcon = _dragMode == DragMode.Rotate
            ? Color.FromRgb(255, 255, 255)
            : (light ? Color.FromRgb(37, 99, 235) : Color.FromRgb(241, 245, 249));

        dc.DrawEllipse(
            new SolidColorBrush(knobBg),
            new Pen(new SolidColorBrush(light ? Color.FromRgb(37, 99, 235) : Color.FromRgb(79, 140, 255)), 1.8),
            _lastRotateKnobPos, 11, 11);

        var rotPen = new Pen(new SolidColorBrush(knobIcon), 1.6)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        var rotGeo = Geometry.Parse("M 19,12 A 7,7 0 1 1 16.9,7.1 M 19,5 V 9.5 H 14.5");
        dc.PushTransform(new TranslateTransform(_lastRotateKnobPos.X - 6.0, _lastRotateKnobPos.Y - 6.0));
        dc.PushTransform(new ScaleTransform(0.5, 0.5));
        dc.DrawGeometry(null, rotPen, rotGeo);
        dc.Pop();
        dc.Pop();

        // Bottom angle indicator only (clean & minimal)
        DrawText(dc, $"{RotationDeg:0.#}°", 11.5, light ? Color.FromRgb(71, 85, 105) : Color.FromRgb(148, 163, 184),
            new Point(w / 2.0, h - 18), centerX: true);
    }

    private void DrawText(DrawingContext dc, string text, double fontSize, Color color, Point pos, bool centerX = false)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface("Bizin Gothic Discord"),
            Math.Clamp(fontSize, 8, 16),
            new SolidColorBrush(color),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

        double x = centerX ? pos.X - ft.Width / 2.0 : pos.X;
        dc.DrawText(ft, new Point(x, pos.Y));
    }
}
