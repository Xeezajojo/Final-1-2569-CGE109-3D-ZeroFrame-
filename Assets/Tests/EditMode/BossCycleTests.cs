using NUnit.Framework;

public class BossCycleTests
{
    static void KnockDown(BossCycle c)
    {
        while (!c.IsDown) c.Hit(10);
    }

    [Test]
    public void HudBarDrainsAcrossAllDowns()
    {
        var c = new BossCycle(30, 4);                       // 4 downs x 30 = 120 "HP"
        Assert.AreEqual(1f, Hud.BossRatio(c), 1e-4f);
        c.Hit(15);
        Assert.AreEqual(105f / 120f, Hud.BossRatio(c), 1e-4f);
        c.Hit(30);                                          // overfills the meter: counts as one full down, no more
        Assert.IsTrue(c.IsDown);
        Assert.AreEqual(90f / 120f, Hud.BossRatio(c), 1e-4f);
        c.Hit(1);                                           // the down hit: stands up, still 3 downs left
        Assert.AreEqual(90f / 120f, Hud.BossRatio(c), 1e-4f);
    }

    [Test]
    public void MeterFullKnocksDown()
    {
        var c = new BossCycle(30, 4);
        c.Hit(10); c.Hit(10);
        Assert.IsFalse(c.IsDown);
        c.Hit(10);
        Assert.IsTrue(c.IsDown);
    }

    [Test]
    public void HitWhileDownCountsAndStandsUp()
    {
        var c = new BossCycle(30, 4);
        KnockDown(c);
        c.Hit(10);
        Assert.AreEqual(1, c.DownHits);
        Assert.IsFalse(c.IsDown);
        Assert.AreEqual(0, c.Meter);   // meter starts again from empty
    }

    [Test]
    public void DownTimeoutDoesNotCount()
    {
        var c = new BossCycle(30, 4);
        KnockDown(c);
        c.StandUp();
        Assert.AreEqual(0, c.DownHits);
        Assert.IsFalse(c.IsDown);
    }

    [Test]
    public void PhaseTwoAfterSecondDownHit()
    {
        var c = new BossCycle(30, 4);
        for (int i = 0; i < 2; i++)
        {
            Assert.AreEqual(1, c.Phase(2));
            KnockDown(c);
            Assert.AreEqual(1, c.Phase(2));   // still phase 1 while lying there
            c.Hit(10);
        }
        Assert.AreEqual(2, c.Phase(2));
        KnockDown(c); c.StandUp();          // a timed-out down does not move the phase
        Assert.AreEqual(2, c.Phase(2));
    }

    [Test]
    public void DiesOnFourthDownHitOnly()
    {
        var c = new BossCycle(30, 4);
        for (int i = 0; i < 3; i++)
        {
            KnockDown(c);
            Assert.IsFalse(c.IsFinalDown);
            c.Hit(10);
            Assert.IsFalse(c.Dead);
        }
        KnockDown(c);
        Assert.IsTrue(c.IsFinalDown);
        c.Hit(0);                       // Kill() from a Focus slice passes 0 damage
        Assert.IsTrue(c.Dead);
        c.Hit(10);
        Assert.AreEqual(4, c.DownHits); // nothing after death
    }
}
