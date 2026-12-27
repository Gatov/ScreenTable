using System.Collections.Generic;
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

/// <summary>Pictures that several fixtures need: samples of real tables, and rendered scenes.</summary>
internal static class TestImages
{
    private static string SamplePath(string folder, string file) =>
        Path.Combine(TestContext.CurrentContext.TestDirectory, "SampleFrames", folder, file);

    public static Mat LoadFrame(string folder, string file)
    {
        var frame = Cv2.ImRead(SamplePath(folder, file));
        Assert.That(frame.Empty(), Is.False, "sample frame missing: " + file);
        return frame;
    }

    public static Bitmap LoadView(string folder, string file) => new(SamplePath(folder, file));

    /// <summary>A frame and the player view it was filmed from, saved by the camera preview.</summary>
    public static (Mat frame, Bitmap view) LoadCapture(string stamp) =>
        (LoadFrame("ScreenMapCaptures", $"frame-{stamp}.png"), LoadView("ScreenMapCaptures", $"view-{stamp}.png"));

    public static Mat ToBgr(Bitmap bmp)
    {
        using var bgra = BitmapConverter.ToMat(bmp);
        return bgra.CvtColor(ColorConversionCodes.BGRA2BGR);
    }

    /// <summary>The empty test scene as a perfect camera sees it.</summary>
    public static Mat FilmScene(int width, int height)
    {
        using var scene = TestSceneRenderer.RenderScene(new Size(width, height));
        return ToBgr(scene);
    }

    public static string Describe(IEnumerable<FigurineDetection> dets) =>
        string.Join(" ", dets.Select(d => $"({d.Center.X:F0},{d.Center.Y:F0} r{d.Radius:F0} s{d.Score:F0})"));

    /// <summary>A map of one color, without fog, centered in the player view.</summary>
    public static PlayersMap RevealedPlayersMap(int width, int height, Color color, GridDataMessage grid)
    {
        var map = new PlayersMap();
        using (var image = new Bitmap(width, height))
        using (var file = new MemoryStream())
        {
            using (var g = Graphics.FromImage(image)) g.Clear(color);
            image.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            file.Position = 0;
            map.Initialize(file, "map");
        }
        map.UpdateGrid(grid);
        map.CenterAt(new PointF(width / 2f, height / 2f));
        map.RevealAll();
        return map;
    }
}

/// <summary>A camera that films the same picture all the time.</summary>
internal sealed class StillCamera(Mat picture) : ICameraSource
{
    private readonly Mat _buffer = new();
    public bool IsOpen => true;

    public bool TryGrab(out Mat frame)
    {
        picture.CopyTo(_buffer);
        frame = _buffer;
        return true;
    }

    public void Dispose() { }
}
