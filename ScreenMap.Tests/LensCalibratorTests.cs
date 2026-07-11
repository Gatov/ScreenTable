using Newtonsoft.Json;
using NUnit.Framework;
using ScreenMap.Vision;

namespace ScreenMap.Tests;

[TestFixture]
public class LensCalibratorTests
{
    [Test]
    public void CameraSettings_OldJsonWithoutNewFields_DefaultsToCenteredNoK2()
    {
        // A settings file written before this feature has no k2/center fields.
        const string legacyJson = "{ \"LensDistortionK1\": 0.05 }";
        var s = JsonConvert.DeserializeObject<CameraSettings>(legacyJson);

        Assert.That(s.LensDistortionK1, Is.EqualTo(0.05));
        Assert.That(s.LensDistortionK2, Is.EqualTo(0.0), "k2 defaults to 0 for old files");
        Assert.That(s.LensCenterXFrac, Is.EqualTo(0.5), "center X defaults to frame center");
        Assert.That(s.LensCenterYFrac, Is.EqualTo(0.5), "center Y defaults to frame center");
    }
}
