using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using NUnit.Framework;
using ScreenMap.Forms;
using ScreenMap.Vision;

namespace ScreenMap.Tests;

[TestFixture, Apartment(ApartmentState.STA)]
public class CameraSettingsFormTests
{
    private static CameraSettings Calibrated() => new()
    {
        LensDistortionK1 = -0.0123,
        MinObjectCells = 0.63,
        IntervalSeconds = 0.75,
        DiffThreshold = 155
    };

    // No probing: tests must not switch on real cameras.
    private static CameraSettingsForm Open(CameraSettings settings) => new(settings, () => Array.Empty<int>());

    private static IEnumerable<Control> Descendants(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));

    // The min-size slider is the only one that ends at 6 cells. It counts in tenths of a cell.
    private static TrackBar MinSizeSlider(Control form) =>
        Descendants(form).OfType<TrackBar>().Single(t => t.Maximum == 60);

    [Test]
    public void UntouchedSliders_KeepExactTunedValues()
    {
        var settings = Calibrated();
        using var form = Open(settings);

        form.ApplyToSettings();

        Assert.That(settings.LensDistortionK1, Is.EqualTo(-0.0123));
        Assert.That(settings.MinObjectCells, Is.EqualTo(0.63));
        Assert.That(settings.IntervalSeconds, Is.EqualTo(0.75));
        Assert.That(settings.DiffThreshold, Is.EqualTo(155));
    }

    [TestCase(8, 0.8)]
    [TestCase(30, 3)]
    public void MovedSlider_ChangesOnlyItsOwnSetting(int position, double cells)
    {
        var settings = Calibrated();
        using var form = Open(settings);

        MinSizeSlider(form).Value = position;
        form.ApplyToSettings();

        Assert.That(settings.MinObjectCells, Is.EqualTo(cells));
        Assert.That(settings.LensDistortionK1, Is.EqualTo(-0.0123));
    }

    [Test]
    public void LockExposureCheckBox_ShowsAndChangesTheSetting()
    {
        var settings = new CameraSettings { LockExposure = true };
        using var form = Open(settings);
        var box = Descendants(form).OfType<CheckBox>().Single(c => c.Text.Contains("exposure"));
        Assert.That(box.Checked, Is.True);

        box.Checked = false;
        form.ApplyToSettings();

        Assert.That(settings.LockExposure, Is.False);
    }

    [Test]
    public void Label_ShowsTheTunedValueNotTheRoundedOne()
    {
        using var form = Open(Calibrated());

        var labels = Descendants(form).OfType<Label>().Select(l => l.Text).ToArray();

        Assert.That(labels, Has.Some.StartsWith($"Min object size: {0.63:0.##} cells"));
        Assert.That(labels, Has.Some.StartsWith($"Lens distortion: {-0.0123:0.000}"));
    }
}
