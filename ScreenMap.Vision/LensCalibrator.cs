using System;
using System.Collections.Generic;
using System.Drawing;
using OpenCvSharp;
using Point2f = OpenCvSharp.Point2f;
using Size = System.Drawing.Size;

namespace ScreenMap.Vision;

/// <summary>Outcome of a lens calibration fit. Cx/Cy are the principal point as a fraction of
/// frame size (0..1); K1/K2 are radial distortion coefficients.</summary>
public sealed class LensCalibrationResult
{
    public bool Success;
    public double Cx = 0.5, Cy = 0.5;
    public double K1, K2;
    public double RmsReprojPx = double.MaxValue;
    public string Message = "";
    /// <summary>Post-fit 50/50 blend of the corrected camera board over the reference board, for
    /// the user to judge mapping quality. Set by DetectionService; null on failure. Caller disposes.</summary>
    public System.Drawing.Bitmap AlignmentOverlay;
}

/// <summary>
/// Fits a parametric lens model (radial k1,k2 about a solved off-center principal point) from a
/// single dense set of chessboard-corner correspondences between the camera frame and the known
/// screen coordinates. Nested coarse-to-fine search: outer over (cx,cy,k1,k2); inner solves the
/// best-fit homography and measures corner reprojection RMS. No multi-view (screen is one plane).
/// </summary>
public sealed class LensCalibrator
{
    /// <summary>Fit is rejected above this reprojection RMS (screen pixels).</summary>
    public double MaxAcceptableRmsPx { get; set; } = 6.0;

    public LensCalibrationResult Calibrate(IReadOnlyList<Point2f> detectedCorners,
        IReadOnlyList<PointF> knownScreenCorners, Size frameSize)
    {
        if (detectedCorners == null || knownScreenCorners == null ||
            detectedCorners.Count != knownScreenCorners.Count || detectedCorners.Count < 8)
            return new LensCalibrationResult { Success = false, Message = "corner sets missing or mismatched" };

        var detected = new List<Point2f>(detectedCorners);
        var known = new Point2f[knownScreenCorners.Count];
        for (int i = 0; i < known.Length; i++)
            known[i] = new Point2f(knownScreenCorners[i].X, knownScreenCorners[i].Y);

        // Search ranges (see plan). lo/hi per axis: cxFrac, cyFrac, k1, k2.
        double[] lo = { 0.35, 0.35, -0.05, -0.15 };
        double[] hi = { 0.65, 0.65, 0.30, 0.15 };
        double[] best = { 0.5, 0.5, 0.0, 0.0 };
        // Seed with the actual RMS of the initial guess (centered, undistorted) so this baseline
        // competes fairly against the grid samples. Without this, the coarse per-axis grids (which
        // do not necessarily land exactly on 0.5/0.0) could never select the initial guess even
        // when it is the true optimum, since it would never be evaluated against the objective.
        double bestRms = Reproject(detected, known, frameSize, best[0], best[1], best[2], best[3]);

        const int samples = 5, passes = 3;
        for (int pass = 0; pass < passes; pass++)
        {
            double[] step = new double[4];
            for (int a = 0; a < 4; a++) step[a] = (hi[a] - lo[a]) / (samples - 1);

            for (int i0 = 0; i0 < samples; i0++)
            for (int i1 = 0; i1 < samples; i1++)
            for (int i2 = 0; i2 < samples; i2++)
            for (int i3 = 0; i3 < samples; i3++)
            {
                double cxF = lo[0] + i0 * step[0];
                double cyF = lo[1] + i1 * step[1];
                double k1 = lo[2] + i2 * step[2];
                double k2 = lo[3] + i3 * step[3];
                double rms = Reproject(detected, known, frameSize, cxF, cyF, k1, k2);
                if (rms < bestRms)
                {
                    bestRms = rms;
                    best[0] = cxF; best[1] = cyF; best[2] = k1; best[3] = k2;
                }
            }

            // Shrink each range to +/- one step around the current best for the next pass.
            for (int a = 0; a < 4; a++)
            {
                double nlo = best[a] - step[a], nhi = best[a] + step[a];
                lo[a] = nlo; hi[a] = nhi;
            }
        }

        bool ok = bestRms <= MaxAcceptableRmsPx;
        return new LensCalibrationResult
        {
            Success = ok,
            Cx = best[0], Cy = best[1], K1 = best[2], K2 = best[3],
            RmsReprojPx = bestRms,
            Message = ok
                ? $"lens calibrated: cx={best[0]:F3} cy={best[1]:F3} k1={best[2]:F3} k2={best[3]:F3} (rms {bestRms:F2}px)"
                : $"calibration failed: reprojection {bestRms:F1}px too high — reduce glare, refocus, retry"
        };
    }

    // RMS pixel error of the known corners after undistort(candidate) + best-fit homography.
    private static double Reproject(IReadOnlyList<Point2f> detected, Point2f[] known, Size frame,
        double cxFrac, double cyFrac, double k1, double k2)
    {
        using var K = Mat.Eye(3, 3, MatType.CV_64FC1).ToMat();
        K.Set<double>(0, 0, frame.Width);
        K.Set<double>(1, 1, frame.Width);
        K.Set<double>(0, 2, cxFrac * frame.Width);
        K.Set<double>(1, 2, cyFrac * frame.Height);
        using var dist = Mat.Zeros(1, 5, MatType.CV_64FC1).ToMat();
        dist.Set<double>(0, 0, k1);
        dist.Set<double>(0, 1, k2);

        // Undistort detected pixels to normalized ideal points (no new camera matrix => normalized).
        var detArr = new Point2f[detected.Count];
        for (int i = 0; i < detArr.Length; i++) detArr[i] = detected[i];
        using var idealMat = new Mat();
        Cv2.UndistortPoints(InputArray.Create(detArr), idealMat, K, dist);
        idealMat.GetArray(out Point2f[] ideal);

        using var H = Cv2.FindHomography(InputArray.Create(ideal), InputArray.Create(known));
        if (H.Empty()) return double.MaxValue;

        Point2f[] mapped = Cv2.PerspectiveTransform(ideal, H);
        double sum = 0;
        for (int i = 0; i < mapped.Length; i++)
        {
            double dx = mapped[i].X - known[i].X, dy = mapped[i].Y - known[i].Y;
            sum += dx * dx + dy * dy;
        }
        return Math.Sqrt(sum / mapped.Length);
    }
}
