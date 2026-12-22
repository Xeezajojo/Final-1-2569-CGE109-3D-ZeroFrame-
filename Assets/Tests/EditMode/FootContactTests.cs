using NUnit.Framework;
using UnityEngine;

public class FootContactTests
{
    [Test]
    public void OneStepPerFootfall()
    {
        var f = new FootContact();
        int steps = 0;
        // three walk cycles of 1 s: the ankle swings between 0.1 m (planted) and 0.3 m
        for (int i = 0; i < 300; i++)
            if (f.Step(0.2f - 0.1f * Mathf.Cos(i / 100f * 2f * Mathf.PI), 0.01f)) steps++;
        Assert.AreEqual(3, steps);
    }

    [Test]
    public void StandingStillNeverSteps()
    {
        var f = new FootContact();
        for (int i = 0; i < 200; i++) Assert.IsFalse(f.Step(0.1f + 0.005f * (i % 2), 0.01f));
    }
}
