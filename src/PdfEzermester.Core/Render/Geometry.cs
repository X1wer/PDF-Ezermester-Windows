// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using PdfSharp.Drawing;

namespace PdfEzermester.Core.Render;

/// <summary>Builds an XGraphicsPath with the usual path commands (move, line, curves, arcs, close).</summary>
internal sealed class PathBuilder
{
    private bool _open;

    public XGraphicsPath Path { get; } = new();

    public XPoint Current { get; private set; }

    public void MoveTo(double x, double y)
    {
        if (_open)
        {
            Path.StartFigure();
        }
        Current = new XPoint(x, y);
        _open = false;
    }

    public void LineTo(double x, double y)
    {
        Path.AddLine(Current, new XPoint(x, y));
        Current = new XPoint(x, y);
        _open = true;
    }

    public void CubicTo(double x1, double y1, double x2, double y2, double x3, double y3)
    {
        Path.AddBezier(Current, new XPoint(x1, y1), new XPoint(x2, y2), new XPoint(x3, y3));
        Current = new XPoint(x3, y3);
        _open = true;
    }

    public void QuadTo(double cx, double cy, double x, double y)
    {
        var p0 = Current;
        CubicTo(p0.X + 2.0 / 3 * (cx - p0.X), p0.Y + 2.0 / 3 * (cy - p0.Y), x + 2.0 / 3 * (cx - x), y + 2.0 / 3 * (cy - y), x, y);
    }

    /// <summary>An arc of the ellipse in <paramref name="oval"/> from <paramref name="start"/> degrees, turning <paramref name="sweep"/> degrees (clockwise, y down).</summary>
    public void ArcTo(XRect oval, double start, double sweep)
    {
        if (oval.Width <= 0 || oval.Height <= 0 || Math.Abs(sweep) < 0.001)
        {
            return;
        }
        Path.AddArc(oval, start, sweep);
        var e = (start + sweep) * Math.PI / 180;
        Current = new XPoint(oval.X + oval.Width / 2 + Math.Cos(e) * oval.Width / 2, oval.Y + oval.Height / 2 + Math.Sin(e) * oval.Height / 2);
        _open = true;
    }

    public void Close()
    {
        Path.CloseFigure();
        _open = false;
    }

    public void Polygon(params double[] pts)
    {
        if (pts.Length < 4)
        {
            return;
        }
        var points = new XPoint[pts.Length / 2];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = new XPoint(pts[2 * i], pts[2 * i + 1]);
        }
        Path.AddPolygon(points);
        _open = false;
    }
}

/// <summary>The outlines of PowerPoint's preset shapes (the common ones; others are drawn as rectangles).</summary>
internal static class Geometry
{
    public static XGraphicsPath Path(string prst, XRect r, IReadOnlyDictionary<string, float> adj)
    {
        var b = new PathBuilder();
        var p = b.Path;
        var w = r.Width;
        var h = r.Height;
        var ss = Math.Min(w, h);
        double A(string name, double def) => (adj.TryGetValue(name, out var v) ? v : def) / 100000.0;
        var cx = r.X + w / 2;
        var cy = r.Y + h / 2;
        switch (prst)
        {
            case "ellipse":
            case "flowChartConnector":
                p.AddEllipse(r);
                break;
            case "roundRect":
            case "flowChartAlternateProcess":
            {
                var rad = Math.Min(ss / 2, ss * A("adj", 16667));
                if (rad <= 0)
                {
                    p.AddRectangle(r);
                }
                else
                {
                    p.AddRoundedRectangle(r.X, r.Y, r.Width, r.Height, 2 * rad, 2 * rad);
                }
                break;
            }
            case "triangle":
            case "flowChartExtract":
                b.Polygon(r.Left + w * A("adj", 50000), r.Top, r.Right, r.Bottom, r.Left, r.Bottom);
                break;
            case "rtTriangle":
                b.Polygon(r.Left, r.Top, r.Right, r.Bottom, r.Left, r.Bottom);
                break;
            case "diamond":
            case "flowChartDecision":
                b.Polygon(cx, r.Top, r.Right, cy, cx, r.Bottom, r.Left, cy);
                break;
            case "parallelogram":
            case "flowChartInputOutput":
            {
                var d = ss * A("adj", 25000);
                b.Polygon(r.Left + d, r.Top, r.Right, r.Top, r.Right - d, r.Bottom, r.Left, r.Bottom);
                break;
            }
            case "trapezoid":
            {
                var d = ss * A("adj", 25000);
                b.Polygon(r.Left + d, r.Top, r.Right - d, r.Top, r.Right, r.Bottom, r.Left, r.Bottom);
                break;
            }
            case "pentagon":
            case "homePlate":
            {
                var d = ss * A("adj", 50000);
                b.Polygon(r.Left, r.Top, r.Right - d, r.Top, r.Right, cy, r.Right - d, r.Bottom, r.Left, r.Bottom);
                break;
            }
            case "chevron":
            {
                var d = ss * A("adj", 50000);
                b.Polygon(r.Left, r.Top, r.Right - d, r.Top, r.Right, cy, r.Right - d, r.Bottom, r.Left, r.Bottom, r.Left + d, cy);
                break;
            }
            case "hexagon":
            {
                var d = ss * A("adj", 25000);
                b.Polygon(r.Left + d, r.Top, r.Right - d, r.Top, r.Right, cy, r.Right - d, r.Bottom, r.Left + d, r.Bottom, r.Left, cy);
                break;
            }
            case "octagon":
            {
                var d = ss * A("adj", 29289);
                b.Polygon(r.Left + d, r.Top, r.Right - d, r.Top, r.Right, r.Top + d, r.Right, r.Bottom - d, r.Right - d, r.Bottom, r.Left + d, r.Bottom, r.Left, r.Bottom - d, r.Left, r.Top + d);
                break;
            }
            case "regularPentagon":
                Regular(b, r, 5);
                break;
            case "star5":
                Star(b, r, 5, 0.38);
                break;
            case "star4":
                Star(b, r, 4, 0.25);
                break;
            case "star6":
                Star(b, r, 6, 0.5);
                break;
            case "rightArrow":
            case "leftArrow":
            case "upArrow":
            case "downArrow":
                Arrow(b, r, prst, A("adj1", 50000), A("adj2", 50000));
                break;
            case "plus":
            case "mathPlus":
            {
                var d = ss * A("adj", 25000);
                b.Polygon(r.Left + d, r.Top, r.Right - d, r.Top, r.Right - d, r.Top + d, r.Right, r.Top + d, r.Right, r.Bottom - d, r.Right - d, r.Bottom - d,
                    r.Right - d, r.Bottom, r.Left + d, r.Bottom, r.Left + d, r.Bottom - d, r.Left, r.Bottom - d, r.Left, r.Top + d, r.Left + d, r.Top + d);
                break;
            }
            case "line":
            case "straightConnector1":
            case "bentConnector2":
            case "bentConnector3":
            case "curvedConnector3":
                b.MoveTo(r.Left, r.Top);
                b.LineTo(r.Right, r.Bottom);
                break;
            case "snip1Rect":
            {
                var d = ss * A("adj", 16667);
                b.Polygon(r.Left, r.Top, r.Right - d, r.Top, r.Right, r.Top + d, r.Right, r.Bottom, r.Left, r.Bottom);
                break;
            }
            case "round1Rect":
            case "round2SameRect":
            {
                var d = Math.Min(ss / 2, ss * A("adj1", 16667));
                var both = prst == "round2SameRect";
                // Rounded top right (and top left for round2SameRect).
                b.MoveTo(r.Left + (both ? d : 0), r.Top);
                b.LineTo(r.Right - d, r.Top);
                b.ArcTo(new XRect(r.Right - 2 * d, r.Top, 2 * d, 2 * d), 270, 90);
                b.LineTo(r.Right, r.Bottom);
                b.LineTo(r.Left, r.Bottom);
                b.LineTo(r.Left, r.Top + (both ? d : 0));
                if (both)
                {
                    b.ArcTo(new XRect(r.Left, r.Top, 2 * d, 2 * d), 180, 90);
                }
                b.Close();
                break;
            }
            case "can":
            case "flowChartMagneticDisk":
            {
                var d = h * A("adj", 25000) / 2;
                p.AddRectangle(new XRect(r.Left, r.Top + d, w, Math.Max(0, h - 2 * d)));
                p.AddEllipse(new XRect(r.Left, r.Top, w, 2 * d));
                p.AddEllipse(new XRect(r.Left, r.Bottom - 2 * d, w, 2 * d));
                break;
            }
            default:
                p.AddRectangle(r);
                break;
        }
        return p;
    }

    public static bool IsOpen(string prst) => prst == "line" || prst.Contains("Connector", StringComparison.Ordinal);

    private static void Regular(PathBuilder b, XRect r, int n)
    {
        var pts = new double[n * 2];
        for (var i = 0; i < n; i++)
        {
            var ang = (-90.0 + 360.0 * i / n) * Math.PI / 180;
            pts[2 * i] = r.X + r.Width / 2 + Math.Cos(ang) * r.Width / 2;
            pts[2 * i + 1] = r.Y + r.Height / 2 + Math.Sin(ang) * r.Height / 2;
        }
        b.Polygon(pts);
    }

    private static void Star(PathBuilder b, XRect r, int n, double inner)
    {
        var pts = new double[n * 4];
        for (var i = 0; i < n * 2; i++)
        {
            var rad = i % 2 == 0 ? 1 : inner;
            var ang = (-90.0 + 180.0 * i / n) * Math.PI / 180;
            pts[2 * i] = r.X + r.Width / 2 + Math.Cos(ang) * r.Width / 2 * rad;
            pts[2 * i + 1] = r.Y + r.Height / 2 + Math.Sin(ang) * r.Height / 2 * rad;
        }
        b.Polygon(pts);
    }

    private static void Arrow(PathBuilder b, XRect r, string kind, double shaft, double headLen)
    {
        // Drawn pointing right, then turned.
        var horizontal = kind is "rightArrow" or "leftArrow";
        var len = horizontal ? r.Width : r.Height;
        var thick = horizontal ? r.Height : r.Width;
        var head = Math.Min(Math.Min(r.Width, r.Height) * headLen, len);
        var s0 = thick * (1 - shaft) / 2;
        var s1 = thick - s0;
        double[] pts = [0, s0, len - head, s0, len - head, 0, len, thick / 2, len - head, thick, len - head, s1, 0, s1];
        for (var i = 0; i < pts.Length; i += 2)
        {
            double x = pts[i], y = pts[i + 1];
            (pts[i], pts[i + 1]) = kind switch
            {
                "leftArrow" => (r.Right - x, r.Top + y),
                "downArrow" => (r.Right - y, r.Top + x),
                "upArrow" => (r.Left + y, r.Bottom - x),
                _ => (r.Left + x, r.Top + y),
            };
        }
        b.Polygon(pts);
    }
}
