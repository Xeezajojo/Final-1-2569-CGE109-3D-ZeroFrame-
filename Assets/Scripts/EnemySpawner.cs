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
    public int maxAlive = 6;
    public float minInterval = 2f;
    public float maxInterval = 4f;
    public float firstDelay = 1.5f;

    [Header("Enemy")]
    [Tooltip("Empty = build the placeholder enemy (same layout as Tools > Create Enemy).")]
    public GameObject enemyPrefab;

    [Header("Debug")]
    public bool showDebug = true;

    readonly List<EnemyFollow> alive = new List<EnemyFollow>();
    PlayerMovement player;
    Camera cam;
    float timer;
    Material placeholderMat;

    void Start()
    {
        player = FindAnyObjectByType<PlayerMovement>();
        timer = firstDelay;
    }

    void Update()
    {
        if (!player) return;
        cam = Camera.main;
        alive.RemoveAll(e => !e); // killed enemies

        Vector3 center = player.transform.position;
        for (int i = alive.Count - 1; i >= 0; i--)
        {
            if (Vector3.Distance(alive[i].transform.position, center) > despawnRadius)
            {
                Destroy(alive[i].gameObject);
                alive.RemoveAt(i);
            }
        }

        timer -= Time.deltaTime;
        if (timer > 0f || alive.Count >= maxAlive) return;
        timer = Random.Range(minInterval, maxInterval);

        if (TryFindSpot(center, out Vector3 spot))
        {
            var e = Spawn(spot);
            if (e) alive.Add(e);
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

    EnemyFollow Spawn(Vector3 p)
    {
        GameObject go = enemyPrefab ? Instantiate(enemyPrefab, p, Quaternion.identity) : BuildPlaceholder(p);
        var e = go.GetComponent<EnemyFollow>();
        if (!e) { Debug.LogWarning("[Spawner] enemy prefab has no EnemyFollow", this); Destroy(go); }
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
        if (!showDebug || !Application.isPlaying) return;
        GUI.Label(new Rect(10, 150, 260, 24), $"Enemies {alive.Count}/{maxAlive}  next in {Mathf.Max(0f, timer):F1}s");
    }
}
