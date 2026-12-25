using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using ScreenMap.Logic;

namespace ScreenMap.Controls;

/// <summary>A square that shows the map around one point enlarged, with that map pixel outlined.</summary>
public static class MagnifierLens
{
    /// <summary>How many map pixels fit across the lens; odd, so that one is in the middle.</summary>
    public const int PixelsAcross = 31;

    /// <summary>Puts the lens beside the point, on whichever side has room inside the visible area.</summary>
    public static Rectangle Place(Point target, int size, int gap, Rectangle visible)
    {
        return new Rectangle(
            PlaceAlong(target.X, size, gap, visible.Left, visible.Right),
            PlaceAlong(target.Y, size, gap, visible.Top, visible.Bottom),
            size, size);
    }

    private static int PlaceAlong(int target, int size, int gap, int min, int max)
    {
        int position = target + gap;
        if (position + size > max) position = target - gap - size;
        return Math.Max(min, Math.Min(position, max - size)); // the point itself may be out of view
    }

    /// <summary>Draws the lens. Its side has to be a multiple of PixelsAcross.</summary>
    public static void Draw(Graphics g, GmMap map, Point target, Rectangle bounds)
    {
        int scale = bounds.Width / PixelsAcross;
        int half = PixelsAcross / 2;
        var state = g.Save();
        g.CompositingMode = CompositingMode.SourceOver;
        g.SmoothingMode = SmoothingMode.None;
        g.InterpolationMode = InterpolationMode.NearestNeighbor; // sharp pixels
        g.PixelOffsetMode = PixelOffsetMode.Half; // otherwise the picture is half a map pixel off

        g.FillRectangle(Brushes.DimGray, bounds); // seen beyond the edge of the map
        map.DrawImagePart(g, new Rectangle(target.X - half, target.Y - half, PixelsAcross, PixelsAcross),
            bounds.Location, scale);

        // Cross-hair one map pixel wide, open in the middle to leave the target visible.
        var center = new Rectangle(bounds.X + half * scale, bounds.Y + half * scale, scale, scale);
        int arm = (half - 1) * scale;
        using (var cross = new SolidBrush(Color.FromArgb(110, Color.Orange)))
        {
            g.FillRectangle(cross, bounds.X, center.Y, arm, scale);
            g.FillRectangle(cross, bounds.Right - arm, center.Y, arm, scale);
            g.FillRectangle(cross, center.X, bounds.Y, scale, arm);
            g.FillRectangle(cross, center.X, bounds.Bottom - arm, scale, arm);
        }

        g.PixelOffsetMode = PixelOffsetMode.None; // one pixel wide lines stay on whole pixels
        DrawFrame(g, Pens.Black, Rectangle.Inflate(center, 1, 1));
        DrawFrame(g, Pens.White, Rectangle.Inflate(center, 2, 2));
        DrawFrame(g, Pens.Black, bounds);
        DrawFrame(g, Pens.Orange, Rectangle.Inflate(bounds, -1, -1));
        g.Restore(state);
    }

    private static void DrawFrame(Graphics g, Pen pen, Rectangle r) =>
        g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
}
