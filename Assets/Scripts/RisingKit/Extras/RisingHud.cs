using UnityEngine;
using UnityEngine.InputSystem;

namespace RisingKit
{
    /// <summary>Quick IMGUI debug HUD: health, blade energy, combo counter, zandatsu markers, control cheat-sheet (F1).</summary>
    public class RisingHud : MonoBehaviour
    {
        public bool showHelp = true;

        RaidenMotor motor;
        RaidenCombat combat;
        BladeMode blade;
        TargetLock targetLock;
        Health health;
        GUIStyle label, big, center;

        void Awake()
        {
            motor = GetComponent<RaidenMotor>();
            combat = GetComponent<RaidenCombat>();
            blade = GetComponent<BladeMode>();
            targetLock = GetComponent<TargetLock>();
            health = GetComponent<Health>();
        }

        void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame) showHelp = !showHelp;
        }

        void OnGUI()
        {
            float s = Screen.height / 1080f;
            if (label == null)
            {
                label = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
                big = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter };
                center = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter };
            }
            label.fontSize = Mathf.RoundToInt(20 * s);
            big.fontSize = Mathf.RoundToInt(56 * s);
            center.fontSize = Mathf.RoundToInt(18 * s);

            // bars
            Bar(new Rect(30 * s, 30 * s, 420 * s, 22 * s), health.Normalized, new Color(0.35f, 0.9f, 0.3f));
            Bar(new Rect(30 * s, 58 * s, 420 * s, 12 * s), blade.EnergyNormalized, blade.Active ? new Color(1f, 0.3f, 0.3f) : new Color(0.3f, 0.85f, 1f));

            // state line
            string state = blade.Active ? "BLADE MODE" :
                           motor.IsVaulting ? "VAULT" :
                           motor.IsDodging ? "DODGE" :
                           combat.IsAttacking ? combat.Current.name :
                           motor.IsNinjaRunning ? "NINJA RUN" :
                           motor.IsGrounded ? "" : "AIR";
            GUI.Label(new Rect(30 * s, 76 * s, 500 * s, 30 * s), state, label);

            if (combat.ComboCount > 1)
                GUI.Label(new Rect(Screen.width - 330 * s, 30 * s, 300 * s, 40 * s), combat.ComboCount + " HITS", label);

            // banners
            if (Time.unscaledTime - blade.LastZandatsuTime < 1.2f)
                Banner("ZANDATSU", new Color(1f, 0.25f, 0.2f), s);
            else if (Time.unscaledTime - combat.LastParryTime < 0.9f)
                Banner("PARRY", new Color(0.5f, 0.9f, 1f), s);

            Camera cam = Camera.main;
            if (cam != null) DrawLockOn(cam, s);

            // zandatsu-ready markers
            if (cam != null)
            {
                var list = Health.Enemies;
                for (int i = 0; i < list.Count; i++)
                {
                    Health h = list[i];
                    if (h == null || h.Dead || !h.TryGetComponent(out IZandatsuTarget z) || !z.ZandatsuReady) continue;
                    Vector3 sp = cam.WorldToScreenPoint(z.WeakPoint);
                    if (sp.z <= 0f) continue;
                    float y = Screen.height - sp.y;
                    var old = GUI.color;
                    GUI.color = new Color(1f, 0.15f, 0.1f, 0.9f);
                    GUI.DrawTexture(new Rect(sp.x - 9 * s, y - 9 * s, 18 * s, 18 * s), Texture2D.whiteTexture);
                    GUI.color = old;
                    GUI.Label(new Rect(sp.x - 80 * s, y - 40 * s, 160 * s, 24 * s), blade.Active ? "CUT HERE" : "Hold Q: ZANDATSU", center);
                }
            }

            if (showHelp)
            {
                float w = Mathf.Min(Screen.width - 60 * s, 1250 * s);
                var r = new Rect(30 * s, Screen.height - 190 * s, w, 170 * s);
                GUI.Label(r,
                    "WASD move   Mouse look   Space jump (x2)   Shift (hold) Ninja Run - auto-vaults obstacles\n" +
                    "LMB light x4   RMB heavy   Ctrl dodge   F1 hide help\n" +
                    "Tab lock-on (no target = recenter camera). Switch target: wheel / Left-Right arrows / mouse flick\n" +
                    "Launcher: LMB then RMB, jump, LMB x3 / RMB plunge     Parry: push toward enemy + LMB as its strike lands\n" +
                    "Q (hold) Blade Mode: mouse sets cut angle, LMB cuts. Cut a glowing enemy's red weak point = Zandatsu\n" +
                    "Esc frees the mouse, click to recapture", center);
            }
        }

        /// <summary>Rotating bracket reticle + health bar on the locked enemy, small dots on other lockable ones.</summary>
        void DrawLockOn(Camera cam, float s)
        {
            if (targetLock == null) return;
            Health locked = targetLock.Current;
            var old = GUI.color;

            if (locked == null)
            {
                var list = Health.Enemies;
                for (int i = 0; i < list.Count; i++)
                {
                    Health h = list[i];
                    if (h == null || h.Dead || !h.isActiveAndEnabled) continue;
                    if (Vector3.Distance(h.transform.position, transform.position) > targetLock.lockRange) continue;
                    Vector3 p = cam.WorldToScreenPoint(h.Center);
                    if (p.z <= 0f) continue;
                    GUI.color = new Color(1f, 1f, 1f, 0.55f);
                    GUI.DrawTexture(new Rect(p.x - 3 * s, Screen.height - p.y - 3 * s, 6 * s, 6 * s), Texture2D.whiteTexture);
                }
                GUI.color = old;
                return;
            }

            Vector3 sp = cam.WorldToScreenPoint(locked.Center);
            if (sp.z <= 0f) return;
            var c = new Vector2(sp.x, Screen.height - sp.y);
            float size = 64f * s, len = 22f * s, th = 4f * s;
            bool ready = locked.TryGetComponent(out IZandatsuTarget z) && z.ZandatsuReady;
            GUI.color = ready ? new Color(1f, 0.2f, 0.15f) : new Color(1f, 0.85f, 0.25f);

            Matrix4x4 m = GUI.matrix;
            GUIUtility.RotateAroundPivot(45f + Mathf.Sin(Time.unscaledTime * 3f) * 6f, c);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    float cx = c.x + sx * size, cy = c.y + sy * size;
                    GUI.DrawTexture(new Rect(sx > 0 ? cx - len : cx, sy > 0 ? cy - th : cy, len, th), Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(sx > 0 ? cx - th : cx, sy > 0 ? cy - len : cy, th, len), Texture2D.whiteTexture);
                }
            }
            GUI.matrix = m;
            GUI.color = old;

            Bar(new Rect(c.x - 55 * s, c.y + size * 1.45f, 110 * s, 10 * s), locked.Normalized, new Color(1f, 0.3f, 0.25f));
        }

        static void Bar(Rect r, float k, Color c)
        {
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = c;
            GUI.DrawTexture(new Rect(r.x + 2, r.y + 2, (r.width - 4) * Mathf.Clamp01(k), r.height - 4), Texture2D.whiteTexture);
            GUI.color = old;
        }

        void Banner(string text, Color c, float s)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.Label(new Rect(0, Screen.height * 0.18f, Screen.width, 90 * s), text, big);
            GUI.color = old;
        }
    }
}

// RisingKit
