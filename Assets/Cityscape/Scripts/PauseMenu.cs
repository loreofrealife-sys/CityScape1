using UnityEngine;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

// In-game menu. Press Esc to open or close it: Resume, Options, Main Menu, Quit.
// CityCamera adds this automatically, so existing scenes need no changes.
public class PauseMenu : MonoBehaviour
{
    public static bool IsOpen { get; private set; }

    public string menuScene = "MainMenu";
    bool options;

    void Update()
    {
        if (EscapePressed())
        {
            // While placing a building or drawing a road, Esc stops that instead of opening the menu.
            if (!IsOpen && (BuildingSystem.ModeActive || RoadSystem.ModeActive || BuildingSystem.EscapeHandledFrame == Time.frameCount))
                return;
            if (IsOpen && options) options = false;
            else Toggle(!IsOpen);
        }
    }

    void Toggle(bool open)
    {
        IsOpen = open;
        options = false;
        Time.timeScale = open ? 0f : 1f;
        if (!open) GameSettings.Save();
    }

    void OnDestroy()
    {
        IsOpen = false;
        Time.timeScale = 1f;
    }

    void OnGUI()
    {
        if (!IsOpen)
            return;

        MenuUI.Begin();
        MenuUI.Dim();
        MenuUI.Title("PAUSED", 170);

        if (options)
        {
            if (MenuUI.OptionsPanel(640))
                options = false;
        }
        else
        {
            const float w = 460, h = 80, gap = 20;
            float x = (MenuUI.ScreenW - w) * 0.5f;
            float y = 380;
            if (MenuUI.Button(new Rect(x, y, w, h), "Resume"))
                Toggle(false);
            if (MenuUI.Button(new Rect(x, y + (h + gap), w, h), "Options"))
                options = true;
            if (MenuUI.Button(new Rect(x, y + (h + gap) * 2, w, h), "Main menu"))
            {
                Toggle(false);
                SceneManager.LoadScene(menuScene);
            }
            if (MenuUI.Button(new Rect(x, y + (h + gap) * 3, w, h), "Quit"))
                MenuUI.QuitGame();
        }
        MenuUI.End();
    }

    static bool EscapePressed()
    {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.Escape);
#endif
    }
}
