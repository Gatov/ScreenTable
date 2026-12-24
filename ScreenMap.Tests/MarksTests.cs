using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;

namespace ScreenMap.Tests;

[TestFixture, Apartment(ApartmentState.STA)]
public class MarksTests
{
    private static readonly int MarkColor = Color.FromArgb(255, 255, 0, 0).ToArgb();
    // PlayersMap starts centered here, so it is the middle of every snapshot.
    private static readonly PointF ViewCenter = new(200, 200);

    private string _dir;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "MarksTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, true);

    private string CreateMap(string name)
    {
        var file = Path.Combine(_dir, name + ".png");
        using var bmp = new Bitmap(400, 400, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.Blue);
        bmp.Save(file, ImageFormat.Png);
        return file;
    }

    private string CreateSavedMapWithMark()
    {
        var file = CreateMap("marked");
        using var table = new MapTable(file);
        table.Gm.MarkAt(ViewCenter, 30, MarkColor);
        table.Gm.SaveMapInfo();
        return file;
    }

    [Test]
    public void Mark_IsRestoredWithAllItsFieldsAfterReopen()
    {
        using var reopened = new MapTable(CreateSavedMapWithMark());

        var mark = reopened.Gm.Info.Marks.Single();
        Assert.That((mark.X, mark.Y, mark.Radius, mark.ArgbColor, mark.Id),
            Is.EqualTo((200f, 200f, 30, MarkColor, 1)));
    }

    [Test]
    public void SavedMark_IsShownToPlayersAfterReopen()
    {
        using var reopened = new MapTable(CreateSavedMapWithMark());

        Assert.That(reopened.PlayerPixel().ToArgb(), Is.EqualTo(MarkColor));
    }

    [Test]
    public void SavedMark_CanBeRemovedFromPlayersAfterReopen()
    {
        using var reopened = new MapTable(CreateSavedMapWithMark());
        Assert.That(reopened.PlayerPixel().ToArgb(), Is.EqualTo(MarkColor), "mark is shown first");

        reopened.Gm.RemoveMarkAt(ViewCenter);

        Assert.That(reopened.PlayerPixel().ToArgb(), Is.EqualTo(Color.Tan.ToArgb()));
    }

    [Test]
    public void LoadingAnotherMap_ClearsThePreviousMapsMarks()
    {
        using var table = new MapTable(CreateMap("first"));
        table.Gm.MarkAt(ViewCenter, 30, MarkColor);
        Assert.That(table.PlayerPixel().ToArgb(), Is.EqualTo(MarkColor), "mark is shown first");

        table.Gm.LoadMap(CreateMap("second"));

        Assert.That(table.PlayerPixel().ToArgb(), Is.EqualTo(Color.Tan.ToArgb()));
    }
}
