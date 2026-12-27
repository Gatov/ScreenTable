using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using ScreenMap.Vision;
using ScreenMap.Logic.Messages;
namespace ScreenMap.Logic;

public class PlayersMap : IDisposable
{
    private Bitmap _playersImage;
    private Image _originalMap; // shared with the GM's map, which disposes it
    private TextureBrush _revealBrush;
    private Bitmap _revealTexture;
    private TextureBrush _semiRevealBrush;
    private Bitmap _semiRevealTexture;
    public event Action<RectangleF> OnRectUpdated;
    public event Action<MapMessage> OnMessage;
    private MapInfo _mapInfo = new MapInfo();
    private SolidBrush _hideBrush;
    private float _zoomFactor = 1; 
    private PointF _centerUnscaled = new PointF(200,200);
    private float _lastDpiX = 90;
    private float _lastDpiY = 90;
    private SizeF _lastClientSize = new SizeF(100,100);
    private RectangleF _publishedViewArea;
    private Color _fogOfWar = Color.Tan;
    private bool _showGrid = true;
    private GridStyle _gridStyle = new(GridStyle.DefaultLevel);

    private DetectionStore _detectionStore;
    private Func<bool> _showFigurines;
    public string Name { get; private set; }

    public void SetDetectionOverlay(DetectionStore store, Func<bool> showFigurines)
    {
        _detectionStore = store;
        _showFigurines = showFigurines;
    }


    /// <param name="map">Must not be disposed before the next call.</param>
    public void Initialize(Image map, string name)
    {
        Dispose(); // the previous map's pictures
        _mapInfo.Marks.Clear(); // they belong to the previous map
        _originalMap = map;
        _playersImage = new Bitmap(_originalMap.Width, _originalMap.Height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(_playersImage))
            g.Clear(_fogOfWar);
        InitializeBrushes(_originalMap);
        NotifyUpdate();
        Name = name;

    }

    private void NotifyUpdate(RectangleF? rc = null)
    {
        if(rc ==null)
            OnRectUpdated?.Invoke(RectangleF.Empty);
        else
        {
            var rectInOriginal = GetViewArea();
            var translated = rc.Value.Translate(-rectInOriginal.X, -rectInOriginal.Y);
            var scaledRect = translated.Scale(ZoomX, ZoomY);
            OnRectUpdated?.Invoke(scaledRect);
        }
    }
    

    public void RevealAt(PointF unscaledPoint, float brushSize, bool revealAtReveal)
    {
        var rect = unscaledPoint.RectByCenter(brushSize);
        using (Graphics g = Graphics.FromImage(_playersImage))
            DrawStroke(g, rect, revealAtReveal);

        NotifyUpdate(rect);
    }

    // Never draws outside the rect: that is what the GM view shows as revealed or hidden.
    private void DrawStroke(Graphics g, RectangleF rect, bool reveal)
    {
        g.CompositingMode = CompositingMode.SourceOver;
        if (reveal)
        {
            // The soft edge lies inside the brush.
            var inner = rect;
            inner.Inflate(-0.1f * rect.Width, -0.1f * rect.Height);
            g.FillEllipse(_semiRevealBrush, rect);
            g.FillEllipse(_revealBrush, inner);
        }
        else
        {
            g.FillEllipse(_hideBrush, rect);
        }
    }

    public void RevealAll()
    {
        using (Graphics g = Graphics.FromImage(_playersImage))
            DrawWholeMap(g);
        NotifyUpdate();
    }

    // Draws the original directly: the reveal brushes are semitransparent and would leave a fog tint.
    private void DrawWholeMap(Graphics g) =>
        g.DrawImage(_originalMap, new Rectangle(0, 0, _playersImage.Width, _playersImage.Height));

    public void RestoreFog(RestoreFogMessage fog)
    {
        using (Graphics g = Graphics.FromImage(_playersImage))
        {
            g.SetClip(fog.Area);
            g.Clear(_fogOfWar); // only inside the clip
            foreach (var op in fog.Strokes)
            {
                if (op.Type == OperationType.RevealAll) DrawWholeMap(g);
                else DrawStroke(g, op.Bounds, op.Type == OperationType.RevealAt);
            }
        }
        NotifyUpdate(fog.Area);
    }

    public void OnPaint(Graphics g, SizeF clientSize)
    {
        _lastDpiX = g.DpiX;
        _lastDpiY = g.DpiY;
        _lastClientSize = clientSize;
        PublishViewArea();
        // The player screen is what the detection camera films — it must NEVER show the
        // detection overlay, or the circles get filmed back in and pollute detection.
        // The overlay is added only off-screen for the web/GM (RenderSnapshot).
        RenderToGraphics(g, clientSize, includeDetections: false, asFilmed: false);
    }

    // Renders the area on the player screen into an output of the given pixel size. The output
    // resolution is decoupled from the map extent, so a low-res snapshot shows exactly the
    // same region as the full-res player screen — essential for the detector to align the
    // warped camera frame against this reference.
    private void RenderToGraphics(Graphics g, SizeF outputSize, bool includeDetections, bool asFilmed)
    {
        if (_playersImage == null) return;
        if (_mapInfo.CellSize <= 0)
        {
            g.DrawImage(_playersImage, 0, 0);
            MarkerRenderer.DrawCornerFiducials(g, outputSize, ScreenSize);
            return;
        }

        var area = GetViewArea();
        float zoomX = outputSize.Width / area.Width;
        float zoomY = outputSize.Height / area.Height;

        g.ScaleTransform(zoomX, zoomY);
        g.TranslateTransform(-area.X, -area.Y);
        g.CompositingMode = CompositingMode.SourceOver;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.DrawImage(_playersImage, area, area, GraphicsUnit.Pixel);
        foreach (var mark in _mapInfo.Marks)
        {
            var markColor = Color.FromArgb(mark.ArgbColor);
            using var brush = new SolidBrush(markColor);
            g.FillEllipse(brush, mark.Bounds);
            using var pen = new Pen(Color.FromArgb(200, markColor), 1f / zoomX);
            g.DrawEllipse(pen, mark.Bounds);
        }
        if (_showGrid)
        {
            if (asFilmed) DrawGridAsFilmed(g, area);
            else DrawGrid(g, area, zoomX, zoomY);
        }
        if (includeDetections)
            DetectionOverlay.Draw(g, _detectionStore, _showFigurines, Math.Max(1f / zoomX, 0.5f));
        g.ResetTransform();
        MarkerRenderer.DrawCornerFiducials(g, outputSize, ScreenSize);
    }

    private void DrawGrid(Graphics g, RectangleF area, float zoomX, float zoomY)
    {
        // A thick line can reach into the view from just outside it.
        using (var pen = new Pen(_gridStyle.Color, GridLineWidth(zoomY)))
        {
            for (float i = _mapInfo.OffsetX; i < area.Right + pen.Width; i += _mapInfo.CellSize)
                g.DrawLine(pen, i, area.Y, i, area.Bottom);
        }
        using (var pen = new Pen(_gridStyle.Color, GridLineWidth(zoomX)))
        {
            for (float i = _mapInfo.OffsetY; i < area.Bottom + pen.Width; i += _mapInfo.CellSize)
                g.DrawLine(pen, area.X, i, area.Right, i);
        }
    }

    /// <summary>Draws the grid as a camera sees it on the player screen. The usual line width depends on the
    /// zoom, so in a much smaller picture the lines would come out too wide. Here they keep their width from
    /// the screen, and lines thinner than a pixel become fainter, which a pen cannot do.</summary>
    private void DrawGridAsFilmed(Graphics g, RectangleF area)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using var brush = new SolidBrush(_gridStyle.Color);
        float width = GridLineWidth(ZoomY);
        for (float i = _mapInfo.OffsetX; i < area.Right + width; i += _mapInfo.CellSize)
            g.FillRectangle(brush, i - width / 2, area.Y, width, area.Height);
        width = GridLineWidth(ZoomX);
        for (float i = _mapInfo.OffsetY; i < area.Bottom + width; i += _mapInfo.CellSize)
            g.FillRectangle(brush, area.X, i - width / 2, area.Width, width);
        g.Restore(state);
    }

    // In map pixels, for a picture with the given number of pixels per map pixel.
    private float GridLineWidth(float zoom) => Math.Min(1.5f, 3f / zoom) * _gridStyle.Thickness;

    /// <param name="includeDetections">False for the picture that the detector compares with the filmed screen.</param>
    public Bitmap RenderSnapshot(Size size, bool includeDetections = true)
    {
        if (_playersImage == null) return null;
        var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Color.Black);
        RenderToGraphics(g, size, includeDetections, asFilmed: !includeDetections);
        return bitmap;
    }

    /// <summary>Size in pixels of the player screen, from its last paint.</summary>
    public SizeF ScreenSize => _lastClientSize;

    /// <summary>The map area shown in a snapshot, in map pixels, whatever its size. Empty when no map is
    /// loaded or CellSize is invalid.</summary>
    public RectangleF GetSnapshotViewRect() =>
        _playersImage == null || _mapInfo.CellSize <= 0 ? RectangleF.Empty : GetViewArea();

    /// <summary>Detection-space pixels for one grid cell (one 2.5 cm token) in a snapshot of the
    /// given size — i.e. CellSize scaled by the snapshot's zoom. Returns 0 when no map/grid, so the
    /// detector falls back to pixel-area sizing. Averages the two axes: they differ when the snapshot
    /// aspect differs from that of the player view.</summary>
    public float PixelsPerCell(Size snapshotSize)
    {
        var area = GetSnapshotViewRect();
        if (area.Width <= 0 || area.Height <= 0) return 0f;
        return (snapshotSize.Width / area.Width + snapshotSize.Height / area.Height) / 2f * _mapInfo.CellSize;
    }

    /// <summary>Where a snapshot of the given size shows grid lines, or null when it shows none.</summary>
    public GridLines? GetSnapshotGrid(Size snapshotSize)
    {
        var area = GetSnapshotViewRect();
        if (!_showGrid || area.Width <= 0 || area.Height <= 0) return null;
        float zoomX = snapshotSize.Width / area.Width, zoomY = snapshotSize.Height / area.Height;
        return new GridLines((_mapInfo.OffsetX - area.X) * zoomX, (_mapInfo.OffsetY - area.Y) * zoomY,
            _mapInfo.CellSize * zoomX, _mapInfo.CellSize * zoomY, GridLineWidth(ZoomX) * zoomX);
    }

    public void SetGridVisible(bool show)
    {
        _showGrid = show;
        NotifyUpdate();
    }

    public void SetGridStyle(GridStyle style)
    {
        _gridStyle = style;
        NotifyUpdate();
    }

    /// <summary>The map area on the player screen, in map pixels. It depends only on zoom, center and the
    /// last paint, so a picture of any size that shows this area covers the same part of the map.</summary>
    private RectangleF GetViewArea()
    {
        var width = _lastClientSize.Width / ZoomX;
        var height = _lastClientSize.Height / ZoomY;
        return new RectangleF(_centerUnscaled.X - width / 2, _centerUnscaled.Y - height / 2, width, height);
    }

    private float ZoomY => _lastDpiY/_mapInfo.CellSize * _zoomFactor;

    private float ZoomX => _lastDpiX/_mapInfo.CellSize * _zoomFactor;

    private void InitializeBrushes(Image newMap)
    {
        _revealBrush = FogUtil.CreateSemitransparentBrushFromImage(newMap, 0.8f, out _revealTexture);
        _semiRevealBrush = FogUtil.CreateSemitransparentBrushFromImage(newMap, 0.2f, out _semiRevealTexture);
        _hideBrush = new SolidBrush( _fogOfWar);
    }

    public void Dispose()
    {
        _playersImage?.Dispose();
        _revealBrush?.Dispose();
        _revealTexture?.Dispose();
        _semiRevealBrush?.Dispose();
        _semiRevealTexture?.Dispose();
        _hideBrush?.Dispose();
    }

    public void CenterAt(PointF centerAtLocation)
    {
        _centerUnscaled = centerAtLocation;
        NotifyUpdate();
        PublishViewArea();
    }

    public void UpdateVisibleArea(int clientSizeWidth, int clientSizeHeight)
    {
        if (clientSizeWidth <= 0 || clientSizeHeight <= 0) return; // minimized
        _lastClientSize = new SizeF(clientSizeWidth, clientSizeHeight);
        PublishViewArea();
    }

    // Tells the GM view what the players see, whenever that changes.
    private void PublishViewArea()
    {
        if (_playersImage == null || _mapInfo.CellSize <= 0) return;
        var area = GetViewArea();
        if (area == _publishedViewArea) return;
        _publishedViewArea = area;
        OnMessage?.Invoke(new ClientRectangleMessage(area));
    }

    public void UpdateGrid(GridDataMessage gridData)
    {
        _mapInfo.CellSize = gridData.CellSize;
        _mapInfo.OffsetX = gridData.OffsetX;
        _mapInfo.OffsetY = gridData.OffsetY;
        NotifyUpdate();
        PublishViewArea();
    }

    public void UpdateZoom(ZoomMessage zoomMessage)
    {
        _zoomFactor = zoomMessage.Zoom;
        NotifyUpdate();
        PublishViewArea();
    }

    public void AddMark(Mark mark)
    {
        _mapInfo.Marks.Add(mark);
        NotifyUpdate(mark.Bounds);
    }

    public void RemoveMark(Mark mark)
    {
        if (_mapInfo.Marks.Remove(mark)) NotifyUpdate(mark.Bounds);
    }
}