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
    private readonly Color _gridColor = Color.FromArgb(128, Color.Yellow);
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
            InitializeGmOverlay(newMap);
            if (_mapInfo.History?.Any() == true)
            {
                var old = _mapInfo.History;
                _mapInfo.History = new List<Operation>();
                ReplayHistory(old);
            }
            foreach (var m in _mapInfo.Marks)
                OnMessage?.Invoke(new MarkAtMessage(m.AsPoint, m.Radius, m.ArgbColor, m.Id));
            _nextMarkId = _mapInfo.Marks.Count > 0 ? _mapInfo.Marks.Max(m => m.Id) : 0;
        }
        finally
        {
            _loading = false;
        }
        IsDirty = false;
        Loaded?.Invoke();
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

    private void ReplayHistory(List<Operation> mapInfoHistory)
    {
        foreach (var op in mapInfoHistory)
        {
            switch (op.Type)
            {
                case OperationType.RevealAt: RevealAt(new PointF(op.X, op.Y), op.Value, true);
                    break;
                case OperationType.Hide: RevealAt(new PointF(op.X, op.Y), op.Value, false);
                    break;
                case OperationType.RevealAll: RevealAll();
                    break;
            }
        }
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
        using var brush = new SolidBrush(Color.FromArgb(200, Color.Gray));
        g.FillRectangle(brush, 0, 0, _scaledGmOverlay.Width, _scaledGmOverlay.Height);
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
        {
            g.ScaleTransform(_scale, _scale);
            g.CompositingMode = CompositingMode.SourceCopy;
            //g.ScaleTransform(1/_currentGmZoom, 1/_currentGmZoom);
            // create a radial brush with alpha increasing towards the center
            var alpha = reveal ? 0 : 200;
            using (var brush = new SolidBrush(Color.FromArgb(alpha, Color.Gray)))
            {
                //set anti-aliasing
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillEllipse(brush, rect);
            }
        }
        _mapInfo.History.Add(new Operation(){X = unscaledPoint.X, Y = unscaledPoint.Y, 
            Type = reveal?OperationType.RevealAt:OperationType.Hide, Value = (int)brushSize});
        OnMessage?.Invoke(new RevealAtMessage(unscaledPoint, brushSize, reveal));
        
        OnRectUpdated?.Invoke(rect);
        MarkDirty();
    }

    /// <summary>Removes all fog. Areas can still be hidden again afterwards.</summary>
    public void RevealAll()
    {
        if (_scaledGmOverlay == null) return; // no map loaded
        using (Graphics g = Graphics.FromImage(_scaledGmOverlay))
            g.Clear(Color.Transparent);
        // Everything painted before this point no longer matters.
        _mapInfo.History.Clear();
        _mapInfo.History.Add(new Operation { Type = OperationType.RevealAll });
        OnMessage?.Invoke(new RevealAllMessage());
        OnRectUpdated?.Invoke(RectangleF.Empty);
        MarkDirty();
    }

    public void MarkAt(PointF unscaledPoint, float brushSize, int argbColor)
    {
        var rect = new RectangleF(unscaledPoint.X - brushSize / 2f, unscaledPoint.Y - brushSize / 2f, brushSize, brushSize);
        var markId = ++_nextMarkId;
        _mapInfo.Marks.Add(new Mark{X = unscaledPoint.X, Y = unscaledPoint.Y,
            ArgbColor = argbColor, Radius = (int)brushSize, Id = markId});
        OnMessage?.Invoke(new MarkAtMessage(unscaledPoint, (int)brushSize, argbColor, markId));
        OnRectUpdated?.Invoke(rect);
        MarkDirty();
    }
    public void RemoveMarkAt(PointF unscaledPos)
    {
        for(int i = _mapInfo.Marks.Count-1; i>=0; i-- )
        {
            var m = _mapInfo.Marks[i];
            if (unscaledPos.Distance(m.AsPoint) < m.Radius/2f)
            {
                _mapInfo.Marks.RemoveAt(i);
                OnMessage?.Invoke(new MarkAtMessage(m.AsPoint, 0, m.ArgbColor, m.Id)); // remove it
                OnRectUpdated?.Invoke(RectangleF.Empty);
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
            using var pen = new Pen(_gridColor, 1f);
            float right = unscaledRect.X + unscaledRect.Width;
            float bottom = unscaledRect.Y + unscaledRect.Height;
            for (float x = _mapInfo.OffsetX; x < right; x += _mapInfo.CellSize)
                g.Graphics.DrawLine(pen, x, unscaledRect.Y, x, bottom);
            for (float y = _mapInfo.OffsetY; y < bottom; y += _mapInfo.CellSize)
                g.Graphics.DrawLine(pen, unscaledRect.X, y, right, y);
        }
    }

    public void SetGridVisible(bool show)
    {
        _showGrid = show;
        OnMessage?.Invoke(new GridVisibilityMessage(show));
        OnRectUpdated?.Invoke(RectangleF.Empty);
    }

    public void ZoomStep(int ticks)
    {
        OnMessage?.Invoke(new ZoomInMessage() { Ticks = ticks });
    }

    public void UpdateInfo()
    {
        OnMessage?.Invoke(new GridDataMessage(_mapInfo.OffsetX, _mapInfo.OffsetY, _mapInfo.CellSize));
        OnMessage?.Invoke(new GridVisibilityMessage(_showGrid));
        MarkDirty();
    }

    public void CenterAt(PointF unscaledPos)
    {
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