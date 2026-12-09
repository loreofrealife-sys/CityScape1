using UnityEngine;

// Shared look and pieces for the main menu and the in-game menu (drawn with OnGUI, so it
// works with both the old and the new Input System and needs no extra setup).
// Everything is laid out for a 1080 pixel tall screen and scaled to the real window.
public static class MenuUI
{
    public const float ScreenH = 1080f;

    static GUIStyle titleStyle, buttonStyle, labelStyle, valueStyle, toolStyle, toolSelectedStyle, hintStyle;
    static Texture2D panelTex, dimTex, btnNormal, btnHover, btnActive, btnSelected;
    static Matrix4x4 savedMatrix;

    public static float ScreenW { get { return Screen.width / (Screen.height / ScreenH); } }

    static Texture2D Tex(Color c)
    {
        var t = new Texture2D(1, 1);
        t.SetPixel(0, 0, c);
        t.Apply();
        t.hideFlags = HideFlags.HideAndDontSave;
        return t;
    }

    static void Init()
    {
        panelTex = Tex(new Color(0.08f, 0.10f, 0.14f, 0.94f));
        dimTex = Tex(new Color(0f, 0f, 0f, 0.55f));
        btnNormal = Tex(new Color(0.18f, 0.24f, 0.32f, 1f));
        btnHover = Tex(new Color(0.26f, 0.38f, 0.52f, 1f));
        btnActive = Tex(new Color(0.14f, 0.20f, 0.28f, 1f));

        titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 84, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        titleStyle.normal.textColor = Color.white;

        labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 30, alignment = TextAnchor.MiddleLeft };
        labelStyle.normal.textColor = new Color(0.85f, 0.9f, 0.95f);

        valueStyle = new GUIStyle(labelStyle) { alignment = TextAnchor.MiddleRight, fontStyle = FontStyle.Bold };

        buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 34, alignment = TextAnchor.MiddleCenter };
        buttonStyle.normal.background = btnNormal;
        buttonStyle.hover.background = btnHover;
        buttonStyle.active.background = btnActive;
        buttonStyle.focused.background = btnNormal;
        buttonStyle.normal.textColor = Color.white;
        buttonStyle.hover.textColor = Color.white;
        buttonStyle.active.textColor = Color.white;
        buttonStyle.focused.textColor = Color.white;
        buttonStyle.border = new RectOffset(0, 0, 0, 0);

        btnSelected = Tex(new Color(0.18f, 0.52f, 0.34f, 1f));
        toolStyle = new GUIStyle(buttonStyle) { fontSize = 24 };
        toolSelectedStyle = new GUIStyle(toolStyle);
        toolSelectedStyle.normal.background = btnSelected;
        toolSelectedStyle.hover.background = btnSelected;
        toolSelectedStyle.focused.background = btnSelected;

        hintStyle = new GUIStyle(GUI.skin.label) { fontSize = 28, alignment = TextAnchor.MiddleCenter };
    }

    public static void Begin()
    {
        if (buttonStyle == null || btnNormal == null)
            Init();
        savedMatrix = GUI.matrix;
        float s = Screen.height / ScreenH;
        GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
    }

    public static void End() { GUI.matrix = savedMatrix; }

    public static void Dim() { GUI.DrawTexture(new Rect(0, 0, ScreenW, ScreenH), dimTex); }

    public static void Title(string text, float y)
    {
        GUI.Label(new Rect(0, y, ScreenW, 120), text, titleStyle);
    }

    // A centred panel. Returns its rectangle.
    public static Rect Panel(float width, float height, float centerY)
    {
        var r = new Rect((ScreenW - width) * 0.5f, centerY - height * 0.5f, width, height);
        GUI.DrawTexture(r, panelTex);
        return r;
    }

    public static bool Button(Rect r, string text) { return GUI.Button(r, text, buttonStyle); }

    // Smaller button for toolbars; `selected` draws it in green.
    public static bool ToolButton(Rect r, string text, bool selected)
    {
        return GUI.Button(r, text, selected ? toolSelectedStyle : toolStyle);
    }

    // Centred text with a shadow, readable over the map.
    public static void Hint(Rect r, string text, Color color)
    {
        hintStyle.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
        GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, hintStyle);
        hintStyle.normal.textColor = color;
        GUI.Label(r, text, hintStyle);
    }

    // The options page. Returns true when "Back" is pressed.
    public static bool OptionsPanel(float centerY)
    {
        Rect p = Panel(900, 420, centerY);
        float x = p.x + 50, w = p.width - 100;

        GUI.Label(new Rect(x, p.y + 30, w, 50), "OPTIONS", labelStyle);

        GUI.Label(new Rect(x, p.y + 110, w * 0.7f, 44), "Map drag sensitivity (left mouse)", labelStyle);
        GUI.Label(new Rect(x + w * 0.7f, p.y + 110, w * 0.3f, 44), GameSettings.PanSensitivity.ToString("0.0") + "x", valueStyle);

        float v = GUI.HorizontalSlider(new Rect(x, p.y + 175, w, 30), GameSettings.PanSensitivity,
            GameSettings.MinPan, GameSettings.MaxPan);
        if (!Mathf.Approximately(v, GameSettings.PanSensitivity))
            GameSettings.PanSensitivity = Mathf.Round(v * 10f) / 10f;

        if (Button(new Rect(x, p.y + 270, w * 0.48f, 70), "Reset"))
            GameSettings.PanSensitivity = GameSettings.DefaultPan;

        if (Button(new Rect(x + w * 0.52f, p.y + 270, w * 0.48f, 70), "Back"))
        {
            GameSettings.Save();
            return true;
        }
        return false;
    }

    public static void QuitGame()
    {
        GameSettings.Save();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
