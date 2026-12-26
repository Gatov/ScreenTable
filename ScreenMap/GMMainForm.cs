using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using DevExpress.Utils;
using DevExpress.XtraBars;
using DevExpress.XtraEditors;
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
        private readonly PlayersForm _playerView; // only hidden when the user closes it
        private MapAutoSaver _autoSaver;
        private bool _autoSaveFailing;
        private static readonly Size CameraSnapshotSize = new Size(960, 540);

        /// <param name="mapFile">Map to open once the window is up, or null for none.</param>
        public GMMainForm(string mapFile = null)
        {
            InitializeComponent();
            if (!string.IsNullOrWhiteSpace(mapFile))
                Shown += (_, _) => gmMapView1.OpenMap(Path.GetFullPath(mapFile));
            InitializeToolbar();
            // Add scrollbars tho the form so user can scroll to see all controls
            PlayerController controller = new PlayerController();
            _controller = controller;
            _playerView = new PlayersForm(controller);
            _playerView.FullscreenChanged += UpdatePlayerWindowButtons;
            _playerView.VisibleChanged += (_, _) => UpdatePlayerWindowButtons();
            _playerView.Show();
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            UpdatePlayerWindowButtons();
            gmMapView1.Map.OnMessage += controller.ProcessMessage;
            controller.OnMessage += gmMapView1.Map.ProcessMessage;
            gmMapView1.ToolChange += GmMapViewOnToolChange;
            gmMapView1.Map.Loaded += UpdateMapButtons;
            gmMapView1.Map.UndoChanged += UpdateUndoButtons;
            UpdateMapButtons();
            UpdateUndoButtons();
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

            KeyPreview = true; // Alt must reach the map view wherever the focus is
            KeyDown += (_, _) => gmMapView1.UpdatePanMode();
            KeyUp += (_, _) => gmMapView1.UpdatePanMode();

            InitializeDetectionService();
            // Seed the spin without firing EditValueChanged (which would Save + re-Apply on every launch).
            barEditItemMinis.EditValueChanged -= barEditItemMinis_EditValueChanged;
            barEditItemMinis.EditValue = _cameraSettings.ExpectedFigurines;
            barEditItemMinis.EditValueChanged += barEditItemMinis_EditValueChanged;
        }

        // Alt alone would open the window menu, which then swallows the next key. Here it moves the map.
        protected override void WndProc(ref Message m)
        {
            const int wmSysCommand = 0x0112, scKeyMenu = 0xF100;
            if (m.Msg == wmSysCommand && ((int)m.WParam & 0xFFF0) == scKeyMenu && m.LParam == IntPtr.Zero) return;
            base.WndProc(ref m);
        }

        // Every toolbar item gets an icon, its caption and a tooltip, so they all look and read alike.
        private void InitializeToolbar()
        {
            ToolbarIcons.Apply(barButtonItemOpen, "open", "Open (Ctrl+O)",
                "Open a map image or its json file\nYou can also drop the file on the window");
            ToolbarIcons.Apply(barButtonItemSave, "save");
            ToolbarIcons.Apply(barButtonItemUndo, "undo", "Undo (Ctrl+Z)",
                "Take back the last reveal, hide, mark or grid change");
            ToolbarIcons.Apply(barButtonItemRedo, "redo", "Redo (Ctrl+Y)",
                "Apply the change again");
            // Their icons say enough, and the toolbar is wide already.
            barButtonItemUndo.PaintStyle = barButtonItemRedo.PaintStyle = BarItemPaintStyle.CaptionInMenu;
            ToolbarIcons.Apply(barCheckItemCalibrate, "calibrate-grid");
            ToolbarIcons.Apply(barCheckItemMarks, "marks");
            ToolbarIcons.Apply(barListItemBrushes, "brush");
            ToolbarIcons.Apply(barCheckItemGrid, "grid", "Grid (G)",
                "Show or hide the grid on the map");
            // No icon: it belongs to the Grid button on its left.
            barEditItemGridLevel.PaintStyle = BarItemPaintStyle.CaptionInMenu;
            var gridTip = new SuperToolTip();
            gridTip.Items.AddTitle("Grid strength (- and +)");
            gridTip.Items.Add("Makes the grid lines more opaque\nand, once they are solid, thicker");
            barEditItemGridLevel.SuperTip = gridTip;
            repositoryItemGridLevel.Minimum = GridStyle.MinLevel;
            repositoryItemGridLevel.Maximum = GridStyle.MaxLevel;
            barEditItemGridLevel.EditValue = GridStyle.DefaultLevel;
            ToolbarIcons.Apply(barButtonItemRevealAll, "reveal-all", "Reveal all",
                "Show the whole map to the players");
            ToolbarIcons.Apply(barButtonItemShare, "share", "Share",
                "Create a web link to the player view\nand copy it to the clipboard\nClick again to stop sharing");
            ToolbarIcons.Apply(barCheckItemPlayerWindow, "player-window", "Player window",
                "Show or hide the window with the player view");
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
            ClientSize = new Size(
                Math.Min(LogicalToDeviceUnits(1530), Screen.FromControl(this).WorkingArea.Width), ClientSize.Height);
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
            UpdateGridSlider();
        }

        private void UpdateGridSlider()
        {
            // Also off while the grid is hidden, when a change could not be seen.
            barEditItemGridLevel.Enabled = gmMapView1.Map.Info != null && barCheckItemGrid.Checked;
            if (gmMapView1.Map.Info == null) return;
            barEditItemGridLevel.EditValue = new GridStyle(gmMapView1.Map.Info.GridLevel).Level;
        }

        private void UpdateUndoButtons()
        {
            barButtonItemUndo.Enabled = gmMapView1.Map.CanUndo;
            barButtonItemRedo.Enabled = gmMapView1.Map.CanRedo;
        }

        // Plain keys cannot be toolbar shortcuts: those would also fire while the Minis box is edited.
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (barManager1.ActiveEditor == null && RunShortcut(keyData)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private bool RunShortcut(Keys keyData)
        {
            switch (keyData)
            {
                case Keys.G: return Click(barCheckItemGrid);
                case Keys.M: return Click(barCheckItemMarks);
                case Keys.OemMinus:
                case Keys.Subtract: return StepGridLevel(-1);
                case Keys.Oemplus: // with or without Shift
                case Keys.Oemplus | Keys.Shift:
                case Keys.Add: return StepGridLevel(1);
                case Keys.OemOpenBrackets: return StepBrush(-1);
                case Keys.OemCloseBrackets: return StepBrush(1);
                default: return false;
            }

            static bool Click(BarItem item)
            {
                if (item.Enabled) item.PerformClick();
                return true;
            }
        }

        private Rectangle? FindPlayerScreen() =>
            PlayerScreen.Find(Screen.AllScreens.Select(x => x.Bounds).ToArray(), Screen.FromRectangle(Bounds).Bounds);

        private void UpdatePlayerWindowButtons()
        {
            if (IsDisposed || _playerView.IsDisposed) return;
            barCheckItemPlayerWindow.Checked = _playerView.Visible;
            barCheckItemSecondScreen.Enabled = FindPlayerScreen() != null;
            barCheckItemSecondScreen.Checked = _playerView.IsFullscreen;
        }

        private void barCheckItemPlayerWindow_CheckedChanged(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            // Also raised when UpdatePlayerWindowButtons syncs the button; then there is nothing to do.
            if (barCheckItemPlayerWindow.Checked == _playerView.Visible) return;
            if (_playerView.Visible) _playerView.Close();
            else _playerView.Show();
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action(() => OnDisplaySettingsChanged(sender, e))); return; }
            // With its screen gone, the borderless player view would land on top of the GM window.
            if (_playerView.IsFullscreen && Screen.AllScreens.Length == 1)
                _playerView.ExitFullscreen();
            UpdatePlayerWindowButtons();
        }

        private void barCheckItemSecondScreen_CheckedChanged(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            // Also raised when UpdatePlayerWindowButtons syncs the button; then there is nothing to do.
            if (barCheckItemSecondScreen.Checked == _playerView.IsFullscreen) return;

            if (_playerView.IsFullscreen)
                _playerView.ExitFullscreen();
            else if (FindPlayerScreen() is { } screen)
            {
                _playerView.Show(); // it may have been closed
                _playerView.ShowFullscreen(screen);
                _playerView.Activate(); // Windows hides that screen's taskbar only for an activated window
                Activate();
            }
            UpdatePlayerWindowButtons();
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
                screen => _controller.ShowCalibrationScreen(screen),
                getScreenSize: () => SafeInvoke(() => _controller.GetScreenSize()));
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
            barStaticItemCameraStatus.Caption = $"Camera: {_detectionStore.StatusText}";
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
                "Clear the table and set the lights as you play. Click OK and keep the camera still: a " +
                "checkerboard will appear to straighten the map, then a black screen to find reflections.\n\n" +
                "Calibrate again when a lamp, the daylight or the camera changes.",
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
                    Text = "Calibrate lens",
                    ClientSize = result.AlignmentOverlay.Size,
                    StartPosition = FormStartPosition.CenterParent
                };
                using var pic = new PictureBox
                {
                    Dock = DockStyle.Fill,
                    SizeMode = PictureBoxSizeMode.Zoom,
                    Image = result.AlignmentOverlay
                };
                using var message = new Label
                {
                    Dock = DockStyle.Bottom,
                    AutoSize = true,
                    MaximumSize = new Size(dlg.ClientSize.Width, 0), // wraps instead of being cut off
                    Padding = new Padding(8),
                    Text = result.Message + ".\nSharp picture = good. Ghosted = calibrate again."
                };
                dlg.Controls.Add(pic);
                dlg.Controls.Add(message);
                dlg.ClientSize += new Size(0, message.PreferredSize.Height);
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
            _currentMode = obj switch
            {
                ToolCalibrate => Mode.Calibrate,
                MarkingTool => Mode.Mark,
                _ => Mode.Normal
            };
            barCheckItemCalibrate.Checked = _currentMode == Mode.Calibrate;
            barCheckItemMarks.Checked = _currentMode == Mode.Mark;
            barStaticItemHint.Caption = obj.Hint;
        }

        private void BarCheckItemCalibrateCheckedChanged(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            // Also raised when GmMapViewOnToolChange syncs the button; then there is nothing to do.
            if (barCheckItemCalibrate.Checked == (_currentMode == Mode.Calibrate)) return;
            gmMapView1.CalibrationMode(barCheckItemCalibrate.Checked);
        }

        private void barButtonItemOpen_ItemClick(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            using var dlg = new System.Windows.Forms.OpenFileDialog
            {
                Title = "Open map",
                Filter = "Maps|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.json|All files|*.*"
            };
            if (dlg.ShowDialog(this) == DialogResult.OK)
                gmMapView1.OpenMap(dlg.FileName);
        }

        private void barButtonItemUndo_ItemClick(object sender, DevExpress.XtraBars.ItemClickEventArgs e) =>
            gmMapView1.Map.Undo();

        private void barButtonItemRedo_ItemClick(object sender, DevExpress.XtraBars.ItemClickEventArgs e) =>
            gmMapView1.Map.Redo();

        private void barButtonItemSave_ItemClick(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            gmMapView1.SaveFile();
        }

        private void barListItemBrushes_ListItemClick(object sender, DevExpress.XtraBars.ListItemClickEventArgs e)
        {
            SetBrush(e.Index);
        }

        private void SetBrush(int index)
        {
            var str = barListItemBrushes.Strings[index];
            gmMapView1.SetBrushSize(float.Parse(str, CultureInfo.InvariantCulture));
            barListItemBrushes.Caption = str;
        }

        private bool StepBrush(int step)
        {
            int index = barListItemBrushes.Strings.IndexOf(barListItemBrushes.Caption) + step;
            if (barListItemBrushes.Enabled && index >= 0 && index < barListItemBrushes.Strings.Count)
                SetBrush(index);
            return true;
        }

        private void barButtonItemRevealAll_ItemClick(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            // Players see the result at once, so guard against a misclick even though it can be undone.
            var answer = MessageBox.Show(this,
                "Show the whole map to the players?\n\nThey will see it at once. " +
                "Undo brings back the areas you painted.",
                "Reveal all", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (answer != DialogResult.OK) return;

            gmMapView1.RevealAll();
        }

        private void barCheckItemGrid_CheckedChanged(object sender, DevExpress.XtraBars.ItemClickEventArgs e)
        {
            gmMapView1.SetGridVisible(barCheckItemGrid.Checked);
            UpdateGridSlider();
        }

        // Raised by the slider itself, so the grid changes during the drag and not only after it.
        private void repositoryItemGridLevel_EditValueChanged(object sender, EventArgs e)
        {
            if (sender is ZoomTrackBarControl { EditValue: int level })
                gmMapView1.SetGridLevel(level);
        }

        // The slider would keep the focus after a drag and swallow the next shortcut key.
        private void repositoryItemGridLevel_MouseUp(object sender, MouseEventArgs e) =>
            BeginInvoke(() => barManager1.ActiveEditItemLink?.CloseEditor());

        private bool StepGridLevel(int step)
        {
            if (barEditItemGridLevel.Enabled)
            {
                gmMapView1.SetGridLevel(gmMapView1.Map.Info.GridLevel + step);
                UpdateGridSlider();
            }
            return true;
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
                var answer = MessageBox.Show(this,
                    $"The player view is shared at:\n\n{_tunnel.Url}\n\n(copied to clipboard)\n\nStop sharing?",
                    "Share", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (answer == DialogResult.Yes)
                {
                    _tunnel.Dispose();
                    _tunnel = null;
                    barButtonItemShare.Caption = "Share";
                }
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
            // Also raised when GmMapViewOnToolChange syncs the button; then there is nothing to do.
            if (barCheckItemMarks.Checked == (_currentMode == Mode.Mark)) return;
            gmMapView1.MarkingMode(barCheckItemMarks.Checked);
        }
    }
}