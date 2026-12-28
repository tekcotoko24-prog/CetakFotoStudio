using System.Windows;
using System.Windows.Media;
using CetakFotoStudio.Models;
using Point = System.Windows.Point;

namespace CetakFotoStudio.Services;

public static class FrameGeometryHelper
{
    public static string GetShapeDisplayName(FrameShape shape) => shape switch
    {
        FrameShape.Rectangle => "Persegi",
        FrameShape.RoundedRectangle => "Membulat (Rounded)",
        FrameShape.Ellipse => "Lingkaran / Oval",
        FrameShape.Heart => "Hati (Heart)",
        FrameShape.Star => "Bintang (Star)",
        FrameShape.Hexagon => "Segi Enam (Hexagon)",
        FrameShape.Diamond => "Belah Ketupat",
        FrameShape.Arch => "Lengkung (Arch)",
        _ => "Persegi"
    };

    public static Geometry CreateGeometry(Rect rect, FrameShape shape, double cornerRadiusRatio = 0.12)
    {
        Geometry geo = shape switch
        {
            FrameShape.RoundedRectangle => CreateRoundedRect(rect, cornerRadiusRatio),
            FrameShape.Ellipse => new EllipseGeometry(rect),
            FrameShape.Heart => CreateHeart(rect),
            FrameShape.Star => CreateStar(rect, 5, 0.44),
            FrameShape.Hexagon => CreatePolygon(rect, 6, -Math.PI / 2.0),
            FrameShape.Diamond => CreatePolygon(rect, 4, -Math.PI / 2.0),
            FrameShape.Arch => CreateArch(rect),
            _ => new RectangleGeometry(rect)
        };
        geo.Freeze();
        return geo;
    }

    private static Geometry CreateRoundedRect(Rect rect, double cornerRadiusRatio)
    {
        double r = Math.Clamp(cornerRadiusRatio, 0.0, 0.5) * Math.Min(rect.Width, rect.Height);
        return new RectangleGeometry(rect, r, r);
    }

    private static Geometry CreatePolygon(Rect rect, int sides, double startAngleRad)
    {
        double cx = rect.Left + rect.Width / 2.0;
        double cy = rect.Top + rect.Height / 2.0;
        double rx = rect.Width / 2.0;
        double ry = rect.Height / 2.0;

        var g = new StreamGeometry();
        using var ctx = g.Open();
        for (int i = 0; i < sides; i++)
        {
            double angle = startAngleRad + 2.0 * Math.PI * i / sides;
            var pt = new Point(cx + Math.Cos(angle) * rx, cy + Math.Sin(angle) * ry);
            if (i == 0)
                ctx.BeginFigure(pt, isFilled: true, isClosed: true);
            else
                ctx.LineTo(pt, isStroked: true, isSmoothJoin: false);
        }
        return g;
    }

    private static Geometry CreateStar(Rect rect, int points, double innerRatio)
    {
        double cx = rect.Left + rect.Width / 2.0;
        double cy = rect.Top + rect.Height / 2.0;
        double rx = rect.Width / 2.0;
        double ry = rect.Height / 2.0;
        int total = points * 2;

        var g = new StreamGeometry();
        using var ctx = g.Open();
        for (int i = 0; i < total; i++)
        {
            double angle = -Math.PI / 2.0 + Math.PI * i / points;
            double scale = i % 2 == 0 ? 1.0 : innerRatio;
            var pt = new Point(cx + Math.Cos(angle) * rx * scale, cy + Math.Sin(angle) * ry * scale);
            if (i == 0)
                ctx.BeginFigure(pt, isFilled: true, isClosed: true);
            else
                ctx.LineTo(pt, isStroked: true, isSmoothJoin: false);
        }
        return g;
    }

    private static Geometry CreateHeart(Rect rect)
    {
        double x = rect.Left;
        double y = rect.Top;
        double w = rect.Width;
        double h = rect.Height;

        Point P(double nx, double ny) => new(x + nx * w, y + ny * h);

        var g = new StreamGeometry();
        using var ctx = g.Open();
        ctx.BeginFigure(P(0.50, 0.94), isFilled: true, isClosed: true);
        // Left lobe
        ctx.BezierTo(P(0.10, 0.68), P(-0.02, 0.34), P(0.14, 0.16), true, true);
        ctx.BezierTo(P(0.28, 0.01), P(0.45, 0.09), P(0.50, 0.25), true, true);
        // Right lobe
        ctx.BezierTo(P(0.55, 0.09), P(0.72, 0.01), P(0.86, 0.16), true, true);
        ctx.BezierTo(P(1.02, 0.34), P(0.90, 0.68), P(0.50, 0.94), true, true);
        return g;
    }

    private static Geometry CreateArch(Rect rect)
    {
        double x = rect.Left;
        double y = rect.Top;
        double w = rect.Width;
        double h = rect.Height;
        double archR = Math.Min(w / 2.0, h * 0.65);

        var g = new StreamGeometry();
        using var ctx = g.Open();
        ctx.BeginFigure(new Point(x, y + h), isFilled: true, isClosed: true);
        ctx.LineTo(new Point(x, y + archR), true, false);
        ctx.ArcTo(new Point(x + w, y + archR), new System.Windows.Size(w / 2.0, archR), 0, isLargeArc: false,
            SweepDirection.Clockwise, isStroked: true, isSmoothJoin: true);
        ctx.LineTo(new Point(x + w, y + h), true, false);
        return g;
    }
}
