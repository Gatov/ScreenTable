using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Newtonsoft.Json;
using ScreenMap.Vision;

namespace ScreenMap.TestHarness;

/// <summary>
/// Autonomous test harness for the ScreenMap detection pipeline.
///
/// Displays a rendered map scene (with ArUco markers) on the screen, captures from
/// an overhead camera, runs the full detect pipeline, and outputs structured JSON +
/// diagnostic images. Designed to be invoked by an automated code-improvement agent.
///
/// Usage:
///   ScreenMap.TestHarness.exe [options]
///
///   --camera  &lt;index&gt;    Camera device index (default: 1)
///   --settle  &lt;frames&gt;   Frames to discard for camera settling (default: 30)
///   --output  &lt;dir&gt;      Directory for output images/JSON (default: ./output)
///   --maps    &lt;dir&gt;      Directory containing sample map images (default: ./maps)
///   --all                Run detection on ALL maps in the directory (default: first only)
///   --loops   &lt;n&gt;        Capture→detect cycles per map (default: 1)
///   --display &lt;n&gt;        Screen index to display on (default: 0 = primary)
///   --physical           Test with a physical figurine placed on the screen (disables mock drawing)
///   --cell    &lt;px&gt;       Size of a grid cell on the screen (default: 80, the size of the mock figurine)
///   --json               Print DetectionResult JSON to stdout
///   --replay  &lt;dir&gt;      Run on the saved frames of an earlier output directory (or of one of its
///                        run directories) instead of the camera
///   --generate-chessboard &lt;file&gt;  Only write a chessboard image, to use as a map, and exit
///
/// The detector uses the CameraSettings.json next to the executable, which can be a copy of the app's, or
/// else the app's default settings.
/// </summary>
internal static class Program
{
    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp" };

    private const int MockMarginPx = 250;     // the mock figurine stays this far from the screen edge
    private const float MockRadiusPx = 40;
    private const double PositionTolerancePx = 50;

    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (GetStringArg(args, "--generate-chessboard", null) is { } chessboardPath)
        {
            GenerateChessboardImage(chessboardPath);
            return 0;
        }

        int cameraIndex = GetIntArg(args, "--camera", 1);
        string outputDir = GetStringArg(args, "--output", Path.Combine(AppContext.BaseDirectory, "output"));
        Directory.CreateDirectory(outputDir);

        var settings = CameraSettings.Load();
        int cellPx = GetIntArg(args, "--cell", (int)(2 * MockRadiusPx));
        Console.Error.WriteLine($"Detector: threshold {settings.DiffThreshold}, min size {settings.MinObjectCells:F2} cells " +
                                $"of {cellPx} px, {settings.Lens}");
        var runner = new TestRunner(GetIntArg(args, "--settle", 30), outputDir, settings, cellPx);
        var results = new List<DetectionResult>();
        int exitCode = GetStringArg(args, "--replay", null) is { } replayDir
            ? Replay(runner, replayDir, results)
            : RunLive(runner, args, cameraIndex, results);
        if (exitCode != 0 && results.Count == 0) return exitCode; // could not even start

        // --- Output ---
        var summary = new
        {
            Timestamp = DateTime.UtcNow.ToString("o"),
            CameraIndex = cameraIndex,
            TotalRuns = results.Count,
            AllMarkersDetected = results.All(r => r.MarkersDetected),
            Results = results,
        };
        string json = JsonConvert.SerializeObject(summary, Formatting.Indented);

        // Always write to file
        var summaryPath = Path.Combine(outputDir, "results.json");
        File.WriteAllText(summaryPath, json);
        Console.Error.WriteLine($"\nResults written to {summaryPath}");

        // Optionally print to stdout
        if (HasFlag(args, "--json"))
            Console.WriteLine(json);

        return exitCode;
    }

    private static bool Succeeded(DetectionResult result) =>
        result.MarkersDetected && string.IsNullOrEmpty(result.ErrorMessage);

    private static string Describe(DetectionResult result) =>
        !string.IsNullOrEmpty(result.ErrorMessage) ? "ERROR" : result.MarkersDetected ? "OK" : "MARKERS_MISSING";

    /// <summary>Runs detection on saved frames, without camera and display.</summary>
    private static int Replay(TestRunner runner, string replayDir, List<DetectionResult> results)
    {
        Console.Error.WriteLine($"Replay mode: {replayDir}");
        var runDirs = Directory.Exists(replayDir)
            ? Directory.GetDirectories(replayDir, "run-*").OrderBy(d => d).ToList() : new List<string>();
        // It can also be a single run directory.
        if (runDirs.Count == 0 && File.Exists(Path.Combine(replayDir, "raw-frame.png"))) runDirs.Add(replayDir);
        if (runDirs.Count == 0)
        {
            Console.Error.WriteLine($"No run directories found in {replayDir}");
            return 1;
        }

        int runId = 0;
        bool anyFailure = false;
        foreach (var runDir in runDirs)
        {
            string rawPath = Path.Combine(runDir, "raw-frame.png");
            if (!File.Exists(rawPath))
            {
                Console.Error.WriteLine($"Missing raw-frame.png in {runDir}");
                continue;
            }

            // Older runs saved the same picture under the first name too.
            var refPath = new[] { "clean-reference.png", "reference-scene.png" }
                .Select(name => Path.Combine(runDir, name)).FirstOrDefault(File.Exists);
            if (refPath == null)
            {
                Console.Error.WriteLine($"Missing reference image in {runDir}");
                continue;
            }

            var dirName = new DirectoryInfo(runDir).Name;
            runId = dirName.StartsWith("run-") && int.TryParse(dirName.Substring(4), out int parsedId) ? parsedId : runId + 1;

            Console.Error.WriteLine($"\n=== Replaying: {dirName} ===");
            using var capturedFrame = OpenCvSharp.Cv2.ImRead(rawPath);
            using var referenceScene = (Bitmap)Image.FromFile(refPath);
            var result = new DetectionResult { RunId = runId, MapName = "replay" };
            runner.RunCycleReplay(capturedFrame, referenceScene, result);
            results.Add(result);
            Console.Error.WriteLine(
                $"  Replay [{dirName}]: {Describe(result)} | markers={result.MarkerCount}/4 | " +
                $"figurines={result.FigurineCount} | {result.ProcessingMs:F0}ms");
            anyFailure |= !Succeeded(result);
        }
        return anyFailure ? 1 : 0;
    }

    /// <summary>Shows scenes on the screen and films them.</summary>
    private static int RunLive(TestRunner runner, string[] args, int cameraIndex, List<DetectionResult> results)
    {
        var mapFiles = FindMapImages(GetStringArg(args, "--maps", Path.Combine(AppContext.BaseDirectory, "maps")));
        if (!HasFlag(args, "--all")) mapFiles = mapFiles.Take(1).ToList();
        int loops = GetIntArg(args, "--loops", 1);
        bool physicalFigurine = HasFlag(args, "--physical");

        using var camera = OpenCamera(cameraIndex);
        if (camera == null) return 2;

        // --- Select display screen ---
        int displayIndex = GetIntArg(args, "--display", 0);
        var screens = Screen.AllScreens;
        if (displayIndex < 0 || displayIndex >= screens.Length)
        {
            Console.Error.WriteLine($"WARNING: Display index {displayIndex} out of range (0..{screens.Length - 1}), using primary.");
            displayIndex = 0;
        }
        var bounds = screens[displayIndex].Bounds;
        Console.Error.WriteLine($"Displaying on screen {displayIndex}: {bounds.Width}x{bounds.Height} @ ({bounds.X},{bounds.Y})");

        using var displayForm = new DisplayForm();
        displayForm.GoFullscreen(screens[displayIndex]);
        displayForm.Show();
        Application.DoEvents(); // force the form to paint once

        // Shows the scene, with a mock figurine if it has a place, and detects it against the plain scene.
        DetectionResult Film(Bitmap scene, PointF? mock, string mapName, int seed)
        {
            var displayed = (Bitmap)scene.Clone(); // the form disposes it
            if (mock is { } place) DrawMockFigurine(displayed, place);
            displayForm.SetScene(displayed);
            Application.DoEvents();
            System.Threading.Thread.Sleep(500); // let the screen update and the camera see it

            var result = new DetectionResult { RunId = results.Count + 1, MapName = mapName, RandomSeed = seed };
            runner.RunCycle(camera, scene, result);
            results.Add(result);
            return result;
        }

        bool anyFailure = false;
        foreach (var mapFile in mapFiles)
        {
            string mapName = Path.GetFileName(mapFile);
            Console.Error.WriteLine($"\n=== Map: {mapName} ===");
            using var map = (Bitmap)Image.FromFile(mapFile);
            for (int loop = 0; loop < loops; loop++)
            {
                int seed = Environment.TickCount + results.Count + 1;
                var rng = new Random(seed);
                using var scene = TestSceneRenderer.RenderScene(bounds.Size, map, rng); // a random view of the map
                PointF? mock = physicalFigurine ? null : new PointF(
                    rng.Next(MockMarginPx, Math.Max(MockMarginPx + 1, bounds.Width - MockMarginPx)),
                    rng.Next(MockMarginPx, Math.Max(MockMarginPx + 1, bounds.Height - MockMarginPx)));
                var result = Film(scene, mock, mapName, seed);

                // Verify if the detected figurine matches the mock position (or if a physical figurine was found)
                var centers = Array.ConvertAll(result.Figurines, f => new PointF(f.CenterX, f.CenterY));
                bool found = mock is { } expected
                    ? Array.Exists(centers, c => Distance(c, expected) < PositionTolerancePx)
                    : centers.Length > 0;
                PointF? target = mock ?? (found ? centers[0] : null);
                string status = Succeeded(result)
                    ? found ? "OK_MATCH" : physicalFigurine ? "NO_FIGURINE" : "POS_MISMATCH"
                    : Describe(result);
                Console.Error.WriteLine(
                    $"  Run {result.RunId} [{(physicalFigurine ? "Physical" : "Random")}]: {status} | markers={result.MarkerCount}/4 | " +
                    $"figurines={result.FigurineCount} (target: {(target is { } t ? $"{t.X:F0},{t.Y:F0}" : "none")}) | {result.ProcessingMs:F0}ms");
                anyFailure |= !Succeeded(result) || !found;
            }
        }

        if (mapFiles.Count == 0)
        {
            Console.Error.WriteLine("\nNo map images found, running with solid background.");
            int seed = Environment.TickCount + 1;
            using var scene = TestSceneRenderer.RenderScene(bounds.Size, null, new Random(seed));
            anyFailure |= !Succeeded(Film(scene, null, "(no map)", seed));
        }
        return anyFailure ? 1 : 0;
    }

    private static ICameraSource OpenCamera(int index)
    {
        Console.Error.WriteLine($"Opening camera {index}...");
        try
        {
            var camera = new OpenCvCameraSource(index);
            if (camera.IsOpen)
            {
                Console.Error.WriteLine($"Camera {index} opened ({camera.GetType().Name}).");
                return camera;
            }
            camera.Dispose();
            Console.Error.WriteLine($"FATAL: Camera {index} is not available.");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FATAL: Cannot open camera {index}: {ex.Message}");
        }
        return null;
    }

    /// <summary>Draws a highly contrasting white circle with black outline to guarantee luma diff.</summary>
    private static void DrawMockFigurine(Bitmap scene, PointF center)
    {
        using var g = Graphics.FromImage(scene);
        using var pen = new Pen(Color.Black, 6);
        var circle = new RectangleF(center.X - MockRadiusPx, center.Y - MockRadiusPx, MockRadiusPx * 2, MockRadiusPx * 2);
        g.FillEllipse(Brushes.White, circle);
        g.DrawEllipse(pen, circle);
    }

    private static double Distance(PointF a, PointF b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    private static List<string> FindMapImages(string dir)
    {
        if (!Directory.Exists(dir))
        {
            Console.Error.WriteLine($"Maps directory not found: {dir}");
            return new List<string>();
        }
        var files = Directory.GetFiles(dir)
            .Where(f => ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .OrderBy(f => f)
            .ToList();
        Console.Error.WriteLine($"Found {files.Count} map image(s) in {dir}");
        return files;
    }

    private static bool HasFlag(string[] args, string flag) => args.Contains(flag, StringComparer.OrdinalIgnoreCase);

    private static int GetIntArg(string[] args, string flag, int defaultValue) =>
        int.TryParse(GetStringArg(args, flag, null), out int value) ? value : defaultValue;

    private static void GenerateChessboardImage(string path)
    {
        const int width = 3840, height = 2160, cellSize = 128;
        using var bmp = new Bitmap(width, height);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        for (int y = 0; y < height; y += cellSize)
            for (int x = 0; x < width; x += cellSize)
                if ((x / cellSize + y / cellSize) % 2 != 0)
                    g.FillRectangle(Brushes.Black, x, y, cellSize, cellSize);
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine($"Generated chessboard map to: {path}");
    }

    private static string GetStringArg(string[] args, string name, string defaultValue)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return defaultValue;
    }
}
