using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using NUnit.Framework;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using ScreenMap.Vision;
using Size = System.Drawing.Size;

namespace ScreenMap.Tests;

/// <summary>Runs the whole calibration flow on a real UI thread with a fake camera.</summary>
[TestFixture, Apartment(ApartmentState.STA)]
public class CalibrateLensFlowTests
{
    private static readonly Size View = new(960, 540);

    private static readonly Size Screen = new(1920, 1080);

    /// <summary>Films a gray screen, or what calibration displays. A lamp is mirrored in the black one.</summary>
    private sealed class FakeCamera : ICameraSource
    {
        private readonly Mat _gray = new(1200, 2040, MatType.CV_8UC3, Scalar.All(90));
        private readonly Mat _board;
        private readonly Mat _black;
        private readonly Mat _buffer = new();
        public volatile CalibrationScreen Shown;
        public bool TableCleared = true;
        public bool MarkerHiddenAtFirst;

        public FakeCamera()
        {
            _board = Film(g => CalibrationPatternRenderer.DrawCalibrationBoard(g, Screen));
            _black = Film(g => CalibrationPatternRenderer.DrawBlackScreen(g, Screen));
            Cv2.Circle(_black, 1020, 600, 80, Scalar.All(200), -1);
        }

        /// <summary>The whole screen with a bit of the table around it.</summary>
        private static Mat Film(Action<Graphics> draw)
        {
            using var bmp = new Bitmap(Screen.Width, Screen.Height);
            using (var g = Graphics.FromImage(bmp)) draw(g);
            using var bgra = BitmapConverter.ToMat(bmp);
            using var bgr = bgra.CvtColor(ColorConversionCodes.BGRA2BGR);
            var frame = new Mat();
            Cv2.CopyMakeBorder(bgr, frame, 60, 60, 60, 60, BorderTypes.Constant, Scalar.All(110));
            return frame;
        }

        public bool IsOpen => true;

        public bool TryGrab(out Mat frame)
        {
            var screen = Shown switch
            {
                CalibrationScreen.Board when TableCleared => _board,
                CalibrationScreen.Black => _black,
                _ => _gray
            };
            screen.CopyTo(_buffer);
            if (Shown == CalibrationScreen.Black) MarkerHiddenAtFirst = false;
            if (MarkerHiddenAtFirst) Cv2.Circle(_buffer, 60 + 230, 60 + 130, 60, Scalar.All(110), -1);
            frame = _buffer;
            return true;
        }

        public void Dispose() { }
    }

    [TearDown]
    public void TearDown() => File.Delete(Path.Combine(AppContext.BaseDirectory, "CameraSettings.json"));

    [Test]
    public void CalibrateLens_StartedDuringADetectionCycle_StillGetsAFrame()
    {
        using var ui = new Control();
        _ = ui.Handle;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using var cycleNeedsUi = new ManualResetEventSlim();
        using var camera = new FakeCamera();
        using var store = new DetectionStore();
        using var service = new DetectionService(store,
            size =>
            {
                cycleNeedsUi.Set();
                return (Bitmap)ui.Invoke(() => new Bitmap(size.Width, size.Height));
            },
            _ => RectangleF.Empty, View,
            showCalibrationPattern: screen => camera.Shown = screen,
            openCamera: _ => camera);
        service.Apply(new CameraSettings { Enabled = true, IntervalSeconds = 2 });
        // This thread is the UI thread and is not pumping, so the cycle is now stuck waiting for it.
        Assert.That(cycleNeedsUi.Wait(3000), Is.True, "detection cycle started");
        Thread.Sleep(50);

        var calibration = service.CalibrateLensAsync();
        Pump(calibration);

        Assert.That(calibration.Result.Success, Is.True, calibration.Result.Message);
        Assert.That(camera.Shown, Is.EqualTo(CalibrationScreen.None), "the normal player view is back");
        calibration.Result.AlignmentOverlay?.Dispose();
    }

    private static void Pump(Task calibration)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!calibration.IsCompleted && DateTime.UtcNow < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
        Assert.That(calibration.IsCompleted, Is.True);
    }

    private static LensCalibrationResult Calibrate(FakeCamera camera, CameraSettings settings, bool knowsScreen = true)
    {
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using var store = new DetectionStore();
        using var service = new DetectionService(store, size => new Bitmap(size.Width, size.Height),
            _ => RectangleF.Empty, View, showCalibrationPattern: screen => camera.Shown = screen,
            openCamera: _ => camera, getScreenSize: () => knowsScreen ? Screen : SizeF.Empty);
        service.Apply(settings);
        var calibration = service.CalibrateLensAsync();
        Pump(calibration);
        calibration.Result.AlignmentOverlay?.Dispose();
        return calibration.Result;
    }

    [TestCase(true)]
    [TestCase(false)]
    public void CalibrateLens_AlsoMeasuresTheReflections(bool knowsScreen)
    {
        using var camera = new FakeCamera();
        var settings = new CameraSettings { Enabled = true };

        var result = Calibrate(camera, settings, knowsScreen);

        Assert.That(settings.Glare, Is.Not.Null, result.Message);
        if (knowsScreen)
        {
            // The fake camera looks straight at the screen through a perfect lens. The board alone is not
            // enough to tell.
            Assert.That(settings.LensDistortionK1, Is.EqualTo(0).Within(0.03), result.Message);
            Assert.That(settings.LensDistortionK2, Is.EqualTo(0).Within(0.05), result.Message);
        }
        Assert.That(settings.Glare.Coverage, Is.InRange(0.005, 0.03));
        Assert.That(CameraSettings.Load().Glare?.Light, Is.EqualTo(settings.Glare.Light), "saved");
        Assert.That(result.Message, Does.Contain("reflections on 1% of the screen"));
        Assert.That(camera.Shown, Is.EqualTo(CalibrationScreen.None), "the normal player view is back");
    }

    [Test]
    public void CalibrateLens_FilmsTheBoardAgain_WhenAMarkerWasUnreadable()
    {
        using var camera = new FakeCamera { MarkerHiddenAtFirst = true };
        var settings = new CameraSettings { Enabled = true };

        var result = Calibrate(camera, settings);

        Assert.That(settings.Glare, Is.Not.Null, result.Message);
    }

    private sealed class StillCamera : ICameraSource
    {
        private readonly Mat _picture;
        public StillCamera(Mat picture) => _picture = picture;
        public bool IsOpen => true;
        public bool TryGrab(out Mat frame) { frame = _picture; return true; }
        public void Dispose() { }
    }

    /// <summary>Part of an area where a black part of one picture lies on a white part of the other.</summary>
    private static double GhostedPart(Mat overlay, Rect area)
    {
        using var part = new Mat(overlay, area);
        using var ghost = new Mat();
        Cv2.InRange(part, new Scalar(75), new Scalar(180), ghost);
        return Cv2.CountNonZero(ghost) / (double)(area.Width * area.Height);
    }

    // The board covers only the middle of the screen, but the picture is aligned by the markers in its
    // corners. A lens fit that is right only in the middle leaves the whole picture stretched.
    [Test]
    public void RealTable_TheResultPictureIsNotGhosted()
    {
        using var filmed = Cv2.ImRead(Path.Combine(TestContext.CurrentContext.TestDirectory,
            "SampleFrames", "LightMinis", "board-1.jpg"));
        using var camera = new StillCamera(filmed);
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using var store = new DetectionStore();
        using var service = new DetectionService(store, size => new Bitmap(size.Width, size.Height),
            _ => RectangleF.Empty, View, showCalibrationPattern: _ => { }, openCamera: _ => camera,
            getScreenSize: () => new SizeF(3840, 2160));
        service.Apply(new CameraSettings { Enabled = true });

        var calibration = service.CalibrateLensAsync();
        Pump(calibration);

        var result = calibration.Result;
        Assert.That(result.Success, Is.True, result.Message);
        using var picture = result.AlignmentOverlay;
        using var color = BitmapConverter.ToMat(picture);
        using var gray = color.CvtColor(color.Channels() == 4 ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
        double board = GhostedPart(gray, new Rect(165, 90, 630, 360));
        double markers = 0;
        foreach (var c in MarkerRenderer.GetFiducialCenters(View).Values)
            markers = Math.Max(markers, GhostedPart(gray, new Rect((int)c.X - 50, (int)c.Y - 50, 100, 100)));
        Assert.Multiple(() =>
        {
            Assert.That(board, Is.LessThan(0.015), "board: " + result.Message);
            Assert.That(markers, Is.LessThan(0.15), "markers: " + result.Message);
        });
    }

    // Minis left on the table hide the board. On the black screen they would be taken for reflections.
    [Test]
    public void FailedLensCalibration_KeepsTheOldReflections()
    {
        using var camera = new FakeCamera { TableCleared = false };
        var old = new GlareMap();
        var settings = new CameraSettings { Enabled = true, Glare = old };

        var result = Calibrate(camera, settings);

        Assert.That(result.Success, Is.False);
        Assert.That(settings.Glare, Is.SameAs(old));
    }
}
