# ScreenMap Test Harness Agent Instructions

This document provides instructions for an AI agent on how to independently run and verify the `ScreenMap.TestHarness` pipeline.

## Objective
The `ScreenMap.TestHarness` is designed to validate the physical-to-digital alignment and detection pipeline. It simulates a physical figurine sitting on a digital map by rendering a high-contrast mock target on the screen, capturing it via an overhead camera, and running the `FigurineDetector` pipeline to see if the physical mapping algorithms can accurately locate it.

## Prerequisites
1. **Physical Setup**: The user must have a physical camera and a display screen connected.
2. **Maps Directory**: The default location for sample maps is `G:\My Drive\AD&D\_Campaigns\Carrion Crown\Maps`. Use this path for `--maps` unless the user specifies otherwise.

## Execution
Run the test harness using the `.NET` CLI. You will need to determine the appropriate `--camera` and `--display` indices based on the user's environment.

```shell
dotnet run --project "c:\Work\ScreenTable\ScreenMap.TestHarness\ScreenMap.TestHarness.csproj" -- --camera <camera_index> --display <screen_index> --output "C:\Temp\ScreenMapTests" --maps "<path_to_maps_dir>"
```

### Optional Arguments
* `--all`: By default, the harness only runs against the first map found in the directory. Include this flag to run against all maps.
* `--loops <n>`: Runs per map (default 1), each with another random part of the map and another place for the mock figurine.
* `--physical`: Draws no mock figurine; put a real one on the screen instead.
* `--replay <dir>`: Runs on the frames saved by an earlier run (its `--output` directory, or one `run-*` directory in it) without camera and screen. Use it to compare detector changes on the same pictures.
* `--cell <px>`: Size of a grid cell on the screen in pixels (default 80, the size of the mock figurine). With `--physical`, use the size of a one-cell base on that screen.

### Detector Settings
The harness detects with the same settings as the app.
* It reads `CameraSettings.json` from the directory of its executable. Copy the app's file there to test with the user's sensitivity, minimum size and lens calibration.
* Without that file it uses the app's defaults, which include no lens correction. Calibrate the lens in the app first if the camera picture is visibly bent.
* The first line of the output starts with `Detector:` and shows the values in use.

## Verification
1. **Asynchronous Execution**: Launch the command in the background and wait for it to complete.
2. **Output Parsing**: 
   * Each run places the mock figurine at a random position.
   * Review the standard output or the `results.json` generated in the specified `--output` directory.
   * Verify that each run reports `OK_MATCH` and exactly `figurines=1`.
3. **Visual Audit**: 
   * Inside the output directory (e.g., `C:\Temp\ScreenMapTests\run-0001`), the harness saves `raw-frame.png` (what the camera saw), `reference-scene.png` (the scene without the figurine) and `annotated.png`.
   * `annotated.png` is the camera picture aligned to the scene, with a filled purple circle where the detector found a figurine. The output line of the run names the target position.
   * If there is a `POS_MISMATCH` or `MARKERS_MISSING`, prompt the user to inspect these images to help diagnose physical glare, masking boundaries, or camera clipping problems.
   * **Note:** If markers are not found (`MARKERS_MISSING`) or the camera fails to open, try another camera index (e.g. 0, 1, 2) before giving up and prompting the user.
