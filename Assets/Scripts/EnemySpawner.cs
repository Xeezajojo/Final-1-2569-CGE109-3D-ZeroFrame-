using System.Collections.Generic;
using UnityEngine;

/// Spawns enemies on a ring around the Player, out of the camera's view, and removes the ones that fall far behind.
/// Add this component to any object in the scene.
/// shortcut: no pooling (enemies are Instantiated and Destroyed), and the placeholder is built like Tools > Create Enemy.
public class EnemySpawner : MonoBehaviour
{
    [Header("Ring")]
    public float minRadius = 22f;                 // keep outside LockOn.range (20) so new enemies are not locked at once
    public float maxRadius = 30f;
    public float despawnRadius = 45f;
    [Tooltip("Spawn points must be this far outside the screen. 0.15 = 15% of the screen size.")]
    [Range(0f, 0.5f)] public float screenMargin = 0.15f;
    public float minSpacing = 4f;                 // from other enemies
    public int placementTries = 12;
    public LayerMask groundMask = ~0;

    [Header("Pace")]
    public int maxAlive = 4;
    public float minInterval = 2f;
    public float maxInterval = 4f;
    public float firstDelay = 1.5f;

    [Header("Waves")]
    [Tooltip("Enemies per wave. The LAST entry is the boss wave (spawns that many bosses).")]
    public int[] waveCounts = { 3, 5, 8, 1 };
    [Tooltip("Seconds of rest between waves.")] public float wavePause = 4f;
    [Tooltip("Fraction of the player's max HP restored when a wave is cleared.")]
    [Range(0f, 1f)] public float waveHeal = 0.3f;

    [Header("Enemy")]
    [Tooltip("Empty = build the placeholder enemy (same layout as Tools > Create Enemy).")]
    public GameObject enemyPrefab;
    [Tooltip("Not empty = each normal enemy is a random pick from this list (enemyPrefab is ignored).")]
    public GameObject[] enemyPrefabs;

    [Header("Boss")]
    [Tooltip("Empty = placeholder enemy scaled up by bossScale.")]
    public GameObject bossPrefab;
    [Tooltip("Unused by BossBrain bosses: they die by damageToDown x downsToKill, not HP. Only a placeholder boss (no BossBrain) uses it.")] public int bossHp = 300;
    public float bossScale = 2f;

    [Header("Debug")]
    public bool showDebug = false;

    readonly List<EnemyFollow> alive = new List<EnemyFollow>();
    PlayerMovement player;
    Camera cam;
    float timer;
    Material placeholderMat;
    public WaveState Waves { get; private set; }   // read in tests / script eval
    public int AliveCount => alive.Count;

    void Start()
    {
        player = FindAnyObjectByType<PlayerMovement>();
        if (waveCounts == null || waveCounts.Length == 0) { Debug.LogWarning("[Spawner] waveCounts is empty", this); enabled = false; return; }
        Waves = new WaveState(waveCounts);
        NextWave(firstDelay);
    }

    void NextWave(float delay)
    {
        if (!Waves.Next()) { Debug.Log("[Spawner] ALL WAVES CLEAR", this); return; }
        timer = delay;
        Debug.Log($"[Spawner] Wave {Waves.Wave}/{Waves.Total}{(Waves.IsBoss ? " BOSS" : "")}: {Waves.ToSpawn} enemies", this);
    }

    /// Test helper: kills every living enemy so the wave can be cleared without fighting.
    public void KillAll() { foreach (var e in alive) if (e) e.Kill(); }

    void Update()
    {
        if (!player || Waves.AllClear || player.Dropping) return;   // waves wait for the player to land
        cam = Camera.main;
        alive.RemoveAll(e => !e); // killed enemies

        Vector3 center = player.transform.position;
        for (int i = alive.Count - 1; i >= 0; i--)
        {
            if (Vector3.Distance(alive[i].transform.position, center) > despawnRadius)
            {
                Destroy(alive[i].gameObject);
                alive.RemoveAt(i);
                Waves.Refund();
            }
        }

        if (Waves.Cleared(alive.Count)) { player.Heal(Mathf.RoundToInt(player.maxHp * waveHeal)); NextWave(wavePause); return; }

        timer -= Time.deltaTime;
        if (timer > 0f || !Waves.CanSpawn || alive.Count >= maxAlive) return;
        timer = Random.Range(minInterval, maxInterval);

        if (TryFindSpot(center, out Vector3 spot))
        {
            var e = Spawn(spot, Waves.IsBoss);
            if (e) { alive.Add(e); Waves.Spawned(); }
        }
    }

    bool TryFindSpot(Vector3 center, out Vector3 spot)
    {
        for (int i = 0; i < placementTries; i++)
        {
            float a = Random.value * Mathf.PI * 2f;
            float r = Random.Range(minRadius, maxRadius);
            Vector3 p = center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
            if (!Ground(p, out spot)) continue;
            if (OnScreen(spot) || TooClose(spot)) continue;
            if (Physics.CheckSphere(spot + Vector3.up, 0.5f, groundMask)) continue; // blocked by a wall or object
            return true;
        }
        spot = Vector3.zero;
        return false;
    }

    bool Ground(Vector3 p, out Vector3 spot)
    {
        if (Physics.Raycast(p + Vector3.up * 20f, Vector3.down, out RaycastHit hit, 40f, groundMask))
        {
            spot = hit.point;
            return true;
        }
        spot = p;
        return false;
    }

    // true = inside the screen (plus margin), so reject it. Behind the camera counts as out of view.
    bool OnScreen(Vector3 p)
    {
        if (!cam) return false;
        Vector3 v = cam.WorldToViewportPoint(p + Vector3.up);
        if (v.z <= 0f) return false;
        return v.x > -screenMargin && v.x < 1f + screenMargin && v.y > -screenMargin && v.y < 1f + screenMargin;
    }

    bool TooClose(Vector3 p)
    {
        foreach (var e in alive)
            if (e && (e.transform.position - p).sqrMagnitude < minSpacing * minSpacing) return true;
        return false;
    }

    EnemyFollow Spawn(Vector3 p, bool boss)
    {
        GameObject prefab = boss ? bossPrefab
            : enemyPrefabs != null && enemyPrefabs.Length > 0 ? enemyPrefabs[Random.Range(0, enemyPrefabs.Length)] : enemyPrefab;
        GameObject go = prefab ? Instantiate(prefab, p, Quaternion.identity) : BuildPlaceholder(p);
        Juice.Shockwave(p, boss ? 6f : 2.5f, boss ? new Color(0.9f, 0.15f, 0.1f, 0.9f) : new Color(0.45f, 0.4f, 0.35f, 0.8f), 0.45f);   // arrival burst
        Juice.Dust(p, Vector3.zero, boss ? 30 : 12, boss ? 1.8f : 1f);
        var e = go.GetComponent<EnemyFollow>();
        if (!e) { Debug.LogWarning("[Spawner] enemy prefab has no EnemyFollow", this); Destroy(go); return null; }
        if (boss)
        {
            go.name = "Boss";
            if (!prefab) go.transform.localScale *= bossScale;
            if (bossHp > 0) e.SetMaxHp(bossHp);
        }
        return e;
    }

    // Child model first, then EnemyFollow: AddComponent runs Awake at once, and EnemyFollow needs the model.
    GameObject BuildPlaceholder(Vector3 p)
    {
        var enemy = new GameObject("Enemy");
        enemy.transform.position = p;
        var cc = enemy.AddComponent<CharacterController>();
        cc.height = 1.8f; cc.radius = 0.35f; cc.center = new Vector3(0, 0.9f, 0);

        var model = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        model.name = "Model";
        DestroyImmediate(model.GetComponent<Collider>());
        model.transform.SetParent(enemy.transform, false);
        model.transform.localPosition = new Vector3(0, 0.9f, 0);
        model.transform.localScale = new Vector3(0.7f, 0.9f, 0.7f);
        if (!placeholderMat) placeholderMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = Color.red };
        model.GetComponent<Renderer>().sharedMaterial = placeholderMat;

        enemy.AddComponent<EnemyFollow>();
        return enemy;
    }

    void OnDrawGizmosSelected()
    {
        if (!showDebug || !player) return;
        Vector3 c = player.transform.position;
        Gizmos.color = Color.green; DrawRing(c, minRadius);
        Gizmos.color = Color.yellow; DrawRing(c, maxRadius);
        Gizmos.color = Color.red; DrawRing(c, despawnRadius);
    }

    static void DrawRing(Vector3 c, float r)
    {
        Vector3 prev = c + new Vector3(r, 0f, 0f);
        for (int i = 1; i <= 48; i++)
        {
            float a = i / 48f * Mathf.PI * 2f;
            Vector3 next = c + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
            Gizmos.DrawLine(prev, next);
            prev = next;
        }
    }

    void OnGUI()
    {
        if (!showDebug || !Application.isPlaying || Waves == null) return;
        string head = Waves.AllClear ? "ALL WAVES CLEAR" : $"Wave {Waves.Wave}/{Waves.Total}{(Waves.IsBoss ? " BOSS" : "")}  left to spawn {Waves.ToSpawn}";
        GUI.Label(new Rect(10, 150, 360, 44), $"{head}\nEnemies {alive.Count}/{maxAlive}  next in {Mathf.Max(0f, timer):F1}s");
    }
}
