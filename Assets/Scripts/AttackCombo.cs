/// Light-attack chain 1-2-3-...-N (N = finisher). A press made during a swing is remembered and fires the
/// moment that swing ends; after the finisher, or after waiting longer than `window`, it starts over at 1.
public class AttackCombo
{
    readonly float[] recovery;   // seconds each step blocks the next swing
    readonly float window;
    float busy, idle = float.MaxValue;
    bool buffered;

    public int Step { get; private set; }   // last swing, 1..Length (0 = none yet)
    public int Length => recovery.Length;
    public bool Busy => busy > 0f;

    public AttackCombo(float[] recovery, float window) { this.recovery = recovery; this.window = window; }

    /// Attack pressed. Returns the step that swings now, or 0 if it was buffered behind the current swing.
    public int Press()
    {
        if (busy > 0f) { buffered = true; return 0; }
        return Swing();
    }

    /// Advances time. Returns a step if a buffered press fires this frame, else 0.
    public int Tick(float dt)
    {
        if (busy <= 0f) { idle += dt; return 0; }
        busy -= dt;
        if (busy > 0f) return 0;
        idle = -busy;   // time already spent past the end of the swing
        if (!buffered) return 0;
        buffered = false;
        return Swing();
    }

    /// Hit, dodge or heavy: the chain breaks.
    public void Reset() { Step = 0; busy = 0f; buffered = false; idle = float.MaxValue; }

    int Swing()
    {
        Step = Step >= Length || idle > window ? 1 : Step + 1;
        busy = recovery[Step - 1];
        idle = 0f;
        return Step;
    }
}
