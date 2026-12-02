using System;
using System.Collections.Generic;
using UnityEngine;

namespace RisingKit
{
    public struct HitInfo
    {
        public float damage;
        public Vector3 point;
        public Vector3 direction;   // world direction the victim is pushed
        public float knockback;     // horizontal speed
        public float launch;        // vertical speed (launcher)
        public bool heavy;          // breaks enemy armor / telegraph
        public GameObject attacker;
    }

    /// <summary>Implemented by enemies that telegraph an attack, so the player can parry it.</summary>
    public interface IThreat
    {
        Transform ThreatTransform { get; }
        bool IsThreatening(out float timeToImpact);
        void OnParried(GameObject by);
    }

    /// <summary>Implemented by enemies that can be finished with a Blade Mode cut.</summary>
    public interface IZandatsuTarget
    {
        bool ZandatsuReady { get; }
        Vector3 WeakPoint { get; }
        void OnZandatsu(Plane cutPlane, GameObject by);
    }

    public class Health : MonoBehaviour
    {
        public static readonly List<Health> Enemies = new List<Health>();

        public bool isEnemy;
        public float maxHealth = 100f;
        /// <summary>Normal damage can't take health below this (enemies wait for a Zandatsu finisher).</summary>
        public float floorHealth;
        public float current;

        float invulnUntil;
        Collider col;

        public event Action<HitInfo> Damaged;
        public event Action Died;

        public bool Dead => current <= 0f;
        public bool Invulnerable => Time.time < invulnUntil;
        public float Normalized => maxHealth > 0f ? Mathf.Clamp01(current / maxHealth) : 0f;

        public Bounds Bounds
        {
            get
            {
                if (col == null) col = GetComponentInChildren<Collider>();
                return col != null ? col.bounds : new Bounds(transform.position + Vector3.up, Vector3.one);
            }
        }

        public Vector3 Center => Bounds.center;

        void Awake()
        {
            current = maxHealth;
            col = GetComponentInChildren<Collider>();
        }

        void OnEnable()
        {
            if (isEnemy && !Enemies.Contains(this)) Enemies.Add(this);
        }

        void Start()
        {
            // isEnemy may have been set right after AddComponent at runtime.
            if (isEnemy && !Enemies.Contains(this)) Enemies.Add(this);
        }

        void OnDisable() => Enemies.Remove(this);

        public void GrantInvulnerability(float seconds) => invulnUntil = Mathf.Max(invulnUntil, Time.time + seconds);

        /// <returns>true if the hit connected.</returns>
        public bool TakeHit(HitInfo hit)
        {
            if (Dead || Invulnerable) return false;
            current = Mathf.Max(floorHealth, current - hit.damage);
            Damaged?.Invoke(hit);
            if (current <= 0f) Died?.Invoke();
            return true;
        }

        public void Heal(float amount) => current = Mathf.Min(maxHealth, current + amount);

        public void Kill()
        {
            if (Dead) return;
            current = 0f;
            Died?.Invoke();
        }

        public void Revive()
        {
            current = maxHealth;
            invulnUntil = 0f;
        }
    }
}
