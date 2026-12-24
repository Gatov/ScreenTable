using NUnit.Framework;
using ScreenMap.Logic;

namespace ScreenMap.Tests;

[TestFixture]
public class WebServerTests
{
    [Test]
    public void TryStart_WhenPortIsUnavailable_ReportsInsteadOfThrowing()
    {
        // The first server takes the port. Without URL permission it cannot start either,
        // and then the second one is refused for that reason instead.
        using var first = new ScreenMapWebServer(_ => null);
        try { first.TryStart(out string _); } catch (System.Net.HttpListenerException) { }
        using var second = new ScreenMapWebServer(_ => null);

        bool started = true;
        string error = null;
        Assert.DoesNotThrow(() => started = second.TryStart(out error));

        Assert.That(started, Is.False);
        Assert.That(error, Is.Not.Null.And.Not.Empty);
        Assert.That(second.IsRunning, Is.False);
    }
}
