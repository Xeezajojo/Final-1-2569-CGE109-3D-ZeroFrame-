using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// Builds Assets/Scenes/MainMenu.unity (a dark camera + the MainMenu script) and puts it first in the build's
/// scene list, so the game boots into the title screen. START loads the scene that was first before it.
/// Runs by itself once after a compile if the scene does not exist; the menu item rebuilds it.
static class MainMenuSceneSetup
{
    const string Path = "Assets/Scenes/MainMenu.unity";

    /// SessionState key: the scene that was open when Play was pressed. MainMenu's START loads it.
    public const string EditedSceneKey = "MainMenu.EditedScene";

    [InitializeOnLoadMethod]
    static void AutoCreate()
    {
        EditorApplication.delayCall += () =>
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode && !System.IO.File.Exists(Path)) Create();
            PlayFromMenu();
        };
        // Play always opens the menu; remember what was being edited so START goes there, like a real boot
        EditorApplication.playModeStateChanged += s =>
        {
            if (s == PlayModeStateChange.ExitingEditMode)
                SessionState.SetString(EditedSceneKey, UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
        };
    }

    // menu first in the build (index 0 = what a built game boots into), and the scene Play starts in
    static void PlayFromMenu()
    {
        var menu = AssetDatabase.LoadAssetAtPath<SceneAsset>(Path);
        EditorSceneManager.playModeStartScene = menu;
        if (!menu) return;
        var list = EditorBuildSettings.scenes.ToList();
        if (list.Count > 0 && list[0].path == Path && list[0].enabled) return;
        list.RemoveAll(s => s.path == Path);
        list.Insert(0, new EditorBuildSettingsScene(Path, true));
        EditorBuildSettings.scenes = list.ToArray();
        AssetDatabase.SaveAssets();
    }

    [MenuItem("Tools/Combat/Create Main Menu Scene")]
    static void Create()
    {
        // the game scene START goes to: whatever was first in the build before the menu
        var list = EditorBuildSettings.scenes.Where(s => s.path != Path).ToList();
        string game = list.FirstOrDefault(s => s.enabled)?.path;
        string gameName = game != null ? System.IO.Path.GetFileNameWithoutExtension(game) : "NewPlayer";

        // made additively and closed again, so the scene that is open now is left alone
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        var cam = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener)).GetComponent<Camera>();
        cam.tag = "MainCamera";
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.01f, 0.02f, 0.04f);
        var menu = new GameObject("MainMenu").AddComponent<MainMenu>();
        menu.gameScene = gameName;
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cam.gameObject, scene);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(menu.gameObject, scene);
        EditorSceneManager.SaveScene(scene, Path);
        EditorSceneManager.CloseScene(scene, true);

        AssetDatabase.Refresh();
        PlayFromMenu();   // puts it first in the build and makes Play start here
        Debug.Log($"[MainMenu] created {Path}, first in the build; START loads '{gameName}'");
    }
}
