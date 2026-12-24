using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using ScreenMap.Vision;
using Size = System.Drawing.Size;

namespace ScreenMap.Tests;

/// <summary>Runs the live detection loop with a fake camera.</summary>
[TestFixture]
public class DetectionServiceTests
{
    private static readonly Size View = new(960, 540);

    private sealed class FakeCamera : ICameraSource
    {
        private readonly Mat _empty;
        private readonly Mat _withMini;
        private readonly Mat _buffer = new();
        public volatile bool MiniOnTable;
        public volatile int ExposureLocks;
        public volatile bool ExposureLocked;

        public FakeCamera()
        {
            using var scene = TestSceneRenderer.RenderScene(View);
            using var bgra = BitmapConverter.ToMat(scene);
            _empty = bgra.CvtColor(ColorConversionCodes.BGRA2BGR);
            _withMini = _empty.Clone();
            Cv2.Circle(_withMini, 480, 270, 24, new Scalar(40, 200, 230), -1);
        }

        public bool IsOpen => true;

        public bool TryGrab(out Mat frame)
        {
            (MiniOnTable ? _withMini : _empty).CopyTo(_buffer);
            frame = _buffer;
            return true;
        }

        public void SetExposureLock(bool locked)
        {
            ExposureLocks++;
            ExposureLocked = locked;
        }

        public void Dispose() { }
    }

    private static DetectionService Start(FakeCamera camera, DetectionStore store, CameraSettings settings,
        Func<RectangleF> viewRect = null)
    {
        var service = new DetectionService(store, size => TestSceneRenderer.RenderScene(size),
            _ => viewRect?.Invoke() ?? RectangleF.Empty, View, _ => 48f, openCamera: _ => camera)
        {
            ExposureWarmUp = TimeSpan.FromMilliseconds(600)
        };
        service.Apply(settings);
        return service;
    }

    private static bool WaitFor(Func<bool> condition, int timeoutMs)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < timeoutMs)
        {
            if (condition()) return true;
            Thread.Sleep(20);
        }
        return condition();
    }

    [Test]
    public void NewMini_IsConfirmedWithoutWaitingAWholeInterval()
    {
        using var camera = new FakeCamera { MiniOnTable = true };
        using var store = new DetectionStore();
        using var service = Start(camera, store, new CameraSettings { Enabled = true, IntervalSeconds = 5 });

        Assert.That(WaitFor(() => store.Snapshot().Length == 1, 3000), Is.True);
        var (dets, crops) = store.SnapshotFrame();
        Assert.That(dets[0].Center.X, Is.EqualTo(480).Within(4));
        Assert.That(crops[0], Is.Not.Null, "its picture comes along");
    }

    [Test]
    public void StandingMini_KeepsItsPlaceOnTheScreen_WhenTheMapMoves()
    {
        var rect = new RectangleF(0, 0, 960, 540);
        using var camera = new FakeCamera { MiniOnTable = true };
        using var store = new DetectionStore();
        using var service = Start(camera, store, new CameraSettings { Enabled = true, IntervalSeconds = 0.5 }, () => rect);
        Assert.That(WaitFor(() => store.Snapshot().Length == 1, 3000), Is.True);

        rect = new RectangleF(500, 0, 960, 540);

        Assert.That(WaitFor(() => store.Snapshot().Any(d => Math.Abs(d.Center.X - 980) < 4), 3000), Is.True);
        Assert.That(store.Snapshot().Length, Is.EqualTo(1), "nothing is left at the old map position");
    }

    [Test]
    public void LockExposure_LocksOnceAfterTheWarmUp()
    {
        using var camera = new FakeCamera();
        using var store = new DetectionStore();
        var clock = Stopwatch.StartNew();
        using var service = Start(camera, store,
            new CameraSettings { Enabled = true, IntervalSeconds = 0.5, LockExposure = true });

        Assert.That(WaitFor(() => camera.ExposureLocked, 3000), Is.True);
        Assert.That(clock.ElapsedMilliseconds, Is.GreaterThanOrEqualTo(600));
        Thread.Sleep(1200);
        Assert.That(camera.ExposureLocks, Is.EqualTo(1));
    }

    [Test]
    public void LockExposure_TurnedOff_GoesBackToAutomatic()
    {
        using var camera = new FakeCamera();
        using var store = new DetectionStore();
        var settings = new CameraSettings { Enabled = true, IntervalSeconds = 0.5, LockExposure = true };
        using var service = Start(camera, store, settings);
        Assert.That(WaitFor(() => camera.ExposureLocked, 3000), Is.True);

        settings.LockExposure = false;

        Assert.That(WaitFor(() => !camera.ExposureLocked, 3000), Is.True);
    }

    [Test]
    public void ExposureIsLeftAlone_ByDefault()
    {
        using var camera = new FakeCamera();
        using var store = new DetectionStore();
        using var service = Start(camera, store, new CameraSettings { Enabled = true, IntervalSeconds = 0.5 });

        Thread.Sleep(1500);

        Assert.That(camera.ExposureLocks, Is.EqualTo(0));
    }
}
