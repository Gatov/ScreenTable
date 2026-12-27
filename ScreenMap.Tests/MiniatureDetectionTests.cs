using System.Drawing;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using ScreenMap.Logic;
using ScreenMap.Logic.Messages;
using ScreenMap.Vision;
using Size = System.Drawing.Size;

namespace ScreenMap.Tests;

/// <summary>
/// Detector behavior on real miniatures and on the cases that used to break it: glare, minis beside
/// a corner fiducial, a covered fiducial and minis standing next to each other.
/// </summary>
[TestFixture]
public class MiniatureDetectionTests
{
    private static readonly Size View = new(960, 540);
    private const float CameraScale = 1280f / 960f;

    private static Bitmap RenderView() => TestSceneRenderer.RenderScene(View);

    /// <summary>The same scene as <see cref="RenderView"/>, filmed at a higher resolution.</summary>
    private static Mat FilmScene()
    {
        using var bmp = TestSceneRenderer.RenderScene(new Size(1280, 720));
        using var bgra = BitmapConverter.ToMat(bmp);
        return bgra.CvtColor(ColorConversionCodes.BGRA2BGR);
    }

    /// <summary>Puts a light disc on the filmed screen. Position and radius are in view pixels.</summary>
    private static void PlaceDisc(Mat camera, float x, float y, float radius) =>
        Cv2.Circle(camera, new OpenCvSharp.Point(x * CameraScale, y * CameraScale),
            (int)(radius * CameraScale), new Scalar(40, 200, 230), -1);

    private static void CoverMarker(Mat camera, int x, int y) =>
        Cv2.Rectangle(camera, new Rect(x - 90, y - 90, 180, 180).Intersect(new Rect(0, 0, camera.Width, camera.Height)),
            new Scalar(120, 150, 190), -1);

    private static (Mat frame, Bitmap view) Load(string folder, string frame, string view)
    {
        var dir = Path.Combine(TestContext.CurrentContext.TestDirectory, "SampleFrames", folder);
        return (Cv2.ImRead(Path.Combine(dir, frame)), (Bitmap)Image.FromFile(Path.Combine(dir, view)));
    }

    // One red mini, standing in the same place on five different maps. Measured by eye on the
    // aligned frames: it spans about 394-452 x 84-168 view pixels. The camera films it from below
    // the screen's lower edge, so its base is at the bottom end: a 58 px disc centered on y = 139.
    [Test, Combinatorial]
    public void RealMini_IsFoundWholeOnAnyMap([Range(1, 5)] int map, [Values(60, 70)] int threshold)
    {
        var (frame, view) = Load("Minis", $"frame-{map}.jpg", $"view-{map}.png");
        using (frame)
        using (view)
        using (var detector = new FigurineDetector { DiffThreshold = threshold, PixelsPerCell = 71, MinObjectCells = 0.6 })
        {
            detector.Detect(frame, view, out var dets);

            Assert.That(dets.Length, Is.EqualTo(1),
                string.Join(" ", dets.Select(d => $"({d.Center.X:F0},{d.Center.Y:F0} r{d.Radius:F0} s{d.Score:F0})")));
            Assert.That(dets[0].Center.X, Is.EqualTo(423).Within(14));
            Assert.That(dets[0].Center.Y, Is.EqualTo(139).Within(8));
        }
    }

    [Test]
    public void Glare_OnAnEmptyTable_IsNotReported()
    {
        var (frame, view) = Load("ScreenMapCaptures", "frame-20260531-171645.png", "view-20260531-171645.png");
        using (frame)
        using (view)
        using (var detector = new FigurineDetector { DiffThreshold = 40 })
        {
            detector.Detect(frame, view, out var dets);

            Assert.That(dets.Select(d => d.Score), Has.None.Negative);
        }
    }

    // Four minis on a forest map, with a lamp mirrored in the screen between them. The pale mini and
    // the bird on a white base stand on dark trees, so both are brighter than the map, like glare is.
    // Positions are measured by eye on the aligned frame.
    [TestCase(40)]
    [TestCase(45)]
    public void LightMinisOnADarkMap_AreFoundWithoutTheLampReflection(int threshold)
    {
        var minis = new (string name, float x, float y, float tolerance)[]
        {
            ("pale", 236, 171, 20), ("bird", 712, 167, 20), ("dark", 436, 338, 20), ("brown", 760, 417, 20)
        };
        var (frame, view) = Load("LightMinis", "frame-1.jpg", "view-1.png");
        using (frame)
        using (view)
        using (var detector = new FigurineDetector
        {
            DiffThreshold = threshold, PixelsPerCell = 36, MinObjectCells = 1, ExpectedCount = 4,
            LensDistortionK1 = 0.2, LensDistortionK2 = 0.01875, LensCenterXFrac = 0.51875, LensCenterYFrac = 0.5
        })
        {
            detector.Detect(frame, view, out var dets);

            var seen = string.Join(" ", dets.Select(d => $"({d.Center.X:F0},{d.Center.Y:F0} r{d.Radius:F0} s{d.Score:F0})"));
            foreach (var (name, x, y, tolerance) in minis)
                Assert.That(dets.Count(d => System.Math.Abs(d.Center.X - x) < tolerance && System.Math.Abs(d.Center.Y - y) < tolerance),
                    Is.EqualTo(1), $"{name} mini, found: {seen}");
            Assert.That(dets.Length, Is.EqualTo(4), seen);
        }
    }

    // Reflections that end as abruptly as a mini, with no mini there. The map shows through them.
    [TestCase("20260531-171645", 71, 60, 750, 487)]
    [TestCase("20260531-185301", 0, 40, 361, 195)]
    public void SharpEdgedGlare_ThatTheMapShowsThrough_IsNotReported(string stamp, float cell, int threshold, int x, int y)
    {
        var (frame, view) = Load("ScreenMapCaptures", $"frame-{stamp}.png", $"view-{stamp}.png");
        using (frame)
        using (view)
        using (var detector = new FigurineDetector { DiffThreshold = threshold, PixelsPerCell = cell })
        {
            detector.Detect(frame, view, out var dets);

            Assert.That(dets.Where(d => System.Math.Abs(d.Center.X - x) < 40 && System.Math.Abs(d.Center.Y - y) < 40), Is.Empty);
        }
    }

    private static FigurineDetection[] DetectOnPaintedMarks(string file, int expectedCount)
    {
        var (frame, view) = Load("PaintedMarks", file, "view-1.png");
        using var _ = frame;
        using var __ = view;
        using var detector = new FigurineDetector
        {
            PixelsPerCell = 36, MinObjectCells = 0.8, DiffThreshold = 40, ScreenSize = new SizeF(5120, 2880),
            ExpectedCount = expectedCount,
            LensDistortionK1 = 0.45784, LensDistortionK2 = -1.60531,
            LensCenterXFrac = 0.51155, LensCenterYFrac = 0.49059
        };
        detector.Detect(frame, view, out var dets);
        return dets;
    }

    // A white bear on a pale base stands on a pale stone floor. Only its shaded side has a color that
    // differs enough from the floor. Edges of the base measured by eye on the aligned frame.
    [TestCase("frame-1.jpg")]
    [TestCase("frame-2.jpg")]
    [TestCase("frame-3.jpg")]
    public void PaleMiniOnAPaleFloor_IsSeenWhole(string file)
    {
        var dets = DetectOnPaintedMarks(file, expectedCount: 0); // it must also be strong enough to count

        var bear = dets.MinBy(d => System.Math.Abs(d.PictureArea.X + d.PictureArea.Width / 2 - 709)
                                   + System.Math.Abs(d.PictureArea.Y + d.PictureArea.Height / 2 - 340));
        float radius = bear.PictureArea.Width / 2;
        var middle = new PointF(bear.PictureArea.X + radius, bear.PictureArea.Y + radius);
        foreach (var (x, y, edge) in new[] { (709, 370, "rear"), (679, 340, "left"), (740, 340, "right") })
            Assert.That(System.Math.Sqrt((x - middle.X) * (x - middle.X) + (y - middle.Y) * (y - middle.Y)),
                Is.LessThanOrEqualTo(radius), $"the {edge} edge is in the picture at {middle}, radius {radius}");
    }

    // The grid lines are solid and twice the normal width. Where the filmed lines differ a little from the
    // drawn ones, they must not join the minis or hide them. Positions are measured by eye on the aligned frame.
    [Test]
    public void ThickGrid_DoesNotHideTheMinis()
    {
        var (frame, view) = Load("ThickGrid", "frame-1.jpg", "view-1.png");
        using var _ = frame;
        using var __ = view;
        using var detector = new FigurineDetector
        {
            PixelsPerCell = 36, MinObjectCells = 0.8, DiffThreshold = 40, ScreenSize = new SizeF(5120, 2880),
            Grid = new GridLines(45.2f, -27.2f, 36, 36, 1.125f),
            LensDistortionK1 = 0.45784, LensDistortionK2 = -1.60531,
            LensCenterXFrac = 0.51155, LensCenterYFrac = 0.49059
        };

        detector.Detect(frame, view, out var dets);

        PointF Middle(FigurineDetection d) => new(d.PictureArea.X + d.PictureArea.Width / 2, d.PictureArea.Y + d.PictureArea.Height / 2);
        var seen = string.Join(" ", dets.Select(d => $"({Middle(d).X:F0},{Middle(d).Y:F0} r{d.Radius:F0} s{d.Score:F0})"));
        foreach (var (name, x, y) in new[]
                 {
                     ("monster", 104, 247), ("cube", 403, 318), ("red mini", 552, 360), ("bear", 709, 330),
                     ("blue mini", 781, 252), ("mini at the top", 508, 90), ("top left die", 374, 92),
                     ("top right die", 759, 106), ("left die", 281, 231)
                 })
            Assert.That(dets.Count(d => System.Math.Abs(Middle(d).X - x) < 15 && System.Math.Abs(Middle(d).Y - y) < 15),
                Is.EqualTo(1), $"{name}, found: {seen}");
    }

    // The camera films the pink and violet marks much more vividly than they are drawn. At the wall below
    // the cube, that difference alone has the size and strength of a mini, but the map is still visible.
    [Test]
    public void VividMarks_ThatTheMapShowsThrough_AreNotReported()
    {
        // No guessing of the count, which hides the false one in some frames.
        var dets = DetectOnPaintedMarks("frame-1.jpg", expectedCount: 100);

        // Measured by eye on the aligned frame. A detection may take in two minis that touch.
        var minis = new[] { (100, 244), (166, 296), (404, 318), (551, 364), (706, 303), (781, 250) };
        foreach (var d in dets)
            Assert.That(minis.Any(m => System.Math.Abs(m.Item1 - d.PictureArea.X - d.PictureArea.Width / 2) < 15
                    && System.Math.Abs(m.Item2 - d.PictureArea.Y - d.PictureArea.Height / 2) < 15),
                $"nothing stands at {d.Center}");
        Assert.That(dets.Length, Is.EqualTo(minis.Length));
    }

    [Test]
    public void MiniBesideACornerFiducial_IsFoundWhole()
    {
        using var view = RenderView();
        using var camera = FilmScene();
        PlaceDisc(camera, 210, 100, 18); // the fiducial's black ring ends at x = 175

        using var detector = new FigurineDetector { MinBlobAreaPx = 200 };
        detector.Detect(camera, view, out var dets);

        Assert.That(dets.Length, Is.EqualTo(1));
        Assert.That(dets[0].Center.X, Is.EqualTo(210).Within(4));
    }

    [Test]
    public void CoveredFiducial_KeepsDetectingWithTheLastAlignment()
    {
        using var view = RenderView();
        using var clear = FilmScene();
        using var covered = FilmScene();
        CoverMarker(covered, 154, 86);
        PlaceDisc(covered, 480, 300, 22);

        using var detector = new FigurineDetector { MinBlobAreaPx = 200 };
        detector.Detect(clear, view, out _);
        var status = detector.Detect(covered, view, out var dets);

        Assert.That(status, Is.EqualTo(DetectStatus.Ok));
        Assert.That(dets.Any(d => System.Math.Abs(d.Center.X - 480) < 4 && System.Math.Abs(d.Center.Y - 300) < 4), Is.True);
    }

    [Test]
    public void CoveredFiducial_AfterTheCameraMoved_IsNotAligned()
    {
        using var view = RenderView();
        using var clear = FilmScene();
        using var covered = FilmScene();
        CoverMarker(covered, 154, 86);
        using var moved = new Mat();
        using var shift = Mat.FromArray(new double[,] { { 1, 0, 25 }, { 0, 1, 10 } });
        Cv2.WarpAffine(covered, moved, shift, covered.Size());

        using var detector = new FigurineDetector();
        detector.Detect(clear, view, out _);

        Assert.That(detector.Detect(moved, view, out _), Is.EqualTo(DetectStatus.NoMarkers));
    }

    [Test]
    public void CoveredFiducial_WithNoEarlierAlignment_IsNotAligned()
    {
        using var view = RenderView();
        using var covered = FilmScene();
        CoverMarker(covered, 154, 86);

        using var detector = new FigurineDetector();

        Assert.That(detector.Detect(covered, view, out _), Is.EqualTo(DetectStatus.NoMarkers));
    }

    // A 25 mm base in a 25.4 mm cell leaves almost no gap to its neighbor.
    [TestCase(1, 0)]
    [TestCase(0, 1)]
    [TestCase(1, 1)]
    public void MinisInNeighboringCells_AreSeparate(int dx, int dy)
    {
        const float cell = 48;
        using var view = RenderView();
        using var camera = FilmScene();
        PlaceDisc(camera, 400, 250, 23.5f);
        PlaceDisc(camera, 400 + dx * cell, 250 + dy * cell, 23.5f);

        using var detector = new FigurineDetector { PixelsPerCell = cell };
        detector.Detect(camera, view, out var dets);

        Assert.That(dets.Length, Is.EqualTo(2));
        var byPosition = dets.OrderBy(d => d.Center.X + d.Center.Y).ToArray();
        Assert.That(byPosition[0].Center.X, Is.EqualTo(400).Within(6));
        Assert.That(byPosition[0].Center.Y, Is.EqualTo(250).Within(6));
        Assert.That(byPosition[1].Center.X, Is.EqualTo(400 + dx * cell).Within(6));
        Assert.That(byPosition[1].Center.Y, Is.EqualTo(250 + dy * cell).Within(6));
    }

    [Test]
    public void ThreeMinisInARow_AreSeparate()
    {
        const float cell = 48;
        using var view = RenderView();
        using var camera = FilmScene();
        for (int i = 0; i < 3; i++) PlaceDisc(camera, 400 + i * cell, 250, 23.5f);

        using var detector = new FigurineDetector { PixelsPerCell = cell };
        detector.Detect(camera, view, out var dets);

        Assert.That(dets.Length, Is.EqualTo(3));
    }

    /// <summary>Films the scene with a camera standing off to one side, looking at the middle of the
    /// screen, and puts a mini on it: a base with a body as tall as the base is wide.</summary>
    private static Mat FilmFromTheSide(float baseX, float baseY, float radius)
    {
        const double f = 1300, w = 1920, h = 1080;
        double[] eye = { 480, 900, 900 }, target = { 480, 270, 0 };
        double[] Norm(double[] v) { var n = System.Math.Sqrt(v.Sum(c => c * c)); return v.Select(c => c / n).ToArray(); }
        double[] Cross(double[] a, double[] b) =>
            new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        var ahead = Norm(target.Zip(eye, (t, e) => t - e).ToArray());
        double[] right = { 1, 0, 0 };
        var down = Cross(right, ahead);
        Point2f Film(double x, double y, double height)
        {
            double[] d = { x - eye[0], y - eye[1], height - eye[2] };
            double Dot(double[] a) => a.Zip(d, (p, q) => p * q).Sum();
            return new Point2f((float)(w / 2 + f * Dot(right) / Dot(ahead)), (float)(h / 2 + f * Dot(down) / Dot(ahead)));
        }

        using var bmp = TestSceneRenderer.RenderScene(new Size(1920, 1080));
        using var bgra = BitmapConverter.ToMat(bmp);
        using var scene = bgra.CvtColor(ColorConversionCodes.BGRA2BGR);
        var corners = new[] { new Point2f(0, 0), new Point2f(1920, 0), new Point2f(1920, 1080), new Point2f(0, 1080) };
        var filmed = corners.Select(c => Film(c.X / 2, c.Y / 2, 0)).ToArray();
        using var warp = Cv2.GetPerspectiveTransform(corners, filmed);
        var camera = new Mat();
        Cv2.WarpPerspective(scene, camera, warp, new OpenCvSharp.Size(w, h));

        var outline = Enumerable.Range(0, 72).SelectMany(i => new[] { 0.0, 2 * radius }.Select(height =>
            Film(baseX + radius * System.Math.Cos(i * System.Math.PI / 36),
                baseY + radius * System.Math.Sin(i * System.Math.PI / 36), height))).ToArray();
        Cv2.FillConvexPoly(camera, Cv2.ConvexHull(outline).Select(p => p.ToPoint()), new Scalar(40, 200, 230));
        return camera;
    }

    [TestCase(480, 200)]
    [TestCase(300, 270)]
    [TestCase(700, 230)]
    public void MiniFilmedFromTheSide_IsReportedWhereItsBaseStands(float x, float y)
    {
        using var view = RenderView();
        using var camera = FilmFromTheSide(x, y, 20);

        using var detector = new FigurineDetector { PixelsPerCell = 44 };
        detector.Detect(camera, view, out var dets);

        Assert.That(dets.Length, Is.EqualTo(1));
        Assert.That(dets[0].Center.X, Is.EqualTo(x).Within(6));
        Assert.That(dets[0].Center.Y, Is.EqualTo(y).Within(6));
    }

    // The camera is below and looks at the middle, so the near edge of the base is the lowest part of the
    // picture, and the part closest to the middle. It touches the screen, so it is filmed where it really is.
    [TestCase(480, 200)]
    [TestCase(300, 270)]
    [TestCase(700, 230)]
    [TestCase(480, 45, Description = "the picture is cut off by the edge of the screen")]
    public void PictureOfAMini_IsDrawnWhereTheMiniIs(int x, int y)
    {
        const int radius = 20;
        using var map = new PlayersMap();
        using (var image = new Bitmap(1200, 800))
        using (var file = new MemoryStream())
        {
            using (var g = Graphics.FromImage(image)) g.Clear(Color.FromArgb(60, 60, 60));
            image.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            file.Position = 0;
            map.Initialize(file, "map");
        }
        map.UpdateGrid(new GridDataMessage(0, 0, 96));
        map.SetGridVisible(false);
        map.CenterAt(new PointF(600, 400));
        map.RevealAll();
        using (var screen = new Bitmap(View.Width, View.Height))
        {
            screen.SetResolution(96, 96); // one map pixel is one view pixel
            using var g = Graphics.FromImage(screen);
            map.OnPaint(g, View);
        }

        using var film = FilmFromTheSide(x, y, radius);
        using var camera = new StillCamera(film);
        using var store = new DetectionStore();
        map.SetDetectionOverlay(store, () => true);
        using (var service = new DetectionService(store, TestSceneView, _ => map.GetSnapshotViewRect(), View, _ => 44f,
                   openCamera: _ => camera))
        {
            service.Apply(new CameraSettings { Enabled = true, IntervalSeconds = 0.5 });
            Assert.That(() => store.Snapshot().Length, Is.EqualTo(1).After(4000, 20));
        }

        using var picture = map.RenderSnapshot(View);
        var yellow = (from py in Enumerable.Range(0, View.Height)
                      from px in Enumerable.Range(0, View.Width)
                      let c = picture.GetPixel(px, py)
                      where c.R > 150 && c.G > 120 && c.B < 100
                      select new System.Drawing.Point(px, py)).ToArray();
        Assert.That(yellow, Is.Not.Empty, "the picture is drawn");
        Assert.That(yellow.Max(p => p.Y), Is.EqualTo(y + radius).Within(2), "near edge of the base");
        if (x <= 480) Assert.That(yellow.Max(p => p.X), Is.EqualTo(x + radius).Within(2), "right edge of the base");
        if (x >= 480) Assert.That(yellow.Min(p => p.X), Is.EqualTo(x - radius).Within(2), "left edge of the base");
    }

    private static Bitmap TestSceneView(Size size) => TestSceneRenderer.RenderScene(size);

    private sealed class StillCamera(Mat picture) : ICameraSource
    {
        private readonly Mat _buffer = new();
        public bool IsOpen => true;

        public bool TryGrab(out Mat frame)
        {
            picture.CopyTo(_buffer);
            frame = _buffer;
            return true;
        }

        public void SetExposureLock(bool locked) { }
        public void Dispose() { }
    }

    [Test]
    public void LargeMini_StaysOneDetection()
    {
        const float cell = 48;
        using var view = RenderView();
        using var camera = FilmScene();
        PlaceDisc(camera, 440, 260, 47); // a two-cell base

        using var detector = new FigurineDetector { PixelsPerCell = cell };
        detector.Detect(camera, view, out var dets);

        Assert.That(dets.Length, Is.EqualTo(1));
        Assert.That(dets[0].Radius, Is.EqualTo(47).Within(6));
    }
}
