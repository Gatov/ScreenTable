using System;
using System.Collections.Generic;
using OpenCvSharp;

namespace ScreenMap.Vision;

/// <summary>
/// The light that lamps and windows add to the camera's picture of the table, measured on a black
/// screen, where nearly everything the camera sees is a reflection. It is stored in player-view space
/// and belongs to one camera position: from another place the reflections are elsewhere. Kept in
/// <see cref="CameraSettings"/>, so the public properties are what is saved.
/// </summary>
public sealed class GlareMap
{
    // Reflections are soft, so a quarter of the resolution keeps the settings file small.
    private const int Shrink = 4;
    // Light the camera adds everywhere on its own.
    private const int NoiseLevel = 10;
    // Weaker light than this is sheen. Expecting it would only hide minis that barely stand out.
    internal const int WeakestReflection = 25;
    // Largest marker movement, as a fraction of the frame width, that keeps the map valid.
    private const double MaxCameraShiftFrac = 0.01;

    /// <summary>Added light per channel (BGR), as a PNG.</summary>
    public byte[] Light { get; set; }

    /// <summary>Marker centers 0..3 (x, y, x, y, ...) as fractions of the camera frame's size.</summary>
    public float[] Markers { get; set; }

    /// <summary>Part of the screen (0..1) that reflects noticeably.</summary>
    public double Coverage { get; set; }

    /// <summary>Builds the map from a filmed black screen that is already aligned to the player view.
    /// </summary>
    internal static GlareMap Measure(Mat alignedBlack, IReadOnlyDictionary<int, Point2f> markers, Size frame)
    {
        using var light = new Mat();
        Cv2.MedianBlur(alignedBlack, light, 5);
        // The black screen itself looks gray to the camera. That is not a reflection.
        var black = MedianColor(light, NoiseLevel);
        Cv2.Subtract(light, black, light);

        using var gray = light.CvtColor(ColorConversionCodes.BGR2GRAY);
        using var noticeable = new Mat();
        Cv2.Threshold(gray, noticeable, WeakestReflection, 255, ThresholdTypes.Binary);
        using var speck = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(9, 9));
        Cv2.MorphologyEx(noticeable, noticeable, MorphTypes.Open, speck); // dust and scratches
        double coverage = (double)Cv2.CountNonZero(noticeable) / (gray.Rows * gray.Cols);

        // Reach a little further than measured, for small movements and alignment errors.
        // The wider area takes in the soft edge of a reflection, but nothing further away.
        using var reach = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(9, 9));
        Cv2.Dilate(light, light, reach);
        using var area = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(25, 25));
        Cv2.Dilate(noticeable, noticeable, area);
        using var elsewhere = new Mat();
        Cv2.BitwiseNot(noticeable, elsewhere);
        light.SetTo(Scalar.Black, elsewhere);
        using var small = new Mat();
        Cv2.Resize(light, small, new Size(light.Cols / Shrink, light.Rows / Shrink), 0, 0, InterpolationFlags.Area);
        Cv2.ImEncode(".png", small, out var png);

        var at = new float[2 * ArucoMarkers.MarkerCount];
        for (int id = 0; id < ArucoMarkers.MarkerCount; id++)
        {
            at[2 * id] = markers[id].X / frame.Width;
            at[2 * id + 1] = markers[id].Y / frame.Height;
        }
        return new GlareMap { Light = png, Markers = at, Coverage = coverage };
    }

    /// <summary>Whether the camera still stands where it stood during the measurement.</summary>
    internal bool IsValidFor(IReadOnlyDictionary<int, Point2f> markers, Size frame)
    {
        if (Light == null || Markers is not { Length: 2 * ArucoMarkers.MarkerCount }) return false;
        for (int id = 0; id < ArucoMarkers.MarkerCount; id++)
        {
            var then = new Point2f(Markers[2 * id] * frame.Width, Markers[2 * id + 1] * frame.Height);
            if (then.DistanceTo(markers[id]) > MaxCameraShiftFrac * frame.Width) return false;
        }
        return true;
    }

    /// <summary>The added light at the given player-view size. The caller disposes it.</summary>
    internal Mat Render(Size view)
    {
        using var small = Cv2.ImDecode(Light, ImreadModes.Color);
        var light = new Mat();
        Cv2.Resize(small, light, view, 0, 0, InterpolationFlags.Linear);
        return light;
    }

    private static Scalar MedianColor(Mat bgr, int plus)
    {
        var median = new double[3];
        var channels = Cv2.Split(bgr);
        for (int c = 0; c < 3; c++)
        {
            using var row = channels[c].Reshape(1, 1);
            using var sorted = new Mat();
            Cv2.Sort(row, sorted, SortFlags.EveryRow | SortFlags.Ascending);
            median[c] = sorted.At<byte>(0, sorted.Cols / 2);
            channels[c].Dispose();
        }
        return new Scalar(median[0] + plus, median[1] + plus, median[2] + plus);
    }
}
