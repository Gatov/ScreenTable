using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using NUnit.Framework;

namespace ScreenMap.Tests;

/// <summary>Gives each test an empty folder for its map files.</summary>
public abstract class MapFileTests
{
    protected string Dir { get; private set; }

    [SetUp]
    public void CreateDir() => Dir = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), GetType().Name + "_" + Guid.NewGuid().ToString("N"))).FullName;

    [TearDown]
    public void DeleteDir() => Directory.Delete(Dir, true);

    /// <summary>Saves a picture of one color (transparent by default) to use as a map.</summary>
    protected string CreateMap(Color color = default, string name = "map", int width = 400, int height = 400,
        Action<Bitmap> paint = null)
    {
        var file = Path.Combine(Dir, name + ".png");
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(color);
        paint?.Invoke(bmp);
        bmp.Save(file, ImageFormat.Png);
        return file;
    }
}
