using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using ScreenMap.Logic;
using ScreenMap.Logic.Messages;
using ScreenMap.Vision;
using Size = System.Drawing.Size;

namespace ScreenMap.Tests;

/// <summary>On a big player screen the corner markers cover less of the map than on the detector's
/// low-resolution view. Detection may ignore only what they really cover.</summary>
[TestFixture]
public class MarkerSizeTests
{
    private static readonly Size View = new(960, 540);
    private static readonly Size Screen = new(3840, 2160);

    /// <summary>The 4K screen as a camera sees it, with a yellow mini at a place in view pixels.</summary>
    private static Mat FilmScreen(int x = 0, int y = 0, int radius = 18)
    {
        using var scene = TestSceneRenderer.RenderScene(Screen);
        using var bgra = BitmapConverter.ToMat(scene);
        var frame = bgra.CvtColor(ColorConversionCodes.BGRA2BGR);
        if (x > 0) Cv2.Circle(frame, x * 4, y * 4, radius * 4, new Scalar(40, 200, 230), -1);
        Cv2.Resize(frame, frame, new OpenCvSharp.Size(2560, 1440), 0, 0, InterpolationFlags.Area);
        return frame;
    }

    private static FigurineDetection[] Detect(Mat frame)
    {
        using var view = TestSceneRenderer.RenderScene(View, screenSize: Screen);
        using var detector = new FigurineDetector { DiffThreshold = 30, PixelsPerCell = 36, ScreenSize = Screen };
        Assert.That(detector.Detect(frame, view, out var dets), Is.EqualTo(DetectStatus.Ok));
        return dets;
    }

    // The top left marker is centered on (115, 65) and reaches 30 view pixels to every side.
    [TestCase(165, 65)]
    [TestCase(115, 118)]
    [TestCase(62, 65)]
    [TestCase(845, 118)]
    [TestCase(845, 422)]
    [TestCase(165, 475)]
    public void MiniBesideAMarker_IsFound(int x, int y)
    {
        using var frame = FilmScreen(x, y);

        var dets = Detect(frame);

        Assert.That(dets.Length, Is.EqualTo(1));
        Assert.That(dets[0].Center.X, Is.EqualTo(x).Within(8));
        Assert.That(dets[0].Center.Y, Is.EqualTo(y).Within(8));
    }

    // Only a mini that is seen whole gets its true center.
    [TestCase(115, 115)]
    [TestCase(165, 65)]
    [TestCase(845, 425)]
    public void MiniTouchingAMarker_IsSeenWhole(int x, int y)
    {
        using var frame = FilmScreen(x, y);

        var dets = Detect(frame);

        Assert.That(dets.Length, Is.EqualTo(1));
        Assert.That(dets[0].Center.X, Is.EqualTo(x).Within(2.5));
        Assert.That(dets[0].Center.Y, Is.EqualTo(y).Within(2.5));
        Assert.That(dets[0].Radius, Is.EqualTo(18).Within(4));
    }

    // A real table: a brown mini right beside the bottom left marker, a dark one that leans over the bottom
    // right marker, and a bird on a white base between them. The empty floor shows lamp reflections.
    [TestCase(40)]
    [TestCase(45)]
    public void RealTable_MinisBesideTheMarkersAreFound(int threshold)
    {
        var dir = Path.Combine(TestContext.CurrentContext.TestDirectory, "SampleFrames", "LightMinis");
        using var frame = Cv2.ImRead(Path.Combine(dir, "frame-3.jpg"));
        using var before = Cv2.ImRead(Path.Combine(dir, "frame-2.jpg")); // all four markers are in sight
        using var view = new Bitmap(Path.Combine(dir, "view-3.png"));
        using var detector = new FigurineDetector
        {
            DiffThreshold = threshold, MinObjectCells = 1, ExpectedCount = 1000, PixelsPerCell = 36,
            ScreenSize = new SizeF(5120, 2880),
            LensDistortionK1 = 0.3238, LensDistortionK2 = -0.0134, LensCenterXFrac = 0.516, LensCenterYFrac = 0.4851,
        };
        using (var black = Cv2.ImRead(Path.Combine(dir, "black-1.jpg")))
        using (var board = Cv2.ImRead(Path.Combine(dir, "board-1.jpg")))
            detector.Glare = detector.MeasureGlare(black, board, View);
        detector.Detect(before, view, out _);

        Assert.That(detector.Detect(frame, view, out var dets), Is.EqualTo(DetectStatus.Ok));

        var found = string.Join(" ", dets.Select(d => $"({d.Center.X:F0},{d.Center.Y:F0})"));
        bool Near(int x, int y) => dets.Any(d => Math.Abs(d.Center.X - x) < 18 && Math.Abs(d.Center.Y - y) < 18);
        Assert.That(Near(157, 482), Is.True, $"brown mini, found {found}");
        Assert.That(Near(803, 473), Is.True, $"dark mini, found {found}");
        Assert.That(Near(484, 477), Is.True, $"bird, found {found}");
        // The mini in the top left corner has nearly the colors of the map; it may be found or not.
        Assert.That(dets.Count(d => d.Center.X > 100 || d.Center.Y > 100), Is.EqualTo(3), $"found {found}");
    }

    [Test]
    public void EmptyTable_ShowsNothingAroundTheMarkers()
    {
        using var frame = FilmScreen();

        Assert.That(Detect(frame), Is.Empty);
    }

    // Many tokens are a little smaller than their grid cell: one of 32 pixels in a cell of 36 here.
    [Test]
    public void TokenSlightlySmallerThanACell_IsFoundWithTheDefaultSettings()
    {
        var defaults = new CameraSettings();
        using var frame = FilmScreen(300, 200, radius: 16);
        using var view = TestSceneRenderer.RenderScene(View, screenSize: Screen);
        using var detector = new FigurineDetector
        {
            DiffThreshold = defaults.DiffThreshold, MinObjectCells = defaults.MinObjectCells,
            PixelsPerCell = 36, ScreenSize = Screen
        };

        detector.Detect(frame, view, out var dets);

        Assert.That(dets.Length, Is.EqualTo(1));
    }

    [Test]
    public void DetectionService_KnowsTheScreenSize()
    {
        using var frame = FilmScreen(165, 65);
        using var camera = new StillCamera(frame);
        using var store = new DetectionStore();
        using var service = new DetectionService(store,
            size => TestSceneRenderer.RenderScene(size, screenSize: Screen), _ => RectangleF.Empty, View, _ => 36f,
            openCamera: _ => camera, getScreenSize: () => Screen);
        service.Apply(new CameraSettings { Enabled = true, IntervalSeconds = 0.5 });

        var clock = Stopwatch.StartNew();
        while (store.Snapshot().Length == 0 && clock.ElapsedMilliseconds < 4000) Thread.Sleep(20);

        Assert.That(store.Snapshot().Length, Is.EqualTo(1));
    }

    // The detector compares the two pictures, so the map must be visible in the same places.
    [Test]
    public void PlayerMapSnapshot_HasTheMarkersOfTheScreen()
    {
        using var map = new PlayersMap();
        using (var image = new Bitmap(1000, 1000))
        using (var file = new MemoryStream())
        {
            using (var g = Graphics.FromImage(image)) g.Clear(Color.SeaGreen);
            image.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            file.Position = 0;
            map.Initialize(file, "map");
        }
        map.UpdateGrid(new GridDataMessage(0, 0, 20));
        map.SetGridVisible(false);
        map.CenterAt(new PointF(500, 500));
        map.RevealAll();
        using var screen = new Bitmap(Screen.Width, Screen.Height);
        using (var g = Graphics.FromImage(screen)) map.OnPaint(g, Screen);

        using var snapshot = map.RenderSnapshot(View, includeDetections: false);

        Assert.That(map.ScreenSize, Is.EqualTo(new SizeF(3840, 2160)));
        foreach (int x in new[] { 60, 75, 82, 90, 115, 140, 148, 155, 170 })
        {
            bool onScreen = screen.GetPixel(x * 4 + 2, 65 * 4 + 2).ToArgb() == Color.SeaGreen.ToArgb();
            bool inSnapshot = snapshot.GetPixel(x, 65).ToArgb() == Color.SeaGreen.ToArgb();
            Assert.That(inSnapshot, Is.EqualTo(onScreen), $"map visible at x = {x}");
        }
    }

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
}
