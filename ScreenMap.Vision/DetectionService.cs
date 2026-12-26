using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using OpenCvSharp.Extensions;
using Mat = OpenCvSharp.Mat;

namespace ScreenMap.Vision;

public sealed class DetectionService : IDisposable
{
    private readonly Func<Size, Bitmap> _renderPlayerView;
    private readonly Func<Size, RectangleF> _getViewRect;
    private readonly Func<Size, float> _getPixelsPerCell;
    private readonly Action<CalibrationScreen> _showCalibrationPattern;
    private readonly Func<int, ICameraSource> _openCamera;
    private readonly Size _playerViewSize;
    private readonly Func<SizeF> _getScreenSize;
    private readonly DetectionStore _store;
    private readonly FigurineDetector _detector = new();
    private readonly FigurineTracker _tracker = new(); // used by the timer callback only

    // _gate guards the camera lifecycle fields below. It is held only for short,
    // non-blocking sections — never across RunCycle (which Invokes the UI thread),
    // so teardown on the UI thread can never deadlock against an in-flight tick.
    private readonly object _gate = new();
    private ICameraSource _camera;
    private int _openIndex = -1;          // device index of the currently open camera, or -1.
    private bool _ticking;                // a timer callback currently owns the camera.
    private ICameraSource _disposePending; // camera detached mid-tick; the tick disposes it.
    private System.Threading.Timer _timer;
    private volatile CameraSettings _settings;
    private bool _previewActive;          // a preview window wants frames (UI-thread only).
    private volatile bool _calibrating;
    private DateTime _lastProcessUtc = DateTime.MinValue;
    private DateTime _openedUtc;          // when the current camera was opened.
    private bool _exposureLocked;         // what the current camera was last told.
    private volatile bool _disposed;

    // Latest grabbed frame, published for the preview window. Guarded by _frameLock.
    private readonly object _frameLock = new();
    private Mat _latestFrame;
    // UTC time the current _latestFrame was grabbed from the camera. Lets calibration skip frames
    // captured before the chessboard was displayed (display + camera pipeline latency). Guarded by _frameLock.
    private DateTime _latestFrameUtc = DateTime.MinValue;

    // Latest isolated figurine crops (Mats), published for the standalone preview window.
    // Guarded by _cropLock. Produced only while a consumer wants them (preview open, or the
    // figurine overlay is active). The map overlay consumes Bitmap crops via the store.
    private readonly object _cropLock = new();
    private Mat[] _latestCrops = Array.Empty<Mat>();

    // When a preview is open we grab fast (so the feed is smooth) but still only run
    // the (expensive) detection pipeline once per configured interval.
    private const int PreviewTickMs = 66;

    // Without a preview, frames are grabbed this often. It is also the shortest detection interval,
    // used while minis are appearing or moving; a settled table waits for the configured interval.
    private const int DetectionTickMs = 500;

    // Board-display -> camera settle: calibration ignores frames grabbed within this window after
    // the chessboard is shown, so a stale pre-board frame isn't fitted. Must exceed the display
    // refresh + camera exposure/transport latency. Followed by an overall capture timeout.
    private const int CalibrationSettleMs = 500;
    private const int CalibrationCaptureTimeoutMs = 4000;

    // The black screen changes the light a lot, so the camera also needs time to adjust its exposure.
    private const int BlackScreenSettleMs = 1500;
    private const int MarkerRetries = 3;

    public event Action DetectionsUpdated;
    public DetectionStore Store => _store;

    /// <summary>How long a newly opened camera may adjust its exposure before it is locked
    /// (see <see cref="CameraSettings.LockExposure"/>).</summary>
    public TimeSpan ExposureWarmUp { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Renders the current player-view reference image the detector diffs the
    /// warped camera frame against. Used for diagnostics / capturing test fixtures.</summary>
    public Bitmap RenderReferenceView() => _renderPlayerView?.Invoke(_playerViewSize);

    public DetectionService(DetectionStore store, Func<Size, Bitmap> renderPlayerView,
        Func<Size, RectangleF> getViewRect, Size playerViewSize,
        Func<Size, float> getPixelsPerCell = null,
        Action<CalibrationScreen> showCalibrationPattern = null,
        Func<int, ICameraSource> openCamera = null,
        Func<SizeF> getScreenSize = null)
    {
        _getScreenSize = getScreenSize;
        _openCamera = openCamera ?? (index => new OpenCvCameraSource(index));
        _store = store;
        _renderPlayerView = renderPlayerView;
        _getViewRect = getViewRect;
        _getPixelsPerCell = getPixelsPerCell;
        _playerViewSize = playerViewSize;
        _showCalibrationPattern = showCalibrationPattern;
    }

    // Must be called on the UI thread (serializes with SetPreviewActive).
    public void Apply(CameraSettings settings)
    {
        _settings = settings;
        _detector.MinBlobAreaPx = settings.MinBlobAreaPx;
        _detector.MinObjectCells = settings.MinObjectCells;
        _detector.DiffThreshold = settings.DiffThreshold;
        _detector.LensDistortionK1 = settings.LensDistortionK1;
        _detector.LensDistortionK2 = settings.LensDistortionK2;
        _detector.LensCenterXFrac = settings.LensCenterXFrac;
        _detector.LensCenterYFrac = settings.LensCenterYFrac;
        _detector.ExpectedCount = settings.ExpectedFigurines;
        _detector.Glare = settings.Glare;
        ReconcileCamera();
        DetectionsUpdated?.Invoke();
    }

    /// <summary>
    /// Runs the sensitivity sweep against the latest camera frame: the user has placed a single
    /// minimal-size (one-cell) token on the map. Undistorts using the currently stored lens model,
    /// finds the sensitivity (and min size) that isolate the token, writes the result into the
    /// shared settings, applies it to the live detector, and persists. Returns the outcome for the
    /// caller to display. Call on the UI thread.
    /// </summary>
    public AutoTuneResult AutoTuneSensitivity()
    {
        if (_settings == null)
            return new AutoTuneResult { Success = false, Message = "camera not configured yet" };
        if (!TryGetLatestFrame(out var frame))
            return new AutoTuneResult { Success = false, Message = "no camera frame — open the preview first" };

        using (frame)
        using (var view = RenderReferenceView())
        {
            if (view == null)
                return new AutoTuneResult { Success = false, Message = "no map loaded" };

            float ppc = _getPixelsPerCell?.Invoke(_playerViewSize) ?? 0f;
            var result = new AutoTuner().TuneSensitivity(frame, view, ppc,
                _settings.LensCenterXFrac, _settings.LensCenterYFrac,
                _settings.LensDistortionK1, _settings.LensDistortionK2, _settings.Glare,
                _getScreenSize?.Invoke() ?? SizeF.Empty);
            if (!result.Success) return result;

            _settings.DiffThreshold = result.DiffThreshold;
            if (result.MinObjectCells > 0) _settings.MinObjectCells = result.MinObjectCells;
            else _settings.MinBlobAreaPx = result.MinBlobAreaPx;
            _detector.DiffThreshold = _settings.DiffThreshold;
            _detector.MinObjectCells = _settings.MinObjectCells;
            _detector.MinBlobAreaPx = _settings.MinBlobAreaPx;
            _settings.Save();
            DetectionsUpdated?.Invoke();
            return result;
        }
    }

    /// <summary>
    /// Runs lens calibration: displays a chessboard on the player view, captures a frame, fits the
    /// lens model (k1,k2 about a solved off-center principal point) against the board's known screen
    /// corners, writes it into settings, applies it to the live detector, and persists. Then does the
    /// same for the reflections, measured on a black screen (see <see cref="GlareMap"/>). Restores the
    /// normal player view before returning. Call on the UI thread; it stays responsive meanwhile,
    /// which matters because a detection cycle already in flight needs it to finish.
    /// </summary>
    public async Task<LensCalibrationResult> CalibrateLensAsync()
    {
        if (_settings == null)
            return new LensCalibrationResult { Success = false, Message = "camera not configured yet" };
        if (_showCalibrationPattern == null)
            return new LensCalibrationResult { Success = false, Message = "calibration display not available" };
        if (_calibrating)
            return new LensCalibrationResult { Success = false, Message = "calibration is already running" };

        _calibrating = true; // pauses detection, which would only diff the board against the map
        try
        {
            ReconcileCamera(); // grab frames fast, whatever the detection interval is
            using var frame = await FilmCalibrationScreen(CalibrationScreen.Board, CalibrationSettleMs);
            if (frame == null)
                return new LensCalibrationResult
                {
                    Success = false,
                    Message = "no fresh camera frame — open the preview and keep the camera running, then retry"
                };

            // Drawn here, not in the background: the marker bitmaps are shared with the player view.
            using var boardBmp = new Bitmap(_playerViewSize.Width, _playerViewSize.Height);
            var screenSize = _getScreenSize?.Invoke() ?? SizeF.Empty;
            using (var g = Graphics.FromImage(boardBmp))
                CalibrationPatternRenderer.DrawCalibrationBoard(g, _playerViewSize, screenSize);

            var result = await Task.Run(() => FitLens(frame, boardBmp, screenSize));
            if (!result.Success || _disposed) return result;

            _settings.LensCenterXFrac = result.Cx;
            _settings.LensCenterYFrac = result.Cy;
            _settings.LensDistortionK1 = result.K1;
            _settings.LensDistortionK2 = result.K2;
            _detector.LensCenterXFrac = result.Cx;
            _detector.LensCenterYFrac = result.Cy;
            _detector.LensDistortionK1 = result.K1;
            _detector.LensDistortionK2 = result.K2;
            _settings.Save();

            // Only now: finding the whole board has shown that the table is clear. A mini on the black
            // screen would be taken for a reflection and hidden from then on.
            result.Message += await MeasureGlareAsync(frame);
            DetectionsUpdated?.Invoke();
            return result;
        }
        finally
        {
            _showCalibrationPattern(CalibrationScreen.None);
            _lastProcessUtc = DateTime.UtcNow; // let the board leave the screen before detecting again
            _calibrating = false;
            if (!_disposed) ReconcileCamera();
        }
    }

    /// <summary>Shows a calibration screen and returns a frame of it (null on timeout, caller disposes).
    /// Waits for a frame the camera grabbed at least <paramref name="settleMs"/> AFTER the screen went
    /// up — long enough for it to repaint and the (latency-buffered) camera to actually film it.
    /// Grabbing the latest frame immediately returns the image from before.</summary>
    private Task<Mat> FilmCalibrationScreen(CalibrationScreen screen, int settleMs)
    {
        var shownAtUtc = DateTime.UtcNow;
        _showCalibrationPattern(screen);
        return Task.Run(() => TryGetFrameAfter(shownAtUtc.AddMilliseconds(settleMs),
            CalibrationCaptureTimeoutMs, out var f) ? f : null);
    }

    /// <summary>Measures the reflections, applies and persists them. Returns the outcome, to add to the
    /// lens calibration's message. <paramref name="board"/> is the frame the lens was fitted to: it
    /// shows where the markers are.</summary>
    private async Task<string> MeasureGlareAsync(Mat board)
    {
        using var black = await FilmCalibrationScreen(CalibrationScreen.Black, BlackScreenSettleMs);
        using var detector = new FigurineDetector
        {
            LensDistortionK1 = _settings.LensDistortionK1,
            LensDistortionK2 = _settings.LensDistortionK2,
            LensCenterXFrac = _settings.LensCenterXFrac,
            LensCenterYFrac = _settings.LensCenterYFrac
        };
        var glare = black == null ? null : await Task.Run(() => detector.MeasureGlare(black, board, _playerViewSize));
        // A marker can be unreadable in one frame and fine in the next.
        for (int i = 0; i < MarkerRetries && black != null && glare == null && !_disposed; i++)
        {
            using var again = await FilmCalibrationScreen(CalibrationScreen.Board, CalibrationSettleMs);
            glare = await Task.Run(() => detector.MeasureGlare(black, again, _playerViewSize));
        }
        if (_disposed) return "";
        if (black == null) return ", but reflections were not measured: no fresh camera frame — retry";

        // Without a new measurement the old one goes too: it belongs to the old lens model and light.
        _settings.Glare = glare;
        _detector.Glare = glare;
        _settings.Save();
        return glare == null
            ? ", but reflections were not measured: a corner marker could not be read — retry"
            : $", reflections on {100 * glare.Coverage:F0}% of the screen";
    }

    private LensCalibrationResult FitLens(Mat frame, Bitmap boardBmp, SizeF screenSize)
    {
        var known = CalibrationPatternRenderer.GetBoardCorners(
            new SizeF(_playerViewSize.Width, _playerViewSize.Height), out var rc);
        // How big the markers are depends on the screen, so without its size their corners are unknown.
        float sx = _playerViewSize.Width / screenSize.Width, sy = _playerViewSize.Height / screenSize.Height;
        var markers = screenSize.IsEmpty ? null : MarkerRenderer.GetMarkerCorners(screenSize).ToDictionary(m => m.Key,
            m => Array.ConvertAll(m.Value, p => new PointF(p.X * sx, p.Y * sy)));
        var result = new LensCalibrator().Calibrate(frame, known, rc, markers);
        if (!result.Success) return result;

        // Verification overlay: warp the just-captured frame with the fitted model over the
        // ideal board so the user can judge mapping quality. Best-effort — a null overlay
        // (markers momentarily lost) does not fail an otherwise-good calibration.
        using var overlayDetector = new FigurineDetector
        {
            LensDistortionK1 = result.K1,
            LensDistortionK2 = result.K2,
            LensCenterXFrac = result.Cx,
            LensCenterYFrac = result.Cy
        };
        result.AlignmentOverlay = overlayDetector.RenderAlignmentOverlay(frame, boardBmp);
        return result;
    }

    /// <summary>
    /// Opens or closes a standalone camera preview. While active, the camera stays open
    /// even if detection is disabled, and frames are grabbed fast for a smooth feed.
    /// Must be called on the UI thread.
    /// </summary>
    public void SetPreviewActive(bool active)
    {
        if (_disposed) return;
        _previewActive = active;
        ReconcileCamera();
        DetectionsUpdated?.Invoke();
    }

    /// <summary>Hands the caller a clone of the most recent camera frame (caller disposes it).</summary>
    public bool TryGetLatestFrame(out Mat frame)
    {
        lock (_frameLock)
        {
            if (_latestFrame == null || _latestFrame.Empty()) { frame = null; return false; }
            frame = _latestFrame.Clone();
            return true;
        }
    }

    /// <summary>Hands the caller clones of the most recent figurine crops (caller disposes
    /// each). Returns false when none were produced this cycle.</summary>
    public bool TryGetLatestCrops(out Mat[] crops)
    {
        lock (_cropLock)
        {
            if (_latestCrops.Length == 0) { crops = Array.Empty<Mat>(); return false; }
            crops = new Mat[_latestCrops.Length];
            for (int i = 0; i < _latestCrops.Length; i++) crops[i] = _latestCrops[i].Clone();
            return true;
        }
    }

    /// <summary>Builds GDI bitmaps (32bpp ARGB, transparent outside the figurine disc) from the
    /// detector's crop Mats, aligned 1:1 with the detections. The store takes ownership.</summary>
    private static Bitmap[] BuildCropBitmaps(Mat[] crops)
    {
        if (crops == null || crops.Length == 0) return Array.Empty<Bitmap>();
        var bmps = new Bitmap[crops.Length];
        for (int i = 0; i < crops.Length; i++)
        {
            if (crops[i] == null || crops[i].Empty()) { bmps[i] = null; continue; }
            try { bmps[i] = BitmapConverter.ToBitmap(crops[i]); }
            catch { bmps[i] = null; }
        }
        return bmps;
    }

    private bool CameraDesired() => (_settings?.Enabled ?? false) || _previewActive;

    // Opens/closes/re-targets the single camera to match the current settings and preview
    // state, then sets the timer cadence. Only crosses the open/closed boundary when
    // necessary, so the common paths never re-open (and never self-contend on the device).
    private void ReconcileCamera()
    {
        bool desired = CameraDesired();
        int wantIndex = _settings?.DeviceIndex ?? 0;

        bool open;
        int curIndex;
        lock (_gate) { open = _camera != null; curIndex = _openIndex; }

        if (open && (!desired || curIndex != wantIndex))
        {
            StopTimer();
            DetachCamera();
            open = false;
        }

        if (!desired)
        {
            StopTimer();
            _store.SetStatus(DetectionStatus.Idle, "off");
            return;
        }

        if (!open && !OpenCamera(wantIndex)) return;

        int intervalMs = _previewActive || _calibrating ? PreviewTickMs : DetectionTickMs;
        if (_timer == null)
            _timer = new System.Threading.Timer(OnTick, null, 200, intervalMs);
        else
            _timer.Change(200, intervalMs);
    }

    private bool OpenCamera(int index)
    {
        ICameraSource cam;
        try
        {
            cam = _openCamera(index);
        }
        catch (Exception ex)
        {
            _store.SetStatus(DetectionStatus.NoDevice, "open failed: " + ex.Message);
            return false;
        }
        if (!cam.IsOpen)
        {
            cam.Dispose(); // release the failed-open handle immediately, don't hold the device.
            _store.SetStatus(DetectionStatus.NoDevice, $"no device {index}");
            return false;
        }
        lock (_gate)
        {
            _camera = cam;
            _openIndex = index;
            _openedUtc = DateTime.UtcNow;
            _exposureLocked = false;
        }
        return true;
    }

    private void OnTick(object _)
    {
        ICameraSource cam;
        lock (_gate)
        {
            // Claim the camera. Single-flight (_ticking) and stop checks live under the
            // same lock as teardown, so we never run RunCycle on a disposed camera.
            if (_disposed || _camera == null || _ticking) return;
            _ticking = true;
            cam = _camera;
        }
        try
        {
            RunCycle(cam);
        }
        catch (Exception ex)
        {
            _store.SetStatus(DetectionStatus.Error, ex.Message);
        }
        finally
        {
            ICameraSource toDispose = null;
            bool disposeDetector = false;
            lock (_gate)
            {
                _ticking = false;
                // Teardown ran while we held the camera — we own its disposal now.
                if (_disposePending != null) { toDispose = _disposePending; _disposePending = null; }
                if (_disposed) disposeDetector = true;
            }
            toDispose?.Dispose();
            if (disposeDetector) { _detector.Dispose(); _tracker.Dispose(); }
            DetectionsUpdated?.Invoke();
        }
    }

    private void RunCycle(ICameraSource camera)
    {
        if (!camera.IsOpen)
        {
            _store.SetStatus(DetectionStatus.NoDevice, "camera closed");
            return;
        }
        if (!camera.TryGrab(out var frame))
        {
            _store.SetStatus(DetectionStatus.Error, "grab failed");
            return;
        }

        PublishFrame(frame);

        // Decouple the grab rate (fast, for a smooth preview) from the detection rate.
        var settings = _settings;
        var now = DateTime.UtcNow;
        bool lockExposure = settings is { LockExposure: true } && now - _openedUtc >= ExposureWarmUp;
        if (lockExposure != _exposureLocked)
        {
            camera.SetExposureLock(lockExposure);
            _exposureLocked = lockExposure;
        }
        if (settings == null || !settings.Enabled || _calibrating) return;
        // The small allowance keeps a tick that comes slightly early from being skipped.
        double wait = _tracker.Settled ? Math.Max(0.5, settings.IntervalSeconds) : 0.5;
        if ((now - _lastProcessUtc).TotalSeconds < wait - 0.1) return;
        _lastProcessUtc = now;

        using var playerView = _renderPlayerView(_playerViewSize);
        if (playerView == null)
        {
            _store.SetStatus(DetectionStatus.Idle, "no map");
            return;
        }
        var viewRect = _getViewRect(_playerViewSize);
        // Grid scale (px per 2.5 cm cell) for whole-cell radius snapping; 0 disables it.
        _detector.PixelsPerCell = _getPixelsPerCell?.Invoke(_playerViewSize) ?? 0f;
        _detector.ScreenSize = _getScreenSize?.Invoke() ?? SizeF.Empty;
        // Pictures are taken when the overlay will draw them (ShowFigurines) or the preview
        // window is showing its own crop montage.
        bool takePictures = _previewActive || settings.ShowFigurines;
        var result = _detector.Detect(frame, playerView, out var dets);
        switch (result)
        {
            case DetectStatus.Ok:
                var minis = _tracker.Update(dets, takePictures ? _detector.TakePicture : null, _detector.PixelsPerCell);
                var translated = TranslateToUnscaled(Array.ConvertAll(minis, m => m.Detection),
                    viewRect, _playerViewSize);
                Bitmap[] cropBmps = Array.Empty<Bitmap>();
                if (takePictures)
                {
                    var crops = Array.ConvertAll(minis, m => m.Crop);
                    PublishCrops(crops);                 // Mats for the preview window
                    cropBmps = BuildCropBitmaps(crops);  // Bitmaps for the map overlay
                }
                _store.Update(translated, cropBmps, DetectionStatus.Ok,
                    translated.Length == 1 ? "1 mini found" : $"{translated.Length} minis found");
                break;
            case DetectStatus.NoMarkers:
                _store.SetStatus(DetectionStatus.NoMarkers, "no markers");
                break;
            case DetectStatus.Empty:
                _store.SetStatus(DetectionStatus.Error, "empty frame");
                break;
        }
    }

    private static FigurineDetection[] TranslateToUnscaled(FigurineDetection[] dets, RectangleF view, Size size)
    {
        if (view.IsEmpty || size.Width == 0 || size.Height == 0) return dets;
        float sx = view.Width / size.Width;
        float sy = view.Height / size.Height;
        float rs = (sx + sy) / 2f;
        var result = new FigurineDetection[dets.Length];
        for (int i = 0; i < dets.Length; i++)
        {
            var d = dets[i];
            result[i] = new FigurineDetection(
                new PointF(view.X + d.Center.X * sx, view.Y + d.Center.Y * sy),
                d.Radius * rs, pictureArea:
                new RectangleF(view.X + d.PictureArea.X * sx, view.Y + d.PictureArea.Y * sy,
                    d.PictureArea.Width * sx, d.PictureArea.Height * sy));
        }
        return result;
    }

    private void PublishFrame(Mat frame)
    {
        lock (_frameLock)
        {
            if (_latestFrame != null &&
                (_latestFrame.Rows != frame.Rows || _latestFrame.Cols != frame.Cols ||
                 _latestFrame.Type() != frame.Type()))
            {
                _latestFrame.Dispose();
                _latestFrame = null;
            }
            if (_latestFrame == null) _latestFrame = frame.Clone();
            else frame.CopyTo(_latestFrame);
            _latestFrameUtc = DateTime.UtcNow;
        }
    }

    private void ClearLatestFrame()
    {
        lock (_frameLock)
        {
            _latestFrame?.Dispose();
            _latestFrame = null;
            _latestFrameUtc = DateTime.MinValue;
        }
    }

    /// <summary>Spins (briefly) until the camera publishes a frame grabbed at or after
    /// <paramref name="notBeforeUtc"/>, then clones it out (caller disposes). Returns false on
    /// timeout. Calibration uses this to discard stale frames captured before the chessboard was
    /// displayed — the settle margin baked into <paramref name="notBeforeUtc"/> must exceed the
    /// display-refresh + camera-exposure/transport latency. Never call it on the UI thread: a
    /// detection cycle waiting for that thread would stop all further frames.</summary>
    private bool TryGetFrameAfter(DateTime notBeforeUtc, int timeoutMs, out Mat frame)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (true)
        {
            lock (_frameLock)
            {
                if (_latestFrame != null && !_latestFrame.Empty() && _latestFrameUtc >= notBeforeUtc)
                {
                    frame = _latestFrame.Clone();
                    return true;
                }
            }
            if (DateTime.UtcNow >= deadline) { frame = null; return false; }
            System.Threading.Thread.Sleep(30);
        }
    }

    // Owns its own clones — the tracker disposes a mini's crop when it takes a new one.
    private void PublishCrops(Mat[] crops)
    {
        lock (_cropLock)
        {
            foreach (var c in _latestCrops) c?.Dispose();
            if (crops == null || crops.Length == 0) { _latestCrops = Array.Empty<Mat>(); return; }
            var copy = new Mat[crops.Length];
            for (int i = 0; i < crops.Length; i++) copy[i] = crops[i]?.Clone() ?? new Mat();
            _latestCrops = copy;
        }
    }

    private void ClearLatestCrops()
    {
        lock (_cropLock)
        {
            foreach (var c in _latestCrops) c?.Dispose();
            _latestCrops = Array.Empty<Mat>();
        }
    }

    private void StopTimer()
    {
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>
    /// Detaches the current camera. If a tick owns it right now, the camera is handed
    /// to that tick to dispose when it finishes — so we never dispose a VideoCapture
    /// while a native Read is in flight (which can leave the DSHOW device locked).
    /// Never blocks, so it is safe to call from the UI thread.
    /// </summary>
    private void DetachCamera()
    {
        ICameraSource cam = null;
        lock (_gate)
        {
            if (_camera == null) return;
            if (_ticking) _disposePending = _camera;
            else cam = _camera;
            _camera = null;
            _openIndex = -1;
        }
        cam?.Dispose();
        ClearLatestFrame();
        ClearLatestCrops();
    }

    public void Dispose()
    {
        _disposed = true;
        StopTimer();
        ICameraSource cam = null;
        bool disposeDetectorNow = false;
        lock (_gate)
        {
            if (_ticking)
            {
                // The in-flight tick will dispose the camera (and the detector) on exit.
                if (_camera != null) { _disposePending = _camera; _camera = null; _openIndex = -1; }
            }
            else
            {
                cam = _camera;
                _camera = null;
                _openIndex = -1;
                disposeDetectorNow = true;
            }
        }
        cam?.Dispose();
        if (disposeDetectorNow) { _detector.Dispose(); _tracker.Dispose(); }
        ClearLatestFrame();
        ClearLatestCrops();
    }
}
