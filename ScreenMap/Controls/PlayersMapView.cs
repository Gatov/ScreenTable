using System;
using System.Drawing;
using System.Windows.Forms;
using ScreenMap.Logic;
using ScreenMap.Vision;
// ReSharper disable LocalizableElement

namespace ScreenMap.Controls;

public class PlayersMapView : UserControl
{
    private PlayersMap _map;

    /// <summary>When not None, paint shows this instead of the normal map, so the camera captures
    /// it while it faces the (real, physical) screen this control renders to. Set/cleared by
    /// <see cref="ScreenMap.Logic.PlayerController.ShowCalibrationScreen"/>.</summary>
    public CalibrationScreen CalibrationScreen { get; set; }

    public PlayersMapView()
    {
        AutoScaleMode = AutoScaleMode.Font;
        DoubleBuffered = true;
        Paint+= OnPaint;
        SizeChanged += (sender, args) => UpdateVisibleArea();
    }
    
    public void SetMap(PlayersMap map)
    {
        if (_map != null)
            _map.OnRectUpdated -= SafeUpdate;
        _map = map;
        var form = FindForm();
        if (form != null)
            form.Text = $"Players:{map.Name}";

        _map.OnRectUpdated += SafeUpdate;

        UpdateVisibleArea();
    }

    private void SafeUpdate(RectangleF rc)
    {
        if (InvokeRequired)
            Invoke(() => SafeUpdate(rc));
        else
        {
            if(rc.IsEmpty)
                Invalidate();
            else
                Invalidate(Rectangle.Ceiling(rc));
        }
    }
    private void OnPaint(object sender, PaintEventArgs e)
    {
        switch (CalibrationScreen)
        {
            case CalibrationScreen.Board:
                CalibrationPatternRenderer.DrawCalibrationBoard(e.Graphics, ClientSize);
                return;
            case CalibrationScreen.Black:
                CalibrationPatternRenderer.DrawBlackScreen(e.Graphics, ClientSize);
                return;
        }
        _map?.OnPaint(e.Graphics, ClientSize);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    { // no background painting
    }
    
    private void UpdateVisibleArea()
    {
        if (_map != null)
        {
            _map.UpdateVisibleArea(ClientSize.Width, ClientSize.Height);
            Invalidate();
        }
    }
}