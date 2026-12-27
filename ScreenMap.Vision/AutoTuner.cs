using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using OpenCvSharp;

namespace ScreenMap.Vision;

/// <summary>Outcome of an auto-adjust sweep: the sensitivity (and size) the detector should use
/// to isolate the single minimal token the user placed, plus a human-readable summary.</summary>
public sealed class AutoTuneResult
{
    public bool Success;
    public int DiffThreshold;
    /// <summary>Min object size in grid cells (0 when the grid scale is unknown).</summary>
    public double MinObjectCells;
    /// <summary>Min object size in pixels — set only on the no-grid fallback.</summary>
    public int MinBlobAreaPx;
    /// <summary>Number of blobs at the chosen threshold.</summary>
    public int BlobCount;
    /// <summary>Diameter (in cells) of the token the pick was based on.</summary>
    public double TokenDiameterCells;
    public double LensDistortionK1;
    public string Message = "";

    internal static AutoTuneResult Failed(string message) => new() { Message = message };
}

/// <summary>
/// Finds the detector parameters that isolate a single, minimal-size token. The user places one
/// 2.5 cm (one-cell) token on the screen; <see cref="Tune"/> sweeps the sensitivity threshold over
/// the captured frame and <see cref="SelectThreshold"/> picks the value that yields exactly that
/// one token-sized blob. Grid-aware: with a known pixels-per-cell the token is expected at one
/// cell radius; without a grid it falls back to a pixel-area heuristic.
/// </summary>
public sealed class AutoTuner
{
    public const int MinThreshold = 20;
    public const int MaxThreshold = 150;
    public const int ThresholdStep = 5;

    // A token spans at least this many cells; smaller blobs are noise.
    private const double MinTokenCells = 0.3;
    // A blob across more cells than this is no token, and neither is anything else in that picture.
    private const double MaxTokenCells = 4.5;

    private const string NoInput = "no camera frame or reference view";
    private const string NoMarkers = "markers not found — aim the camera so all four corners are visible";

    /// <summary>Distortion sweep: tries each lens k1 over a single frame and returns the one that
    /// minimizes the total raw-blob confidence energy (a straightened map produces the fewest
    /// spurious diffs). Does NOT pick a sensitivity — that is <see cref="TuneSensitivity"/>. Uses
    /// its own detector instance so it never races the live detector. Hard-aborts when the markers
    /// can't be found at any threshold/k1.</summary>
    public AutoTuneResult TuneDistortion(Mat cameraFrame, Bitmap referenceView, float pixelsPerCell)
    {
        if (cameraFrame == null || cameraFrame.Empty() || referenceView == null)
            return AutoTuneResult.Failed(NoInput);

        double bestK1 = 0;
        double minTotalConfidence = double.MaxValue;
        using var detector = new FigurineDetector { MinBlobAreaPx = 200 };
        using var scratch = new Mat();
        for (double k1 = 0.0; k1 <= 0.201; k1 += 0.025)
        {
            var sweep = RunThresholdSweep(detector, new LensModel(k1).Straighten(cameraFrame, scratch),
                referenceView, pixelsPerCell, out double totalConfidence);
            if (sweep.Count > 0 && totalConfidence < minTotalConfidence)
            {
                minTotalConfidence = totalConfidence;
                bestK1 = k1;
            }
        }
        if (minTotalConfidence == double.MaxValue) return AutoTuneResult.Failed(NoMarkers);

        return new AutoTuneResult
        {
            Success = true,
            LensDistortionK1 = bestK1,
            Message = $"lens distortion k1 = {bestK1:F3}"
        };
    }

    /// <summary>Sensitivity sweep: undistorts the frame ONCE with the supplied lens model, sweeps the diff
    /// threshold, and picks the sensitivity + min size that isolate the single placed token via
    /// <see cref="SelectThreshold"/>. Hard-aborts when the markers can't be found at any threshold.</summary>
    public AutoTuneResult TuneSensitivity(Mat cameraFrame, Bitmap referenceView, float pixelsPerCell,
        LensModel lens, GlareMap glare = null, SizeF screenSize = default)
    {
        if (cameraFrame == null || cameraFrame.Empty() || referenceView == null)
            return AutoTuneResult.Failed(NoInput);

        using var detector = new FigurineDetector { MinBlobAreaPx = 200, Glare = glare, ScreenSize = screenSize };
        using var scratch = new Mat();
        var sweep = RunThresholdSweep(detector, lens.Straighten(cameraFrame, scratch), referenceView,
            pixelsPerCell, out _);
        if (sweep.Count == 0) return AutoTuneResult.Failed(NoMarkers);

        var result = SelectThreshold(sweep, pixelsPerCell);
        result.LensDistortionK1 = lens.K1;
        return result;
    }

    /// <summary>Sensitivity sweep for a centered lens with only a k1 term.</summary>
    public AutoTuneResult TuneSensitivity(Mat cameraFrame, Bitmap referenceView, float pixelsPerCell, double k1)
        => TuneSensitivity(cameraFrame, referenceView, pixelsPerCell, new LensModel(k1));

    /// <summary>Convenience: run the distortion sweep, then the sensitivity sweep with the chosen
    /// k1, returning a single result carrying both. Kept for callers/tests that want the combined
    /// behavior; the UI does not use the tuner.</summary>
    public AutoTuneResult Tune(Mat cameraFrame, Bitmap referenceView, float pixelsPerCell)
    {
        var distortion = TuneDistortion(cameraFrame, referenceView, pixelsPerCell);
        return distortion.Success
            ? TuneSensitivity(cameraFrame, referenceView, pixelsPerCell, distortion.LensDistortionK1)
            : distortion;
    }

    /// <summary>Runs the detector across the threshold range on one (already-undistorted) frame.
    /// Returns the blob radii for each threshold at which the markers were found, and the summed raw
    /// confidence energy. Token-implausible frames contribute an empty radii list.</summary>
    private static List<(int threshold, double[] radiiPx)> RunThresholdSweep(
        FigurineDetector detector, Mat frame, Bitmap referenceView, float pixelsPerCell,
        out double totalConfidence)
    {
        var sweep = new List<(int threshold, double[] radiiPx)>();
        totalConfidence = 0;
        for (int t = MinThreshold; t <= MaxThreshold; t += ThresholdStep)
        {
            detector.DiffThreshold = t;
            if (detector.Detect(frame, referenceView, out var dets) != DetectStatus.Ok) continue;

            bool plausible = pixelsPerCell <= 0
                || Array.TrueForAll(dets, d => 2.0 * d.Radius / pixelsPerCell <= MaxTokenCells);
            sweep.Add((t, plausible ? Array.ConvertAll(dets, d => (double)d.Radius) : Array.Empty<double>()));
            totalConfidence += detector.LastTotalConfidence;
        }
        return sweep;
    }

    /// <summary>Pure pick step: from the blob radii each threshold produced, choose the sensitivity
    /// that isolates the single token. Best-effort — always returns a recommendation unless there is
    /// no data / no blobs at all.</summary>
    public static AutoTuneResult SelectThreshold(
        IReadOnlyList<(int threshold, double[] radiiPx)> sweep, float pixelsPerCell)
    {
        if (sweep == null || sweep.Count == 0)
            return AutoTuneResult.Failed("no sweep data");

        return pixelsPerCell > 0 ? SelectGrid(sweep, pixelsPerCell) : SelectArea(sweep);
    }

    private static AutoTuneResult SelectGrid(
        IReadOnlyList<(int threshold, double[] radiiPx)> sweep, float ppc)
    {
        // Object size is measured as DIAMETER in cells.
        double Cells(double radius) => 2.0 * radius / ppc;
        // Only thresholds that contain a token count: that keeps sub-cell noise specks on an empty table
        // from being mistaken for one. The best token is the one closest to one cell.
        int best = PickBest(sweep, radii => radii.Any(r => Cells(r) >= MinTokenCells),
            radii => radii.Min(r => Math.Abs(Cells(r) - 1.0)));
        if (best < 0) return AutoTuneResult.Failed("no one-cell token found — place a single token on the map");

        var (threshold, found) = sweep[best];
        double diameter = Math.Floor(found.Select(Cells).Where(c => c >= MinTokenCells).Min() * 100) / 100.0;
        double minCells = Math.Max(MinTokenCells, diameter * 0.6);
        return new AutoTuneResult
        {
            Success = true,
            DiffThreshold = threshold,
            MinObjectCells = minCells,
            TokenDiameterCells = diameter,
            BlobCount = found.Length,
            Message = $"sensitivity {threshold}, min size {minCells:F2} cells"
                + (found.Length == 1 ? "" : $" — {found.Length} blobs (place exactly one token)")
        };
    }

    private static AutoTuneResult SelectArea(IReadOnlyList<(int threshold, double[] radiiPx)> sweep)
    {
        int best = PickBest(sweep, radii => radii.Length > 0, _ => 0);
        if (best < 0) return AutoTuneResult.Failed("no blobs at any sensitivity — nothing to tune");

        var (threshold, found) = sweep[best];
        double radius = found.Max();
        int minArea = Math.Clamp((int)Math.Round(Math.PI * radius * radius * 0.5), 200, 5000);
        return new AutoTuneResult
        {
            Success = true,
            DiffThreshold = threshold,
            MinBlobAreaPx = minArea,
            BlobCount = found.Length,
            Message = $"sensitivity {threshold}, min size {minArea}px"
                + (found.Length == 1 ? " (no grid)" : $" — {found.Length} blobs (no grid)")
        };
    }

    /// <summary>Among the usable thresholds, the middle of the longest run that shows exactly one blob.
    /// Without any, the one with the fewest blobs, and of those the one with the smallest error.
    /// -1 if none is usable.</summary>
    private static int PickBest(IReadOnlyList<(int threshold, double[] radiiPx)> sweep,
        Func<double[], bool> isUsable, Func<double[], double> error)
    {
        var (start, len) = LongestRun(sweep.Count, i => sweep[i].radiiPx.Length == 1 && isUsable(sweep[i].radiiPx));
        if (len > 0) return start + len / 2;
        return Enumerable.Range(0, sweep.Count)
            .Where(i => isUsable(sweep[i].radiiPx))
            .OrderBy(i => sweep[i].radiiPx.Length)
            .ThenBy(i => error(sweep[i].radiiPx))
            .DefaultIfEmpty(-1).First();
    }

    /// <summary>Longest run of consecutive indices satisfying <paramref name="pred"/>.</summary>
    private static (int start, int len) LongestRun(int n, Func<int, bool> pred)
    {
        int bestStart = 0, bestLen = 0, curStart = 0, curLen = 0;
        for (int i = 0; i < n; i++)
        {
            if (pred(i))
            {
                if (curLen == 0) curStart = i;
                curLen++;
                if (curLen > bestLen) { bestLen = curLen; bestStart = curStart; }
            }
            else curLen = 0;
        }
        return (bestStart, bestLen);
    }
}
