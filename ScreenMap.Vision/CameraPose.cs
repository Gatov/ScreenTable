using System;
using System.Collections.Generic;
using OpenCvSharp;

namespace ScreenMap.Vision;

/// <summary>Works out where the camera stands from how it sees the four corner markers.</summary>
public static class CameraPose
{
    /// <summary>
    /// The point of the screen plane straight below the camera, in reference-view pixels. It is often
    /// outside the screen. Minis lean away from this point in the aligned frame.
    /// </summary>
    /// <param name="reference">Marker centers in the reference view, by marker id.</param>
    /// <param name="filmed">The same markers in the lens-corrected camera frame.</param>
    /// <param name="frameWidth">Camera frame width in pixels.</param>
    /// <param name="opticalCenter">Where the optical axis meets the frame, in pixels.</param>
    public static Point2f PointBelowCamera(IReadOnlyDictionary<int, Point2f> reference,
        IReadOnlyDictionary<int, Point2f> filmed, int frameWidth, Point2d opticalCenter)
    {
        using var h = Homography(reference, filmed);

        // The focal length is unknown. The right one makes the screen's axes perpendicular and equally
        // long. A camera looking straight down fits any value, but then the value does not matter.
        double bestError = double.MaxValue;
        var best = new Point2f();
        for (double focal = 0.4; focal <= 2.0; focal += 0.02)
        {
            Vec3d x = Axis(h, 0, focal * frameWidth, opticalCenter);
            Vec3d y = Axis(h, 1, focal * frameWidth, opticalCenter);
            Vec3d t = Axis(h, 2, focal * frameWidth, opticalCenter);
            double lengthX = Math.Sqrt(Dot(x, x)), lengthY = Math.Sqrt(Dot(y, y));
            double skew = Dot(x, y) / (lengthX * lengthY), stretch = Math.Log(lengthX / lengthY);
            double error = skew * skew + stretch * stretch;
            if (error >= bestError) continue;
            bestError = error;
            best = new Point2f((float)(-Dot(x, t) / Dot(x, x)), (float)(-Dot(y, t) / Dot(y, y)));
        }
        return best;
    }

    /// <summary>
    /// Where a mini stands, given the outline the camera sees. The body hides the far side of the base
    /// but never the near one, so the base is the end of the outline closest to the camera: a disc as
    /// wide as the outline, touching that end. A flat round token stays where it is.
    /// </summary>
    public static Point2f BasePosition(Point[] outline, Point2f outlineCenter, Point2f belowCamera)
    {
        double dx = outlineCenter.X - belowCamera.X, dy = outlineCenter.Y - belowCamera.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        if (distance < 1) return outlineCenter;
        dx /= distance;
        dy /= distance;

        double near = double.MaxValue, far = double.MinValue, left = double.MaxValue, right = double.MinValue;
        foreach (var p in outline)
        {
            double along = (p.X - outlineCenter.X) * dx + (p.Y - outlineCenter.Y) * dy;
            double across = (p.Y - outlineCenter.Y) * dx - (p.X - outlineCenter.X) * dy;
            near = Math.Min(near, along);
            far = Math.Max(far, along);
            left = Math.Min(left, across);
            right = Math.Max(right, across);
        }
        double width = right - left;
        if (far - near <= width) return outlineCenter;
        double shift = near + width / 2;
        double sideways = (left + right) / 2;
        return new Point2f((float)(outlineCenter.X + shift * dx - sideways * dy),
            (float)(outlineCenter.Y + shift * dy + sideways * dx));
    }

    /// <summary>The perspective transform that moves the four markers from one place to another.</summary>
    internal static Mat Homography(IReadOnlyDictionary<int, Point2f> from, IReadOnlyDictionary<int, Point2f> to) =>
        Cv2.GetPerspectiveTransform(new[] { from[0], from[1], from[2], from[3] }, new[] { to[0], to[1], to[2], to[3] });

    private static Vec3d Axis(Mat h, int column, double focal, Point2d center)
    {
        double w = h.At<double>(2, column);
        return new Vec3d((h.At<double>(0, column) - center.X * w) / focal,
            (h.At<double>(1, column) - center.Y * w) / focal, w);
    }

    private static double Dot(Vec3d a, Vec3d b) => a.Item0 * b.Item0 + a.Item1 * b.Item1 + a.Item2 * b.Item2;
}
