using System;
using System.IO;
using System.Windows.Forms;

namespace ScreenMap.Logic;

/// <summary>Saves the map a moment after it changes. Works on the UI thread, like all map edits.</summary>
public sealed class MapAutoSaver : IDisposable
{
    private readonly GmMap _map;
    private readonly Timer _timer;

    /// <summary>Raised after each attempt, with the error, or null when it was saved.</summary>
    public event Action<Exception> SaveAttempted;

    public MapAutoSaver(GmMap map, int delayMs = 3000)
    {
        _map = map;
        _timer = new Timer { Interval = delayMs };
        _timer.Tick += OnTick;
        _map.Changed += OnMapChanged;
    }

    // Does not restart a running timer: long painting must still be saved along the way.
    private void OnMapChanged() => _timer.Start();

    private void OnTick(object sender, EventArgs e)
    {
        _timer.Stop();
        if (!_map.IsDirty) return;
        Exception error = null;
        try
        {
            _map.SaveMapInfo();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex;
            _timer.Start(); // try again
        }
        SaveAttempted?.Invoke(error);
    }

    public void Dispose()
    {
        _map.Changed -= OnMapChanged;
        _timer.Dispose();
    }
}
