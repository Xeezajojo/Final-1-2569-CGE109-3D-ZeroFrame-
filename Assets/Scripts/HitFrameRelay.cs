using UnityEngine;

/// Animation Events go to the GameObject that has the Animator (the model), not to the script on the root.
/// PlayerMovement and BossBrain add this to their model; it passes OnHitFrame up as HitFrame(AnimationEvent).
/// The events are placed by Editor/AttackHitEvents.
public class HitFrameRelay : MonoBehaviour
{
    void OnHitFrame(AnimationEvent e)
    {
        if (transform.parent) transform.parent.SendMessageUpwards("HitFrame", e, SendMessageOptions.DontRequireReceiver);
    }

    /// Adds the relay to the object holding the animator (once). Nothing to do if the animator is on the root itself.
    public static void Attach(Animator anim, Transform root)
    {
        if (anim && anim.transform != root && !anim.GetComponent<HitFrameRelay>()) anim.gameObject.AddComponent<HitFrameRelay>();
    }
}
