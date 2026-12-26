using System;
using System.Drawing;
using System.Drawing.Imaging;
using DevExpress.Utils.Drawing;
using ScreenMap.Controls;
using ScreenMap.Logic;
using ScreenMap.Logic.Messages;

namespace ScreenMap.Tests;

/// <summary>A GM map wired to a player view the same way GMMainForm wires them.</summary>
internal sealed class MapTable : IDisposable
{
    // Big enough to show a whole 400 x 400 map at the default cell size, before any painting.
    private readonly PlayersMapView _view = new() { ClientSize = new Size(750, 750) };
    private readonly PlayerController _controller = new();
    public GmMap Gm { get; } = new();

    public MapTable(string file)
    {
        _controller.SetView(_view);
        Gm.OnMessage += _controller.ProcessMessage;
        _controller.OnMessage += m =>
        {
            Gm.ProcessMessage(m);
            PlayerMessage?.Invoke(m);
        };
        Gm.LoadMap(file);
        Gm.SetGridVisible(false); // grid lines would land on sampled pixels
    }

    /// <summary>Raised for each message from the player view to the GM.</summary>
    public event Action<MapMessage> PlayerMessage;

    public PlayersMapView PlayerView => _view;

    public PlayersMap PlayersMap => _controller.PlayersMap;

    public Color PlayerPixel()
    {
        using var bmp = PlayerImage();
        return bmp.GetPixel(200, 200);
    }

    public Bitmap PlayerImage() =>
        _controller.RenderSnapshotBitmap(new Size(400, 400), includeDetections: false);

    public Color GmPixel(int x, int y)
    {
        using var bmp = GmImage();
        return bmp.GetPixel(x, y);
    }

    public Bitmap GmImage()
    {
        var bmp = new Bitmap(400, 400, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        using (var cache = new GraphicsCache(g))
            Gm.Draw(cache, new Rectangle(0, 0, 400, 400), drawFog: true);
        return bmp;
    }

    public void Dispose()
    {
        Gm.Dispose();
        _controller.PlayersMap.Dispose();
        _view.Dispose();
    }
}
