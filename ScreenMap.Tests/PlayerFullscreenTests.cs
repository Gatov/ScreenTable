using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using NUnit.Framework;
using ScreenMap.Logic;

namespace ScreenMap.Tests;

[TestFixture, Apartment(ApartmentState.STA)]
public class PlayerFullscreenTests
{
    private static readonly Rectangle Left = new(0, 0, 1920, 1080);
    private static readonly Rectangle Right = new(1920, 0, 2560, 1440);

    [Test]
    public void PlayerScreen_IsTheOneWithoutTheGmWindow()
    {
        Assert.That(PlayerScreen.Find(new[] { Left, Right }, gmScreen: Left), Is.EqualTo(Right));
        Assert.That(PlayerScreen.Find(new[] { Left, Right }, gmScreen: Right), Is.EqualTo(Left));
    }

    [Test]
    public void PlayerScreen_NeedsExactlyTwoScreens()
    {
        var third = new Rectangle(-1920, 0, 1920, 1080);
        Assert.That(PlayerScreen.Find(new[] { Left }, Left), Is.Null);
        Assert.That(PlayerScreen.Find(new[] { Left, Right, third }, Left), Is.Null);
    }

    [TestCase(FormWindowState.Normal)]
    [TestCase(FormWindowState.Maximized)]
    [TestCase(FormWindowState.Minimized)]
    public void Fullscreen_CoversTheWholeScreen_AndReturnsToTheSameWindow(FormWindowState startState)
    {
        using var form = new PlayersForm(new PlayerController())
            { StartPosition = FormStartPosition.Manual, Location = new Point(40, 50) };
        form.Show();
        var window = form.Bounds;
        form.WindowState = startState;
        int changes = 0;
        form.FullscreenChanged += () => changes++;
        var screen = Screen.PrimaryScreen.Bounds;

        form.ShowFullscreen(screen);
        Assert.That(form.IsFullscreen, Is.True);
        Assert.That(form.RectangleToScreen(form.ClientRectangle), Is.EqualTo(screen), "no border, no gap");

        form.ExitFullscreen();
        Assert.That(form.IsFullscreen, Is.False);
        Assert.That(form.Bounds, Is.EqualTo(window));
        Assert.That(changes, Is.EqualTo(2));
    }

    [Test]
    public void ExitFullscreen_BringsBackWindowFromUnpluggedScreen()
    {
        using var form = new PlayersForm(new PlayerController())
            { StartPosition = FormStartPosition.Manual, Location = new Point(20000, 50) };
        form.Show();

        form.ShowFullscreen(Screen.PrimaryScreen.Bounds);
        form.ExitFullscreen();

        Assert.That(Screen.PrimaryScreen.WorkingArea.IntersectsWith(form.Bounds), Is.True);
    }
}
