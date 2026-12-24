using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ScreenMap.Logic;
using ScreenMap.Vision;
// ReSharper disable LocalizableElement

namespace ScreenMap.Controls;

public partial class PlayersMapView : UserControl
{
    private PlayersMap _map;

    /// <summary>When true, paint shows the lens-calibration chessboard instead of the normal
    /// map, so the camera captures the board while it faces the (real, physical) screen this
    /// control renders to. Set/cleared by <see cref="ScreenMap.Logic.PlayerController.SetShowCalibrationBoard"/>.</summary>
    public bool ShowCalibrationBoard { get; set; }

    public PlayersMapView()
    {
        InitializeComponent();
        DoubleBuffered = true;
        Paint+= OnPaint;
        Load += OnLoad;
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

        DoubleBuffered = true;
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
        if (ShowCalibrationBoard)
        {
            CalibrationPatternRenderer.DrawCalibrationBoard(e.Graphics, ClientSize);
            return;
        }
        if (_map != null)
        {
            _map.OnPaint(e.Graphics, ClientSize);
        }
    }
    private void OnLoad(object sender, EventArgs e)
    {
        if (Screen.AllScreens.Length > 1)
        {
            var secondary = Screen.AllScreens.First(x => !x.Primary);
            Location = secondary.Bounds.Location;
            //Bounds = secondary.Bounds;
        }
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