using System;
using System.IO;
using Newtonsoft.Json;

namespace ScreenMap.Vision;

public class CameraSettings
{
    public bool Enabled { get; set; } = false;
    public int DeviceIndex { get; set; } = 0;
    public double IntervalSeconds { get; set; } = 2.0;
    public bool ShowOnGmView { get; set; } = true;
    /// <summary>When true the detection overlay draws the isolated figurine photo at each
    /// detected location; when false it falls back to the plain green circle marker.</summary>
    public bool ShowFigurines { get; set; } = true;
    /// <summary>No-grid fallback min blob size, in pixels (used when the grid scale is unknown).</summary>
    public int MinBlobAreaPx { get; set; } = 800;
    /// <summary>Smallest object kept and drawn, in grid cells (1 cell = 2.5 cm). Used when the
    /// map grid scale is known.
    /// Less than one cell by default, because many tokens are a little smaller than their cell.</summary>
    public double MinObjectCells { get; set; } = 0.8;
    public int DiffThreshold { get; set; } = 45;
    /// <summary>When true the camera keeps the exposure and white balance it settles on after it
    /// opens, so a brighter or darker map does not change how the minis look.</summary>
    public bool LockExposure { get; set; } = false;
    /// <summary>Fisheye/barrel lens distortion coefficient (OpenCV k1). 0 = no correction. Set by
    /// lens calibration or the manual slider; applied to every detection frame before warping.</summary>
    public double LensDistortionK1 { get; set; } = 0.0;
    /// <summary>Second radial distortion coefficient (OpenCV k2). 0 = none. Set by lens calibration.</summary>
    public double LensDistortionK2 { get; set; } = 0.0;
    /// <summary>Principal point X as a fraction of frame width (0..1). 0.5 = center. Set by calibration.</summary>
    public double LensCenterXFrac { get; set; } = 0.5;
    /// <summary>Principal point Y as a fraction of frame height (0..1). 0.5 = center. Set by calibration.</summary>
    public double LensCenterYFrac { get; set; } = 0.5;
    /// <summary>The four lens settings above as one value.</summary>
    [JsonIgnore]
    public LensModel Lens
    {
        get => new(LensDistortionK1, LensDistortionK2, LensCenterXFrac, LensCenterYFrac);
        set => (LensDistortionK1, LensDistortionK2, LensCenterXFrac, LensCenterYFrac) = value;
    }

    /// <summary>Expected number of figurines on the table. The detector keeps only this many of
    /// the strongest detections; 0 means auto-guess the count. Filters fakes/flares per map.</summary>
    public int ExpectedFigurines { get; set; } = 0;

    /// <summary>Reflections of lamps and windows on the empty table. Set by lens calibration; null
    /// when never measured.</summary>
    public GlareMap Glare { get; set; }

    public void ApplyTo(FigurineDetector detector)
    {
        detector.MinBlobAreaPx = MinBlobAreaPx;
        detector.MinObjectCells = MinObjectCells;
        detector.DiffThreshold = DiffThreshold;
        detector.Lens = Lens;
        detector.ExpectedCount = ExpectedFigurines;
        detector.Glare = Glare;
    }

    private static string SettingsPath =>
        Path.Combine(AppContext.BaseDirectory, "CameraSettings.json");

    public static CameraSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonConvert.DeserializeObject<CameraSettings>(File.ReadAllText(SettingsPath))
                       ?? new CameraSettings();
        }
        catch { }
        return new CameraSettings();
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(SettingsPath, JsonConvert.SerializeObject(this, Formatting.Indented));
        }
        catch { }
    }
}
