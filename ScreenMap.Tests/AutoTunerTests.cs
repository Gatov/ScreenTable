using System.Collections.Generic;
using System.Drawing;
using System.IO;
using NUnit.Framework;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using ScreenMap.Vision;

namespace ScreenMap.Tests;

/// <summary>
/// Tests for the auto-adjust parameter search. <see cref="AutoTuner.SelectThreshold"/> is the
/// pure pick step: given the blob radii each candidate threshold produced, choose the sensitivity
/// (and min size) that isolates the single placed token. Grid-aware (radii measured in cells)
/// with a no-grid pixel-area fallback.
/// </summary>
[TestFixture]
public class AutoTunerTests
{
    private static (int, double[]) Row(int threshold, params double[] radii) => (threshold, radii);

    [Test]
    public void SelectThreshold_Grid_PicksCenterOfSingleTokenPlateau()
    {
        const float ppc = 20f; // one cell = 20 px; a 1-cell-wide token has radius ~10 px (diameter 20)
        var sweep = new List<(int, double[])>
        {
            Row(20, 10, 3, 3),  // 3 blobs: token + sub-cell noise
            Row(25, 10, 3),     // 2 blobs
            Row(30, 10),        // exactly the token (1 cell across)
            Row(35, 10.5),      // exactly the token
            Row(40, 10),        // exactly the token
            Row(45),            // nothing
        };

        var r = AutoTuner.SelectThreshold(sweep, ppc);

        Assert.That(r.Success, Is.True);
        Assert.That(r.DiffThreshold, Is.EqualTo(35), "center of the 30..40 single-token plateau");
        Assert.That(r.MinObjectCells, Is.EqualTo(0.63).Within(0.01), "0.6 safety buffer below the 1.05-cell token");
        Assert.That(r.BlobCount, Is.EqualTo(1));
        Assert.That(r.MinBlobAreaPx, Is.EqualTo(0), "px area is unused when the grid scale is known");
    }

    [Test]
    public void SelectThreshold_Grid_NoCleanSingle_FallsBackButStillSucceeds()
    {
        const float ppc = 20f;
        var sweep = new List<(int, double[])>
        {
            Row(20, 10, 6),
            Row(25, 10.5, 5),
            Row(30, 10, 7),
        };

        var r = AutoTuner.SelectThreshold(sweep, ppc);

        Assert.That(r.Success, Is.True, "best-effort: always returns a recommendation");
        Assert.That(r.MinObjectCells, Is.EqualTo(0.36).Within(0.01), "0.6 safety buffer below the ~0.6-cell token");
        Assert.That(r.Message, Does.Contain("blob"), "message flags the imperfect result");
    }

    [Test]
    public void SelectThreshold_NoGrid_UsesPixelAreaFallback()
    {
        var sweep = new List<(int, double[])>
        {
            Row(20, 30, 8),
            Row(25, 30),   // single blob, radius 30 -> area ~2827 px
            Row(30, 30),
            Row(35, 31),
            Row(40),
        };

        var r = AutoTuner.SelectThreshold(sweep, pixelsPerCell: 0f);

        Assert.That(r.Success, Is.True);
        Assert.That(r.DiffThreshold, Is.EqualTo(30), "center of the 25..35 single-blob plateau");
        Assert.That(r.MinObjectCells, Is.EqualTo(0.0), "cells are unknown without a grid scale");
        // Half the token's pixel area: pi * 31^2 * 0.5 ~= 1509, clamped to [200, 5000].
        Assert.That(r.MinBlobAreaPx, Is.InRange(1300, 1700));
    }

    [Test]
    public void SelectThreshold_EmptySweep_Aborts()
    {
        var r = AutoTuner.SelectThreshold(new List<(int, double[])>(), pixelsPerCell: 20f);
        Assert.That(r.Success, Is.False);
    }

    private static (Mat frame, Bitmap view) LoadCapture(string stamp)
    {
        string dir = Path.Combine(TestContext.CurrentContext.TestDirectory,
            "SampleFrames", "ScreenMapCaptures");
        var frame = Cv2.ImRead(Path.Combine(dir, $"frame-{stamp}.png"), ImreadModes.Color);
        var view = (Bitmap)Image.FromFile(Path.Combine(dir, $"view-{stamp}.png"));
        return (frame, view);
    }

    [Test]
    public void Tune_RealPair_OneToken_NoGrid_FindsSingleBlob()
    {
        var (frame, view) = LoadCapture("20260531-185301");
        using (frame)
        using (view)
        {
            var r = new AutoTuner().Tune(frame, view, pixelsPerCell: 0f);

            Assert.That(r.Success, Is.True);
            Assert.That(r.MinObjectCells, Is.EqualTo(0.0), "no grid scale -> pixel-area mode");
            Assert.That(r.DiffThreshold, Is.InRange(AutoTuner.MinThreshold, AutoTuner.MaxThreshold));
            Assert.That(r.MinBlobAreaPx, Is.GreaterThan(200));

            // The whole point: applying the recommended params isolates exactly the one token.
            using var tuned = new FigurineDetector
            {
                DiffThreshold = r.DiffThreshold,
                MinBlobAreaPx = r.MinBlobAreaPx
            };
            tuned.Detect(frame, view, out var dets);
            Assert.That(dets.Length, Is.EqualTo(1), "recommended params leave just the token");
        }
    }

    [Test]
    public void Tune_RealPair_OneToken_Grid_SetsOneCell()
    {
        var (frame, view) = LoadCapture("20260531-185301");
        using (frame)
        using (view)
        {
            // Measure the token's radius once, then set the cell scale so the token is one cell
            // across (diameter == 2 * radius).
            using var probe = new FigurineDetector { DiffThreshold = 80, MinBlobAreaPx = 1500 };
            probe.Detect(frame, view, out var dets);
            Assert.That(dets.Length, Is.EqualTo(1), "fixture has exactly one token");
            float ppc = dets[0].Radius * 2f;

            var r = new AutoTuner().Tune(frame, view, ppc);

            Assert.That(r.Success, Is.True);
            Assert.That(r.MinObjectCells, Is.EqualTo(0.59).Within(0.05), "0.6 safety buffer below the ~1-cell token");
            Assert.That(r.DiffThreshold, Is.InRange(AutoTuner.MinThreshold, AutoTuner.MaxThreshold));
        }
    }

    [Test]
    public void Tune_CleanScene_NoObject_ReportsNoToken()
    {
        // Reference and camera show the same clean scene (markers, no object). Markers align, but
        // there is no token-sized blob anywhere -> the tuner reports there is nothing to tune.
        using var view = TestSceneRenderer.RenderScene(new System.Drawing.Size(960, 540));
        using var cameraBgra = BitmapConverter.ToMat(TestSceneRenderer.RenderScene(new System.Drawing.Size(1280, 720)));
        using var camera = cameraBgra.CvtColor(ColorConversionCodes.BGRA2BGR);

        var r = new AutoTuner().Tune(camera, view, pixelsPerCell: 40f);

        Assert.That(r.Success, Is.False, "no object on the table -> nothing to tune");
        Assert.That(r.Message, Does.Contain("token"));
    }

    [Test]
    public void TuneDistortion_RealPair_ReturnsK1InRange()
    {
        var (frame, view) = LoadCapture("20260531-185301");
        using (frame)
        using (view)
        {
            var r = new AutoTuner().TuneDistortion(frame, view, pixelsPerCell: 0f);

            Assert.That(r.Success, Is.True, "markers visible -> distortion sweep succeeds");
            Assert.That(r.LensDistortionK1, Is.InRange(0.0, 0.2), "k1 stays within the swept range");
            // Distortion tune does not pick a sensitivity.
            Assert.That(r.DiffThreshold, Is.EqualTo(0));
        }
    }

    [Test]
    public void TuneSensitivity_RealPair_RespectsPassedK1()
    {
        var (frame, view) = LoadCapture("20260531-185301");
        using (frame)
        using (view)
        {
            using var probe = new FigurineDetector { DiffThreshold = 80, MinBlobAreaPx = 1500 };
            probe.Detect(frame, view, out var dets);
            float ppc = dets[0].Radius * 2f;

            const double k1 = 0.05;
            var r = new AutoTuner().TuneSensitivity(frame, view, ppc, k1);

            Assert.That(r.Success, Is.True);
            Assert.That(r.LensDistortionK1, Is.EqualTo(k1), "echoes the k1 it was told to use");
            Assert.That(r.DiffThreshold, Is.InRange(AutoTuner.MinThreshold, AutoTuner.MaxThreshold));
        }
    }

    /// <summary>Bends a straight image the way a lens would, so Undistort with the same model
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
    public void TuneSensitivity_AppliesTheWholeLensModel()
    {
        const double cx = 0.55, cy = 0.45, k1 = 0.05, k2 = 0.15;
        const float ppc = 40f;
        using var view = TestSceneRenderer.RenderScene(new System.Drawing.Size(960, 540));
        using var cameraView = (Bitmap)view.Clone();
        using (var g = Graphics.FromImage(cameraView))
        {
            // Here the two lens models give both a different size and a different sensitivity.
            using var pen = new Pen(Color.Black, 6);
            g.FillEllipse(Brushes.White, 300, 330, 40, 40);
            g.DrawEllipse(pen, 300, 330, 40, 40);
        }
        using var straightBgra = BitmapConverter.ToMat(cameraView);
        using var straight = straightBgra.CvtColor(ColorConversionCodes.BGRA2BGR);
        using var camera = Distort(straight, cx, cy, k1, k2);
        using var straightened = new Mat();
        FigurineDetector.Undistort(camera, straightened, cx, cy, k1, k2);
        var expected = new AutoTuner().TuneSensitivity(straightened, view, ppc, k1: 0);
        var k1Only = new AutoTuner().TuneSensitivity(camera, view, ppc, k1);
        Assert.That(expected.Success, Is.True, expected.Message);
        Assert.That(k1Only.TokenDiameterCells, Is.Not.EqualTo(expected.TokenDiameterCells),
            "the scene must be able to tell the two lens models apart");

        var r = new AutoTuner().TuneSensitivity(camera, view, ppc, cx, cy, k1, k2);

        Assert.That(r.TokenDiameterCells, Is.EqualTo(expected.TokenDiameterCells));
        Assert.That(r.DiffThreshold, Is.EqualTo(expected.DiffThreshold));
    }

    [Test]
    public void Detector_NonZeroK1_UndistortsAndStillDetects()
    {
        var (frame, view) = LoadCapture("20260531-185301");
        using (frame)
        using (view)
        {
            // A mild lens correction must not break the marker/warp pipeline.
            using var tuned = new FigurineDetector { DiffThreshold = 80, MinBlobAreaPx = 1500, LensDistortionK1 = 0.05 };
            var status = tuned.Detect(frame, view, out var dets);

            Assert.That(status, Is.EqualTo(DetectStatus.Ok), "markers still found after undistortion");
            Assert.That(dets.Length, Is.GreaterThanOrEqualTo(1), "the token survives the undistort path");
        }
    }

    [Test]
    public void Detector_OffCenterK2_UndistortsAndStillDetects()
    {
        var (frame, view) = LoadCapture("20260531-185301");
        using (frame)
        using (view)
        {
            // Full model: off-center principal point + second radial term must not break the pipeline.
            using var tuned = new FigurineDetector
            {
                DiffThreshold = 80,
                MinBlobAreaPx = 1500,
                LensDistortionK1 = 0.05,
                LensDistortionK2 = 0.01,
                LensCenterXFrac = 0.52,
                LensCenterYFrac = 0.48
            };
            var status = tuned.Detect(frame, view, out var dets);

            Assert.That(status, Is.EqualTo(DetectStatus.Ok), "markers still found after full undistortion");
            Assert.That(dets.Length, Is.GreaterThanOrEqualTo(1), "the token survives the full undistort path");
        }
    }

    [Test]
    public void Tune_MockFigurine_ReportsSuccess()
    {
        var size = new System.Drawing.Size(960, 540);
        using var view = TestSceneRenderer.RenderScene(size);
        using var cameraView = (Bitmap)view.Clone();
        using (var g = System.Drawing.Graphics.FromImage(cameraView))
        {
            using var brush = new System.Drawing.SolidBrush(System.Drawing.Color.White);
            using var pen = new System.Drawing.Pen(System.Drawing.Color.Black, 6);
            int r = 20;
            g.FillEllipse(brush, 480 - r, 270 - r, r * 2, r * 2);
            g.DrawEllipse(pen, 480 - r, 270 - r, r * 2, r * 2);
        }

        using var cameraBgra = BitmapConverter.ToMat(cameraView);
        using var camera = cameraBgra.CvtColor(ColorConversionCodes.BGRA2BGR);

        // 1. Without Grid (Pixel Area mode)
        var rNoGrid = new AutoTuner().Tune(camera, view, pixelsPerCell: 0f);
        Assert.That(rNoGrid.Success, Is.True, "NoGrid: AutoTuner failed to find the mock figurine");
        Assert.That(rNoGrid.BlobCount, Is.EqualTo(1));

        // 2. With Grid
        var rGrid = new AutoTuner().Tune(camera, view, pixelsPerCell: 20f);
        Assert.That(rGrid.Success, Is.True, "Grid: AutoTuner failed to find the mock figurine");
        Assert.That(rGrid.BlobCount, Is.EqualTo(1));
    }
}
