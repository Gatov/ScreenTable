using System;
using System.Drawing;
using System.Windows.Forms;
using ScreenMap.Vision;

namespace ScreenMap.Forms;

public class CameraSettingsForm : Form
{
    private readonly CameraSettings _settings;
    private readonly Func<int[]> _enumerateDevices;
    private readonly ComboBox _deviceCombo;
    private readonly Func<double> _interval;
    private readonly Func<double> _threshold;
    private readonly Func<double> _minCells;
    private readonly Func<double> _k1;
    private readonly CheckBox _enabledCheck;
    private readonly CheckBox _lockExposureCheck;
    private readonly CheckBox _showGmCheck;
    private readonly CheckBox _showFiguresCheck;

    /// <param name="enumerateDevices">Finds camera indices; defaults to probing the real devices.</param>
    public CameraSettingsForm(CameraSettings settings, Func<int[]> enumerateDevices = null)
    {
        _enumerateDevices = enumerateDevices ?? (() => OpenCvCameraSource.EnumerateDevices());
        _settings = settings;
        Text = "Camera Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        Font = new Font("Segoe UI", 9F);
        // Let WinForms size everything from content so the layout survives any DPI
        // scaling instead of clipping under hard-coded pixel coordinates.
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(14),
        };
        Controls.Add(root);

        // --- Camera device --------------------------------------------------
        var deviceGroup = NewGroup("Camera");
        var deviceLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            RowCount = 1,
            Padding = new Padding(8, 4, 8, 8),
        };
        deviceLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        deviceLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        deviceLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        deviceLayout.Controls.Add(new Label
        {
            Text = "Device:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 8, 0),
        }, 0, 0);
        _deviceCombo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownWidth = 360,
            DropDownStyle = ComboBoxStyle.DropDownList,
        };
        deviceLayout.Controls.Add(_deviceCombo, 1, 0);
        var rescanBtn = new Button
        {
            Text = "Rescan",
            AutoSize = true,
            Margin = new Padding(8, 0, 0, 0),
        };
        rescanBtn.Click += (_, _) => PopulateDevices();
        deviceLayout.Controls.Add(rescanBtn, 2, 0);
        deviceGroup.Controls.Add(deviceLayout);
        root.Controls.Add(deviceGroup);

        // --- Detection tuning ----------------------------------------------
        var detectGroup = NewGroup("Detection");
        var detectLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(8, 4, 8, 8),
        };

        _interval = AddSlider(detectLayout, settings.IntervalSeconds, 10, 10, 50, 5,
            v => $"Detection interval: {v:0.0#} s");
        // Sensitivity = how different a patch must be from the map to count as an object.
        _threshold = AddSlider(detectLayout, settings.DiffThreshold, 1, 20, 150, 10,
            v => $"Sensitivity threshold: {v}  (lower = more sensitive)");
        // Smallest object that counts, in grid cells (one cell = one 2.5 cm token).
        _minCells = AddSlider(detectLayout, settings.MinObjectCells, 10, 3, 60, 5,
            v => $"Min object size: {v:0.##} cell{(v == 1 ? "" : "s")} (one cell = 2.5 cm)");
        // Lens fisheye/barrel correction (OpenCV k1), over the range lens calibration can produce.
        _k1 = AddSlider(detectLayout, settings.LensDistortionK1, 200,
            (int)(LensCalibrator.MinK1 * 200), (int)(LensCalibrator.MaxK1 * 200), 20,
            v => $"Lens distortion: {v:0.000}  (0 = none)");
        _lockExposureCheck = AddCheck(detectLayout, "Lock camera exposure (set 3 s after the camera starts)",
            settings.LockExposure);

        detectGroup.Controls.Add(detectLayout);
        root.Controls.Add(detectGroup);

        // --- Display options ------------------------------------------------
        var displayGroup = NewGroup("Display");
        var displayLayout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(8, 4, 8, 8),
        };
        _enabledCheck = AddCheck(displayLayout, "Detection enabled", settings.Enabled);
        _showGmCheck = AddCheck(displayLayout, "Show detections on GM view", settings.ShowOnGmView);
        _showFiguresCheck = AddCheck(displayLayout, "Show figurine images (off = green circles)", settings.ShowFigurines);
        displayGroup.Controls.Add(displayLayout);
        root.Controls.Add(displayGroup);

        // --- Buttons --------------------------------------------------------
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = new Padding(0, 6, 0, 0),
        };
        var cancelBtn = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            AutoSize = true,
            MinimumSize = new Size(80, 0),
            Margin = new Padding(6, 0, 0, 0),
        };
        var okBtn = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            AutoSize = true,
            MinimumSize = new Size(80, 0),
            Margin = new Padding(6, 0, 0, 0),
        };
        buttons.Controls.Add(cancelBtn);
        buttons.Controls.Add(okBtn);
        AcceptButton = okBtn;
        CancelButton = cancelBtn;
        root.Controls.Add(buttons);

        okBtn.Click += (_, _) =>
        {
            ApplyToSettings();
            _settings.Save();
        };

        PopulateDevices();
    }

    /// <summary>Copies the dialog's values into the settings object. Does not save it.</summary>
    public void ApplyToSettings()
    {
        _settings.DeviceIndex = _deviceCombo.SelectedItem is DeviceItem item ? item.Index : 0;
        _settings.IntervalSeconds = _interval();
        _settings.DiffThreshold = (int)_threshold();
        _settings.MinObjectCells = _minCells();
        _settings.LensDistortionK1 = _k1();
        _settings.LockExposure = _lockExposureCheck.Checked;
        _settings.Enabled = _enabledCheck.Checked;
        _settings.ShowOnGmView = _showGmCheck.Checked;
        _settings.ShowFigurines = _showFiguresCheck.Checked;
    }

    private static GroupBox NewGroup(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Top,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Margin = new Padding(0, 0, 0, 10),
        Padding = new Padding(6, 4, 6, 6),
    };

    /// <summary>Adds a slider under its caption and returns how to read its value. A TrackBar is
    /// integer-only, so it counts in steps of 1/<paramref name="scale"/>.</summary>
    private static Func<double> AddSlider(Control parent, double stored, double scale, int min, int max,
        int tickFrequency, Func<double, string> caption)
    {
        int start = Math.Clamp((int)Math.Round(stored * scale), min, max);
        var label = new Label { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        var slider = new TrackBar
        {
            Dock = DockStyle.Fill,
            MinimumSize = new Size(440, 0), // drives the dialog's overall width
            Minimum = min,
            Maximum = max,
            TickFrequency = tickFrequency,
            Value = start
        };
        slider.ValueChanged += (_, _) => label.Text = caption(Value());
        label.Text = caption(Value());
        parent.Controls.Add(label);
        parent.Controls.Add(slider);
        return Value;

        // Tuning and calibration store finer values than the slider's steps. A slider the user has not
        // moved therefore stands for the exact stored value, not its rounded position.
        double Value() => slider.Value == start ? stored : slider.Value / scale;
    }

    private static CheckBox AddCheck(Control parent, string text, bool isChecked)
    {
        var box = new CheckBox { Text = text, AutoSize = true, Margin = new Padding(0, 4, 0, 4), Checked = isChecked };
        parent.Controls.Add(box);
        return box;
    }

    private void PopulateDevices()
    {
        _deviceCombo.Items.Clear();
        // Always include the configured device: a device currently in use (e.g. by an
        // open preview) fails the exclusive DSHOW probe and would otherwise vanish.
        var indices = new System.Collections.Generic.SortedSet<int>(_enumerateDevices())
        {
            _settings.DeviceIndex
        };
        // Friendly names are positional: DirectShow index i == OpenCV DSHOW index i.
        var names = DirectShowDevices.GetNames();
        int selected = 0;
        foreach (var i in indices)
        {
            var name = i >= 0 && i < names.Count ? names[i] : "";
            var added = _deviceCombo.Items.Add(new DeviceItem(i, name));
            if (i == _settings.DeviceIndex) selected = added;
        }
        if (_deviceCombo.Items.Count > 0) _deviceCombo.SelectedIndex = selected;
    }

    private readonly record struct DeviceItem(int Index, string Name)
    {
        public override string ToString() =>
            string.IsNullOrEmpty(Name) ? $"Camera {Index}" : $"Camera {Index}: {Name}";
    }
}
