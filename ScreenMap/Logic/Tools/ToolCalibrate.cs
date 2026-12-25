using System;
using System.Drawing;
using System.Windows.Forms;
using DevExpress.Utils.Drawing;
using ScreenMap.Logic;

namespace ScreenTable.Tools;

public class ToolCalibrate : ITool, IKeyTool, ILensTool
{
    private readonly GmMap _map;
    //private MapInfo _doc;


    private readonly int _minCalibrationCellSize = 2;
    private MapInfo _mapInfo;
    private float _calibrationCellSize = 0;
    private PointF _calibrationStart;
    private PointF _calibrationCurrent;
    private bool _inSelection = false;
    private float _calibrationCells = 8;

    // Follows the mouse, and the corner that moves while the square is resized without it.
    public PointF? LensTarget { get; set; }

    public ToolCalibrate(GmMap map)
    {
        _map = map;
        _mapInfo = map.Info;
    }

    public void OnMouseDown(PointF unscaledPos, MouseButtons buttons, Keys modifiers)
    {
        //if (modifiers.HasFlag(Keys.Shift))
        {
            _calibrationStart = unscaledPos;
            _inSelection = true;
            RequiresRepaint?.Invoke(RectangleF.Empty); // full repaint
        }

    }

    public void OnMouseUp(PointF unscaledPos, MouseButtons buttons, Keys modifiers)
    {
        _calibrationCurrent = unscaledPos;
        _inSelection = false;
        // Cells are square, so show the square that is really used.
        Resize(0);
    }

    public void OnMouseMove(PointF unscaledPos, MouseButtons buttons, Keys modifiers)
    {
        LensTarget = unscaledPos;
        if (_inSelection)
        {
            _calibrationCurrent = unscaledPos;
            
            RequiresRepaint?.Invoke(RectangleF.Empty); // full repaint
        }
    }

    public void OnMouseWheel(int ticks, Keys modifiers)
    {
        if (modifiers.HasFlag(Keys.Shift))
        {
            Resize(ticks / 120);
        }
        else
        {
            // ReSharper disable once PossibleLossOfFraction
            _calibrationCells += ticks / 120;
            _calibrationCells = Math.Max(2, _calibrationCells);
            ApplySelection();
        }
    }

    // Side of the selected square; it may have been dragged in any direction.
    private float SelectionSize => Math.Min(Math.Abs(_calibrationCurrent.X - _calibrationStart.X),
        Math.Abs(_calibrationCurrent.Y - _calibrationStart.Y));

    /// <summary>Makes the selected square larger or smaller, keeping its starting corner.</summary>
    private void Resize(int pixels)
    {
        if (SelectionSize > 0)
        {
            float size = Math.Max(1, SelectionSize + pixels);
            _calibrationCurrent = new PointF(
                _calibrationStart.X + Math.Sign(_calibrationCurrent.X - _calibrationStart.X) * size,
                _calibrationStart.Y + Math.Sign(_calibrationCurrent.Y - _calibrationStart.Y) * size);
            if (pixels != 0) LensTarget = _calibrationCurrent;
        }
        ApplySelection();
    }

    private void ApplySelection()
    {
        float cellSize = SelectionSize / _calibrationCells;
        if (cellSize >= _minCalibrationCellSize) // ignores clicks and accidental tiny drags
        {
            _calibrationCellSize = cellSize;
            UpdateInfo();
        }
        RequiresRepaint?.Invoke(RectangleF.Empty); // full repaint
    }

    private void UpdateInfo()
    {
        if (_calibrationCellSize > 0)
        {
            _map.SetGrid((int)(_calibrationStart.X % _calibrationCellSize),
                (int)(_calibrationStart.Y % _calibrationCellSize), _calibrationCellSize);
        }
    }

    public event Action<RectangleF> RequiresRepaint;
    public bool DrawFog => false;

    public void OnPaint(Graphics graphics, Point unscaledCursorPoint)
    {
        //graphics.ScaleTransform(1, 1);
        //float minDistance = Math.Min(_calibrationCurrent.X - _calibrationStart.X,
         //   _calibrationCurrent.Y - _calibrationStart.Y);
        // we should fit at least _calibrationCells in this distance, se, limit the distance to be minimum _minCalibrationDistance
        using var pen = new Pen(Color.FromArgb(40, Color.Yellow), 1);
        using var cross = new Pen(Color.Orange, 1);
        var width = graphics.ClipBounds.Right;
        var height = graphics.ClipBounds.Bottom;

        if (_calibrationCellSize >= _minCalibrationCellSize && !_inSelection)
        {
            //_calibrationCellSize = minDistance / _calibrationCells; // we will fit 5 cells in there
            float xOffset = _mapInfo.OffsetX;
            float yOffset = _mapInfo.OffsetY;
            // draw a grid
            for (float x = xOffset; x < width; x += _mapInfo.CellSize)
                graphics.DrawLine(pen, x, 0, x, height);
            for (float y = yOffset; y < height; y += _mapInfo.CellSize)
                graphics.DrawLine(pen, 0, y, width, y);
        }

        // just draw cross-hair
        graphics.DrawLine(cross, _calibrationStart.X, 0, _calibrationStart.X, height);
        graphics.DrawLine(cross, 0, _calibrationStart.Y, width, _calibrationStart.Y);
        graphics.DrawLine(cross, _calibrationCurrent.X, 0, _calibrationCurrent.X, height);
        graphics.DrawLine(cross, 0, _calibrationCurrent.Y, width, _calibrationCurrent.Y);

    }
    public string Hint => "Drag a square over several grid cells, then Wheel to change the number of cells. Shift-Wheel or arrow keys to fine tune. Alt-drag to move the map.";

    public void Dispose()
    {
    }

    public void OnKeyDown(KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Left:
            case Keys.Up: Resize(-1); e.Handled = true; break;
            case Keys.Right:
            case Keys.Down: Resize(1); e.Handled = true; break;
        }
    }
}
