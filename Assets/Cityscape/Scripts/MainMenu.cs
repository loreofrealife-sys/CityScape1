using UnityEngine;
using UnityEngine.SceneManagement;

// The main menu: Play, Options, Quit. Lives in Assets/Cityscape/Scenes/MainMenu.unity.
public class MainMenu : MonoBehaviour
{
    public string gameScene = "Terrain";
    bool options;

    void Start() { Time.timeScale = 1f; }

    void OnGUI()
    {
        MenuUI.Begin();
        MenuUI.Title("CITYSCAPE", 170);

        if (options)
        {
            if (MenuUI.OptionsPanel(640))
                options = false;
        }
        else
        {
            const float w = 460, h = 90, gap = 24;
            float x = (MenuUI.ScreenW - w) * 0.5f;
            float y = 420;
            if (MenuUI.Button(new Rect(x, y, w, h), "Play"))
                SceneManager.LoadScene(gameScene);
            if (MenuUI.Button(new Rect(x, y + (h + gap), w, h), "Options"))
                options = true;
            if (MenuUI.Button(new Rect(x, y + (h + gap) * 2, w, h), "Quit"))
                MenuUI.QuitGame();
        }
        MenuUI.End();
    }
}
