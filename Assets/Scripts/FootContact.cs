/// Footfall detector for one foot: feed it the foot bone's height above the character's root each frame,
/// and it says when the foot comes down onto the ground. It learns the foot's lowest height itself
/// (the ankle bone never reaches 0), so it works with any clip. Pure logic, so EditMode tests can drive it.
public class FootContact
{
    public float lift = 0.07f;    // the foot must rise this far above its lowest point before it can step again
    public float plant = 0.025f;  // ...and comes down within this of the lowest point = a footfall

    float low = float.MaxValue;
    bool armed;

    public bool Step(float height, float dt)
    {
        low = height < low ? height : low + 0.01f * dt;   // drift up slowly so a crouch or slope does not stick
        if (height > low + lift) armed = true;
        else if (armed && height < low + plant) { armed = false; return true; }
        return false;
    }
}
