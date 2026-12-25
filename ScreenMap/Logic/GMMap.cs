using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using DevExpress.Utils.Drawing;
using Newtonsoft.Json;
using ScreenMap.Logic.Messages;

namespace ScreenMap.Logic;

/// <summary>
/// Model
/// </summary>
public class GmMap : IDisposable
{
    private Image _originalImage;
    private Image _scaledImage;
    private Bitmap _scaledGmOverlay;
    private MapInfo _mapInfo;
    
    private float _scale;
    private RectangleF _lastSeenClientrect;
    private int _nextMarkId;
    private bool _showGrid = true;
    private string _jsonFile;
    private bool _loading;
    private readonly EditHistory _edits = new();
    private FogEdit _stroke; // the edit that the current mouse stroke adds to
    private bool _strokeOpen;
    private readonly Color _gmFog = Color.FromArgb(200, Color.Gray);
    private const float MaxWidth = 4096;
    private const float MaxHeight = 3000;
    public event Action<MapMessage> OnMessage;
    public Size Size => _scaledImage?.Size??new Size(1024,1000);

    public MapInfo Info
    {
        get => _mapInfo;
        set => _mapInfo = value;
    }

    public event Action<RectangleF> OnRectUpdated;

    /// <summary>True when the map has edits that are not in its JSON file yet.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>Raised after a map has been opened successfully.</summary>
    public event Action Loaded;

    /// <summary>Raised after every edit that belongs in the JSON file.</summary>
    public event Action Changed;

    public bool CanUndo => _edits.CanUndo;
    public bool CanRedo => _edits.CanRedo;

    /// <summary>Raised when CanUndo or CanRedo may have changed.</summary>
    public event Action UndoChanged;

    /// <summary>Opens an image or its JSON file. If that fails, the current map stays as it was.</summary>
    public void LoadMap(string filename)
    {
        // Everything that can fail on a bad file happens before the current map is touched.
        var jsonFile = GenerateMapInfoFilename(filename);
        var newInfo = LoadMapInfo(filename);
        var data = File.ReadAllBytes(newInfo.FileName);
        var newMap = OpenImage(newInfo.FileName);

        _loading = true;
        try
        {
            _jsonFile = jsonFile;
            _mapInfo = newInfo;
            OnMessage?.Invoke(new NewImageMessage(Path.GetFileNameWithoutExtension(_mapInfo.FileName), data));

            if (!ReferenceEquals(_scaledImage, _originalImage))
                _scaledImage?.Dispose();
            _originalImage?.Dispose();
            _scaledGmOverlay?.Dispose();

            _originalImage = newMap;
            //_scale = Math.Min(1,Math.Min(MaxWidth / newMap.Width, MaxHeight / newMap.Height));
            _scale = 1;
            //_scaledImage = new Bitmap(newMap, (int)Math.Ceiling(newMap.Width*_scale), (int)Math.Ceiling(newMap.Height*_scale));
            _scaledImage = _originalImage;
            UpdateInfo();
            if (_mapInfo.Center == MapInfo.UnsetCenter)
                _mapInfo.Center = new Point(newMap.Width / 2, newMap.Height / 2);
            CenterAt(_mapInfo.Center);
            OnMessage?.Invoke(new ZoomMessage { Zoom = _mapInfo.PlayerZoom });
            InitializeGmOverlay(newMap);
            _mapInfo.History ??= new List<Operation>();
            RestoreFog(MapBounds);
            foreach (var m in _mapInfo.Marks)
                OnMessage?.Invoke(new MarkAtMessage(m.AsPoint, m.Radius, m.ArgbColor, m.Id));
            _nextMarkId = _mapInfo.Marks.Count > 0 ? _mapInfo.Marks.Max(m => m.Id) : 0;
        }
        finally
        {
            _loading = false;
        }
        IsDirty = false;
        _edits.Clear();
        EndStroke();
        Loaded?.Invoke();
        UndoChanged?.Invoke();
    }

    private static Image OpenImage(string filename)
    {
        try
        {
            return Image.FromFile(filename);
        }
        catch (OutOfMemoryException ex) // how GDI+ reports a file that is not an image
        {
            throw new InvalidDataException($"{Path.GetFileName(filename)} could not be read as an image.", ex);
        }
    }

    private void MarkDirty()
    {
        if (_loading) return;
        IsDirty = true;
        Changed?.Invoke();
    }

    private Rectangle MapBounds => new(Point.Empty, _scaledImage.Size);

    // Redraws the fog inside the area from the recorded strokes, here and for the players.
    private void RestoreFog(RectangleF changed)
    {
        var area = Rectangle.Truncate(changed);
        area.Inflate(2, 2); // whole pixels, with room for soft edges
        area.Intersect(MapBounds);
        if (area.IsEmpty) return;

        var strokes = _mapInfo.History
            .Where(op => op.Type == OperationType.RevealAll || op.Bounds.IntersectsWith(area)).ToList();
        using (Graphics g = Graphics.FromImage(_scaledGmOverlay))
        {
            g.SetClip(area);
            g.Clear(_gmFog); // only inside the clip
            foreach (var op in strokes)
            {
                if (op.Type == OperationType.RevealAll) g.Clear(Color.Transparent);
                else DrawStroke(g, op.Bounds, op.Type == OperationType.RevealAt);
            }
        }
        OnMessage?.Invoke(new RestoreFogMessage(area, strokes));
        OnRectUpdated?.Invoke(area);
    }

    private static MapInfo LoadMapInfo(string fileDrop)
    {
        MapInfo mapInfo;
        var jsonFile = GenerateMapInfoFilename(fileDrop);
        if (File.Exists(jsonFile))
        {
            string text = File.ReadAllText(jsonFile);
            mapInfo = JsonConvert.DeserializeObject<MapInfo>(text)
                      ?? throw new InvalidDataException($"{Path.GetFileName(jsonFile)} is empty.");
        }
        else
        {
            mapInfo = new MapInfo() { FileName = fileDrop };
        }

        if (File.Exists(mapInfo.FileName) == false) // files were moved, combine new path with filename
            mapInfo.FileName = Path.Combine(Path.GetDirectoryName(fileDrop)!, Path.GetFileName(mapInfo.FileName)!);
        return mapInfo;
    }

    private static string GenerateMapInfoFilename(string fileDrop)
    {
        return Path.Combine(Path.GetDirectoryName(fileDrop)!, Path.GetFileNameWithoutExtension(fileDrop) + ".json");
    }

    private void InitializeGmOverlay(Image newMap)
    {
        _scaledGmOverlay = new Bitmap( (int)Math.Ceiling(newMap.Width*_scale), (int)Math.Ceiling(newMap.Height*_scale),PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(_scaledGmOverlay);
        g.Clear(_gmFog);
    }


   

    public void Dispose()
    {
        if (!ReferenceEquals(_scaledImage, _originalImage))
            _scaledImage?.Dispose();
        _originalImage?.Dispose();
        _scaledGmOverlay?.Dispose();
    }

    public void RevealAt(PointF unscaledPoint, float brushSize, bool reveal)
    {
        var rect = new RectangleF(unscaledPoint.X - brushSize / 2f, unscaledPoint.Y - brushSize / 2f, brushSize, brushSize);
        using (Graphics g = Graphics.FromImage(_scaledGmOverlay))
            DrawStroke(g, rect, reveal);
        var op = new Operation(){X = unscaledPoint.X, Y = unscaledPoint.Y, 
            Type = reveal?OperationType.RevealAt:OperationType.Hide, Value = (int)brushSize};
        _mapInfo.History.Add(op);
        OnMessage?.Invoke(new RevealAtMessage(unscaledPoint, brushSize, reveal));
        
        OnRectUpdated?.Invoke(rect);
        if (_stroke != null)
            _stroke.Added.Add(op);
        else
        {
            var edit = new FogEdit(null, new List<Operation> { op });
            if (_strokeOpen) _stroke = edit;
            Record(edit);
        }
        MarkDirty();
    }

    private void DrawStroke(Graphics g, RectangleF rect, bool reveal)
    {
        g.CompositingMode = CompositingMode.SourceCopy;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(reveal ? Color.FromArgb(0, _gmFog) : _gmFog);
        g.FillEllipse(brush, rect);
    }

    /// <summary>Everything revealed or hidden until EndStroke is undone in one step.</summary>
    public void BeginStroke()
    {
        _strokeOpen = true;
        _stroke = null;
    }

    public void EndStroke()
    {
        _strokeOpen = false;
        _stroke = null;
    }

    private void Record(MapEdit edit)
    {
        _edits.Add(edit);
        UndoChanged?.Invoke();
    }

    public void Undo() => Step(_edits.Undo(), undo: true);
    public void Redo() => Step(_edits.Redo(), undo: false);

    private void Step(MapEdit edit, bool undo)
    {
        if (edit == null) return;
        _stroke = null; // painting on after an undo starts a new step
        switch (edit)
        {
            case FogEdit fog:
                var history = _mapInfo.History;
                if (undo)
                {
                    history.RemoveRange(history.Count - fog.Added.Count, fog.Added.Count);
                    if (fog.Replaced != null) history.AddRange(fog.Replaced);
                }
                else
                {
                    if (fog.Replaced != null) history.Clear();
                    history.AddRange(fog.Added);
                }
                RestoreFog(fog.Replaced != null
                    ? MapBounds
                    : fog.Added.Select(op => op.Bounds).Aggregate(RectangleF.Union));
                break;
            case MarkEdit mark:
                if (mark.Added != undo) AddMark(mark.Mark);
                else RemoveMark(mark.Mark);
                break;
            case GridEdit grid:
                ApplyGrid(undo ? grid.Before : grid.After);
                break;
        }
        MarkDirty();
        UndoChanged?.Invoke();
    }

    /// <summary>Removes all fog. Areas can still be hidden again afterwards.</summary>
    public void RevealAll()
    {
        if (_scaledGmOverlay == null) return; // no map loaded
        using (Graphics g = Graphics.FromImage(_scaledGmOverlay))
            g.Clear(Color.Transparent);
        // Everything painted before this point no longer matters, except to undo.
        var op = new Operation { Type = OperationType.RevealAll };
        var edit = new FogEdit(_mapInfo.History.ToList(), new List<Operation> { op });
        _mapInfo.History.Clear();
        _mapInfo.History.Add(op);
        OnMessage?.Invoke(new RevealAllMessage());
        OnRectUpdated?.Invoke(RectangleF.Empty);
        EndStroke();
        Record(edit);
        MarkDirty();
    }

    public void MarkAt(PointF unscaledPoint, float brushSize, int argbColor)
    {
        var mark = new Mark{X = unscaledPoint.X, Y = unscaledPoint.Y,
            ArgbColor = argbColor, Radius = (int)brushSize, Id = ++_nextMarkId};
        AddMark(mark);
        Record(new MarkEdit(mark, Added: true));
        MarkDirty();
    }

    private void AddMark(Mark mark)
    {
        _mapInfo.Marks.Add(mark);
        OnMessage?.Invoke(new MarkAtMessage(mark.AsPoint, mark.Radius, mark.ArgbColor, mark.Id));
        OnRectUpdated?.Invoke(mark.AsPoint.RectByCenter(mark.Radius));
    }

    private void RemoveMark(Mark mark)
    {
        _mapInfo.Marks.Remove(mark);
        OnMessage?.Invoke(new MarkAtMessage(mark.AsPoint, 0, mark.ArgbColor, mark.Id)); // remove it
        OnRectUpdated?.Invoke(RectangleF.Empty);
    }

    public void RemoveMarkAt(PointF unscaledPos)
    {
        for(int i = _mapInfo.Marks.Count-1; i>=0; i-- )
        {
            var m = _mapInfo.Marks[i];
            if (unscaledPos.Distance(m.AsPoint) < m.Radius/2f)
            {
                RemoveMark(m);
                Record(new MarkEdit(m, Added: false));
                MarkDirty();
                return;
            }
        }
    }

    public void Draw(GraphicsCache g, Rectangle unscaledRect, bool drawFog)
    {
        if (_scaledImage == null) return;
        var scaledRect = unscaledRect.Scale(_scale);
        g.DrawImage(_scaledImage, unscaledRect, scaledRect, GraphicsUnit.Pixel);
        if(drawFog)
            g.DrawImage(_scaledGmOverlay, unscaledRect, scaledRect, GraphicsUnit.Pixel);
        if (_lastSeenClientrect.IsEmpty == false)
        {
            g.DrawRectangle(Pens.Blue, _lastSeenClientrect.Scale(_scale));
        }

        g.CompositingMode = CompositingMode.SourceOver;
        foreach (var mark in _mapInfo.Marks)
        {
            using var brush = new SolidBrush(Color.FromArgb(mark.ArgbColor));
            g.FillEllipse(brush, new PointF(mark.X, mark.Y).RectByCenter(mark.Radius));
        }

        if (_showGrid && _mapInfo != null && _mapInfo.CellSize > 0)
        {
            var style = new GridStyle(_mapInfo.GridLevel);
            using var pen = new Pen(style.Color, style.Thickness);
            // A thick line can reach into the area from just outside it.
            float right = unscaledRect.Right + pen.Width;
            float bottom = unscaledRect.Bottom + pen.Width;
            for (float x = _mapInfo.OffsetX; x < right; x += _mapInfo.CellSize)
                g.Graphics.DrawLine(pen, x, unscaledRect.Y, x, bottom);
            for (float y = _mapInfo.OffsetY; y < bottom; y += _mapInfo.CellSize)
                g.Graphics.DrawLine(pen, unscaledRect.X, y, right, y);
        }
    }

    /// <summary>Draws the bare map picture inside the area, enlarged, with the area's corner at the location.</summary>
    public void DrawImagePart(Graphics g, Rectangle area, Point location, int scale)
    {
        if (_scaledImage == null) return;
        var part = Rectangle.Intersect(area, MapBounds);
        if (part.IsEmpty) return;
        var target = new Rectangle(location.X + (part.X - area.X) * scale, location.Y + (part.Y - area.Y) * scale,
            part.Width * scale, part.Height * scale);
        g.DrawImage(_scaledImage, target, part, GraphicsUnit.Pixel);
    }

    public void SetGridVisible(bool show)
    {
        _showGrid = show;
        OnMessage?.Invoke(new GridVisibilityMessage(show));
        OnRectUpdated?.Invoke(RectangleF.Empty);
    }

    /// <summary>Makes the grid stronger or fainter in both views; the map keeps it for next time.</summary>
    public void SetGridLevel(int level)
    {
        if (_mapInfo == null) return;
        var style = new GridStyle(level);
        if (style.Level == _mapInfo.GridLevel) return;
        _mapInfo.GridLevel = style.Level;
        OnMessage?.Invoke(new GridStyleMessage(style));
        OnRectUpdated?.Invoke(RectangleF.Empty);
        MarkDirty();
    }

    /// <summary>Zooms the players' view; the map opens with that zoom next time.</summary>
    public void ZoomStep(int ticks)
    {
        if (_mapInfo == null) return;
        _mapInfo.PlayerZoom = Math.Max(0.2f, Math.Min(5, _mapInfo.PlayerZoom + ticks / 10F)); // 10%
        OnMessage?.Invoke(new ZoomMessage { Zoom = _mapInfo.PlayerZoom });
        MarkDirty();
    }

    public void SetGrid(int offsetX, int offsetY, float cellSize)
    {
        var before = new GridPosition(_mapInfo.OffsetX, _mapInfo.OffsetY, _mapInfo.CellSize);
        var after = new GridPosition(offsetX, offsetY, cellSize);
        if (after == before) return;
        ApplyGrid(after);
        Record(new GridEdit(before, after));
    }

    private void ApplyGrid(GridPosition grid)
    {
        (_mapInfo.OffsetX, _mapInfo.OffsetY, _mapInfo.CellSize) = (grid.OffsetX, grid.OffsetY, grid.CellSize);
        UpdateInfo();
        OnRectUpdated?.Invoke(RectangleF.Empty);
    }

    public void UpdateInfo()
    {
        OnMessage?.Invoke(new GridDataMessage(_mapInfo.OffsetX, _mapInfo.OffsetY, _mapInfo.CellSize));
        OnMessage?.Invoke(new GridVisibilityMessage(_showGrid));
        OnMessage?.Invoke(new GridStyleMessage(new GridStyle(_mapInfo.GridLevel)));
        MarkDirty();
    }

    /// <summary>Moves the players' view; the map opens there next time.</summary>
    public void CenterAt(PointF unscaledPos)
    {
        if (_mapInfo == null) return;
        _mapInfo.Center = Point.Round(unscaledPos);
        OnMessage?.Invoke(new CenterAtMessage(){Location = unscaledPos});
        MarkDirty();
    }

    public void SaveMapInfo()
    {
        if(_mapInfo == null ) return;
        var text = JsonConvert.SerializeObject(_mapInfo);
        ReplaceFile(_jsonFile, text);
        IsDirty = false;
    }

    // Writes a temporary file first, so a crash mid-write cannot leave a broken JSON behind.
    private static void ReplaceFile(string filename, string text)
    {
        var temp = filename + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(text);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, filename, overwrite: true);
    }

    public void ProcessMessage(MapMessage msg)
    {
        switch (msg)
        {
            case ClientRectangleMessage clRect: _lastSeenClientrect = clRect.Rectangle; OnRectUpdated?.Invoke(RectangleF.Empty);
                break; 
        }
    }


}