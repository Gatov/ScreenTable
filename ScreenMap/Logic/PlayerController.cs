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

    private readonly object _snapshotLock = new();
    private byte[] _cachedSnapshot;
    private Size _cachedSize;
    private volatile bool _snapshotDirty = true;

    public event Action<MapMessage> OnMessage;

    public PlayersMap PlayersMap { get; } = new();

    public PlayerController()
    {
        PlayersMap.OnMessage += m => OnMessage?.Invoke(m);
        PlayersMap.OnRectUpdated += _ => InvalidateSnapshot();
    }

    public void SetView(PlayersMapView mapView) => _mapView = mapView;

    public void InvalidateSnapshot() => _snapshotDirty = true;

    /// <summary>The player view as a PNG, or null when no map is loaded. Called on web server threads: only
    /// drawing goes through <paramref name="onUiThread"/>, and nothing does while the map is unchanged.</summary>
    public byte[] GetSnapshotPng(Size size, Func<Func<Bitmap>, Bitmap> onUiThread)
    {
        lock (_snapshotLock) // viewers that ask at the same time share one picture
        {
            if (!_snapshotDirty && _cachedSnapshot != null && _cachedSize == size)
                return _cachedSnapshot;
            using var bitmap = onUiThread(() =>
            {
                var picture = PlayersMap.RenderSnapshot(size);
                _snapshotDirty = false; // edits also happen on the UI thread, so none is missed
                return picture;
            });
            if (bitmap == null) return null;
            using var ms = new MemoryStream();
            bitmap.Save(ms, ImageFormat.Png);
            _cachedSize = size;
            return _cachedSnapshot = ms.ToArray();
        }
    }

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

    public void ProcessMessage(MapMessage message)
    {
        switch (message)
        {
            case RevealAtMessage m: PlayersMap.RevealAt(m.Location, m.BrushSize, m.Reveal); break;
            case RevealAllMessage: PlayersMap.RevealAll(); break;
            case RestoreFogMessage m: PlayersMap.RestoreFog(m); break;
            case AddMarkMessage m: PlayersMap.AddMark(m.Mark); break;
            case RemoveMarkMessage m: PlayersMap.RemoveMark(m.Mark); break;
            case NewImageMessage m:
                using (var ms = new MemoryStream(m.Data)) PlayersMap.Initialize(ms, m.Name);
                _mapView.SetMap(PlayersMap);
                break;
            case GridDataMessage m: PlayersMap.UpdateGrid(m); break;
            case GridVisibilityMessage m: PlayersMap.SetGridVisible(m.ShowGrid); break;
            case GridStyleMessage m: PlayersMap.SetGridStyle(m.Style); break;
            case ZoomMessage m: PlayersMap.UpdateZoom(m); break;
            case CenterAtMessage m: PlayersMap.CenterAt(m.Location); break;
        }
    }
}
