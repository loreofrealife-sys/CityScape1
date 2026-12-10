using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Grid building placement.
//
//   B or 1-9   start placing (1-9 picks the building type)      R   rotate a quarter turn
//   Left click place (a short click; dragging still moves the map)
//   Right click / Esc  stop placing                             X   remove mode: click a building
//   T          road mode (see RoadSystem). While road mode is on, this component ignores its keys and clicks.
//
// The grid is made of square cells (cellSize metres). A building's footprint (for example 6 x 6 cells)
// is the building ONLY. Around it a "clearance" of free cells is kept (default 2) where you add
// parking, gardens and so on by hand later. While placing, the grid lines, the footprint and the
// clearance zone are drawn on the ground automatically:
//     green / red cells  = the building (green = can build, red = cannot)
//     yellow cells       = clearance that stays free
//     faint red cells    = space reserved around buildings that already exist
// Roads and buildings keep apart: no road may touch a building's footprint or clearance, and a
// building cannot be placed so that its footprint or clearance touches a road.
//
// CityCamera adds this component automatically. To change the parameters in the Inspector, add the
// component to the camera yourself (Add Component > Building System) and edit it there.
public class BuildingSystem : MonoBehaviour
{
    // ================= PARAMETERS =================
    [Header("Grid")]
    [Tooltip("Size of one grid cell in metres. A 6 x 6 building is then 6 x cellSize metres wide.")]
    public float cellSize = 5f;
    [Tooltip("Default free cells kept around every building (unless the type sets its own).")]
    public int defaultClearance = 2;
    [Tooltip("Extra grid cells shown around the clearance zone while placing.")]
    public int gridPadding = 5;

    [Header("Rules")]
    [Tooltip("Steepest ground a building may stand on, in degrees. The allowed height difference scales with the footprint: 22 degrees on a 30 m wide building is about 12 m.")]
    public float maxSlopeDegrees = 22f;
    [Tooltip("Ground lower than this (metres above sea level) counts as sea.")]
    public float minGroundHeight = 2f;
    [Tooltip("How close to the edge of the map you may build, in metres.")]
    public float mapEdgeMargin = 100f;
    [Tooltip("How far the building reaches below the lowest corner, so it never floats on a slope.")]
    public float foundationDepth = 1f;

    [Header("Building types (placeholder blocks)")]
    public List<BuildingType> types = new List<BuildingType>
    {
        new BuildingType("Skyscraper",   6, 6, 120f, new Color(0.45f, 0.58f, 0.72f)),
        new BuildingType("Office block", 6, 6,  45f, new Color(0.70f, 0.72f, 0.75f)),
        new BuildingType("Apartments",   6, 6,  24f, new Color(0.80f, 0.62f, 0.48f)),
    };
    // ===============================================

    [HideInInspector] public Terrain terrain;
    [HideInInspector] public Camera cam;

    public static readonly List<PlacedBuilding> All = new List<PlacedBuilding>();
    public static bool ModeActive { get; private set; }
    public static int EscapeHandledFrame = -1;

    enum Mode { None, Place, Remove }
    Mode mode;
    int selected;
    int rotation;

    readonly List<MeshCollider> waterColliders = new List<MeshCollider>();

    // overlay (grid lines, coloured cells) and ghost
    GameObject fillObject, lineObject, ghostRoot;
    Mesh fillMesh, lineMesh;
    Material fillMaterial, lineMaterial, ghostMaterial, doorGhostMaterial, doorMaterial;
    Renderer[] ghostRenderers = new Renderer[0];

    // state of the current placement
    bool dirty = true;
    int curX, curZ, curType = -1, curRot = -1, curW, curD, curClr;
    float curLift = -1f;
    bool valid;
    string reason;
    float minH, maxH;

    // click detection (a click places; a drag pans the map)
    bool leftOnMap, rightOnMap;
    Vector2 leftStart, rightStart;

    PlacedBuilding hovered;

    readonly List<Vector3> vertices = new List<Vector3>();
    readonly List<Color> colors = new List<Color>();
    readonly List<int> indices = new List<int>();

    // bar layout (in 1080-tall virtual pixels, same as MenuUI)
    const float BtnW = 250f, BtnH = 70f, BtnGap = 10f, BarPad = 12f, BarCenterY = 1018f;

    void Start()
    {
        All.Clear();
        if (terrain == null)
        {
            var go = GameObject.Find("Terrain");
            if (go != null) terrain = go.GetComponent<Terrain>();
        }
        if (cam == null) cam = Camera.main;

        // Rivers and the lake get colliders so we can tell whether a spot is under water.
        var water = GameObject.Find("Water");
        if (water != null)
        {
            foreach (Transform child in water.transform)
            {
                if (!(child.name.StartsWith("River") || child.name == "Lake")) continue;
                var mf = child.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var mc = child.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                waterColliders.Add(mc);
            }
        }

        Shader sprite = Shader.Find("Sprites/Default");
        fillMaterial = new Material(sprite) { renderQueue = 3000 };
        lineMaterial = new Material(sprite) { renderQueue = 3001 };
        ghostMaterial = new Material(sprite) { renderQueue = 3002 };
        doorGhostMaterial = new Material(sprite) { renderQueue = 3002 };
        doorMaterial = NewLit(new Color(0.12f, 0.12f, 0.14f));

        fillMesh = new Mesh { name = "Placement cells" };
        lineMesh = new Mesh { name = "Placement grid" };
        fillObject = MakeOverlayObject("Placement cells", fillMesh, fillMaterial);
        lineObject = MakeOverlayObject("Placement grid", lineMesh, lineMaterial);
        HideOverlay();
    }

    void OnDestroy()
    {
        All.Clear();
        ModeActive = false;
    }

    // ---------- Per-frame logic ----------

    void Update()
    {
        if (cam == null || terrain == null) return;
        if (PauseMenu.IsOpen) { HideOverlay(); return; }

        // While road mode is on, building keys and clicks are ignored.
        if (RoadSystem.ModeActive)
        {
            if (mode != Mode.None) SetMode(Mode.None);
            HideOverlay();
            return;
        }

        int n = GameInput.NumberKey();
        if (n >= 1 && n <= types.Count) { selected = n - 1; SetMode(Mode.Place); }
        if (GameInput.BuildPressed()) SetMode(mode == Mode.Place ? Mode.None : Mode.Place);
        if (GameInput.RemovePressed()) SetMode(mode == Mode.Remove ? Mode.None : Mode.Remove);
        if (mode == Mode.Place && GameInput.RotatePressed()) { rotation = (rotation + 1) & 3; dirty = true; }
        if (mode != Mode.None && GameInput.EscapePressed())
        {
            SetMode(Mode.None);
            EscapeHandledFrame = Time.frameCount;
        }

        Vector2 mp = GameInput.MousePosition;
        bool overBar = BarRect().Contains(ToVirtual(mp)) || RoadSystem.OverUI(mp);

        // A short press-and-release is a click; moving the mouse in between makes it a drag (map pan / orbit).
        if (GameInput.LeftPressed()) { leftOnMap = !overBar; leftStart = mp; }
        if (GameInput.RightPressed()) { rightOnMap = !overBar; rightStart = mp; }
        bool leftClick = false, rightClick = false;
        if (GameInput.LeftReleased())
        {
            leftClick = leftOnMap && (mp - leftStart).sqrMagnitude < 64f;
            leftOnMap = false;
        }
        if (GameInput.RightReleased())
        {
            rightClick = rightOnMap && (mp - rightStart).sqrMagnitude < 64f;
            rightOnMap = false;
        }

        if (mode == Mode.None)
        {
            HideOverlay();
            return;
        }

        if (rightClick)
        {
            SetMode(Mode.None);
            HideOverlay();
            return;
        }

        if (mode == Mode.Place)
        {
            SetHovered(null);
            Vector3 groundPoint;
            if (!overBar && GroundRay(cam.ScreenPointToRay(mp), out groundPoint))
                UpdatePlacement(groundPoint, leftClick);
            else
                HideOverlay();
        }
        else // Remove
        {
            HideOverlay();
            PlacedBuilding b = null;
            RaycastHit hit;
            if (!overBar && Physics.Raycast(cam.ScreenPointToRay(mp), out hit, 300000f))
                b = hit.collider.GetComponentInParent<PlacedBuilding>();
            SetHovered(b);
            if (leftClick && b != null)
            {
                All.Remove(b);
                if (hovered == b) hovered = null;
                Destroy(b.gameObject);
                dirty = true;
            }
        }
    }

    void SetMode(Mode m)
    {
        if (m != Mode.None) RoadSystem.Close();   // building and road mode never run together
        mode = m;
        ModeActive = m != Mode.None;
        dirty = true;
        if (m != Mode.Remove) SetHovered(null);
    }

    void SetHovered(PlacedBuilding b)
    {
        if (hovered == b) return;
        if (hovered != null && hovered.blockRenderer != null)
            hovered.blockRenderer.material.color = hovered.baseColor;
        hovered = b;
        if (hovered != null && hovered.blockRenderer != null)
            hovered.blockRenderer.material.color = new Color(0.9f, 0.25f, 0.2f);
    }

    void UpdatePlacement(Vector3 point, bool leftClick)
    {
        BuildingType t = types[selected];
        bool odd = (rotation & 1) == 1;
        int rw = odd ? t.depth : t.width;
        int rd = odd ? t.width : t.depth;
        float c = cellSize;

        // Snap so the footprint lines up with the grid and is centred on the cursor.
        int ox = Mathf.RoundToInt((point.x - rw * c * 0.5f) / c);
        int oz = Mathf.RoundToInt((point.z - rd * c * 0.5f) / c);

        float dist = Vector3.Distance(cam.transform.position, point);
        float lift = Mathf.Round(Mathf.Clamp(dist * 0.0012f, 0.2f, 4f) * 4f) / 4f;

        if (dirty || ox != curX || oz != curZ || selected != curType || rotation != curRot || lift != curLift)
        {
            curX = ox; curZ = oz; curType = selected; curRot = rotation; curLift = lift;
            curW = rw; curD = rd; curClr = ClearanceOf(t);
            dirty = false;
            Rebuild(t, lift);
        }

        fillObject.SetActive(true);
        lineObject.SetActive(true);
        if (ghostRoot != null) ghostRoot.SetActive(true);

        if (leftClick && valid)
            Place(t);
    }

    // Finds where a ray meets the terrain surface, by stepping along it and then narrowing in.
    // (Done by height instead of with a collider, so it works even if the Terrain Physics module is off.)
    // Public so RoadSystem can reuse it.
    public bool GroundRay(Ray ray, out Vector3 point)
    {
        point = Vector3.zero;
        float t = 0f, prevT = 0f, step = 4f;
        while (t < 60000f)
        {
            t += step;
            Vector3 p = ray.GetPoint(t);
            if (p.y <= Ground(p.x, p.z))
            {
                float lo = prevT, hi = t;
                for (int i = 0; i < 24; i++)
                {
                    float mid = (lo + hi) * 0.5f;
                    Vector3 m = ray.GetPoint(mid);
                    if (m.y > Ground(m.x, m.z)) lo = mid; else hi = mid;
                }
                point = ray.GetPoint(hi);
                return true;
            }
            prevT = t;
            step = Mathf.Max(4f, t * 0.01f);
        }
        return false;
    }

    int ClearanceOf(BuildingType t) { return t.clearance >= 0 ? t.clearance : defaultClearance; }

    public float Ground(float x, float z)
    {
        return terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
    }

    // ---------- Rules ----------

    string Validate()
    {
        float c = cellSize;
        Vector3 tp = terrain.transform.position;
        Vector3 ts = terrain.terrainData.size;
        float x0 = curX * c, x1 = (curX + curW) * c, z0 = curZ * c, z1 = (curZ + curD) * c;
        if (x0 < tp.x + mapEdgeMargin || x1 > tp.x + ts.x - mapEdgeMargin ||
            z0 < tp.z + mapEdgeMargin || z1 > tp.z + ts.z - mapEdgeMargin)
            return "Outside the map";

        minH = float.MaxValue;
        maxH = float.MinValue;
        bool water = false;
        for (int i = 0; i <= curW; i++)
        {
            for (int j = 0; j <= curD; j++)
            {
                float x = (curX + i) * c, z = (curZ + j) * c;
                float h = Ground(x, z);
                minH = Mathf.Min(minH, h);
                maxH = Mathf.Max(maxH, h);
                if (h < minGroundHeight || IsWater(x, z, h))
                    water = true;
            }
        }
        if (water) return "Can't build on water";
        float longestSide = Mathf.Max(curW, curD) * c;
        if (maxH - minH > Mathf.Tan(maxSlopeDegrees * Mathf.Deg2Rad) * longestSide)
            return "Ground is too steep";

        // Roads: the footprint and its clearance must stay clear of every road.
        // (To keep only the footprint clear, pass curX, curZ, curW, curD instead.)
        if (RoadGraph.OverlapsCells(curX - curClr, curZ - curClr, curW + curClr * 2, curD + curClr * 2, c))
            return "Too close to a road";

        foreach (var b in All)
        {
            int gap = Mathf.Max(curClr, b.clearance);
            if (curX < b.cellX + b.width + gap && curX + curW > b.cellX - gap &&
                curZ < b.cellZ + b.depth + gap && curZ + curD > b.cellZ - gap)
                return "Too close to another building";
        }
        return null;
    }

    // Public so RoadSystem can reuse it.
    public bool IsWater(float x, float z, float groundHeight)
    {
        var ray = new Ray(new Vector3(x, 5000f, z), Vector3.down);
        RaycastHit hit;
        for (int k = 0; k < waterColliders.Count; k++)
            if (waterColliders[k].Raycast(ray, out hit, 6000f) && hit.point.y > groundHeight - 0.3f)
                return true;
        return false;
    }

    // ---------- Overlay (grid, cells, ghost) ----------

    void Rebuild(BuildingType t, float lift)
    {
        minH = float.MaxValue;
        maxH = float.MinValue;
        reason = Validate();
        valid = reason == null;
        if (minH > maxH) // the check stopped early (outside the map): use the ground in the middle
            minH = maxH = Ground((curX + curW * 0.5f) * cellSize, (curZ + curD * 0.5f) * cellSize);
        BuildOverlay(lift);
        RebuildGhost(t);
    }

    void BuildOverlay(float lift)
    {
        float c = cellSize;
        int ring = curClr + gridPadding;
        int px0 = curX - ring, pz0 = curZ - ring;
        int nx = curW + ring * 2, nz = curD + ring * 2;

        // ground height at every corner of the patch
        var H = new float[(nx + 1) * (nz + 1)];
        for (int j = 0; j <= nz; j++)
            for (int i = 0; i <= nx; i++)
                H[j * (nx + 1) + i] = Ground((px0 + i) * c, (pz0 + j) * c) + lift;

        // what each cell is: 0 nothing, 1 footprint, 2 clearance, plus 4 if inside an existing building's reserved space
        var cls = new int[nx * nz];
        for (int j = 0; j < nz; j++)
        {
            for (int i = 0; i < nx; i++)
            {
                int cx = px0 + i, cz = pz0 + j;
                int v = 0;
                if (cx >= curX && cx < curX + curW && cz >= curZ && cz < curZ + curD) v = 1;
                else if (cx >= curX - curClr && cx < curX + curW + curClr && cz >= curZ - curClr && cz < curZ + curD + curClr) v = 2;
                foreach (var b in All)
                {
                    int g = b.clearance;
                    if (cx >= b.cellX - g && cx < b.cellX + b.width + g && cz >= b.cellZ - g && cz < b.cellZ + b.depth + g)
                    { v |= 4; break; }
                }
                cls[j * nx + i] = v;
            }
        }

        Color good = new Color(0.25f, 0.95f, 0.45f), bad = new Color(1f, 0.3f, 0.25f);
        Color main = valid ? good : bad;

        // coloured cells
        vertices.Clear(); colors.Clear(); indices.Clear();
        for (int j = 0; j < nz; j++)
        {
            for (int i = 0; i < nx; i++)
            {
                int v = cls[j * nx + i];
                if (v == 0) continue;
                Color col;
                if ((v & 1) != 0) col = new Color(main.r, main.g, main.b, 0.38f);
                else if ((v & 4) != 0) col = new Color(1f, 0.25f, 0.2f, 0.18f);
                else col = new Color(1f, 0.85f, 0.3f, 0.2f);

                int s = vertices.Count;
                vertices.Add(Corner(H, nx, px0, pz0, i, j, c));
                vertices.Add(Corner(H, nx, px0, pz0, i + 1, j, c));
                vertices.Add(Corner(H, nx, px0, pz0, i + 1, j + 1, c));
                vertices.Add(Corner(H, nx, px0, pz0, i, j + 1, c));
                for (int q = 0; q < 4; q++) colors.Add(col);
                indices.Add(s); indices.Add(s + 1); indices.Add(s + 2);
                indices.Add(s); indices.Add(s + 2); indices.Add(s + 3);
            }
        }
        fillMesh.Clear();
        fillMesh.SetVertices(vertices);
        fillMesh.SetColors(colors);
        fillMesh.SetTriangles(indices, 0);
        fillMesh.RecalculateBounds();

        // grid lines: bright around the footprint, medium in the clearance zone, faint further out
        vertices.Clear(); colors.Clear(); indices.Clear();
        Color faint = new Color(1f, 1f, 1f, 0.2f);
        Color mid = new Color(1f, 0.9f, 0.4f, 0.6f);
        Color bright = new Color(main.r, main.g, main.b, 1f);

        for (int j = 0; j <= nz; j++)           // lines running along x
        {
            for (int i = 0; i < nx; i++)
            {
                int a = j > 0 ? cls[(j - 1) * nx + i] : 0;
                int b = j < nz ? cls[j * nx + i] : 0;
                AddLine(Corner(H, nx, px0, pz0, i, j, c), Corner(H, nx, px0, pz0, i + 1, j, c), LineColor(a, b, bright, mid, faint));
            }
        }
        for (int i = 0; i <= nx; i++)           // lines running along z
        {
            for (int j = 0; j < nz; j++)
            {
                int a = i > 0 ? cls[j * nx + (i - 1)] : 0;
                int b = i < nx ? cls[j * nx + i] : 0;
                AddLine(Corner(H, nx, px0, pz0, i, j, c), Corner(H, nx, px0, pz0, i, j + 1, c), LineColor(a, b, bright, mid, faint));
            }
        }
        lineMesh.Clear();
        lineMesh.SetVertices(vertices);
        lineMesh.SetColors(colors);
        lineMesh.SetIndices(indices, MeshTopology.Lines, 0);
        lineMesh.RecalculateBounds();
    }

    static Vector3 Corner(float[] H, int nx, int px0, int pz0, int i, int j, float c)
    {
        return new Vector3((px0 + i) * c, H[j * (nx + 1) + i], (pz0 + j) * c);
    }

    static Color LineColor(int a, int b, Color bright, Color mid, Color faint)
    {
        if ((a & 1) != 0 || (b & 1) != 0) return bright;
        if ((a & 2) != 0 || (b & 2) != 0) return mid;
        return faint;
    }

    void AddLine(Vector3 p, Vector3 q, Color col)
    {
        int s = vertices.Count;
        vertices.Add(p); vertices.Add(q);
        colors.Add(col); colors.Add(col);
        indices.Add(s); indices.Add(s + 1);
    }

    void RebuildGhost(BuildingType t)
    {
        if (ghostRoot != null) Destroy(ghostRoot);

        Color tint = valid ? new Color(0.3f, 0.95f, 0.5f, 0.55f) : new Color(1f, 0.3f, 0.25f, 0.55f);
        ghostMaterial.color = tint;
        doorGhostMaterial.color = new Color(tint.r * 0.4f, tint.g * 0.4f, tint.b * 0.4f, 0.8f);

        float below = (maxH - minH) + foundationDepth;
        Renderer r;
        ghostRoot = MakeBuildingObject(t, below, ghostMaterial, doorGhostMaterial, false, out r);
        ghostRoot.name = "Placement ghost";
        ghostRoot.transform.SetPositionAndRotation(
            new Vector3((curX + curW * 0.5f) * cellSize, maxH, (curZ + curD * 0.5f) * cellSize),
            Quaternion.Euler(0f, rotation * 90f, 0f));
    }

    GameObject MakeOverlayObject(string name, Mesh mesh, Material mat)
    {
        var go = new GameObject(name);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return go;
    }

    void HideOverlay()
    {
        if (fillObject != null) fillObject.SetActive(false);
        if (lineObject != null) lineObject.SetActive(false);
        if (ghostRoot != null) ghostRoot.SetActive(false);
        dirty = true;
    }

    // ---------- Placing ----------

    // A building is a block that fills the footprint, with a dark "door" on its front side.
    // The root sits at the highest ground under the footprint; the block reaches `below` metres down.
    GameObject MakeBuildingObject(BuildingType t, float below, Material blockMat, Material doorMat, bool collider, out Renderer blockRenderer)
    {
        float c = cellSize;
        float w0 = t.width * c, d0 = t.depth * c;
        var root = new GameObject(t.name);

        var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        block.name = "Block";
        block.transform.SetParent(root.transform, false);
        block.transform.localScale = new Vector3(w0, t.height + below, d0);
        block.transform.localPosition = new Vector3(0f, (t.height - below) * 0.5f, 0f);
        blockRenderer = block.GetComponent<Renderer>();
        blockRenderer.sharedMaterial = blockMat;
        if (!collider) Destroy(block.GetComponent<Collider>());

        var door = GameObject.CreatePrimitive(PrimitiveType.Cube);
        door.name = "Entrance";
        door.transform.SetParent(root.transform, false);
        door.transform.localScale = new Vector3(Mathf.Min(c * 1.5f, w0 * 0.3f), 3f, 0.5f);
        door.transform.localPosition = new Vector3(0f, 1.5f, d0 * 0.5f + 0.15f);
        door.GetComponent<Renderer>().sharedMaterial = doorMat;
        Destroy(door.GetComponent<Collider>());
        return root;
    }

    void Place(BuildingType t)
    {
        Renderer block;
        Material mat = NewLit(t.color);
        float below = (maxH - minH) + foundationDepth;
        GameObject go = MakeBuildingObject(t, below, mat, doorMaterial, true, out block);
        go.name = t.name;
        go.transform.SetPositionAndRotation(
            new Vector3((curX + curW * 0.5f) * cellSize, maxH, (curZ + curD * 0.5f) * cellSize),
            Quaternion.Euler(0f, rotation * 90f, 0f));

        var pb = go.AddComponent<PlacedBuilding>();
        pb.type = t;
        pb.cellX = curX; pb.cellZ = curZ; pb.width = curW; pb.depth = curD;
        pb.clearance = curClr;
        pb.rotation = rotation;
        pb.cellSize = cellSize;
        pb.frontDirection = go.transform.forward;
        pb.frontCenter = go.transform.position + go.transform.forward * (t.depth * cellSize * 0.5f);
        pb.blockRenderer = block;
        pb.baseColor = t.color;
        All.Add(pb);
        dirty = true;
    }

    static Material NewLit(Color color)
    {
        Material m;
        var rp = GraphicsSettings.currentRenderPipeline;
        if (rp != null && rp.defaultMaterial != null) m = new Material(rp.defaultMaterial);
        else m = new Material(Shader.Find("Standard"));
        m.color = color;
        return m;
    }

    // ---------- Bar and text (OnGUI) ----------

    // Public so RoadSystem can put its toolbar right above this one.
    public Rect BarRect()
    {
        float w = (types.Count + 1) * (BtnW + BtnGap) - BtnGap + BarPad * 2f;
        float h = BtnH + BarPad * 2f;
        return new Rect((MenuUI.ScreenW - w) * 0.5f, BarCenterY - h * 0.5f, w, h);
    }

    static Vector2 ToVirtual(Vector2 screen)
    {
        float s = Screen.height / MenuUI.ScreenH;
        return new Vector2(screen.x / s, (Screen.height - screen.y) / s);
    }

    void OnGUI()
    {
        if (PauseMenu.IsOpen || terrain == null) return;

        MenuUI.Begin();
        Rect bar = BarRect();
        MenuUI.Panel(bar.width, bar.height, bar.center.y);

        float x = bar.x + BarPad, y = bar.y + BarPad;
        for (int i = 0; i < types.Count; i++)
        {
            string label = (i + 1) + "  " + types[i].name + "  " + types[i].width + "x" + types[i].depth;
            if (MenuUI.ToolButton(new Rect(x, y, BtnW, BtnH), label, mode == Mode.Place && selected == i))
            {
                selected = i;
                SetMode(Mode.Place);
            }
            x += BtnW + BtnGap;
        }
        if (MenuUI.ToolButton(new Rect(x, y, BtnW, BtnH), "X  Remove", mode == Mode.Remove))
            SetMode(mode == Mode.Remove ? Mode.None : Mode.Remove);

        float cx = MenuUI.ScreenW * 0.5f;
        if (mode == Mode.Place)
        {
            BuildingType t = types[Mathf.Clamp(selected, 0, types.Count - 1)];
            bool odd = (rotation & 1) == 1;
            int rw = odd ? t.depth : t.width, rd = odd ? t.width : t.depth;
            int clr = ClearanceOf(t);
            MenuUI.Hint(new Rect(cx - 700, 20, 1400, 40),
                t.name + "   " + rw + " x " + rd + " cells  (" + (rw * cellSize).ToString("0") + " x " + (rd * cellSize).ToString("0") +
                " m)   free space around: " + clr + " cells (" + (clr * cellSize).ToString("0") + " m)", Color.white);
            if (reason != null)
                MenuUI.Hint(new Rect(cx - 700, 60, 1400, 40), reason, new Color(1f, 0.45f, 0.4f));
            MenuUI.Hint(new Rect(cx - 700, bar.y - 50, 1400, 40),
                "Click place    R rotate    Right-click / Esc stop    X remove", new Color(1f, 1f, 1f, 0.85f));
        }
        else if (mode == Mode.Remove)
        {
            MenuUI.Hint(new Rect(cx - 700, 20, 1400, 40), "Remove mode: click a building to remove it", Color.white);
            MenuUI.Hint(new Rect(cx - 700, bar.y - 50, 1400, 40), "X / Esc / Right-click to stop", new Color(1f, 1f, 1f, 0.85f));
        }
        else if (!RoadSystem.ModeActive)
        {
            MenuUI.Hint(new Rect(cx - 700, bar.y - 50, 1400, 40), "B or 1-" + types.Count + " build    X remove    T roads", new Color(1f, 1f, 1f, 0.7f));
        }
        MenuUI.End();
    }
}
