using NUnit.Framework;

public class AirComboTests
{
    [Test]
    public void HitKeepsHangingUntilClockRunsOut()
    {
        var c = new AirCombo { hangTime = 0.6f };
        c.Hit();
        c.Tick(0.5f);
        Assert.IsTrue(c.Active);
        c.Hit();            // refilled
        c.Tick(0.5f);
        Assert.IsTrue(c.Active);
        c.Tick(0.2f);
        Assert.IsFalse(c.Active);
    }

    [Test]
    public void HoldNeverShortensTheClock()
    {
        var c = new AirCombo { hangTime = 0.6f };
        c.Hold(1.5f);
        c.Hit();
        Assert.AreEqual(1.5f, c.Left, 1e-4f);
    }

    [Test]
    public void LaunchesAreCappedPerTripAndByAirborneCount()
    {
        var c = new AirCombo { maxLaunches = 3, maxAirborne = 3 };
        Assert.IsFalse(c.TryLaunch(3));   // sky full
        Assert.IsTrue(c.TryLaunch(0));
        Assert.IsTrue(c.TryLaunch(1));
        Assert.IsTrue(c.TryLaunch(2));
        Assert.IsFalse(c.TryLaunch(0));   // out of launches this trip
        c.Reset();
        Assert.IsTrue(c.TryLaunch(0));
        Assert.IsFalse(new AirCombo().Active);
    }
}
