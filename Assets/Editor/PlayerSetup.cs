using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class PlayerSetup
{
    [MenuItem("Tools/Create Player (empty + collider)")]
    static void Create()
    {
        // Empty GameObject "Player" holds the collider + scripts; the model goes inside it as a child.
        var player = new GameObject("Player");
        Undo.RegisterCreatedObjectUndo(player, "Create Player");
        player.transform.position = new Vector3(0, 0.1f, 0);

        var cc = player.AddComponent<CharacterController>();
        cc.height = 1.8f; cc.radius = 0.35f; cc.center = new Vector3(0, 0.9f, 0);
        player.AddComponent<PlayerMovement>();

        // Placeholder model (no collider) until the real model is dragged in. Delete it then.
        var model = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        model.name = "Model";
        Object.DestroyImmediate(model.GetComponent<Collider>());
        model.transform.SetParent(player.transform, false);
        model.transform.localPosition = new Vector3(0, 0.9f, 0);
        model.transform.localScale = new Vector3(0.7f, 0.9f, 0.7f);
        var nose = GameObject.CreatePrimitive(PrimitiveType.Cube); // shows facing direction
        nose.name = "Nose";
        Object.DestroyImmediate(nose.GetComponent<Collider>());
        nose.transform.SetParent(model.transform, false);
        nose.transform.localPosition = new Vector3(0, 0.5f, 0.5f);
        nose.transform.localScale = new Vector3(0.4f, 0.2f, 0.4f);

        if (!Object.FindFirstObjectByType<Collider>())
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground"; ground.transform.localScale = new Vector3(10, 1, 10);
        }

        var cam = Camera.main;
        if (cam)
        {
            var tpc = cam.GetComponent<ThirdPersonCamera>() ?? cam.gameObject.AddComponent<ThirdPersonCamera>();
            tpc.target = player.transform;
        }

        Selection.activeGameObject = player;
        EditorSceneManager.MarkSceneDirty(player.scene);
        Debug.Log("Player created. Placeholder capsule 'Model' added. Drag your real model INTO 'Player', delete the capsule, and set PlayerMovement > Model. No collider on the model.");
    }
}
