using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using OpenCvSharp;
using OpenCvSharp.Aruco;
using OpenCvSharp.Extensions;
using Point2f = OpenCvSharp.Point2f;

namespace ScreenMap.Vision;

public enum DetectStatus
{
    Ok,
    NoMarkers,
    Empty
}

public sealed class FigurineDetector : IDisposable
{
    private readonly Dictionary _arucoDict = CvAruco.GetPredefinedDictionary(ArucoMarkers.DictName);
    private readonly DetectorParameters _params = ArucoMarkers.CreateDetectorParameters();

    // Reusable scratch buffers — avoid per-cycle allocations.
    private Mat _warped;
    private Mat _addedLight;
    private Mat _mapDetail;
    private Mat _filmedDetail;
    private Mat _measuredLight; // null without a glare map for this camera position
    private Mat _playerMat;
    private Mat _diff;
    private Mat _blur;
    private Mat _thresh;
    private Mat _morphed;
    private Mat _undistorted; // lens-corrected copy of the camera frame, reused each cycle.

    // Where the four markers were when all of them were last visible, and in what frame size.
    private Dictionary<int, Point2f> _lastMarkers;
    private OpenCvSharp.Size _lastMarkersFrame;

    // Largest marker movement, as a fraction of the frame width, that still counts as a still camera.
    private const double StillCameraFrac = 0.003;
    // An object also takes in the pixels right around it that exceed this part of DiffThreshold.
    private const double OutlineThresholdFrac = 0.6;
    // Pixels kept clear around a fiducial, for its halo and small alignment errors.
    private const int FiducialMarginPx = 4;
    // Part of a mini's size that must be visible at first when it stands in measured light or leans over a marker.
    private const float PartlySeenSizeFrac = 0.6f;
    // Across this many pixels, the edge of a mini loses at least this much of the light it adds to the
    // map (0-255). Measured: light minis 55-100, a mirrored lamp 25-40.
    private const int EdgeWidthPx = 6;
    private const float MinEdgeDrop = 48;
    // Where nothing stands on the map, its detail matches the filmed one at least this well.
    // Measured: minis up to 0.55, sharp reflections and vivid colors 0.82-0.99.
    private const double MinSeeThroughMatch = 0.6;
    // How far the filmed map may be off, in pixels, when its detail is compared.
    private const int DetailShiftPx = 4;
    // The map counts as hidden where its detail matches the filmed one less than this, in a square of
    // this many pixels around the place. It must have some detail there (0-255) to tell.
    private const double MaxHiddenMatch = 0.5;
    private const int HiddenMapWindowPx = 15;
    private const double MinMapDetail = 2;
    // How far from a grid line the camera can still see some of its color.
    private const float GridBlurPx = 4;
    // How far, in cells, a mini can continue past the part whose color gave it away.
    private const float HiddenReachCells = 1.5f;

    /// <summary>Min blob size in pixels — used only on the no-grid fallback (see
    /// <see cref="PixelsPerCell"/>).</summary>
    public int MinBlobAreaPx { get; set; } = 800;

    /// <summary>Detection-space pixels for one grid cell (one 2.5 cm token), or 0 when the grid
    /// scale is unknown. When set, blob radii are snapped to whole-cell steps and sized in cells
    /// via <see cref="MinObjectCells"/> instead of <see cref="MinBlobAreaPx"/>.</summary>
    public float PixelsPerCell { get; set; }

    /// <summary>Returns the camera frame warped to match the reference map geometry.</summary>
    public Mat Warped => _warped;

    /// <summary>How far, in pixels, the filmed map may be shifted from the reference and still match:
    /// each filmed pixel is compared with the closest color the map has within this radius.</summary>
    public int EdgeRelaxationRadius { get; set; } = 4;

    /// <summary>Smallest object kept and drawn, measured in grid cells. Only used when
    /// <see cref="PixelsPerCell"/> is set.</summary>
    public double MinObjectCells { get; set; } = 0.3;

    /// <summary>Largest object kept and drawn, measured in grid cells. Only used when
    /// <see cref="PixelsPerCell"/> is set. Rejects massive glare reflections.</summary>
    public double MaxObjectCells { get; set; } = 4.0;

    /// <summary>Minimum fill ratio (contour area / enclosing-circle area). A real token is a solid
    /// disc (~0.5–1.0); diffuse glare and registration smears fill their enclosing circle poorly,
    /// so this rejects them. 0 disables the check.</summary>
    public double MinFillRatio { get; set; } = 0.35;

    /// <summary>Expected number of figurines on the table. When &gt; 0 the detector keeps only
    /// the <c>ExpectedCount</c> strongest blobs (by <see cref="FigurineDetection.Score"/>); when 0
    /// it auto-guesses via <see cref="SelectCount"/>. Filters fakes/flares without recalibration.</summary>
    public int ExpectedCount { get; set; }

    /// <summary>Grayscale diff above this counts as an object. Fixed (not Otsu) so map
    /// texture / screen-photo appearance noise stays below it while an object clears it.</summary>
    public int DiffThreshold { get; set; } = 70;

    /// <summary>Fisheye/barrel correction coefficient (OpenCV k1) applied to the camera frame
    /// before marker detection and warping. 0 (|k1| &lt;= 0.001) disables it.</summary>
    public double LensDistortionK1 { get; set; } = 0.0;

    /// <summary>Second radial distortion coefficient (OpenCV k2), applied with
    /// <see cref="LensDistortionK1"/>. 0 by default.</summary>
    public double LensDistortionK2 { get; set; } = 0.0;

    /// <summary>Principal point X as a fraction of frame width (0..1). 0.5 = frame center
    /// (legacy behavior). Set by lens calibration; corrects an off-center optical axis.</summary>
    public double LensCenterXFrac { get; set; } = 0.5;

    /// <summary>Principal point Y as a fraction of frame height (0..1). 0.5 = frame center.</summary>
    public double LensCenterYFrac { get; set; } = 0.5;

    /// <summary>Size in pixels of the player screen that the camera films. Its markers are smaller,
    /// compared to the whole picture, than those of a low-resolution view, so this tells how much of
    /// the map they really cover. Empty: the same size as the reference view.</summary>
    public System.Drawing.SizeF ScreenSize { get; set; }

    /// <summary>The grid lines drawn in the reference view, or null when it shows none.</summary>
    public GridLines? Grid { get; set; }

    /// <summary>Where the screen mirrors lamps and windows, or null when that was never measured.</summary>
    public GlareMap Glare { get; set; }

    /// <summary>When set, <see cref="Detect"/> also crops each detected figurine out of the
    /// aligned frame into <see cref="LastCrops"/>. Off by default so the overlay-only path
    /// stays allocation-free.</summary>
    public bool ProduceCrops { get; set; }

    /// <summary>Isolated, circular-masked crops of the figurines from the most recent
    /// <see cref="Detect"/>, aligned 1:1 with the returned detections (empty unless
    /// <see cref="ProduceCrops"/> is set). Owned by the detector — replaced/disposed on the
    /// next Detect; clone any you need to keep.</summary>
    public Mat[] LastCrops { get; private set; } = Array.Empty<Mat>();

    /// <summary>TEMP DIAGNOSTIC: raw (pre-snap) MinEnclosingCircle radius of each kept blob, in
    /// detection-space pixels, aligned 1:1 with the returned detections.</summary>
    public double[] LastRawRadii { get; private set; } = Array.Empty<double>();

    /// <summary>TEMP DIAGNOSTIC: fill ratio (contourArea / enclosing-circle area) of each kept
    /// blob — ~1 for a solid disc, low for a diffuse/ring glare artifact.</summary>
    public double[] LastFillRatios { get; private set; } = Array.Empty<double>();

    /// <summary>Number of raw blobs found right after the diff threshold + morphology, before the
    /// size/fill gates and the score-ranked cap. The "detected" half of drawn/detected.</summary>
    public int LastContourCount { get; private set; }

    /// <summary>Total confidence energy (score * area) of all raw blobs found before filtering.
    /// Used by AutoTuner to minimize distortion.</summary>
    public double LastTotalConfidence { get; private set; }

    public DetectStatus Detect(Mat cameraFrame, Bitmap playerView, out FigurineDetection[] detections)
    {
        detections = Array.Empty<FigurineDetection>();
        DisposeCrops();
        if (cameraFrame == null || cameraFrame.Empty() || playerView == null) return DetectStatus.Empty;

        // Correct lens fisheye/barrel distortion before anything else, so markers and map
        // content line up with the (rectilinear) reference view. A near-zero k1/k2 is a no-op.
        Mat workingFrame = cameraFrame;
        if (Math.Abs(LensDistortionK1) > 0.001 || Math.Abs(LensDistortionK2) > 0.001)
        {
            EnsureMat(ref _undistorted, cameraFrame.Rows, cameraFrame.Cols, cameraFrame.Type());
            Undistort(cameraFrame, _undistorted, LensCenterXFrac, LensCenterYFrac,
                LensDistortionK1, LensDistortionK2);
            workingFrame = _undistorted;
        }

        var src = LocateMarkers(workingFrame);
        if (src == null) return DetectStatus.NoMarkers;

        int dstW = playerView.Width;
        int dstH = playerView.Height;

        // Convert the player-view Bitmap to Mat (BGR) — this is the alignment reference.
        DisposeIfWrongSize(ref _playerMat, dstH, dstW, MatType.CV_8UC3);
        if (_playerMat == null)
            _playerMat = BitmapConverter.ToMat(playerView);
        else
        {
            using var tmp = BitmapConverter.ToMat(playerView);
            tmp.CopyTo(_playerMat);
        }
        // BitmapConverter produces BGRA for 32bpp argb bitmaps; normalize to BGR.
        if (_playerMat.Channels() == 4)
        {
            using var bgr = new Mat();
            Cv2.CvtColor(_playerMat, bgr, ColorConversionCodes.BGRA2BGR);
            _playerMat.Dispose();
            _playerMat = bgr.Clone();
        }

        // Warp the camera frame so its fiducials land on the REFERENCE's fiducials. Mapping
        // marker-centers -> the reference's mathematical marker-centers (not the image
        // corners) aligns the map content even though the filmed screen and the reference
        // are rendered at different resolutions (fiducials sit at the same fraction).
        var refCenters = MarkerRenderer.GetFiducialCenters(new SizeF(dstW, dstH));

        var belowCamera = CameraPose.PointBelowCamera(refCenters, src, workingFrame.Width,
            new Point2d(LensCenterXFrac * workingFrame.Width, LensCenterYFrac * workingFrame.Height));

        var srcPts = new[] { src[0], src[1], src[2], src[3] };
        var dstPts = new[] { refCenters[0], refCenters[1], refCenters[2], refCenters[3] };
        using var h = Cv2.GetPerspectiveTransform(srcPts, dstPts);
        EnsureMat(ref _warped, dstH, dstW, MatType.CV_8UC3);
        Cv2.WarpPerspective(workingFrame, _warped, h, new OpenCvSharp.Size(dstW, dstH));

        EnsureMat(ref _diff, dstH, dstW, MatType.CV_8UC1);

        // Correct global color cast and brightness differences per channel
        Cv2.MeanStdDev(_warped, out var warpMean, out _);
        Cv2.MeanStdDev(_playerMat, out var playerMean, out _);
        double bDelta = playerMean.Val0 - warpMean.Val0;
        double gDelta = playerMean.Val1 - warpMean.Val1;
        double rDelta = playerMean.Val2 - warpMean.Val2;
        Cv2.Add(_warped, new Scalar(bDelta, gDelta, rDelta), _warped);
        CompareLightAndDetail();

        // From another camera position the reflections are elsewhere, so an old glare map would only hide minis.
        var glare = Glare;
        _measuredLight?.Dispose();
        _measuredLight = glare != null && glare.IsValidFor(src, workingFrame.Size())
            ? glare.Render(_warped.Size()) : null;
        DiffFromNearbyMapColors(_warped, _playerMat, _measuredLight, EdgeRelaxationRadius, _diff);
        if (Grid is { } grid) RemoveGridRemains(_diff, grid);

        // The fiducials (centered on the reference markers, wherever they are) always differ between the
        // rendered view and the camera frame. They go before the blur, which would smear them over
        // minis standing next to them. The markers align the picture, so it fits best right here and
        // little more than the fiducial itself has to go.
        int fiducialHalf = MarkerRenderer.GetFiducialHalfExtent(new SizeF(dstW, dstH), ScreenSize) + FiducialMarginPx;
        MaskAround(_diff, refCenters.Values, fiducialHalf);

        // Low-pass before diff: smooths out the high-frequency appearance differences
        // between a digital map and a photo of it (bloom, screen texture, sub-pixel
        // registration), while a solid object survives.
        EnsureMat(ref _blur, dstH, dstW, MatType.CV_8UC1);
        Cv2.GaussianBlur(_diff, _blur, new OpenCvSharp.Size(11, 11), 0);

        // Fixed threshold, NOT Otsu: a physical object causes a strong local diff, while
        // map texture / registration residual stays low after brightness normalization.
        // Otsu adapts to the noise floor — it erases a clean diff and explodes on a noisy
        // one — so it is the wrong tool here.
        EnsureMat(ref _thresh, dstH, dstW, MatType.CV_8UC1);
        Cv2.Threshold(_blur, _thresh, DiffThreshold, 255, ThresholdTypes.Binary);

        // Restrict to the play area bounded by the four markers. Outside that quad the warp
        // extrapolates over the screen bezel/border, which always differs wildly — those
        // were the dominant false positives.
        MaskOutsideQuad(_thresh, refCenters.Values);

        // Raise the margin if marker-halo false positives appear at corners.
        MaskAround(_thresh, refCenters.Values, fiducialHalf);

        // Apply a Closing operation to bridge gaps and connect fragmented reflections of a single figurine
        using var closeKernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new OpenCvSharp.Size(15, 15));
        EnsureMat(ref _morphed, dstH, dstW, MatType.CV_8UC1);
        Cv2.MorphologyEx(_thresh, _morphed, MorphTypes.Close, closeKernel);

        // Apply an Opening operation to remove small noise
        using var openKernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new OpenCvSharp.Size(5, 5));
        Cv2.MorphologyEx(_morphed, _morphed, MorphTypes.Open, openKernel);

        Cv2.FindContours(_morphed, out var contours, out _,
            RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        LastContourCount = contours.Length;
        contours = CompleteOutlines(contours, refCenters.Values, fiducialHalf, openKernel, closeKernel);
        var wholeMinis = PixelsPerCell > 0
            ? AddPartsThatHideTheMap(contours, refCenters.Values, fiducialHalf) : contours;
        var blobs = wholeMinis.SelectMany((whole, i) =>
            SplitNeighbors(new[] { whole }).Select(blob => (blob, found: contours[i], extended: whole != contours[i])));

        double totalConf = 0;

        // Candidate carries everything we need to keep the per-detection arrays 1:1 after
        // the score-ranked cap reorders them.
        // The outlines (hull points) are kept to find where each mini stands once fragments are merged.
        var candidates = new List<(FigurineDetection det, double rawRadius, double fill, OpenCvSharp.Point[] outline)>(contours.Length);
        foreach (var (contour, found, extended) in blobs)
        {
            // Apply Convex Hull to convert half-moon/crescent shadows into solid shapes
            var hull = Cv2.ConvexHull(contour);

            Cv2.MinEnclosingCircle(hull, out var center, out float radius);
            float rawRadius = radius;
            double area = Cv2.ContourArea(hull);
            double fill = radius > 0 ? area / (Math.PI * radius * radius) : 0;
            // Added parts look like the map, so they say nothing about how sure the find is, and a white one
            // would pass for glare. Then the part that was found by its color decides, also about the size.
            var judged = extended ? Cv2.ConvexHull(found) : hull;
            float score = MeanColorDistanceV2(judged);
            if (extended && MapShowsThrough(hull)) score -= 1000;
            double cells = PixelsPerCell > 0 ? 2.0 * radius / PixelsPerCell : 0;
            Cv2.MinEnclosingCircle(judged, out _, out float judgedRadius);
            bool tooLarge = PixelsPerCell > 0 && 2.0 * judgedRadius / PixelsPerCell > MaxObjectCells;

            totalConf += Math.Abs(score) * area;

            if (rawRadius > 5)
            {
                string dropReason = "Kept";
                if (score < 0) dropReason = "Glare";
                else if (MinFillRatio > 0 && fill < MinFillRatio) dropReason = "LowFill";
                else if (PixelsPerCell > 0 && (cells < MinObjectCells || tooLarge)) dropReason = $"SizeCells (min={MinObjectCells:F2})";
                else if (PixelsPerCell <= 0 && Cv2.ContourArea(hull) < MinBlobAreaPx) dropReason = "AreaPx";
                
                Console.Error.WriteLine($"    [Diag] Blob at {center.X:F0},{center.Y:F0} | radius={rawRadius:F1} (cells={cells:F2}) | fill={fill:F2} | score={score:F0} | action={dropReason}");
            }

            // The scorer pushes glare below zero. It must go, however few blobs there are.
            if (score < 0) continue;
            // Reject diffuse / smeared blobs that don't fill their enclosing circle — a solid
            // token does, glare and registration artifacts do not.
            if (MinFillRatio > 0 && fill < MinFillRatio) continue;
            if (PixelsPerCell > 0)
            {
                // Grid scale known. Object size is measured as DIAMETER in cells (a mini occupies
                // ~one grid square == one cell across). Drop anything outside the size band.
                if (cells < MinObjectCells || tooLarge) continue;
            }
            else
            {
                // No grid: legacy pixel-area filter, raw (unsnapped) radius.
                if (Cv2.ContourArea(hull) < MinBlobAreaPx) continue;
            }
            // Score: Distance between the average color of the reference and the average color of the camera frame
            candidates.Add((new FigurineDetection(new PointF(center.X, center.Y), radius, score), rawRadius, fill, hull));
        }

        LastTotalConfidence = totalConf;

        // Merge overlapping candidates (fragments of large 3D figurines).
        // By merging *after* the raw contour area/fill filters and color scoring, we preserve
        // our ability to reject stringy/diffuse glare noise, while elegantly consolidating 
        // valid figurine parts (e.g. body and head) into a single overarching circle.
        bool mergedAny;
        do
        {
            mergedAny = false;
            for (int i = 0; i < candidates.Count; i++)
            {
                for (int j = i + 1; j < candidates.Count; j++)
                {
                    var d1 = candidates[i].det;
                    var d2 = candidates[j].det;
                    
                    float dx = d1.Center.X - d2.Center.X;
                    float dy = d1.Center.Y - d2.Center.Y;
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                    
                    // Merge if distance is < 85% of combined radii.
                    // This easily merges fragments of the same 3D figurine, but keeps 
                    // adjacent separate player tokens (bases touching) distinct.
                    if (dist < (d1.Radius + d2.Radius) * 0.85f)
                    {
                        float newRadius;
                        PointF newCenter;
                        if (dist + d2.Radius <= d1.Radius)
                        {
                            newRadius = d1.Radius;
                            newCenter = d1.Center;
                        }
                        else if (dist + d1.Radius <= d2.Radius)
                        {
                            newRadius = d2.Radius;
                            newCenter = d2.Center;
                        }
                        else
                        {
                            newRadius = (dist + d1.Radius + d2.Radius) / 2f;
                            float t = (newRadius - d1.Radius) / dist;
                            newCenter = new PointF(d1.Center.X + t * -dx, d1.Center.Y + t * -dy);
                        }

                        // The merged detection inherits the highest confidence score among its fragments.
                        var mergedDet = new FigurineDetection(newCenter, newRadius, Math.Max(d1.Score, d2.Score));
                        candidates[i] = (mergedDet, Math.Max(candidates[i].rawRadius, candidates[j].rawRadius), Math.Min(candidates[i].fill, candidates[j].fill),
                            candidates[i].outline.Concat(candidates[j].outline).ToArray());
                        candidates.RemoveAt(j);
                        mergedAny = true;
                        break;
                    }
                }
                if (mergedAny) break;
            }
        } while (mergedAny);

        // Rank by confidence and keep only the expected number (or the auto-guessed count).
        candidates.Sort((a, b) => b.det.Score.CompareTo(a.det.Score));
        var scores = new float[candidates.Count];
        for (int i = 0; i < candidates.Count; i++) scores[i] = candidates[i].det.Score;
        int keep = SelectCount(scores, ExpectedCount);

        var list = new List<FigurineDetection>(keep);
        var rawRadii = new List<double>(keep);
        var fillRatios = new List<double>(keep);
        for (int i = 0; i < keep; i++)
        {
            list.Add(candidates[i].det);
            rawRadii.Add(candidates[i].rawRadius);
            fillRatios.Add(candidates[i].fill);
        }
        detections = new FigurineDetection[keep];
        for (int i = 0; i < keep; i++)
        {
            var d = list[i];
            var stands = CameraPose.BasePosition(candidates[i].outline,
                new Point2f(d.Center.X, d.Center.Y), belowCamera);
            detections[i] = new FigurineDetection(new PointF(stands.X, stands.Y), d.Radius, d.Score,
                PictureArea(d)); // what the camera sees, which is what the picture must show
        }
        LastRawRadii = rawRadii.ToArray();
        LastFillRatios = fillRatios.ToArray();

        if (ProduceCrops && detections.Length > 0)
            LastCrops = Array.ConvertAll(detections, TakePicture);

        return DetectStatus.Ok;
    }

    /// <summary>Decides how many of the score-sorted (descending) blobs to keep.
    /// <paramref name="expected"/> &gt; 0 keeps the top N; any other value (0 or negative) auto-guesses.
    /// Auto mode: keep at least <c>Floor</c> and at most <c>Ceiling</c>, cutting at the first
    /// score drop that is sharply larger (&gt; <c>CliffFactor</c>x) than the typical drop across
    /// the top <c>Floor</c> and leaves less than <c>CliffDepth</c> of the score: when the top scores are
    /// almost equal, any drop is large next to theirs. Pure and OpenCV-free so it is unit-testable.</summary>
    public static int SelectCount(IReadOnlyList<float> scoresDesc, int expected)
    {
        const int floor = 5, ceiling = 20;
        const float cliffFactor = 2.5f, cliffDepth = 0.6f;

        int n = scoresDesc.Count;
        if (n == 0) return 0;
        if (expected > 0) return Math.Min(expected, n);
        if (n <= floor) return n;

        // Typical consecutive drop across the assumed-real top group.
        float sumDrop = 0;
        for (int i = 1; i < floor; i++) sumDrop += scoresDesc[i - 1] - scoresDesc[i];
        float refGap = sumDrop / (floor - 1);

        int max = Math.Min(ceiling, n);
        for (int i = floor; i < max; i++)
        {
            float drop = scoresDesc[i - 1] - scoresDesc[i];
            if (drop > cliffFactor * refGap && scoresDesc[i] < cliffDepth * scoresDesc[i - 1]) return i; // cliff: keep the i blobs above it.
        }
        return max; // no cliff found within the window -> ceiling (or all, if fewer).
    }

    /// <summary>The square around what the camera sees of a mini. It can reach past the edge of the frame.</summary>
    private static RectangleF PictureArea(FigurineDetection seenAt)
    {
        int r = (int)Math.Ceiling(seenAt.Radius);
        return new RectangleF((int)Math.Round(seenAt.Center.X) - r, (int)Math.Round(seenAt.Center.Y) - r, r * 2, r * 2);
    }

    /// <summary>Cuts a mini out of the most recent aligned frame as a circular-masked crop the size of its
    /// <see cref="FigurineDetection.PictureArea"/>. The caller disposes it.</summary>
    // TODO: crops are taken from the deskewed/aligned frame. To show the figurine in true
    // camera perspective, invert the perspective transform (h) and crop the raw cameraFrame.
    public Mat TakePicture(FigurineDetection detection)
    {
        var area = new Rect((int)detection.PictureArea.X, (int)detection.PictureArea.Y,
            (int)detection.PictureArea.Width, (int)detection.PictureArea.Height);
        // BGRA crop: color from the frame, alpha = the circular mask. Outside the disc and the frame it
        // stays fully zero (transparent) so the map shows through when drawn on the overlay.
        var crop = new Mat(area.Height, area.Width, MatType.CV_8UC4, Scalar.All(0));
        var visible = area.Intersect(new Rect(0, 0, _warped.Cols, _warped.Rows));
        if (visible.Width <= 0 || visible.Height <= 0) return crop;

        using var mask = new Mat(area.Height, area.Width, MatType.CV_8UC1, Scalar.Black);
        Cv2.Circle(mask, area.Width / 2, area.Height / 2, area.Width / 2, Scalar.White, -1);
        var inCrop = new Rect(visible.X - area.X, visible.Y - area.Y, visible.Width, visible.Height);
        using var region = new Mat(_warped, visible);
        using var visibleMask = new Mat(mask, inCrop);
        using var bgra = new Mat();
        Cv2.CvtColor(region, bgra, ColorConversionCodes.BGR2BGRA);
        Cv2.InsertChannel(visibleMask, bgra, 3);
        using var target = new Mat(crop, inCrop);
        bgra.CopyTo(target, visibleMask);
        return crop;
    }

    private void DisposeCrops()
    {
        foreach (var c in LastCrops) c?.Dispose();
        LastCrops = Array.Empty<Mat>();
    }

    /// <summary>How much of a mini clears the threshold depends on the map under it, so its position
    /// would jump from map to map. This adds the weaker differences right around each blob that is
    /// already big enough to be a mini; weak differences elsewhere (glare, map texture) stay out.</summary>
    private OpenCvSharp.Point[][] CompleteOutlines(OpenCvSharp.Point[][] contours,
        IEnumerable<Point2f> fiducials, int fiducialHalf, Mat openKernel, Mat closeKernel)
    {
        var minis = Array.FindAll(contours, c =>
        {
            var hull = Cv2.ConvexHull(c);
            Cv2.MinEnclosingCircle(hull, out _, out float radius);
            // Measured light hides the pale parts of a mini, and a marker the part that leans over it, so
            // less of it may be seen at first. The completed outline still has to be big enough.
            bool partlySeen = StandsInMeasuredLight(hull) || TouchesMarker(hull, fiducials, fiducialHalf);
            float seen = partlySeen ? radius / PartlySeenSizeFrac : radius;
            return IsBigEnough(hull, seen) && MeanColorDistanceV2(hull) >= 0;
        });
        if (minis.Length == 0) return minis;

        using var found = new Mat(_blur.Rows, _blur.Cols, MatType.CV_8UC1, Scalar.Black);
        Cv2.FillPoly(found, minis, Scalar.White);
        int reach = PixelsPerCell > 0 ? Math.Max(5, (int)(PixelsPerCell * 0.35f)) : 15;
        using var reachKernel = Cv2.GetStructuringElement(MorphShapes.Ellipse,
            new OpenCvSharp.Size(2 * reach + 1, 2 * reach + 1));
        using var nearby = new Mat();
        Cv2.Dilate(found, nearby, reachKernel);

        using var faint = new Mat();
        Cv2.Threshold(_blur, faint, DiffThreshold * OutlineThresholdFrac, 255, ThresholdTypes.Binary);
        MaskOutsideQuad(faint, fiducials);
        MaskAround(faint, fiducials, fiducialHalf);
        Cv2.BitwiseAnd(faint, nearby, faint);
        Cv2.BitwiseOr(found, faint, found);
        Cv2.MorphologyEx(found, found, MorphTypes.Close, closeKernel);
        Cv2.MorphologyEx(found, found, MorphTypes.Open, openKernel);
        Cv2.FindContours(found, out var completed, out _,
            RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        return completed;
    }

    /// <summary>Parts of a mini can have the same color as the map under them, like a white mini on a pale
    /// floor. They still hide the map's detail, so this adds the places right beside each blob where that
    /// detail is missing. It only completes blobs and never adds new ones: the result matches
    /// <paramref name="minis"/> one to one, with the same array for a blob that was already whole.</summary>
    private OpenCvSharp.Point[][] AddPartsThatHideTheMap(OpenCvSharp.Point[][] minis,
        IEnumerable<Point2f> fiducials, int fiducialHalf)
    {
        int reach = (int)(HiddenReachCells * PixelsPerCell);
        // Narrower strips are only the rim that the comparison window adds around a mini.
        int smallest = Math.Max(7, (int)(0.4f * PixelsPerCell)) | 1;
        using var partKernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new OpenCvSharp.Size(smallest, smallest));
        using var touchKernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new OpenCvSharp.Size(9, 9));
        var result = new OpenCvSharp.Point[minis.Length][];
        for (int i = 0; i < minis.Length; i++)
        {
            result[i] = minis[i];
            var box = Cv2.BoundingRect(minis[i]);
            box.Inflate(reach, reach);
            // The bezel around the picture hides nothing, but it does not match the map either.
            box = box.Intersect(new Rect(10, 10, _warped.Cols - 20, _warped.Rows - 20));
            if (box.Width <= 0 || box.Height <= 0) continue;

            using var hidden = HiddenMap(box);
            // The view and the screen can show the fiducials in different sizes.
            MaskAround(hidden, fiducials.Select(c => new Point2f(c.X - box.X, c.Y - box.Y)),
                fiducialHalf + HiddenMapWindowPx / 2);
            using var mini = DistanceTo(new[] { minis[i] }, box);
            using var others = DistanceTo(minis.Where((_, other) => other != i).ToArray(), box);
            for (int y = 0; y < box.Height; y++)
                for (int x = 0; x < box.Width; x++)
                {
                    float distance = mini.At<float>(y, x);
                    // Between two minis, each gets the side closer to it. A reflection hides the map too.
                    if (distance == 0 || distance > reach || distance >= others.At<float>(y, x)
                        || ReflectsLight(box.X + x, box.Y + y)) hidden.Set(y, x, (byte)0);
                }
            // Here and there a mini resembles the map by chance.
            Cv2.MorphologyEx(hidden, hidden, MorphTypes.Close, touchKernel);
            Cv2.MorphologyEx(hidden, hidden, MorphTypes.Open, partKernel);

            using var whole = new Mat(box.Height, box.Width, MatType.CV_8UC1, Scalar.Black);
            Cv2.FillPoly(whole, new[] { Array.ConvertAll(minis[i], p => p - box.Location) }, Scalar.White);
            using var touching = new Mat();
            Cv2.Dilate(whole, touching, touchKernel);
            Cv2.FindContours(hidden, out var parts, out _, RetrievalModes.External, ContourApproximationModes.ApproxNone);
            var added = Array.FindAll(parts, part => Array.Exists(part, p => touching.At<byte>(p.Y, p.X) != 0));
            if (added.Length == 0) continue;

            Cv2.FillPoly(whole, added, Scalar.White);
            Cv2.MorphologyEx(whole, whole, MorphTypes.Close, touchKernel);
            Cv2.FindContours(whole, out var outlines, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
            var largest = outlines.MaxBy(o => Cv2.ContourArea(o));
            result[i] = Array.ConvertAll(largest, p => p + box.Location);
        }
        return result;
    }

    private bool ReflectsLight(int x, int y)
    {
        if (_measuredLight == null) return false;
        var light = _measuredLight.At<Vec3b>(y, x);
        return Math.Max(light.Item0, Math.Max(light.Item1, light.Item2)) >= GlareMap.WeakestReflection;
    }

    /// <summary>For each pixel of the box, the distance to the nearest of the shapes: zero inside them,
    /// very large when there are none.</summary>
    private static Mat DistanceTo(OpenCvSharp.Point[][] shapes, Rect box)
    {
        var distance = new Mat(box.Height, box.Width, MatType.CV_32FC1, new Scalar(float.MaxValue));
        using var outside = new Mat(box.Height, box.Width, MatType.CV_8UC1, Scalar.White);
        foreach (var shape in shapes)
            Cv2.FillPoly(outside, new[] { Array.ConvertAll(shape, p => p - box.Location) }, Scalar.Black);
        if (Cv2.CountNonZero(outside) < box.Width * box.Height)
            Cv2.DistanceTransform(outside, distance, DistanceTypes.L2, DistanceTransformMasks.Precise);
        return distance;
    }

    /// <summary>White where the map has detail that the camera does not see.</summary>
    private Mat HiddenMap(Rect box)
    {
        // Room for the comparison window and for the shifts.
        const int margin = HiddenMapWindowPx / 2 + DetailShiftPx;
        using var filmedPadded = new Mat();
        using var mapPadded = new Mat();
        Cv2.CopyMakeBorder(_filmedDetail, filmedPadded, margin, margin, margin, margin, BorderTypes.Replicate);
        Cv2.CopyMakeBorder(_mapDetail, mapPadded, margin, margin, margin, margin, BorderTypes.Replicate);
        var around = new Rect(box.X, box.Y, box.Width + 2 * margin, box.Height + 2 * margin);
        using var filmed = new Mat(filmedPadded, around);
        using var map = new Mat(mapPadded, around);

        Mat WindowMean(Mat m)
        {
            var mean = new Mat();
            Cv2.BoxFilter(m, mean, MatType.CV_32F, new OpenCvSharp.Size(HiddenMapWindowPx, HiddenMapWindowPx));
            return mean;
        }
        Mat MeanProduct(Mat a, Mat b)
        {
            using var product = new Mat();
            Cv2.Multiply(a, b, product);
            return WindowMean(product);
        }

        var inner = new Rect(margin, margin, box.Width, box.Height);
        using var filmedEnergy = MeanProduct(filmed, filmed);
        using var mapEnergy = MeanProduct(map, map);
        using var best = new Mat(box.Height, box.Width, MatType.CV_32FC1, new Scalar(-1));
        for (int dy = -DetailShiftPx; dy <= DetailShiftPx; dy++)
            for (int dx = -DetailShiftPx; dx <= DetailShiftPx; dx++)
            {
                if (dx * dx + dy * dy > DetailShiftPx * DetailShiftPx + 1) continue;
                using var move = new Mat(2, 3, MatType.CV_64FC1, Scalar.All(0));
                move.Set(0, 0, 1.0);
                move.Set(1, 1, 1.0);
                move.Set(0, 2, (double)dx);
                move.Set(1, 2, (double)dy);
                using var shifted = new Mat();
                using var shiftedEnergy = new Mat();
                Cv2.WarpAffine(map, shifted, move, map.Size(), InterpolationFlags.Nearest);
                Cv2.WarpAffine(mapEnergy, shiftedEnergy, move, map.Size(), InterpolationFlags.Nearest);
                using var common = MeanProduct(filmed, shifted);
                using var scale = new Mat();
                Cv2.Multiply(filmedEnergy, shiftedEnergy, scale);
                Cv2.Sqrt(scale, scale);
                Cv2.Max(scale, new Scalar(1), scale); // both nearly flat: no match either way
                Cv2.Divide(common, scale, common);
                using var match = new Mat(common, inner);
                Cv2.Max(best, match, best);
            }

        var hidden = new Mat();
        Cv2.Compare(best, new Scalar(MaxHiddenMatch), hidden, CmpType.LT);
        using var hasDetail = new Mat();
        using var mapEnergyInner = new Mat(mapEnergy, inner);
        Cv2.Compare(mapEnergyInner, new Scalar(MinMapDetail * MinMapDetail), hasDetail, CmpType.GE);
        Cv2.BitwiseAnd(hidden, hasDetail, hidden);
        return hidden;
    }

    private static bool TouchesMarker(OpenCvSharp.Point[] hull, IEnumerable<Point2f> fiducials, int fiducialHalf)
    {
        const int gap = 5; // the blur wears away the edge along the ignored area
        var box = Cv2.BoundingRect(hull);
        int half = fiducialHalf + gap;
        return fiducials.Any(c => box.IntersectsWith(new Rect((int)c.X - half, (int)c.Y - half, 2 * half, 2 * half)));
    }

    private bool IsBigEnough(OpenCvSharp.Point[] hull, float radius) => PixelsPerCell > 0
        ? 2.0 * radius / PixelsPerCell >= MinObjectCells
        : Cv2.ContourArea(hull) >= MinBlobAreaPx;

    /// <summary>Cuts a blob made of several touching minis into one contour per mini. Needs the grid
    /// scale: a cut is made only between two bodies that are each mini-sized and joined by a clearly
    /// narrower neck, so a single large mini stays whole.</summary>
    private List<OpenCvSharp.Point[]> SplitNeighbors(OpenCvSharp.Point[][] contours)
    {
        var result = new List<OpenCvSharp.Point[]>(contours.Length);
        foreach (var contour in contours)
        {
            var box = Cv2.BoundingRect(contour);
            if (PixelsPerCell <= 0 || Math.Max(box.Width, box.Height) < 1.3 * PixelsPerCell)
            {
                result.Add(contour);
                continue;
            }

            // One pixel of background on every side, so distances at the box edge are right.
            var origin = new OpenCvSharp.Point(box.X - 1, box.Y - 1);
            using var blob = new Mat(box.Height + 2, box.Width + 2, MatType.CV_8UC1, Scalar.Black);
            Cv2.FillPoly(blob, new[] { Array.ConvertAll(contour, p => p - origin) }, Scalar.White);
            using var depth = new Mat(); // distance of each pixel to the outline
            Cv2.DistanceTransform(blob, depth, DistanceTypes.L2, DistanceTransformMasks.Precise);

            var bodies = FindBodies(depth);
            if (bodies.Count < 2) { result.Add(contour); continue; }

            for (int b = 0; b < bodies.Count; b++)
            {
                using var part = new Mat(blob.Rows, blob.Cols, MatType.CV_8UC1, Scalar.Black);
                for (int y = 0; y < blob.Rows; y++)
                    for (int x = 0; x < blob.Cols; x++)
                        if (blob.At<byte>(y, x) != 0 && NearestBody(bodies, x, y) == b)
                            part.Set(y, x, (byte)255);
                Cv2.FindContours(part, out var pieces, out _, RetrievalModes.External,
                    ContourApproximationModes.ApproxSimple);
                OpenCvSharp.Point[] largest = null;
                foreach (var piece in pieces)
                    if (largest == null || Cv2.ContourArea(piece) > Cv2.ContourArea(largest)) largest = piece;
                if (largest != null) result.Add(Array.ConvertAll(largest, p => p + origin));
            }
        }
        return result;
    }

    /// <summary>Centers and inner radii of the mini-sized bodies in a blob's distance map.</summary>
    private List<(OpenCvSharp.Point center, float radius)> FindBodies(Mat depth)
    {
        var bodies = new List<(OpenCvSharp.Point center, float radius)>();
        using var left = depth.Clone();
        double smallest = 0;
        for (int i = 0; i < 32; i++) // far more than can fit into the largest accepted blob
        {
            Cv2.MinMaxLoc(left, out _, out double radius, out _, out var center);
            if (i == 0) smallest = Math.Max(0.3 * PixelsPerCell, 0.6 * radius);
            if (radius < smallest) break;
            if (bodies.TrueForAll(b => HasNeckBetween(depth, b.center, b.radius, center, (float)radius)))
                bodies.Add((center, (float)radius));
            Cv2.Circle(left, center.X, center.Y, (int)(0.5 * PixelsPerCell), Scalar.Black, -1);
        }
        return bodies;
    }

    private static bool HasNeckBetween(Mat depth, OpenCvSharp.Point a, float radiusA, OpenCvSharp.Point b, float radiusB)
    {
        int steps = Math.Max(1, (int)a.DistanceTo(b));
        float neck = float.MaxValue;
        for (int i = 0; i <= steps; i++)
            neck = Math.Min(neck, depth.At<float>(a.Y + (b.Y - a.Y) * i / steps, a.X + (b.X - a.X) * i / steps));
        return neck < 0.75f * Math.Min(radiusA, radiusB);
    }

    private static int NearestBody(List<(OpenCvSharp.Point center, float radius)> bodies, int x, int y)
    {
        int best = 0;
        double bestDistance = double.MaxValue;
        for (int i = 0; i < bodies.Count; i++)
        {
            double dx = x - bodies[i].center.X, dy = y - bodies[i].center.Y;
            double distance = dx * dx + dy * dy - bodies[i].radius * bodies[i].radius;
            if (distance < bestDistance) { bestDistance = distance; best = i; }
        }
        return best;
    }

    /// <summary>Finds the four markers. When a hand or a mini covers one or two of them, returns the
    /// last complete set instead, as long as the markers still visible have not moved.</summary>
    private Dictionary<int, Point2f> LocateMarkers(Mat img)
    {
        var seen = DetectMarkerCenters(img);
        if (seen.Count == ArucoMarkers.MarkerCount)
        {
            _lastMarkers = seen;
            _lastMarkersFrame = img.Size();
            return seen;
        }
        if (_lastMarkers == null || _lastMarkersFrame != img.Size() || seen.Count < 2) return null;
        foreach (var (id, center) in seen)
            if (center.DistanceTo(_lastMarkers[id]) > StillCameraFrac * img.Width) return null;
        return _lastMarkers;
    }

    /// <summary>Detects the corner fiducials and returns id -> centroid for those visible.</summary>
    private Dictionary<int, Point2f> DetectMarkerCenters(Mat img)
    {
        CvAruco.DetectMarkers(img, _arucoDict, out var corners, out var ids, _params, out _);
        var centers = new Dictionary<int, Point2f>();
        for (int i = 0; i < (ids?.Length ?? 0); i++)
        {
            var c = corners[i];
            if (c == null || c.Length < 4 || Array.IndexOf(ArucoMarkers.CornerIds, ids[i]) < 0) continue;
            float cx = 0, cy = 0;
            for (int k = 0; k < 4; k++) { cx += c[k].X; cy += c[k].Y; }
            centers[ids[i]] = new Point2f(cx / 4f, cy / 4f);
        }
        return centers;
    }

    /// <summary>Removes lens fisheye/barrel distortion from <paramref name="src"/> into
    /// <paramref name="dst"/> using radial coefficients k1, k2 about a principal point given as a
    /// fraction of frame size. Intrinsics: fx=fy=width. Shared by the live detector and calibration.</summary>
    public static void Undistort(Mat src, Mat dst, double cxFrac, double cyFrac, double k1, double k2)
    {
        using var K = Mat.Eye(3, 3, MatType.CV_64FC1).ToMat();
        K.Set<double>(0, 0, src.Width);            // fx
        K.Set<double>(1, 1, src.Width);            // fy
        K.Set<double>(0, 2, cxFrac * src.Width);   // cx
        K.Set<double>(1, 2, cyFrac * src.Height);  // cy
        using var distCoeffs = Mat.Zeros(1, 5, MatType.CV_64FC1).ToMat();
        distCoeffs.Set<double>(0, 0, k1);
        distCoeffs.Set<double>(0, 1, k2);
        Cv2.Undistort(src, dst, K, distCoeffs);
    }

    /// <summary>Legacy single-coefficient, center-locked overload. Kept for the auto-distortion
    /// sweep and its tests.</summary>
    public static void Undistort(Mat src, Mat dst, double k1)
        => Undistort(src, dst, 0.5, 0.5, k1, 0.0);

    /// <summary>Undistorts + warps <paramref name="frame"/> to reference geometry using this
    /// detector's current lens model and the four ArUco markers, then blends it 50/50 over
    /// <paramref name="referenceView"/>. Aligned content looks sharp; misalignment ghosts. Returns
    /// null if the markers aren't found. Caller owns/disposes the returned bitmap. Standalone
    /// (own scratch Mats) so it never races the live Detect buffers.</summary>
    public Bitmap RenderAlignmentOverlay(Mat frame, Bitmap referenceView)
    {
        if (referenceView == null) return null;
        using var warped = AlignToView(frame, frame, referenceView.Size, out _);
        if (warped == null) return null;

        using var refMat = BitmapConverter.ToMat(referenceView);
        using var refBgr = refMat.Channels() == 4
            ? refMat.CvtColor(ColorConversionCodes.BGRA2BGR) : refMat.Clone();
        using var blend = new Mat();
        Cv2.AddWeighted(warped, 0.5, refBgr, 0.5, 0, blend);
        return BitmapConverter.ToBitmap(blend);
    }

    /// <summary>Measures the reflections on the table from a frame of the empty, black screen (see
    /// <see cref="CalibrationPatternRenderer.DrawBlackScreen"/>), using this detector's lens model.
    /// That screen has no markers, so they are read from <paramref name="markerFrame"/>, filmed from
    /// the same place. Returns null if they aren't all found there. Standalone (own scratch Mats), like
    /// <see cref="RenderAlignmentOverlay"/>.</summary>
    public GlareMap MeasureGlare(Mat blackFrame, Mat markerFrame, System.Drawing.Size viewSize)
    {
        using var aligned = AlignToView(blackFrame, markerFrame, viewSize, out var markers);
        if (aligned == null) return null;
        return GlareMap.Measure(aligned, markers, blackFrame.Size());
    }

    /// <summary>Undistorts + warps a frame to player-view geometry in new Mats, or returns null if the
    /// markers aren't all visible in <paramref name="markerFrame"/>.</summary>
    private Mat AlignToView(Mat frame, Mat markerFrame, System.Drawing.Size viewSize,
        out Dictionary<int, Point2f> markers)
    {
        markers = null;
        if (frame == null || frame.Empty() || markerFrame == null || markerFrame.Size() != frame.Size()) return null;

        using (var straight = Straighten(markerFrame))
            markers = DetectMarkerCenters(straight);
        if (markers.Count < ArucoMarkers.MarkerCount) return null;
        using var working = Straighten(frame);

        var refCenters = MarkerRenderer.GetFiducialCenters(viewSize);
        var srcPts = new[] { markers[0], markers[1], markers[2], markers[3] };
        var dstPts = new[] { refCenters[0], refCenters[1], refCenters[2], refCenters[3] };
        using var h = Cv2.GetPerspectiveTransform(srcPts, dstPts);
        var warped = new Mat();
        Cv2.WarpPerspective(working, warped, h, new OpenCvSharp.Size(viewSize.Width, viewSize.Height));
        return warped;
    }

    /// <summary>The frame without lens distortion, as a new Mat.</summary>
    private Mat Straighten(Mat frame)
    {
        if (Math.Abs(LensDistortionK1) <= 0.001 && Math.Abs(LensDistortionK2) <= 0.001) return frame.Clone();
        var straight = new Mat();
        Undistort(frame, straight, LensCenterXFrac, LensCenterYFrac, LensDistortionK1, LensDistortionK2);
        return straight;
    }

    /// <summary>For each filmed pixel, the difference (largest of B, G, R) to the most similar map
    /// color within <paramref name="radius"/>. It must be a color the map really has there: allowing
    /// the range between the darkest and brightest one instead accepts nearly any color over
    /// lettering, which hides the parts of a mini that stand on it. <paramref name="light"/>, if any,
    /// is the light reflections add: a pixel brighter than the map by up to that much is still map.</summary>
    private static void DiffFromNearbyMapColors(Mat filmed, Mat map, Mat light, int radius, Mat diff)
    {
        using var padded = new Mat();
        Cv2.CopyMakeBorder(map, padded, radius, radius, radius, radius, BorderTypes.Replicate);
        using var channelDiff = new Mat();
        using var darker = new Mat();
        using var shiftDiff = new Mat();
        diff.SetTo(Scalar.White);
        for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (dx * dx + dy * dy > radius * radius + 1) continue;
                using var shifted = new Mat(padded, new Rect(radius + dx, radius + dy, map.Cols, map.Rows));
                if (light == null) Cv2.Absdiff(filmed, shifted, channelDiff);
                else
                {
                    Cv2.Subtract(filmed, shifted, channelDiff); // zero where the map is brighter
                    Cv2.Subtract(channelDiff, light, channelDiff);
                    Cv2.Subtract(shifted, filmed, darker);
                    Cv2.Max(channelDiff, darker, channelDiff);
                }
                Mat[] channels = Cv2.Split(channelDiff);
                Cv2.Max(channels[0], channels[1], shiftDiff);
                Cv2.Max(shiftDiff, channels[2], shiftDiff);
                foreach (var c in channels) c.Dispose();
                Cv2.Min(diff, shiftDiff, diff);
            }
    }

    /// <summary>The camera blurs the grid lines into the map colors beside them, so along strong lines some
    /// difference always remains. It would join minis to each other and to walls. This removes whatever is
    /// not much wider than a line, but only along the lines: elsewhere a mini can have such narrow parts.</summary>
    private static void RemoveGridRemains(Mat diff, GridLines grid)
    {
        if (grid.StepX <= 0 || grid.StepY <= 0) return;
        int widest = ((int)Math.Ceiling(grid.Width) + 3) | 1;
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new OpenCvSharp.Size(widest, widest));
        using var withoutLines = new Mat();
        Cv2.MorphologyEx(diff, withoutLines, MorphTypes.Open, kernel);

        using var besideLines = new Mat(diff.Rows, diff.Cols, MatType.CV_8UC1, Scalar.Black);
        float reach = grid.Width / 2 + GridBlurPx;
        for (float x = grid.X; x < diff.Cols + reach; x += grid.StepX)
            Cv2.Rectangle(besideLines, new OpenCvSharp.Point(x - reach, 0), new OpenCvSharp.Point(x + reach, diff.Rows), Scalar.White, -1);
        for (float y = grid.Y; y < diff.Rows + reach; y += grid.StepY)
            Cv2.Rectangle(besideLines, new OpenCvSharp.Point(0, y - reach), new OpenCvSharp.Point(diff.Cols, y + reach), Scalar.White, -1);
        withoutLines.CopyTo(diff, besideLines);
    }

    private static void EnsureMat(ref Mat mat, int rows, int cols, MatType type)
    {
        if (mat != null && !mat.IsDisposed && mat.Rows == rows && mat.Cols == cols && mat.Type() == type)
            return;
        mat?.Dispose();
        mat = new Mat(rows, cols, type);
    }

    private static void DisposeIfWrongSize(ref Mat mat, int rows, int cols, MatType type)
    {
        if (mat == null) return;
        if (mat.IsDisposed || mat.Rows != rows || mat.Cols != cols || mat.Type() != type)
        {
            mat.Dispose();
            mat = null;
        }
    }

    private static void MaskOutsideQuad(Mat mask, System.Collections.Generic.IEnumerable<Point2f> centers)
    {
        // Instead of masking to the fiducial marker centers, which cuts off the 12% 
        // playable margin of the map, we preserve the entire map area but crop out
        // a 10px safety margin to avoid catching physical screen bezels warped into the corners.
        var keep = new Rect(10, 10, mask.Cols - 20, mask.Rows - 20);
        // Zero everything outside the bounding box.
        if (keep.Top > 0) Cv2.Rectangle(mask, new Rect(0, 0, mask.Cols, keep.Top), Scalar.Black, -1);
        if (keep.Bottom < mask.Rows) Cv2.Rectangle(mask, new Rect(0, keep.Bottom, mask.Cols, mask.Rows - keep.Bottom), Scalar.Black, -1);
        if (keep.Left > 0) Cv2.Rectangle(mask, new Rect(0, 0, keep.Left, mask.Rows), Scalar.Black, -1);
        if (keep.Right < mask.Cols) Cv2.Rectangle(mask, new Rect(keep.Right, 0, mask.Cols - keep.Right, mask.Rows), Scalar.Black, -1);
    }

    private static void MaskAround(Mat mask, System.Collections.Generic.IEnumerable<Point2f> centers, int half)
    {
        var black = new Scalar(0);
        foreach (var c in centers)
        {
            int x = (int)c.X - half, y = (int)c.Y - half;
            var rect = new Rect(x, y, half * 2, half * 2).Intersect(new Rect(0, 0, mask.Cols, mask.Rows));
            if (rect.Width > 0 && rect.Height > 0) Cv2.Rectangle(mask, rect, black, -1);
        }
    }

    /// <summary>
    /// Computes the Euclidean distance between the average color of the reference map and the average color of the camera frame
    /// within the given contour.
    /// </summary>
    private float MeanColorDistanceV2(OpenCvSharp.Point[] contour)
    {
        Mat refMat = _playerMat, warpedMat = _warped;
        var rect = Cv2.BoundingRect(contour).Intersect(new Rect(0, 0, refMat.Cols, refMat.Rows));
        if (rect.Width <= 0 || rect.Height <= 0) return 0f;

        using var mask = new Mat(rect.Height, rect.Width, MatType.CV_8UC1, Scalar.Black);
        var local = new OpenCvSharp.Point[contour.Length];
        for (int i = 0; i < contour.Length; i++)
            local[i] = new OpenCvSharp.Point(contour[i].X - rect.X, contour[i].Y - rect.Y);
        Cv2.FillPoly(mask, new[] { local }, Scalar.White);

        using var refRoi = new Mat(refMat, rect);
        using var warpedRoi = new Mat(warpedMat, rect);

        Scalar refMean = Cv2.Mean(refRoi, mask);
        Scalar warpedMean = Cv2.Mean(warpedRoi, mask);

        double db = refMean.Val0 - warpedMean.Val0;
        double dg = refMean.Val1 - warpedMean.Val1;
        double dr = refMean.Val2 - warpedMean.Val2;
        float baseScore = (float)Math.Sqrt(db * db + dg * dg + dr * dr);

        // Convert averages to HSV to check for glare
        using var refMat1x1 = new Mat(1, 1, MatType.CV_8UC3);
        refMat1x1.Set<Vec3b>(0, 0, new Vec3b((byte)refMean.Val0, (byte)refMean.Val1, (byte)refMean.Val2));
        using var warpedMat1x1 = new Mat(1, 1, MatType.CV_8UC3);
        warpedMat1x1.Set<Vec3b>(0, 0, new Vec3b((byte)warpedMean.Val0, (byte)warpedMean.Val1, (byte)warpedMean.Val2));

        using var refHsv = new Mat();
        using var warpedHsv = new Mat();
        Cv2.CvtColor(refMat1x1, refHsv, ColorConversionCodes.BGR2HSV);
        Cv2.CvtColor(warpedMat1x1, warpedHsv, ColorConversionCodes.BGR2HSV);

        var refVec = refHsv.Get<Vec3b>(0, 0);
        var warpedVec = warpedHsv.Get<Vec3b>(0, 0);

        float hRef = refVec.Item0; // 0-180
        float vRef = refVec.Item2; // 0-255

        float hWarp = warpedVec.Item0;
        float sWarp = warpedVec.Item1; // 0-255
        float vWarp = warpedVec.Item2;

        float hueDiff = Math.Min(Math.Abs(hWarp - hRef), 180 - Math.Abs(hWarp - hRef));

        // Brighter than the map with a similar hue -> likely screen bloom or reflection.
        // Only compare hue if both colors are somewhat saturated (otherwise hue is random noise).
        bool looksLikeBloom = vWarp > vRef + 15 && sWarp > 30 && refVec.Item1 > 30 && hueDiff < 25;

        // White/warm-white glare (high brightness, low/medium saturation).
        bool looksLikeWhiteGlare = vWarp > 180 && sWarp < 80;

        // Whatever its color, a mini hides the map. Where the map is visible, only its colors are off: by
        // glare, or because the camera films vivid colors differently than they are drawn.
        // A light mini on a dark map has the same colors as glare, but it ends abruptly.
        // Measured light was taken off already, and it blurs the edge of a mini that stands in it.
        if (MapShowsThrough(contour)
            || (looksLikeBloom || looksLikeWhiteGlare) && !StandsInMeasuredLight(contour) && !HasSharpEdge(contour))
            baseScore -= 1000;

        return baseScore;
    }

    private bool StandsInMeasuredLight(OpenCvSharp.Point[] contour)
    {
        if (_measuredLight == null) return false;
        var box = Cv2.BoundingRect(contour).Intersect(new Rect(0, 0, _measuredLight.Cols, _measuredLight.Rows));
        if (box.Width <= 0 || box.Height <= 0) return false;
        using var mask = new Mat(box.Height, box.Width, MatType.CV_8UC1, Scalar.Black);
        Cv2.FillPoly(mask, new[] { Array.ConvertAll(contour, p => p - box.Location) }, Scalar.White);
        using var light = new Mat(_measuredLight, box);
        var mean = Cv2.Mean(light, mask);
        return Math.Max(mean.Val0, Math.Max(mean.Val1, mean.Val2)) >= GlareMap.WeakestReflection;
    }

    /// <summary>Tells a light mini from glare. Going outwards from the middle of the blob, the light
    /// added to the map stops within a few pixels at the edge of a mini, but fades slowly in glare.
    /// The median over all directions ignores the few sharp streaks a mirrored lamp has.</summary>
    private bool HasSharpEdge(OpenCvSharp.Point[] contour)
    {
        const int directions = 48;
        Cv2.MinEnclosingCircle(contour, out var center, out float radius);

        float AddedLight(double angle, double distance) => _addedLight.At<float>(
            Math.Clamp((int)(center.Y + Math.Sin(angle) * distance), 0, _addedLight.Rows - 1),
            Math.Clamp((int)(center.X + Math.Cos(angle) * distance), 0, _addedLight.Cols - 1));

        var steepest = new float[directions];
        for (int i = 0; i < directions; i++)
        {
            double angle = 2 * Math.PI * i / directions;
            for (double r = radius * 0.3; r < radius * 1.25; r++)
                steepest[i] = Math.Max(steepest[i], AddedLight(angle, r) - AddedLight(angle, r + EdgeWidthPx));
        }
        Array.Sort(steepest);
        return steepest[directions / 2] >= MinEdgeDrop;
    }

    /// <summary>Tells whether the map's own detail is still visible inside the blob, as it is under
    /// glare or in a wrong color, and is not under a mini.</summary>
    private bool MapShowsThrough(OpenCvSharp.Point[] contour)
    {
        var inside = new Rect(DetailShiftPx, DetailShiftPx,
            _mapDetail.Cols - 2 * DetailShiftPx, _mapDetail.Rows - 2 * DetailShiftPx);
        var box = Cv2.BoundingRect(contour).Intersect(inside);
        if (box.Width <= 0 || box.Height <= 0) return false;

        using var mask = new Mat(box.Height, box.Width, MatType.CV_32FC1, Scalar.Black);
        Cv2.FillPoly(mask, new[] { Array.ConvertAll(contour, p => p - box.Location) }, Scalar.All(1));

        using var filmed = new Mat(_filmedDetail, box);
        using var map = new Mat(_mapDetail, new Rect(box.X - DetailShiftPx, box.Y - DetailShiftPx,
            box.Width + 2 * DetailShiftPx, box.Height + 2 * DetailShiftPx));
        using var match = new Mat();
        Cv2.MatchTemplate(map, filmed, match, TemplateMatchModes.CCoeffNormed, mask);

        for (int y = 0; y < match.Rows; y++)
            for (int x = 0; x < match.Cols; x++)
                if (match.At<float>(y, x) is >= (float)MinSeeThroughMatch and <= 1.01f) // a flat area gives NaN or infinity
                    return true;
        return false;
    }

    /// <summary>Finds how much brighter the camera sees each pixel than the map is, and the fine detail
    /// of both pictures without their large light and dark areas.</summary>
    private void CompareLightAndDetail()
    {
        using var filmed = _warped.CvtColor(ColorConversionCodes.BGR2GRAY);
        using var map = _playerMat.CvtColor(ColorConversionCodes.BGR2GRAY);
        _addedLight ??= new Mat();
        Cv2.Subtract(filmed, map, _addedLight, null, (int)MatType.CV_32F);
        Cv2.GaussianBlur(_addedLight, _addedLight, new OpenCvSharp.Size(0, 0), 2);

        FineDetail(map, _mapDetail ??= new Mat());
        FineDetail(filmed, _filmedDetail ??= new Mat());
    }

    private static void FineDetail(Mat gray, Mat detail)
    {
        using var fine = new Mat();
        using var coarse = new Mat();
        gray.ConvertTo(detail, MatType.CV_32FC1);
        Cv2.GaussianBlur(detail, fine, new OpenCvSharp.Size(0, 0), 1);
        Cv2.GaussianBlur(detail, coarse, new OpenCvSharp.Size(0, 0), 6);
        Cv2.Subtract(fine, coarse, detail);
    }

    public void Dispose()
    {
        DisposeCrops();
        _arucoDict?.Dispose();
        _warped?.Dispose();
        _addedLight?.Dispose();
        _mapDetail?.Dispose();
        _filmedDetail?.Dispose();
        _measuredLight?.Dispose();
        _playerMat?.Dispose();
        _diff?.Dispose();
        _blur?.Dispose();
        _thresh?.Dispose();
        _morphed?.Dispose();
        _undistorted?.Dispose();
    }
}
