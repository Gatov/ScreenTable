using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ScreenMap.Vision;

/// <summary>
/// Renders the black/white chessboard used for lens calibration and reports the exact screen
/// coordinates of every inner corner. The rendered board fills a centered, inset rectangle so
/// its squares stay clear of the four ArUco corner fiducials (also drawn, for orientation).
/// </summary>
public static class CalibrationPatternRenderer
{
    /// <summary>Inner chessboard corners across (columns).</summary>
    public const int CornersWide = 9;
    /// <summary>Inner chessboard corners down (rows).</summary>
    public const int CornersHigh = 6;
    /// <summary>Fraction of each side the board is inset from the client edge.</summary>
    private const float InsetFrac = 0.18f;

    private static void Geometry(SizeF clientSize,
        out float originX, out float originY, out float sqW, out float sqH)
    {
        float w = clientSize.Width, h = clientSize.Height;
        float usableW = w * (1f - 2f * InsetFrac);
        float usableH = h * (1f - 2f * InsetFrac);
        sqW = usableW / (CornersWide + 1);
        sqH = usableH / (CornersHigh + 1);
        originX = w * InsetFrac;
        originY = h * InsetFrac;
    }

    /// <summary>Draws the chessboard plus the four ArUco corner fiducials.</summary>
    public static void DrawCalibrationBoard(Graphics g, SizeF clientSize)
    {
        Geometry(clientSize, out float ox, out float oy, out float sqW, out float sqH);
        var prevInterp = g.InterpolationMode;
        var prevComp = g.CompositingMode;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.CompositingMode = CompositingMode.SourceCopy;

        // White backing so squares have consistent contrast, then black squares on a checker.
        g.FillRectangle(Brushes.White, 0, 0, clientSize.Width, clientSize.Height);
        int cols = CornersWide + 1, rows = CornersHigh + 1;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                if (((r + c) & 1) == 0)
                    g.FillRectangle(Brushes.Black, ox + c * sqW, oy + r * sqH, sqW, sqH);

        g.InterpolationMode = prevInterp;
        g.CompositingMode = prevComp;

        // Orientation fiducials on top (same layout the detector aligns against).
        MarkerRenderer.DrawCornerFiducials(g, clientSize);
    }

    /// <summary>The screen coordinates of every inner chessboard corner, row-major
    /// (top row left-to-right, then next row). Matches <see cref="DrawCalibrationBoard"/>.</summary>
    public static IReadOnlyList<PointF> GetBoardCorners(SizeF clientSize, out Size innerCornersRC)
    {
        Geometry(clientSize, out float ox, out float oy, out float sqW, out float sqH);
        innerCornersRC = new Size(CornersWide, CornersHigh);
        var pts = new List<PointF>(CornersWide * CornersHigh);
        for (int r = 0; r < CornersHigh; r++)
            for (int c = 0; c < CornersWide; c++)
                pts.Add(new PointF(ox + (c + 1) * sqW, oy + (r + 1) * sqH));
        return pts;
    }
}
