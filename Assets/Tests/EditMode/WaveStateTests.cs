using NUnit.Framework;

public class WaveStateTests
{
    // Spawns and kills everything of the current wave, as EnemySpawner would.
    static void ClearWave(WaveState w)
    {
        while (w.CanSpawn) w.Spawned();
        Assert.IsTrue(w.Cleared(0));
    }

    [Test]
    public void RunsEveryWaveInOrder_LastIsBoss_ThenAllClear()
    {
        var w = new WaveState(new[] { 3, 5, 1 });
        Assert.IsTrue(w.Next());
        Assert.AreEqual(1, w.Wave); Assert.AreEqual(3, w.ToSpawn); Assert.IsFalse(w.IsBoss);
        ClearWave(w);

        Assert.IsTrue(w.Next());
        Assert.AreEqual(5, w.ToSpawn); Assert.IsFalse(w.IsBoss);
        ClearWave(w);

        Assert.IsTrue(w.Next());
        Assert.AreEqual(1, w.ToSpawn); Assert.IsTrue(w.IsBoss);
        ClearWave(w);

        Assert.IsFalse(w.Next());
        Assert.IsTrue(w.AllClear); Assert.IsFalse(w.CanSpawn); Assert.IsFalse(w.Cleared(0));
    }

    [Test]
    public void NotClearedWhileEnemiesAliveOrLeftToSpawn()
    {
        var w = new WaveState(new[] { 2 });
        w.Next();
        Assert.IsFalse(w.Cleared(0));          // 2 still to spawn
        w.Spawned(); w.Spawned();
        Assert.IsFalse(w.Cleared(1));          // 1 still alive
        Assert.IsTrue(w.Cleared(0));
    }

    [Test]
    public void DespawnedEnemyIsRefunded()
    {
        var w = new WaveState(new[] { 1 });
        w.Next();
        w.Spawned();
        w.Refund();                            // left far behind
        Assert.IsFalse(w.Cleared(0));
        Assert.IsTrue(w.CanSpawn);
    }

    [Test]
    public void ZeroCountStillSpawnsOne()
    {
        var w = new WaveState(new[] { 0, 1 });
        w.Next();
        Assert.AreEqual(1, w.ToSpawn);
    }

    [Test]
    public void SingleWaveIsBoss()
    {
        var w = new WaveState(new[] { 2 });
        w.Next();
        Assert.IsTrue(w.IsBoss);
    }
}
