using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// Game HUD (IMGUI, like the rest of the game's overlays): cockpit panel (armor, energy, cooldowns), combo,
/// boss bar, enemy bars over heads, wave banners, and the menu screens (title, pause, victory, defeat) in one style.
/// Bars juice: a white "damage trail" that holds then drains, shake + flash on loss, low-HP pulse.
/// Created by PlayerMovement if the scene has none. Font: Resources/Fonts/BebasNeue-Regular (OFL, Latin only:
/// it has no Thai glyphs, so any Thai text needs a Thai font such as Noto Sans Thai first).
public class Hud : MonoBehaviour
{
    public string bossTitle = "IRON WARDEN";

    /// True while a menu has frozen the game (pause, victory). Juice leaves Time.timeScale alone then.
    public static bool Paused { get; private set; }
    /// The title screen's scene (MainMenu.cs). Pause / victory / defeat offer MAIN MENU when it is in the build.
    public const string MenuScene = "MainMenu";

    // statics survive Play-mode restarts when domain reload is off: start each Play clean
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Paused = false; AudioListener.pause = false; }

    enum Mode { Play, Pause, Victory, Defeat }
    Mode mode;
    float modeAt, savedScale = 1f, clearAt = -1f;
    int sel;
    public static readonly Color Cyan = new Color(0.35f, 0.9f, 1f), Amber = new Color(1f, 0.7f, 0.2f), Alert = new Color(1f, 0.18f, 0.12f);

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
            // the boss's wreck must be cut or blown apart first: the victory screen freezes time
            if (w.AllClear && clearAt < 0f && !FindAnyObjectByType<MechWreck>()) clearAt = now;
        }

        // --- screens ---
        if (mode == Mode.Play)
        {
            if (deadAt >= 0f && now - deadAt > 1.2f) SetMode(Mode.Defeat);                  // after the death slow-mo
            else if (clearAt >= 0f && now - clearAt > 2.4f && !player.Dead) Freeze(Mode.Victory);   // after the ALL CLEAR banner
            else if (PausePressed() && player && !player.Dead) { Freeze(Mode.Pause); Sfx.PlayUI("ui_confirm"); }
            return;
        }
        if (mode == Mode.Pause && PausePressed()) { Resume(); Sfx.PlayUI("ui_click"); return; }
        var items = Items;
        int pick = MenuNav(items, ref sel, modeAt);
        if (pick >= 0) Choose(items[pick]);
    }

    // ---------------- screens ----------------

    static bool HasMenuScene => Application.CanStreamedLevelBeLoaded(MenuScene);

    string[] Items => mode switch
    {
        Mode.Pause => HasMenuScene ? new[] { "RESUME", "RESTART", "MAIN MENU" } : new[] { "RESUME", "RESTART", "QUIT" },
        Mode.Victory => new[] { "PLAY AGAIN", HasMenuScene ? "MAIN MENU" : "QUIT" },
        Mode.Defeat => new[] { "RETRY", HasMenuScene ? "MAIN MENU" : "QUIT" },
        _ => new string[0],
    };

    static bool PausePressed()
    {
        var kb = Keyboard.current; var gp = Gamepad.current;
        return (kb != null && kb.escapeKey.wasPressedThisFrame) || (gp != null && gp.startButton.wasPressedThisFrame);
    }

    void SetMode(Mode m) { mode = m; modeAt = Time.unscaledTime; sel = 0; }

    /// Stops the world under a menu: time, audio, and the player's input (focus too, so Q / clicks do nothing).
    void Freeze(Mode m)
    {
        SetMode(m);
        if (Paused) return;
        Paused = true;
        savedScale = Time.timeScale;   // may be Focus or slow-mo time: given back on Resume
        Time.timeScale = 0f;
        AudioListener.pause = true;     // PlayUI sounds ignore this
        if (player) player.enabled = false;
        if (focus) focus.enabled = false;
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
    }

    void Resume()
    {
        SetMode(Mode.Play);
        Paused = false;
        Time.timeScale = savedScale;
        AudioListener.pause = false;
        if (player) player.enabled = true;
        if (focus) focus.enabled = true;
        Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
    }

    static void Restart() => Load(UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);

    /// Leaves the current scene with time and audio running again (a menu may have frozen them).
    /// scene: a name or an Assets/... path. In the Editor a scene missing from the build list still loads by path.
    public static void Load(string scene)
    {
        Paused = false; AudioListener.pause = false;
        Time.timeScale = 1f; Time.fixedDeltaTime = 0.02f;
#if UNITY_EDITOR
        if (!Application.CanStreamedLevelBeLoaded(scene) && scene.EndsWith(".unity"))
        {
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene,
                new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Single));
            return;
        }
#endif
        if (Application.CanStreamedLevelBeLoaded(scene)) UnityEngine.SceneManagement.SceneManager.LoadScene(scene);
        else Debug.LogError($"[Hud] scene '{scene}' is not in the build's scene list (File > Build Profiles)");
    }

    public static void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    void Choose(string item)
    {
        Sfx.PlayUI("ui_confirm");
        switch (item)
        {
            case "RESUME": Resume(); break;
            case "RESTART": case "RETRY": case "PLAY AGAIN": Restart(); break;
            case "MAIN MENU": Load(MenuScene); break;
            case "QUIT": Quit(); break;
        }
    }

    /// Menu navigation shared with MainMenu: keyboard (W/S, arrows, Enter/Space), gamepad (d-pad/stick, A)
    /// and mouse (hover + click). Moves sel; returns the chosen item's index, or -1. Plays the UI sounds.
    public static int MenuNav(string[] items, ref int sel, float shownAt)
    {
        if (Time.unscaledTime - shownAt < 0.4f) return -1;   // let the screen slam in; also eats the press that opened it
        var kb = Keyboard.current; var gp = Gamepad.current; var ms = Mouse.current;
        int move = 0;
        if (kb != null) move += (kb.sKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame ? 1 : 0) - (kb.wKey.wasPressedThisFrame || kb.upArrowKey.wasPressedThisFrame ? 1 : 0);
        if (gp != null) move += (gp.dpad.down.wasPressedThisFrame || gp.leftStick.down.wasPressedThisFrame ? 1 : 0) - (gp.dpad.up.wasPressedThisFrame || gp.leftStick.up.wasPressedThisFrame ? 1 : 0);
        if (move != 0) { sel = (sel + move + items.Length) % items.Length; Sfx.PlayUI("ui_click"); }
        if (ms != null)
        {
            Vector2 p = ms.position.ReadValue(); p.y = Screen.height - p.y;   // IMGUI is top-down
            for (int i = 0; i < items.Length; i++)
                if (ItemRect(i).Contains(p))
                {
                    if (sel != i) { sel = i; Sfx.PlayUI("ui_click", 0.6f); }
                    if (ms.leftButton.wasPressedThisFrame) return i;
                }
        }
        bool ok = (kb != null && (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)) || (gp != null && gp.buttonSouth.wasPressedThisFrame);
        return ok ? sel : -1;
    }

    public static Rect ItemRect(int i) => new Rect(Screen.width / 2f - 170f, Screen.height * 0.52f + i * 60f, 340f, 48f);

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
        DrawFrame();
        if (player) { DrawPlayer(now); DrawCooldowns(); }
        DrawCombo();
        if (boss && boss.Cycle != null && !boss.Cycle.Dead) DrawBoss(now);
        DrawEnemies(now);
        DrawWaves(now);
        if (mode == Mode.Play && deadAt >= 0f) Rect(new Rect(0, 0, Screen.width, Screen.height), new Color(0.05f, 0f, 0f, Mathf.Clamp01((now - deadAt) / 1.2f) * 0.6f));
        if (mode == Mode.Pause) DrawMenu(now - modeAt, "PAUSED", "SYSTEMS ON STANDBY", Cyan, 0.6f, Items, sel);
        if (mode == Mode.Victory) DrawMenu(now - modeAt, "MISSION COMPLETE", "ALL HOSTILES DESTROYED", Amber, 0.6f, Items, sel);
        if (mode == Mode.Defeat) DrawMenu(now - modeAt, "SYSTEM FAILURE", "ARMOR DEPLETED  -  PRESS  R  TO RETRY", Alert, 0.75f, Items, sel);
    }

    // cockpit glass: thin brackets in the screen corners
    static void DrawFrame()
    {
        const float m = 14f;
        Brackets(new Rect(m, m, Screen.width - m * 2, Screen.height - m * 2), new Color(Cyan.r, Cyan.g, Cyan.b, 0.25f), 46f, 2f);
    }

    // one style for every menu (MainMenu uses it too): dark glass, bracketed panel, big title slamming in, a list of items
    public static void DrawMenu(float t, string title, string sub, Color accent, float dim, string[] items, int sel)
    {
        Rect(new Rect(0, 0, Screen.width, Screen.height), new Color(0.01f, 0.02f, 0.04f, Mathf.Clamp01(t / 0.3f) * dim));
        // scanlines
        for (float y = 0; y < Screen.height; y += 4f) Rect(new Rect(0, y, Screen.width, 1), new Color(accent.r, accent.g, accent.b, 0.03f));

        float k = Mathf.Clamp01(t / 0.3f), ease = 1f - Mathf.Pow(1f - k, 3f);
        float cy = Screen.height * 0.3f;
        var panel = new Rect(Screen.width / 2f - 300f, cy - 90f, 600f, ItemRect(items.Length - 1).yMax - cy + 130f);
        Rect(panel, new Color(0.02f, 0.05f, 0.08f, 0.75f * k));
        Brackets(panel, new Color(accent.r, accent.g, accent.b, k), 34f, 3f);
        Rect(new Rect(panel.x, panel.y, panel.width * ease, 3f), new Color(accent.r, accent.g, accent.b, 0.9f * k));   // header line sweeps in

        var m = GUI.matrix;
        GUIUtility.ScaleAroundPivot(Vector2.one * Mathf.Lerp(1.8f, 1f, ease), new Vector2(Screen.width / 2f, cy));
        Text(new Rect(0, cy - 50, Screen.width, 100), title, 92, new Color(accent.r, accent.g, accent.b, k), TextAnchor.MiddleCenter, 3);
        GUI.matrix = m;
        Text(new Rect(0, cy + 44, Screen.width, 30), sub, 24, new Color(1f, 1f, 1f, 0.7f * k), TextAnchor.UpperCenter);

        for (int i = 0; i < items.Length; i++)
        {
            var r = ItemRect(i);
            float a = Mathf.Clamp01((t - 0.15f - i * 0.06f) / 0.2f);   // items drop in one after another
            if (a <= 0f) continue;
            bool on = i == sel;
            Rect(r, on ? new Color(accent.r, accent.g, accent.b, 0.22f * a) : new Color(1f, 1f, 1f, 0.04f * a));
            if (on)
            {
                Rect(new Rect(r.x, r.y, 6f, r.height), new Color(accent.r, accent.g, accent.b, a));
                Brackets(r, new Color(accent.r, accent.g, accent.b, a), 12f, 2f);
            }
            Text(r, items[i], on ? 34 : 30, on ? new Color(1f, 1f, 1f, a) : new Color(1f, 1f, 1f, 0.55f * a));
        }
        Text(new Rect(0, panel.yMax + 12f, Screen.width, 26), "W / S  SELECT     ENTER  CONFIRM", 18, new Color(1f, 1f, 1f, 0.45f * k), TextAnchor.UpperCenter);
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

        // cockpit panel: armor (HP) on top, energy (Focus) under it, cooldown gauges at the bottom
        Vector2 o = Shake(hp, now, 7f);
        var panel = PanelRect(); panel.position += o;
        Rect(panel, new Color(0.02f, 0.05f, 0.08f, 0.55f));
        Brackets(panel, r < 0.3f ? Alert : Cyan, 18f, 2f);
        float x = panel.x + 16, y = panel.y + 10, w = panel.width - 32;

        Color armor = r < 0.3f ? Color.Lerp(Alert, new Color(1f, 0.5f, 0.4f), 0.5f + 0.5f * Mathf.Sin(now * 8f)) : r < 0.5f ? Amber : Cyan;
        Text(new Rect(x, y, 200, 26), "ARMOR", 24, armor, TextAnchor.UpperLeft);
        Text(new Rect(x, y, w, 26), $"{player.Hp} / {player.maxHp}", 22, new Color(1f, 1f, 1f, 0.8f), TextAnchor.UpperRight);
        var bar = new Rect(x, y + 30, w, 18);
        DrawBar(bar, hp, armor, now);
        for (int i = 1; i < 10; i++) Rect(new Rect(bar.x + bar.width * i / 10f - 1f, bar.y, 2f, bar.height), new Color(0f, 0f, 0f, 0.55f));   // armor plates

        if (focus)
        {
            float m = focus.Mana / Mathf.Max(1f, focus.maxMana);
            bool full = m >= 0.999f;
            Color c = full ? Color.Lerp(Amber, Color.white, 0.5f + 0.5f * Mathf.Sin(now * 5f)) : Amber;
            var fr = new Rect(x + 70, y + 58, w - 70, 8);
            Text(new Rect(x, y + 50, 70, 24), "ENERGY", 18, c, TextAnchor.MiddleLeft);
            Rect(new Rect(fr.x - 2, fr.y - 2, fr.width + 4, fr.height + 4), new Color(0f, 0f, 0f, 0.7f));
            Rect(new Rect(fr.x, fr.y, fr.width * m, fr.height), c);
            if (full) Text(new Rect(fr.x, fr.y - 26, fr.width, 22), "FOCUS READY  [Q]", 18, c, TextAnchor.LowerRight);
        }
    }

    static Rect PanelRect() => new Rect(24f, Screen.height - 160f, 440f, 136f);

    // DASH / HEAVY / PARRY: fill = recharge, bright with READY when usable
    void DrawCooldowns()
    {
        var p = PanelRect();
        float cw = (p.width - 32f - 16f) / 3f, y = p.y + 92f;
        DrawGauge(new Rect(p.x + 16f, y, cw, 30f), "DASH", player.DodgeReady);
        DrawGauge(new Rect(p.x + 24f + cw, y, cw, 30f), "HEAVY", player.HeavyReady);
        DrawGauge(new Rect(p.x + 32f + cw * 2f, y, cw, 30f), "PARRY", player.ParryReady);
    }

    static void DrawGauge(Rect r, string label, float v)
    {
        bool ready = v >= 0.999f;
        Rect(r, new Color(0f, 0f, 0f, 0.6f));
        Rect(new Rect(r.x, r.yMax - 4f, r.width * v, 4f), ready ? Cyan : new Color(Cyan.r, Cyan.g, Cyan.b, 0.45f));
        if (ready) Brackets(r, Cyan, 6f, 1.5f);
        Text(new Rect(r.x, r.y, r.width, r.height - 4f), label, 18, ready ? Color.white : new Color(1f, 1f, 1f, 0.35f));
    }

    // right side: hit count that pops on each hit and a bar that drains until the chain drops
    static void DrawCombo()
    {
        int n = Juice.Combo;
        if (n < 2) return;
        float a = Mathf.Clamp01(Juice.ComboLeft01 * 4f);   // fades in the last quarter of the window
        float heat = Mathf.Clamp01(n / 25f);
        Color c = Color.Lerp(Cyan, Alert, heat);
        var r = new Rect(Screen.width - 300f, Screen.height * 0.3f, 260f, 110f);
        Rect(r, new Color(0.02f, 0.05f, 0.08f, 0.45f * a));
        Brackets(r, new Color(c.r, c.g, c.b, a), 14f, 2f);
        Text(new Rect(r.x + 14f, r.y + 8f, r.width, 24f), "COMBO", 20, new Color(c.r, c.g, c.b, a), TextAnchor.UpperLeft);
        Text(new Rect(r.x, r.y + 18f, r.width - 16f, 70f), n.ToString(), Mathf.RoundToInt(64 * (1f + 0.3f * Juice.ComboPop)), new Color(1f, 1f, 1f, a), TextAnchor.MiddleRight, 3);
        Rect(new Rect(r.x + 14f, r.yMax - 14f, (r.width - 28f) * Juice.ComboLeft01, 4f), new Color(c.r, c.g, c.b, a));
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

    // ---------------- drawing helpers ----------------

    // HUD corner brackets: an L of length len in each corner of r
    static void Brackets(Rect r, Color c, float len, float t)
    {
        Rect(new Rect(r.x, r.y, len, t), c); Rect(new Rect(r.x, r.y, t, len), c);
        Rect(new Rect(r.xMax - len, r.y, len, t), c); Rect(new Rect(r.xMax - t, r.y, t, len), c);
        Rect(new Rect(r.x, r.yMax - t, len, t), c); Rect(new Rect(r.x, r.yMax - len, t, len), c);
        Rect(new Rect(r.xMax - len, r.yMax - t, len, t), c); Rect(new Rect(r.xMax - t, r.yMax - len, t, len), c);
    }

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
