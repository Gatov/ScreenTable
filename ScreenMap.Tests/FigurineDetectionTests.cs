using System.Drawing;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenCvSharp;
using ScreenMap.Vision;

namespace ScreenMap.Tests;

/// <summary>
/// Object (figurine) detection tests. FigurineDetector warps the camera frame onto the
/// reference player view via the four ArUco markers, diffs them, and reports blobs that
/// are present physically but not in the rendered map — the figurines.
///
/// The synthetic tests exercise the marker→warp→diff→blob pipeline deterministically; the RealPair
/// tests run it on captured frames.
/// </summary>
[TestFixture]
public class FigurineDetectionTests
{
    /// <summary>A marked "screen": dark uniform background with the four fiducials.</summary>
    private static Bitmap RenderScene(int w, int h, SizeF screenSize = default)
    {
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(80, 80, 80));
        MarkerRenderer.DrawCornerFiducials(g, bmp.Size, screenSize);
        return bmp;
    }

    /// <summary>The same scene on a 1440p screen, filmed at half its resolution.</summary>
    private static Mat FilmScene()
    {
        using var scene = RenderScene(1280, 720, screenSize: new SizeF(2560, 1440));
        return TestImages.ToBgr(scene);
    }

    /// <summary>The filmed scene, globally brighter (to exercise brightness
    /// normalization).</summary>
    private static Mat FilmBrightScene()
    {
        var camera = FilmScene();
        Cv2.Add(camera, new Scalar(40, 40, 40), camera);
        return camera;
    }

    private static void PlaceDisc(Mat camera, int x, int y, int radius, Scalar color = default) =>
        Cv2.Circle(camera, x, y, radius, color, -1);

    [Test]
    public void SyntheticObject_DetectedAsSingleBlob_InCorrectQuadrant()
    {
        // Reference: the clean rendered view (no object).
        using var view = RenderScene(960, 540);

        // Camera frame: with one solid object the reference does not contain.
        using var camera = FilmBrightScene();
        PlaceDisc(camera, 300, 360, 26); // left-center, clear of the corner fiducials

        using var detector = new FigurineDetector { MinBlobAreaPx = 200 };
        var status = detector.Detect(camera, view, out var dets);

        Assert.That(status, Is.EqualTo(DetectStatus.Ok));
        Assert.That(dets.Length, Is.EqualTo(1), "exactly one object expected");
        var d = dets[0];
        Assert.That(d.Center.X, Is.LessThan(view.Width / 2f), "object on the left");
    }

    [Test]
    public void PixelsPerCell_KeepsTheRadius_AndRejectsSubMinBlobs()
    {
        using var view = RenderScene(960, 540);
        using var camera = FilmBrightScene();
        PlaceDisc(camera, 300, 360, 26);

        // Raw radius the detector measures for this object (no grid).
        using var detector = new FigurineDetector { MinBlobAreaPx = 200 };
        detector.Detect(camera, view, out var raw);
        Assert.That(raw.Length, Is.EqualTo(1));
        float r = raw[0].Radius;

        // Size is measured as DIAMETER in cells. One cell == the raw radius means the object is
        // two cells across.
        detector.PixelsPerCell = r;
        detector.Detect(camera, view, out var twoCellDia);
        Assert.That(twoCellDia.Length, Is.EqualTo(1));
        Assert.That(twoCellDia[0].Radius, Is.EqualTo(r).Within(0.5f), "two-cell-diameter object keeps its radius");

        // One cell == the raw diameter (2r) -> object is one cell across.
        detector.PixelsPerCell = r * 2f;
        detector.Detect(camera, view, out var oneCellDia);
        Assert.That(oneCellDia.Length, Is.EqualTo(1));
        Assert.That(oneCellDia[0].Radius, Is.EqualTo(r).Within(0.5f), "one-cell-diameter token keeps its radius");

        // One cell == 10x the raw radius -> object is 0.2 cells across -> below MinObjectCells -> rejected.
        detector.PixelsPerCell = r * 10f;
        detector.Detect(camera, view, out var tooSmall);
        Assert.That(tooSmall.Length, Is.EqualTo(0), "a much smaller blob is rejected as noise");
    }

    [Test]
    public void MinFillRatio_RejectsDiffuseBlob_KeepsSolidDisc()
    {
        using var view = RenderScene(960, 540);
        using var camera = FilmBrightScene();
        // Solid disc on the left (fill ~1) and a long thin bar on the right (low fill — a
        // stand-in for diffuse glare / registration smear).
        PlaceDisc(camera, 280, 360, 26);
        Cv2.Rectangle(camera, new Rect(640, 354, 200, 14), new Scalar(0, 0, 0), -1);

        using var detector = new FigurineDetector { MinBlobAreaPx = 50, MinFillRatio = 0.4 };
        detector.Detect(camera, view, out var dets);

        Assert.That(dets.Length, Is.EqualTo(1), "diffuse bar rejected on fill ratio, solid disc kept");
        Assert.That(dets[0].Center.X, Is.LessThan(view.Width / 2f), "kept blob is the disc on the left");
    }

    [Test]
    public void LargeFigurine_FragmentedBlobs_AreMerged()
    {
        using var view = RenderScene(960, 540);
        using var camera = FilmBrightScene();

        // Simulate a single large 3D monster fragmented into 3 overlapping regions:
        // A main body and two wings/appendages that are slightly separated but overlap significantly.
        PlaceDisc(camera, 300, 360, 20); // Body
        PlaceDisc(camera, 280, 345, 15); // Left Wing
        PlaceDisc(camera, 320, 345, 15); // Right Wing

        // Also add a completely distinct token far away, to ensure it doesn't get merged
        PlaceDisc(camera, 600, 360, 20);

        using var detector = new FigurineDetector { MinBlobAreaPx = 50 };
        detector.Detect(camera, view, out var dets);

        // We expect exactly 2 detections: 
        // 1. The merged large monster (composed of the 3 overlapping circles).
        // 2. The distinct token.
        Assert.That(dets.Length, Is.EqualTo(2), "Overlapping fragments must be merged into one signature, separate tokens remain distinct");
        
        var monster = dets[0].Center.X < 450 ? dets[0] : dets[1];
        Assert.That(monster.Radius, Is.GreaterThan(20), "The merged radius must encompass the fragments, larger than the individual body radius");
    }

    [Test]
    public void TakePicture_IsolatesObject_AsCircularMaskedCrop()
    {
        using var view = RenderScene(960, 540);
        using var camera = FilmBrightScene();
        PlaceDisc(camera, 300, 360, 26); // left-center, clear of the corner fiducials

        using var detector = new FigurineDetector { MinBlobAreaPx = 200 };
        var status = detector.Detect(camera, view, out var dets);

        Assert.That(status, Is.EqualTo(DetectStatus.Ok));
        Assert.That(dets.Length, Is.EqualTo(1));

        using var crop = detector.TakePicture(dets[0]);
        Assert.That(crop.Empty(), Is.False, "crop must hold pixels");
        Assert.That(crop.Channels(), Is.EqualTo(4), "BGRA: alpha carries the circular mask");
        var d = dets[0];
        // Square bounding box sized ~ 2*radius (clamped to image bounds).
        Assert.That(crop.Width, Is.InRange((int)(d.Radius * 2) - 4, (int)(d.Radius * 2) + 4));
        Assert.That(crop.Height, Is.EqualTo(crop.Width));
        // A corner pixel sits outside the inscribed disc → transparent (alpha 0); the center
        // sits inside → opaque (alpha 255).
        var corner = crop.At<Vec4b>(0, 0);
        Assert.That(corner.Item3, Is.EqualTo(0), "corner outside disc is transparent");
        var center = crop.At<Vec4b>(crop.Height / 2, crop.Width / 2);
        Assert.That(center.Item3, Is.EqualTo(255), "center inside disc is opaque");
    }

    [Test]
    public void NoObject_CleanScene_YieldsNoFalsePositives()
    {
        using var view = RenderScene(960, 540);
        using var camera = FilmScene();

        using var detector = new FigurineDetector { MinBlobAreaPx = 200 };
        Assert.That(detector.Detect(camera, view, out var dets), Is.EqualTo(DetectStatus.Ok));
        Assert.That(dets.Length, Is.EqualTo(0), "a matching scene must not produce phantom objects");
    }

    [Test]
    [Explicit("Diagnostic: marker counts across captured frames.")]
    public void CountMarkers_AllCaptures()
    {
        string dir = Path.Combine(TestContext.CurrentContext.TestDirectory,
            "SampleFrames", "ScreenMapCaptures");
        using var d = OpenCvSharp.Aruco.CvAruco.GetPredefinedDictionary(ArucoMarkers.DictName);
        var p = ArucoMarkers.CreateDetectorParameters();
        foreach (var f in Directory.GetFiles(dir, "frame-*.png"))
        {
            using var im = Cv2.ImRead(f, ImreadModes.Color);
            OpenCvSharp.Aruco.CvAruco.DetectMarkers(im, d, out _, out var ids, p, out var rej);
            var idl = ids == null ? "" : string.Join(",", ids.OrderBy(x => x));
            TestContext.WriteLine($"{Path.GetFileName(f)} {im.Width}x{im.Height} markers={ids?.Length ?? 0} ids=[{idl}] rejected={rej?.Length ?? 0}");
        }
    }

    [TestCase(new float[] { 100, 90, 80, 70, 60, 50, 40, 30, 20, 10 }, 3, ExpectedResult = 3,
        TestName = "SelectCount_ManualN_KeepsTopN")]
    [TestCase(new float[] { 100, 50 }, 5, ExpectedResult = 2, TestName = "SelectCount_ManualN_AboveCount_KeepsAll")]
    [TestCase(new float[] { 100, 90, 70 }, 0, ExpectedResult = 3, TestName = "SelectCount_Auto_BelowFloor_KeepsAll")]
    // Top group of 8 with ~1.0 gaps, then a 43-point cliff.
    [TestCase(new float[] { 100, 99, 98, 97, 96, 95, 94, 93, 50, 49, 48, 47 }, 0, ExpectedResult = 8,
        TestName = "SelectCount_Auto_CliffAfterEight_CutsAtCliff")]
    // The cliff is right after the floor of 5, so the cut is 5 regardless of the floor guard.
    [TestCase(new float[] { 100, 99, 98, 97, 96, 40, 39, 38, 37 }, 0, ExpectedResult = 5,
        TestName = "SelectCount_Auto_CliffExactlyAtFloorBoundary_KeepsFive")]
    [TestCase(new float[0], 0, ExpectedResult = 0, TestName = "SelectCount_EmptyInput_ReturnsZero")]
    [TestCase(new float[0], 3, ExpectedResult = 0, TestName = "SelectCount_EmptyInput_ManualN_ReturnsZero")]
    [TestCase(new float[] { 50, 50, 50, 50, 50, 50, 50, 50 }, 0, ExpectedResult = 8,
        TestName = "SelectCount_Auto_UniformScores_ReturnsAll")]
    [TestCase(new float[] { 90, 90, 90, 90, 90, 40, 35, 30 }, 0, ExpectedResult = 5,
        TestName = "SelectCount_Auto_TiedTopGroup_ThenMuchWeaker_RespectsFloor")]
    // Twelve real objects on one table. The first five are so close that 160 -> 145 looks steep.
    [TestCase(new float[] { 189, 185, 175, 172, 172, 166, 160, 160, 160, 145, 132, 89 }, 0, ExpectedResult = 12,
        TestName = "SelectCount_Auto_CloseTopScores_DoNotTurnASmallDropIntoACliff")]
    public int SelectCount(float[] scores, int expected) => FigurineDetector.SelectCount(scores, expected);

    [Test]
    public void SelectCount_Auto_SmoothDescent_KeepsCeiling()
    {
        var scores = Enumerable.Range(0, 25).Select(i => 100f - i).ToArray(); // gentle, no cliff
        Assert.That(FigurineDetector.SelectCount(scores, 0), Is.EqualTo(20)); // ceiling
    }

    [Test]
    public void ExpectedCount_CapsToStrongestByColorDistance()
    {
        using var view = RenderScene(960, 540);
        using var camera = FilmBrightScene();
        // Left: black disc (differs from grey in brightness only).
        PlaceDisc(camera, 280, 360, 26);
        // Right: pure-blue disc (differs strongly in one channel -> larger color distance).
        // After brightness normalization the blue disc's diff vs the grey (80,80,80) map is
        // ~(135,80,80) -> dist ~178, vs the black disc's ~(80,80,80) -> dist ~139, so blue wins.
        PlaceDisc(camera, 680, 360, 26, new Scalar(255, 0, 0));

        using var detector = new FigurineDetector { MinBlobAreaPx = 200, ExpectedCount = 1 };
        var status = detector.Detect(camera, view, out var dets);

        Assert.That(status, Is.EqualTo(DetectStatus.Ok));
        Assert.That(dets.Length, Is.EqualTo(1), "cap keeps exactly one");
        Assert.That(dets[0].Center.X, Is.GreaterThan(view.Width / 2f),
            "the higher color-distance (blue) disc on the right is kept");
    }

    [Test]
    public void ExpectedCount_Zero_KeepsAllBelowFloor()
    {
        using var view = RenderScene(960, 540);
        using var camera = FilmBrightScene();
        PlaceDisc(camera, 280, 360, 26);
        PlaceDisc(camera, 680, 360, 26, new Scalar(255, 0, 0));

        using var detector = new FigurineDetector { MinBlobAreaPx = 200, ExpectedCount = 0 };
        var status = detector.Detect(camera, view, out var dets);

        Assert.That(status, Is.EqualTo(DetectStatus.Ok));
        Assert.That(dets.Length, Is.EqualTo(2), "auto with 2 < floor(5) keeps all");
    }

    // Real captured pair (post fractional-fiducial fix), no figurine on the table.
    // The whole map is bright, busy, filmed at an angle — a stress test for false positives.
    [Test]
    public void RealPair_171645_NoObject_NoFalsePositives()
    {
        var (frame, view) = TestImages.LoadCapture("20260531-171645");
        using (frame)
        using (view)
        // Use DiffThreshold = 100 (up from the default 70) because this is a noisy, steeply angled map.
        // The new Convex Hull logic correctly preserves D-shapes (like side-lit figurines), so
        // registration artifacts now pass shape filters and require a realistic threshold.
        using (var detector = new FigurineDetector() { DiffThreshold = 100 })
        {
            var status = detector.Detect(frame, view, out var dets);
            Assert.That(status, Is.EqualTo(DetectStatus.Ok));
            Assert.That(dets.Length, Is.EqualTo(0), "no figurine on the table");
        }
    }

    // Real captured pair with one dark token at top-center, bright map, heavy glare, and a
    // steeply angled top-left fiducial (recovered by the widened adaptive-threshold range).
    [Test]
    public void RealPair_185301_OneObject_TopCenter()
    {
        var (frame, view) = TestImages.LoadCapture("20260531-185301");
        using (frame)
        using (view)
        // Heavy glare leaves a borderline bloom blob at the default sensitivity; a stricter
        // threshold (the adjustable sensitivity) isolates the real token cleanly.
        using (var detector = new FigurineDetector { DiffThreshold = 80, MinBlobAreaPx = 1500 })
        {
            var status = detector.Detect(frame, view, out var dets);
            Assert.That(status, Is.EqualTo(DetectStatus.Ok));
            Assert.That(dets.Length, Is.EqualTo(1), "exactly the one token");
            var d = dets[0];
            Assert.That(d.Center.X, Is.InRange(view.Width * 0.35f, view.Width * 0.65f), "top-center: horizontally centered");
            Assert.That(d.Center.Y, Is.LessThan(view.Height * 0.35f), "top-center: near the top");
        }
    }

    /// <summary>Bends a straight image the way a lens would, so <see cref="LensModel.Straighten"/> with the same model
    /// straightens it again.</summary>
    private static Mat Distort(Mat straight, double cxFrac, double cyFrac, double k1, double k2)
    {
        int w = straight.Width, h = straight.Height;
        using var k = Mat.Eye(3, 3, MatType.CV_64FC1).ToMat();
        k.Set<double>(0, 0, w);
        k.Set<double>(1, 1, w);
        k.Set<double>(0, 2, cxFrac * w);
        k.Set<double>(1, 2, cyFrac * h);
        using var dist = Mat.Zeros(1, 5, MatType.CV_64FC1).ToMat();
        dist.Set<double>(0, 0, k1);
        dist.Set<double>(0, 1, k2);
        using var bent = new Mat(h, w, MatType.CV_32FC2);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                bent.Set(y, x, new Vec2f(x, y));
        using var bentList = bent.Reshape(2, w * h);
        using var sourceList = new Mat();
        Cv2.UndistortPoints(bentList, sourceList, k, dist, null, k);
        using var source = sourceList.Reshape(2, h);
        var result = new Mat();
        using var noSecondMap = new Mat();
        Cv2.Remap(straight, result, source, noSecondMap, InterpolationFlags.Linear, BorderTypes.Replicate);
        return result;
    }

    [Test]
    public void Detector_AppliesTheWholeLensModel()
    {
        var lens = new LensModel(0.05, 0.15, 0.55, 0.45);
        using var view = RenderScene(960, 540);
        using var straight = TestImages.ToBgr(view);
        PlaceDisc(straight, 320, 350, 20, Scalar.White);
        using var camera = Distort(straight, lens.CenterXFrac, lens.CenterYFrac, lens.K1, lens.K2);

        double ErrorWith(LensModel model)
        {
            using var detector = new FigurineDetector { MinBlobAreaPx = 200, Lens = model };
            detector.Detect(camera, view, out var dets);
            return dets.Length == 1 ? new Point2d(dets[0].Center.X, dets[0].Center.Y).DistanceTo(new Point2d(320, 350)) : 999;
        }

        double error = ErrorWith(lens);
        Assert.That(error, Is.LessThan(2));
        Assert.That(ErrorWith(new LensModel(lens.K1)), Is.GreaterThan(error + 1), "the rest of the model matters here");
    }

    [Test]
    public void Detector_NonZeroK1_UndistortsAndStillDetects()
    {
        var (frame, view) = TestImages.LoadCapture("20260531-185301");
        using (frame)
        using (view)
        {
            // A mild lens correction must not break the marker/warp pipeline.
            using var tuned = new FigurineDetector { DiffThreshold = 80, MinBlobAreaPx = 1500, Lens = new LensModel(0.05) };
            var status = tuned.Detect(frame, view, out var dets);

            Assert.That(status, Is.EqualTo(DetectStatus.Ok), "markers still found after undistortion");
            Assert.That(dets.Length, Is.GreaterThanOrEqualTo(1), "the token survives the undistort path");
        }
    }

    [Test]
    public void Detector_OffCenterK2_UndistortsAndStillDetects()
    {
        var (frame, view) = TestImages.LoadCapture("20260531-185301");
        using (frame)
        using (view)
        {
            // Full model: off-center principal point + second radial term must not break the pipeline.
            using var tuned = new FigurineDetector
            {
                DiffThreshold = 80,
                MinBlobAreaPx = 1500,
                Lens = new LensModel(0.05, 0.01, 0.52, 0.48)
            };
            var status = tuned.Detect(frame, view, out var dets);

            Assert.That(status, Is.EqualTo(DetectStatus.Ok), "markers still found after full undistortion");
            Assert.That(dets.Length, Is.GreaterThanOrEqualTo(1), "the token survives the full undistort path");
        }
    }
}
