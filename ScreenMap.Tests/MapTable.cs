using System;
using System.Drawing;
using System.Drawing.Imaging;
using DevExpress.Utils.Drawing;
using ScreenMap.Controls;
using ScreenMap.Logic;

namespace ScreenMap.Tests;

/// <summary>A GM map wired to a player view the same way GMMainForm wires them.</summary>
internal sealed class MapTable : IDisposable
{
    private readonly PlayersMapView _view = new();
    private readonly PlayerController _controller = new();
    public GmMap Gm { get; } = new();

    public MapTable(string file)
    {
        _controller.SetView(_view);
        Gm.OnMessage += _controller.ProcessMessage;
        Gm.LoadMap(file);
        Gm.SetGridVisible(false); // grid lines would land on sampled pixels
    }

    public Color PlayerPixel()
    {
        using var bmp = _controller.RenderSnapshotBitmap(new Size(400, 400), includeDetections: false);
        return bmp.GetPixel(200, 200);
    }

    public Color GmPixel(int x, int y)
    {
        using var bmp = new Bitmap(400, 400, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        using (var cache = new GraphicsCache(g))
            Gm.Draw(cache, new Rectangle(0, 0, 400, 400), drawFog: true);
        return bmp.GetPixel(x, y);
    }

    public void Dispose()
    {
        Gm.Dispose();
        _controller.PlayersMap.Dispose();
        _view.Dispose();
    }
}
