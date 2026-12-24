using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using ScreenMap.Controls;
using ScreenMap.Forms;
using ScreenMap.Logic;
using ScreenMap.Vision;
using ScreenMap.Logic.Tools;
using ScreenTable.Tools;

namespace ScreenMap
{
    public partial class GMMainForm : DevExpress.XtraEditors.XtraForm
    {
        enum Mode { Normal, Calibrate, Mark };
        Mode _currentMode;
        private ScreenMapWebServer _webServer;
        private CloudflareTunnel _tunnel;
        private CameraSettings _cameraSettings;
        private DetectionStore _detectionStore;
        private DetectionService _detectionService;
        private CameraPreviewForm _previewForm;
        private PlayerController _controller;
        private PlayersForm _playerView; // null once the players window is closed
        private MapAutoSaver _autoSaver;
        private bool _autoSaveFailing;
        private static readonly Size CameraSnapshotSize = new Size(960, 540);

        public GMMainForm()
        {
            InitializeComponent();
            InitializeToolbar();
            // Add scrollbars tho the form so user can scroll to see all controls
            PlayerController controller = new PlayerController();
            _controller = controller;
            _playerView = new PlayersForm(controller);
            _playerView.FullscreenChanged += UpdateSecondScreenButton;
            _playerView.FormClosed += (_, _) =>
            {
                _playerView = null;
                UpdateSecondScreenButton();
            };
            _playerView.Show();
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            UpdateSecondScreenButton();
            gmMapView1.Map.OnMessage += controller.ProcessMessage;
            controller.OnMessage += gmMapView1.Map.ProcessMessage;
            gmMapView1.ToolChange += GmMapViewOnToolChange;
            gmMapView1.Map.Loaded += UpdateMapButtons;
            UpdateMapButtons();
            //controller.OnMessage += gmMapView1.
            xtraScrollableControl1.AlwaysScrollActiveControlIntoView = false;

            _cameraSettings = CameraSettings.Load();
            _detectionStore = new DetectionStore();
            // Player screen never shows detections (it is filmed). The web snapshot does.
            controller.SetDetectionOverlay(_detectionStore, () => _cameraSettings.ShowFigurines);
            gmMapView1.SetDetectionOverlay(_detectionStore,
                () => _cameraSettings.ShowOnGmView, () => _cameraSettings.ShowFigurines);

            _webServer = new ScreenMapWebServer(size =>
            {
                var cached = controller.TryGetCachedSnapshotPng(size);
                if (cached != null) return cached;
                return InvokeRequired
                    ? (byte[])Invoke(() => controller.RenderSnapshotPng(size))
                    : controller.RenderSnapshotPng(size);
            });
            if (!_webServer.TryStart(out var webError))
                MessageBox.Show(webError, "ScreenMap Web Server", MessageBoxButtons.OK, MessageBoxIcon.Warning);

            _autoSaver = new MapAutoSaver(gmMapView1.Map);
            _autoSaver.SaveAttempted += OnAutoSaveAttempted;
            FormClosing += (_, e) =>
            {
                if (!gmMapView1.SaveBeforeLeaving()) e.Cancel = true;
            };

            FormClosed += (_, _) =>
            {
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                _autoSaver.Dispose();
                _previewForm?.Dispose();
                _detectionService?.Dispose();
                _webServer.Dispose();
                _tunnel?.Dispose();
            };

            InitializeDetectionService();
            // Seed the spin without firing EditValueChanged (which would Save + re-Apply on every launch).
            barEditItemMinis.EditValueChanged -= barEditItemMinis_EditValueChanged;
            barEditItemMinis.EditValue = _cameraSettings.ExpectedFigurines;
            barEditItemMinis.EditValueChanged += barEditItemMinis_EditValueChanged;
        }

        // Every toolbar item gets an icon, its caption and a tooltip, so they all look and read alike.
        private void InitializeToolbar()
        {
            ToolbarIcons.Apply(barButtonItemSave, "save");
            ToolbarIcons.Apply(barCheckItemCalibrate, "calibrate-grid");
            ToolbarIcons.Apply(barCheckItemMarks, "marks");
            ToolbarIcons.Apply(barListItemBrushes, "brush");
            ToolbarIcons.Apply(barCheckItemGrid, "grid", "Grid",
                "Show or hide the grid on the map");
            ToolbarIcons.Apply(barButtonItemRevealAll, "reveal-all", "Reveal all",
                "Show the whole map to the players");
            ToolbarIcons.Apply(barButtonItemShare, "share", "Share",
                "Create a web link to the player view\nand copy it to the clipboard");
            ToolbarIcons.Apply(barCheckItemSecondScreen, "second-screen", "Second screen",
                "Show the player view full screen on the other screen\nClick again to return it to a window\nNeeds exactly two screens");
            ToolbarIcons.Apply(barButtonItemCamera, "camera", "Camera settings",
                "Choose the camera and tune figurine detection");
            ToolbarIcons.Apply(barButtonItemPreview, "preview", "Camera preview",
                "Show the live camera picture to aim the camera");
            ToolbarIcons.Apply(barButtonItemAutoSensitivity, "auto-sensitivity", "Auto-sensitivity",
                "Tune detection using one token placed on the map");
            ToolbarIcons.Apply(barButtonItemCalibrateLens, "calibrate-lens", "Calibrate lens",
                "Correct lens distortion using a checkerboard\nshown on the player screen");
            ToolbarIcons.Apply(barEditItemMinis, "minis", "Minis",
                "Number of figurines on the table\n0 - detect the number automatically");

            // Wide enough to show the whole toolbar. Set here because the designer size is limited
            // to the screen before it is scaled down.
            ClientSize = new Size(LogicalToDeviceUnits(1200), ClientSize.Height);
        }

        // These act on the open map; sharing and camera setup work without one.
        private void UpdateMapButtons()
        {
            bool hasMap = gmMapView1.Map.Info != null;
            barButtonItemSave.Enabled = hasMap;
            barCheckItemCalibrate.Enabled = hasMap;
            barCheckItemMarks.Enabled = hasMap;
            barCheckItemGrid.Enabled = hasMap;
            barListItemBrushes.Enabled = hasMap;
            barButtonItemRevealAll.Enabled = hasMap;
            barButtonItemAutoSensitivity.Enabled = hasMap;
        }

        private Rectangle? FindPlayerScreen() =>
            PlayerScreen.Find(Screen.AllScreens.Select(x => x.Bounds).ToArray(), Screen.FromRectangle(Bounds).Bounds);

        private void UpdateSecondScreenButton()
        {
            if (IsDisposed) return;
            barCheckItemSecondScreen.Enabled = _playerView != null && FindPlayerScreen() != null;
            barCheckItemSecondScreen.Checked = _playerView?.IsFullscreen == true;
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action(() => OnDisplaySettingsChanged(sender, e))); return; }
            // With its screen gone, the borderless player view would land on top of the GM window.
            if (_playerView is { IsFullscreen: true } && Screen.AllScreens.Length == 1)
                _playerView.ExitFullscreen();
            UpdateSecondScreenButton();
        }

        private void barCheckItemSecondScreen_CheckedChanged(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            // Also raised when UpdateSecondScreenButton syncs the button; then there is nothing to do.
            if (_playerView == null || barCheckItemSecondScreen.Checked == _playerView.IsFullscreen) return;

            if (_playerView.IsFullscreen)
                _playerView.ExitFullscreen();
            else if (FindPlayerScreen() is { } screen)
            {
                _playerView.ShowFullscreen(screen);
                _playerView.Activate(); // Windows hides that screen's taskbar only for an activated window
                Activate();
            }
            UpdateSecondScreenButton();
        }

        private void OnAutoSaveAttempted(Exception error)
        {
            if (error != null)
                barStaticItemHint.Caption = $"NOT SAVED, will retry: {error.Message}";
            else if (_autoSaveFailing)
                barStaticItemHint.Caption = "Map saved";
            _autoSaveFailing = error != null;
        }

        private void InitializeDetectionService()
        {
            _detectionService?.Dispose();
            _detectionService = new DetectionService(
                _detectionStore,
                // Detector diffs against a CLEAN map — never include the detection overlay,
                // or its circles become diffs and feed back as more false detections.
                size => SafeInvoke(() => _controller.RenderSnapshotBitmap(size, includeDetections: false)),
                size => SafeInvoke(() => _controller.GetSnapshotViewRect(size)),
                CameraSnapshotSize,
                size => SafeInvoke(() => _controller.GetPixelsPerCell(size)),
                // Called from the Calibrate-lens click handler on the UI thread,
                // so no Invoke/SafeInvoke marshaling is needed here (unlike the callbacks above,
                // which the background detection timer also calls).
                show => _controller.SetShowCalibrationBoard(show));
            _detectionService.DetectionsUpdated += OnDetectionsUpdated;
            _detectionService.Apply(_cameraSettings);
            UpdateCameraStatus();
        }

        private T SafeInvoke<T>(Func<T> fn)
        {
            if (IsDisposed || !IsHandleCreated) return default;
            try { return (T)Invoke(fn); }
            catch (ObjectDisposedException) { return default; }
            catch (InvalidOperationException) { return default; }
        }

        private void OnDetectionsUpdated()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action(OnDetectionsUpdated)); return; }
            _controller.InvalidateSnapshot();
            gmMapView1.InvalidateOverlay();
            UpdateCameraStatus();
        }

        private void UpdateCameraStatus()
        {
            var s = _detectionStore.Status;
            var text = _detectionStore.StatusText;
            // TEMP DIAGNOSTIC: show per-axis pixels-per-cell for the detection snapshot.
            var (ppx, ppy) = _controller.GetPixelsPerCellXY(CameraSnapshotSize);
            barStaticItemCameraStatus.Caption = $"Camera: {text} | ppcXY={ppx:0}/{ppy:0}";
        }

        // One-shot status override for actions (like lens calibration) whose outcome message is
        // more useful to the user than the periodic detection-cycle status it would otherwise show.
        private void UpdateCameraStatus(string message)
        {
            barStaticItemCameraStatus.Caption = $"Camera: {message}";
        }

        private void barEditItemMinis_EditValueChanged(object sender, EventArgs e)
        {
            _cameraSettings.ExpectedFigurines = Convert.ToInt32(barEditItemMinis.EditValue ?? 0);
            _cameraSettings.Save();
            _detectionService.Apply(_cameraSettings);
        }

        private void barButtonItemCamera_ItemClick(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            // Release our camera handle first: the dialog probes device indices by
            // opening each one, and DSHOW is exclusive — a held device would fail to
            // probe and vanish from the list (locking the camera onto ourselves).
            _detectionService.Apply(new CameraSettings { Enabled = false });
            try
            {
                using var dlg = new CameraSettingsForm(_cameraSettings);
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    _cameraSettings = dlg.Result;
            }
            finally
            {
                _detectionService.Apply(_cameraSettings);
                UpdateCameraStatus();
                gmMapView1.InvalidateOverlay();
                _controller.InvalidateSnapshot();
            }
        }

        private void barButtonItemAutoSensitivity_ItemClick(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            var prompt = MessageBox.Show(this,
                "Place ONE token (the smallest you use) on the map and clear everything else, " +
                "then click OK.\n\nAuto-sensitivity will find the sensitivity and minimum size that " +
                "isolate just that token.",
                "Auto-sensitivity", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
            if (prompt != DialogResult.OK) return;

            RunAutoTune(() => _detectionService.AutoTuneSensitivity(), "Auto-sensitivity");
        }

        private async void barButtonItemCalibrateLens_ItemClick(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            var prompt = MessageBox.Show(this,
                "Clear the table. A checkerboard will appear on the screen — keep the camera still " +
                "and glare low, then click OK. Calibration will straighten the whole map.",
                "Calibrate lens", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
            if (prompt != DialogResult.OK) return;

            Cursor = Cursors.WaitCursor;
            Enabled = false; // the window stays responsive, but nothing may change underneath
            LensCalibrationResult result;
            try { result = await _detectionService.CalibrateLensAsync(); }
            finally
            {
                Enabled = true;
                Cursor = Cursors.Default;
            }

            UpdateCameraStatus(result.Message);

            // Show the verification blend so the user can judge how well the corrected camera maps.
            if (result.AlignmentOverlay != null)
            {
                using var dlg = new Form
                {
                    Text = result.Message + " — sharp = good, ghosted = re-run",
                    ClientSize = result.AlignmentOverlay.Size,
                    StartPosition = FormStartPosition.CenterParent
                };
                using var pic = new PictureBox
                {
                    Dock = DockStyle.Fill,
                    SizeMode = PictureBoxSizeMode.Zoom,
                    Image = result.AlignmentOverlay
                };
                dlg.Controls.Add(pic);
                dlg.ShowDialog(this);
                result.AlignmentOverlay.Dispose();
            }
            else
            {
                // No overlay to fall back on (calibration failed, or no camera frame was
                // available) — the modal MessageBox is the user's ONLY guaranteed-visible
                // feedback, since the periodic status-bar update would otherwise overwrite
                // result.Message within one detection-timer tick.
                MessageBox.Show(this, result.Message, "Calibrate lens",
                    MessageBoxButtons.OK, result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
        }

        // Wait-cursor + failure-reporting wrapper for the auto-tune button.
        private void RunAutoTune(Func<AutoTuneResult> tune, string title)
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                var result = tune();
                if (!result.Success)
                    MessageBox.Show(this, result.Message, title,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                Cursor = Cursors.Default;
                UpdateCameraStatus();
            }
        }

        private void barButtonItemPreview_ItemClick(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            if (_previewForm != null && !_previewForm.IsDisposed)
            {
                _previewForm.Activate();
                return;
            }
            _previewForm = new CameraPreviewForm(_detectionService);
            _previewForm.FormClosed += (_, _) => _previewForm = null;
            _previewForm.Show(this);
        }

        private void GmMapViewOnToolChange(ITool obj)
        {
            barCheckItemCalibrate.Checked = obj is ToolCalibrate;
            barCheckItemMarks.Checked = obj is MarkingTool;
            switch (obj)
            {
                case ToolCalibrate: _currentMode = Mode.Calibrate; break;
                case MarkingTool: _currentMode = Mode.Mark; break;
                default: _currentMode = Mode.Normal; break;
            }
            barStaticItemHint.Caption = obj.Hint;
        }

        private void BarCheckItemCalibrateCheckedChanged(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            if (_currentMode == Mode.Normal)
                _currentMode = Mode.Calibrate;
            else if (_currentMode == Mode.Calibrate)
                _currentMode = Mode.Normal;
            else
            {
                barCheckItemCalibrate.Checked = false;
                return;
            }
            gmMapView1.CalibrationMode(_currentMode == Mode.Calibrate);
            barCheckItemCalibrate.Checked = _currentMode == Mode.Calibrate;
        }

        private void barButtonItemSave_ItemClick(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            gmMapView1.SaveFile();
        }

        private void barListItemBrushes_ListItemClick(object sender, DevExpress.XtraBars.ListItemClickEventArgs e)
        {
            var str = barListItemBrushes.Strings[e.Index];
            gmMapView1.SetBrushSize(float.Parse(str));
            barListItemBrushes.Caption = str;
        }

        private void barButtonItemRevealAll_ItemClick(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            // Players see the result at once and earlier strokes are dropped, so guard against a misclick.
            var answer = MessageBox.Show(this,
                "Show the whole map to the players?\n\nThis replaces the areas you painted and cannot be undone. " +
                "You can still hide areas afterwards with Shift + left button.",
                "Reveal all", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (answer != DialogResult.OK) return;

            gmMapView1.RevealAll();
        }

        private void barCheckItemGrid_CheckedChanged(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            gmMapView1.SetGridVisible(barCheckItemGrid.Checked);
        }

        private async void barButtonItemShare_ItemClick(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            if (!_webServer.IsRunning)
            {
                MessageBox.Show(
                    $"The web view is not running, so there is nothing to share. Free port {ScreenMapWebServer.Port} and restart ScreenMap.",
                    "Share", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (_tunnel != null && _tunnel.IsRunning)
            {
                Clipboard.SetText(_tunnel.Url);
                MessageBox.Show(
                    $"Cloudflare tunnel is already running.\n\n{_tunnel.Url}\n\n(copied to clipboard)",
                    "Share", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            barButtonItemShare.Enabled = false;
            var tunnel = new CloudflareTunnel();
            try
            {
                var url = await tunnel.StartAsync(ScreenMapWebServer.Port, TimeSpan.FromSeconds(20));
                _tunnel = tunnel;
                Clipboard.SetText(url);
                barButtonItemShare.Caption = "Shared";
                MessageBox.Show(
                    $"Tunnel is live:\n\n{url}\n\n(copied to clipboard)",
                    "Share", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                tunnel.Dispose();
                MessageBox.Show(
                    $"Could not start cloudflared tunnel.\n\n{ex.Message}",
                    "Share", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                barButtonItemShare.Enabled = true;
            }
        }

        private void barCheckItemMarks_CheckedChanged(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            if (_currentMode == Mode.Normal)
                _currentMode = Mode.Mark;
            else if (_currentMode == Mode.Mark)
                _currentMode = Mode.Normal;
            else
            {
                barCheckItemMarks.Checked = false;
                return;
            }

            gmMapView1.MarkingMode(_currentMode == Mode.Mark);
            barCheckItemMarks.Checked = _currentMode == Mode.Mark;

        }
    }
}