using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using DevExpress.Utils;
using DevExpress.Utils.Extensions;
using ScreenMap.Logic;
using ScreenMap.Vision;
using ScreenMap.Logic.Tools;
using ScreenTable.Tools;
// ReSharper disable LocalizableElement

namespace ScreenMap.Controls;

public partial class GmMapView : DevExpress.XtraEditors.XtraUserControl, IZoomable
{

    private readonly GmMap _map;

    private float _currentGmZoom = 1;
    private float _brushSize = 3;
    // tools
    private ToolCalibrate _toolCalibrate;
    private DefaultTool _defaultTool;
    private MarkingTool _markingTool;

    private ITool _currentTool = null;

    // Alt + left button drags the map, whatever the tool.
    private static readonly Cursor HandCursor = LoadCursor("hand");
    private static readonly Cursor GrabCursor = LoadCursor("grab");
    private bool _panReady; // Alt is held over an open map
    private bool _panning;
    private Point _panStartMouse; // on the screen, because the control itself moves
    private Point _panStartScroll;

    private const int LensScale = 6; // screen pixels per map pixel, before DPI scaling
    private const int LensGap = 24; // between the lens and the mouse
    private Rectangle _paintedLens;

    public event Action<ITool> ToolChange;

    private DetectionStore _detectionStore;
    private Func<bool> _showDetections;
    private Func<bool> _showFigurines;
    public void SetDetectionOverlay(DetectionStore store, Func<bool> showFlag, Func<bool> showFigurines)
    {
        _detectionStore = store;
        _showDetections = showFlag;
        _showFigurines = showFigurines;
    }
    
    public float ZoomLevel
    {
        get => _currentGmZoom;
        set
        {
            _currentGmZoom = value;
            if (_map != null)
                Size = _map.Size.Scale(_currentGmZoom);
            Invalidate();
        }
    }
    public GmMap Map => _map;

    public GmMapView()
    {
        InitializeComponent();
        DoubleBuffered = true;
        //Paint += OnPaint;
        PaintEx += OnPaintEx;
            
        MouseDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseUp += OnMouseUp;
        MouseWheel += OnMouseWheel;
        KeyDown += OnKeyDown;
        MouseLeave += (_, _) => HideLens();
        // Scrolling moves the painted lens with the map.
        Move += (_, _) => { if (!_paintedLens.IsEmpty) Invalidate(); };
            
        DragOver += (_, args) =>
        {
            if (args.Data is DataObject data && data.ContainsFileDropList() && data.GetFileDropList().Count == 1)
                args.Effect = DragDropEffects.Copy;
        };
        AllowDrop = true;
        _map = new GmMap();
        DragDrop += OnDragDrop;
    }

    // Without this, WinForms uses the arrow keys to move between controls and tools never see them.
    protected override bool IsInputKey(Keys keyData) =>
        (_currentTool is IKeyTool && keyData is (Keys.Left or Keys.Right or Keys.Up or Keys.Down))
        || base.IsInputKey(keyData);

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if(_currentTool is IKeyTool keyPressTool)
                keyPressTool.OnKeyDown(e);
    }

    private static Cursor LoadCursor(string name)
    {
        using var stream = typeof(GmMapView).Assembly.GetManifestResourceStream($"ScreenMap.Resources.Cursors.{name}.cur");
        return new Cursor(stream!);
    }

    /// <summary>Shows the hand while Alt is held. Call when Alt is pressed or released.</summary>
    public void UpdatePanMode()
    {
        // A stroke that is already being painted is not interrupted.
        bool ready = _currentTool != null && ModifierKeys.HasFlag(Keys.Alt) && (_panReady || MouseButtons == MouseButtons.None);
        if (ready != _panReady)
        {
            _panReady = ready;
            Invalidate(); // the brush is hidden meanwhile
        }
        Cursor = _panning ? GrabCursor : _panReady ? HandCursor : null;
    }

    private void StartPan()
    {
        if (Parent is not ScrollableContainer container) return;
        _panning = true;
        _panStartMouse = MousePosition;
        _panStartScroll = container.AutoScrollPosition; // negative
        UpdatePanMode();
    }

    private void Pan()
    {
        if (Parent is not ScrollableContainer container) return;
        var mouse = MousePosition;
        container.AutoScrollPosition = new Point(
            _panStartMouse.X - mouse.X - _panStartScroll.X,
            _panStartMouse.Y - mouse.Y - _panStartScroll.Y);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!_panning || Capture) return;
        _panning = false;
        UpdatePanMode();
    }

    // Where the lens belongs now, in this control; empty when there is none.
    private Rectangle GetLensBounds()
    {
        // While Alt is held the map is being moved, not measured.
        if (_panReady || _panning || _currentTool is not ILensTool { LensTarget: { } target }) return Rectangle.Empty;
        int scale = LogicalToDeviceUnits(LensScale);
        if (_currentGmZoom >= scale) return Rectangle.Empty; // the map itself is as large already
        return MagnifierLens.Place(Point.Round(TranslateToScaledPoint(target)),
            scale * MagnifierLens.PixelsAcross, LogicalToDeviceUnits(LensGap), GetVisibleArea());
    }

    private Rectangle GetVisibleArea()
    {
        if (Parent is not { } parent) return ClientRectangle;
        // DisplayRectangle would be the whole scrolled content.
        return Rectangle.Intersect(ClientRectangle, RectangleToClient(parent.RectangleToScreen(parent.ClientRectangle)));
    }

    private void DrawLens(Graphics g)
    {
        _paintedLens = GetLensBounds();
        if (_paintedLens.IsEmpty) return;
        var target = Point.Round(((ILensTool)_currentTool).LensTarget!.Value);
        var state = g.Save();
        g.ScaleTransform(1 / _currentGmZoom, 1 / _currentGmZoom); // the lens is measured in screen pixels
        MagnifierLens.Draw(g, _map, target, _paintedLens);
        g.Restore(state);
    }

    // Repaints the lens where it was and where it is now.
    private void InvalidateLens()
    {
        var bounds = GetLensBounds();
        if (bounds == _paintedLens && bounds.IsEmpty) return;
        if (!_paintedLens.IsEmpty) Invalidate(Rectangle.Inflate(_paintedLens, 1, 1));
        if (!bounds.IsEmpty) Invalidate(Rectangle.Inflate(bounds, 1, 1));
    }

    private void HideLens()
    {
        if (_currentTool is not ILensTool tool) return;
        tool.LensTarget = null;
        InvalidateLens();
    }

    private void OnMouseWheel(object sender, MouseEventArgs e)
    {
        if(_map == null) return;
        if (_currentTool != null)
        {
            _currentTool.OnMouseWheel(e.Delta, ModifierKeys);
            return;
        }
    }

    private void OnMouseUp(object sender, MouseEventArgs e)
    {
        if(_map == null) return;
        if (_panning)
        {
            if (e.Button == MouseButtons.Left) Capture = false; // ends the pan
            return;
        }
        var unscaledPoint = TranslateToUnscaledPoint(e.Location);
        if (_currentTool != null)
        {
            _currentTool.OnMouseUp(unscaledPoint,e.Button, ModifierKeys);
            return;
        }
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if(_map == null) return;
        if (_panning)
        {
            Pan();
            return;
        }
        UpdatePanMode(); // Alt may have changed while another window was active
        var unscaledPoint = TranslateToUnscaledPoint(e.Location);
        if (_currentTool != null)
        {
            _currentTool.OnMouseMove(unscaledPoint,e.Button, ModifierKeys);
            InvalidateLens();
            return;
        }
    }


    protected override void OnPaintBackground(PaintEventArgs e)
    {
    }
    private void OnPaintEx(object sender, XtraPaintEventArgs e)
    {
        if(_map == null)
            return;
        //     throw new NotImplementedException();
        // }
        // protected override void OnDirectXPaint(GraphicsCache cache, UserLookAndFeel activeLookAndFeel)
        // {
        var g = e.Cache;
        Rectangle clipRect = e.ClipRectangle;
        //g.FillRectangle(Brushes.Aqua, new Rectangle(10, 10, 300, 300));
        if (_map == null) return;
        g.ScaleTransform(_currentGmZoom, _currentGmZoom);

        Stopwatch sw = Stopwatch.StartNew();
        var unscaledRect = new Rectangle(TranslateToUnscaledPoint(clipRect.Location),
            new Size(TranslateToUnscaledPoint(new Point(clipRect.Size))));
        unscaledRect.Inflate(1, 1);
        g.SetClip(unscaledRect);
        bool drawFog = _currentTool?.DrawFog !=false;
        _map.Draw(g, unscaledRect, drawFog);
        //TODO: g.DrawRectangle(Pens.Aquamarine, Rectangle.Ceiling(_playerView.GetViewAreaInOriginal()));
        sw.Stop();
        System.Diagnostics.Debug.WriteLine($"GMControl.Paint: {sw.Elapsed} - {unscaledRect}");
        if (_currentTool != null && !(_panReady && _currentTool is DefaultTool)) // the hand replaces the brush
            _currentTool.OnPaint(g.Graphics, TranslateToUnscaledPoint(PointToClient(MousePosition)));
        DrawDetectionOverlay(g.Graphics);
        DrawLens(g.Graphics);
    }
    private void OnDragDrop(object sender, DragEventArgs e)
    {
        if (e.Data is DataObject data && data.ContainsFileDropList() && data.GetFileDropList().Count == 1)
        {
            var file = data.GetFileDropList()[0];
            // Deferred so Explorer is not blocked while the map loads or a message is open.
            if (file != null)
                BeginInvoke(() => OpenMap(file));
        }
    }

    public void OpenMap(string file)
    {
        if (!SaveBeforeLeaving()) return;
        try
        {
            UseWaitCursor = true;
            _map.LoadMap(file);

            //this.Size = _map.OriginalImage.Size;
            ZoomLevel = 1; // reset
            InitializeTools();
            Invalidate();
            var form = FindForm();
            if (form != null)
            {
                form.Text = $"GM View:{Path.GetFileNameWithoutExtension(file)}";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open {Path.GetFileName(file)}.\n\n{ex.Message}",
                "Open map", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    /// <summary>Saves pending edits before the current map goes away. Returns false when saving
    /// failed and the user chose to stay on the map.</summary>
    public bool SaveBeforeLeaving()
    {
        if (!_map.IsDirty) return true;
        try
        {
            _map.SaveMapInfo();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return MessageBox.Show(this,
                $"The latest changes to this map could not be saved.\n\n{ex.Message}\n\nContinue and lose them?",
                "Save map", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
        }
    }

    private void InitializeTools()
    {
        DetachTool(_toolCalibrate);
        DetachTool(_defaultTool);
        DetachTool(_markingTool);
        _currentTool = null;

        _toolCalibrate = new ToolCalibrate(_map);
        _toolCalibrate.RequiresRepaint += CurrentToolOnRequiresRepaint;
        _defaultTool = new DefaultTool(_map, this);
        _defaultTool.SetBrushSize(_brushSize);
        _defaultTool.RequiresRepaint+= CurrentToolOnRequiresRepaint;

        _markingTool = new MarkingTool(_map, this);
        _markingTool.SetBrushSize(_brushSize);
        _markingTool.RequiresRepaint+= CurrentToolOnRequiresRepaint;

        SetTool(_defaultTool);
    }

    private void DrawDetectionOverlay(Graphics g)
    {
        if (_detectionStore == null || _showDetections == null || !_showDetections()) return;
        var (dets, crops) = _detectionStore.SnapshotFrame();
        if (dets.Length == 0) return;
        bool figs = _showFigurines != null && _showFigurines();
        var prev = g.CompositingMode;
        var prevInterp = g.InterpolationMode;
        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
        using var fill = new SolidBrush(Color.FromArgb(80, Color.LimeGreen));
        using var pen = new Pen(Color.FromArgb(220, Color.LimeGreen), 1f);
        for (int i = 0; i < dets.Length; i++)
        {
            var d = dets[i];
            var r = new RectangleF(d.Center.X - d.Radius, d.Center.Y - d.Radius, d.Radius * 2, d.Radius * 2);
            var crop = figs && i < crops.Length ? crops[i] : null;
            if (crop != null)
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(crop, d.PictureArea);
            }
            else
            {
                g.FillEllipse(fill, r);
                g.DrawEllipse(pen, r);
            }
        }
        g.InterpolationMode = prevInterp;
        g.CompositingMode = prev;
    }

    public void InvalidateOverlay() => Invalidate();

    private void DetachTool(ITool tool)
    {
        if (tool == null) return;
        tool.RequiresRepaint -= CurrentToolOnRequiresRepaint;
        tool.Dispose();
    }
    private void CurrentToolOnRequiresRepaint(RectangleF obj)
    {
        if (obj.IsEmpty)
            Invalidate();
        else
            Invalidate(Rectangle.Ceiling(TranslateToScaledRect(obj)));
    }

    Point TranslateToUnscaledPoint(Point point)
    {
        return new Point((int)Math.Round(point.X / _currentGmZoom), (int)Math.Round(point.Y / _currentGmZoom));
    }
    PointF TranslateToScaledPoint(PointF unscaledPoint)
    {
        return new PointF(unscaledPoint.X * _currentGmZoom, unscaledPoint.Y * _currentGmZoom);
    }
    RectangleF TranslateToScaledRect(RectangleF uRc)
    {
        return new RectangleF(uRc.X * _currentGmZoom, uRc.Y * _currentGmZoom,
            uRc.Width * _currentGmZoom, uRc.Height * _currentGmZoom);
    }
    
    
    private void OnMouseDown(object sender, MouseEventArgs e)
    {
        if(_map == null || _panning) return;
        if (_panReady && e.Button == MouseButtons.Left)
        {
            StartPan();
            return;
        }
        var unscaledPoint = TranslateToUnscaledPoint(e.Location);
        if (_currentTool != null)
        {
            _currentTool.OnMouseDown(unscaledPoint, e.Button, ModifierKeys);
            return;
        }
    }

    public void CalibrationMode(bool calibrate)
    {
        if (calibrate)
            SetTool(_toolCalibrate);
        else
            SetTool(_defaultTool);
    }

    public void SaveFile()
    {
        try
        {
            _map.SaveMapInfo();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"The map could not be saved.\n\n{ex.Message}",
                "Save map", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public void SetBrushSize(float brushSizeInCells)
    {
        _brushSize = brushSizeInCells;
        _defaultTool?.SetBrushSize(brushSizeInCells);
        _markingTool?.SetBrushSize(brushSizeInCells);
    }

    public void SetGridVisible(bool show)
    {
        _map.SetGridVisible(show);
        Invalidate();
    }

    public void SetGridLevel(int level)
    {
        _map.SetGridLevel(level);
        Invalidate();
    }

    public void RevealAll()
    {
        _map.RevealAll();
        Invalidate();
    }

    public void MarkingMode(bool mark)
    {
        if (mark)
            SetTool(_markingTool);
        else
            SetTool(_defaultTool);
        
    }

    private void SetTool(ITool tool)
    {
        _currentTool = tool;
        ToolChange?.Invoke(tool);
        Invalidate();
    }
}

public interface IZoomable
{
    float ZoomLevel { get; set; }
}