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

    /// <summary>Films a gray screen, or the calibration board while it is displayed.</summary>
    private sealed class FakeCamera : ICameraSource
    {
        private readonly Mat _gray = new(View.Height, View.Width, MatType.CV_8UC3, Scalar.All(90));
        private readonly Mat _board;
        private readonly Mat _buffer = new();
        public volatile bool BoardShown;

        public FakeCamera()
        {
            using var bmp = new Bitmap(View.Width, View.Height);
            using (var g = Graphics.FromImage(bmp))
                CalibrationPatternRenderer.DrawCalibrationBoard(g, View);
            using var bgra = BitmapConverter.ToMat(bmp);
            _board = bgra.CvtColor(ColorConversionCodes.BGRA2BGR);
        }

        public bool IsOpen => true;

        public bool TryGrab(out Mat frame)
        {
            (BoardShown ? _board : _gray).CopyTo(_buffer);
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
            showCalibrationPattern: show => camera.BoardShown = show,
            openCamera: _ => camera);
        service.Apply(new CameraSettings { Enabled = true, IntervalSeconds = 2 });
        // This thread is the UI thread and is not pumping, so the cycle is now stuck waiting for it.
        Assert.That(cycleNeedsUi.Wait(3000), Is.True, "detection cycle started");
        Thread.Sleep(50);

        var calibration = service.CalibrateLensAsync();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!calibration.IsCompleted && DateTime.UtcNow < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }

        Assert.That(calibration.IsCompleted, Is.True);
        Assert.That(calibration.Result.Success, Is.True, calibration.Result.Message);
        Assert.That(camera.BoardShown, Is.False, "the normal player view is back");
        calibration.Result.AlignmentOverlay?.Dispose();
    }
}
