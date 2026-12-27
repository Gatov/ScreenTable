using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using NUnit.Framework;
using ScreenMap.Controls;
using ScreenMap.Logic;
using ScreenMap.Logic.Tools;

namespace ScreenMap.Tests;

[TestFixture, Apartment(ApartmentState.STA)]
public class MagnifierLensTests
{
    private const int Scale = 6;
    private const int Side = MagnifierLens.PixelsAcross * Scale;
    private static readonly Color MapColor = Color.FromArgb(255, 0, 0, 200);
    private static readonly Color LineColor = Color.FromArgb(255, 200, 0, 0);

    private string _dir;
    private string _mapFile;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "MagnifierLensTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _mapFile = Path.Combine(_dir, "map.png");
        using var bmp = new Bitmap(400, 400, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
            g.Clear(MapColor);
        bmp.SetPixel(100, 120, LineColor); // the only pixel that differs
        bmp.Save(_mapFile, ImageFormat.Png);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, true);

    [TestCase(100, 100, 120, 120, TestName = "Place_BelowAndRight")]
    [TestCase(450, 100, 330, 120, TestName = "Place_LeftAtTheRightEdge")]
    [TestCase(100, 450, 120, 330, TestName = "Place_AboveAtTheBottomEdge")]
    [TestCase(-300, 900, 50, 400, TestName = "Place_StaysVisibleWhenThePointIsNot")]
    public void Place(int x, int y, int left, int top)
    {
        var visible = Rectangle.FromLTRB(50, 50, 500, 500);

        var bounds = MagnifierLens.Place(new Point(x, y), 100, 20, visible);

        Assert.That(bounds, Is.EqualTo(new Rectangle(left, top, 100, 100)));
    }

    // The outermost screen pixels of an enlarged map pixel are not checked: GDI+ may round them either way.
    [Test]
    public void Draw_EnlargesTheTargetPixelInTheMiddle()
    {
        using var lens = DrawLens(new Point(100, 120));

        int first = MagnifierLens.PixelsAcross / 2 * Scale;
        Assert.That(lens.GetPixel(first + 1, first + 1), Is.EqualTo(LineColor));
        Assert.That(lens.GetPixel(first + Scale - 2, first + Scale - 2), Is.EqualTo(LineColor));
    }

    [Test]
    public void Draw_PutsANeighbourOnePixelAway()
    {
        using var lens = DrawLens(new Point(97, 117)); // the marked pixel is 3 further each way

        int first = (MagnifierLens.PixelsAcross / 2 + 3) * Scale;
        Assert.That(lens.GetPixel(first + 1, first + 1), Is.EqualTo(LineColor));
        Assert.That(lens.GetPixel(first + Scale - 2, first + Scale - 2), Is.EqualTo(LineColor));
        Assert.That(lens.GetPixel(first - 2, first - 2), Is.EqualTo(MapColor));
        Assert.That(lens.GetPixel(first + Scale + 1, first + Scale + 1), Is.EqualTo(MapColor));
    }

    [Test]
    public void Draw_IsGrayBeyondTheMap()
    {
        using var lens = DrawLens(new Point(0, 0));

        Assert.That(lens.GetPixel(20, 20).ToArgb(), Is.EqualTo(Color.DimGray.ToArgb()));
        Assert.That(lens.GetPixel(Side - 20, Side - 20), Is.EqualTo(MapColor));
    }

    [Test]
    public void ArrowKeys_MoveTheLensToTheCornerThatMoves()
    {
        using var map = new GmMap();
        map.LoadMap(_mapFile);
        var tool = new ToolCalibrate(map);
        tool.OnMouseDown(new PointF(10, 10), MouseButtons.Left, Keys.None);
        tool.OnMouseMove(new PointF(330, 250), MouseButtons.Left, Keys.None);
        tool.OnMouseUp(new PointF(330, 250), MouseButtons.Left, Keys.None);
        Assert.That(tool.LensTarget, Is.EqualTo(new PointF(330, 250)), "at the mouse");

        tool.OnKeyDown(new KeyEventArgs(Keys.Right));

        Assert.That(tool.LensTarget, Is.EqualTo(new PointF(251, 251)), "the square is 241 px now");
    }

    [TestCase(1f)]
    [TestCase(0.5f)]
    public void View_ShowsTheLensOnlyWhileCalibratingWithTheMouseInside(float zoom)
    {
        using var view = new GmMapView();
        using var map = view.Map;
        view.OpenMap(_mapFile);
        view.Map.SetGridVisible(false);
        view.ZoomLevel = zoom;
        var mouse = new MouseEventArgs(MouseButtons.None, 0, (int)(100 * zoom), (int)(120 * zoom), 0);

        Raise(view, "OnMouseMove", mouse);
        Assert.That(CountLinePixels(view), Is.LessThanOrEqualTo(1), "normal mode");

        view.CalibrationMode(true);
        Raise(view, "OnMouseMove", mouse);
        int scale = view.LogicalToDeviceUnits(Scale);
        Assert.That(CountLinePixels(view), Is.GreaterThanOrEqualTo((scale - 1) * (scale - 1)), "calibrating");

        Raise(view, "OnMouseLeave", EventArgs.Empty);
        Assert.That(CountLinePixels(view), Is.LessThanOrEqualTo(1), "mouse outside");
    }

    private Bitmap DrawLens(Point target)
    {
        using var map = new GmMap();
        map.LoadMap(_mapFile);
        var bmp = new Bitmap(Side, Side, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        MagnifierLens.Draw(g, map, target, new Rectangle(0, 0, Side, Side));
        return bmp;
    }

    private static int CountLinePixels(Control view)
    {
        using var bmp = new Bitmap(view.Width, view.Height);
        view.DrawToBitmap(bmp, view.ClientRectangle);
        int count = 0;
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
                if (bmp.GetPixel(x, y) == LineColor) count++;
        return count;
    }

    private static void Raise(Control control, string method, EventArgs e) =>
        typeof(Control).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(control, new object[] { e });
}
