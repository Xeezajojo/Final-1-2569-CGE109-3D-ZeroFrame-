using UnityEngine;

/// Wave bookkeeping for EnemySpawner, with no scene access so EditMode tests can drive it.
/// The last entry of counts is the boss wave.
public class WaveState
{
    readonly int[] counts;

    public int Index { get; private set; } = -1;   // -1 = not started
    public int ToSpawn { get; private set; }       // enemies of this wave not spawned yet
    public bool AllClear { get; private set; }
    public int Wave => Index + 1;
    public int Total => counts.Length;
    public bool IsBoss => Index == counts.Length - 1;

    public WaveState(int[] counts) { this.counts = counts; }

    /// Goes to the next wave, or sets AllClear after the last one. Returns false when all clear.
    public bool Next()
    {
        Index++;
        if (Index >= counts.Length) { AllClear = true; ToSpawn = 0; return false; }
        ToSpawn = Mathf.Max(1, counts[Index]); // 0 would skip the wave silently
        return true;
    }

    /// True when every enemy of this wave was spawned and none is left alive.
    public bool Cleared(int alive) => !AllClear && ToSpawn == 0 && alive == 0;

    public bool CanSpawn => !AllClear && ToSpawn > 0;
    public void Spawned() => ToSpawn--;
    /// An enemy was removed without being killed (left far behind): it must come back.
    public void Refund() => ToSpawn++;
}
