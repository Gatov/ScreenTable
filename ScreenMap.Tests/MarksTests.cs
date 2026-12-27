using System.Drawing;
using System.Linq;
using System.Threading;
using NUnit.Framework;

namespace ScreenMap.Tests;

[TestFixture, Apartment(ApartmentState.STA)]
public class MarksTests : MapFileTests
{
    private static readonly int MarkColor = Color.FromArgb(255, 255, 0, 0).ToArgb();
    // PlayersMap starts centered here, so it is the middle of every snapshot.
    private static readonly PointF ViewCenter = new(200, 200);


    private string CreateSavedMapWithMark()
    {
        var file = CreateMap(Color.Blue, "marked");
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
        using var table = new MapTable(CreateMap(Color.Blue, "first"));
        table.Gm.MarkAt(ViewCenter, 30, MarkColor);
        Assert.That(table.PlayerPixel().ToArgb(), Is.EqualTo(MarkColor), "mark is shown first");

        table.Gm.LoadMap(CreateMap(Color.Blue, "second"));

        Assert.That(table.PlayerPixel().ToArgb(), Is.EqualTo(Color.Tan.ToArgb()));
    }
}
