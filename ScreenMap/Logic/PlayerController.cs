using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using ScreenMap.Controls;
using ScreenMap.Vision;
using ScreenMap.Logic.Messages;

namespace ScreenMap.Logic;

public class PlayerController
{
    private PlayersMapView _mapView;
    PlayersMap _playersMap;

    private readonly object _snapshotLock = new();
    private byte[] _cachedSnapshot;
    private Size _cachedSize;
    private volatile bool _snapshotDirty = true;

    public Action<MapMessage> OnMessage;

    private DetectionStore _detectionStore;
    private Func<bool> _showFigurines;
    public void SetDetectionOverlay(DetectionStore store, Func<bool> showFigurines)
    {
        _detectionStore = store;
        _showFigurines = showFigurines;
        _playersMap?.SetDetectionOverlay(store, showFigurines);
    }

    public void InvalidateSnapshot() => _snapshotDirty = true;

    // Returns a cached PNG if the map state is unchanged since the last render.
    // Safe to call from any thread; lets the web server skip the UI-thread round-trip.
    public byte[] TryGetCachedSnapshotPng(Size size)
    {
        lock (_snapshotLock)
        {
            if (!_snapshotDirty && _cachedSnapshot != null && _cachedSize == size)
                return _cachedSnapshot;
        }
        return null;
    }

    /// <summary>Render a snapshot bitmap for off-screen consumers (e.g. camera detection).
    /// Caller owns and must dispose the returned bitmap. Returns null if no map is loaded.</summary>
    public Bitmap RenderSnapshotBitmap(Size size, bool includeDetections = true)
    {
        return _playersMap?.RenderSnapshot(size, includeDetections);
    }

    public RectangleF GetSnapshotViewRect(Size size)
    {
        return _playersMap?.GetSnapshotViewRect(size) ?? RectangleF.Empty;
    }

    public float GetPixelsPerCell(Size size)
    {
        return _playersMap?.PixelsPerCell(size) ?? 0f;
    }

    public GridLines? GetSnapshotGrid(Size size) => _playersMap?.GetSnapshotGrid(size);

    public SizeF GetScreenSize() => _playersMap?.ScreenSize ?? SizeF.Empty;

    public PlayersMap PlayersMap => _playersMap;

    /// <summary>Swaps the player-facing view between the normal map and what a calibration step
    /// needs, then forces an immediate repaint so a frame grabbed right after this call
    /// shows the new content. Must be called on the UI thread.</summary>
    public void ShowCalibrationScreen(CalibrationScreen screen)
    {
        if (_mapView == null) return;
        _mapView.CalibrationScreen = screen;
        _mapView.Invalidate();
        _mapView.Update();
    }

    public byte[] RenderSnapshotPng(Size size)
    {
        using var bitmap = _playersMap?.RenderSnapshot(size);
        if (bitmap == null) return null;
        using var ms = new MemoryStream();
        bitmap.Save(ms, ImageFormat.Png);
        var bytes = ms.ToArray();
        lock (_snapshotLock)
        {
            _cachedSnapshot = bytes;
            _cachedSize = size;
            _snapshotDirty = false;
        }
        return bytes;
    }
    public PlayerController()
    {
    }
    public void SetView(PlayersMapView mapView)
    {
        if (_playersMap != null)
        {
            _playersMap.OnMessage -= Publish;
            _playersMap.OnRectUpdated -= OnMapDirty;
            _playersMap.Dispose();
        }
        _mapView = mapView;
        _playersMap = new PlayersMap();
        _playersMap.OnMessage += Publish;
        _playersMap.OnRectUpdated += OnMapDirty;
        if (_detectionStore != null)
            _playersMap.SetDetectionOverlay(_detectionStore, _showFigurines);
    }

    private void OnMapDirty(RectangleF _) => _snapshotDirty = true;
    private void Publish(MapMessage obj)
    {
        OnMessage?.Invoke(obj);
    }
    public void ProcessMessage(MapMessage message)
    {
        switch (message)
        {
            case RevealAtMessage revealAt: _playersMap.RevealAt(revealAt.Location, revealAt.BrushSize, revealAt.Reveal);
                break; 
            case RevealAllMessage: _playersMap.RevealAll();
                break;
            case RestoreFogMessage fog: _playersMap.RestoreFog(fog);
                break;
            case MarkAtMessage markAt: _playersMap.MarkAt(markAt);
                break; 
            case NewImageMessage newImg: using (var ms = new MemoryStream(newImg.Data)) _playersMap.Initialize(ms, newImg.Name);
                _mapView.SetMap(_playersMap);
                break;
            case  GridDataMessage gridData:
                _playersMap.UpdateGrid(gridData);
                break;
            case GridVisibilityMessage gridVis:
                _playersMap.SetGridVisible(gridVis.ShowGrid);
                break;
            case GridStyleMessage gridStyle:
                _playersMap.SetGridStyle(gridStyle.Style);
                break;
            case ZoomMessage zoomMessage:
                _playersMap.UpdateZoom(zoomMessage);
                break;

            case CenterAtMessage centerAt: _playersMap.CenterAt(centerAt.Location);
                break;
        }
    }

    
}