using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using OpenTabletDriver.Desktop.Binding;

namespace OpenTabletDriver.A1201.UI.Controls;

/// <summary>
/// CLIP STUDIO PAINT-style interactive pressure curve graph:
/// - Left-drag control points to reshape the monotone cubic spline
/// - Left-click on empty curve area to add a new control point (up to 6 points)
/// - Right-click an interior control point to remove it
/// - Live green indicator shows real-time pen input pressure -> mapped output pressure
/// </summary>
public class PressureCurveCanvas : FrameworkElement
{
    private readonly List<(double x, double y)> _points = [(0.0, 0.0), (0.5, 0.5), (1.0, 1.0)];
    private int _dragIndex = -1;
    private int _hoverIndex = -1;
    private Rect _plotRect;

    public double LiveInputPressure { get; set; } // 0..1

    public IReadOnlyList<(double x, double y)> ControlPoints => _points;

    public event Action<IReadOnlyList<(double x, double y)>>? CurveChanged;

    public PressureCurveCanvas()
    {
        ClipToBounds = true;
    }

    public void SetPoints(IEnumerable<(double x, double y)> pts)
    {
        _points.Clear();
        _points.AddRange(pts.OrderBy(p => p.x));
        if (_points.Count < 2)
        {
            _points.Clear();
            _points.Add((0.0, 0.0));
            _points.Add((1.0, 1.0));
        }
        InvalidateVisual();
    }

    public void Refresh() => InvalidateVisual();

    private Point ToScreen(double nx, double ny) => new(
        _plotRect.Left + Math.Clamp(nx, 0, 1) * _plotRect.Width,
        _plotRect.Bottom - Math.Clamp(ny, 0, 1) * _plotRect.Height);

    private (double nx, double ny) ToNorm(Point p) => (
        Math.Clamp((p.X - _plotRect.Left) / Math.Max(1, _plotRect.Width), 0, 1),
        Math.Clamp((_plotRect.Bottom - p.Y) / Math.Max(1, _plotRect.Height), 0, 1));

    private int HitTestPoint(Point p)
    {
        for (int i = 0; i < _points.Count; i++)
        {
            if ((p - ToScreen(_points[i].x, _points[i].y)).Length <= 11.0)
                return i;
        }
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pos = e.GetPosition(this);

        if (_dragIndex >= 0)
        {
            var (nx, ny) = ToNorm(pos);
            if (_dragIndex == 0)
            {
                _points[0] = (0.0, Math.Round(ny, 3));
            }
            else if (_dragIndex == _points.Count - 1)
            {
                _points[^1] = (1.0, Math.Round(ny, 3));
            }
            else
            {
                double minX = _points[_dragIndex - 1].x + 0.03;
                double maxX = _points[_dragIndex + 1].x - 0.03;
                _points[_dragIndex] = (Math.Round(Math.Clamp(nx, minX, maxX), 3), Math.Round(ny, 3));
            }

            InvalidateVisual();
            CurveChanged?.Invoke(_points);
            return;
        }

        int hit = HitTestPoint(pos);
        if (hit != _hoverIndex)
        {
            _hoverIndex = hit;
            Cursor = hit >= 0 || _plotRect.Contains(pos) ? Cursors.Hand : Cursors.Arrow;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var pos = e.GetPosition(this);
        int hit = HitTestPoint(pos);

        if (hit >= 0)
        {
            _dragIndex = hit;
            CaptureMouse();
            return;
        }

        // Click inside plot to add a new control point (max 6)
        if (_plotRect.Contains(pos) && _points.Count < 6)
        {
            var (nx, ny) = ToNorm(pos);
            if (nx > 0.04 && nx < 0.96)
            {
                _points.Add((Math.Round(nx, 3), Math.Round(ny, 3)));
                _points.Sort((a, b) => a.x.CompareTo(b.x));
                _dragIndex = _points.FindIndex(p => Math.Abs(p.x - Math.Round(nx, 3)) < 0.002 && Math.Abs(p.y - Math.Round(ny, 3)) < 0.002);
                CaptureMouse();
                InvalidateVisual();
                CurveChanged?.Invoke(_points);
            }
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragIndex >= 0)
        {
            _dragIndex = -1;
            ReleaseMouseCapture();
        }
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        int hit = HitTestPoint(e.GetPosition(this));
        // Remove interior point only (keep start & end)
        if (hit > 0 && hit < _points.Count - 1)
        {
            _points.RemoveAt(hit);
            _hoverIndex = -1;
            InvalidateVisual();
            CurveChanged?.Invoke(_points);
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 60 || h < 60) return;

        bool light = Services.UiSettings.Current.IsLightTheme;
        dc.DrawRoundedRectangle(new SolidColorBrush(light ? Color.FromRgb(234, 239, 246) : Color.FromRgb(17, 19, 24)), null, new Rect(0, 0, w, h), 10, 10);

        double leftPad = 36;
        double rightPad = 14;
        double topPad = 14;
        double bottomPad = 26;

        double plotW = Math.Max(40, w - leftPad - rightPad);
        double plotH = Math.Max(40, h - topPad - bottomPad);
        _plotRect = new Rect(leftPad, topPad, plotW, plotH);

        // Plot background
        dc.DrawRectangle(
            new SolidColorBrush(light ? Color.FromRgb(255, 255, 255) : Color.FromRgb(22, 26, 36)),
            new Pen(new SolidColorBrush(light ? Color.FromRgb(203, 213, 225) : Color.FromRgb(56, 66, 88)), 1),
            _plotRect);

        // 4x4 grid lines
        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(70, 100, 116, 139)), 0.8);
        for (int i = 1; i < 4; i++)
        {
            double gx = _plotRect.Left + plotW * (i / 4.0);
            double gy = _plotRect.Top + plotH * (i / 4.0);
            dc.DrawLine(gridPen, new Point(gx, _plotRect.Top), new Point(gx, _plotRect.Bottom));
            dc.DrawLine(gridPen, new Point(_plotRect.Left, gy), new Point(_plotRect.Right, gy));
        }

        // Diagonal linear reference line (dashed)
        var diagPen = new Pen(new SolidColorBrush(Color.FromArgb(75, 148, 163, 184)), 1.0)
        {
            DashStyle = new DashStyle([4, 4], 0)
        };
        dc.DrawLine(diagPen, ToScreen(0, 0), ToScreen(1, 1));

        // Curve fill & stroke
        const int steps = 80;
        var fillGeo = new StreamGeometry();
        var lineGeo = new StreamGeometry();
        using (var fg = fillGeo.Open())
        using (var lg = lineGeo.Open())
        {
            Point p0 = ToScreen(0, PressureCurveFilter.EvaluateSpline(_points, 0));
            fg.BeginFigure(ToScreen(0, 0), true, true);
            fg.LineTo(p0, false, false);
            lg.BeginFigure(p0, false, false);

            for (int i = 1; i <= steps; i++)
            {
                double nx = i / (double)steps;
                double ny = PressureCurveFilter.EvaluateSpline(_points, nx);
                Point pt = ToScreen(nx, ny);
                fg.LineTo(pt, false, false);
                lg.LineTo(pt, true, true);
            }

            fg.LineTo(ToScreen(1, 0), false, false);
        }
        fillGeo.Freeze();
        lineGeo.Freeze();

        var areaBrush = new LinearGradientBrush(
            Color.FromArgb(80, 79, 140, 255),
            Color.FromArgb(8, 79, 140, 255),
            90);
        dc.DrawGeometry(areaBrush, null, fillGeo);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(79, 140, 255)), 2.2), lineGeo);

        // Live pen pressure indicator (vertical line + glowing green dot on curve)
        if (LiveInputPressure > 0.001)
        {
            double inP = Math.Clamp(LiveInputPressure, 0, 1);
            double outP = PressureCurveFilter.EvaluateSpline(_points, inP);
            Point livePt = ToScreen(inP, outP);

            var livePen = new Pen(new SolidColorBrush(Color.FromArgb(140, 52, 211, 153)), 1.2);
            dc.DrawLine(livePen, new Point(livePt.X, _plotRect.Bottom), livePt);
            dc.DrawLine(livePen, new Point(_plotRect.Left, livePt.Y), livePt);
            dc.DrawEllipse(
                new SolidColorBrush(Color.FromArgb(90, 52, 211, 153)),
                null, livePt, 9, 9);
            dc.DrawEllipse(
                new SolidColorBrush(Color.FromRgb(52, 211, 153)),
                new Pen(Brushes.White, 1.4), livePt, 4.5, 4.5);
        }

        // Control points
        for (int i = 0; i < _points.Count; i++)
        {
            Point pt = ToScreen(_points[i].x, _points[i].y);
            bool active = i == _dragIndex || i == _hoverIndex;
            dc.DrawEllipse(
                new SolidColorBrush(active ? Color.FromRgb(106, 160, 255) : Color.FromRgb(241, 245, 249)),
                new Pen(new SolidColorBrush(Color.FromRgb(79, 140, 255)), 2.2),
                pt, active ? 6.0 : 5.0, active ? 6.0 : 5.0);
        }

        // Axis labels
        Color axisCol = light ? Color.FromRgb(71, 85, 105) : Color.FromRgb(100, 116, 139);
        DrawText(dc, "100%", 9.5, axisCol, new Point(4, _plotRect.Top - 5));
        DrawText(dc, "50%", 9.5, axisCol, new Point(8, _plotRect.Top + plotH / 2.0 - 6));
        DrawText(dc, "0%", 9.5, axisCol, new Point(12, _plotRect.Bottom - 8));
        DrawText(dc, "入力筆圧 →", 10, light ? Color.FromRgb(51, 65, 85) : Color.FromRgb(148, 163, 184), new Point(_plotRect.Left + plotW / 2.0, _plotRect.Bottom + 6), centerX: true);
    }

    private void DrawText(DrawingContext dc, string text, double fontSize, Color color, Point pos, bool centerX = false)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface("Bizin Gothic Discord"),
            fontSize,
            new SolidColorBrush(color),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

        double x = centerX ? pos.X - ft.Width / 2.0 : pos.X;
        dc.DrawText(ft, new Point(x, pos.Y));
    }
}
