using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using ScreenMap.Controls;

namespace ScreenMap.Logic.Tools;

public class DefaultTool : ITool
{
    protected readonly GmMap _gmMap;
    private readonly MapInfo _mapInfo;
    private readonly IZoomable _view;
    private PointF _previousReveal;
    protected int BrushSize =>(int) (_mapInfo.CellSize * _brushSizeInCells);
    private float _brushSizeInCells = 4;
    private double Density => BrushSize/8.0;
    private PointF _lastKnownLocation;
    
    public DefaultTool(GmMap gmMap, IZoomable view)
    {
        _gmMap = gmMap;
        _mapInfo = gmMap.Info;
        _view = view;
    }

    public virtual void OnMouseDown(PointF unscaledPos, MouseButtons buttons, Keys modifiers)
    {
        if (buttons == MouseButtons.Left)
        {
            _gmMap.BeginStroke();
            RevealAt(unscaledPos, modifiers);
        }
        else if(buttons == MouseButtons.Middle && modifiers == Keys.None)
            _gmMap.CenterAt(unscaledPos);
    }

    private void RevealAt(PointF unscaledPos, Keys modififiers)
    {
        bool reveal;
        switch (modififiers)
        {
            case Keys.None: { reveal = true; break; }
            case Keys.Shift: { reveal = false; break; }
            default: return; // not a recognized key
        }
        _gmMap.RevealAt(Point.Round(unscaledPos), BrushSize, reveal);
        _previousReveal = unscaledPos;
    }

    public virtual void OnMouseUp(PointF unscaledPos, MouseButtons buttons, Keys modifiers)
    {
        if (buttons != MouseButtons.Left) return;
        if (unscaledPos != _previousReveal)
            RevealAt(unscaledPos, modifiers);
        _gmMap.EndStroke();
    }

    public virtual void OnMouseMove(PointF unscaledPos, MouseButtons buttons, Keys modifiers)
    {
        if (buttons == MouseButtons.Left)
            RevealingMove(unscaledPos, modifiers);
        MoveBrush(unscaledPos);
    }

    protected void MoveBrush(PointF unscaledPos)
    {
        InvalidateBrush();
        _lastKnownLocation = unscaledPos;
        InvalidateBrush();
    }

    protected void InvalidateBrush() => RequiresRepaint?.Invoke(_lastKnownLocation.RectByCenter(BrushSize + 2));

    public virtual void OnMouseWheel(int ticks, Keys modifiers)
    {
        if (modifiers == Keys.None)
        {
            _gmMap.ZoomStep(ticks / 120);
            // will invalidate and redraw on response from the client
        }
        else if(modifiers == Keys.Shift)
        {
            _view.ZoomLevel = Math.Max(0.1f, Math.Min(10, _view.ZoomLevel + ticks / 1200.0f));
        }
    }

    public virtual void OnPaint(Graphics graphics, Point unscaledCursorPoint)
    {
        var old = graphics.CompositingMode;
        graphics.CompositingMode = CompositingMode.SourceOver;
        using var pen = new Pen(Color.FromArgb(30, Color.Gold),2);
        var fp = (PointF)unscaledCursorPoint;
        graphics.DrawEllipse(pen, fp.RectByCenter(BrushSize));
        graphics.CompositingMode = old;
    }
    private void RevealingMove(PointF unscaledPoint, Keys modifiers)
    {
        if (_previousReveal.IsEmpty )
        {
            RevealAt(unscaledPoint, modifiers);
            return;
        }

        var start = _previousReveal;
        double distance = start.Distance(unscaledPoint);
        double cX = (unscaledPoint.X - start.X) / distance;
        double cY = (unscaledPoint.Y - start.Y) / distance;
        for (double progress = Density; progress < distance; progress += Density)
            RevealAt(new Point((int)(start.X + progress * cX), (int)(start.Y + progress * cY)), modifiers);
    }

    public event Action<RectangleF> RequiresRepaint;
    public bool DrawFog => true;
    public virtual string Hint => "LMB to reveal, Shift-LMB to hide, MMB to center the player view, MWheel to zoom it, Alt-drag to move the map";

    public void SetBrushSize(float sizeInCells)
    {
        _brushSizeInCells = sizeInCells;
        RequiresRepaint?.Invoke(RectangleF.Empty);
    }
}