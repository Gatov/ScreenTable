using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using OpenCvSharp;
using OpenCvSharp.Aruco;
using OpenCvSharp.Extensions;
using ScreenMap.Vision;

namespace ScreenMap.TestHarness;

/// <summary>
/// Runs a single capture→detect cycle against a live camera and a displayed reference
/// scene. Fills in a <see cref="DetectionResult"/> and saves diagnostic images.
/// </summary>
public class TestRunner
{
    private readonly int _settleFrames;
    private readonly string _outputDir;

    public TestRunner(int settleFrames, string outputDir)
    {
        _settleFrames = settleFrames;
        _outputDir = outputDir;
    }

    /// <summary>
    /// Films the screen and runs one detection cycle.
    /// </summary>
    /// <param name="camera">Open camera source.</param>
    /// <param name="referenceScene">What the screen shows (with markers), without the figurine.</param>
    /// <param name="result">Describes the run; the outcome is added to it.</param>
    public void RunCycle(ICameraSource camera, Bitmap referenceScene, DetectionResult result) => Guard(result, () =>
    {
        // --- Stabilize: discard N frames to let camera auto-exposure settle ---
        Mat frame = null;
        for (int i = 0; i < _settleFrames; i++)
            if (!camera.TryGrab(out frame))
            {
                result.ErrorMessage = $"Camera grab failed during settling (frame {i}/{_settleFrames})";
                result.DetectStatus = "GrabFailed";
                return;
            }

        if (frame == null || frame.Empty())
        {
            result.ErrorMessage = "No frame captured after settling";
            result.DetectStatus = "Empty";
            return;
        }

        var rawPath = Path.Combine(CreateRunDir(result), "raw-frame.png");
        Cv2.ImWrite(rawPath, frame);
        result.RawFramePath = Path.GetRelativePath(_outputDir, rawPath);
        ExecutePipeline(frame, referenceScene, result);
    });

    /// <summary>
    /// Runs a detection cycle from a pre-captured frame (replay mode).
    /// </summary>
    public void RunCycleReplay(Mat capturedFrame, Bitmap referenceScene, DetectionResult result) =>
        Guard(result, () => ExecutePipeline(capturedFrame, referenceScene, result));

    private static void Guard(DetectionResult result, Action run)
    {
        try
        {
            run();
        }
        catch (Exception ex)
        {
            result.ErrorMessage = ex.ToString();
            result.DetectStatus = "Error";
        }
    }

    private string CreateRunDir(DetectionResult result) =>
        Directory.CreateDirectory(Path.Combine(_outputDir, $"run-{result.RunId:D4}")).FullName;

    private void ExecutePipeline(Mat capturedFrame, Bitmap referenceScene, DetectionResult result)
    {
        // --- AutoTuner Check ---
        // Assume the frame width spans about 30 cells to test grid-aware tuning
        float simulatedPpc = capturedFrame.Width / 30f;
        var tuneResult = new AutoTuner().Tune(capturedFrame, referenceScene, pixelsPerCell: simulatedPpc);
        Console.Error.WriteLine($"    [AutoTuner] Success: {tuneResult.Success}, Thresh: {tuneResult.DiffThreshold}, " +
                                $"Blobs: {tuneResult.BlobCount}, MinCells: {tuneResult.MinObjectCells:F1}, k1: {tuneResult.LensDistortionK1:F2}, Msg: {tuneResult.Message}");

        using var scratch = new Mat();
        var processingFrame = new LensModel(tuneResult.LensDistortionK1).Straighten(capturedFrame, scratch);
        result.LensDistortionK1 = tuneResult.LensDistortionK1;

        // --- Run detection on raw frame for diagnostics ---
        if (tuneResult.Success)
        {
            using var rawDetector = CreateDetector(tuneResult, simulatedPpc);
            Console.Error.WriteLine("--- RAW DETECTOR ---");
            rawDetector.Detect(capturedFrame, referenceScene, out _);
            result.BlobsWithoutDistortionFix = rawDetector.LastContourCount;
        }

        // --- Count markers found (for diagnostics) ---
        using var dict = CvAruco.GetPredefinedDictionary(ArucoMarkers.DictName);
        var detParams = ArucoMarkers.CreateDetectorParameters();
        CvAruco.DetectMarkers(processingFrame, dict, out _, out var ids, detParams, out _);
        result.MarkerCount = ids?.Length ?? 0;
        result.MarkersDetected = result.MarkerCount >= ArucoMarkers.MarkerCount;

        // --- Run the detection pipeline ---
        using var detector = CreateDetector(tuneResult, simulatedPpc);
        var sw = Stopwatch.StartNew();
        Console.Error.WriteLine($"--- FINAL DETECTOR --- (k1={tuneResult.LensDistortionK1:F2}, MinCells={detector.MinObjectCells:F2}, ppc={detector.PixelsPerCell:F1})");
        var status = detector.Detect(processingFrame, referenceScene, out var detections);
        sw.Stop();

        result.BlobsWithDistortionFix = detector.LastContourCount;

        result.ProcessingMs = sw.Elapsed.TotalMilliseconds;
        result.DetectStatus = status.ToString();
        result.FigurineCount = detections.Length;
        result.Figurines = detections.Select(d => new DetectionResult.FigurineInfo
        {
            CenterX = d.Center.X,
            CenterY = d.Center.Y,
            Radius = d.Radius,
        }).ToArray();

        // --- Save annotated frame and reference scene ---
        string runDir = CreateRunDir(result);
        var annotatedPath = Path.Combine(runDir, "annotated.png");
        using (var annotated = BuildAnnotatedImage(detector.Warped.Empty() ? processingFrame : detector.Warped, detections, result))
            Cv2.ImWrite(annotatedPath, annotated);
        result.AnnotatedFramePath = Path.GetRelativePath(_outputDir, annotatedPath);

        var refPath = Path.Combine(runDir, "reference-scene.png");
        referenceScene.Save(refPath, ImageFormat.Png);
        result.ReferenceScenePath = Path.GetRelativePath(_outputDir, refPath);
    }

    private static FigurineDetector CreateDetector(AutoTuneResult tuned, float pixelsPerCell) => tuned.Success
        ? new FigurineDetector
        {
            DiffThreshold = tuned.DiffThreshold,
            MinObjectCells = tuned.MinObjectCells,
            PixelsPerCell = pixelsPerCell,
            ExpectedCount = tuned.BlobCount
        }
        : new FigurineDetector();

    /// <summary>
    /// Draws detection circles and marker info onto the camera frame for diagnostics.
    /// </summary>
    private static Mat BuildAnnotatedImage(Mat frame, FigurineDetection[] detections, DetectionResult result)
    {
        var annotated = frame.Clone();

        // Draw marker count info
        var color = result.MarkersDetected ? Scalar.LightGreen : Scalar.Red;
        Cv2.PutText(annotated,
            $"Markers: {result.MarkerCount}/4  Figurines: {result.FigurineCount}  {result.ProcessingMs:F0}ms",
            new OpenCvSharp.Point(20, 40), HersheyFonts.HersheySimplex, 1.0, color, 2);

        Cv2.PutText(annotated,
            $"Status: {result.DetectStatus}  Run: {result.RunId}",
            new OpenCvSharp.Point(20, 80), HersheyFonts.HersheySimplex, 0.8, Scalar.White, 2);

        // Draw detection circles
        foreach (var det in detections)
        {
            var center = new OpenCvSharp.Point((int)det.Center.X, (int)det.Center.Y);
            // Opaque purple circle
            Cv2.Circle(annotated, center, (int)det.Radius, new Scalar(255, 0, 128), -1);
        }

        return annotated;
    }
}
