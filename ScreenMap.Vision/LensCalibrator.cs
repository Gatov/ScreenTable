using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using OpenCvSharp;
using OpenCvSharp.Aruco;
using Point2f = OpenCvSharp.Point2f;
using Size = System.Drawing.Size;

namespace ScreenMap.Vision;

/// <summary>Outcome of a lens calibration fit.</summary>
public sealed class LensCalibrationResult
{
    public bool Success;
    public LensModel Lens = LensModel.None;
    public double RmsReprojPx = double.MaxValue;
    public string Message = "";
    /// <summary>Post-fit 50/50 blend of the corrected camera board over the reference board, for
    /// the user to judge mapping quality. Set by DetectionService; null on failure. Caller disposes.</summary>
    public Bitmap AlignmentOverlay;

    internal static LensCalibrationResult Failed(string message) => new() { Message = message };
}

/// <summary>
/// Fits a parametric lens model (radial k1,k2 about a solved off-center principal point) from a
/// single dense set of chessboard-corner correspondences between the camera frame and the known
/// screen coordinates. A coarse grid search over (cx,cy,k1,k2) finds the right area and a simplex
/// search refines it; for every candidate, an inner step solves the best-fit homography and measures corner
/// reprojection RMS. No multi-view (screen is one plane).
/// </summary>
public sealed class LensCalibrator
{
    /// <summary>Range searched for k1. Barrel lenses (typical wide-angle webcams) are negative.
    /// A fit that ends on either limit is rejected: the real value lies outside.</summary>
    public const double MinK1 = -0.6, MaxK1 = 0.6;

    // Range searched for k2. The board covers only the middle of the screen, where k1 and k2 look nearly
    // alike, so without points further out a large k2 would be a guess.
    private const double MaxK2BoardOnly = 0.15, MaxK2 = 3;

    // Markers (of the four) that must be readable to fit the lens to them too.
    private const int MinMarkers = 3;

    /// <summary>Fit is rejected above this reprojection RMS (screen pixels). A clean fit is well
    /// under 1 px, and the detector only tolerates errors of about 4 px.</summary>
    public double MaxAcceptableRmsPx { get; set; } = 2.0;

    /// <summary>
    /// Tikhonov weight applied to (k1^2 + k2^2) when the search selects among candidate fits. The
    /// single-plane objective is otherwise ill-posed: a fraction-of-a-pixel board-rasterization or
    /// detector bias can be "explained away" by a small, spurious amount of distortion for a tiny
    /// (sub-1%) RMS improvement over the true zero-distortion optimum. This penalty makes the search
    /// require real evidence (many pixels of RMS improvement) before it will report nonzero k1/k2,
    /// while barely nudging a genuinely-distorted fit, where the RMS gain from correct k1/k2 is large.
    /// Chosen on simulated lenses: 2.0 visibly under-corrects strong lenses, 0 lets noise in.
    /// Does not affect the reported <see cref="LensCalibrationResult.RmsReprojPx"/>, which is always
    /// the pure (unpenalized) reprojection RMS of the winning candidate.
    /// </summary>
    public double RegularizationLambda { get; set; } = 0.5;

    public LensCalibrationResult Calibrate(IReadOnlyList<Point2f> detectedCorners,
        IReadOnlyList<PointF> knownScreenCorners, Size frameSize)
        => Calibrate(detectedCorners, knownScreenCorners, frameSize, MaxK2BoardOnly);

    private LensCalibrationResult Calibrate(IReadOnlyList<Point2f> detectedCorners,
        IReadOnlyList<PointF> knownScreenCorners, Size frameSize, double maxK2)
    {
        if (detectedCorners == null || knownScreenCorners == null ||
            detectedCorners.Count != knownScreenCorners.Count || detectedCorners.Count < 8)
            return LensCalibrationResult.Failed("corner sets missing or mismatched");

        var detected = detectedCorners.ToArray();
        var known = knownScreenCorners.Select(p => new Point2f(p.X, p.Y)).ToArray();

        // A candidate lens is an array: cxFrac, cyFrac, k1, k2.
        double Rms(double[] v) => Reproject(detected, known, frameSize, ToLens(v));
        // k2 acts through a higher power of the distance, so the same effect takes a larger number.
        double k2Weight = MaxK2BoardOnly / maxK2;
        // The search selects on the Tikhonov-penalized objective (rms + lambda*(k1^2+k2^2)) so that
        // spurious sub-pixel-scale distortion is only reported when it buys a real RMS improvement.
        double Objective(double[] v) => IsUsable(v[2], v[3], frameSize)
            ? Rms(v) + RegularizationLambda * (v[2] * v[2] + v[3] * v[3] * k2Weight * k2Weight)
            : double.MaxValue;

        double[] lo = { 0.35, 0.35, MinK1, -maxK2 };
        double[] hi = { 0.65, 0.65, MaxK1, maxK2 };
        // The initial guess (centered, undistorted) competes with the grid samples, which do not
        // necessarily land exactly on it.
        double[] best = { 0.5, 0.5, 0.0, 0.0 };
        double bestObjective = Objective(best);

        const int samples = 5, passes = 3;
        double[] origLo = (double[])lo.Clone();
        double[] origHi = (double[])hi.Clone();
        for (int pass = 0; pass < passes; pass++)
        {
            double[] step = new double[4];
            for (int a = 0; a < 4; a++) step[a] = (hi[a] - lo[a]) / (samples - 1);

            for (int i0 = 0; i0 < samples; i0++)
            for (int i1 = 0; i1 < samples; i1++)
            for (int i2 = 0; i2 < samples; i2++)
            for (int i3 = 0; i3 < samples; i3++)
            {
                double[] candidate =
                {
                    lo[0] + i0 * step[0], lo[1] + i1 * step[1], lo[2] + i2 * step[2], lo[3] + i3 * step[3]
                };
                double objective = Objective(candidate);
                if (objective < bestObjective)
                {
                    bestObjective = objective;
                    best = candidate;
                }
            }

            // Shrink each range to +/- one step around the current best for the next pass.
            for (int a = 0; a < 4; a++)
            {
                double nlo = best[a] - step[a], nhi = best[a] + step[a];
                lo[a] = Math.Max(origLo[a], nlo);
                hi[a] = Math.Min(origHi[a], nhi);
            }
        }

        // The four parameters partly compensate each other, so the best fits form a narrow diagonal
        // valley that an axis-aligned grid cannot follow.
        best = Refine(best, origLo, origHi, Objective);
        double bestRms = Rms(best);

        const double edge = 0.005;
        if (best[2] <= MinK1 + edge || best[2] >= MaxK1 - edge)
            return new LensCalibrationResult
            {
                Success = false,
                RmsReprojPx = bestRms,
                Message = $"calibration failed: lens distortion is outside the supported range (k1 {MinK1} to {MaxK1})"
            };

        bool ok = bestRms <= MaxAcceptableRmsPx;
        return new LensCalibrationResult
        {
            Success = ok,
            Lens = ToLens(best),
            RmsReprojPx = bestRms,
            Message = ok
                ? $"lens calibrated: cx={best[0]:F3} cy={best[1]:F3} k1={best[2]:F3} k2={best[3]:F3} (rms {bestRms:F2}px)"
                : $"calibration failed: reprojection {bestRms:F1}px too high — reduce glare, refocus, retry"
        };
    }

    private static LensModel ToLens(double[] v) => new(K1: v[2], K2: v[3], CenterXFrac: v[0], CenterYFrac: v[1]);

    // A real lens never folds the picture: a point further out also appears further out, up to the corners
    // of the frame.
    private static bool IsUsable(double k1, double k2, Size frame)
    {
        double aspect = (double)frame.Height / frame.Width;
        double corner2 = 0.25 * (1 + aspect * aspect);
        for (double r2 = corner2 / 10; r2 <= corner2 * 1.001; r2 += corner2 / 10)
            if (1 + 3 * k1 * r2 + 5 * k2 * r2 * r2 < 0.1) return false;
        return true;
    }

    /// <summary>Nelder-Mead simplex search from <paramref name="start"/>, kept inside the limits.</summary>
    private static double[] Refine(double[] start, double[] lo, double[] hi, Func<double[], double> objective)
    {
        const int iterations = 300;
        const double tolerance = 1e-7;
        int n = start.Length;
        double[] Clamp(double[] v)
        {
            for (int a = 0; a < n; a++) v[a] = Math.Clamp(v[a], lo[a], hi[a]);
            return v;
        }

        var simplex = new (double[] X, double Y)[n + 1];
        simplex[0] = (start, objective(start));
        for (int i = 0; i < n; i++)
        {
            var x = (double[])start.Clone();
            double step = (hi[i] - lo[i]) / 10;
            x[i] += x[i] + step <= hi[i] ? step : -step;
            simplex[i + 1] = (x, objective(x));
        }

        for (int iter = 0; iter < iterations; iter++)
        {
            Array.Sort(simplex, (a, b) => a.Y.CompareTo(b.Y));
            var worst = simplex[n];
            if (worst.Y - simplex[0].Y < tolerance) break;

            var center = new double[n];
            for (int i = 0; i < n; i++)
                for (int a = 0; a < n; a++) center[a] += simplex[i].X[a] / n;
            // t = -1 mirrors the worst point through the center, -2 goes further, +-0.5 pulls it in.
            (double[] X, double Y) Try(double t)
            {
                var x = new double[n];
                for (int a = 0; a < n; a++) x[a] = center[a] + t * (worst.X[a] - center[a]);
                Clamp(x);
                return (x, objective(x));
            }

            var reflected = Try(-1);
            if (reflected.Y < simplex[0].Y)
            {
                var expanded = Try(-2);
                simplex[n] = expanded.Y < reflected.Y ? expanded : reflected;
            }
            else if (reflected.Y < simplex[n - 1].Y)
                simplex[n] = reflected;
            else
            {
                var contracted = Try(reflected.Y < worst.Y ? -0.5 : 0.5);
                if (contracted.Y < Math.Min(reflected.Y, worst.Y))
                    simplex[n] = contracted;
                else
                    for (int i = 1; i <= n; i++) // shrink everything toward the best point
                    {
                        var x = new double[n];
                        for (int a = 0; a < n; a++) x[a] = (simplex[i].X[a] + simplex[0].X[a]) / 2;
                        simplex[i] = (x, objective(x));
                    }
            }
        }
        Array.Sort(simplex, (a, b) => a.Y.CompareTo(b.Y));
        return simplex[0].X;
    }

    // RMS pixel error of the known corners after undistort(candidate) + best-fit homography.
    private static double Reproject(Point2f[] detected, Point2f[] known, Size frame, LensModel lens)
    {
        // Undistort detected pixels to normalized ideal points (no new camera matrix => normalized).
        var (camera, distortion) = lens.GetMatrices(frame.Width, frame.Height);
        using var K = camera;
        using var dist = distortion;
        using var idealMat = new Mat();
        Cv2.UndistortPoints(InputArray.Create(detected), idealMat, K, dist);
        if (!idealMat.GetArray(out Point2f[] ideal))
            throw new InvalidOperationException("UndistortPoints result Mat layout mismatch");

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

    /// <summary>Detects the chessboard in <paramref name="frame"/>, aligns its corner order to
    /// <paramref name="knownScreenCorners"/> (row-major, top-left first), and fits the lens model.
    /// <paramref name="markerCorners"/> are the screen coordinates of the corners of each fiducial marker.
    /// Detection aligns the picture by these markers, so the fit has to be right there too, not only on
    /// the board in the middle.</summary>
    public LensCalibrationResult Calibrate(Mat frame, IReadOnlyList<PointF> knownScreenCorners,
        Size innerCornersRC, IReadOnlyDictionary<int, PointF[]> markerCorners = null)
    {
        if (frame == null || frame.Empty())
            return LensCalibrationResult.Failed("no camera frame");

        using var gray = frame.Channels() == 1 ? frame.Clone() : frame.CvtColor(ColorConversionCodes.BGR2GRAY);
        var pattern = new OpenCvSharp.Size(innerCornersRC.Width, innerCornersRC.Height);

        Point2f[] found;
        bool ok;
        try
        {
            ok = Cv2.FindChessboardCornersSB(gray, pattern, out found);
        }
        catch (OpenCvSharpException)
        {
            ok = false; found = Array.Empty<Point2f>();
        }
        if (!ok || found.Length != pattern.Width * pattern.Height)
        {
            ok = Cv2.FindChessboardCorners(gray, pattern, out found,
                ChessboardFlags.AdaptiveThresh | ChessboardFlags.NormalizeImage);
            if (ok)
                found = Cv2.CornerSubPix(gray, found, new OpenCvSharp.Size(11, 11),
                    new OpenCvSharp.Size(-1, -1),
                    new TermCriteria(CriteriaTypes.Eps | CriteriaTypes.MaxIter, 30, 0.01));
        }
        if (!ok || found.Length != pattern.Width * pattern.Height)
            return LensCalibrationResult.Failed(
                "chessboard not found — clear the table, reduce glare, keep the whole board in view");

        var frameSize = new Size(frame.Width, frame.Height);
        var detected = new List<Point2f>(OrientToTopLeft(found));
        var known = new List<PointF>(knownScreenCorners);
        int markers = markerCorners == null ? 0 : AddMarkers(gray, markerCorners, detected, known);
        return markers >= MinMarkers
            ? Calibrate(detected, known, frameSize, MaxK2)
            : Calibrate(detected.GetRange(0, found.Length), knownScreenCorners, frameSize);
    }

    /// <summary>Adds the corners of all readable markers to both lists and returns the number of markers.</summary>
    private static int AddMarkers(Mat gray, IReadOnlyDictionary<int, PointF[]> markerCorners,
        List<Point2f> detected, List<PointF> known)
    {
        using var dictionary = CvAruco.GetPredefinedDictionary(ArucoMarkers.DictName);
        CvAruco.DetectMarkers(gray, dictionary, out var corners, out var ids, ArucoMarkers.CreateDetectorParameters(), out _);
        var seen = new HashSet<int>();
        for (int i = 0; i < ids.Length; i++)
        {
            if (!markerCorners.TryGetValue(ids[i], out var onScreen) || !seen.Add(ids[i])) continue;
            detected.AddRange(corners[i]);
            known.AddRange(onScreen);
        }
        return seen.Count;
    }

    // FindChessboardCorners yields the grid with a 180-degree ambiguity (reversed or not, never
    // transposed). Normalize so index 0 is the corner nearest the frame's top-left.
    private static Point2f[] OrientToTopLeft(Point2f[] found)
    {
        Point2f first = found[0], last = found[^1];
        // Compare the squared distances from (0,0).
        return first.X * first.X + first.Y * first.Y <= last.X * last.X + last.Y * last.Y
            ? found : found.Reverse().ToArray();
    }
}
