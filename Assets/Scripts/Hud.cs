using System.Collections.Generic;
using UnityEngine;

/// Game HUD (IMGUI, like the rest of the game's overlays): player HP + Focus, boss bar, enemy bars over heads,
/// wave banners and GAME OVER. Bars juice: a white "damage trail" that holds then drains, shake + flash on loss,
/// low-HP pulse. Created by PlayerMovement if the scene has none. Font: Resources/Fonts/BebasNeue-Regular (OFL).
public class Hud : MonoBehaviour
{
    public string bossTitle = "IRON WARDEN";

    static Font font;
    public static Font Font => font ? font : font = Resources.Load<Font>("Fonts/BebasNeue-Regular");

    static readonly Dictionary<int, GUIStyle> styles = new Dictionary<int, GUIStyle>();
    static Texture2D vignette;

    PlayerMovement player;
    ArcaneFocus focus;
    EnemySpawner spawner;
    BossBrain boss;
    readonly List<EnemyFollow> enemies = new List<EnemyFollow>();
    float refreshIn;

    // smoothed bar state
    class Bar { public float shown = 1f, trail = 1f, holdUntil, flashUntil, shakeUntil; }
    readonly Bar hp = new Bar(), bossBar = new Bar();
    readonly Dictionary<EnemyFollow, Bar> enemyBars = new Dictionary<EnemyFollow, Bar>();
    float bossShownAt = -1f;

    int lastWave = -1; bool lastClear;
    string banner, bannerSub; Color bannerColor; float bannerAt = -10f;
    float deadAt = -1f;

    void Update()
    {
        float now = Time.unscaledTime;
        if ((refreshIn -= Time.unscaledDeltaTime) <= 0f)
        {
            refreshIn = 0.25f;
            if (!player) { player = FindAnyObjectByType<PlayerMovement>(); focus = player ? player.GetComponent<ArcaneFocus>() : null; }
            if (!spawner) spawner = FindAnyObjectByType<EnemySpawner>();
            if (!boss) { boss = FindAnyObjectByType<BossBrain>(); if (boss) bossShownAt = now; }
            enemies.Clear();
            foreach (var e in FindObjectsByType<EnemyFollow>(FindObjectsSortMode.None)) if (!e.GetComponent<BossBrain>()) enemies.Add(e);
        }

        if (player)
        {
            Track(hp, (float)player.Hp / Mathf.Max(1, player.maxHp), now);
            if (player.Dead && deadAt < 0f) deadAt = now;
        }
        if (boss && boss.Cycle != null) Track(bossBar, BossRatio(boss.Cycle), now);
        foreach (var e in enemies)
        {
            if (!e) continue;
            if (!enemyBars.TryGetValue(e, out var b)) enemyBars[e] = b = new Bar();
            Track(b, e.HpRatio, now);
        }

        if (spawner && spawner.Waves != null)
        {
            var w = spawner.Waves;
            if (w.AllClear && !lastClear) Banner("ALL CLEAR", "THE ARENA IS YOURS", new Color(1f, 0.82f, 0.3f));
            else if (!w.AllClear && w.Wave != lastWave)
                Banner(w.IsBoss ? "BOSS WAVE" : $"WAVE {w.Wave}", $"{w.Wave} / {w.Total}", w.IsBoss ? new Color(1f, 0.2f, 0.15f) : Color.white);
            lastWave = w.Wave; lastClear = w.AllClear;
        }
    }

    // the boss "HP" is its downs: each down is one stagger meter's worth
    public static float BossRatio(BossCycle c)
    {
        float total = c.downsToKill * c.damageToDown;
        float left = (c.downsToKill - c.DownHits) * c.damageToDown - Mathf.Min(c.Meter, c.damageToDown);
        return Mathf.Clamp01(left / total);
    }

    // shown snaps to the value; on a loss the trail holds 0.45 s then drains, the bar flashes and shakes
    static void Track(Bar b, float v, float now)
    {
        if (v < b.shown - 0.0001f) { b.flashUntil = now + 0.12f; b.shakeUntil = now + 0.3f; b.holdUntil = now + 0.45f; }
        b.shown = v;
        if (b.trail < v) b.trail = v;
        else if (now > b.holdUntil) b.trail = Mathf.MoveTowards(b.trail, v, Time.unscaledDeltaTime * 0.8f);
    }

    void Banner(string text, string sub, Color c) { banner = text; bannerSub = sub; bannerColor = c; bannerAt = Time.unscaledTime; }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        float now = Time.unscaledTime;
        if (player) DrawPlayer(now);
        if (boss && boss.Cycle != null && !boss.Cycle.Dead) DrawBoss(now);
        DrawEnemies(now);
        DrawWaves(now);
        if (deadAt >= 0f) DrawGameOver(now - deadAt);
    }

    void DrawPlayer(float now)
    {
        float r = hp.shown;
        // low HP: red edges breathe
        if (r < 0.3f && !player.Dead)
        {
            float pulse = 0.35f + 0.25f * Mathf.Sin(now * 6f);
            GUI.color = new Color(0.7f, 0f, 0f, pulse * (1f - r / 0.3f) + 0.15f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Vignette());
            GUI.color = Color.white;
        }

        Vector2 o = Shake(hp, now, 7f);
        float x = 32 + o.x, y = Screen.height - 96 + o.y, w = 380;
        Text(new Rect(x, y - 34, 200, 34), "HP", 30, Color.white, TextAnchor.LowerLeft);
        Text(new Rect(x + 44, y - 30, 200, 30), $"{player.Hp} / {player.maxHp}", 22, new Color(1f, 1f, 1f, 0.75f), TextAnchor.LowerLeft);
        Color low = Color.Lerp(new Color(0.85f, 0.05f, 0.08f), new Color(1f, 0.35f, 0.3f), 0.5f + 0.5f * Mathf.Sin(now * 8f));
        DrawBar(new Rect(x, y, w, 22), hp, r < 0.3f ? low : new Color(0.78f, 0.06f, 0.1f), now);

        if (focus)
        {
            float m = focus.Mana / Mathf.Max(1f, focus.maxMana);
            bool full = m >= 0.999f;
            Color c = new Color(0.45f, 0.35f, 1f);
            if (full) c = Color.Lerp(c, new Color(0.8f, 0.75f, 1f), 0.5f + 0.5f * Mathf.Sin(now * 5f));
            Rect fr = new Rect(x, y + 30, w * 0.7f, 9);
            Rect(new Rect(fr.x - 2, fr.y - 2, fr.width + 4, fr.height + 4), new Color(0f, 0f, 0f, 0.7f));
            Rect(new Rect(fr.x, fr.y, fr.width * m, fr.height), c);
            Text(new Rect(fr.xMax + 8, fr.y - 8, 200, 24), full ? "FOCUS READY  [Q]" : "FOCUS", 18, full ? c : new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleLeft);
        }
    }

    void DrawBoss(float now)
    {
        float k = Mathf.Clamp01((now - bossShownAt) / 0.6f);
        float ease = 1f - Mathf.Pow(1f - k, 3f);   // slides down from above the screen
        Vector2 o = Shake(bossBar, now, 5f);
        float w = Mathf.Min(680f, Screen.width - 80f), x = (Screen.width - w) / 2f + o.x, y = Mathf.Lerp(-80f, 52f, ease) + o.y;
        var c = boss.Cycle;

        Text(new Rect(x, y - 38, w, 36), bossTitle, 34, new Color(1f, 0.9f, 0.85f), TextAnchor.LowerLeft);
        Text(new Rect(x, y - 34, w, 30), $"PHASE {boss.Phase}", 22, boss.Phase == 2 ? new Color(1f, 0.55f, 0.2f) : new Color(1f, 1f, 1f, 0.7f), TextAnchor.LowerRight);
        DrawBar(new Rect(x, y, w, 18), bossBar, new Color(0.6f, 0.03f, 0.06f), now);

        // stagger meter: fills toward the next down; flashes while the boss is down
        float s = c.IsDown ? 1f : (float)c.Meter / c.damageToDown;
        Color sc = c.IsDown ? Color.Lerp(Color.white, new Color(1f, 0.6f, 0.2f), Mathf.PingPong(now * 6f, 1f)) : new Color(1f, 0.75f, 0.35f);
        Rect(new Rect(x, y + 22, w, 6), new Color(0f, 0f, 0f, 0.7f));
        Rect(new Rect(x, y + 22, w * s, 6), sc);
        if (c.IsDown) Text(new Rect(x, y + 30, w, 30), c.IsFinalDown ? "BROKEN - FINISH IT" : "BROKEN", 24, sc, TextAnchor.UpperCenter);

        // down pips: one diamond per down still needed
        for (int i = 0; i < c.downsToKill; i++)
            Diamond(new Vector2(x + w - 10 - i * 22, y + 44), 7f, i >= c.DownHits ? new Color(0.9f, 0.1f, 0.1f) : new Color(0.25f, 0.25f, 0.25f, 0.8f));
    }

    void DrawEnemies(float now)
    {
        var cam = Camera.main;
        if (!cam) return;
        foreach (var e in enemies)
        {
            if (!e || !enemyBars.TryGetValue(e, out var b)) continue;
            bool stunned = e.IsStunned;
            if (b.shown >= 0.999f && b.trail >= 0.999f && !stunned) continue;   // untouched enemies stay clean
            Vector3 p = cam.WorldToScreenPoint(e.transform.position + Vector3.up * 2.4f * e.transform.localScale.y);
            if (p.z < 0f || p.z > 35f) continue;
            float w = Mathf.Lerp(90f, 50f, p.z / 35f);
            Vector2 o = Shake(b, now, 3f);
            var r = new Rect(p.x - w / 2f + o.x, Screen.height - p.y + o.y, w, 7);
            Color fill = stunned ? Color.Lerp(Color.white, new Color(1f, 0.8f, 0.3f), Mathf.PingPong(now * 5f, 1f)) : new Color(0.85f, 0.08f, 0.1f);
            DrawBar(r, b, fill, now, 1f);
            if (stunned) Text(new Rect(r.x - 40, r.y - 26, r.width + 80, 24), "STUNNED", 18, fill, TextAnchor.LowerCenter);
        }
    }

    void DrawWaves(float now)
    {
        if (spawner && spawner.Waves != null && !spawner.Waves.AllClear)
        {
            var wv = spawner.Waves;
            Text(new Rect(32, 22, 400, 34), wv.IsBoss ? "BOSS WAVE" : $"WAVE {wv.Wave} / {wv.Total}", 28, Color.white, TextAnchor.UpperLeft);
            Text(new Rect(32, 52, 400, 26), $"ENEMIES  {spawner.AliveCount + wv.ToSpawn}", 20, new Color(1f, 1f, 1f, 0.65f), TextAnchor.UpperLeft);
        }

        float t = now - bannerAt;
        if (banner == null || t > 2.2f) return;
        float a = t < 0.25f ? t / 0.25f : t > 1.7f ? 1f - (t - 1.7f) / 0.5f : 1f;
        float k = Mathf.Clamp01(t / 0.25f);
        float scale = Mathf.Lerp(2.2f, 1f, 1f - Mathf.Pow(1f - k, 3f));   // slams in big, settles
        float cy = Screen.height * 0.32f;
        float lw = Screen.width * 0.5f * Mathf.Clamp01(t / 0.35f);         // a slash line sweeps out under it
        Rect(new Rect(Screen.width / 2f - lw / 2f, cy + 36, lw, 3), new Color(bannerColor.r, bannerColor.g, bannerColor.b, 0.8f * a));
        var m = GUI.matrix;
        GUIUtility.ScaleAroundPivot(Vector2.one * scale, new Vector2(Screen.width / 2f, cy));
        Text(new Rect(0, cy - 50, Screen.width, 90), banner, 84, new Color(bannerColor.r, bannerColor.g, bannerColor.b, a), TextAnchor.MiddleCenter, 3);
        GUI.matrix = m;
        Text(new Rect(0, cy + 42, Screen.width, 34), bannerSub, 26, new Color(1f, 1f, 1f, 0.75f * a), TextAnchor.UpperCenter);
    }

    void DrawGameOver(float t)
    {
        Rect(new Rect(0, 0, Screen.width, Screen.height), new Color(0.05f, 0f, 0f, Mathf.Clamp01(t / 1.2f) * 0.75f));
        float k = Mathf.Clamp01((t - 0.4f) / 0.3f);
        if (k <= 0f) return;
        float cy = Screen.height * 0.42f;
        var m = GUI.matrix;
        GUIUtility.ScaleAroundPivot(Vector2.one * Mathf.Lerp(1.8f, 1f, 1f - Mathf.Pow(1f - k, 3f)), new Vector2(Screen.width / 2f, cy));
        Text(new Rect(0, cy - 60, Screen.width, 120), "GAME OVER", 120, new Color(0.9f, 0.08f, 0.08f, k), TextAnchor.MiddleCenter, 4);
        GUI.matrix = m;
        if (t > 1.2f && Mathf.PingPong(Time.unscaledTime, 1f) > 0.3f)
            Text(new Rect(0, cy + 70, Screen.width, 40), "PRESS  R  /  A  TO  RETRY", 30, Color.white, TextAnchor.UpperCenter);
    }

    // ---------------- drawing helpers ----------------

    static Vector2 Shake(Bar b, float now, float px)
    {
        if (now >= b.shakeUntil) return Vector2.zero;
        return Random.insideUnitCircle * px * ((b.shakeUntil - now) / 0.3f);
    }

    // frame, dark back, pale trail, fill, top shine, white flash on loss
    static void DrawBar(Rect r, Bar b, Color fill, float now, float border = 2f)
    {
        Rect(new Rect(r.x - border, r.y - border, r.width + border * 2, r.height + border * 2), new Color(0f, 0f, 0f, 0.8f));
        Rect(r, new Color(0.12f, 0.02f, 0.03f, 0.9f));
        Rect(new Rect(r.x, r.y, r.width * b.trail, r.height), new Color(1f, 0.92f, 0.85f, 0.9f));
        Rect(new Rect(r.x, r.y, r.width * b.shown, r.height), fill);
        Rect(new Rect(r.x, r.y, r.width * b.shown, Mathf.Max(1f, r.height * 0.3f)), new Color(1f, 1f, 1f, 0.22f));
        if (now < b.flashUntil) Rect(r, new Color(1f, 1f, 1f, (b.flashUntil - now) / 0.12f * 0.6f));
    }

    static void Rect(Rect r, Color c)
    {
        var old = GUI.color; GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = old;
    }

    static void Diamond(Vector2 c, float s, Color col)
    {
        var m = GUI.matrix;
        GUIUtility.RotateAroundPivot(45f, c);
        Rect(new Rect(c.x - s - 1.5f, c.y - s - 1.5f, s * 2 + 3, s * 2 + 3), new Color(0f, 0f, 0f, 0.8f));
        Rect(new Rect(c.x - s, c.y - s, s * 2, s * 2), col);
        GUI.matrix = m;
    }

    static GUIStyle Style(int size, TextAnchor a)
    {
        int key = size * 16 + (int)a;
        if (!styles.TryGetValue(key, out var s) || s == null)
            styles[key] = s = new GUIStyle { font = Font, fontSize = size, alignment = a, clipping = TextClipping.Overflow };
        return s;
    }

    /// Text with a black outline and drop shadow, in the HUD font. Others use it too (ArcaneFocus).
    public static void Text(Rect r, string text, int size, Color c, TextAnchor a = TextAnchor.MiddleCenter, float outline = 2f)
    {
        var s = Style(size, a);
        s.normal.textColor = new Color(0f, 0f, 0f, c.a * 0.6f);
        GUI.Label(new Rect(r.x + outline * 1.5f, r.y + outline * 2f, r.width, r.height), text, s);   // shadow
        s.normal.textColor = new Color(0f, 0f, 0f, c.a);
        for (int i = 0; i < 8; i++)
        {
            float ang = i * Mathf.PI / 4f;
            GUI.Label(new Rect(r.x + Mathf.Cos(ang) * outline, r.y + Mathf.Sin(ang) * outline, r.width, r.height), text, s);
        }
        s.normal.textColor = c;
        GUI.Label(r, text, s);
    }

    static Texture2D Vignette()
    {
        if (vignette) return vignette;
        const int n = 64;
        vignette = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = new Vector2(x - n / 2f + 0.5f, y - n / 2f + 0.5f).magnitude / (n / 2f);
                vignette.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, (d - 0.55f) / 0.5f)));
            }
        vignette.Apply();
        return vignette;
    }
}
