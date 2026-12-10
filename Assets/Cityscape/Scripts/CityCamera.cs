using UnityEngine;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

// City-builder camera.
//   Move: W A S D or arrow keys        Rotate: Q / E, or hold right mouse and drag
//   Zoom: mouse wheel                  Pan with mouse: hold left mouse (or middle) and drag the map
//   Faster: hold Shift
// The camera can never leave the map and can never go above maxHeight.
public class CityCamera : MonoBehaviour
{
    public Terrain terrain;
    public float mapSize = 14000f;
    public float edgeMargin = 150f;
    public float minDistance = 25f;
    public float maxHeight = 1500f;
    public float minPitch = 20f;
    public float maxPitch = 80f;
    // Movement follows the input with a tiny delay. Higher = snappier (about 1/smoothing seconds).
    public float smoothing = 28f;
    // Terrain detail while zoomed out. 1 = most detail (keeps rivers smooth), higher = faster.
    public float terrainPixelError = 1f;

    Vector3 target;       // where the camera wants to look
    Vector3 shownTarget;  // where it actually looks (follows target with a tiny delay)
    float yaw;
    float pitch = 50f;
    float distance = 1200f;
    float desiredDistance = 1200f;
    float shownFor;
    Camera cam;
    DistanceBlur blur;
    readonly System.Collections.Generic.List<Transform> rivers = new System.Collections.Generic.List<Transform>();

    void Start()
    {
        cam = GetComponent<Camera>();
        if (terrain != null)
            terrain.heightmapPixelError = terrainPixelError;

        blur = GetComponent<DistanceBlur>();
        if (blur == null)
            blur = gameObject.AddComponent<DistanceBlur>(); // soft blur when zoomed out

        // Rivers are flat water sheets. When zoomed out the terrain mesh gets simplified and
        // can poke through them, so Apply() lifts them a little with distance.
        var water = GameObject.Find("Water");
        if (water != null)
            foreach (Transform child in water.transform)
                if (child.name.StartsWith("River"))
                    rivers.Add(child);

        var building = FindFirstObjectByType<BuildingSystem>();
        if (building == null)
            building = gameObject.AddComponent<BuildingSystem>(); // B / 1-3 to place buildings
        building.terrain = terrain;
        building.cam = cam;

        if (GetComponent<RoadSystem>() == null)
            gameObject.AddComponent<RoadSystem>(); // T = road mode

        if (GetComponent<PauseMenu>() == null)
            gameObject.AddComponent<PauseMenu>(); // Esc opens the in-game menu

        target = new Vector3(0f, Ground(0f, 0f), 0f);
        shownTarget = target;
        Apply(0f);
    }

    void LateUpdate()
    {
        float dt = Time.unscaledDeltaTime;
        if (PauseMenu.IsOpen)
        {
            Apply(dt); // keep easing, but ignore the keyboard and mouse while the menu is open
            return;
        }
        Vector2 move; float turn; float scroll; bool orbit; bool drag; bool fast; Vector2 mouse; Vector2 pixels;
        ReadInput(out move, out turn, out scroll, out orbit, out drag, out fast, out mouse, out pixels);

        if (orbit)
        {
            yaw += mouse.x * 0.25f;
            pitch -= mouse.y * 0.25f;
        }
        yaw += turn * 90f * dt;
        pitch = Mathf.Clamp(pitch, minPitch, maxPitch);

        Quaternion flat = Quaternion.Euler(0f, yaw, 0f);
        Vector3 forward = flat * Vector3.forward;
        Vector3 right = flat * Vector3.right;
        float speed = distance * 0.9f * (fast ? 3f : 1f);
        target += (forward * move.y + right * move.x) * speed * dt;
        if (drag)
        {
            // Grab the map: it follows the cursor, whatever the zoom level.
            float fov = cam != null ? cam.fieldOfView : 60f;
            float perPixel = 2f * distance * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) / Mathf.Max(Screen.height, 1);
            float tilt = Mathf.Max(Mathf.Sin(pitch * Mathf.Deg2Rad), 0.35f);
            target -= (right * pixels.x + forward * pixels.y / tilt) * perPixel * GameSettings.PanSensitivity;
        }

        if (Mathf.Abs(scroll) > 0.01f)
            desiredDistance *= 1f - Mathf.Sign(scroll) * 0.15f;

        Apply(dt);
    }

    void Apply(float dt)
    {
        float half = mapSize * 0.5f - edgeMargin;
        target.x = Mathf.Clamp(target.x, -half, half);
        target.z = Mathf.Clamp(target.z, -half, half);

        // Ease toward the wanted position: a very short delay, frame-rate independent.
        shownTarget = dt <= 0f ? target : Vector3.Lerp(shownTarget, target, 1f - Mathf.Exp(-smoothing * dt));
        shownTarget.y = Ground(shownTarget.x, shownTarget.z);

        // The height limit: the camera may never be more than maxHeight above the ground.
        float maxDistance = maxHeight / Mathf.Sin(pitch * Mathf.Deg2Rad);
        desiredDistance = Mathf.Clamp(desiredDistance, minDistance, maxDistance);
        distance = dt <= 0f ? desiredDistance : Mathf.Lerp(distance, desiredDistance, 1f - Mathf.Exp(-14f * dt));
        distance = Mathf.Clamp(distance, minDistance, maxDistance);

        Quaternion look = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 eye = shownTarget - look * Vector3.forward * distance;

        // Stay inside the map and above the ground.
        float inner = mapSize * 0.5f - edgeMargin * 0.5f;
        eye.x = Mathf.Clamp(eye.x, -inner, inner);
        eye.z = Mathf.Clamp(eye.z, -inner, inner);
        eye.y = Mathf.Max(eye.y, Ground(eye.x, eye.z) + 8f);

        transform.SetPositionAndRotation(eye, look);

        // Far from the ground, push the near plane out. This keeps depth precision high,
        // so water and ground do not flicker against each other when zoomed out.
        if (blur != null)
            blur.focus = distance;

        // Terrain simplification error grows with distance (about 1.1 m per 1000 m per pixel of error).
        float lift = Mathf.Max(distance - 150f, 0f) * 0.0011f * terrainPixelError * 2f;
        for (int i = 0; i < rivers.Count; i++)
            if (rivers[i] != null)
                rivers[i].localPosition = new Vector3(0f, lift, 0f);

        if (cam != null)
            cam.nearClipPlane = Mathf.Clamp(distance * 0.03f, 2f, 80f);
    }

    float Ground(float x, float z)
    {
        if (terrain == null)
            return 0f;
        return terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
    }

    void OnGUI()
    {
        shownFor += Time.unscaledDeltaTime;
        if (shownFor < 15f && !PauseMenu.IsOpen)
            GUI.Label(new Rect(12, 10, 900, 50),
                "WASD move   Q/E rotate   Mouse wheel zoom   Left mouse drag move map   Right mouse drag orbit   Shift fast   B build   T roads   Esc menu");
    }

#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
    static void ReadInput(out Vector2 move, out float turn, out float scroll, out bool orbit, out bool drag, out bool fast, out Vector2 mouse, out Vector2 pixels)
    {
        move = Vector2.zero; turn = 0f; scroll = 0f; orbit = false; drag = false; fast = false; mouse = Vector2.zero; pixels = Vector2.zero;
        var k = Keyboard.current;
        if (k != null)
        {
            move.x = (k.dKey.isPressed || k.rightArrowKey.isPressed ? 1f : 0f) - (k.aKey.isPressed || k.leftArrowKey.isPressed ? 1f : 0f);
            move.y = (k.wKey.isPressed || k.upArrowKey.isPressed ? 1f : 0f) - (k.sKey.isPressed || k.downArrowKey.isPressed ? 1f : 0f);
            turn = (k.eKey.isPressed ? 1f : 0f) - (k.qKey.isPressed ? 1f : 0f);
            fast = k.leftShiftKey.isPressed;
        }
        var m = Mouse.current;
        if (m != null)
        {
            scroll = m.scroll.ReadValue().y;
            orbit = m.rightButton.isPressed;
            drag = m.leftButton.isPressed || m.middleButton.isPressed;
            pixels = m.delta.ReadValue();
            mouse = pixels * 0.1f;
        }
    }
#else
    static void ReadInput(out Vector2 move, out float turn, out float scroll, out bool orbit, out bool drag, out bool fast, out Vector2 mouse, out Vector2 pixels)
    {
        move = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        turn = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
        scroll = Input.mouseScrollDelta.y;
        orbit = Input.GetMouseButton(1);
        drag = Input.GetMouseButton(0) || Input.GetMouseButton(2);
        fast = Input.GetKey(KeyCode.LeftShift);
        mouse = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")) * 4f;
        pixels = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));
    }
#endif
}
