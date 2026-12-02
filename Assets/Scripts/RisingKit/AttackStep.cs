using System;
using UnityEngine;

namespace RisingKit
{
    /// <summary>
    /// One move in the combo graph. Steps link to each other by name (nextLight / nextHeavy),
    /// so you can rewire combos in the Inspector without touching code.
    /// </summary>
    [Serializable]
    public class AttackStep
    {
        public string name = "Step";

        [Header("Timing (seconds from start of the move)")]
        public float duration = 0.4f;
        public float hitStart = 0.08f;
        public float hitEnd = 0.18f;
        [Tooltip("Number of separate hits spread over the hit window (multi-hit moves).")]
        public int hits = 1;
        [Tooltip("From this time on, a buffered Light/Heavy press continues the combo.")]
        public float chainFrom = 0.2f;
        [Tooltip("From this time on, Dodge cancels the move. -1 = just after the hit window.")]
        public float dodgeCancelFrom = -1f;
        [Tooltip("From this time on, Jump cancels the move. -1 = not allowed.")]
        public float jumpCancelFrom = -1f;

        [Header("Damage")]
        public float damage = 8f;
        public float knockback = 2.5f;
        [Tooltip("Vertical speed given to the enemy (launcher).")]
        public float launch = 0f;
        public float hitstop = 0.05f;
        public float shake = 0.04f;
        [Tooltip("Heavy hits break enemy super-armor and interrupt their attacks.")]
        public bool heavy = false;

        [Header("Reach")]
        public float reach = 2.6f;
        [Range(10f, 360f)] public float arc = 150f;

        [Header("Movement")]
        public float lungeDistance = 1.3f;
        [Tooltip("0 = use hitStart.")]
        public float lungeTime = 0f;
        [Tooltip("Can only be started in the air.")]
        public bool airborne = false;
        public float gravityScale = 1f;
        [Tooltip("Upward speed set when the move starts (air combo hover).")]
        public float airLift = 0f;

        [Header("Special")]
        [Tooltip("Dive straight down and hit on landing (uses aoeRadius).")]
        public bool plunge = false;
        public float aoeRadius = 0f;
        [Tooltip("Player cannot be hurt during the move (parry counter).")]
        public bool invulnerable = false;

        [Header("Combo links (step names, empty = none)")]
        public string nextLight = "";
        public string nextHeavy = "";

        [Header("Visual / animation")]
        [Tooltip("Placeholder sword pose (euler) at the start and end of the swing.")]
        public Vector3 swingFrom = new Vector3(0f, 60f, 0f);
        public Vector3 swingTo = new Vector3(0f, -60f, 0f);
        [Tooltip("Optional Animator state name played via CrossFade by RisingAnimatorDriver.")]
        public string animState = "";
    }
}
