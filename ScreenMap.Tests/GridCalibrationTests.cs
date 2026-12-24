using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using NUnit.Framework;
using ScreenMap.Controls;
using ScreenMap.Logic;
using ScreenTable.Tools;

namespace ScreenMap.Tests;

[TestFixture, Apartment(ApartmentState.STA)]
public class GridCalibrationTests
{
    private string _dir;
    private string _mapFile;
    private GmMap _map;
    private ToolCalibrate _tool;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "GridCalibrationTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _mapFile = Path.Combine(_dir, "map.png");
        using (var bmp = new Bitmap(400, 400, PixelFormat.Format32bppArgb))
            bmp.Save(_mapFile, ImageFormat.Png);
        _map = new GmMap();
        _map.LoadMap(_mapFile); // starts with 48 px cells
        _tool = new ToolCalibrate(_map);
    }

    [TearDown]
    public void TearDown()
    {
        _tool.Dispose();
        _map.Dispose();
        Directory.Delete(_dir, true);
    }

    private void Drag(float x1, float y1, float x2, float y2)
    {
        _tool.OnMouseDown(new PointF(x1, y1), MouseButtons.Left, Keys.None);
        _tool.OnMouseMove(new PointF(x2, y2), MouseButtons.Left, Keys.None);
        _tool.OnMouseUp(new PointF(x2, y2), MouseButtons.Left, Keys.None);
    }

    [Test]
    public void Drag_SetsTheGridToEightCells()
    {
        Drag(10, 10, 330, 250);

        Assert.That(_map.Info.CellSize, Is.EqualTo(30), "the short side, 240 px, holds 8 cells");
        Assert.That((_map.Info.OffsetX, _map.Info.OffsetY), Is.EqualTo((10, 10)));
    }

    [Test]
    public void DragUpAndLeft_WorksToo()
    {
        Drag(330, 250, 90, 10);

        Assert.That(_map.Info.CellSize, Is.EqualTo(30));
        Assert.That((_map.Info.OffsetX, _map.Info.OffsetY), Is.EqualTo((0, 10)));
    }

    [TestCase(10, 10)]
    [TestCase(20, 20)]
    public void ClickOrTinyDrag_LeavesTheGridAlone(float x2, float y2)
    {
        Drag(10, 10, x2, y2);

        Assert.That(_map.Info.CellSize, Is.EqualTo(48));
        Assert.That(_map.IsDirty, Is.False);
    }

    [Test]
    public void Wheel_ChangesTheNumberOfCells()
    {
        Drag(10, 10, 250, 250);

        _tool.OnMouseWheel(240, Keys.None);

        Assert.That(_map.Info.CellSize, Is.EqualTo(24), "240 px now hold 10 cells");
    }

    [TestCase(Keys.Right, 241)]
    [TestCase(Keys.Down, 241)]
    [TestCase(Keys.Left, 239)]
    [TestCase(Keys.Up, 239)]
    public void ArrowKeys_ResizeTheSelectionByOnePixel(Keys key, float expectedSize)
    {
        Drag(10, 10, 330, 250);

        var e = new KeyEventArgs(key);
        _tool.OnKeyDown(e);

        Assert.That(_map.Info.CellSize, Is.EqualTo(expectedSize / 8));
        Assert.That(e.Handled, Is.True);
    }

    [Test]
    public void ShiftWheel_GrowsASelectionDraggedUpAndLeft()
    {
        Drag(330, 250, 90, 10);

        _tool.OnMouseWheel(120, Keys.Shift);

        Assert.That(_map.Info.CellSize, Is.EqualTo(241f / 8));
    }

    [Test]
    public void ArrowKeys_ReachTheMapViewOnlyWhileCalibrating()
    {
        using var view = new GmMapView();
        using var map = view.Map;
        view.OpenMap(_mapFile);
        Assert.That(IsConsumedAsNavigation(view, Keys.Left), Is.True, "normal mode");

        view.CalibrationMode(true);

        Assert.That(IsConsumedAsNavigation(view, Keys.Left), Is.False, "calibration mode");
    }

    // WinForms asks IsInputKey before treating an arrow as "move to the next control".
    private static bool IsConsumedAsNavigation(Control control, Keys key)
    {
        var isInputKey = typeof(Control).GetMethod("IsInputKey",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return !(bool)isInputKey!.Invoke(control, new object[] { key })!;
    }
}
