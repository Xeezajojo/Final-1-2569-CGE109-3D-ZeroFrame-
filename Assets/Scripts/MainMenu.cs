using UnityEngine;

/// The title screen, in its own scene (Assets/Scenes/MainMenu.unity, first in Build Settings).
/// Same look and controls as the in-game menus (Hud.DrawMenu / Hud.MenuNav). START loads gameScene.
public class MainMenu : MonoBehaviour
{
    public string gameTitle = "ZERO FRAME";
    public string subtitle = "COMBAT FRAME ONLINE";
    [Tooltip("Scene START loads. It must be in File > Build Profiles (Scene List).")] public string gameScene = "NewPlayer";

    static readonly string[] Items = { "START", "QUIT" };
    int sel;
    float shownAt;

    void Start()
    {
        shownAt = Time.unscaledTime;
        Time.timeScale = 1f; AudioListener.pause = false;   // coming back from a paused game
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
    }

    void Update()
    {
        int pick = Hud.MenuNav(Items, ref sel, shownAt);
        if (pick < 0) return;
        Sfx.PlayUI("ui_confirm");
        if (Items[pick] == "START") Hud.Load(Target());
        else Hud.Quit();
    }

    /// In the Editor, Play always opens this menu (Editor/MainMenuSceneSetup); START then goes to the scene that
    /// was open when Play was pressed. In a build, or when the menu itself was open, it is gameScene.
    string Target()
    {
#if UNITY_EDITOR
        string edited = UnityEditor.SessionState.GetString("MainMenu.EditedScene", "");
        if (edited != "" && !edited.EndsWith("/" + Hud.MenuScene + ".unity")) return edited;
#endif
        return gameScene;
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        Hud.DrawMenu(Time.unscaledTime - shownAt, gameTitle, subtitle, Hud.Cyan, 1f, Items, sel);
    }
}
