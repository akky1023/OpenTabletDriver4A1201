using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenTabletDriver.Plugin.Attributes;
using OpenTabletDriver.Plugin.Output;
using OpenTabletDriver.Plugin.Tablet;

namespace OpenTabletDriver.Desktop.Binding
{
    /// <summary>
    /// Interactive pressure curve filter (CLIP STUDIO PAINT style monotone cubic spline).
    /// Remaps raw tablet pressure [0..MaxPressure] before output modes (including Windows Ink).
    /// </summary>
    [PluginName("Pressure Curve")]
    public class PressureCurveFilter : IPositionedPipelineElement<IDeviceReport>
    {
        private List<(double x, double y)> _points = [(0.0, 0.0), (1.0, 1.0)];
        private string _pointsString = "0,0;1,1";
        private double[] _lut = BuildLut([(0.0, 0.0), (1.0, 1.0)]);

        [Property("Points")]
        public string Points
        {
            get => _pointsString;
            set
            {
                _pointsString = string.IsNullOrWhiteSpace(value) ? "0,0;1,1" : value;
                _points = ParsePoints(_pointsString);
                _lut = BuildLut(_points);
            }
        }

        [TabletReference]
        public TabletReference? TabletReference { get; set; }

        public PipelinePosition Position => PipelinePosition.PreTransform;

        public event Action<IDeviceReport>? Emit;

        public void Consume(IDeviceReport value)
        {
            if (value is ITabletReport tabletReport && tabletReport.Pressure > 0)
            {
                uint maxP = TabletReference?.Properties.Specifications.Pen.MaxPressure ?? 8191;
                if (maxP > 0)
                {
                    double norm = Math.Clamp(tabletReport.Pressure / (double)maxP, 0.0, 1.0);
                    double mapped = EvaluateLut(_lut, norm);
                    tabletReport.Pressure = (uint)Math.Clamp(Math.Round(mapped * maxP), 0, maxP);
                }
            }
            Emit?.Invoke(value);
        }

        public static List<(double x, double y)> ParsePoints(string? serialized)
        {
            var result = new List<(double x, double y)>();
            if (!string.IsNullOrWhiteSpace(serialized))
            {
                foreach (var pair in serialized.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = pair.Split(',');
                    if (parts.Length == 2 &&
                        double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) &&
                        double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
                    {
                        result.Add((Math.Clamp(x, 0.0, 1.0), Math.Clamp(y, 0.0, 1.0)));
                    }
                }
            }

            result = result.OrderBy(p => p.x).ToList();
            if (result.Count < 2)
                return [(0.0, 0.0), (1.0, 1.0)];

            result[0] = (0.0, result[0].y);
            result[^1] = (1.0, result[^1].y);
            return result;
        }

        public static string SerializePoints(IEnumerable<(double x, double y)> points)
        {
            return string.Join(";", points.OrderBy(p => p.x)
                .Select(p => $"{p.x.ToString("0.####", CultureInfo.InvariantCulture)},{p.y.ToString("0.####", CultureInfo.InvariantCulture)}"));
        }

        /// <summary>
        /// Evaluates a smooth Fritsch-Carlson monotone cubic Hermite spline through sorted control points.
        /// Guarantees no overshoot outside [0, 1] and smooth CLIP STUDIO-like feel.
        /// </summary>
        public static double EvaluateSpline(IReadOnlyList<(double x, double y)> pts, double x)
        {
            int n = pts.Count;
            if (n == 0) return x;
            if (n == 1) return pts[0].y;
            if (x <= pts[0].x) return pts[0].y;
            if (x >= pts[n - 1].x) return pts[n - 1].y;

            // Compute secants & monotone tangents
            double[] d = new double[n - 1];
            double[] m = new double[n];
            for (int i = 0; i < n - 1; i++)
            {
                double dx = Math.Max(1e-6, pts[i + 1].x - pts[i].x);
                d[i] = (pts[i + 1].y - pts[i].y) / dx;
            }

            m[0] = d[0];
            m[n - 1] = d[n - 2];
            for (int i = 1; i < n - 1; i++)
            {
                if (d[i - 1] * d[i] <= 0)
                    m[i] = 0;
                else
                    m[i] = (d[i - 1] + d[i]) * 0.5;
            }

            for (int i = 0; i < n - 1; i++)
            {
                if (Math.Abs(d[i]) < 1e-6)
                {
                    m[i] = 0;
                    m[i + 1] = 0;
                }
                else
                {
                    double a = m[i] / d[i];
                    double b = m[i + 1] / d[i];
                    double s = a * a + b * b;
                    if (s > 9.0)
                    {
                        double tau = 3.0 / Math.Sqrt(s);
                        m[i] = tau * a * d[i];
                        m[i + 1] = tau * b * d[i];
                    }
                }
            }

            // Find interval
            int seg = 0;
            while (seg < n - 2 && x > pts[seg + 1].x)
                seg++;

            double h = Math.Max(1e-6, pts[seg + 1].x - pts[seg].x);
            double t = (x - pts[seg].x) / h;
            double t2 = t * t;
            double t3 = t2 * t;

            double h00 = 2 * t3 - 3 * t2 + 1;
            double h10 = t3 - 2 * t2 + t;
            double h01 = -2 * t3 + 3 * t2;
            double h11 = t3 - t2;

            double y = h00 * pts[seg].y + h10 * h * m[seg] + h01 * pts[seg + 1].y + h11 * h * m[seg + 1];
            return Math.Clamp(y, 0.0, 1.0);
        }

        private static double[] BuildLut(IReadOnlyList<(double x, double y)> pts)
        {
            const int size = 1025;
            var lut = new double[size];
            for (int i = 0; i < size; i++)
                lut[i] = EvaluateSpline(pts, i / (double)(size - 1));
            return lut;
        }

        private static double EvaluateLut(double[] lut, double x)
        {
            double pos = Math.Clamp(x, 0.0, 1.0) * (lut.Length - 1);
            int idx = (int)pos;
            if (idx >= lut.Length - 1) return lut[^1];
            double frac = pos - idx;
            return lut[idx] + (lut[idx + 1] - lut[idx]) * frac;
        }
    }
}
