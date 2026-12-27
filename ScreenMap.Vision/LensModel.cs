using System;
using OpenCvSharp;

namespace ScreenMap.Vision;

/// <summary>How the camera's lens bends straight lines, found by <see cref="LensCalibrator"/>.</summary>
/// <param name="K1">Radial distortion (OpenCV k1).</param>
/// <param name="K2">Second radial distortion coefficient (OpenCV k2).</param>
/// <param name="CenterXFrac">Principal point as a fraction (0..1) of the frame width.</param>
/// <param name="CenterYFrac">Principal point as a fraction (0..1) of the frame height.</param>
public sealed record LensModel(double K1 = 0, double K2 = 0, double CenterXFrac = 0.5, double CenterYFrac = 0.5)
{
    /// <summary>A lens that bends nothing.</summary>
    public static readonly LensModel None = new();

    /// <summary>The frame without lens distortion: the frame itself when there is nothing to correct,
    /// otherwise <paramref name="scratch"/>, which receives the corrected copy.</summary>
    public Mat Straighten(Mat frame, Mat scratch)
    {
        if (Math.Abs(K1) <= 0.001 && Math.Abs(K2) <= 0.001) return frame;
        var (camera, distortion) = GetMatrices(frame.Width, frame.Height);
        using (camera)
        using (distortion)
            Cv2.Undistort(frame, scratch, camera, distortion);
        return scratch;
    }

    internal Point2d GetCenter(Size frame) => new(CenterXFrac * frame.Width, CenterYFrac * frame.Height);

    /// <summary>OpenCV's camera matrix, with the frame width as focal length, and distortion coefficients.
    /// The caller disposes them.</summary>
    internal (Mat camera, Mat distortion) GetMatrices(int width, int height)
    {
        var camera = Mat.Eye(3, 3, MatType.CV_64FC1).ToMat();
        camera.Set<double>(0, 0, width);
        camera.Set<double>(1, 1, width);
        camera.Set<double>(0, 2, CenterXFrac * width);
        camera.Set<double>(1, 2, CenterYFrac * height);
        var distortion = Mat.Zeros(1, 5, MatType.CV_64FC1).ToMat();
        distortion.Set<double>(0, 0, K1);
        distortion.Set<double>(0, 1, K2);
        return (camera, distortion);
    }
}
