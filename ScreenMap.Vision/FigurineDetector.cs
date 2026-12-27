using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using OpenCvSharp;
using OpenCvSharp.Aruco;
using OpenCvSharp.Extensions;
using Point = OpenCvSharp.Point;
using Size = OpenCvSharp.Size;

namespace ScreenMap.Vision;

public enum DetectStatus
{
    Ok,
    NoMarkers,
    Empty
}

public sealed class FigurineDetector : IDisposable
{
    // Largest marker movement, as a fraction of the frame width, that still counts as a still camera.
    private const double StillCameraFrac = 0.003;
    // How far, in pixels, the filmed map may be shifted from the reference and still match: each filmed
    // pixel is compared with the closest color the map has within this radius.
    private const int EdgeRelaxationRadius = 4;
    // Pixels ignored along the edge of the picture, where the screen's bezel can be warped into it.
    private const int BezelPx = 10;
    // An object also takes in the pixels right around it that exceed this part of DiffThreshold.
    private const double OutlineThresholdFrac = 0.6;
    // Pixels kept clear around a fiducial, for its halo and small alignment errors.
    private const int FiducialMarginPx = 4;
    // Largest object kept, measured in grid cells. Rejects massive glare reflections.
    private const double MaxObjectCells = 4.0;
    // Taken off the score of a blob that is only light on the map, which makes it negative.
    private const float GlarePenalty = 1000;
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

    private readonly Dictionary _arucoDict = CvAruco.GetPredefinedDictionary(ArucoMarkers.DictName);
    private readonly DetectorParameters _params = ArucoMarkers.CreateDetectorParameters();

    // Buffers reused each cycle; OpenCV allocates them at the size it needs.
    private readonly Mat _undistorted = new();
    private readonly Mat _playerMat = new();
    private readonly Mat _warped = new();
    private readonly Mat _addedLight = new();
    private readonly Mat _mapDetail = new();
    private readonly Mat _filmedDetail = new();
    private readonly Mat _diff = new();
    private readonly Mat _blur = new();
    private readonly Mat _mask = new();
    private Mat _measuredLight; // null without a glare map for this camera position

    // Where the player view shows the fiducials, and half the size of the area ignored around each.
    private Dictionary<int, Point2f> _fiducials;
    private int _fiducialHalf;
    private Point2f _belowCamera;

    // Where the four markers were when all of them were last visible, and in what frame size.
    private Dictionary<int, Point2f> _lastMarkers;
    private Size _lastMarkersFrame;

    /// <summary>Min blob size in pixels — used only on the no-grid fallback (see
    /// <see cref="PixelsPerCell"/>).</summary>
    public int MinBlobAreaPx { get; set; } = 800;

    /// <summary>Detection-space pixels for one grid cell (one 2.5 cm token), or 0 when the grid
    /// scale is unknown. When set, blobs are sized in cells
    /// via <see cref="MinObjectCells"/> instead of <see cref="MinBlobAreaPx"/>.</summary>
    public float PixelsPerCell { get; set; }

    /// <summary>Returns the camera frame warped to match the reference map geometry.</summary>
    public Mat Warped => _warped;

    /// <summary>Smallest object kept and drawn, measured in grid cells. Only used when
    /// <see cref="PixelsPerCell"/> is set.</summary>
    public double MinObjectCells { get; set; } = 0.3;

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

    /// <summary>The lens distortion that is taken out of each camera frame.</summary>
    public LensModel Lens { get; set; } = LensModel.None;

    /// <summary>Size in pixels of the player screen that the camera films. Its markers are smaller,
    /// compared to the whole picture, than those of a low-resolution view, so this tells how much of
    /// the map they really cover. Empty: the same size as the reference view.</summary>
    public SizeF ScreenSize { get; set; }

    /// <summary>The grid lines drawn in the reference view, or null when it shows none.</summary>
    public GridLines? Grid { get; set; }

    /// <summary>Where the screen mirrors lamps and windows, or null when that was never measured.</summary>
    public GlareMap Glare { get; set; }

    /// <summary>Number of raw blobs found right after the diff threshold + morphology, before the
    /// size/fill gates and the score-ranked cap. The "detected" half of drawn/detected.</summary>
    public int LastContourCount { get; private set; }

    /// <summary>Total confidence energy (score * area) of all raw blobs found before filtering.
    /// Used by AutoTuner to minimize distortion.</summary>
    public double LastTotalConfidence { get; private set; }

    public DetectStatus Detect(Mat cameraFrame, Bitmap playerView, out FigurineDetection[] detections)
    {
        detections = Array.Empty<FigurineDetection>();
        if (cameraFrame == null || cameraFrame.Empty() || playerView == null) return DetectStatus.Empty;
        if (!Align(cameraFrame, playerView)) return DetectStatus.NoMarkers;

        var found = FindOutlines();
        var candidates = JudgeBlobs(found, PixelsPerCell > 0 ? AddPartsThatHideTheMap(found) : found);

        // Merge overlapping candidates (fragments of large 3D figurines).
        // By merging *after* the raw contour area/fill filters and color scoring, we preserve
        // our ability to reject stringy/diffuse glare noise, while elegantly consolidating
        // valid figurine parts (e.g. body and head) into a single overarching circle.
        while (MergeFirstOverlap(candidates)) { }

        // Rank by confidence and keep only the expected number (or the auto-guessed count).
        candidates.Sort((a, b) => b.det.Score.CompareTo(a.det.Score));
        int keep = SelectCount(candidates.ConvertAll(c => c.det.Score), ExpectedCount);

        detections = new FigurineDetection[keep];
        for (int i = 0; i < keep; i++)
        {
            var (seen, outline) = candidates[i];
            var stands = CameraPose.BasePosition(outline, new Point2f(seen.Center.X, seen.Center.Y), _belowCamera);
            detections[i] = seen with
            {
                Center = new PointF(stands.X, stands.Y),
                PictureArea = GetPictureArea(seen) // what the camera sees, which is what the picture must show
            };
        }
        return DetectStatus.Ok;
    }

    /// <summary>Warps the frame onto the player view, evens out their colors and prepares what the later
    /// steps compare. Returns false if the markers aren't found.</summary>
    private bool Align(Mat cameraFrame, Bitmap playerView)
    {
        // Lens distortion goes before anything else, so markers and map content line up with the
        // (rectilinear) reference view.
        var frame = Lens.Straighten(cameraFrame, _undistorted);
        var markers = LocateMarkers(frame);
        if (markers == null) return false;

        ReadBgr(playerView, _playerMat);
        _fiducials = WarpToView(frame, markers, playerView.Size, _warped);
        _fiducialHalf = MarkerRenderer.GetFiducialHalfExtent(playerView.Size, ScreenSize) + FiducialMarginPx;
        _belowCamera = CameraPose.PointBelowCamera(_fiducials, markers, frame.Width, Lens.GetCenter(frame.Size()));

        // Correct global color cast and brightness differences per channel
        Scalar map = Cv2.Mean(_playerMat), filmed = Cv2.Mean(_warped);
        Cv2.Add(_warped, new Scalar(map.Val0 - filmed.Val0, map.Val1 - filmed.Val1, map.Val2 - filmed.Val2), _warped);
        CompareLightAndDetail();

        // From another camera position the reflections are elsewhere, so an old glare map would only hide minis.
        var glare = Glare;
        _measuredLight?.Dispose();
        _measuredLight = glare != null && glare.IsValidFor(markers, frame.Size())
            ? glare.Render(_warped.Size()) : null;
        return true;
    }

    /// <summary>The outlines of everything whose color differs from the map.</summary>
    private Point[][] FindOutlines()
    {
        DiffFromNearbyMapColors(_warped, _playerMat, _measuredLight, _diff);
        if (Grid is { } grid) RemoveGridRemains(_diff, grid);

        // The fiducials (centered on the reference markers, wherever they are) always differ between the
        // rendered view and the camera frame. They go before the blur, which would smear them over
        // minis standing next to them. The markers align the picture, so it fits best right here and
        // little more than the fiducial itself has to go.
        MaskAround(_diff, _fiducials.Values, _fiducialHalf);

        // Low-pass before the threshold: smooths out the high-frequency appearance differences
        // between a digital map and a photo of it (bloom, screen texture, sub-pixel
        // registration), while a solid object survives.
        Cv2.GaussianBlur(_diff, _blur, new Size(11, 11), 0);

        // Fixed threshold, NOT Otsu: a physical object causes a strong local diff, while
        // map texture / registration residual stays low after brightness normalization.
        // Otsu adapts to the noise floor — it erases a clean diff and explodes on a noisy
        // one — so it is the wrong tool here.
        ThresholdDiff(DiffThreshold, _mask);
        var contours = CleanOutlines(_mask);
        LastContourCount = contours.Length;
        return CompleteOutlines(contours);
    }

    /// <summary>White where the difference to the map exceeds the threshold, except at the bezel and on the
    /// fiducials.</summary>
    private void ThresholdDiff(double threshold, Mat mask)
    {
        Cv2.Threshold(_blur, mask, threshold, 255, ThresholdTypes.Binary);
        MaskBorder(mask);
        MaskAround(mask, _fiducials.Values, _fiducialHalf); // the blur smears differences into them again
    }

    /// <summary>Joins the fragments of a mini, removes small noise and returns the outlines of the rest.
    /// Changes the mask.</summary>
    private static Point[][] CleanOutlines(Mat mask)
    {
        using var closeKernel = Ellipse(15);
        using var openKernel = Ellipse(5);
        Cv2.MorphologyEx(mask, mask, MorphTypes.Close, closeKernel);
        Cv2.MorphologyEx(mask, mask, MorphTypes.Open, openKernel);
        return OutlinesOf(mask);
    }

    /// <summary>Scores each blob and drops glare, smears and whatever has the wrong size.
    /// <paramref name="whole"/> has the blobs of <paramref name="found"/>, one to one, with the parts that
    /// were added to them. The outlines are kept to find where each mini stands once fragments are merged.</summary>
    private List<(FigurineDetection det, Point[] outline)> JudgeBlobs(Point[][] found, Point[][] whole)
    {
        double totalConf = 0;
        var candidates = new List<(FigurineDetection det, Point[] outline)>(whole.Length);
        for (int i = 0; i < whole.Length; i++)
        {
            bool extended = whole[i] != found[i];
            foreach (var contour in SplitNeighbors(whole[i]))
            {
                // Apply Convex Hull to convert half-moon/crescent shadows into solid shapes
                var hull = Cv2.ConvexHull(contour);
                Cv2.MinEnclosingCircle(hull, out var center, out float radius);
                double area = Cv2.ContourArea(hull);
                double fill = radius > 0 ? area / (Math.PI * radius * radius) : 0;

                // Added parts look like the map, so they say nothing about how sure the find is, and a white one
                // would pass for glare. Then the part that was found by its color decides, also about the size.
                var judged = hull;
                float judgedRadius = radius;
                if (extended)
                {
                    judged = Cv2.ConvexHull(found[i]);
                    Cv2.MinEnclosingCircle(judged, out _, out judgedRadius);
                }
                float score = ScoreBlob(judged);
                if (extended && MapShowsThrough(hull)) score -= GlarePenalty;
                totalConf += Math.Abs(score) * area;

                string dropReason =
                    // However few blobs there are, glare must go.
                    score < 0 ? "Glare"
                    // A solid token fills its enclosing circle, glare and registration artifacts do not.
                    : fill < MinFillRatio ? "LowFill"
                    : !IsBigEnough(hull, radius) ? "TooSmall"
                    : PixelsPerCell > 0 && 2.0 * judgedRadius / PixelsPerCell > MaxObjectCells ? "TooLarge"
                    : null;
                if (radius > 5)
                {
                    double cells = PixelsPerCell > 0 ? 2.0 * radius / PixelsPerCell : 0;
                    Console.Error.WriteLine($"    [Diag] Blob at {center.X:F0},{center.Y:F0} | radius={radius:F1} (cells={cells:F2}) | fill={fill:F2} | score={score:F0} | action={dropReason ?? "Kept"}");
                }
                if (dropReason == null)
                    candidates.Add((new FigurineDetection(new PointF(center.X, center.Y), radius, score), hull));
            }
        }
        LastTotalConfidence = totalConf;
        return candidates;
    }

    /// <summary>Joins the first two candidates that overlap into one. Returns false if none do.</summary>
    private static bool MergeFirstOverlap(List<(FigurineDetection det, Point[] outline)> candidates)
    {
        for (int i = 0; i < candidates.Count; i++)
            for (int j = i + 1; j < candidates.Count; j++)
            {
                var (d1, outline1) = candidates[i];
                var (d2, outline2) = candidates[j];
                float dx = d1.Center.X - d2.Center.X;
                float dy = d1.Center.Y - d2.Center.Y;
                float dist = (float)Math.Sqrt(dx * dx + dy * dy);

                // Merge if distance is < 85% of combined radii.
                // This easily merges fragments of the same 3D figurine, but keeps
                // adjacent separate player tokens (bases touching) distinct.
                if (dist >= (d1.Radius + d2.Radius) * 0.85f) continue;

                // The smallest circle around both.
                FigurineDetection merged;
                if (dist + d2.Radius <= d1.Radius) merged = d1;
                else if (dist + d1.Radius <= d2.Radius) merged = d2;
                else
                {
                    float radius = (dist + d1.Radius + d2.Radius) / 2f;
                    float t = (radius - d1.Radius) / dist;
                    merged = new FigurineDetection(new PointF(d1.Center.X + t * -dx, d1.Center.Y + t * -dy), radius);
                }
                // It inherits the highest confidence score among its fragments.
                candidates[i] = (merged with { Score = Math.Max(d1.Score, d2.Score) }, outline1.Concat(outline2).ToArray());
                candidates.RemoveAt(j);
                return true;
            }
        return false;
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
    private static RectangleF GetPictureArea(FigurineDetection seenAt)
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

    /// <summary>How much of a mini clears the threshold depends on the map under it, so its position
    /// would jump from map to map. This adds the weaker differences right around each blob that is
    /// already big enough to be a mini; weak differences elsewhere (glare, map texture) stay out.</summary>
    private Point[][] CompleteOutlines(Point[][] contours)
    {
        var minis = Array.FindAll(contours, c =>
        {
            var hull = Cv2.ConvexHull(c);
            Cv2.MinEnclosingCircle(hull, out _, out float radius);
            // Measured light hides the pale parts of a mini, and a marker the part that leans over it, so
            // less of it may be seen at first. The completed outline still has to be big enough.
            bool partlySeen = StandsInMeasuredLight(hull) || TouchesMarker(hull);
            float seen = partlySeen ? radius / PartlySeenSizeFrac : radius;
            return IsBigEnough(hull, seen) && ScoreBlob(hull) >= 0;
        });
        if (minis.Length == 0) return minis;

        using var found = new Mat(_blur.Rows, _blur.Cols, MatType.CV_8UC1, Scalar.Black);
        Cv2.FillPoly(found, minis, Scalar.White);
        int reach = PixelsPerCell > 0 ? Math.Max(5, (int)(PixelsPerCell * 0.35f)) : 15;
        using var reachKernel = Ellipse(2 * reach + 1);
        using var nearby = new Mat();
        Cv2.Dilate(found, nearby, reachKernel);

        using var faint = new Mat();
        ThresholdDiff(DiffThreshold * OutlineThresholdFrac, faint);
        Cv2.BitwiseAnd(faint, nearby, faint);
        Cv2.BitwiseOr(found, faint, found);
        return CleanOutlines(found);
    }

    /// <summary>Parts of a mini can have the same color as the map under them, like a white mini on a pale
    /// floor. They still hide the map's detail, so this adds the places right beside each blob where that
    /// detail is missing. It only completes blobs and never adds new ones: the result matches
    /// <paramref name="minis"/> one to one, with the same array for a blob that was already whole.</summary>
    private Point[][] AddPartsThatHideTheMap(Point[][] minis)
    {
        int reach = (int)(HiddenReachCells * PixelsPerCell);
        // Narrower strips are only the rim that the comparison window adds around a mini.
        int smallest = Math.Max(7, (int)(0.4f * PixelsPerCell)) | 1;
        using var partKernel = Ellipse(smallest);
        using var touchKernel = Ellipse(9);
        var result = new OpenCvSharp.Point[minis.Length][];
        for (int i = 0; i < minis.Length; i++)
        {
            result[i] = minis[i];
            var box = Cv2.BoundingRect(minis[i]);
            box.Inflate(reach, reach);
            // The bezel around the picture hides nothing, but it does not match the map either.
            box = box.Intersect(new Rect(BezelPx, BezelPx, _warped.Cols - 2 * BezelPx, _warped.Rows - 2 * BezelPx));
            if (box.Width <= 0 || box.Height <= 0) continue;

            using var hidden = HiddenMap(box);
            // The view and the screen can show the fiducials in different sizes.
            MaskAround(hidden, _fiducials.Values.Select(c => new Point2f(c.X - box.X, c.Y - box.Y)),
                _fiducialHalf + HiddenMapWindowPx / 2);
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

            using var whole = ShapeMask(minis[i], box);
            using var touching = new Mat();
            Cv2.Dilate(whole, touching, touchKernel);
            Cv2.FindContours(hidden, out var parts, out _, RetrievalModes.External, ContourApproximationModes.ApproxNone);
            var added = Array.FindAll(parts, part => Array.Exists(part, p => touching.At<byte>(p.Y, p.X) != 0));
            if (added.Length == 0) continue;

            Cv2.FillPoly(whole, added, Scalar.White);
            Cv2.MorphologyEx(whole, whole, MorphTypes.Close, touchKernel);
            result[i] = Array.ConvertAll(Largest(OutlinesOf(whole)), p => p + box.Location);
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
    private static Mat DistanceTo(Point[][] shapes, Rect box)
    {
        var distance = new Mat(box.Height, box.Width, MatType.CV_32FC1, new Scalar(float.MaxValue));
        using var outside = new Mat(box.Height, box.Width, MatType.CV_8UC1, Scalar.White);
        foreach (var shape in shapes)
            Fill(outside, shape, box, Scalar.Black);
        if (Cv2.CountNonZero(outside) < box.Width * box.Height)
            Cv2.DistanceTransform(outside, distance, DistanceTypes.L2, DistanceTransformMasks.Precise);
        return distance;
    }

    /// <summary>White where the map has detail that the camera does not see.</summary>
    private Mat HiddenMap(Rect box)
    {
        // Around the box there is room for the comparison window, and around that for the shifts.
        const int window = HiddenMapWindowPx / 2, shift = DetailShiftPx, margin = window + shift;
        using var filmedPadded = new Mat();
        using var mapPadded = new Mat();
        Cv2.CopyMakeBorder(_filmedDetail, filmedPadded, margin, margin, margin, margin, BorderTypes.Replicate);
        Cv2.CopyMakeBorder(_mapDetail, mapPadded, margin, margin, margin, margin, BorderTypes.Replicate);
        var withWindow = new Rect(box.X + shift, box.Y + shift, box.Width + 2 * window, box.Height + 2 * window);
        using var filmed = new Mat(filmedPadded, withWindow);
        using var map = new Mat(mapPadded, new Rect(box.X, box.Y, box.Width + 2 * margin, box.Height + 2 * margin));

        static Mat MeanProduct(Mat a, Mat b)
        {
            using var product = new Mat();
            Cv2.Multiply(a, b, product);
            var mean = new Mat();
            Cv2.BoxFilter(product, mean, MatType.CV_32F, new Size(HiddenMapWindowPx, HiddenMapWindowPx));
            return mean;
        }

        var inner = new Rect(window, window, box.Width, box.Height);
        using var filmedEnergyAround = MeanProduct(filmed, filmed);
        using var filmedEnergy = new Mat(filmedEnergyAround, inner);
        using var mapEnergy = MeanProduct(map, map);
        using var best = new Mat(box.Height, box.Width, MatType.CV_32FC1, new Scalar(-1));
        using var scale = new Mat();
        for (int dy = -shift; dy <= shift; dy++)
            for (int dx = -shift; dx <= shift; dx++)
            {
                if (dx * dx + dy * dy > shift * shift + 1) continue;
                using var shifted = new Mat(mapPadded, withWindow + new Point(dx, dy));
                using var shiftedEnergy = new Mat(mapEnergy, new Rect(margin + dx, margin + dy, box.Width, box.Height));
                using var common = MeanProduct(filmed, shifted);
                using var match = new Mat(common, inner);
                Cv2.Multiply(filmedEnergy, shiftedEnergy, scale);
                Cv2.Sqrt(scale, scale);
                Cv2.Max(scale, new Scalar(1), scale); // both nearly flat: no match either way
                Cv2.Divide(match, scale, match);
                Cv2.Max(best, match, best);
            }

        var hidden = new Mat();
        Cv2.Compare(best, new Scalar(MaxHiddenMatch), hidden, CmpType.LT);
        using var hasDetail = new Mat();
        using var mapEnergyInner = new Mat(mapEnergy, new Rect(margin, margin, box.Width, box.Height));
        Cv2.Compare(mapEnergyInner, new Scalar(MinMapDetail * MinMapDetail), hasDetail, CmpType.GE);
        Cv2.BitwiseAnd(hidden, hasDetail, hidden);
        return hidden;
    }

    private bool TouchesMarker(Point[] hull)
    {
        const int gap = 5; // the blur wears away the edge along the ignored area
        var box = Cv2.BoundingRect(hull);
        int half = _fiducialHalf + gap;
        return _fiducials.Values.Any(c => box.IntersectsWith(new Rect((int)c.X - half, (int)c.Y - half, 2 * half, 2 * half)));
    }

    private bool IsBigEnough(Point[] hull, float radius) => PixelsPerCell > 0
        ? 2.0 * radius / PixelsPerCell >= MinObjectCells
        : Cv2.ContourArea(hull) >= MinBlobAreaPx;

    /// <summary>Cuts a blob made of several touching minis into one contour per mini. Needs the grid
    /// scale: a cut is made only between two bodies that are each mini-sized and joined by a clearly
    /// narrower neck, so a single large mini stays whole.</summary>
    private List<Point[]> SplitNeighbors(Point[] contour)
    {
        var whole = new List<Point[]> { contour };
        var box = Cv2.BoundingRect(contour);
        if (PixelsPerCell <= 0 || Math.Max(box.Width, box.Height) < 1.3 * PixelsPerCell) return whole;

        box.Inflate(1, 1); // background on every side, so distances at the box edge are right
        using var blob = ShapeMask(contour, box);
        using var depth = new Mat(); // distance of each pixel to the outline
        Cv2.DistanceTransform(blob, depth, DistanceTypes.L2, DistanceTransformMasks.Precise);
        var bodies = FindBodies(depth);
        if (bodies.Count < 2) return whole;

        var result = new List<Point[]>(bodies.Count);
        for (int b = 0; b < bodies.Count; b++)
        {
            using var part = new Mat(blob.Rows, blob.Cols, MatType.CV_8UC1, Scalar.Black);
            for (int y = 0; y < blob.Rows; y++)
                for (int x = 0; x < blob.Cols; x++)
                    if (blob.At<byte>(y, x) != 0 && NearestBody(bodies, x, y) == b)
                        part.Set(y, x, (byte)255);
            if (Largest(OutlinesOf(part)) is { } piece)
                result.Add(Array.ConvertAll(piece, p => p + box.Location));
        }
        return result;
    }

    /// <summary>Centers and inner radii of the mini-sized bodies in a blob's distance map.</summary>
    private List<(Point center, float radius)> FindBodies(Mat depth)
    {
        var bodies = new List<(Point center, float radius)>();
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

    private static bool HasNeckBetween(Mat depth, Point a, float radiusA, Point b, float radiusB)
    {
        int steps = Math.Max(1, (int)a.DistanceTo(b));
        float neck = float.MaxValue;
        for (int i = 0; i <= steps; i++)
            neck = Math.Min(neck, depth.At<float>(a.Y + (b.Y - a.Y) * i / steps, a.X + (b.X - a.X) * i / steps));
        return neck < 0.75f * Math.Min(radiusA, radiusB);
    }

    private static int NearestBody(List<(Point center, float radius)> bodies, int x, int y)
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

        using var refBgr = new Mat();
        ReadBgr(referenceView, refBgr);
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

        using var scratch = new Mat();
        markers = DetectMarkerCenters(Lens.Straighten(markerFrame, scratch));
        if (markers.Count < ArucoMarkers.MarkerCount) return null;
        var warped = new Mat();
        WarpToView(Lens.Straighten(frame, scratch), markers, viewSize, warped);
        return warped;
    }

    /// <summary>Warps the frame so its fiducials land on the REFERENCE's fiducials, and returns where those are.
    /// Mapping marker centers to the reference's mathematical marker centers (not the image corners) aligns the
    /// map content even though the filmed screen and the reference are rendered at different resolutions
    /// (fiducials sit at the same fraction).</summary>
    private static Dictionary<int, Point2f> WarpToView(Mat frame, Dictionary<int, Point2f> markers,
        System.Drawing.Size viewSize, Mat warped)
    {
        var fiducials = MarkerRenderer.GetFiducialCenters(viewSize);
        using var h = CameraPose.Homography(markers, fiducials);
        Cv2.WarpPerspective(frame, warped, h, new Size(viewSize.Width, viewSize.Height));
        return fiducials;
    }

    /// <summary>Copies the picture into the Mat, without its alpha channel if it has one.</summary>
    private static void ReadBgr(Bitmap picture, Mat bgr)
    {
        using var mat = BitmapConverter.ToMat(picture);
        if (mat.Channels() == 4) Cv2.CvtColor(mat, bgr, ColorConversionCodes.BGRA2BGR);
        else mat.CopyTo(bgr);
    }

    /// <summary>For each filmed pixel, the difference (largest of B, G, R) to the most similar map
    /// color within <see cref="EdgeRelaxationRadius"/>. It must be a color the map really has there: allowing
    /// the range between the darkest and brightest one instead accepts nearly any color over
    /// lettering, which hides the parts of a mini that stand on it. <paramref name="light"/>, if any,
    /// is the light reflections add: a pixel brighter than the map by up to that much is still map.</summary>
    private static void DiffFromNearbyMapColors(Mat filmed, Mat map, Mat light, Mat diff)
    {
        const int radius = EdgeRelaxationRadius;
        using var padded = new Mat();
        Cv2.CopyMakeBorder(map, padded, radius, radius, radius, radius, BorderTypes.Replicate);
        var filmedChannels = Cv2.Split(filmed);
        var mapChannels = Cv2.Split(padded);
        var lightChannels = light == null ? null : Cv2.Split(light);
        using var largest = new Mat();
        using var channelDiff = new Mat();
        using var darker = new Mat();
        diff.Create(map.Size(), MatType.CV_8UC1);
        diff.SetTo(Scalar.White);
        for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (dx * dx + dy * dy > radius * radius + 1) continue;
                for (int c = 0; c < 3; c++)
                {
                    var result = c == 0 ? largest : channelDiff;
                    using var shifted = new Mat(mapChannels[c], new Rect(radius + dx, radius + dy, map.Cols, map.Rows));
                    if (light == null) Cv2.Absdiff(filmedChannels[c], shifted, result);
                    else
                    {
                        Cv2.Subtract(filmedChannels[c], shifted, result); // zero where the map is brighter
                        Cv2.Subtract(result, lightChannels[c], result);
                        Cv2.Subtract(shifted, filmedChannels[c], darker);
                        Cv2.Max(result, darker, result);
                    }
                    if (c > 0) Cv2.Max(largest, channelDiff, largest);
                }
                Cv2.Min(diff, largest, diff);
            }
        foreach (var channel in filmedChannels.Concat(mapChannels).Concat(lightChannels ?? Array.Empty<Mat>()))
            channel.Dispose();
    }

    /// <summary>The camera blurs the grid lines into the map colors beside them, so along strong lines some
    /// difference always remains. It would join minis to each other and to walls. This removes whatever is
    /// not much wider than a line, but only along the lines: elsewhere a mini can have such narrow parts.</summary>
    private static void RemoveGridRemains(Mat diff, GridLines grid)
    {
        if (grid.StepX <= 0 || grid.StepY <= 0) return;
        int widest = ((int)Math.Ceiling(grid.Width) + 3) | 1;
        using var kernel = Ellipse(widest);
        using var withoutLines = new Mat();
        Cv2.MorphologyEx(diff, withoutLines, MorphTypes.Open, kernel);

        using var besideLines = new Mat(diff.Rows, diff.Cols, MatType.CV_8UC1, Scalar.Black);
        float reach = grid.Width / 2 + GridBlurPx;
        for (float x = grid.X; x < diff.Cols + reach; x += grid.StepX)
            Cv2.Rectangle(besideLines, new Point(x - reach, 0), new Point(x + reach, diff.Rows), Scalar.White, -1);
        for (float y = grid.Y; y < diff.Rows + reach; y += grid.StepY)
            Cv2.Rectangle(besideLines, new Point(0, y - reach), new Point(diff.Cols, y + reach), Scalar.White, -1);
        withoutLines.CopyTo(diff, besideLines);
    }

    /// <summary>Blackens the edge of the picture. The map continues beyond the markers, so only a narrow
    /// margin goes.</summary>
    private static void MaskBorder(Mat mask)
    {
        int w = mask.Cols, h = mask.Rows;
        Cv2.Rectangle(mask, new Rect(0, 0, w, BezelPx), Scalar.Black, -1);
        Cv2.Rectangle(mask, new Rect(0, h - BezelPx, w, BezelPx), Scalar.Black, -1);
        Cv2.Rectangle(mask, new Rect(0, 0, BezelPx, h), Scalar.Black, -1);
        Cv2.Rectangle(mask, new Rect(w - BezelPx, 0, BezelPx, h), Scalar.Black, -1);
    }

    private static void MaskAround(Mat mask, IEnumerable<Point2f> centers, int half)
    {
        foreach (var c in centers)
        {
            var rect = new Rect((int)c.X - half, (int)c.Y - half, half * 2, half * 2)
                .Intersect(new Rect(0, 0, mask.Cols, mask.Rows));
            if (rect.Width > 0 && rect.Height > 0) Cv2.Rectangle(mask, rect, Scalar.Black, -1);
        }
    }

    internal static Mat Ellipse(int size) =>
        Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(size, size));

    private static Point[][] OutlinesOf(Mat mask)
    {
        Cv2.FindContours(mask, out var outlines, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        return outlines;
    }

    private static Point[] Largest(Point[][] outlines) => outlines.MaxBy(o => Cv2.ContourArea(o));

    /// <summary>A mask the size of the box: white inside the shape, black elsewhere.</summary>
    private static Mat ShapeMask(Point[] shape, Rect box)
    {
        var mask = new Mat(box.Height, box.Width, MatType.CV_8UC1, Scalar.Black);
        Fill(mask, shape, box, Scalar.White);
        return mask;
    }

    private static void Fill(Mat mask, Point[] shape, Rect box, Scalar color) =>
        Cv2.FillPoly(mask, new[] { shape }, color, offset: new Point(-box.X, -box.Y));

    /// <summary>How much the average color inside the contour differs from the map's (length of the BGR
    /// difference). Negative when the blob is only glare or the map in a wrong color, not an object.</summary>
    private float ScoreBlob(Point[] contour)
    {
        var box = Cv2.BoundingRect(contour).Intersect(new Rect(0, 0, _playerMat.Cols, _playerMat.Rows));
        if (box.Width <= 0 || box.Height <= 0) return 0f;

        using var mask = ShapeMask(contour, box);
        using var mapInBox = new Mat(_playerMat, box);
        using var filmedInBox = new Mat(_warped, box);
        var map = Cv2.Mean(mapInBox, mask);
        var filmed = Cv2.Mean(filmedInBox, mask);
        double db = map.Val0 - filmed.Val0;
        double dg = map.Val1 - filmed.Val1;
        double dr = map.Val2 - filmed.Val2;
        float score = (float)Math.Sqrt(db * db + dg * dg + dr * dr);

        // Whatever its color, a mini hides the map. Where the map is visible, only its colors are off: by
        // glare, or because the camera films vivid colors differently than they are drawn.
        // A light mini on a dark map has the same colors as glare, but it ends abruptly.
        // Measured light was taken off already, and it blurs the edge of a mini that stands in it.
        bool isGlare = HasGlareColors(map, filmed) && !StandsInMeasuredLight(contour) && !HasSharpEdge(contour);
        return isGlare || MapShowsThrough(contour) ? score - GlarePenalty : score;
    }

    private static bool HasGlareColors(Scalar mapColor, Scalar filmedColor)
    {
        var map = ToHsv(mapColor);
        var filmed = ToHsv(filmedColor);
        int hueDiff = Math.Abs(filmed.Item0 - map.Item0); // hue: 0-180, the rest 0-255
        hueDiff = Math.Min(hueDiff, 180 - hueDiff);

        // Brighter than the map with a similar hue -> likely screen bloom or reflection.
        // Only compare hue if both colors are somewhat saturated (otherwise hue is random noise).
        bool looksLikeBloom = filmed.Item2 > map.Item2 + 15 && filmed.Item1 > 30 && map.Item1 > 30 && hueDiff < 25;

        // White/warm-white glare (high brightness, low/medium saturation).
        bool looksLikeWhiteGlare = filmed.Item2 > 180 && filmed.Item1 < 80;
        return looksLikeBloom || looksLikeWhiteGlare;
    }

    private static Vec3b ToHsv(Scalar bgr)
    {
        using var pixel = new Mat(1, 1, MatType.CV_8UC3, new Scalar((byte)bgr.Val0, (byte)bgr.Val1, (byte)bgr.Val2));
        using var hsv = new Mat();
        Cv2.CvtColor(pixel, hsv, ColorConversionCodes.BGR2HSV);
        return hsv.Get<Vec3b>(0, 0);
    }

    private bool StandsInMeasuredLight(Point[] contour)
    {
        if (_measuredLight == null) return false;
        var box = Cv2.BoundingRect(contour).Intersect(new Rect(0, 0, _measuredLight.Cols, _measuredLight.Rows));
        if (box.Width <= 0 || box.Height <= 0) return false;
        using var mask = ShapeMask(contour, box);
        using var light = new Mat(_measuredLight, box);
        var mean = Cv2.Mean(light, mask);
        return Math.Max(mean.Val0, Math.Max(mean.Val1, mean.Val2)) >= GlareMap.WeakestReflection;
    }

    /// <summary>Tells a light mini from glare. Going outwards from the middle of the blob, the light
    /// added to the map stops within a few pixels at the edge of a mini, but fades slowly in glare.
    /// The median over all directions ignores the few sharp streaks a mirrored lamp has.</summary>
    private bool HasSharpEdge(Point[] contour)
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
    private bool MapShowsThrough(Point[] contour)
    {
        var inside = new Rect(DetailShiftPx, DetailShiftPx,
            _mapDetail.Cols - 2 * DetailShiftPx, _mapDetail.Rows - 2 * DetailShiftPx);
        var box = Cv2.BoundingRect(contour).Intersect(inside);
        if (box.Width <= 0 || box.Height <= 0) return false;

        using var mask = ShapeMask(contour, box);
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
        Cv2.Subtract(filmed, map, _addedLight, null, (int)MatType.CV_32F);
        Cv2.GaussianBlur(_addedLight, _addedLight, new Size(0, 0), 2);

        FineDetail(map, _mapDetail);
        FineDetail(filmed, _filmedDetail);
    }

    private static void FineDetail(Mat gray, Mat detail)
    {
        using var fine = new Mat();
        using var coarse = new Mat();
        gray.ConvertTo(detail, MatType.CV_32FC1);
        Cv2.GaussianBlur(detail, fine, new Size(0, 0), 1);
        Cv2.GaussianBlur(detail, coarse, new Size(0, 0), 6);
        Cv2.Subtract(fine, coarse, detail);
    }

    public void Dispose()
    {
        _arucoDict.Dispose();
        _measuredLight?.Dispose();
        foreach (var mat in new[] { _undistorted, _playerMat, _warped, _addedLight, _mapDetail, _filmedDetail, _diff, _blur, _mask })
            mat.Dispose();
    }
}
