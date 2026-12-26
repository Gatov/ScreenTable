using System.Drawing;
using System.Linq;
using NUnit.Framework;
using OpenCvSharp;
using ScreenMap.Vision;

namespace ScreenMap.Tests;

[TestFixture]
public class FigurineTrackerTests
{
    private const float Cell = 48;

    private static FigurineDetection At(float x, float y) => new(new PointF(x, y), 24, 100);

    private static TrackedFigurine[] See(FigurineTracker tracker, params FigurineDetection[] detections) =>
        tracker.Update(detections, null, Cell);

    [Test]
    public void SingleSighting_IsNotReported()
    {
        using var tracker = new FigurineTracker();

        Assert.That(See(tracker, At(100, 100)), Is.Empty);
        Assert.That(See(tracker), Is.Empty);
        Assert.That(See(tracker, At(400, 300)), Is.Empty, "a flash elsewhere starts over");
    }

    [Test]
    public void SecondSighting_IsReported()
    {
        using var tracker = new FigurineTracker();
        See(tracker, At(100, 100));

        var minis = See(tracker, At(102, 100));

        Assert.That(minis.Length, Is.EqualTo(1));
        Assert.That(minis[0].Detection.Center.X, Is.EqualTo(101).Within(2));
    }

    [Test]
    public void MissedMini_StaysForTwoCyclesThenGoes()
    {
        using var tracker = new FigurineTracker();
        See(tracker, At(100, 100));
        int id = See(tracker, At(100, 100))[0].Id;

        Assert.That(See(tracker).Select(m => m.Id), Is.EqualTo(new[] { id }));
        Assert.That(See(tracker).Select(m => m.Id), Is.EqualTo(new[] { id }));
        Assert.That(See(tracker), Is.Empty);
    }

    [Test]
    public void StandingMini_DoesNotFollowJitter()
    {
        using var tracker = new FigurineTracker();
        See(tracker, At(100, 100));
        See(tracker, At(100, 100));

        var x = See(tracker, At(105, 100))[0].Detection.Center.X;

        Assert.That(x, Is.InRange(100, 102));
    }

    // Its outline is found a little differently in every frame.
    [Test]
    public void StandingMini_StaysExactlyWhereItWas_WhenTheShiftIsSmall()
    {
        using var tracker = new FigurineTracker();
        FigurineDetection Seen(float dx, float dy, float dr) => new(new PointF(100 + dx, 100 + dy), 24 + dr, 100,
            new RectangleF(76 + dx - dr, 76 + dy - dr, 2 * (24 + dr), 2 * (24 + dr)));
        See(tracker, Seen(0, 0, 0));
        var first = See(tracker, Seen(0, 0, 0)).Single().Detection;

        foreach (var (dx, dy, dr) in new[] { (3, 0, 2), (-4, 1, -2), (0, 5, 3), (2, -4, 0) })
        {
            var now = See(tracker, Seen(dx, dy, dr)).Single().Detection;

            Assert.That(now.Center, Is.EqualTo(first.Center));
            Assert.That(now.Radius, Is.EqualTo(first.Radius));
            Assert.That(now.PictureArea, Is.EqualTo(first.PictureArea));
        }
    }

    [Test]
    public void StandingMini_GetsANewPictureOfTheSamePlace()
    {
        using var tracker = new FigurineTracker();
        tracker.Update(new[] { At(100, 100) }, _ => new Mat(1, 1, MatType.CV_8UC1, new Scalar(1)), Cell);
        PointF takenAt = default;

        var mini = tracker.Update(new[] { At(104, 100) }, d =>
        {
            takenAt = d.Center;
            return new Mat(1, 1, MatType.CV_8UC1, new Scalar(2));
        }, Cell).Single();

        Assert.That(mini.Crop.At<byte>(0, 0), Is.EqualTo(2));
        Assert.That(takenAt, Is.EqualTo(new PointF(100, 100)));
    }

    [Test]
    public void MiniPushedSlowly_IsNotLeftBehind()
    {
        using var tracker = new FigurineTracker();
        for (int x = 100; x <= 140; x++) See(tracker, At(x, 100));

        var mini = See(tracker, At(140, 100)).Single();

        Assert.That(mini.Detection.Center.X, Is.EqualTo(140).Within(6));
    }

    [Test]
    public void MovedMini_IsAtItsNewPlaceAtOnceAndKeepsItsId()
    {
        using var tracker = new FigurineTracker();
        See(tracker, At(100, 100));
        int id = See(tracker, At(100, 100))[0].Id;

        var mini = See(tracker, At(100 + Cell, 100)).Single();

        Assert.That(mini.Id, Is.EqualTo(id));
        Assert.That(mini.Detection.Center.X, Is.EqualTo(100 + Cell));
    }

    [Test]
    public void NeighboringMinis_KeepTheirIds_InAnyDetectionOrder()
    {
        using var tracker = new FigurineTracker();
        See(tracker, At(100, 100), At(150, 100));
        var before = See(tracker, At(100, 100), At(150, 100)).ToDictionary(m => m.Detection.Center.X, m => m.Id);

        var after = See(tracker, At(150, 100), At(100, 100)).ToDictionary(m => m.Detection.Center.X, m => m.Id);

        Assert.That(after, Is.EquivalentTo(before));
    }

    [Test]
    public void Settled_OnlyWhenEveryMiniIsConfirmedAndSeen()
    {
        using var tracker = new FigurineTracker();
        Assert.That(tracker.Settled, Is.True, "empty table");
        See(tracker, At(100, 100));
        Assert.That(tracker.Settled, Is.False, "seen once");
        See(tracker, At(100, 100));
        Assert.That(tracker.Settled, Is.True, "confirmed");
        See(tracker);
        Assert.That(tracker.Settled, Is.False, "missing");
    }
}
