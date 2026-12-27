using System;
using System.Drawing;
using System.Windows.Forms;
using OpenCvSharp;
using OpenCvSharp.Aruco;
using OpenCvSharp.Extensions;
using ScreenMap.Vision;

namespace ScreenMap.Forms;

/// <summary>
/// Live, non-modal preview of the raw camera feed with the detected ArUco corner
/// fiducials drawn on top, so the user can aim the camera until all four are visible.
/// The camera is owned by <see cref="DetectionService"/>; this form only pulls the
/// latest grabbed frame and keeps the device open via SetPreviewActive while shown.
/// </summary>
public sealed class CameraPreviewForm : Form
{
    private readonly DetectionService _service;
    private readonly PictureBox _picture;
    private readonly CheckBox _showCrops;
    private readonly System.Windows.Forms.Timer _uiTimer;
    private readonly Dictionary _dict = CvAruco.GetPredefinedDictionary(ArucoMarkers.DictName);
    private readonly DetectorParameters _params = ArucoMarkers.CreateDetectorParameters();
    private bool _saveRequested;
    private const int DisplayMaxWidth = 1280;
    private const int CropTile = 160; // px per isolated-figurine thumbnail in the montage

    public CameraPreviewForm(DetectionService service)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        Text = "Camera Preview";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new System.Drawing.Size(800, 480);
        MinimumSize = new System.Drawing.Size(320, 240);

        _picture = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.Black
        };
        _picture.Click += (_, _) => _saveRequested = true;
        Controls.Add(_picture);

        // Added after the Fill picture so it docks above it (WinForms docks in reverse z-order).
        _showCrops = new CheckBox
        {
            Dock = DockStyle.Top,
            Text = "Show isolated figurines",
            Height = 28,
            BackColor = Color.FromArgb(32, 32, 32),
            ForeColor = Color.White
        };
        Controls.Add(_showCrops);

        _uiTimer = new System.Windows.Forms.Timer { Interval = 66 }; // ~15 fps
        _uiTimer.Tick += OnUiTick;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _service.SetPreviewActive(true);
        _uiTimer.Start();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _uiTimer.Stop();
        _service.SetPreviewActive(false);
        base.OnFormClosing(e);
    }

    private void OnUiTick(object sender, EventArgs e)
    {
        if (!_service.TryGetLatestFrame(out var frame)) return;

        using var _ = frame;
        // Diagnostic: save the RAW frame (pre-overlay) when requested, so the actual
        // pixels the detector sees can be inspected.
        if (_saveRequested)
        {
            _saveRequested = false;
            SaveDiagnostic(frame);
        }

        // When toggled on, replace the feed with a montage of the isolated figurine crops.
        var crops = _showCrops.Checked ? _service.Store.SnapshotFrame().Crops : Array.Empty<Bitmap>();
        var bitmap = crops.Length > 0 ? BuildCropMontage(crops) : DrawFeed(frame);

        var previous = _picture.Image;
        _picture.Image = bitmap;
        previous?.Dispose();
    }

    /// <summary>The frame with the detected markers, small enough to display. Draws on the frame.</summary>
    private Bitmap DrawFeed(Mat frame)
    {
        // Detection runs on the full-resolution frame (markers need the pixels).
        CvAruco.DetectMarkers(frame, _dict, out var corners, out var ids, _params, out var rejected);
        if (ids.Length > 0) CvAruco.DrawDetectedMarkers(frame, corners, ids);

        // Downscale for display only — a 4K Mat->Bitmap every tick is too heavy.
        using var scaled = new Mat();
        var display = frame;
        if (frame.Width > DisplayMaxWidth)
        {
            Cv2.Resize(frame, scaled, new OpenCvSharp.Size(DisplayMaxWidth, frame.Height * DisplayMaxWidth / frame.Width),
                0, 0, InterpolationFlags.Area);
            display = scaled;
        }

        var color = ids.Length >= ArucoMarkers.MarkerCount ? Scalar.LightGreen : Scalar.Orange;
        Cv2.PutText(display, $"markers: {ids.Length}/{ArucoMarkers.MarkerCount}  rejected: {rejected.Length}  {frame.Width}x{frame.Height}",
            new OpenCvSharp.Point(12, 28), HersheyFonts.HersheySimplex, 0.7, color, 2);
        Cv2.PutText(display, "click image to save a diagnostic frame",
            new OpenCvSharp.Point(12, display.Height - 14), HersheyFonts.HersheySimplex, 0.5, Scalar.Gray, 1);
        return BitmapConverter.ToBitmap(display);
    }

    /// <summary>Lays the circular-masked crops out in a single horizontal strip of fixed-size
    /// tiles on a black canvas. A crop can be null.</summary>
    private static Bitmap BuildCropMontage(Bitmap[] crops)
    {
        var canvas = new Bitmap(CropTile * crops.Length, CropTile);
        using var g = Graphics.FromImage(canvas);
        g.Clear(Color.Black);
        for (int i = 0; i < crops.Length; i++)
            if (crops[i] != null)
                g.DrawImage(crops[i], new Rectangle(i * CropTile, 0, CropTile, CropTile));
        return canvas;
    }

    private void SaveDiagnostic(Mat raw)
    {
        try
        {
            var dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "ScreenMapCaptures");
            System.IO.Directory.CreateDirectory(dir);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");

            // Camera frame — the detector's input.
            var framePath = System.IO.Path.Combine(dir, $"frame-{stamp}.png");
            Cv2.ImWrite(framePath, raw);

            // Reference player view — the image the warped frame is diffed against.
            // Together the pair reproduces the full object-detection pipeline offline.
            string viewNote = "";
            using (var view = _service.RenderReferenceView())
            {
                if (view != null)
                {
                    var viewPath = System.IO.Path.Combine(dir, $"view-{stamp}.png");
                    view.Save(viewPath, System.Drawing.Imaging.ImageFormat.Png);
                    viewNote = " + view";
                }
                else
                {
                    viewNote = " (no reference view — no map?)";
                }
            }
            Text = $"Camera Preview — saved frame-{stamp}{viewNote} to {dir}";
        }
        catch (Exception ex)
        {
            Text = "Camera Preview — save failed: " + ex.Message;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _uiTimer?.Dispose();
            _dict?.Dispose();
            _picture?.Image?.Dispose();
        }
        base.Dispose(disposing);
    }
}
