using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RisingKit.EditorTools
{
    /// <summary>Tools > Rising Kit: builds a ready-to-play test arena, or drops a player rig into any scene.</summary>
    public static class RisingSetup
    {
        const string MatFolder = "Assets/RisingKit/Materials";
        const string ScenePath = "Assets/Scenes/RisingTestArena.unity";

        [MenuItem("Tools/Rising Kit/Create Test Arena Scene")]
        public static void CreateArenaScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            BuildArena();
            GameObject player = BuildPlayer(new Vector3(0f, 0.05f, -6f));
            WireCamera(player);
            BuildDummies();

            EditorSceneManager.SaveScene(scene, ScenePath);
            Selection.activeGameObject = player;
            Debug.Log("[RisingKit] Test arena saved to " + ScenePath + " - press Play.");
        }

        [MenuItem("Tools/Rising Kit/Add Player To Current Scene")]
        public static void AddPlayerToCurrentScene()
        {
            GameObject player = BuildPlayer(new Vector3(0f, 0.05f, 0f));
            WireCamera(player);
            Selection.activeGameObject = player;
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        [MenuItem("Tools/Rising Kit/Add Training Dummy")]
        public static void AddDummy()
        {
            GameObject d = BuildDummy(new Vector3(0f, 1f, 5f), "Training Dummy");
            Selection.activeGameObject = d;
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        // ------------------------------------------------------------------ arena

        static void BuildArena()
        {
            Material ground = Mat("Ground", new Color(0.32f, 0.34f, 0.38f));
            Material wall = Mat("Obstacle", new Color(0.55f, 0.5f, 0.42f));
            Material tall = Mat("TallWall", new Color(0.25f, 0.28f, 0.34f));

            Box("Ground", new Vector3(0f, -0.5f, 0f), new Vector3(90f, 1f, 90f), ground);

            // vaultable obstacles at increasing heights: Ninja Run into them
            float[] heights = { 0.7f, 1.0f, 1.4f, 1.8f };
            for (int i = 0; i < heights.Length; i++)
                Box($"Vault {heights[i]:0.0}m", new Vector3(-9f + i * 3.2f, heights[i] * 0.5f, 6f), new Vector3(2.6f, heights[i], 0.5f), wall);

            // too tall to vault, a thick block, and a ramp
            Box("Tall wall (no vault)", new Vector3(10f, 1.75f, 8f), new Vector3(6f, 3.5f, 0.6f), tall);
            Box("Thick block", new Vector3(-12f, 0.6f, -4f), new Vector3(4f, 1.2f, 4f), wall);
            GameObject ramp = Box("Ramp", new Vector3(12f, 0.6f, -6f), new Vector3(6f, 0.3f, 5f), wall);
            ramp.transform.rotation = Quaternion.Euler(0f, 0f, 14f);

            // arena rim so nothing falls off
            Box("Rim N", new Vector3(0f, 1.5f, 44f), new Vector3(90f, 3f, 1f), tall);
            Box("Rim S", new Vector3(0f, 1.5f, -44f), new Vector3(90f, 3f, 1f), tall);
            Box("Rim E", new Vector3(44f, 1.5f, 0f), new Vector3(1f, 3f, 90f), tall);
            Box("Rim W", new Vector3(-44f, 1.5f, 0f), new Vector3(1f, 3f, 90f), tall);
        }

        static void BuildDummies()
        {
            BuildDummy(new Vector3(0f, 1f, 4f), "Dummy 1");
            BuildDummy(new Vector3(6f, 1f, 2f), "Dummy 2");
            BuildDummy(new Vector3(-6f, 1f, 2f), "Dummy 3");
        }

        static GameObject BuildDummy(Vector3 pos, string name)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = name;
            go.transform.position = pos;
            go.GetComponent<Renderer>().sharedMaterial = Mat("Enemy", new Color(0.75f, 0.2f, 0.18f));
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 3f;
            go.AddComponent<Health>().isEnemy = true;
            go.AddComponent<Sliceable>();
            go.AddComponent<TrainingDummy>();
            Undo.RegisterCreatedObjectUndo(go, "Add Training Dummy");
            return go;
        }

        // ------------------------------------------------------------------ player

        public static GameObject BuildPlayer(Vector3 position)
        {
            var root = new GameObject("Raiden");
            root.transform.position = position;

            var cc = root.AddComponent<CharacterController>();
            cc.height = 1.8f;
            cc.radius = 0.35f;
            cc.center = new Vector3(0f, 0.9f, 0f);
            cc.stepOffset = 0.4f;
            cc.slopeLimit = 55f;
            cc.minMoveDistance = 0f;

            // --- placeholder body (replace with your Raiden model) ---
            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body (placeholder)";
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            body.transform.localScale = new Vector3(0.7f, 0.9f, 0.7f);
            body.GetComponent<Renderer>().sharedMaterial = Mat("Player", new Color(0.18f, 0.2f, 0.26f));

            var visor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visor.name = "Visor (shows facing)";
            Object.DestroyImmediate(visor.GetComponent<Collider>());
            visor.transform.SetParent(root.transform, false);
            visor.transform.localPosition = new Vector3(0f, 1.45f, 0.28f);
            visor.transform.localScale = new Vector3(0.38f, 0.1f, 0.2f);
            visor.GetComponent<Renderer>().sharedMaterial = Mat("Glow", new Color(0.2f, 0.9f, 1f));

            // --- placeholder katana, swung by RaidenCombat ---
            var pivot = new GameObject("SwordPivot");
            pivot.transform.SetParent(root.transform, false);
            pivot.transform.localPosition = new Vector3(0.4f, 1.0f, 0.1f);
            pivot.transform.localRotation = Quaternion.Euler(50f, 0f, 0f);

            var blade = GameObject.CreatePrimitive(PrimitiveType.Cube);
            blade.name = "Katana (placeholder)";
            Object.DestroyImmediate(blade.GetComponent<Collider>());
            blade.transform.SetParent(pivot.transform, false);
            blade.transform.localPosition = new Vector3(0f, 0f, 0.65f);
            blade.transform.localScale = new Vector3(0.05f, 0.05f, 1.3f);
            blade.GetComponent<Renderer>().sharedMaterial = Mat("Glow", new Color(0.2f, 0.9f, 1f));

            var tip = new GameObject("Tip");
            tip.transform.SetParent(pivot.transform, false);
            tip.transform.localPosition = new Vector3(0f, 0f, 1.3f);
            var trail = tip.AddComponent<TrailRenderer>();
            trail.time = 0.22f;
            trail.widthMultiplier = 0.14f;
            trail.sharedMaterial = Mat("Trail", new Color(0.4f, 0.95f, 1f));
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.colorGradient = TrailGradient();

            // --- gameplay components (RequireComponent adds Input/Health/Motor as needed) ---
            var health = root.AddComponent<Health>();
            health.isEnemy = false;
            health.maxHealth = 100f;
            root.AddComponent<RisingInput>();
            root.AddComponent<RaidenMotor>();
            root.AddComponent<TargetLock>();
            var combat = root.AddComponent<RaidenCombat>();
            combat.swordPivot = pivot.transform;
            combat.steps = RaidenCombat.DefaultSteps();
            root.AddComponent<BladeMode>();
            root.AddComponent<RisingHud>();
            root.AddComponent<RisingAnimatorDriver>();

            Undo.RegisterCreatedObjectUndo(root, "Add Rising Player");
            return root;
        }

        static Gradient TrailGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(0.5f, 1f, 1f), 0f), new GradientColorKey(new Color(0.1f, 0.5f, 1f), 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        static void WireCamera(GameObject player)
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
                go.AddComponent<AudioListener>();
            }
            var rc = cam.GetComponent<RisingCamera>();
            if (rc == null) rc = cam.gameObject.AddComponent<RisingCamera>();
            rc.target = player.transform;
            player.GetComponent<RaidenMotor>().cameraTransform = cam.transform;
            cam.transform.position = player.transform.position + new Vector3(0f, 3f, -6f);
            cam.transform.rotation = Quaternion.Euler(15f, 0f, 0f);
        }

        // ------------------------------------------------------------------ helpers

        static GameObject Box(string name, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.position = pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        static Material Mat(string name, Color color)
        {
            if (!AssetDatabase.IsValidFolder("Assets/RisingKit")) AssetDatabase.CreateFolder("Assets", "RisingKit");
            if (!AssetDatabase.IsValidFolder(MatFolder)) AssetDatabase.CreateFolder("Assets/RisingKit", "Materials");

            string path = $"{MatFolder}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (name == "Glow" || name == "Trail") shader = Shader.Find("Universal Render Pipeline/Unlit") ?? shader;

            m = new Material(shader) { name = name };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
    }
}

// RisingKit
