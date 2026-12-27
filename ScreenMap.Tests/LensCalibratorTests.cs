using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using ScreenMap.Vision;
using Point2f = OpenCvSharp.Point2f;
using Size = System.Drawing.Size;

namespace ScreenMap.Tests;

[TestFixture]
public class LensCalibratorTests
{
    [Test]
    public void CameraSettings_OldJsonWithoutNewFields_DefaultsToCenteredNoK2()
    {
        // A settings file written before this feature has no k2/center fields.
        const string legacyJson = "{ \"LensDistortionK1\": 0.05 }";
        var s = JsonConvert.DeserializeObject<CameraSettings>(legacyJson);

        Assert.That(s.LensDistortionK1, Is.EqualTo(0.05));
        Assert.That(s.LensDistortionK2, Is.EqualTo(0.0), "k2 defaults to 0 for old files");
        Assert.That(s.LensCenterXFrac, Is.EqualTo(0.5), "center X defaults to frame center");
        Assert.That(s.LensCenterYFrac, Is.EqualTo(0.5), "center Y defaults to frame center");
    }

    [Test]
    public void GetBoardCorners_ReturnsFullInnerGridWithinBounds()
    {
        var size = new SizeF(960, 540);
        var corners = CalibrationPatternRenderer.GetBoardCorners(size, out var rc);

        Assert.That(rc.Width, Is.EqualTo(CalibrationPatternRenderer.CornersWide));
        Assert.That(rc.Height, Is.EqualTo(CalibrationPatternRenderer.CornersHigh));
        Assert.That(corners.Count, Is.EqualTo(rc.Width * rc.Height));
        Assert.That(corners.All(p => p.X > 0 && p.X < 960 && p.Y > 0 && p.Y < 540), Is.True,
            "every corner lies inside the client area");
    }

    [Test]
    public void DrawCalibrationBoard_RendersADetectableChessboard()
    {
        var size = new System.Drawing.Size(960, 540);
        using var bmp = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(bmp))
            CalibrationPatternRenderer.DrawCalibrationBoard(g, size);

        using var bgra = BitmapConverter.ToMat(bmp);
        using var gray = bgra.CvtColor(ColorConversionCodes.BGRA2GRAY);
        var patternSize = new OpenCvSharp.Size(
            CalibrationPatternRenderer.CornersWide, CalibrationPatternRenderer.CornersHigh);
        bool found = Cv2.FindChessboardCorners(gray, patternSize, out var pts,
            ChessboardFlags.AdaptiveThresh | ChessboardFlags.NormalizeImage);

        Assert.That(found, Is.True, "the rendered board is detectable by OpenCV");
        Assert.That(pts.Length, Is.EqualTo(patternSize.Width * patternSize.Height));
    }

    // Forward radial distortion in normalized space (the model UndistortPoints inverts):
    // x_d = x_u * (1 + k1 r^2 + k2 r^4),  r^2 = x_u^2 + y_u^2.  Then map to pixels via K.
    private static List<Point2f> SynthesizeDetectedCorners(
        IReadOnlyList<PointF> knownScreen, Size frame,
        double cxFrac, double cyFrac, double k1, double k2)
    {
        double fx = frame.Width, fy = frame.Width;
        double cx = cxFrac * frame.Width, cy = cyFrac * frame.Height;

        // A fixed, mild homography from screen space to normalized ideal space (an arbitrary but
        // invertible nuisance the fit solves for). Here: center and scale the screen coordinates.
        double sw = frame.Width, sh = frame.Height;
        var detected = new List<Point2f>(knownScreen.Count);
        foreach (var p in knownScreen)
        {
            // screen -> normalized ideal (undistorted)
            double xu = (p.X / sw) - 0.5;
            double yu = (p.Y / sh) - 0.5;
            double r2 = xu * xu + yu * yu;
            double f = 1 + k1 * r2 + k2 * r2 * r2;
            double xd = xu * f, yd = yu * f;
            // normalized distorted -> pixel
            detected.Add(new Point2f((float)(fx * xd + cx), (float)(fy * yd + cy)));
        }
        return detected;
    }

    [Test]
    public void Calibrate_ZeroDistortion_RecoversCenteredNoDistortion()
    {
        var frame = new Size(1280, 720);
        var known = CalibrationPatternRenderer.GetBoardCorners(new SizeF(960, 540), out _);
        var detected = SynthesizeDetectedCorners(known, frame, 0.5, 0.5, 0.0, 0.0);

        var r = new LensCalibrator().Calibrate(detected, known, frame);

        Assert.That(r.Success, Is.True);
        Assert.That(r.Lens.K1, Is.EqualTo(0.0).Within(0.01));
        Assert.That(r.Lens.K2, Is.EqualTo(0.0).Within(0.02));
        Assert.That(r.Lens.CenterXFrac, Is.EqualTo(0.5).Within(0.02));
        Assert.That(r.Lens.CenterYFrac, Is.EqualTo(0.5).Within(0.02));
        Assert.That(r.RmsReprojPx, Is.LessThan(1.0));
    }

    [Test]
    public void Calibrate_OffCenterBarrel_RecoversKnownParameters()
    {
        var frame = new Size(1280, 720);
        var known = CalibrationPatternRenderer.GetBoardCorners(new SizeF(960, 540), out _);
        const double cx = 0.54, cy = 0.47, k1 = 0.12, k2 = 0.03;
        var detected = SynthesizeDetectedCorners(known, frame, cx, cy, k1, k2);

        var r = new LensCalibrator().Calibrate(detected, known, frame);

        Assert.That(r.Success, Is.True);
        Assert.That(r.Lens.K1, Is.EqualTo(k1).Within(0.02), "recovers k1");
        Assert.That(r.Lens.K2, Is.EqualTo(k2).Within(0.03), "recovers k2");
        Assert.That(r.Lens.CenterXFrac, Is.EqualTo(cx).Within(0.03), "recovers off-center cx");
        Assert.That(r.Lens.CenterYFrac, Is.EqualTo(cy).Within(0.03), "recovers off-center cy");
        Assert.That(r.RmsReprojPx, Is.LessThan(1.5));
    }

    // Negative k1 is what typical wide-angle webcams have.
    [TestCase(-0.4)]
    [TestCase(-0.2)]
    [TestCase(0.45)]
    public void Calibrate_StrongDistortion_IsActuallyCorrected(double k1)
    {
        var frame = new Size(1280, 720);
        var known = CalibrationPatternRenderer.GetBoardCorners(new SizeF(960, 540), out _);
        var detected = SynthesizeDetectedCorners(known, frame, 0.52, 0.48, k1, 0.0);

        var r = new LensCalibrator().Calibrate(detected, known, frame);

        Assert.That(r.Success, Is.True, r.Message);
        Assert.That(r.Lens.K1, Is.EqualTo(k1).Within(0.05));
        Assert.That(r.RmsReprojPx, Is.LessThan(0.3));
    }

    [Test]
    public void Calibrate_DistortionBeyondTheSearchRange_Fails()
    {
        var frame = new Size(1280, 720);
        var known = CalibrationPatternRenderer.GetBoardCorners(new SizeF(960, 540), out _);
        var detected = SynthesizeDetectedCorners(known, frame, 0.5, 0.5, 0.9, 0.0);

        var r = new LensCalibrator { MaxAcceptableRmsPx = double.MaxValue }.Calibrate(detected, known, frame);

        Assert.That(r.Success, Is.False);
        Assert.That(r.Message, Does.Contain("range"));
    }

    [Test]
    public void Calibrate_CornersThreePixelsOff_Fails()
    {
        var frame = new Size(960, 540);
        var known = CalibrationPatternRenderer.GetBoardCorners(new SizeF(960, 540), out _);
        // Alternating shifts cannot be explained by any lens or viewing angle.
        var detected = known.Select((p, i) => new Point2f(p.X + (i % 2 == 0 ? 3 : -3), p.Y)).ToList();

        var r = new LensCalibrator().Calibrate(detected, known, frame);

        Assert.That(r.Success, Is.False, r.Message);
    }

    [Test]
    public void Calibrate_FromPerspectiveWarpedBoardImage_RecoversNearZeroDistortion()
    {
        var size = new Size(960, 540);
        using var bmp = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(bmp))
            CalibrationPatternRenderer.DrawCalibrationBoard(g, size);

        using var bgra = BitmapConverter.ToMat(bmp);
        using var flat = bgra.CvtColor(ColorConversionCodes.BGRA2BGR);

        // Warp the flat, fronto-parallel board render through a mild, known perspective
        // homography to simulate an angled camera capture -- the right edge is foreshortened
        // relative to the left, as if the camera were off to one side of the screen. A genuinely
        // fronto-parallel capture (the old version of this test) gives the fit's homography stage
        // no projective information to separate from radial distortion, so it aliases a false k1
        // against the pure similarity transform; real perspective breaks that aliasing. The output
        // canvas is larger than the source so the warped board -- and all 9x6 inner corners --
        // stay comfortably inside the frame for detection.
        var canvasSize = new OpenCvSharp.Size(1400, 900);
        double mw = canvasSize.Width * 0.8, mh = mw * size.Height / size.Width;
        double ox = (canvasSize.Width - mw) / 2, oy = (canvasSize.Height - mh) / 2;
        const double angleOffset = 40; // px of foreshortening on the tilted edge
        var src = new[]
        {
            new Point2f(0, 0), new Point2f(size.Width, 0),
            new Point2f(size.Width, size.Height), new Point2f(0, size.Height),
        };
        var dst = new[]
        {
            new Point2f((float)(ox + angleOffset), (float)oy),
            new Point2f((float)(ox + mw), (float)(oy + angleOffset)),
            new Point2f((float)(ox + mw - angleOffset), (float)(oy + mh)),
            new Point2f((float)ox, (float)(oy + mh - angleOffset)),
        };
        using var persp = Cv2.GetPerspectiveTransform(src, dst);
        using var frame = new Mat();
        Cv2.WarpPerspective(flat, frame, persp, canvasSize,
            InterpolationFlags.Linear, BorderTypes.Constant, Scalar.All(255));

        var known = CalibrationPatternRenderer.GetBoardCorners(new SizeF(size.Width, size.Height),
            out var rc);
        var r = new LensCalibrator().Calibrate(frame, known, rc);

        Assert.That(r.Success, Is.True, "perspective-warped board calibrates");
        Assert.That(r.Lens.K1, Is.EqualTo(0.0).Within(0.03),
            "undistorted image under real perspective -> ~zero k1");
        Assert.That(r.Lens.K2, Is.EqualTo(0.0).Within(0.05),
            "undistorted image under real perspective -> ~zero k2");
        Assert.That(r.RmsReprojPx, Is.LessThan(3.0));
    }

    // Cross-checks that CalibrationPatternRenderer's analytic corner coordinates (used as the
    // "known" side of the fit) actually correspond to what OpenCV detects on the rendered board.
    // Matches by nearest neighbor rather than index, since detection order/orientation is not
    // guaranteed to line up with the analytic row-major order.
    [Test]
    public void GetBoardCorners_MatchesOpenCvDetectedCorners()
    {
        var size = new System.Drawing.Size(960, 540);
        using var bmp = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(bmp))
            CalibrationPatternRenderer.DrawCalibrationBoard(g, size);

        using var bgra = BitmapConverter.ToMat(bmp);
        using var gray = bgra.CvtColor(ColorConversionCodes.BGRA2GRAY);
        var patternSize = new OpenCvSharp.Size(
            CalibrationPatternRenderer.CornersWide, CalibrationPatternRenderer.CornersHigh);
        bool found = Cv2.FindChessboardCorners(gray, patternSize, out var detected,
            ChessboardFlags.AdaptiveThresh | ChessboardFlags.NormalizeImage);

        Assert.That(found, Is.True, "the rendered board is detectable by OpenCV");

        var analytic = CalibrationPatternRenderer.GetBoardCorners(new SizeF(960, 540), out _);

        Assert.That(detected.Length, Is.EqualTo(analytic.Count),
            "OpenCV detects the same number of corners as the analytic grid");

        const double tolerancePx = 2.0;
        foreach (var a in analytic)
        {
            double best = double.MaxValue;
            foreach (var d in detected)
            {
                double dx = d.X - a.X, dy = d.Y - a.Y;
                double dist = System.Math.Sqrt(dx * dx + dy * dy);
                if (dist < best) best = dist;
            }
            Assert.That(best, Is.LessThan(tolerancePx),
                $"analytic corner ({a.X:F1},{a.Y:F1}) has a detected corner within {tolerancePx}px");
        }
    }

    [Test]
    public void RenderAlignmentOverlay_WithMarkers_ReturnsBlendAtReferenceSize()
    {
        var size = new Size(960, 540);
        using var board = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(board))
            CalibrationPatternRenderer.DrawCalibrationBoard(g, size);
        using var bgra = BitmapConverter.ToMat(board);
        using var frame = bgra.CvtColor(ColorConversionCodes.BGRA2BGR);

        using var detector = new FigurineDetector();
        using var overlay = detector.RenderAlignmentOverlay(frame, board);

        Assert.That(overlay, Is.Not.Null, "markers present -> overlay produced");
        Assert.That(overlay.Width, Is.EqualTo(size.Width));
        Assert.That(overlay.Height, Is.EqualTo(size.Height));
    }

    [Test]
    public void RenderAlignmentOverlay_NoMarkers_ReturnsNull()
    {
        using var blank = new Mat(540, 960, MatType.CV_8UC3, Scalar.All(128));
        using var reference = new Bitmap(960, 540);
        using var detector = new FigurineDetector();
        var overlay = detector.RenderAlignmentOverlay(blank, reference);

        Assert.That(overlay, Is.Null, "no markers -> null");
    }
}
