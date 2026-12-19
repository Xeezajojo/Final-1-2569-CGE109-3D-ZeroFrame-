/// Shared air-combo clock: while it runs, launched enemies and the player hang in the air.
/// Every hit in the air refills it; when it runs out everyone falls. Pure logic, so EditMode tests can drive it.
public class AirCombo
{
    public static readonly AirCombo Shared = new AirCombo();

    public float hangTime = 0.6f;   // seconds of hang each air hit buys
    public int maxLaunches = 3;     // launches per trip into the air
    public int maxAirborne = 3;     // enemies hanging at once

    public float Left { get; private set; }
    public int Launches { get; private set; }
    public bool Active => Left > 0f;

    public void Hold(float seconds) { if (seconds > Left) Left = seconds; }
    public void Hit() => Hold(hangTime);
    public void Tick(float dt) { if (Left > 0f) Left -= dt; }
    public void Reset() { Left = 0f; Launches = 0; }

    /// True if one more enemy may go up (and counts it). airborne = enemies already hanging.
    public bool TryLaunch(int airborne)
    {
        if (Launches >= maxLaunches || airborne >= maxAirborne) return false;
        Launches++;
        Hit();
        return true;
    }
}
