using System.Drawing;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using ScreenMap.Vision;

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
}
