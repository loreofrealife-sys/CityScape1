using UnityEngine;

// Player settings, saved between sessions (PlayerPrefs).
public static class GameSettings
{
    const string PanKey = "Cityscape.PanSensitivity";

    public const float DefaultPan = 3f;   // 3x the original drag speed
    public const float MinPan = 0.5f;
    public const float MaxPan = 10f;

    static float pan = -1f;

    // How far the map moves when you drag with the left mouse button. 1 = map follows cursor 1:1.
    public static float PanSensitivity
    {
        get
        {
            if (pan < 0f)
                pan = Mathf.Clamp(PlayerPrefs.GetFloat(PanKey, DefaultPan), MinPan, MaxPan);
            return pan;
        }
        set
        {
            pan = Mathf.Clamp(value, MinPan, MaxPan);
            PlayerPrefs.SetFloat(PanKey, pan);
        }
    }

    public static void Save() { PlayerPrefs.Save(); }
}
