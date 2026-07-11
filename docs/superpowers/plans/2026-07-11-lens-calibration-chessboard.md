# Chessboard Lens Calibration Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the guessed single-`k1`, center-locked auto-distortion with a displayed-chessboard calibration that fits a parametric lens model (`k1, k2` about a solved off-center principal point) from one capture.

**Architecture:** Display a black/white chessboard on the player-view screen; film it; every corner's screen coordinate is known by construction. Fit `cx, cy, k1, k2` by a nested coarse-to-fine search (outer = 4 distortion params; inner = `UndistortPoints` + best-fit homography; objective = corner reprojection RMS). Persist the four numbers; the live pipeline whole-frame-undistorts with them, then runs the *existing* 4-point ArUco homography — which now aligns the interior because the barrel is gone.

**Tech Stack:** C# / .NET 8 (`net8.0-windows`, WinForms), OpenCvSharp4, NUnit 4, Newtonsoft.Json.

## Global Constraints

- Target framework: `net8.0-windows`; `Nullable` is **disabled** in both Vision and Tests projects — do not add `?`-nullable annotations.
- Principal point is persisted as a **fraction of frame size** (`0..1`), default `0.5, 0.5` (= today's centered behavior). Never persist absolute pixels.
- Distortion coefficient order everywhere: `distCoeffs = [k1, k2, 0, 0, 0]` (radial only; no tangential, no `k3`).
- Intrinsics approximation (unchanged from current code): `fx = fy = frame.Width`, `cx = cxFrac * width`, `cy = cyFrac * height`.
- Undistort no-op guard: correction runs only when `|k1| > 0.001 || |k2| > 0.001`.
- Test framework is NUnit 4 (`Assert.That(actual, Is....)`); match the style in `ScreenMap.Tests/AutoTunerTests.cs`.
- Run tests with: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "<filter>"` from `C:/Work/ScreenTable`.
- Commit after every task. Do not skip hooks.

---

## File Structure

- **Create** `ScreenMap.Vision/CalibrationPatternRenderer.cs` — renders the chessboard onto a `Graphics` and returns the exact screen coordinates of every inner corner. One responsibility: the known/reference side of the correspondence set.
- **Create** `ScreenMap.Vision/LensCalibrator.cs` — the fit. Two entry points: a pure corner-list overload (unit-testable) and an image overload (detects corners, disambiguates orientation, delegates).
- **Modify** `ScreenMap.Vision/FigurineDetector.cs` — generalize `Undistort` to the full model via a new overload (keep the 3-arg legacy one); add `LensDistortionK2`, `LensCenterXFrac`, `LensCenterYFrac`; update the `Detect` guard; add `RenderAlignmentOverlay` (verification blend).
- **Modify** `ScreenMap.Vision/CameraSettings.cs` — add `LensDistortionK2`, `LensCenterXFrac`, `LensCenterYFrac`.
- **Modify** `ScreenMap.Vision/DetectionService.cs` — copy new fields in `Apply`; add `CalibrateLens()` + a render-pattern hook.
- **Modify** `ScreenMap/GMMainForm.cs` + `GMMainForm.Designer.cs` — "Calibrate lens" button + handler.
- **Create** `ScreenMap.Tests/LensCalibratorTests.cs` — fit round-trip + pattern-renderer tests.
- **Modify** `ScreenMap.Tests/FigurineDetectionTests.cs` — off-center + `k2` undistort-path test.

---

## Task 1: Generalize FigurineDetector undistortion to the full model

**Files:**
- Modify: `ScreenMap.Vision/FigurineDetector.cs` (properties ~line 71–73, `Detect` guard ~line 110–116, `Undistort` ~line 470–480)
- Test: `ScreenMap.Tests/AutoTunerTests.cs` (add one test alongside `Detector_NonZeroK1_UndistortsAndStillDetects`)

**Interfaces:**
- Consumes: nothing new.
- Produces:
  - `FigurineDetector.LensDistortionK2 { get; set; }` (double, default 0)
  - `FigurineDetector.LensCenterXFrac { get; set; }` (double, default 0.5)
  - `FigurineDetector.LensCenterYFrac { get; set; }` (double, default 0.5)
  - `static void FigurineDetector.Undistort(Mat src, Mat dst, double cxFrac, double cyFrac, double k1, double k2)`
  - Legacy `static void FigurineDetector.Undistort(Mat src, Mat dst, double k1)` still exists (delegates with `0.5, 0.5, k1, 0`).

- [ ] **Step 1: Write the failing test**

Add to `ScreenMap.Tests/AutoTunerTests.cs`:

```csharp
[Test]
public void Detector_OffCenterK2_UndistortsAndStillDetects()
{
    var (frame, view) = LoadCapture("20260531-185301");
    using (frame)
    using (view)
    {
        // Full model: off-center principal point + second radial term must not break the pipeline.
        using var tuned = new FigurineDetector
        {
            DiffThreshold = 80,
            MinBlobAreaPx = 1500,
            LensDistortionK1 = 0.05,
            LensDistortionK2 = 0.01,
            LensCenterXFrac = 0.52,
            LensCenterYFrac = 0.48
        };
        var status = tuned.Detect(frame, view, out var dets);

        Assert.That(status, Is.EqualTo(DetectStatus.Ok), "markers still found after full undistortion");
        Assert.That(dets.Length, Is.GreaterThanOrEqualTo(1), "the token survives the full undistort path");
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~Detector_OffCenterK2"`
Expected: FAIL to compile — `LensDistortionK2` / `LensCenterXFrac` / `LensCenterYFrac` do not exist.

- [ ] **Step 3: Add the properties**

In `FigurineDetector.cs`, right after the existing `LensDistortionK1` property (~line 73):

```csharp
/// <summary>Second radial distortion coefficient (OpenCV k2), applied with
/// <see cref="LensDistortionK1"/>. 0 by default.</summary>
public double LensDistortionK2 { get; set; } = 0.0;

/// <summary>Principal point X as a fraction of frame width (0..1). 0.5 = frame center
/// (legacy behavior). Set by lens calibration; corrects an off-center optical axis.</summary>
public double LensCenterXFrac { get; set; } = 0.5;

/// <summary>Principal point Y as a fraction of frame height (0..1). 0.5 = frame center.</summary>
public double LensCenterYFrac { get; set; } = 0.5;
```

- [ ] **Step 4: Rework the `Undistort` helper into two overloads**

Replace the existing `Undistort` method (~line 470–480) with:

```csharp
/// <summary>Removes lens fisheye/barrel distortion from <paramref name="src"/> into
/// <paramref name="dst"/> using radial coefficients k1, k2 about a principal point given as a
/// fraction of frame size. Intrinsics: fx=fy=width. Shared by the live detector and calibration.</summary>
public static void Undistort(Mat src, Mat dst, double cxFrac, double cyFrac, double k1, double k2)
{
    using var K = Mat.Eye(3, 3, MatType.CV_64FC1).ToMat();
    K.Set<double>(0, 0, src.Width);            // fx
    K.Set<double>(1, 1, src.Width);            // fy
    K.Set<double>(0, 2, cxFrac * src.Width);   // cx
    K.Set<double>(1, 2, cyFrac * src.Height);  // cy
    using var distCoeffs = Mat.Zeros(1, 5, MatType.CV_64FC1).ToMat();
    distCoeffs.Set<double>(0, 0, k1);
    distCoeffs.Set<double>(0, 1, k2);
    Cv2.Undistort(src, dst, K, distCoeffs);
}

/// <summary>Legacy single-coefficient, center-locked overload. Kept for the auto-distortion
/// sweep and its tests.</summary>
public static void Undistort(Mat src, Mat dst, double k1)
    => Undistort(src, dst, 0.5, 0.5, k1, 0.0);
```

- [ ] **Step 5: Update the `Detect` undistort guard**

In `Detect` (~line 110–116), replace the guard block with:

```csharp
Mat workingFrame = cameraFrame;
if (Math.Abs(LensDistortionK1) > 0.001 || Math.Abs(LensDistortionK2) > 0.001)
{
    EnsureMat(ref _undistorted, cameraFrame.Rows, cameraFrame.Cols, cameraFrame.Type());
    Undistort(cameraFrame, _undistorted, LensCenterXFrac, LensCenterYFrac,
        LensDistortionK1, LensDistortionK2);
    workingFrame = _undistorted;
}
```

- [ ] **Step 6: Run the test to verify it passes**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~Detector_OffCenterK2"`
Expected: PASS.

- [ ] **Step 7: Run the full distortion regression to confirm nothing broke**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~AutoTunerTests"`
Expected: PASS (legacy 3-arg `Undistort` still used by `AutoTuner`; `Detector_NonZeroK1_UndistortsAndStillDetects` still green).

- [ ] **Step 8: Commit**

```bash
git add ScreenMap.Vision/FigurineDetector.cs ScreenMap.Tests/AutoTunerTests.cs
git commit -m "Generalize FigurineDetector undistortion to k1,k2 + off-center principal point"
```

---

## Task 2: Persist the full model in CameraSettings

**Files:**
- Modify: `ScreenMap.Vision/CameraSettings.cs` (add fields after `LensDistortionK1`, ~line 24)
- Test: `ScreenMap.Tests/LensCalibratorTests.cs` (create the file with a back-compat test)

**Interfaces:**
- Consumes: nothing.
- Produces:
  - `CameraSettings.LensDistortionK2 { get; set; }` (double, default 0.0)
  - `CameraSettings.LensCenterXFrac { get; set; }` (double, default 0.5)
  - `CameraSettings.LensCenterYFrac { get; set; }` (double, default 0.5)

- [ ] **Step 1: Write the failing test (creates the test file)**

Create `ScreenMap.Tests/LensCalibratorTests.cs`:

```csharp
using Newtonsoft.Json;
using NUnit.Framework;
using ScreenMap.Vision;

namespace ScreenMap.Tests;

[TestFixture]
public class LensCalibratorTests
{
    [Test]
    public void CameraSettings_OldJsonWithoutNewFields_DefaultsToCenteredNoK2()
    {
        // A settings file written before this feature has no k2/center fields.
        const string legacyJson = "{ \"LensDistortionK1\": 0.05 }";
        var s = JsonConvert.DeserializeObject<CameraSettings>(legacyJson);

        Assert.That(s.LensDistortionK1, Is.EqualTo(0.05));
        Assert.That(s.LensDistortionK2, Is.EqualTo(0.0), "k2 defaults to 0 for old files");
        Assert.That(s.LensCenterXFrac, Is.EqualTo(0.5), "center X defaults to frame center");
        Assert.That(s.LensCenterYFrac, Is.EqualTo(0.5), "center Y defaults to frame center");
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~CameraSettings_OldJson"`
Expected: FAIL to compile — the three properties do not exist.

- [ ] **Step 3: Add the fields**

In `CameraSettings.cs`, immediately after the `LensDistortionK1` property (~line 24):

```csharp
/// <summary>Second radial distortion coefficient (OpenCV k2). 0 = none. Set by lens calibration.</summary>
public double LensDistortionK2 { get; set; } = 0.0;
/// <summary>Principal point X as a fraction of frame width (0..1). 0.5 = center. Set by calibration.</summary>
public double LensCenterXFrac { get; set; } = 0.5;
/// <summary>Principal point Y as a fraction of frame height (0..1). 0.5 = center. Set by calibration.</summary>
public double LensCenterYFrac { get; set; } = 0.5;
```

- [ ] **Step 4: Wire the fields into `DetectionService.Apply`**

In `DetectionService.cs`, in `Apply` (~line 70) after `_detector.LensDistortionK1 = settings.LensDistortionK1;` add:

```csharp
_detector.LensDistortionK2 = settings.LensDistortionK2;
_detector.LensCenterXFrac = settings.LensCenterXFrac;
_detector.LensCenterYFrac = settings.LensCenterYFrac;
```

- [ ] **Step 5: Run test to verify it passes**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~CameraSettings_OldJson"`
Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add ScreenMap.Vision/CameraSettings.cs ScreenMap.Vision/DetectionService.cs ScreenMap.Tests/LensCalibratorTests.cs
git commit -m "Persist k2 + off-center principal point in CameraSettings, apply to detector"
```

---

## Task 3: CalibrationPatternRenderer — draw the board, return known corners

**Files:**
- Create: `ScreenMap.Vision/CalibrationPatternRenderer.cs`
- Test: `ScreenMap.Tests/LensCalibratorTests.cs` (add tests)

**Interfaces:**
- Consumes: `MarkerRenderer.DrawCornerFiducials(Graphics, SizeF)` (existing).
- Produces:
  - `const int CalibrationPatternRenderer.CornersWide = 9;`  // inner corners across
  - `const int CalibrationPatternRenderer.CornersHigh = 6;`  // inner corners down
  - `static void CalibrationPatternRenderer.DrawCalibrationBoard(Graphics g, SizeF clientSize)`
  - `static IReadOnlyList<PointF> CalibrationPatternRenderer.GetBoardCorners(SizeF clientSize, out Size innerCornersRC)` — row-major (top-to-bottom, left-to-right); `innerCornersRC = new Size(CornersWide, CornersHigh)`.

**Board geometry (single source of truth, used by both methods):** the chessboard occupies a centered rectangle inset by `InsetFrac = 0.18` of each side (keeps squares clear of the corner fiducials). With `CornersWide` × `CornersHigh` *inner* corners there are `CornersWide+1` × `CornersHigh+1` *squares*. Square size = usable width / (CornersWide+1) and usable height / (CornersHigh+1). Inner corner (col c, row r), c in `0..CornersWide-1`, r in `0..CornersHigh-1`, sits at `(originX + (c+1)*sqW, originY + (r+1)*sqH)`.

- [ ] **Step 1: Write the failing tests**

Add to `LensCalibratorTests.cs` (add `using System.Drawing;`, `using OpenCvSharp;`, `using OpenCvSharp.Extensions;`, `using System.Linq;` at the top):

```csharp
[Test]
public void GetBoardCorners_ReturnsFullInnerGridWithinBounds()
{
    var size = new SizeF(960, 540);
    var corners = CalibrationPatternRenderer.GetBoardCorners(size, out var rc);

    Assert.That(rc.Width, Is.EqualTo(CalibrationPatternRenderer.CornersWide));
    Assert.That(rc.Height, Is.EqualTo(CalibrationPatternRenderer.CornersHigh));
    Assert.That(corners.Count, Is.EqualTo(rc.Width * rc.Height));
    Assert.That(corners.All(p => p.X > 0 && p.X < 960 && p.Y > 0 && p.Y < 540), Is.True,
        "every corner lies inside the client area");
}

[Test]
public void DrawCalibrationBoard_RendersADetectableChessboard()
{
    var size = new Size(960, 540);
    using var bmp = new Bitmap(size.Width, size.Height);
    using (var g = Graphics.FromImage(bmp))
        CalibrationPatternRenderer.DrawCalibrationBoard(g, size);

    using var bgra = BitmapConverter.ToMat(bmp);
    using var gray = bgra.CvtColor(ColorConversionCodes.BGRA2GRAY);
    var patternSize = new OpenCvSharp.Size(
        CalibrationPatternRenderer.CornersWide, CalibrationPatternRenderer.CornersHigh);
    bool found = Cv2.FindChessboardCorners(gray, patternSize, out var pts,
        ChessboardFlags.AdaptiveThresh | ChessboardFlags.NormalizeImage);

    Assert.That(found, Is.True, "the rendered board is detectable by OpenCV");
    Assert.That(pts.Length, Is.EqualTo(patternSize.Width * patternSize.Height));
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~BoardCorners|FullyQualifiedName~DetectableChessboard"`
Expected: FAIL to compile — `CalibrationPatternRenderer` does not exist.

- [ ] **Step 3: Create the renderer**

Create `ScreenMap.Vision/CalibrationPatternRenderer.cs`:

```csharp
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ScreenMap.Vision;

/// <summary>
/// Renders the black/white chessboard used for lens calibration and reports the exact screen
/// coordinates of every inner corner. The rendered board fills a centered, inset rectangle so
/// its squares stay clear of the four ArUco corner fiducials (also drawn, for orientation).
/// </summary>
public static class CalibrationPatternRenderer
{
    /// <summary>Inner chessboard corners across (columns).</summary>
    public const int CornersWide = 9;
    /// <summary>Inner chessboard corners down (rows).</summary>
    public const int CornersHigh = 6;
    /// <summary>Fraction of each side the board is inset from the client edge.</summary>
    private const float InsetFrac = 0.18f;

    private static void Geometry(SizeF clientSize,
        out float originX, out float originY, out float sqW, out float sqH)
    {
        float w = clientSize.Width, h = clientSize.Height;
        float usableW = w * (1f - 2f * InsetFrac);
        float usableH = h * (1f - 2f * InsetFrac);
        sqW = usableW / (CornersWide + 1);
        sqH = usableH / (CornersHigh + 1);
        originX = w * InsetFrac;
        originY = h * InsetFrac;
    }

    /// <summary>Draws the chessboard plus the four ArUco corner fiducials.</summary>
    public static void DrawCalibrationBoard(Graphics g, SizeF clientSize)
    {
        Geometry(clientSize, out float ox, out float oy, out float sqW, out float sqH);
        var prevInterp = g.InterpolationMode;
        var prevComp = g.CompositingMode;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.CompositingMode = CompositingMode.SourceCopy;

        // White backing so squares have consistent contrast, then black squares on a checker.
        g.FillRectangle(Brushes.White, 0, 0, clientSize.Width, clientSize.Height);
        int cols = CornersWide + 1, rows = CornersHigh + 1;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                if (((r + c) & 1) == 0)
                    g.FillRectangle(Brushes.Black, ox + c * sqW, oy + r * sqH, sqW, sqH);

        g.InterpolationMode = prevInterp;
        g.CompositingMode = prevComp;

        // Orientation fiducials on top (same layout the detector aligns against).
        MarkerRenderer.DrawCornerFiducials(g, clientSize);
    }

    /// <summary>The screen coordinates of every inner chessboard corner, row-major
    /// (top row left-to-right, then next row). Matches <see cref="DrawCalibrationBoard"/>.</summary>
    public static IReadOnlyList<PointF> GetBoardCorners(SizeF clientSize, out Size innerCornersRC)
    {
        Geometry(clientSize, out float ox, out float oy, out float sqW, out float sqH);
        innerCornersRC = new Size(CornersWide, CornersHigh);
        var pts = new List<PointF>(CornersWide * CornersHigh);
        for (int r = 0; r < CornersHigh; r++)
            for (int c = 0; c < CornersWide; c++)
                pts.Add(new PointF(ox + (c + 1) * sqW, oy + (r + 1) * sqH));
        return pts;
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~BoardCorners|FullyQualifiedName~DetectableChessboard"`
Expected: PASS. If `FindChessboardCorners` fails to detect, the squares are too small/large — adjust `InsetFrac` only, keep corner counts, and re-run.

- [ ] **Step 5: Commit**

```bash
git add ScreenMap.Vision/CalibrationPatternRenderer.cs ScreenMap.Tests/LensCalibratorTests.cs
git commit -m "Add CalibrationPatternRenderer: chessboard + known inner-corner coordinates"
```

---

## Task 4: LensCalibrator core fit (corner-list overload)

**Files:**
- Create: `ScreenMap.Vision/LensCalibrator.cs`
- Test: `ScreenMap.Tests/LensCalibratorTests.cs` (add round-trip tests)

**Interfaces:**
- Consumes: nothing new.
- Produces:
  - `sealed class LensCalibrationResult` with public fields `bool Success; double Cx, Cy, K1, K2; double RmsReprojPx; string Message; System.Drawing.Bitmap AlignmentOverlay;` (`Cx,Cy` are fractions of frame size; `AlignmentOverlay` is set later by `DetectionService`, null here).
  - `sealed class LensCalibrator` with:
    - `LensCalibrationResult Calibrate(IReadOnlyList<Point2f> detectedCorners, IReadOnlyList<PointF> knownScreenCorners, Size frameSize)` — pairs are 1:1 by index; fits `cx,cy,k1,k2` by nested search.
    - `double MaxAcceptableRmsPx { get; set; } = 6.0;` — success gate.

**Fit math (implement exactly):** for candidate `(cxFrac, cyFrac, k1, k2)` build `K` (`fx=fy=frameSize.Width`, `cx=cxFrac*W`, `cy=cyFrac*H`) and `distCoeffs=[k1,k2,0,0,0]`; `Cv2.UndistortPoints(detected, K, distCoeffs)` → normalized ideal points; `Cv2.FindHomography(ideal→known)`; reproject ideal through the homography (`Cv2.PerspectiveTransform`) and compute RMS pixel distance to `known`. Search ranges: `cxFrac,cyFrac ∈ [0.35,0.65]`, `k1 ∈ [-0.05,0.30]`, `k2 ∈ [-0.15,0.15]`; 3 refinement passes, each 5 samples per axis, shrinking the range to ±1 step around the best sample.

- [ ] **Step 1: Write the failing tests**

Add to `LensCalibratorTests.cs` a private forward-distortion helper and two tests. The helper distorts *undistorted* normalized points with the exact convention `Cv2.UndistortPoints` inverts, so a clean round-trip must recover the inputs:

```csharp
// Forward radial distortion in normalized space (the model UndistortPoints inverts):
// x_d = x_u * (1 + k1 r^2 + k2 r^4),  r^2 = x_u^2 + y_u^2.  Then map to pixels via K.
private static List<Point2f> SynthesizeDetectedCorners(
    IReadOnlyList<PointF> knownScreen, Size frame,
    double cxFrac, double cyFrac, double k1, double k2)
{
    double fx = frame.Width, fy = frame.Width;
    double cx = cxFrac * frame.Width, cy = cyFrac * frame.Height;

    // A fixed, mild homography from screen space to normalized ideal space (an arbitrary but
    // invertible nuisance the fit solves for). Here: center and scale the screen coordinates.
    double sw = frame.Width, sh = frame.Height;
    var detected = new List<Point2f>(knownScreen.Count);
    foreach (var p in knownScreen)
    {
        // screen -> normalized ideal (undistorted)
        double xu = (p.X / sw) - 0.5;
        double yu = (p.Y / sh) - 0.5;
        double r2 = xu * xu + yu * yu;
        double f = 1 + k1 * r2 + k2 * r2 * r2;
        double xd = xu * f, yd = yu * f;
        // normalized distorted -> pixel
        detected.Add(new Point2f((float)(fx * xd + cx), (float)(fy * yd + cy)));
    }
    return detected;
}

[Test]
public void Calibrate_ZeroDistortion_RecoversCenteredNoDistortion()
{
    var frame = new Size(1280, 720);
    var known = CalibrationPatternRenderer.GetBoardCorners(new SizeF(960, 540), out _);
    var detected = SynthesizeDetectedCorners(known, frame, 0.5, 0.5, 0.0, 0.0);

    var r = new LensCalibrator().Calibrate(detected, known, frame);

    Assert.That(r.Success, Is.True);
    Assert.That(r.K1, Is.EqualTo(0.0).Within(0.01));
    Assert.That(r.K2, Is.EqualTo(0.0).Within(0.02));
    Assert.That(r.Cx, Is.EqualTo(0.5).Within(0.02));
    Assert.That(r.Cy, Is.EqualTo(0.5).Within(0.02));
    Assert.That(r.RmsReprojPx, Is.LessThan(1.0));
}

[Test]
public void Calibrate_OffCenterBarrel_RecoversKnownParameters()
{
    var frame = new Size(1280, 720);
    var known = CalibrationPatternRenderer.GetBoardCorners(new SizeF(960, 540), out _);
    const double cx = 0.54, cy = 0.47, k1 = 0.12, k2 = 0.03;
    var detected = SynthesizeDetectedCorners(known, frame, cx, cy, k1, k2);

    var r = new LensCalibrator().Calibrate(detected, known, frame);

    Assert.That(r.Success, Is.True);
    Assert.That(r.K1, Is.EqualTo(k1).Within(0.02), "recovers k1");
    Assert.That(r.K2, Is.EqualTo(k2).Within(0.03), "recovers k2");
    Assert.That(r.Cx, Is.EqualTo(cx).Within(0.03), "recovers off-center cx");
    Assert.That(r.Cy, Is.EqualTo(cy).Within(0.03), "recovers off-center cy");
    Assert.That(r.RmsReprojPx, Is.LessThan(1.5));
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~Calibrate_"`
Expected: FAIL to compile — `LensCalibrator` / `LensCalibrationResult` do not exist.

- [ ] **Step 3: Create the calibrator**

Create `ScreenMap.Vision/LensCalibrator.cs`:

```csharp
using System;
using System.Collections.Generic;
using System.Drawing;
using OpenCvSharp;
using Point2f = OpenCvSharp.Point2f;
using Size = System.Drawing.Size;

namespace ScreenMap.Vision;

/// <summary>Outcome of a lens calibration fit. Cx/Cy are the principal point as a fraction of
/// frame size (0..1); K1/K2 are radial distortion coefficients.</summary>
public sealed class LensCalibrationResult
{
    public bool Success;
    public double Cx = 0.5, Cy = 0.5;
    public double K1, K2;
    public double RmsReprojPx = double.MaxValue;
    public string Message = "";
    /// <summary>Post-fit 50/50 blend of the corrected camera board over the reference board, for
    /// the user to judge mapping quality. Set by DetectionService; null on failure. Caller disposes.</summary>
    public System.Drawing.Bitmap AlignmentOverlay;
}

/// <summary>
/// Fits a parametric lens model (radial k1,k2 about a solved off-center principal point) from a
/// single dense set of chessboard-corner correspondences between the camera frame and the known
/// screen coordinates. Nested coarse-to-fine search: outer over (cx,cy,k1,k2); inner solves the
/// best-fit homography and measures corner reprojection RMS. No multi-view (screen is one plane).
/// </summary>
public sealed class LensCalibrator
{
    /// <summary>Fit is rejected above this reprojection RMS (screen pixels).</summary>
    public double MaxAcceptableRmsPx { get; set; } = 6.0;

    public LensCalibrationResult Calibrate(IReadOnlyList<Point2f> detectedCorners,
        IReadOnlyList<PointF> knownScreenCorners, Size frameSize)
    {
        if (detectedCorners == null || knownScreenCorners == null ||
            detectedCorners.Count != knownScreenCorners.Count || detectedCorners.Count < 8)
            return new LensCalibrationResult { Success = false, Message = "corner sets missing or mismatched" };

        var detected = new List<Point2f>(detectedCorners);
        var known = new Point2f[knownScreenCorners.Count];
        for (int i = 0; i < known.Length; i++)
            known[i] = new Point2f(knownScreenCorners[i].X, knownScreenCorners[i].Y);

        // Search ranges (see plan). lo/hi per axis: cxFrac, cyFrac, k1, k2.
        double[] lo = { 0.35, 0.35, -0.05, -0.15 };
        double[] hi = { 0.65, 0.65, 0.30, 0.15 };
        double[] best = { 0.5, 0.5, 0.0, 0.0 };
        double bestRms = double.MaxValue;

        const int samples = 5, passes = 3;
        for (int pass = 0; pass < passes; pass++)
        {
            double[] step = new double[4];
            for (int a = 0; a < 4; a++) step[a] = (hi[a] - lo[a]) / (samples - 1);

            for (int i0 = 0; i0 < samples; i0++)
            for (int i1 = 0; i1 < samples; i1++)
            for (int i2 = 0; i2 < samples; i2++)
            for (int i3 = 0; i3 < samples; i3++)
            {
                double cxF = lo[0] + i0 * step[0];
                double cyF = lo[1] + i1 * step[1];
                double k1 = lo[2] + i2 * step[2];
                double k2 = lo[3] + i3 * step[3];
                double rms = Reproject(detected, known, frameSize, cxF, cyF, k1, k2);
                if (rms < bestRms)
                {
                    bestRms = rms;
                    best[0] = cxF; best[1] = cyF; best[2] = k1; best[3] = k2;
                }
            }

            // Shrink each range to +/- one step around the current best for the next pass.
            for (int a = 0; a < 4; a++)
            {
                double nlo = best[a] - step[a], nhi = best[a] + step[a];
                lo[a] = nlo; hi[a] = nhi;
            }
        }

        bool ok = bestRms <= MaxAcceptableRmsPx;
        return new LensCalibrationResult
        {
            Success = ok,
            Cx = best[0], Cy = best[1], K1 = best[2], K2 = best[3],
            RmsReprojPx = bestRms,
            Message = ok
                ? $"lens calibrated: cx={best[0]:F3} cy={best[1]:F3} k1={best[2]:F3} k2={best[3]:F3} (rms {bestRms:F2}px)"
                : $"calibration failed: reprojection {bestRms:F1}px too high — reduce glare, refocus, retry"
        };
    }

    // RMS pixel error of the known corners after undistort(candidate) + best-fit homography.
    private static double Reproject(IReadOnlyList<Point2f> detected, Point2f[] known, Size frame,
        double cxFrac, double cyFrac, double k1, double k2)
    {
        using var K = Mat.Eye(3, 3, MatType.CV_64FC1).ToMat();
        K.Set<double>(0, 0, frame.Width);
        K.Set<double>(1, 1, frame.Width);
        K.Set<double>(0, 2, cxFrac * frame.Width);
        K.Set<double>(1, 2, cyFrac * frame.Height);
        using var dist = Mat.Zeros(1, 5, MatType.CV_64FC1).ToMat();
        dist.Set<double>(0, 0, k1);
        dist.Set<double>(0, 1, k2);

        // Undistort detected pixels to normalized ideal points (no new camera matrix => normalized).
        var detArr = new Point2f[detected.Count];
        for (int i = 0; i < detArr.Length; i++) detArr[i] = detected[i];
        Point2f[] ideal = Cv2.UndistortPoints(detArr, K, dist);

        using var H = Cv2.FindHomography(InputArray.Create(ideal), InputArray.Create(known));
        if (H.Empty()) return double.MaxValue;

        Point2f[] mapped = Cv2.PerspectiveTransform(ideal, H);
        double sum = 0;
        for (int i = 0; i < mapped.Length; i++)
        {
            double dx = mapped[i].X - known[i].X, dy = mapped[i].Y - known[i].Y;
            sum += dx * dx + dy * dy;
        }
        return Math.Sqrt(sum / mapped.Length);
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~Calibrate_"`
Expected: PASS both. If recovery is close but outside tolerance, increase `passes` to 4 (finer refinement) — do not widen tolerances.

- [ ] **Step 5: Commit**

```bash
git add ScreenMap.Vision/LensCalibrator.cs ScreenMap.Tests/LensCalibratorTests.cs
git commit -m "Add LensCalibrator core fit: nested search recovers cx,cy,k1,k2 from corner pairs"
```

---

## Task 5: LensCalibrator image overload (detect + orient + delegate)

**Files:**
- Modify: `ScreenMap.Vision/LensCalibrator.cs` (add image overload + orientation helper)
- Test: `ScreenMap.Tests/LensCalibratorTests.cs` (add image round-trip test)

**Interfaces:**
- Consumes: `CalibrationPatternRenderer.GetBoardCorners`, `Cv2.FindChessboardCornersSB`/`FindChessboardCorners`, `Cv2.CornerSubPix`, the Task 4 corner-list `Calibrate`.
- Produces:
  - `LensCalibrationResult LensCalibrator.Calibrate(Mat frame, IReadOnlyList<PointF> knownScreenCorners, System.Drawing.Size innerCornersRC)`.

**Orientation rule:** `FindChessboardCorners` returns the grid starting from one end with a 180° ambiguity (it never transposes, only reverses). `GetBoardCorners` is row-major top-left→bottom-right. Decide reversal by comparing the detected grid's first vs last point against the *centroid direction*: if detected[0] is farther from the frame's top-left than detected[last], the list is reversed — reverse it (and the `known` order stays fixed). This aligns both to top-left-first.

- [ ] **Step 1: Write the failing test**

Add to `LensCalibratorTests.cs`. It renders the board, distorts the *image* with a known model via `FigurineDetector.Undistort`'s inverse is unavailable — so instead render undistorted and assert near-zero recovery (the honest image-path check without a physical camera):

```csharp
[Test]
public void Calibrate_FromRenderedBoardImage_RecoversNearZeroDistortion()
{
    var size = new Size(960, 540);
    using var bmp = new Bitmap(size.Width, size.Height);
    using (var g = Graphics.FromImage(bmp))
        CalibrationPatternRenderer.DrawCalibrationBoard(g, size);

    using var bgra = BitmapConverter.ToMat(bmp);
    using var frame = bgra.CvtColor(ColorConversionCodes.BGRA2BGR);

    var known = CalibrationPatternRenderer.GetBoardCorners(new SizeF(size.Width, size.Height),
        out var rc);
    var r = new LensCalibrator().Calibrate(frame, known, rc);

    Assert.That(r.Success, Is.True, "clean rendered board calibrates");
    Assert.That(r.K1, Is.EqualTo(0.0).Within(0.03), "undistorted image -> ~zero k1");
    Assert.That(r.RmsReprojPx, Is.LessThan(3.0));
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~FromRenderedBoardImage"`
Expected: FAIL to compile — the `Mat` overload does not exist.

- [ ] **Step 3: Add the image overload + orientation helper**

In `LensCalibrator.cs`, add these methods to the `LensCalibrator` class:

```csharp
/// <summary>Detects the chessboard in <paramref name="frame"/>, aligns its corner order to
/// <paramref name="knownScreenCorners"/> (row-major, top-left first), and fits the lens model.</summary>
public LensCalibrationResult Calibrate(Mat frame, IReadOnlyList<PointF> knownScreenCorners,
    Size innerCornersRC)
{
    if (frame == null || frame.Empty())
        return new LensCalibrationResult { Success = false, Message = "no camera frame" };

    using var gray = frame.Channels() == 1 ? frame.Clone() : frame.CvtColor(ColorConversionCodes.BGR2GRAY);
    var pattern = new OpenCvSharp.Size(innerCornersRC.Width, innerCornersRC.Height);

    Point2f[] found;
    bool ok;
    try
    {
        ok = Cv2.FindChessboardCornersSB(gray, pattern, out found);
    }
    catch (OpenCvSharpException)
    {
        ok = false; found = System.Array.Empty<Point2f>();
    }
    if (!ok || found.Length != pattern.Width * pattern.Height)
    {
        ok = Cv2.FindChessboardCorners(gray, pattern, out found,
            ChessboardFlags.AdaptiveThresh | ChessboardFlags.NormalizeImage);
        if (ok)
            found = Cv2.CornerSubPix(gray, found, new OpenCvSharp.Size(11, 11),
                new OpenCvSharp.Size(-1, -1),
                new TermCriteria(CriteriaTypes.Eps | CriteriaTypes.MaxIter, 30, 0.01));
    }
    if (!ok || found.Length != pattern.Width * pattern.Height)
        return new LensCalibrationResult
        {
            Success = false,
            Message = "chessboard not found — clear the table, reduce glare, keep the whole board in view"
        };

    var oriented = OrientToTopLeft(found);
    return Calibrate(oriented, knownScreenCorners, new Size(frame.Width, frame.Height));
}

// FindChessboardCorners yields the grid with a 180-degree ambiguity (reversed or not, never
// transposed). Normalize so index 0 is the corner nearest the frame's top-left.
private static IReadOnlyList<Point2f> OrientToTopLeft(Point2f[] found)
{
    Point2f first = found[0], last = found[found.Length - 1];
    double d0 = first.X * first.X + first.Y * first.Y;      // dist^2 from (0,0)
    double dN = last.X * last.X + last.Y * last.Y;
    if (d0 <= dN) return found;
    var rev = new Point2f[found.Length];
    for (int i = 0; i < found.Length; i++) rev[i] = found[found.Length - 1 - i];
    return rev;
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~FromRenderedBoardImage"`
Expected: PASS.

- [ ] **Step 5: Run all LensCalibrator + pattern tests together**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~LensCalibratorTests"`
Expected: PASS (all six: back-compat, two board-corner, two fit round-trip, one image).

- [ ] **Step 6: Commit**

```bash
git add ScreenMap.Vision/LensCalibrator.cs ScreenMap.Tests/LensCalibratorTests.cs
git commit -m "Add LensCalibrator image overload: detect chessboard, orient, fit"
```

---

## Task 6: FigurineDetector.RenderAlignmentOverlay (verification blend)

**Files:**
- Modify: `ScreenMap.Vision/FigurineDetector.cs` (add public method near `Undistort`)
- Test: `ScreenMap.Tests/LensCalibratorTests.cs` (add two tests)

**Interfaces:**
- Consumes: the full-model `Undistort` (Task 1), private `DetectMarkerCenters`, `MarkerRenderer.GetFiducialCenters`, `CalibrationPatternRenderer.DrawCalibrationBoard`.
- Produces: `Bitmap FigurineDetector.RenderAlignmentOverlay(Mat frame, Bitmap referenceView)` — undistorts + warps `frame` to reference geometry using the detector's current lens model + the four ArUco markers, blends 50/50 over `referenceView`; returns null if the markers aren't found. Caller disposes.

- [ ] **Step 1: Write the failing tests**

Add to `LensCalibratorTests.cs`:

```csharp
[Test]
public void RenderAlignmentOverlay_WithMarkers_ReturnsBlendAtReferenceSize()
{
    var size = new Size(960, 540);
    using var board = new Bitmap(size.Width, size.Height);
    using (var g = Graphics.FromImage(board))
        CalibrationPatternRenderer.DrawCalibrationBoard(g, size);
    using var bgra = BitmapConverter.ToMat(board);
    using var frame = bgra.CvtColor(ColorConversionCodes.BGRA2BGR);

    using var detector = new FigurineDetector();
    using var overlay = detector.RenderAlignmentOverlay(frame, board);

    Assert.That(overlay, Is.Not.Null, "markers present -> overlay produced");
    Assert.That(overlay.Width, Is.EqualTo(size.Width));
    Assert.That(overlay.Height, Is.EqualTo(size.Height));
}

[Test]
public void RenderAlignmentOverlay_NoMarkers_ReturnsNull()
{
    using var blank = new Mat(540, 960, MatType.CV_8UC3, Scalar.All(128));
    using var reference = new Bitmap(960, 540);
    using var detector = new FigurineDetector();
    var overlay = detector.RenderAlignmentOverlay(blank, reference);

    Assert.That(overlay, Is.Null, "no markers -> null");
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~RenderAlignmentOverlay"`
Expected: FAIL to compile — `RenderAlignmentOverlay` does not exist.

- [ ] **Step 3: Add the method**

In `FigurineDetector.cs`, add after the `Undistort` overloads:

```csharp
/// <summary>Undistorts + warps <paramref name="frame"/> to reference geometry using this
/// detector's current lens model and the four ArUco markers, then blends it 50/50 over
/// <paramref name="referenceView"/>. Aligned content looks sharp; misalignment ghosts. Returns
/// null if the markers aren't found. Caller owns/disposes the returned bitmap. Standalone
/// (own scratch Mats) so it never races the live Detect buffers.</summary>
public Bitmap RenderAlignmentOverlay(Mat frame, Bitmap referenceView)
{
    if (frame == null || frame.Empty() || referenceView == null) return null;

    Mat working = frame;
    Mat undistortScratch = null;
    if (Math.Abs(LensDistortionK1) > 0.001 || Math.Abs(LensDistortionK2) > 0.001)
    {
        undistortScratch = new Mat();
        Undistort(frame, undistortScratch, LensCenterXFrac, LensCenterYFrac,
            LensDistortionK1, LensDistortionK2);
        working = undistortScratch;
    }
    try
    {
        var src = DetectMarkerCenters(working);
        if (src == null) return null;

        int dstW = referenceView.Width, dstH = referenceView.Height;
        var refCenters = MarkerRenderer.GetFiducialCenters(new SizeF(dstW, dstH));
        var srcPts = new[] { src[0], src[1], src[2], src[3] };
        var dstPts = new[] { refCenters[0], refCenters[1], refCenters[2], refCenters[3] };
        using var h = Cv2.GetPerspectiveTransform(srcPts, dstPts);
        using var warped = new Mat();
        Cv2.WarpPerspective(working, warped, h, new OpenCvSharp.Size(dstW, dstH));

        using var refMat = BitmapConverter.ToMat(referenceView);
        using var refBgr = refMat.Channels() == 4
            ? refMat.CvtColor(ColorConversionCodes.BGRA2BGR) : refMat.Clone();
        using var blend = new Mat();
        Cv2.AddWeighted(warped, 0.5, refBgr, 0.5, 0, blend);
        return BitmapConverter.ToBitmap(blend);
    }
    finally { undistortScratch?.Dispose(); }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj --filter "FullyQualifiedName~RenderAlignmentOverlay"`
Expected: PASS both.

- [ ] **Step 5: Commit**

```bash
git add ScreenMap.Vision/FigurineDetector.cs ScreenMap.Tests/LensCalibratorTests.cs
git commit -m "Add FigurineDetector.RenderAlignmentOverlay: 50/50 corrected-camera-over-reference blend"
```

---

## Task 7: DetectionService.CalibrateLens orchestration

**Files:**
- Modify: `ScreenMap.Vision/DetectionService.cs` (constructor field, new method)

**Interfaces:**
- Consumes: `LensCalibrator`, `CalibrationPatternRenderer`, `FigurineDetector.RenderAlignmentOverlay` (Task 6), existing `TryGetLatestFrame`, `_settings`, `_detector`, `_playerViewSize`.
- Produces:
  - Constructor param `Action<bool> showCalibrationPattern = null` — called with `true` to display the board on the player view (and block until visible), `false` to restore the normal view.
  - `LensCalibrationResult DetectionService.CalibrateLens()` — its `AlignmentOverlay` is the post-fit verification blend (null on failure).

**Note on the render hook:** the UI owns the player view, so the service cannot draw the board itself. The host passes a callback that swaps the player view to the calibration board (`true`) and back (`false`). The service captures a frame while the board is shown.

- [ ] **Step 1: Add the constructor field**

In `DetectionService.cs`, add a field near the other `Func`s (~line 12):

```csharp
private readonly Action<bool> _showCalibrationPattern;
```

Extend the constructor signature (~line 52-54) and assignment (~line 59):

```csharp
public DetectionService(DetectionStore store, Func<Size, Bitmap> renderPlayerView,
    Func<Size, RectangleF> getViewRect, Size playerViewSize,
    Func<Size, float> getPixelsPerCell = null,
    Action<bool> showCalibrationPattern = null)
{
    _store = store;
    _renderPlayerView = renderPlayerView;
    _getViewRect = getViewRect;
    _getPixelsPerCell = getPixelsPerCell;
    _playerViewSize = playerViewSize;
    _showCalibrationPattern = showCalibrationPattern;
}
```

- [ ] **Step 2: Add the `CalibrateLens` method**

After `AutoTuneSensitivity` (~line 106) add:

```csharp
/// <summary>
/// Runs lens calibration: displays a chessboard on the player view, captures a frame, fits the
/// lens model (k1,k2 about a solved off-center principal point) against the board's known screen
/// corners, writes it into settings, applies it to the live detector, and persists. Restores the
/// normal player view before returning. Call on the UI thread.
/// </summary>
public LensCalibrationResult CalibrateLens()
{
    if (_settings == null)
        return new LensCalibrationResult { Success = false, Message = "camera not configured yet" };
    if (_showCalibrationPattern == null)
        return new LensCalibrationResult { Success = false, Message = "calibration display not available" };

    _showCalibrationPattern(true);
    try
    {
        if (!TryGetLatestFrame(out var frame))
            return new LensCalibrationResult { Success = false, Message = "no camera frame — open the preview first" };

        using (frame)
        {
            var known = CalibrationPatternRenderer.GetBoardCorners(
                new SizeF(_playerViewSize.Width, _playerViewSize.Height), out var rc);
            var result = new LensCalibrator().Calibrate(frame, known, rc);
            if (!result.Success) return result;

            _settings.LensCenterXFrac = result.Cx;
            _settings.LensCenterYFrac = result.Cy;
            _settings.LensDistortionK1 = result.K1;
            _settings.LensDistortionK2 = result.K2;
            _detector.LensCenterXFrac = result.Cx;
            _detector.LensCenterYFrac = result.Cy;
            _detector.LensDistortionK1 = result.K1;
            _detector.LensDistortionK2 = result.K2;
            _settings.Save();
            DetectionsUpdated?.Invoke();

            // Verification overlay: warp the just-captured frame with the fitted model over the
            // ideal board so the user can judge mapping quality. Best-effort — a null overlay
            // (markers momentarily lost) does not fail an otherwise-good calibration.
            using (var boardBmp = new Bitmap(_playerViewSize.Width, _playerViewSize.Height))
            {
                using (var g = Graphics.FromImage(boardBmp))
                    CalibrationPatternRenderer.DrawCalibrationBoard(g,
                        new SizeF(_playerViewSize.Width, _playerViewSize.Height));
                result.AlignmentOverlay = _detector.RenderAlignmentOverlay(frame, boardBmp);
            }
            return result;
        }
    }
    finally
    {
        _showCalibrationPattern(false);
    }
}
```

- [ ] **Step 3: Build to verify it compiles**

Run: `dotnet build ScreenMap.Vision/ScreenMap.Vision.csproj`
Expected: Build succeeded. (Existing callers of the constructor still compile — the new parameter is optional.)

- [ ] **Step 4: Run the full test project to confirm no regressions**

Run: `dotnet test ScreenMap.Tests/ScreenMap.Tests.csproj`
Expected: PASS (all tests, including the pre-existing suites).

- [ ] **Step 5: Commit**

```bash
git add ScreenMap.Vision/DetectionService.cs
git commit -m "Add DetectionService.CalibrateLens: display board, capture, fit, persist"
```

---

## Task 8: "Calibrate lens" button and host wiring

**Files:**
- Modify: `ScreenMap/GMMainForm.Designer.cs` (declare + configure the bar button)
- Modify: `ScreenMap/GMMainForm.cs` (handler; pass the `showCalibrationPattern` callback when constructing `DetectionService`)

**Interfaces:**
- Consumes: `DetectionService.CalibrateLens()`, `CalibrationPatternRenderer.DrawCalibrationBoard`.
- Produces: user-visible calibration button.

> This task is UI wiring with no unit test; verify by building and a manual run. Exact widget names depend on the existing toolbar (`barButtonItemAutoDistortion` / `barButtonItemAutoSensitivity` are the siblings to copy). Find them first.

- [ ] **Step 1: Locate the existing auto-tune button wiring**

Run: `git grep -n "barButtonItemAutoSensitivity\|barButtonItemAutoDistortion\|new DetectionService(" -- ScreenMap`
Expected: the Designer declarations/registrations and the handler(s) for the two auto-tune buttons, plus the `DetectionService` construction site — copy their patterns exactly.

- [ ] **Step 2: Add the button in the Designer**

Mirror `barButtonItemAutoSensitivity` in `GMMainForm.Designer.cs`: declare a `barButtonItemCalibrateLens` field, add it to the same bar's item collection, set `Caption = "Calibrate lens"`, and register its `ItemClick` handler. (Match the exact DevExpress/WinForms API the sibling uses.)

- [ ] **Step 3: Pass the calibration-pattern callback to DetectionService**

At the `new DetectionService(...)` construction site in `GMMainForm.cs`, add the `showCalibrationPattern` argument. It must swap the player view to the board on `true` and restore it on `false`, on the UI thread. Using the same player-view surface the app already renders to:

```csharp
showCalibrationPattern: show =>
{
    _playersMap.ShowCalibrationBoard = show;   // a bool the players-map paint path checks
    _playersMap.Invalidate();
    _playersMap.Update();                       // force an immediate repaint so the frame we grab shows it
});
```

In the players-map paint routine, when `ShowCalibrationBoard` is true, draw `CalibrationPatternRenderer.DrawCalibrationBoard(g, ClientSize)` instead of the normal map. (Add the `public bool ShowCalibrationBoard { get; set; }` field to the players-map control; gate its existing paint on it.)

- [ ] **Step 4: Add the click handler**

Mirror the auto-sensitivity handler in `GMMainForm.cs`:

```csharp
private void barButtonItemCalibrateLens_ItemClick(object sender, ItemClickEventArgs e)
{
    if (MessageBox.Show(
            "Clear the table. A checkerboard will appear on the screen — keep the camera still " +
            "and glare low, then click OK. Calibration will straighten the whole map.",
            "Calibrate lens", MessageBoxButtons.OKCancel) != DialogResult.OK)
        return;

    Cursor = Cursors.WaitCursor;
    LensCalibrationResult r;
    try { r = _detectionService.CalibrateLens(); }
    finally { Cursor = Cursors.Default; }

    UpdateCameraStatus(r.Message);

    // Show the verification blend so the user can judge how well the corrected camera maps.
    if (r.AlignmentOverlay != null)
    {
        using var dlg = new Form { Text = "Calibration alignment — sharp = good, ghosted = re-run",
            ClientSize = r.AlignmentOverlay.Size, StartPosition = FormStartPosition.CenterParent };
        using var pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom,
            Image = r.AlignmentOverlay };
        dlg.Controls.Add(pic);
        dlg.ShowDialog(this);
        r.AlignmentOverlay.Dispose();
    }
}
```

(Adjust `MessageBox`/`ItemClickEventArgs`/`UpdateCameraStatus`/`_detectionService` names to the ones the sibling handler already uses. `LensCalibrationResult` is in `ScreenMap.Vision`. If the app already has a preview window, show the overlay there instead of the ad-hoc `Form`.)

- [ ] **Step 5: Build the whole solution**

Run: `dotnet build ScreenTable.sln`
Expected: Build succeeded.

- [ ] **Step 6: Manual verification**

Launch the app, open the camera preview, aim at the screen, click **Calibrate lens**. Confirm: the checkerboard appears, the status reports `lens calibrated: cx=… cy=… k1=… k2=… (rms …px)`, the **alignment overlay dialog** shows the corrected camera board blended over the ideal board (sharp = good fit; ghosted/doubled edges = re-run), the normal map returns after closing it, and interior ghost detections on a cleared table are reduced versus before. If the board is not detected, reduce glare / refocus and retry.

- [ ] **Step 7: Commit**

```bash
git add ScreenMap/GMMainForm.cs ScreenMap/GMMainForm.Designer.cs
git commit -m "Add Calibrate lens button and player-view chessboard display"
```

---

## Self-Review Notes

- **Spec coverage:** pattern renderer (§1 → Task 3), the fit (§2 → Tasks 4–5), live apply (§3 → Task 1), persistence (§4 → Task 2), orchestration (§5 → Task 7), UI (§6 → Task 8), verification overlay (§7 → Task 6 render + Task 7 wire + Task 8 display), data flow (Task 7 wiring). Testing section → tests in Tasks 1–6. Out-of-scope items (p1/p2, k3, dense remap, gray-code, auto-recalib, async, live blend) are respected — none introduced.
- **Legacy path:** `AutoTuner.TuneDistortion` and the 3-arg `Undistort` overload are untouched, so `AutoTunerTests` stays green (Task 1 Step 7 verifies).
- **Type consistency:** `LensCalibrationResult` fields (`Cx,Cy,K1,K2,RmsReprojPx,Message,AlignmentOverlay`), the two `Calibrate` overloads, `RenderAlignmentOverlay(Mat,Bitmap)`, `CornersWide/CornersHigh`, `GetBoardCorners(out Size)`, and the new `FigurineDetector`/`CameraSettings` members are named identically wherever referenced across tasks.
- **Overlay ownership:** `RenderAlignmentOverlay` (Task 6) and `CalibrateLens` (Task 7) return the bitmap to the caller; the UI handler (Task 8) disposes it after the dialog closes.
- **Known implementation risk:** `Cv2.FindChessboardCornersSB` availability varies by OpenCvSharp build — Task 5 falls back to `FindChessboardCorners` + `CornerSubPix`. The `showCalibrationPattern` callback in Task 8 assumes the players-map control is the surface the camera films; confirm during Step 1/3.
```

