using UnityEngine;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

// One place that reads the keys and mouse buttons the building system needs,
// so it works with both the old and the new Input System.
public static class GameInput
{
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
    public static Vector2 MousePosition { get { return Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero; } }
    public static bool LeftPressed() { return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame; }
    public static bool LeftReleased() { return Mouse.current != null && Mouse.current.leftButton.wasReleasedThisFrame; }
    public static bool RightPressed() { return Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame; }
    public static bool RightReleased() { return Mouse.current != null && Mouse.current.rightButton.wasReleasedThisFrame; }

    public static int NumberKey()
    {
        var k = Keyboard.current;
        if (k == null) return 0;
        for (int i = 0; i < 9; i++)
            if (k[(Key)((int)Key.Digit1 + i)].wasPressedThisFrame)
                return i + 1;
        return 0;
    }

    public static bool BuildPressed() { return Keyboard.current != null && Keyboard.current.bKey.wasPressedThisFrame; }
    public static bool RemovePressed() { return Keyboard.current != null && Keyboard.current.xKey.wasPressedThisFrame; }
    public static bool RotatePressed() { return Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame; }
    public static bool EscapePressed() { return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame; }
#else
    public static Vector2 MousePosition { get { return Input.mousePosition; } }
    public static bool LeftPressed() { return Input.GetMouseButtonDown(0); }
    public static bool LeftReleased() { return Input.GetMouseButtonUp(0); }
    public static bool RightPressed() { return Input.GetMouseButtonDown(1); }
    public static bool RightReleased() { return Input.GetMouseButtonUp(1); }

    public static int NumberKey()
    {
        for (int i = 0; i < 9; i++)
            if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                return i + 1;
        return 0;
    }

    public static bool BuildPressed() { return Input.GetKeyDown(KeyCode.B); }
    public static bool RemovePressed() { return Input.GetKeyDown(KeyCode.X); }
    public static bool RotatePressed() { return Input.GetKeyDown(KeyCode.R); }
    public static bool EscapePressed() { return Input.GetKeyDown(KeyCode.Escape); }
#endif
}
