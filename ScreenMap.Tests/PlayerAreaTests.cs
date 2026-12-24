using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using NUnit.Framework;
using ScreenMap.Logic;
using ScreenMap.Logic.Messages;

namespace ScreenMap.Tests;

/// <summary>The GM view must show exactly what the players can see.</summary>
[TestFixture, Apartment(ApartmentState.STA)]
public class PlayerAreaTests
{
    private static readonly PointF ViewCenter = new(200, 200);
    private string _dir;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "PlayerAreaTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, true);

    private string CreateMap(string name, int width = 400, int height = 400)
    {
        var file = Path.Combine(_dir, name + ".png");
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.Blue);
        bmp.Save(file, ImageFormat.Png);
        return file;
    }

    private static RectangleF WatchArea(MapTable table, Action action)
    {
        var area = RectangleF.Empty;
        void OnMessage(MapMessage m) { if (m is ClientRectangleMessage r) area = r.Rectangle; }
        table.PlayerMessage += OnMessage;
        action();
        table.PlayerMessage -= OnMessage;
        return area;
    }

    [Test]
    public void DraggedReveal_ShowsPlayersNothingOutsideTheBrush()
    {
        using var table = new MapTable(CreateMap("map"));
        for (int x = 160; x <= 240; x += 5) // strokes overlap like they do while dragging
            table.Gm.RevealAt(new PointF(x, 200), 40, true);

        using var players = table.PlayerImage();
        int fog = Color.Tan.ToArgb();
        Assert.That(players.GetPixel(200, 200).ToArgb(), Is.Not.EqualTo(fog), "revealed in the middle");
        for (int y = 130; y < 270; y++)
            if (y is < 179 or > 221)
                Assert.That(players.GetPixel(200, y).ToArgb(), Is.EqualTo(fog), $"y={y}");
    }

    [Test]
    public void Hide_CoversTheRevealUnderIt()
    {
        using var table = new MapTable(CreateMap("map"));
        table.Gm.RevealAt(ViewCenter, 60, true);
        table.Gm.RevealAt(ViewCenter, 60, false);

        using var players = table.PlayerImage();
        for (int y = 140; y < 260; y++)
            Assert.That(players.GetPixel(200, y).ToArgb(), Is.EqualTo(Color.Tan.ToArgb()), $"y={y}");
    }

    [Test]
    public void NewMap_OpensInTheMiddle()
    {
        using var table = new MapTable(CreateMap("first"));

        var area = WatchArea(table, () => table.Gm.LoadMap(CreateMap("wide", 1000, 600)));

        Assert.That((area.X + area.Width / 2, area.Y + area.Height / 2), Is.EqualTo((500f, 300f)));
    }

    [Test]
    public void SavedMap_OpensWhereThePlayersLeftIt()
    {
        var file = CreateMap("map", 1000, 600);
        using (var table = new MapTable(file))
        {
            table.Gm.CenterAt(new PointF(700, 250));
            table.Gm.SaveMapInfo();
        }

        using var reopened = new MapTable(CreateMap("other"));
        var area = WatchArea(reopened, () => reopened.Gm.LoadMap(file));

        Assert.That((area.X + area.Width / 2, area.Y + area.Height / 2), Is.EqualTo((700f, 250f)));
    }

    [Test]
    public void SavedMap_OpensWithTheZoomThePlayersHad()
    {
        var file = CreateMap("map");
        RectangleF zoomed;
        using (var table = new MapTable(file))
        {
            zoomed = WatchArea(table, () => table.Gm.ZoomStep(5));
            Assert.That(table.Gm.IsDirty, Is.True, "the zoom is saved with the map");
            table.Gm.SaveMapInfo();
        }

        using var reopened = new MapTable(CreateMap("other"));
        var area = WatchArea(reopened, () => reopened.Gm.LoadMap(file));
        Assert.That(area, Is.EqualTo(zoomed));

        area = WatchArea(reopened, () => reopened.Gm.LoadMap(CreateMap("third")));
        Assert.That(area.Width, Is.EqualTo(zoomed.Width * 1.5f).Within(0.01f), "a map without a zoom opens at 100%");
    }

    [TestCase("{\"FileName\":\"map.png\"}")]
    [TestCase("{\"FileName\":\"map.png\",\"Center\":\"100, 100\"}", Description = "saved by an older version")]
    public void MapFileWithoutAPlayerView_OpensInTheMiddleAtFullZoom(string json)
    {
        var file = CreateMap("map");
        File.WriteAllText(Path.Combine(_dir, "map.json"), json);
        using var table = new MapTable(CreateMap("other", 1000, 600));

        var area = WatchArea(table, () => table.Gm.LoadMap(file));

        Assert.That(area, Is.EqualTo(new RectangleF(0, 0, 400, 400)));
    }

    [Test]
    public void ResizingThePlayerWindow_UpdatesTheArea()
    {
        using var table = new MapTable(CreateMap("map"));

        var area = WatchArea(table, () => table.PlayerView.ClientSize = new Size(1500, 750));

        Assert.That((area.Width, area.Height), Is.EqualTo((800f, 400f)));
    }

    [Test]
    public void ChangingTheGrid_UpdatesTheArea()
    {
        using var table = new MapTable(CreateMap("map"));

        var area = WatchArea(table, () => table.Gm.SetGrid(0, 0, 96)); // cells twice as big

        Assert.That((area.Width, area.Height), Is.EqualTo((800f, 800f)));
    }

    [Test]
    public void ClosingThePlayerWindow_OnlyHidesIt()
    {
        using var form = new PlayersForm(new PlayerController());
        form.Show();
        form.ShowFullscreen(Screen.PrimaryScreen.Bounds);

        form.Close();
        Assert.That((form.Visible, form.IsDisposed, form.IsFullscreen), Is.EqualTo((false, false, false)));

        form.Show();
        Assert.That(form.Visible, Is.True);
    }
}
