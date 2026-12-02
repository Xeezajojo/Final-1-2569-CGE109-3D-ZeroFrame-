using System.Collections.Generic;
using UnityEngine;

namespace RisingKit
{
    /// <summary>
    /// Optional bridge to an Animator once you have a real character model. Parameters are only written
    /// if they exist, so use whichever you need:
    ///   floats: Speed (0..1+), VerticalSpeed   bools: Grounded, NinjaRun, Blade, Dodging, Vaulting, Attacking
    ///   triggers: Jump, DoubleJump, Dodge, Vault, Parry
    /// Each AttackStep with an "animState" is played with CrossFade when it starts.
    /// </summary>
    public class RisingAnimatorDriver : MonoBehaviour
    {
        public Animator animator;
        public float attackCrossFade = 0.05f;

        RaidenMotor motor;
        RaidenCombat combat;
        BladeMode blade;
        readonly HashSet<string> parameters = new HashSet<string>();

        void Awake()
        {
            motor = GetComponent<RaidenMotor>();
            combat = GetComponent<RaidenCombat>();
            blade = GetComponent<BladeMode>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator != null)
                foreach (var p in animator.parameters) parameters.Add(p.name);
        }

        void OnEnable()
        {
            if (motor == null) return;
            motor.Jumped += OnJump;
            motor.AirJumped += OnAirJump;
            motor.Dodged += OnDodge;
            motor.Vaulted += OnVault;
            combat.StepStarted += OnStep;
            combat.Parried += OnParry;
        }

        void OnDisable()
        {
            if (motor == null) return;
            motor.Jumped -= OnJump;
            motor.AirJumped -= OnAirJump;
            motor.Dodged -= OnDodge;
            motor.Vaulted -= OnVault;
            combat.StepStarted -= OnStep;
            combat.Parried -= OnParry;
        }

        void OnJump() => Trigger("Jump");
        void OnAirJump() => Trigger("DoubleJump");
        void OnDodge() => Trigger("Dodge");
        void OnVault() => Trigger("Vault");
        void OnParry() => Trigger("Parry");

        void OnStep(AttackStep step)
        {
            if (animator != null && !string.IsNullOrEmpty(step.animState))
                animator.CrossFadeInFixedTime(step.animState, attackCrossFade);
        }

        void Update()
        {
            if (animator == null) return;
            Float("Speed", motor.Planar.magnitude / motor.jogSpeed);
            Float("VerticalSpeed", motor.VerticalVelocity);
            Bool("Grounded", motor.IsGrounded);
            Bool("NinjaRun", motor.IsNinjaRunning);
            Bool("Dodging", motor.IsDodging);
            Bool("Vaulting", motor.IsVaulting);
            Bool("Attacking", combat.IsAttacking);
            Bool("Blade", blade != null && blade.Active);
        }

        void Float(string n, float v) { if (parameters.Contains(n)) animator.SetFloat(n, v); }
        void Bool(string n, bool v) { if (parameters.Contains(n)) animator.SetBool(n, v); }
        void Trigger(string n) { if (animator != null && parameters.Contains(n)) animator.SetTrigger(n); }
    }
}

// RisingKit
