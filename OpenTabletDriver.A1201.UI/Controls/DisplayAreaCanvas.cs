using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace OpenTabletDriver.A1201.UI.Controls;

public record DisplayInfo(string Name, double X, double Y, double Width, double Height);

/// <summary>
/// Interactive visual preview of connected monitors and the mapped display region:
/// - Click any monitor directly to snap the green area to that monitor
/// - Drag the 4 corner handles of the green area to resize, or drag the center/interior to move
/// </summary>
public class DisplayAreaCanvas : FrameworkElement
{
    private enum DragMode { None, Move, ResizeTL, ResizeTR, ResizeBL, ResizeBR }

    private DragMode _dragMode = DragMode.None;
    private Point _dragStartMouse;
    private double _dragStartW, _dragStartH, _dragStartCx, _dragStartCy;
    private bool _movedDuringDrag;

    private double _lastScale = 1.0;
    private double _lastOx, _lastOy;
    private Rect _lastGreenRect;
    private readonly List<(DisplayInfo info, Rect rect)> _monitorRects = [];

    public List<DisplayInfo> Displays { get; set; } = [];
    public double VirtualWidth { get; set; } = 1920;
    public double VirtualHeight { get; set; } = 1080;

    public double AreaWidth { get; set; } = 1920;
    public double AreaHeight { get; set; } = 1080;
    public double AreaCenterX { get; set; } = 960;
    public double AreaCenterY { get; set; } = 540;

    public event Action<double, double, double, double>? AreaChanged;

    public DisplayAreaCanvas()
    {
        ClipToBounds = true;
    }

    public void Refresh() => InvalidateVisual();

    private DragMode HitTestHandle(Point p)
    {
        const double hr = 10.0;
        if ((p - _lastGreenRect.TopLeft).Length <= hr) return DragMode.ResizeTL;
        if ((p - _lastGreenRect.TopRight).Length <= hr) return DragMode.ResizeTR;
        if ((p - _lastGreenRect.BottomLeft).Length <= hr) return DragMode.ResizeBL;
        if ((p - _lastGreenRect.BottomRight).Length <= hr) return DragMode.ResizeBR;
        if (_lastGreenRect.Contains(p)) return DragMode.Move;
        return DragMode.None;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var pos = e.GetPosition(this);
        _movedDuringDrag = false;
        _dragStartMouse = pos;
        _dragStartW = AreaWidth;
        _dragStartH = AreaHeight;
        _dragStartCx = AreaCenterX;
        _dragStartCy = AreaCenterY;

        var hit = HitTestHandle(pos);
        if (hit != DragMode.None)
        {
            _dragMode = hit;
            CaptureMouse();
            return;
        }

        // Clicked directly on a monitor outside the green area -> snap immediately to that monitor!
        foreach (var (info, rect) in _monitorRects)
        {
            if (rect.Contains(pos))
            {
                SnapToMonitor(info);
                return;
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pos = e.GetPosition(this);

        if (_dragMode == DragMode.None)
        {
            var hit = HitTestHandle(pos);
            Cursor = hit switch
            {
                DragMode.ResizeTL or DragMode.ResizeBR => Cursors.SizeNWSE,
                DragMode.ResizeTR or DragMode.ResizeBL => Cursors.SizeNESW,
                DragMode.Move => Cursors.SizeAll,
                _ => _monitorRects.Any(m => m.rect.Contains(pos)) ? Cursors.Hand : Cursors.Arrow
            };
            return;
        }

        if (_lastScale <= 0) return;

        if ((pos - _dragStartMouse).Length > 3)
            _movedDuringDrag = true;

        double dx = (pos.X - _dragStartMouse.X) / _lastScale;
        double dy = (pos.Y - _dragStartMouse.Y) / _lastScale;

        if (_dragMode == DragMode.Move)
        {
            AreaCenterX = Math.Round(Math.Clamp(_dragStartCx + dx, 0, VirtualWidth), 0);
            AreaCenterY = Math.Round(Math.Clamp(_dragStartCy + dy, 0, VirtualHeight), 0);
        }
        else
        {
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

            double newW = Math.Clamp(right - left, 64, VirtualWidth);
            double newH = Math.Clamp(bottom - top, 64, VirtualHeight);
            double newCx = _dragMode is DragMode.ResizeTL or DragMode.ResizeBL
                ? (_dragStartCx + _dragStartW / 2.0) - newW / 2.0
                : (_dragStartCx - _dragStartW / 2.0) + newW / 2.0;
            double newCy = _dragMode is DragMode.ResizeTL or DragMode.ResizeTR
                ? (_dragStartCy + _dragStartH / 2.0) - newH / 2.0
                : (_dragStartCy - _dragStartH / 2.0) + newH / 2.0;

            AreaWidth = Math.Round(newW, 0);
            AreaHeight = Math.Round(newH, 0);
            AreaCenterX = Math.Round(Math.Clamp(newCx, 0, VirtualWidth), 0);
            AreaCenterY = Math.Round(Math.Clamp(newCy, 0, VirtualHeight), 0);
        }

        InvalidateVisual();
        AreaChanged?.Invoke(AreaWidth, AreaHeight, AreaCenterX, AreaCenterY);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragMode != DragMode.None)
        {
            bool wasClickOnly = !_movedDuringDrag && _dragMode == DragMode.Move;
            _dragMode = DragMode.None;
            ReleaseMouseCapture();

            // If the user simply clicked (without dragging) on a monitor inside a larger green area, snap to that monitor!
            if (wasClickOnly)
            {
                var pos = e.GetPosition(this);
                foreach (var (info, rect) in _monitorRects)
                {
                    if (rect.Contains(pos))
                    {
                        SnapToMonitor(info);
                        break;
                    }
                }
            }
        }
    }

    private void SnapToMonitor(DisplayInfo info)
    {
        AreaWidth = info.Width;
        AreaHeight = info.Height;
        AreaCenterX = info.X + info.Width / 2.0;
        AreaCenterY = info.Y + info.Height / 2.0;
        InvalidateVisual();
        AreaChanged?.Invoke(AreaWidth, AreaHeight, AreaCenterX, AreaCenterY);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        _monitorRects.Clear();

        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 30 || h < 30) return;

        bool light = Services.UiSettings.Current.IsLightTheme;
        dc.DrawRoundedRectangle(new SolidColorBrush(light ? Color.FromRgb(234, 239, 246) : Color.FromRgb(17, 19, 24)), null, new Rect(0, 0, w, h), 10, 10);

        double vw = Math.Max(1, VirtualWidth);
        double vh = Math.Max(1, VirtualHeight);

        double pad = 20;
        double scale = Math.Min((w - pad * 2) / vw, (h - pad * 2 - 14) / vh);
        double ox = (w - vw * scale) / 2.0;
        double oy = (h - vh * scale - 12) / 2.0;
        _lastScale = scale;
        _lastOx = ox;
        _lastOy = oy;

        // Draw each monitor
        var monFill = new SolidColorBrush(light ? Color.FromRgb(255, 255, 255) : Color.FromRgb(28, 32, 43));
        var monPen = new Pen(new SolidColorBrush(light ? Color.FromRgb(180, 194, 214) : Color.FromRgb(71, 82, 106)), 1.2);
        var monText = new SolidColorBrush(light ? Color.FromRgb(51, 65, 85) : Color.FromRgb(148, 163, 184));
        foreach (var d in Displays)
        {
            Rect r = new(ox + d.X * scale, oy + d.Y * scale, d.Width * scale, d.Height * scale);
            _monitorRects.Add((d, r));
            dc.DrawRoundedRectangle(monFill, monPen, r, 4, 4);

            var ft = new FormattedText(
                $"{d.Name}\n{d.Width:0}×{d.Height:0}",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface("Bizin Gothic Discord"),
                10,
                monText,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft, new Point(r.X + 6, r.Y + 5));
        }

        // Draw mapped green display area + 4 corner handles + center handle
        double mw = Math.Max(8, AreaWidth * scale);
        double mh = Math.Max(8, AreaHeight * scale);
        double mx = ox + (AreaCenterX - AreaWidth / 2.0) * scale;
        double my = oy + (AreaCenterY - AreaHeight / 2.0) * scale;
        _lastGreenRect = new Rect(mx, my, mw, mh);

        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(70, 52, 211, 153)),
            new Pen(new SolidColorBrush(Color.FromRgb(52, 211, 153)), 2),
            _lastGreenRect, 3, 3);

        var handleFill = new SolidColorBrush(Color.FromRgb(241, 245, 249));
        var handlePen = new Pen(new SolidColorBrush(Color.FromRgb(52, 211, 153)), 2);
        foreach (var hp in new[] { _lastGreenRect.TopLeft, _lastGreenRect.TopRight, _lastGreenRect.BottomLeft, _lastGreenRect.BottomRight })
            dc.DrawEllipse(handleFill, handlePen, hp, 4.5, 4.5);

        Point gCenter = new(mx + mw / 2.0, my + mh / 2.0);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(190, 52, 211, 153)), new Pen(Brushes.White, 1.3), gCenter, 5, 5);
    }
}
