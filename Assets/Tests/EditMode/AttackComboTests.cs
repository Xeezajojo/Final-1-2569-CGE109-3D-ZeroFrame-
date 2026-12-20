using NUnit.Framework;

public class AttackComboTests
{
    static AttackCombo Make() => new AttackCombo(new[] { 0.3f, 0.3f, 0.3f, 0.6f }, 0.5f);

    [Test]
    public void PressesInRhythmChainToTheFinisherThenWrap()
    {
        var c = Make();
        Assert.AreEqual(1, c.Press());
        for (int step = 2; step <= 4; step++) { c.Tick(0.35f); Assert.AreEqual(step, c.Press()); }
        c.Tick(0.7f);
        Assert.AreEqual(1, c.Press());   // after the finisher it starts over
    }

    [Test]
    public void PressDuringASwingIsBufferedAndFiresWhenItEnds()
    {
        var c = Make();
        c.Press();
        c.Tick(0.1f);
        Assert.AreEqual(0, c.Press());       // too early: remembered, not dropped
        Assert.AreEqual(0, c.Tick(0.1f));
        Assert.AreEqual(2, c.Tick(0.15f));   // swing 1 ends -> swing 2 fires on its own
        Assert.IsTrue(c.Busy);
    }

    [Test]
    public void WaitingPastTheWindowRestarts()
    {
        var c = Make();
        c.Press();
        c.Tick(0.3f);   // swing ends
        c.Tick(0.6f);   // longer than the 0.5 s window
        Assert.AreEqual(1, c.Press());
    }

    [Test]
    public void ResetBreaksTheChainAndDropsTheBuffer()
    {
        var c = Make();
        c.Press(); c.Press();   // second one buffered
        c.Reset();
        Assert.AreEqual(0, c.Tick(0.5f));
        Assert.AreEqual(1, c.Press());
    }
}
