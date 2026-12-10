using UnityEngine;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

// One place that reads the keys and mouse buttons the building and road systems need,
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

    // Road system keys
    public static bool RoadPressed() { return Keyboard.current != null && Keyboard.current.tKey.wasPressedThisFrame; }
    public static bool TabPressed() { return Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame; }
    public static bool GridPressed() { return Keyboard.current != null && Keyboard.current.gKey.wasPressedThisFrame; }

    static bool Ctrl() { var k = Keyboard.current; return k != null && (k.leftCtrlKey.isPressed || k.rightCtrlKey.isPressed); }
    static bool Shift() { var k = Keyboard.current; return k != null && (k.leftShiftKey.isPressed || k.rightShiftKey.isPressed); }
    public static bool UndoPressed() { return Ctrl() && !Shift() && Keyboard.current.zKey.wasPressedThisFrame; }
    public static bool RedoPressed() { return Ctrl() && (Keyboard.current.yKey.wasPressedThisFrame || (Shift() && Keyboard.current.zKey.wasPressedThisFrame)); }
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

    // Road system keys
    public static bool RoadPressed() { return Input.GetKeyDown(KeyCode.T); }
    public static bool TabPressed() { return Input.GetKeyDown(KeyCode.Tab); }
    public static bool GridPressed() { return Input.GetKeyDown(KeyCode.G); }

    static bool Ctrl() { return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl); }
    static bool Shift() { return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift); }
    public static bool UndoPressed() { return Ctrl() && !Shift() && Input.GetKeyDown(KeyCode.Z); }
    public static bool RedoPressed() { return Ctrl() && (Input.GetKeyDown(KeyCode.Y) || (Shift() && Input.GetKeyDown(KeyCode.Z))); }
#endif
}
