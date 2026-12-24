# Chessboard lens calibration (dense, off-center, parametric)

## Goal

Replace the current single-`k1`, guessed, center-locked auto-distortion with a **displayed
chessboard calibration** that produces a proper parametric lens model — radial coefficients
`k1, k2` about a **solved (off-center) principal point `cx, cy`** — from a **single capture**.

This fixes the two observed failures of today's approach:

1. **Interior barrel bulge.** The four ArUco corners align but the map interior curves,
   producing ghost diffs (false token detections) mid-map.
2. **Off-center optical axis.** The lens center is not the frame center; a center-locked model
   cannot straighten an asymmetric bulge.

## Background — current state (what's wrong)

- `AutoTuner.TuneDistortion` sweeps `k1` over `0.0 → 0.2 step 0.025`, undistorts the whole frame
  (`FigurineDetector.Undistort`, **center hard-locked** at `width/2, height/2`, **only `k1`**),
  and picks the `k1` that minimizes **total diff "confidence energy"** on a token-free frame.
- Three structural problems:
  - **Sparse correspondences.** The live warp is a **4-point homography** from the four ArUco
    corners (`FigurineDetector.Detect`). Four points fix the corners exactly and say *nothing*
    about the interior — a homography cannot represent barrel curvature. No interior data exists
    to constrain the correction.
  - **Indirect objective.** Diff energy is dominated by brightness, screen texture, and
    registration residual, not by straightness. It is a weak proxy for "map is straight."
  - **Wrong / incomplete model.** Center is locked to the frame center; only `k1` is fit. Real
    barrel distortion off a re-photographed screen needs `k1, k2` about the true center.
- `CameraSettings` persists only `LensDistortionK1` (default `0.0`). `FigurineDetector.Undistort`
  is a `static` helper hardcoding center + single `k1`. A manual `k1` slider exists in
  `CameraSettingsForm`.

### Why a chessboard, and why one frame

The map is **a screen we control**. We can *display* any known pattern and film it. A chessboard
fills the interior with dozens of corners at **exactly known screen coordinates** — the dense
correspondences the four ArUco markers can never provide. One capture is enough because every
corner's screen position is known by construction (we rendered it).

### Why not vanilla `Cv2.CalibrateCamera`

Zhang calibration needs the target at **multiple tilts** to separate focal / principal point /
distortion. **We cannot tilt a screen** — it is one fixed plane. A single coplanar view is
degenerate for `cx, cy` in `CalibrateCamera`; it returns a garbage center. We therefore fit a
**2D screen→image model** whose parameters *are* well-determined from one dense planar view.

## Design

### Model

Physical formation of a filmed flat screen through a distorting lens:

```
screen point  --H-->  ideal (rectilinear) image point  --radial distort(cx,cy,k1,k2)-->  observed camera pixel
```

Correction inverts it: `observed --undistort(cx,cy,k1,k2)--> ideal --H⁻¹--> screen`.

We fit **four distortion parameters** `cx, cy, k1, k2`. The homography `H` is *not* persisted from
calibration — it is re-solved live every frame from the four ArUco markers (as today). Once the
interior is straight, screen→image is a true projective map and the existing 4-point homography
aligns the interior correctly. **This keeps the live pipeline almost unchanged.**

`cx, cy` are stored as **fractions of frame size** (`0..1`) so they are resolution-independent;
default `0.5, 0.5` reproduces today's centered behavior.

### 1. Displayed calibration pattern — new `CalibrationPatternRenderer` (Vision)

A `static` renderer mirroring `MarkerRenderer`'s style:

```csharp
// Draws a solid-contrast chessboard filling the fiducial quad, plus the four existing
// ArUco corner fiducials (for orientation + so a live homography reference is available).
public static void DrawCalibrationBoard(Graphics g, SizeF clientSize);

// The exact screen coordinates of every interior chessboard corner, row-major, matching
// what DrawCalibrationBoard rendered — the "known" side of the correspondence set.
public static IReadOnlyList<PointF> GetBoardCorners(SizeF clientSize, out Size innerCornersRC);
```

- **Black/white** squares, not R/G. `FindChessboardCornersSB` needs luminance contrast; red/green
  are close in luminance and detect poorly off a re-photographed screen. (The user's color-coding
  instinct — identify cells in one frame — is already satisfied: we *rendered* the board, so every
  corner's screen coordinate is known without decoding color. Orientation ambiguity is resolved by
  the four ArUco fiducials, below.)
- Board occupies the interior of the fiducial quad (inset so squares stay clear of the markers).
- Square count chosen so each square is comfortably larger than a camera pixel cluster at the
  detector reference resolution (target ~9×6 interior corners; final count tuned during
  implementation against a captured frame).
- The four ArUco fiducials are drawn on top (reusing `MarkerRenderer`) so the captured frame also
  yields marker centers — used only to **disambiguate the chessboard's flip/rotation**.

### 2. The fit — new `LensCalibrator` (Vision)

```csharp
public sealed class LensCalibrationResult
{
    public bool Success;
    public double Cx, Cy;        // principal point as a fraction of frame size (0..1)
    public double K1, K2;
    public double RmsReprojPx;   // fit quality, in screen pixels
    public string Message;
}

public sealed class LensCalibrator
{
    // frame: captured camera image of the displayed board.
    // knownScreenCorners: GetBoardCorners output (reference/screen space).
    // innerCornersRC: chessboard inner-corner grid dimensions.
    public LensCalibrationResult Calibrate(Mat frame, IReadOnlyList<PointF> knownScreenCorners,
                                           Size innerCornersRC);
}
```

Steps:

1. **Detect corners.** `Cv2.FindChessboardCornersSB` (robust to the re-photographed screen);
   fall back to `FindChessboardCorners` + `CornerSubPix` if SB is unavailable in the OpenCvSharp
   build. Abort with a clear message if the full grid is not found.
2. **Order / disambiguate.** `FindChessboardCorners` returns corners in board order but with a
   flip/rotation ambiguity. Resolve it by comparing corner layout against the four detected ArUco
   marker centers (which fix top-left/​orientation), so detected corners pair 1:1 with
   `knownScreenCorners`.
3. **Fit `cx, cy, k1, k2`** by **nested coarse-to-fine search** (reuses the existing sweep idiom;
   no hand-written Jacobians):
   - **Outer:** coarse grid over `(cx, cy, k1, k2)`, then refine around the best cell (2–3 zoom
     levels). Ranges: `cx, cy ∈ [0.35, 0.65]` of frame; `k1 ∈ [-0.05, 0.30]`; `k2 ∈ [-0.15, 0.15]`.
   - **Inner (per candidate):** build `K` from `(cx, cy)` (with `fx = fy = width`), `distCoeffs =
     [k1, k2, 0, 0, 0]`; `Cv2.UndistortPoints` the detected corners to ideal points; solve the
     best-fit homography to `knownScreenCorners` via `Cv2.FindHomography` (DLT — the N-point cousin
     of the `GetPerspectiveTransform` already used); **objective = RMS reprojection error** of
     `H · ideal` vs the known screen corners.
   - Return the `(cx, cy, k1, k2)` with minimum RMS, plus `RmsReprojPx`.
4. **Sanity gate.** Reject (Success=false) if best RMS exceeds a threshold (e.g. > a few screen
   pixels) — means the board wasn't cleanly seen; tell the user to reduce glare / refocus.

The objective is **direct** (known corner reprojection), unlike today's diff-energy proxy.

### 3. Apply live — `FigurineDetector` (Vision)

Generalize the correction from "single `k1` about center" to the full model:

```csharp
public double LensDistortionK1 { get; set; }          // existing
public double LensDistortionK2 { get; set; }          // new, default 0
public double LensCenterXFrac { get; set; } = 0.5;    // new, default center
public double LensCenterYFrac { get; set; } = 0.5;    // new, default center
```

- Rework `static Undistort` to take the full model:

```csharp
public static void Undistort(Mat src, Mat dst,
    double cxFrac, double cyFrac, double k1, double k2);
```

  builds `K` with `cx = cxFrac * width`, `cy = cyFrac * height`, `distCoeffs = [k1, k2, 0, 0, 0]`,
  and calls `Cv2.Undistort`. The `Detect` undistort guard triggers when
  `|k1| > 0.001 || |k2| > 0.001` (center offset alone with zero radial is a no-op).
- The rest of `Detect` (marker detection, 4-point homography warp, diff pipeline) is **unchanged**;
  it now runs on a properly straightened frame.

### 4. Persistence — `CameraSettings` (Vision)

```csharp
public double LensDistortionK2 { get; set; } = 0.0;      // new
public double LensCenterXFrac { get; set; } = 0.5;       // new (fraction of frame width)
public double LensCenterYFrac { get; set; } = 0.5;       // new (fraction of frame height)
```

Keep `LensDistortionK1`. Existing `CameraSettings.json` files deserialize with the new fields at
their defaults (`k2 = 0`, center `0.5, 0.5`) — old behavior preserved. `Apply` copies all four
onto the detector.

### 5. Orchestration — `DetectionService` (Vision)

New capability distinct from the two auto-tune sweeps: it must **put a pattern on the player view,
capture, then remove it**. Add a render-pattern hook and a calibration entry point.

```csharp
// Constructor gains an optional callback that renders the calibration board onto the player
// view (full-screen) and returns once it is visibly displayed; passing null disables calibration.
public AutoTuneResult CalibrateLens();   // returns a result the UI can display
```

Flow (UI thread):

1. Ask the caller (via the new render hook) to **display the calibration board** on the player
   view and hold. 2. Grab the latest camera frame (existing `TryGetLatestFrame`). 3. Compute known
   corners with `CalibrationPatternRenderer.GetBoardCorners(_playerViewSize, …)`. 4. Run
   `LensCalibrator.Calibrate`. 5. On success, store `LensCenterXFrac/Y`, `LensDistortionK1/K2` into
   `_settings`, apply to `_detector`, `Save()`, raise `DetectionsUpdated`, and **build the
   verification overlay** (§7). 6. **Restore the normal player view** (remove the board) regardless
   of outcome.

The result carries an `AlignmentOverlay` bitmap (null on failure) the UI shows so the user can
judge mapping quality (§7).

`AutoTuneSensitivity` is unchanged and still reads the stored distortion model. `AutoTuneDistortion`
(the old single-`k1` sweep) and `AutoTuner.TuneDistortion` are **retained but demoted**: kept for
the legacy combined `AutoTuner.Tune` and its tests, no longer on the primary UI path.

### 6. UI — `GMMainForm` + Designer

- Add a **"Calibrate lens"** button that drives `DetectionService.CalibrateLens()` with a wait
  cursor. Prompt: *"Clear the table. A checkerboard will appear on the screen — keep the camera
  still and glare low, then click OK. Calibration will straighten the whole map."* Report
  `RmsReprojPx` on success, the failure message otherwise (`UpdateCameraStatus`, mirroring the
  existing auto-tune handlers).
- Remove `barButtonItemAutoDistortion` from the primary bar (superseded); the manual `k1` slider in
  `CameraSettingsForm` stays as a fine-tune escape hatch. `k2` / center are calibration-only (no
  sliders) to keep the settings form simple.
- On success, **display the `AlignmentOverlay`** (§7) so the user can eyeball how well the corrected
  camera lines up with the map — sharp = good, ghosted = re-run. Shown in the existing camera
  preview window if open, else a simple modal image dialog.

### 7. Verification overlay — `FigurineDetector` (Vision)

After a fit, show *how well it maps* by blending the corrected camera frame over the reference:

```csharp
/// <summary>Undistorts + warps <paramref name="frame"/> to reference geometry using the
/// detector's current lens model + the four ArUco markers, then blends it 50/50 over
/// <paramref name="referenceView"/>. Aligned content looks sharp; misalignment ghosts.
/// Returns null if the markers aren't found. Caller owns/disposes the bitmap.</summary>
public Bitmap RenderAlignmentOverlay(Mat frame, Bitmap referenceView);
```

- Reuses the exact first half of `Detect`: undistort with `LensCenter*Frac` / `LensDistortionK1/K2`,
  `DetectMarkerCenters`, `GetPerspectiveTransform` on the four markers, `WarpPerspective` to the
  reference size — then `Cv2.AddWeighted(warped, 0.5, referenceMat, 0.5)` and convert to `Bitmap`.
- `DetectionService.CalibrateLens` calls it with the just-captured frame and a **board bitmap**
  rendered at `_playerViewSize` via `CalibrationPatternRenderer.DrawCalibrationBoard` (the same
  pattern the camera filmed), so the blend compares corrected camera board vs the ideal board.
- Post-fit still image (not a live feed) — one blend, cheap, enough to judge quality and re-run.

### Data flow (calibration)

```
[player view: chessboard + ArUco]  --camera-->  Mat frame
GetBoardCorners(screen coords) ----------------\
FindChessboardCornersSB(frame) --> detected -->  pair 1:1 (ArUco resolves orientation)
                                                     |
                            nested search cx,cy,k1,k2 (inner: UndistortPoints + FindHomography, RMS)
                                                     |
                            best (cx,cy,k1,k2) --> CameraSettings + FigurineDetector --> live frames straight
                                                     |
                            RenderAlignmentOverlay(frame, boardBitmap) --> 50/50 blend --> UI (judge fit)
```

## Testing

- **`LensCalibratorTests`** (new): synthesize a distorted board — take `GetBoardCorners`, apply a
  *known* forward distortion (`cx,cy,k1,k2`) to produce "camera" corners, feed them to a
  `Calibrate` overload that accepts corner lists directly (bypassing image detection), assert the
  recovered `cx,cy,k1,k2` match within tolerance and `RmsReprojPx` is small. Include a zero-
  distortion case (recovers center `0.5,0.5`, `k≈0`) and an off-center case.
- **`FigurineDetectionTests`**: set `LensDistortionK2` and off-center `LensCenterXFrac/Y` on the
  detector with a captured pair; assert `Detect` returns `Ok` (full undistort path runs).
- **Corner ordering**: unit test the ArUco-based flip/rotation disambiguation against a rotated
  detected-corner list.
- **Overlay**: feed the rendered board bitmap as *both* frame and reference to
  `RenderAlignmentOverlay` (markers present, warp ≈ identity); assert a non-null bitmap at the
  reference size. A frame with no markers returns null.
- **Back-compat**: an old `CameraSettings.json` (no `k2`/center) loads with defaults and detection
  behaves exactly as before (the `|k1|,|k2| <= 0.001` no-op path when unset).
- **Regression**: existing `AutoTunerTests` (`Tune`, sensitivity, plateau/area) stay green — the
  legacy distortion sweep is untouched.

## Out of scope

- Tangential distortion (`p1, p2`) and higher-order radial (`k3+`) — `k1, k2` about a solved center
  is sufficient for a screen at this scale.
- Auto-recalibration on camera move / map change — calibration is an explicit one-shot, as the
  auto-tunes are.
- Replacing the live 4-point ArUco homography with a dense per-pixel remap — unnecessary once the
  interior is straight; revisit only if residual interior error persists after calibration.
- Multi-frame / structured-light (gray-code) capture — one chessboard frame meets the need; keep
  the single-capture UX.
- Async/progress-bar calibration — synchronous one-shot with a wait cursor, as today.
- A *live* continuous blended alignment feed — the verification overlay (§7) is a single post-fit
  still; revisit only if a still proves insufficient to judge quality.
```

