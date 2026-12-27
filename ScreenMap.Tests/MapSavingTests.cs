using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using NUnit.Framework;
using ScreenMap.Logic;

namespace ScreenMap.Tests;

[TestFixture, Apartment(ApartmentState.STA)]
public class MapSavingTests : MapFileTests
{
    private string _mapFile;
    private string JsonFile => Path.Combine(Dir, "map.json");

    [SetUp]
    public void SetUp() => _mapFile = CreateMap();

    private static readonly TestCaseData[] Edits =
    {
        new TestCaseData((Action<GmMap>)(m => m.RevealAt(new PointF(50, 50), 40, true))).SetName("Dirty_AfterReveal"),
        new TestCaseData((Action<GmMap>)(m => m.RevealAll())).SetName("Dirty_AfterRevealAll"),
        new TestCaseData((Action<GmMap>)(m => m.MarkAt(new PointF(50, 50), 40, 1))).SetName("Dirty_AfterMark"),
        new TestCaseData((Action<GmMap>)(m => m.UpdateInfo())).SetName("Dirty_AfterGridChange"),
        new TestCaseData((Action<GmMap>)(m => m.CenterAt(new PointF(50, 50)))).SetName("Dirty_AfterCentering"),
    };

    [TestCaseSource(nameof(Edits))]
    public void Edit_MakesMapDirtyUntilSaved(Action<GmMap> edit)
    {
        using var map = new GmMap();
        map.LoadMap(_mapFile);
        int changes = 0;
        map.Changed += () => changes++;

        edit(map);
        Assert.That(map.IsDirty, Is.True);
        Assert.That(changes, Is.GreaterThan(0));

        map.SaveMapInfo();
        Assert.That(map.IsDirty, Is.False);
    }

    [Test]
    public void RemovingAMark_MakesMapDirty()
    {
        using var map = new GmMap();
        map.LoadMap(_mapFile);
        map.MarkAt(new PointF(50, 50), 40, 1);
        map.SaveMapInfo();

        map.RemoveMarkAt(new PointF(50, 50));

        Assert.That(map.IsDirty, Is.True);
    }

    [Test]
    public void LoadingASavedMap_DoesNotCountAsAnEdit()
    {
        using (var map = new GmMap())
        {
            map.LoadMap(_mapFile);
            map.RevealAll();
            map.RevealAt(new PointF(50, 50), 40, false);
            map.SaveMapInfo();
        }

        using var reopened = new GmMap();
        int changes = 0;
        reopened.Changed += () => changes++;
        reopened.LoadMap(_mapFile);

        Assert.That(reopened.IsDirty, Is.False);
        Assert.That(changes, Is.Zero);
    }

    [Test]
    public void FailedSave_KeepsOldFileAndStaysDirty()
    {
        using var map = new GmMap();
        map.LoadMap(_mapFile);
        map.RevealAll();
        map.SaveMapInfo();
        var before = File.ReadAllText(JsonFile);
        map.MarkAt(new PointF(50, 50), 40, 1);

        using (new FileStream(JsonFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.That(() => map.SaveMapInfo(), Throws.InstanceOf<SystemException>());

        Assert.That(File.ReadAllText(JsonFile), Is.EqualTo(before));
        Assert.That(map.IsDirty, Is.True);
    }

    [Test]
    public void Save_LeavesOnlyTheImageAndTheJson()
    {
        using var map = new GmMap();
        map.LoadMap(_mapFile);
        map.SaveMapInfo();

        Assert.That(Directory.GetFiles(Dir).Select(Path.GetFileName), Is.EquivalentTo(new[] { "map.png", "map.json" }));
    }

    [Test]
    public void FailedLoad_KeepsTheCurrentMapSaveable()
    {
        var notAnImage = Path.Combine(Dir, "notes.txt");
        File.WriteAllText(notAnImage, "not an image");
        using var map = new GmMap();
        map.LoadMap(_mapFile);
        map.RevealAll();

        Assert.That(() => map.LoadMap(notAnImage), Throws.InstanceOf<InvalidDataException>());
        map.SaveMapInfo();

        Assert.That(File.Exists(Path.Combine(Dir, "notes.json")), Is.False);
        using var reopened = new GmMap();
        reopened.LoadMap(_mapFile);
        Assert.That(reopened.Info.History.Single().Type, Is.EqualTo(OperationType.RevealAll));
    }

    [Test]
    public void Loaded_IsRaisedOnlyWhenAMapOpens()
    {
        var notAnImage = Path.Combine(Dir, "notes.txt");
        File.WriteAllText(notAnImage, "not an image");
        using var map = new GmMap();
        int loaded = 0;
        map.Loaded += () => loaded++;

        Assert.That(() => map.LoadMap(notAnImage), Throws.InstanceOf<InvalidDataException>());
        Assert.That((loaded, map.Info), Is.EqualTo((0, (MapInfo)null)));

        map.LoadMap(_mapFile);
        Assert.That(loaded, Is.EqualTo(1));
    }

    [Test]
    public void EmptyJson_FailsToLoadAndIsNotOverwritten()
    {
        File.WriteAllText(JsonFile, "");
        using var map = new GmMap();

        Assert.That(() => map.LoadMap(_mapFile), Throws.InstanceOf<InvalidDataException>());
        Assert.That(File.ReadAllText(JsonFile), Is.Empty);
    }

    [Test]
    public void CopiedMapFolder_SavesIntoTheCopy()
    {
        using (var map = new GmMap())
        {
            map.LoadMap(_mapFile);
            map.SaveMapInfo();
        }
        var original = File.ReadAllText(JsonFile);
        var copyDir = Directory.CreateDirectory(Path.Combine(Dir, "copy")).FullName;
        File.Copy(_mapFile, Path.Combine(copyDir, "map.png"));
        File.Copy(JsonFile, Path.Combine(copyDir, "map.json"));

        using (var map = new GmMap())
        {
            map.LoadMap(Path.Combine(copyDir, "map.json"));
            map.RevealAll();
            map.SaveMapInfo();
        }

        Assert.That(File.ReadAllText(JsonFile), Is.EqualTo(original), "the original is untouched");
        Assert.That(File.ReadAllText(Path.Combine(copyDir, "map.json")), Is.Not.EqualTo(original));
    }

    private static bool PumpUntil(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!done() && DateTime.UtcNow < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
        return done();
    }

    [Test]
    public void AutoSaver_SavesShortlyAfterAnEdit()
    {
        using var map = new GmMap();
        using var saver = new MapAutoSaver(map, delayMs: 30);
        map.LoadMap(_mapFile);

        map.RevealAll();

        Assert.That(PumpUntil(() => File.Exists(JsonFile)), Is.True);
        Assert.That(map.IsDirty, Is.False);
    }

    [Test]
    public void AutoSaver_ReportsFailureThenRetries()
    {
        using var map = new GmMap();
        using var saver = new MapAutoSaver(map, delayMs: 30);
        Exception last = null;
        saver.SaveAttempted += ex => last = ex;
        map.LoadMap(_mapFile);
        map.SaveMapInfo();

        using (new FileStream(JsonFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            map.RevealAll();
            Assert.That(PumpUntil(() => last != null), Is.True, "failure is reported");
        }

        Assert.That(PumpUntil(() => !map.IsDirty), Is.True, "saved once the file is free");
        Assert.That(last, Is.Null);
    }
}
