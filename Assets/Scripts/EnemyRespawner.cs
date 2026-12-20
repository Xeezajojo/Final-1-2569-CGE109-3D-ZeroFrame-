using UnityEngine;

/// <summary>Spawns an Enemy at this object's position and respawns it a few seconds after it dies.</summary>
public class EnemyRespawner : MonoBehaviour
{
    public GameObject enemyPrefab;
    public float respawnDelay = 5f;

    GameObject current;
    float timer;

    void Start() => Spawn();

    void Update()
    {
        if (current) return; // alive (a destroyed object compares equal to null)
        timer += Time.deltaTime;
        if (timer >= respawnDelay) Spawn();
    }

    void Spawn()
    {
        if (!enemyPrefab) return;
        current = Instantiate(enemyPrefab, transform.position, transform.rotation);
        timer = 0f;
    }
}
