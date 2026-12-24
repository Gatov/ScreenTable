using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using NUnit.Framework;
using ScreenMap.Controls;
using ScreenMap.Logic;
using ScreenMap.Logic.Tools;

namespace ScreenMap.Tests;

[TestFixture, Apartment(ApartmentState.STA)]
public class UndoTests
{
    private string _dir;
    private string _mapFile;
    private MapTable _table;
    private GmMap Gm => _table.Gm;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "UndoTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _mapFile = Path.Combine(_dir, "map.png");
        using (var bmp = new Bitmap(400, 400, PixelFormat.Format32bppArgb))
        {
            for (int y = 0; y < 400; y++)
            for (int x = 0; x < 400; x++)
                bmp.SetPixel(x, y, Color.FromArgb(x / 2, y / 2, (x + y) / 4));
            bmp.Save(_mapFile, ImageFormat.Png);
        }
        _table = new MapTable(_mapFile);
    }

    [TearDown]
    public void TearDown()
    {
        _table.Dispose();
        Directory.Delete(_dir, true);
    }

    // What the GM and the players see, and what would be saved.
    private static string State(MapTable table)
    {
        using var gm = table.GmImage();
        using var players = table.PlayerImage();
        return Hash(gm) + Hash(players) + Newtonsoft.Json.JsonConvert.SerializeObject(table.Gm.Info);
    }

    private static string Hash(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(Point.Empty, bmp.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[data.Stride * data.Height];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bmp.UnlockBits(data);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) + "\n";
    }

    private static readonly TestCaseData[] Edits =
    {
        new TestCaseData((Action<GmMap>)(m => m.RevealAt(new PointF(230, 210), 60, true))).SetName("Undo_Reveal"),
        new TestCaseData((Action<GmMap>)(m => m.RevealAt(new PointF(190, 210), 60, false))).SetName("Undo_Hide"),
        new TestCaseData((Action<GmMap>)(m => m.RevealAll())).SetName("Undo_RevealAll"),
        new TestCaseData((Action<GmMap>)(m => m.MarkAt(new PointF(220, 200), 40, Color.Red.ToArgb()))).SetName("Undo_Mark"),
        new TestCaseData((Action<GmMap>)(m => m.RemoveMarkAt(new PointF(200, 250)))).SetName("Undo_RemoveMark"),
        new TestCaseData((Action<GmMap>)(m => m.SetGrid(3, 4, 30))).SetName("Undo_Grid"),
    };

    [TestCaseSource(nameof(Edits))]
    public void UndoAndRedo_RestoreEverything(Action<GmMap> edit)
    {
        Gm.RevealAt(new PointF(180, 200), 80, true);
        Gm.RevealAt(new PointF(200, 220), 50, false);
        Gm.MarkAt(new PointF(200, 250), 30, Color.Lime.ToArgb());
        var before = State(_table);

        edit(Gm);
        var after = State(_table);
        Assert.That(after, Is.Not.EqualTo(before));

        Gm.SaveMapInfo();
        Gm.Undo();
        Assert.That(State(_table), Is.EqualTo(before));
        Assert.That(Gm.IsDirty, Is.True, "undo is saved too");

        Gm.Redo();
        Assert.That(State(_table), Is.EqualTo(after));
    }

    [Test]
    public void UndoEverything_ThenRedoEverything()
    {
        var start = State(_table);
        Gm.RevealAt(new PointF(180, 200), 80, true);
        Gm.RevealAll();
        Gm.RevealAt(new PointF(200, 200), 80, false);
        Gm.MarkAt(new PointF(200, 200), 30, Color.Lime.ToArgb());
        var end = State(_table);

        while (Gm.CanUndo) Gm.Undo();
        Assert.That(State(_table), Is.EqualTo(start));

        while (Gm.CanRedo) Gm.Redo();
        Assert.That(State(_table), Is.EqualTo(end));
    }

    [Test]
    public void DraggedStroke_IsOneStep()
    {
        var start = State(_table);
        using var view = new GmMapView();
        using var tool = new DefaultTool(Gm, view);
        tool.OnMouseDown(new PointF(150, 200), MouseButtons.Left, Keys.None);
        for (int x = 160; x <= 250; x += 10)
            tool.OnMouseMove(new PointF(x, 200), MouseButtons.Left, Keys.None);
        tool.OnMouseUp(new PointF(250, 200), MouseButtons.Left, Keys.None);
        Assert.That(Gm.Info.History, Has.Count.GreaterThan(1));

        Gm.Undo();

        Assert.That(State(_table), Is.EqualTo(start));
        Assert.That(Gm.CanUndo, Is.False);
    }

    [Test]
    public void UndoInTheMiddleOfAStroke_KeepsLaterPaintingSeparate()
    {
        var start = State(_table);
        Gm.BeginStroke();
        Gm.RevealAt(new PointF(180, 200), 40, true);
        Gm.Undo();
        Gm.RevealAt(new PointF(200, 200), 40, true);
        Gm.RevealAt(new PointF(220, 200), 40, true);
        Gm.EndStroke();
        Assert.That(Gm.Info.History, Has.Count.EqualTo(2));

        Gm.Undo();

        Assert.That(State(_table), Is.EqualTo(start));
    }

    [Test]
    public void NewEdit_DropsRedo()
    {
        Gm.RevealAt(new PointF(180, 200), 40, true);
        Gm.Undo();
        Assert.That(Gm.CanRedo, Is.True);

        Gm.RevealAt(new PointF(220, 200), 40, true);

        Assert.That(Gm.CanRedo, Is.False);
    }

    [Test]
    public void OpeningAMap_StartsWithNothingToUndo()
    {
        Gm.RevealAt(new PointF(180, 200), 40, true);
        Gm.SaveMapInfo();

        Gm.LoadMap(_mapFile);

        Assert.That((Gm.CanUndo, Gm.CanRedo), Is.EqualTo((false, false)));
        Assert.That(Gm.Info.History.Single().Value, Is.EqualTo(40));
    }

    [Test]
    public void ReopenedMap_LooksTheSame()
    {
        Gm.RevealAt(new PointF(180, 200), 80, true);
        Gm.RevealAt(new PointF(200, 220), 50, false);
        Gm.SaveMapInfo();
        var saved = State(_table);

        using var reopened = new MapTable(_mapFile);

        Assert.That(State(reopened), Is.EqualTo(saved));
    }
}
