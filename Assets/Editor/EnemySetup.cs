using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class EnemySetup
{
    [MenuItem("Tools/Create Enemy (empty + collider)")]
    static void Create()
    {
        // Same layout as Player: empty root with collider + script, model as child.
        var enemy = new GameObject("Enemy");
        Undo.RegisterCreatedObjectUndo(enemy, "Create Enemy");
        var player = Object.FindFirstObjectByType<PlayerMovement>();
        enemy.transform.position = (player ? player.transform.position : Vector3.zero) + new Vector3(0, 0, 8);

        var cc = enemy.AddComponent<CharacterController>();
        cc.height = 1.8f; cc.radius = 0.35f; cc.center = new Vector3(0, 0.9f, 0);
        enemy.AddComponent<EnemyFollow>();

        // Placeholder model (no collider), red so it is not confused with the Player.
        var model = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        model.name = "Model";
        Object.DestroyImmediate(model.GetComponent<Collider>());
        model.transform.SetParent(enemy.transform, false);
        model.transform.localPosition = new Vector3(0, 0.9f, 0);
        model.transform.localScale = new Vector3(0.7f, 0.9f, 0.7f);
        model.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = Color.red };
        var nose = GameObject.CreatePrimitive(PrimitiveType.Cube);
        nose.name = "Nose";
        Object.DestroyImmediate(nose.GetComponent<Collider>());
        nose.transform.SetParent(model.transform, false);
        nose.transform.localPosition = new Vector3(0, 0.5f, 0.5f);
        nose.transform.localScale = new Vector3(0.4f, 0.2f, 0.4f);

        Selection.activeGameObject = enemy;
        EditorSceneManager.MarkSceneDirty(enemy.scene);
        Debug.Log("Enemy created. Toggle 'Follow Player' in the EnemyFollow Inspector (works live in Play mode).");
    }
}
