using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using ScreenMap.Logic;

namespace ScreenMap.Tests;

[TestFixture, Apartment(ApartmentState.STA)]
public class RevealAllTests
{
    private static readonly Color MapColor = Color.FromArgb(255, 0, 0, 255);
    // PlayersMap starts centered here, so it is the middle of every snapshot.
    private static readonly PointF ViewCenter = new(200, 200);

    private string _dir;
    private string _mapFile;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "RevealAllTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _mapFile = Path.Combine(_dir, "map.png");
        using var bmp = new Bitmap(400, 400, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(MapColor);
        bmp.Save(_mapFile, ImageFormat.Png);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, true);

    [Test]
    public void RevealAll_ShowsMapToPlayersWithNoFogTint()
    {
        using var table = new MapTable(_mapFile);
        Assert.That(table.PlayerPixel(), Is.Not.EqualTo(MapColor), "starts fogged");

        table.Gm.RevealAll();

        Assert.That(table.PlayerPixel(), Is.EqualTo(MapColor));
    }

    [Test]
    public void RevealAll_ClearsGmFogUpToTheCorners()
    {
        using var table = new MapTable(_mapFile);
        Assert.That(table.GmPixel(5, 5), Is.Not.EqualTo(MapColor), "starts fogged");

        table.Gm.RevealAll();

        Assert.That(table.GmPixel(5, 5), Is.EqualTo(MapColor));
        Assert.That(table.GmPixel(395, 395), Is.EqualTo(MapColor));
    }

    [Test]
    public void RevealAll_ReplacesEarlierStrokesInHistory()
    {
        using var table = new MapTable(_mapFile);
        table.Gm.RevealAt(new PointF(50, 50), 40, true);
        table.Gm.RevealAt(new PointF(90, 90), 40, false);

        table.Gm.RevealAll();

        Assert.That(table.Gm.Info.History.Select(o => o.Type), Is.EqualTo(new[] { OperationType.RevealAll }));
    }

    [Test]
    public void RevealAll_SurvivesSaveAndReopen()
    {
        using (var table = new MapTable(_mapFile))
        {
            table.Gm.RevealAll();
            table.Gm.SaveMapInfo();
        }

        using var reopened = new MapTable(_mapFile);
        Assert.That(reopened.PlayerPixel(), Is.EqualTo(MapColor));
        Assert.That(reopened.GmPixel(5, 5), Is.EqualTo(MapColor));
    }

    [Test]
    public void HideAfterRevealAll_SurvivesSaveAndReopen()
    {
        using (var table = new MapTable(_mapFile))
        {
            table.Gm.RevealAll();
            table.Gm.RevealAt(ViewCenter, 100, false);
            table.Gm.SaveMapInfo();
        }

        using var reopened = new MapTable(_mapFile);
        Assert.That(reopened.PlayerPixel().ToArgb(), Is.EqualTo(Color.Tan.ToArgb()), "hidden spot is fog again");
        Assert.That(reopened.GmPixel(200, 200), Is.Not.EqualTo(MapColor), "GM sees the hidden spot as fogged");
        Assert.That(reopened.GmPixel(5, 5), Is.EqualTo(MapColor), "the rest stays revealed");
    }

    [Test]
    public void ExistingJsonWithBrushStrokes_KeepsItsFog()
    {
        File.WriteAllText(Path.Combine(_dir, "map.json"),
            "{\"FileName\":\"map.png\",\"CellSize\":48.0,\"History\":[" +
            "{\"X\":200.0,\"Y\":200.0,\"Type\":0,\"Value\":100}," +
            "{\"X\":300.0,\"Y\":300.0,\"Type\":0,\"Value\":60}," +
            "{\"X\":300.0,\"Y\":300.0,\"Type\":1,\"Value\":60}]}");

        using var table = new MapTable(_mapFile);

        Assert.That(table.GmPixel(200, 200), Is.EqualTo(MapColor), "revealed stroke");
        Assert.That(table.GmPixel(300, 300), Is.Not.EqualTo(MapColor), "hidden stroke");
        Assert.That(table.GmPixel(5, 5), Is.Not.EqualTo(MapColor), "never revealed");
    }

    [Test]
    public void RevealAll_WithNoMapLoaded_DoesNothing()
    {
        using var gm = new GmMap();
        bool sent = false;
        gm.OnMessage += _ => sent = true;

        Assert.DoesNotThrow(() => gm.RevealAll());
        Assert.That(sent, Is.False);
    }
}
