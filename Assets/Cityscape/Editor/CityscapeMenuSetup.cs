using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Creates the MainMenu scene (if it is missing) and puts MainMenu + Terrain into the Build Settings,
// so the Play button and "Main menu" can load them. It never touches your Terrain scene.
//
// By default, pressing Play in the editor starts at the main menu. Turn that off with the menu
// item Cityscape > Play Starts At Main Menu.
[InitializeOnLoad]
public static class CityscapeMenuSetup
{
    const string MenuScene = "Assets/Cityscape/Scenes/MainMenu.unity";
    const string GameScene = "Assets/Cityscape/Scenes/Terrain.unity";
    const string StartKey = "Cityscape.StartAtMenu";
    const string StartItem = "Cityscape/Play Starts At Main Menu";

    static CityscapeMenuSetup()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            Ensure();
        };
    }

    public static void Ensure()
    {
        if (!File.Exists(MenuScene))
            CreateMenuScene();
        UpdateBuildSettings();
        ApplyStartScene();
    }

    static void CreateMenuScene()
    {
        Directory.CreateDirectory("Assets/Cityscape/Scenes");

        // Unity cannot add a scene "additively" while an untitled, unsaved scene is open.
        // An untouched untitled scene is safe to replace; one with changes is left alone.
        bool untitledOpen = false;
        for (int i = 0; i < EditorSceneManager.sceneCount; i++)
        {
            var open = EditorSceneManager.GetSceneAt(i);
            if (string.IsNullOrEmpty(open.path))
            {
                untitledOpen = true;
                if (open.isDirty)
                {
                    Debug.LogWarning("Cityscape: save your open scene, then use the menu Cityscape > Create Main Menu Scene.");
                    return;
                }
            }
        }

        try
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                untitledOpen ? NewSceneMode.Single : NewSceneMode.Additive);

            var go = new GameObject("Main Camera");
            go.tag = "MainCamera";
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.06f, 0.09f, 0.14f);
            go.AddComponent<AudioListener>();

            var menu = new GameObject("Main Menu");
            menu.AddComponent<MainMenu>();

            EditorSceneManager.SaveScene(scene, MenuScene);
            AssetDatabase.Refresh();

            if (untitledOpen)
            {
                // The menu scene replaced the empty one; go back to the terrain if it exists.
                if (File.Exists(GameScene))
                    EditorSceneManager.OpenScene(GameScene, OpenSceneMode.Single);
            }
            else
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Cityscape: could not create the main menu scene: " + e.Message);
        }
    }

    [MenuItem("Cityscape/Create Main Menu Scene")]
    static void CreateFromMenu() { Ensure(); }

    public static void UpdateBuildSettings()
    {
        var wanted = new List<string>();
        if (File.Exists(MenuScene)) wanted.Add(MenuScene);
        if (File.Exists(GameScene)) wanted.Add(GameScene);

        var scenes = new List<EditorBuildSettingsScene>();
        foreach (string path in wanted)
            scenes.Add(new EditorBuildSettingsScene(path, true));
        foreach (var s in EditorBuildSettings.scenes)
            if (!wanted.Contains(s.path) && File.Exists(s.path))
                scenes.Add(s);

        bool same = scenes.Count == EditorBuildSettings.scenes.Length;
        for (int i = 0; same && i < scenes.Count; i++)
            same = scenes[i].path == EditorBuildSettings.scenes[i].path && scenes[i].enabled == EditorBuildSettings.scenes[i].enabled;
        if (!same)
            EditorBuildSettings.scenes = scenes.ToArray();
    }

    static void ApplyStartScene()
    {
        bool on = EditorPrefs.GetBool(StartKey, true);
        EditorSceneManager.playModeStartScene = on && File.Exists(MenuScene)
            ? AssetDatabase.LoadAssetAtPath<SceneAsset>(MenuScene)
            : null;
    }

    [MenuItem(StartItem)]
    static void ToggleStart()
    {
        EditorPrefs.SetBool(StartKey, !EditorPrefs.GetBool(StartKey, true));
        ApplyStartScene();
    }

    [MenuItem(StartItem, true)]
    static bool ToggleStartValidate()
    {
        Menu.SetChecked(StartItem, EditorPrefs.GetBool(StartKey, true));
        return true;
    }
}
