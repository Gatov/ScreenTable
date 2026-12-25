using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using NUnit.Framework;
using ScreenMap.Logic;

namespace ScreenMap.Tests;

[TestFixture, Apartment(ApartmentState.STA)]
public class GridStyleTests
{
    private string _dir;
    private string _mapFile;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "GridStyleTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _mapFile = Path.Combine(_dir, "map.png");
        using var bmp = new Bitmap(400, 400, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.Black);
        bmp.Save(_mapFile, ImageFormat.Png);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, true);

    [Test]
    public void DefaultStyle_IsHalfTransparentAndThin()
    {
        var style = new GridStyle(GridStyle.DefaultLevel);
        Assert.That((style.Color.A, style.Thickness), Is.EqualTo(((byte)128, 1f)));
    }

    [Test]
    public void EachStep_RaisesOpacityFirstAndThicknessOnlyWhenOpaque()
    {
        for (int level = GridStyle.MinLevel; level < GridStyle.MaxLevel; level++)
        {
            var style = new GridStyle(level);
            var next = new GridStyle(level + 1);
            if (style.Color.A < 255)
            {
                Assert.That(next.Color.A, Is.GreaterThan(style.Color.A), $"level {level}");
                Assert.That(next.Thickness, Is.EqualTo(1f), $"level {level}");
            }
            else
            {
                Assert.That(next.Color.A, Is.EqualTo(255), $"level {level}");
                Assert.That(next.Thickness, Is.GreaterThan(style.Thickness), $"level {level}");
            }
        }
        Assert.That(new GridStyle(GridStyle.MinLevel).Color.A, Is.GreaterThan(0), "never invisible");
        Assert.That(new GridStyle(GridStyle.MaxLevel).Thickness, Is.GreaterThan(1f));
    }

    [Test]
    public void Level_StaysInRange()
    {
        using var map = new GmMap();
        Assert.That(() => map.SetGridLevel(5), Throws.Nothing, "no map");
        map.LoadMap(_mapFile);

        map.SetGridLevel(GridStyle.MaxLevel + 1);
        Assert.That(map.Info.GridLevel, Is.EqualTo(GridStyle.MaxLevel));

        map.SetGridLevel(GridStyle.MinLevel - 1);
        Assert.That(map.Info.GridLevel, Is.EqualTo(GridStyle.MinLevel));
    }

    [Test]
    public void SettingTheSameLevel_IsNotAnEdit()
    {
        using var map = new GmMap();
        map.LoadMap(_mapFile);

        map.SetGridLevel(GridStyle.DefaultLevel);

        Assert.That(map.IsDirty, Is.False);
    }

    [Test]
    public void Level_IsSavedWithTheMap()
    {
        using (var map = new GmMap())
        {
            map.LoadMap(_mapFile);
            map.SaveMapInfo();
            map.SetGridLevel(GridStyle.DefaultLevel + 1);
            Assert.That(map.IsDirty, Is.True);
            map.SaveMapInfo();
        }

        using var reopened = new GmMap();
        reopened.LoadMap(_mapFile);
        Assert.That(reopened.Info.GridLevel, Is.EqualTo(GridStyle.DefaultLevel + 1));
    }

    [Test]
    public void StrongerGrid_CoversMoreInBothViews()
    {
        using var table = new MapTable(_mapFile);
        table.Gm.RevealAll();
        table.Gm.SetGridVisible(true);
        var (gmBefore, playerBefore) = Measure(table);

        table.Gm.SetGridLevel(GridStyle.MaxLevel);

        var (gmAfter, playerAfter) = Measure(table);
        Assert.That(gmAfter, Is.GreaterThan(gmBefore * 2));
        Assert.That(playerAfter, Is.GreaterThan(playerBefore * 2));
    }

    private static (long gm, long player) Measure(MapTable table)
    {
        using var gm = table.GmImage();
        using var player = table.PlayerImage();
        return (Yellow(gm), Yellow(player));
    }

    // Only the grid is yellow: the map is black, and the players' corner markers are black and white.
    private static long Yellow(Bitmap bmp)
    {
        long sum = 0;
        for (int x = 0; x < bmp.Width; x += 2)
            for (int y = 0; y < bmp.Height; y += 2)
            {
                var pixel = bmp.GetPixel(x, y);
                sum += pixel.R - pixel.B;
            }
        return sum;
    }
}
