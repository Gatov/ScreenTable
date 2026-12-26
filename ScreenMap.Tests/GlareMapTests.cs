using System;
using System.Drawing;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using ScreenMap.Vision;
using Size = System.Drawing.Size;

namespace ScreenMap.Tests;

/// <summary>Reflections are measured on a black screen and then expected on top of the map.</summary>
[TestFixture]
public class GlareMapTests
{
    private static readonly Size View = new(960, 540);
    private static readonly OpenCvSharp.Point Lamp = new(480, 270);

    private static Mat ToBgr(Bitmap bmp)
    {
        using (bmp)
        using (var bgra = BitmapConverter.ToMat(bmp))
            return bgra.CvtColor(ColorConversionCodes.BGRA2BGR);
    }

    private static Mat FilmMap() => ToBgr(TestSceneRenderer.RenderScene(View));

    private static Mat FilmBlack()
    {
        var bmp = new Bitmap(View.Width, View.Height);
        using (var g = Graphics.FromImage(bmp)) CalibrationPatternRenderer.DrawBlackScreen(g, View);
        return ToBgr(bmp);
    }

    /// <summary>Adds the soft reflection of a lamp to a filmed screen.</summary>
    private static Mat WithLamp(Mat screen)
    {
        using var glow = new Mat(screen.Size(), MatType.CV_8UC3, Scalar.Black);
        Cv2.Circle(glow, Lamp, 45, new Scalar(90, 110, 120), -1);
        Cv2.GaussianBlur(glow, glow, new OpenCvSharp.Size(0, 0), 12);
        Cv2.Add(screen, glow, screen);
        return screen;
    }

    private static FigurineDetection[] Detect(Mat frame, GlareMap glare)
    {
        using var view = TestSceneRenderer.RenderScene(View);
        using var detector = new FigurineDetector { DiffThreshold = 30, PixelsPerCell = 48, Glare = glare };
        Assert.That(detector.Detect(frame, view, out var dets), Is.EqualTo(DetectStatus.Ok));
        return dets;
    }

    private static GlareMap MeasureLamp()
    {
        using var black = WithLamp(FilmBlack());
        return Measure(black);
    }

    private static GlareMap Measure(Mat black)
    {
        using var map = FilmMap();
        using var detector = new FigurineDetector();
        return detector.MeasureGlare(black, map, View);
    }

    [Test]
    public void UnmeasuredReflection_LooksLikeAMini()
    {
        using var frame = WithLamp(FilmMap());

        Assert.That(Detect(frame, null), Is.Not.Empty, "the scene is hard enough to need the glare map");
    }

    [Test]
    public void MeasuredReflection_IsNotReported()
    {
        using var frame = WithLamp(FilmMap());

        Assert.That(Detect(frame, MeasureLamp()), Is.Empty);
    }

    [TestCase(40, 200, 230)] // yellow
    [TestCase(200, 60, 40)] // blue
    [TestCase(10, 10, 10)] // darker than the map
    public void MiniInsideAReflection_IsStillFound(int b, int g, int r)
    {
        using var frame = WithLamp(FilmMap());
        Cv2.Circle(frame, 505, 280, 24, new Scalar(b, g, r), -1);

        var dets = Detect(frame, MeasureLamp());

        Assert.That(dets.Length, Is.EqualTo(1));
        Assert.That(dets[0].Center.X, Is.EqualTo(505).Within(6));
        Assert.That(dets[0].Center.Y, Is.EqualTo(280).Within(6));
    }

    // A black screen is never evenly black: it has a faint sheen, dust and scratches.
    [Test]
    public void FaintLightOnTheBlackScreen_ChangesNothing()
    {
        using var black = FilmBlack();
        using var sheen = new Mat(black.Size(), MatType.CV_8UC3, Scalar.Black);
        Cv2.Circle(sheen, 480, 270, 90, Scalar.All(22), -1);
        for (int i = 0; i < 40; i++) Cv2.Circle(sheen, 430 + i % 8 * 14, 230 + i / 8 * 20, 2, Scalar.All(120), -1);
        Cv2.Add(black, sheen, black);
        var glare = Measure(black);
        using var frame = FilmMap();
        Cv2.Circle(frame, 480, 270, 24, Scalar.All(60 + 36), -1); // just clears the threshold

        var without = Detect(frame, null);

        Assert.That(without.Length, Is.EqualTo(1));
        Assert.That(Detect(frame, glare), Is.EqualTo(without));
    }

    [Test]
    public void AfterTheCameraMoved_TheOldReflectionsAreNotExpected()
    {
        using var frame = WithLamp(FilmMap());
        using var moved = new Mat();
        using var shift = Mat.FromArray(new double[,] { { 1, 0, 30 }, { 0, 1, 3 } });
        Cv2.WarpAffine(frame, moved, shift, frame.Size());

        Assert.That(Detect(moved, MeasureLamp()), Is.Not.Empty);
    }

    [Test]
    public void GlareMap_SurvivesSavingTheSettings()
    {
        var json = JsonConvert.SerializeObject(new CameraSettings { Glare = MeasureLamp() });
        var loaded = JsonConvert.DeserializeObject<CameraSettings>(json);
        using var frame = WithLamp(FilmMap());

        Assert.That(Detect(frame, loaded.Glare), Is.Empty);
    }

    [Test]
    public void MeasureGlare_WithoutMarkers_GivesNothing()
    {
        using var noScreen = new Mat(540, 960, MatType.CV_8UC3, Scalar.All(20));
        using var detector = new FigurineDetector();

        Assert.That(detector.MeasureGlare(noScreen, noScreen, View), Is.Null);
    }

    [Test]
    public void Coverage_IsTheReflectingPartOfTheScreen()
    {
        using var black = FilmBlack();

        Assert.That(Measure(black).Coverage, Is.EqualTo(0));
        Assert.That(MeasureLamp().Coverage, Is.InRange(0.01, 0.05));
    }

    [Test]
    public void AutoSensitivity_DoesNotTuneAroundAMeasuredReflection()
    {
        using var frame = WithLamp(FilmMap());
        Cv2.Circle(frame, 250, 270, 24, new Scalar(130, 130, 130), -1); // weaker than the lamp
        using var view = TestSceneRenderer.RenderScene(View);

        var result = new AutoTuner().TuneSensitivity(frame, view, 48, 0.5, 0.5, 0, 0, MeasureLamp());

        Assert.That(result.Success, Is.True, result.Message);
        using var detector = new FigurineDetector
        {
            DiffThreshold = result.DiffThreshold, MinObjectCells = result.MinObjectCells, PixelsPerCell = 48,
            Glare = MeasureLamp()
        };
        detector.Detect(frame, view, out var dets);
        Assert.That(dets.Select(d => (int)Math.Round(d.Center.X / 10) * 10), Is.EqualTo(new[] { 250 }));
    }

    // The table of MiniatureDetectionTests.LightMinisOnADarkMap, at a sensitivity where its
    // reflections pass as minis. The board and the black screen were filmed an hour later.
    [Test]
    public void RealTable_ReflectionsAreNotReported_ButLightMinisAre()
    {
        var dir = Path.Combine(TestContext.CurrentContext.TestDirectory, "SampleFrames", "LightMinis");
        using var frame = Cv2.ImRead(Path.Combine(dir, "frame-1.jpg"));
        using var board = Cv2.ImRead(Path.Combine(dir, "board-1.jpg"));
        using var black = Cv2.ImRead(Path.Combine(dir, "black-1.jpg"));
        using var view = (Bitmap)Image.FromFile(Path.Combine(dir, "view-1.png"));
        using var detector = new FigurineDetector
        {
            DiffThreshold = 30, PixelsPerCell = 36, MinObjectCells = 1, ExpectedCount = 100,
            LensDistortionK1 = 0.2, LensDistortionK2 = 0.01875, LensCenterXFrac = 0.51875, LensCenterYFrac = 0.5
        };
        detector.Glare = detector.MeasureGlare(black, board, view.Size);

        detector.Detect(frame, view, out var dets);

        var seen = string.Join(" ", dets.Select(d => $"({d.Center.X:F0},{d.Center.Y:F0} r{d.Radius:F0} s{d.Score:F0})"));
        bool Found(float x, float y) => dets.Any(d => Math.Abs(d.Center.X - x) < 22 && Math.Abs(d.Center.Y - y) < 22);
        Assert.That(Found(236, 171), Is.True, "pale mini: " + seen);
        Assert.That(Found(712, 167), Is.True, "bird: " + seen);
        Assert.That(Found(760, 417), Is.True, "brown mini: " + seen);
        Assert.That(Found(930, 497), Is.False, "reflection at the right edge: " + seen);
        Assert.That(dets.Where(d => d.Center.X is > 470 and < 670 && d.Center.Y < 220), Is.Empty, "lamp: " + seen);
    }

    // The same table later, with two minis in the light of the lamp. The light around the bird leaves
    // it without a sharp edge.
    [TestCase(40)]
    [TestCase(55)]
    public void RealTable_MinisInTheLampLight_AreFound(int threshold)
    {
        var dir = Path.Combine(TestContext.CurrentContext.TestDirectory, "SampleFrames", "LightMinis");
        using var frame = Cv2.ImRead(Path.Combine(dir, "frame-2.jpg"));
        using var board = Cv2.ImRead(Path.Combine(dir, "board-1.jpg"));
        using var black = Cv2.ImRead(Path.Combine(dir, "black-1.jpg"));
        using var view = (Bitmap)Image.FromFile(Path.Combine(dir, "view-1.png"));
        using var detector = new FigurineDetector
        {
            DiffThreshold = threshold, PixelsPerCell = 36, MinObjectCells = 1, ExpectedCount = 100,
            LensDistortionK1 = 0.3238, LensDistortionK2 = -0.0134, LensCenterXFrac = 0.516, LensCenterYFrac = 0.485
        };
        detector.Glare = detector.MeasureGlare(black, board, view.Size);

        detector.Detect(frame, view, out var dets);

        var lit = dets.Where(d => d.Center.X is > 440 and < 770 && d.Center.Y < 300).OrderBy(d => d.Center.X).ToArray();
        var seen = string.Join(" ", dets.Select(d => $"({d.Center.X:F0},{d.Center.Y:F0} r{d.Radius:F0} s{d.Score:F0})"));
        Assert.That(lit.Length, Is.EqualTo(2), "brown mini and bird, nothing else: " + seen);
        Assert.That(lit[0].Center.X, Is.EqualTo(509).Within(15), "brown mini: " + seen);
        Assert.That(lit[1].Center.X, Is.EqualTo(684).Within(25), "bird: " + seen);
    }
}
