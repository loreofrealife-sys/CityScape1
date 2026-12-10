using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Road building: click, click, click. Never drag (left drag still pans the map).
//
//   T            road mode on / off              1-4   pick a road type
//   Tab          Straight <-> Curved             G     grid patch on / off
//   Ctrl+Z       undo       Ctrl+Y (or Ctrl+Shift+Z)  redo
//   Right-click or Esc   cancel the road you are drawing; press again to go back one menu level, then leave
//
// MENU: road mode first shows the road types, Junctions and Bulldoze. Pick a road type and a second row
// asks for Straight or Curved. Junctions only lists names for now (they are added later).
//
//   Straight    click the start, move (live preview), click the end. It keeps going from the end point.
//   Curved      if the road has a direction to follow (you continue a road, or start on a road end) one click
//               places a smooth curve that leaves the start in that direction. A very sharp turn, or a start
//               with no direction, uses the manual way: click the end, move the mouse to bend, click to confirm.
//   Bulldoze    hover any road piece (turns red), click to remove it. It works on every road type.
//
// Points snap to grid corners (BuildingSystem.cellSize). Near an existing node you connect to it; on the
// middle of a road you split it and a new node is inserted. Roads that CROSS another road are not allowed
// (end on it instead to make a junction). The ring at the cursor is green when the road will connect and
// yellow when it will float free. The preview is green when valid, red when not (the reason is shown).
//
// Roads reachable from the first road ("source") are drawn normally, unreachable ones are tinted red.
// The top right shows "Networks: X (Y disconnected)".
//
// CityCamera adds this component automatically. The graph lives in RoadGraph.cs, meshes are built in
// RoadMeshBuilder.cs and the road types are in RoadTypes.cs.
public class RoadSystem : MonoBehaviour
{
    // ================= PARAMETERS =================
    [Header("Road types (the table is in RoadTypes.cs)")]
    public List<RoadType> types = RoadTypes.CreateDefaults();

    [Header("Rules")]
    [Tooltip("Metres between sampled points on a road. The road follows the ground at every sample.")]
    public float sampleSpacing = 2.5f;
    [Tooltip("Shortest road in metres (a wide road must also be at least minLengthPerWidth x its width).")]
    public float minLength = 10f;
    public float minLengthPerWidth = 0.75f;
    public float maxLength = 2000f;
    [Tooltip("Steepest road, as a fraction. 0.12 = 12 %.")]
    public float maxGrade = 0.12f;
    [Tooltip("Joins sharper than this many degrees show a warning (the road is still allowed).")]
    public float minJoinAngle = 35f;
    [Tooltip("How close to the edge of the map you may build, in metres.")]
    public float mapEdgeMargin = 100f;
    [Tooltip("The bend handle snaps to this many metres. 0 = no snapping.")]
    public float controlSnap = 1f;
    [Tooltip("How often the road is checked for water, in metres.")]
    public float waterCheckSpacing = 5f;

    [Header("Snapping")]
    [Tooltip("Within this many metres of a node you connect to it (more when zoomed out).")]
    public float nodeSnapRadius = 8f;
    [Tooltip("Extra metres around a road's edge in which you still snap onto it.")]
    public float segmentSnapPadding = 2f;

    [Header("Grid patch")]
    [Tooltip("The grid is only drawn this many cells around the cursor, never over the whole map.")]
    public int gridRadiusCells = 14;
    public bool showGrid = true;

    [Header("Curved tool")]
    [Tooltip("Curves that turn more than this many degrees away from the road's direction use the manual bend instead.")]
    public float curveMaxAngle = 75f;

    [Header("Junctions (names only for now)")]
    public string[] junctionNames = { "Roundabout", "T-Junction", "4-Way", "Highway Ramp" };

    [Header("Undo")]
    public int maxUndo = 200;
    // ===============================================

    [HideInInspector] public Terrain terrain;
    [HideInInspector] public Camera cam;
    [HideInInspector] public BuildingSystem building;

    public static RoadSystem Instance { get; private set; }
    public static bool ModeActive { get; private set; }
    public RoadGraph Graph { get { return graph; } }

    enum Cat { None, Road, Junction, Bulldoze }

    struct Snap
    {
        public Vector2 pos;
        public RoadNode node;      // snapped onto an existing node
        public RoadSegment seg;    // snapped onto the middle of a road
        public float t;            // where on that road (Bezier parameter)
        public int Kind { get { return node != null ? 2 : (seg != null ? 1 : 0); } }
    }

    class Eval
    {
        public bool valid;
        public string reason, warning;
        public RoadSegment seg;
        public float length, cost;
        public Snap a, b;
    }

    class SegView
    {
        public GameObject root, marks, walk;
        public Mesh surfaceMesh, marksMesh, walkMesh;
        public MeshRenderer surfaceRenderer, marksRenderer, walkRenderer;
        public bool bad;
        public int degA, degB;   // how many roads met at each end when the marks were built
    }

    RoadGraph graph;
    System.Func<float, float, float> groundFn;

    // state of the tool
    Cat cat = Cat.None;                // what the menu has selected
    bool curvedShape;                  // Road: false = Straight, true = Curved
    bool shapeChosen;                  // the player has picked Straight or Curved
    int junctionPick = -1;
    bool bendMode;                     // Curved with no direction to follow: bend by hand
    int typeIndex;
    int stage;                         // 0 pick start, 1 start placed, 2 (manual curve) end placed, bend and confirm
    Snap startSnap, endSnap;
    Vector2 chainDir;                  // direction the road we just built is heading (for the next piece)
    bool chainValid;
    bool leftOnMap, rightOnMap;
    Vector2 leftStart, rightStart;

    readonly List<RoadCommand> undoStack = new List<RoadCommand>();
    readonly List<RoadCommand> redoStack = new List<RoadCommand>();
    readonly Dictionary<int, SegView> views = new Dictionary<int, SegView>();
    readonly Dictionary<RoadType, Material[]> surfaceMats = new Dictionary<RoadType, Material[]>();

    // objects and materials
    Transform surfaceRoot, marksRoot;
    readonly Dictionary<Color, Material> litCache = new Dictionary<Color, Material>();
    readonly List<GameObject> junctionObjects = new List<GameObject>();
    readonly List<Mesh> junctionMeshes = new List<Mesh>();
    int junctionVersion = -1;
    Material[] walkMats;
    GameObject previewObject, gridObject, guideObject, nodeObject;
    Mesh previewMesh, gridMesh, guideMesh, nodeMesh;
    Material marksMaterial, marksBadMaterial, gridMaterial, nodeMaterial, previewMaterial, guideMaterial;

    // preview cache
    int previewKey = int.MinValue;
    Eval eval;
    RoadSegment hoveredSegment;
    string infoText, reasonText, warnText;

    // grid and nodes
    int gridCX = int.MinValue, gridCZ = int.MinValue;
    bool gridDirty = true, nodesDirty = true;
    int nodeVersion = -1;
    float nodeRadiusBuilt = -1f;

    // camera distance (for the lift above the ground and the size of the markers)
    float viewDist = 500f;
    float markerRadius = 3f;

    // scratch lists
    readonly List<Vector3> tv = new List<Vector3>(), gv = new List<Vector3>();
    readonly List<Color> tc = new List<Color>(), gc = new List<Color>();
    readonly List<int> ti = new List<int>(), gi = new List<int>();

    static readonly Color Good = new Color(0.25f, 0.95f, 0.45f, 0.55f);
    static readonly Color Bad = new Color(1f, 0.3f, 0.25f, 0.55f);
    static readonly Color Neutral = new Color(0.8f, 0.9f, 1f, 0.35f);
    static readonly Color Remove = new Color(1f, 0.2f, 0.15f, 0.6f);
    static readonly Color ConnectRing = new Color(0.25f, 0.95f, 0.45f, 0.95f);
    static readonly Color FreeRing = new Color(1f, 0.85f, 0.2f, 0.95f);

    // toolbar layout (1080-tall virtual pixels, same as MenuUI). It sits right above the building bar.
    const float TypeW = 250f, ToolW = 200f, BtnH = 56f, BtnGap = 8f, BarPad = 12f;

    // ---------- Setup ----------

    void Start()
    {
        if (terrain == null)
        {
            var go = GameObject.Find("Terrain");
            if (go != null) terrain = go.GetComponent<Terrain>();
        }
        if (cam == null) cam = Camera.main;
        if (building == null) building = FindFirstObjectByType<BuildingSystem>();

        Instance = this;
        graph = new RoadGraph();
        RoadGraph.Current = graph;
        groundFn = Ground;

        Shader overlay = Resources.Load<Shader>("CityscapeRoadOverlay");
        if (overlay == null || !overlay.isSupported) overlay = Shader.Find("Sprites/Default");
        marksMaterial = new Material(overlay) { renderQueue = 3000 };
        marksBadMaterial = new Material(overlay) { renderQueue = 3000, color = new Color(1f, 0.55f, 0.5f, 1f) };
        gridMaterial = new Material(overlay) { renderQueue = 3004 };
        nodeMaterial = new Material(overlay) { renderQueue = 3006 };
        previewMaterial = new Material(overlay) { renderQueue = 3008 };
        guideMaterial = new Material(overlay) { renderQueue = 3009 };

        surfaceRoot = new GameObject("Roads").transform;
        marksRoot = new GameObject("Road markings").transform;

        previewMesh = new Mesh { name = "Road preview" };
        gridMesh = new Mesh { name = "Road grid patch" };
        guideMesh = new Mesh { name = "Road bend guides" };
        nodeMesh = new Mesh { name = "Road nodes" };
        previewObject = MakeOverlay("Road preview", previewMesh, previewMaterial);
        gridObject = MakeOverlay("Road grid patch", gridMesh, gridMaterial);
        guideObject = MakeOverlay("Road bend guides", guideMesh, guideMaterial);
        nodeObject = MakeOverlay("Road nodes", nodeMesh, nodeMaterial);
        HideOverlays();
    }

    void OnDestroy()
    {
        if (RoadGraph.Current == graph) RoadGraph.Current = null;
        if (Instance == this) Instance = null;
        ModeActive = false;
    }

    GameObject MakeOverlay(string name, Mesh mesh, Material mat)
    {
        var go = new GameObject(name);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return go;
    }

    float Ground(float x, float z) { return building.Ground(x, z); }

    // Called by BuildingSystem when a building tool starts, so the two modes never run together.
    public static void Close()
    {
        if (Instance != null) Instance.SetRoadMode(false);
    }

    void SetRoadMode(bool on)
    {
        if (ModeActive == on) return;
        ModeActive = on;
        cat = Cat.None;
        shapeChosen = false;
        junctionPick = -1;
        CancelDrawing();
        gridDirty = true;
        nodesDirty = true;
        if (!on) HideOverlays();
    }

    void PickType(int i)
    {
        typeIndex = i;
        cat = Cat.Road;
        junctionPick = -1;
        CancelDrawing();
    }

    void PickCategory(Cat c)
    {
        cat = c;
        junctionPick = -1;
        CancelDrawing();
    }

    void PickShape(bool curved)
    {
        cat = Cat.Road;
        curvedShape = curved;
        shapeChosen = true;
        CancelDrawing();
    }

    void BackToMenu()
    {
        cat = Cat.None;
        shapeChosen = false;
        junctionPick = -1;
        CancelDrawing();
    }

    void CancelDrawing()
    {
        stage = 0;
        chainValid = false;
        eval = null;
        previewKey = int.MinValue;
        if (previewObject != null) previewObject.SetActive(false);
        if (guideObject != null) guideObject.SetActive(false);
    }

    void HideOverlays()
    {
        if (previewObject != null) previewObject.SetActive(false);
        if (gridObject != null) gridObject.SetActive(false);
        if (guideObject != null) guideObject.SetActive(false);
        if (nodeObject != null) nodeObject.SetActive(false);
    }

    // ---------- Per-frame logic ----------

    void Update()
    {
        if (cam == null || terrain == null || building == null || graph == null || types.Count == 0) return;
        typeIndex = Mathf.Clamp(typeIndex, 0, types.Count - 1);
        UpdateLift();
        if (PauseMenu.IsOpen) { HideOverlays(); return; }

        if (!ModeActive)
        {
            HideOverlays();
            if (!BuildingSystem.ModeActive && GameInput.RoadPressed())
                SetRoadMode(true);
            return;
        }
        if (BuildingSystem.ModeActive) { SetRoadMode(false); return; }

        // keys
        int n = GameInput.NumberKey();
        if (n >= 1 && n <= types.Count) PickType(n - 1);
        if (GameInput.RoadPressed()) { SetRoadMode(false); return; }
        if (GameInput.TabPressed() && cat == Cat.Road) PickShape(shapeChosen ? !curvedShape : false);
        if (GameInput.GridPressed()) { showGrid = !showGrid; gridDirty = true; }
        if (GameInput.UndoPressed()) Undo();
        if (GameInput.RedoPressed()) Redo();
        if (GameInput.EscapePressed())
        {
            BuildingSystem.EscapeHandledFrame = Time.frameCount;   // so Esc does not open the pause menu
            if (stage > 0) CancelDrawing();
            else if (cat != Cat.None) BackToMenu();
            else { SetRoadMode(false); return; }
        }

        // A short press-and-release is a click; moving the mouse in between makes it a drag (map pan / orbit).
        Vector2 mp = GameInput.MousePosition;
        bool overUI = OverUI(mp);
        if (GameInput.LeftPressed()) { leftOnMap = !overUI; leftStart = mp; }
        if (GameInput.RightPressed()) { rightOnMap = !overUI; rightStart = mp; }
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
        if (rightClick)
        {
            if (stage > 0) CancelDrawing();
            else if (cat != Cat.None) BackToMenu();
            else { SetRoadMode(false); return; }
        }

        Vector3 gp = Vector3.zero;
        bool hasGround = !overUI && building.GroundRay(cam.ScreenPointToRay(mp), out gp);
        if (!hasGround)
        {
            previewObject.SetActive(false);
            gridObject.SetActive(false);
            guideObject.SetActive(false);
            UpdateNodes();
            return;
        }

        if (cat == Cat.Bulldoze) UpdateBulldoze(gp, leftClick);
        else if (cat == Cat.Road && shapeChosen) UpdateDraw(gp, leftClick);
        else
        {
            previewObject.SetActive(false);
            gridObject.SetActive(false);
            guideObject.SetActive(false);
        }
        UpdateNodes();
    }

    // Roads and markers sit a little above the ground, more when the camera is far away.
    void UpdateLift()
    {
        if (surfaceRoot == null) return;
        if ((Time.frameCount & 3) == 0)
        {
            Vector3 p;
            viewDist = building.GroundRay(new Ray(cam.transform.position, cam.transform.forward), out p)
                ? Vector3.Distance(cam.transform.position, p) : 500f;
        }
        float lift = Mathf.Round(Mathf.Clamp(viewDist * 0.0012f, 0.2f, 4f) * 4f) / 4f;
        surfaceRoot.position = new Vector3(0f, lift, 0f);
        marksRoot.position = new Vector3(0f, lift + Mathf.Max(0.04f, lift * 0.5f), 0f);
        float over = lift * 2f + 0.1f;
        gridObject.transform.position = new Vector3(0f, over, 0f);
        nodeObject.transform.position = new Vector3(0f, over, 0f);
        previewObject.transform.position = new Vector3(0f, over, 0f);
        guideObject.transform.position = new Vector3(0f, over, 0f);
        markerRadius = Mathf.Round(Mathf.Clamp(viewDist * 0.006f, 2.5f, 30f) * 2f) / 2f;
    }

    // ---------- Snapping ----------

    Snap MakeSnap(Vector3 gp)
    {
        Vector2 p = new Vector2(gp.x, gp.z);
        float r = Mathf.Max(nodeSnapRadius, viewDist * 0.01f);
        var s = new Snap();

        RoadNode node = graph.FindNode(p, r);
        if (node != null) { s.pos = node.Plan; s.node = node; return s; }

        float t, dist;
        RoadSegment seg = graph.FindSegment(p, segmentSnapPadding, out t, out dist);
        if (seg != null)
        {
            Vector2 q = seg.PlanPoint(t);
            RoadNode a = graph.nodes[seg.nodeA], b = graph.nodes[seg.nodeB];
            if (Vector2.Distance(q, a.Plan) <= r) { s.pos = a.Plan; s.node = a; return s; }
            if (Vector2.Distance(q, b.Plan) <= r) { s.pos = b.Plan; s.node = b; return s; }
            s.pos = q;
            s.seg = seg;
            s.t = t;
            return s;
        }

        float c = building.cellSize;
        s.pos = new Vector2(Mathf.Round(p.x / c) * c, Mathf.Round(p.y / c) * c);
        return s;
    }

    Vector2 SnapControl(Vector3 gp)
    {
        if (controlSnap <= 0.01f) return new Vector2(gp.x, gp.z);
        return new Vector2(Mathf.Round(gp.x / controlSnap) * controlSnap, Mathf.Round(gp.z / controlSnap) * controlSnap);
    }

    // ---------- Drawing (Straight and Curved tools) ----------

    // Which way the new road leaves its start point (the road we just built, or the existing road
    // end we started on). `toward` is where the mouse is, to pick the best arm at a junction.
    bool StartDirection(Vector2 toward, out Vector2 dir)
    {
        dir = Vector2.zero;
        if (chainValid) { dir = chainDir; return true; }
        if (startSnap.node == null) return false;
        float best = 181f;
        bool found = false;
        for (int i = 0; i < startSnap.node.segmentIds.Count; i++)
        {
            Vector2 outward = -graph.segments[startSnap.node.segmentIds[i]].TangentAwayFrom(startSnap.node.id);
            float ang = Vector2.Angle(outward, toward);
            if (ang < best) { best = ang; dir = outward; found = true; }
        }
        return found;
    }

    // The Curved tool. With a direction to follow, the curve leaves the start along it and ends
    // symmetrically at the end point (one click). Without one, or for a very sharp turn, we use the
    // manual bend (bend = true).
    void CurveFrom(Vector2 a, Vector2 b, out bool curved, out Vector2 control, out bool bend)
    {
        curved = false;
        control = Vector2.zero;
        bend = false;
        Vector2 ab = b - a;
        float len = ab.magnitude;
        if (len < 1f) return;
        Vector2 dir;
        if (!StartDirection(ab, out dir)) { bend = true; return; }
        float ang = Vector2.Angle(dir, ab);
        if (ang > curveMaxAngle) { bend = true; return; }
        control = a + dir * (len / (2f * Mathf.Cos(ang * Mathf.Deg2Rad)));
        curved = true;
    }

    void UpdateDraw(Vector3 gp, bool click)
    {
        Snap hover = MakeSnap(gp);
        UpdateGrid(gp);
        previewObject.SetActive(true);

        bool curved = false, bend = false;
        Vector2 control = Vector2.zero;
        if (stage == 1 && curvedShape) CurveFrom(startSnap.pos, hover.pos, out curved, out control, out bend);
        else if (stage == 2) { curved = true; control = SnapControl(gp); }
        bendMode = stage == 1 && bend;

        int key = System.HashCode.Combine(stage, curvedShape ? 1 : 0, typeIndex, graph.version, hover.pos, control, hover.Kind, bend);
        if (key != previewKey)
        {
            previewKey = key;
            RefreshPreview(hover, curved, control, bend);
        }
        if (click) HandleDrawClick(hover, curved, control, bend);
    }

    void HandleDrawClick(Snap hover, bool curved, Vector2 control, bool bend)
    {
        if (stage == 0)
        {
            startSnap = hover;
            chainValid = false;
            stage = 1;
            previewKey = int.MinValue;
            return;
        }
        if (stage == 1)
        {
            if (curvedShape && bend)
            {
                // manual curve: choose the end point first, then bend
                if (Vector2.Distance(startSnap.pos, hover.pos) >= building.cellSize &&
                    !(startSnap.node != null && startSnap.node == hover.node))
                {
                    endSnap = hover;
                    stage = 2;
                    previewKey = int.MinValue;
                }
                return;
            }
            if (eval != null && eval.valid) Commit(eval, curved, control);
            return;
        }
        if (eval != null && eval.valid) Commit(eval, true, control);
    }

    RoadSegment TempSegment(RoadType t, Vector2 a, Vector2 b, bool curved, Vector2 control)
    {
        var s = new RoadSegment
        {
            type = t,
            shape = curved ? RoadShape.Curved : RoadShape.Straight,
            posA = a,
            posB = b,
            control = control
        };
        s.Rebuild(groundFn, sampleSpacing);
        return s;
    }

    void RefreshPreview(Snap hover, bool curved, Vector2 control, bool bend)
    {
        RoadType t = types[typeIndex];
        eval = null;
        reasonText = null;
        warnText = null;
        infoText = t.name + "   " + t.width.ToString("0") + " m wide" + (t.sidewalk > 0f ? " + sidewalks" : "") + ", " + t.lanes +
                   (t.lanes == 1 ? " lane" : " lanes") + ", " + t.speedLimit.ToString("0") + " km/h, $" + t.costPerMetre.ToString("0") + " per m";
        tv.Clear(); tc.Clear(); ti.Clear();
        gv.Clear(); gc.Clear(); gi.Clear();
        float r = markerRadius;
        bool guides = false;

        if (stage >= 1) AddMarker(startSnap, r);

        if (stage == 1 && bend)
        {
            // Manual curve: just a guide line until the end point is chosen.
            RoadSegment tmp = TempSegment(t, startSnap.pos, hover.pos, false, Vector2.zero);
            if (tmp.length > 0.5f) RoadMeshBuilder.AppendRibbon(tv, tc, ti, tmp, groundFn, Neutral);
            if (Vector2.Distance(startSnap.pos, hover.pos) < building.cellSize)
                reasonText = "Too close to the start point";
        }
        else if (stage >= 1)
        {
            Snap end = stage == 2 ? endSnap : hover;
            eval = Evaluate(startSnap, end, curved, control);
            if (eval.seg.length > 0.5f)
                RoadMeshBuilder.AppendRibbon(tv, tc, ti, eval.seg, groundFn, eval.valid ? Good : Bad);
            reasonText = eval.reason;
            warnText = eval.warning;
            infoText += "   " + (curved ? "Curved" : "Straight") + "   Length " + eval.length.ToString("0") + " m   Cost $" + eval.cost.ToString("N0");
            if (stage == 2)
            {
                RoadMeshBuilder.AddDisc(tv, tc, ti, control, r * 0.8f, 0f, Color.white, groundFn);
                RoadMeshBuilder.AddLine(gv, gc, gi, startSnap.pos, control, new Color(1f, 1f, 1f, 0.6f), 8f, groundFn);
                RoadMeshBuilder.AddLine(gv, gc, gi, control, endSnap.pos, new Color(1f, 1f, 1f, 0.6f), 8f, groundFn);
                guides = true;
            }
        }

        AddMarker(stage == 2 ? endSnap : hover, r);
        RoadMeshBuilder.Apply(previewMesh, tv, tc, ti, MeshTopology.Triangles);
        RoadMeshBuilder.Apply(guideMesh, gv, gc, gi, MeshTopology.Lines);
        guideObject.SetActive(guides);
    }

    // Snap ring: green = will connect, yellow = free-floating.
    void AddMarker(Snap s, float r)
    {
        RoadMeshBuilder.AddDisc(tv, tc, ti, s.pos, r, r * 0.6f, s.Kind > 0 ? ConnectRing : FreeRing, groundFn);
    }

    // ---------- Checking a road ----------

    Eval Evaluate(Snap a, Snap b, bool curved, Vector2 control)
    {
        RoadType t = types[typeIndex];
        var e = new Eval { a = a, b = b };
        RoadSegment seg = TempSegment(t, a.pos, b.pos, curved, control);
        e.seg = seg;
        e.length = seg.length;
        e.cost = seg.length * t.costPerMetre;
        float hw = t.FullWidth * 0.5f;   // asphalt + sidewalks
        int n = seg.points.Length;

        if (a.node != null && a.node == b.node) { e.reason = "Start and end are the same point"; return e; }
        if (a.seg != null && a.seg == b.seg) { e.reason = "Start and end are on the same road piece"; return e; }

        float minLen = Mathf.Max(minLength, t.width * minLengthPerWidth);
        if (Vector2.Distance(a.pos, b.pos) < 0.5f || seg.length < minLen)
        { e.reason = "Too short (" + seg.length.ToString("0") + " m, needs " + minLen.ToString("0") + " m)"; return e; }
        if (seg.length > maxLength)
        { e.reason = "Too long (max " + maxLength.ToString("0") + " m)"; return e; }

        // inside the map?
        Vector3 tp = terrain.transform.position;
        Vector3 ts = terrain.terrainData.size;
        float minX = tp.x + mapEdgeMargin + hw, maxX = tp.x + ts.x - mapEdgeMargin - hw;
        float minZ = tp.z + mapEdgeMargin + hw, maxZ = tp.z + ts.z - mapEdgeMargin - hw;
        for (int i = 0; i < n; i++)
        {
            Vector3 p = seg.points[i];
            if (p.x < minX || p.x > maxX || p.z < minZ || p.z > maxZ) { e.reason = "Outside the map"; return e; }
        }

        // curve sharpness
        if (curved)
        {
            float radius = RoadMath.MinRadius(seg.posA, seg.control, seg.posB);
            if (radius < t.minRadius)
            { e.reason = "Curve too sharp (radius " + radius.ToString("0") + " m, needs " + t.minRadius.ToString("0") + " m)"; return e; }
        }

        // steepness, measured over about 10 m so small bumps do not count
        int window = Mathf.Min(Mathf.Max(1, Mathf.RoundToInt(10f / Mathf.Max(sampleSpacing, 0.5f))), n - 1);
        float worst = 0f;
        for (int i = 0; i + window < n; i++)
        {
            float run = Vector2.Distance(RoadMath.P2(seg.points[i]), RoadMath.P2(seg.points[i + window]));
            if (run > 1f) worst = Mathf.Max(worst, Mathf.Abs(seg.points[i + window].y - seg.points[i].y) / run);
        }
        if (worst > maxGrade)
        { e.reason = "Too steep (" + (worst * 100f).ToString("0") + " %, max " + (maxGrade * 100f).ToString("0") + " %)"; return e; }

        // water (the centre line and both edges)
        int stride = Mathf.Max(1, Mathf.RoundToInt(waterCheckSpacing / Mathf.Max(sampleSpacing, 0.5f)));
        for (int i = 0; i < n; i += stride)
        {
            Vector2 r = RoadMeshBuilder.Right(seg, i);
            for (int side = -1; side <= 1; side++)
            {
                float x = seg.points[i].x + r.x * hw * side;
                float z = seg.points[i].z + r.y * hw * side;
                float h = building.Ground(x, z);
                if (h < building.minGroundHeight || building.IsWater(x, z, h))
                { e.reason = "Needs a bridge (not available yet)"; return e; }
            }
        }

        // buildings: footprint and the free space around it
        foreach (var pb in BuildingSystem.All)
        {
            if (pb == null) continue;
            float c = pb.cellSize;
            int g = pb.clearance;
            Vector2 mn = new Vector2((pb.cellX - g) * c, (pb.cellZ - g) * c);
            Vector2 mx = new Vector2((pb.cellX + pb.width + g) * c, (pb.cellZ + pb.depth + g) * c);
            if (RoadMath.PolylineHitsRect(seg.points, hw, mn, mx))
            { e.reason = "Overlaps a building (or the free space around it)"; return e; }
        }

        // other roads (crossing is blocked: end on a road to make a junction)
        foreach (var other in graph.segments.Values)
        {
            if (IsTouching(other, a) || IsTouching(other, b)) continue;
            float need = (hw + other.type.FullWidth * 0.5f) * 0.9f;
            if (seg.boundsMax.x + need < other.boundsMin.x || seg.boundsMin.x - need > other.boundsMax.x ||
                seg.boundsMax.y + need < other.boundsMin.y || seg.boundsMin.y - need > other.boundsMax.y)
                continue;
            if (RoadMath.PolylineDistance(seg.points, 2, other.points, need) < need)
            { e.reason = "Crosses or touches another road (end on it to connect)"; return e; }
        }

        // the same road twice
        if (a.node != null && b.node != null)
        {
            for (int i = 0; i < a.node.segmentIds.Count; i++)
            {
                RoadSegment o = graph.segments[a.node.segmentIds[i]];
                bool same = (o.nodeA == a.node.id && o.nodeB == b.node.id) || (o.nodeB == a.node.id && o.nodeA == b.node.id);
                if (same && Vector2.Distance(o.PlanPoint(0.5f), seg.PlanPoint(0.5f)) < 3f)
                { e.reason = "A road already exists here"; return e; }
            }
        }

        e.warning = JoinWarning(seg, a, b);
        e.valid = true;
        return e;
    }

    // A road that connects at a snap point is allowed to share space with the roads there.
    static bool IsTouching(RoadSegment other, Snap s)
    {
        if (s.seg != null && s.seg == other) return true;
        return s.node != null && (other.nodeA == s.node.id || other.nodeB == s.node.id);
    }

    string JoinWarning(RoadSegment seg, Snap a, Snap b)
    {
        int n = seg.points.Length;
        if (n < 2) return null;
        Vector2 dirStart = RoadMath.P2(seg.points[1] - seg.points[0]).normalized;
        Vector2 dirEnd = RoadMath.P2(seg.points[n - 2] - seg.points[n - 1]).normalized;
        float worst = Mathf.Min(JoinAngle(a, dirStart), JoinAngle(b, dirEnd));
        return worst < minJoinAngle ? "Very sharp join (" + worst.ToString("0") + " degrees)" : null;
    }

    float JoinAngle(Snap s, Vector2 dir)
    {
        float best = 180f;
        if (s.node != null)
        {
            for (int i = 0; i < s.node.segmentIds.Count; i++)
                best = Mathf.Min(best, Vector2.Angle(dir, graph.segments[s.node.segmentIds[i]].TangentAwayFrom(s.node.id)));
        }
        else if (s.seg != null)
        {
            Vector2 tg = s.seg.PlanTangent(s.t);
            best = Mathf.Min(Vector2.Angle(dir, tg), Vector2.Angle(dir, -tg));
        }
        return best;
    }

    // ---------- Placing, splitting, removing ----------

    void Commit(Eval e, bool curved, Vector2 control)
    {
        var cmd = new RoadCommand();
        RoadNode na = ResolveNode(cmd, e.a);
        RoadNode nb = ResolveNode(cmd, e.b);
        RoadSegment s = graph.NewSegment(types[typeIndex], na, nb,
            curved ? RoadShape.Curved : RoadShape.Straight, control, groundFn, sampleSpacing);
        cmd.AddSegment(s);
        Execute(cmd);

        // keep going from the end point, heading the same way the road we just built was heading
        startSnap = new Snap { pos = nb.Plan, node = nb };
        chainDir = -s.TangentAwayFrom(nb.id);
        chainValid = true;
        stage = 1;
        previewKey = int.MinValue;
    }

    RoadNode ResolveNode(RoadCommand cmd, Snap s)
    {
        if (s.node != null) return s.node;
        if (s.seg != null) return SplitSegment(cmd, s.seg, s.t);
        var n = graph.NewNode(new Vector3(s.pos.x, Ground(s.pos.x, s.pos.y), s.pos.y));
        cmd.AddNode(n);
        return n;
    }

    // Cuts a road in two at parameter t and puts a node there (a curve is cut exactly, in two curves).
    RoadNode SplitSegment(RoadCommand cmd, RoadSegment s, float t)
    {
        Vector2 p = s.PlanPoint(t);
        var node = graph.NewNode(new Vector3(p.x, Ground(p.x, p.y), p.y));
        cmd.AddNode(node);
        RoadNode a = graph.nodes[s.nodeA], b = graph.nodes[s.nodeB];
        Vector2 c1 = Vector2.zero, c2 = Vector2.zero;
        if (s.shape == RoadShape.Curved)
        {
            c1 = Vector2.Lerp(s.posA, s.control, t);
            c2 = Vector2.Lerp(s.control, s.posB, t);
        }
        cmd.RemoveSegment(s);
        cmd.AddSegment(graph.NewSegment(s.type, a, node, s.shape, c1, groundFn, sampleSpacing));
        cmd.AddSegment(graph.NewSegment(s.type, node, b, s.shape, c2, groundFn, sampleSpacing));
        return node;
    }

    void UpdateBulldoze(Vector3 gp, bool click)
    {
        gridObject.SetActive(false);
        guideObject.SetActive(false);
        float t, d;
        RoadSegment hit = graph.FindSegment(new Vector2(gp.x, gp.z), segmentSnapPadding + viewDist * 0.004f, out t, out d);
        int key = System.HashCode.Combine(hit != null ? hit.id : -1, graph.version, 77);
        if (key != previewKey)
        {
            previewKey = key;
            hoveredSegment = hit;
            reasonText = null;
            warnText = null;
            tv.Clear(); tc.Clear(); ti.Clear();
            if (hit != null)
            {
                RoadMeshBuilder.AppendRibbon(tv, tc, ti, hit, groundFn, Remove);
                infoText = "Remove " + hit.type.name + " (" + hit.length.ToString("0") + " m)";
            }
            else
            {
                infoText = "Bulldoze: hover a road";
            }
            RoadMeshBuilder.Apply(previewMesh, tv, tc, ti, MeshTopology.Triangles);
        }
        previewObject.SetActive(hoveredSegment != null);

        if (click && hoveredSegment != null)
        {
            var cmd = new RoadCommand();
            RoadNode a = graph.nodes[hoveredSegment.nodeA], b = graph.nodes[hoveredSegment.nodeB];
            cmd.RemoveSegment(hoveredSegment);
            if (a.segmentIds.Count == 1) cmd.RemoveNode(a);
            if (b.segmentIds.Count == 1) cmd.RemoveNode(b);
            hoveredSegment = null;
            previewKey = int.MinValue;
            Execute(cmd);
        }
    }

    // ---------- Undo / redo ----------

    void Execute(RoadCommand cmd)
    {
        cmd.Do(graph);
        undoStack.Add(cmd);
        if (undoStack.Count > maxUndo) undoStack.RemoveAt(0);
        redoStack.Clear();
        SyncViews();
        nodesDirty = true;
    }

    void Undo()
    {
        if (undoStack.Count == 0) return;
        RoadCommand cmd = undoStack[undoStack.Count - 1];
        undoStack.RemoveAt(undoStack.Count - 1);
        cmd.Undo(graph);
        redoStack.Add(cmd);
        AfterHistory();
    }

    void Redo()
    {
        if (redoStack.Count == 0) return;
        RoadCommand cmd = redoStack[redoStack.Count - 1];
        redoStack.RemoveAt(redoStack.Count - 1);
        cmd.Do(graph);
        undoStack.Add(cmd);
        AfterHistory();
    }

    void AfterHistory()
    {
        hoveredSegment = null;
        CancelDrawing();
        SyncViews();
        nodesDirty = true;
    }

    // ---------- Road meshes ----------

    // Makes the road objects match the graph: removes old ones, builds new ones, tints unreachable roads red.
    void SyncViews()
    {
        var dead = new List<int>();
        foreach (var kv in views)
            if (!graph.segments.ContainsKey(kv.Key)) dead.Add(kv.Key);
        for (int i = 0; i < dead.Count; i++)
        {
            DestroyView(views[dead[i]]);
            views.Remove(dead[i]);
        }

        foreach (var seg in graph.segments.Values)
        {
            bool bad = !graph.nodes[seg.nodeA].reachable;
            SegView v;
            if (!views.TryGetValue(seg.id, out v))
            {
                v = CreateView(seg, bad);
                views[seg.id] = v;
            }
            else
            {
                // a road joined or left one of the ends: redo the sidewalks there
                if (v.degA != graph.nodes[seg.nodeA].segmentIds.Count || v.degB != graph.nodes[seg.nodeB].segmentIds.Count)
                    RebuildMarks(v, seg);
                if (v.bad != bad) SetTint(v, seg, bad);
            }
        }
        SyncJunctions();
    }

    // Sidewalks stop short at a junction (3+ roads) and at a sharp corner, so they never run across the other
    // road. A smooth continuation keeps the sidewalk running.
    float WalkInset(RoadNode n, RoadSegment seg)
    {
        int deg = n.segmentIds.Count;
        if (deg < 2) return 0f;
        float reach = 0f;
        for (int i = 0; i < deg; i++)
            reach = Mathf.Max(reach, graph.segments[n.segmentIds[i]].type.FullWidth * 0.5f);
        if (deg >= 3) return reach;
        RoadSegment other = graph.segments[n.segmentIds[0] == seg.id ? n.segmentIds[1] : n.segmentIds[0]];
        float turn = Vector2.Angle(seg.TangentAwayFrom(n.id), -other.TangentAwayFrom(n.id));   // 0 = straight on
        return turn > 12f ? reach : 0f;
    }

    void RebuildMarks(SegView v, RoadSegment seg)
    {
        RoadNode a = graph.nodes[seg.nodeA], b = graph.nodes[seg.nodeB];
        v.degA = a.segmentIds.Count;
        v.degB = b.segmentIds.Count;
        RoadMeshBuilder.BuildMarks(seg, groundFn, v.marksMesh);
        RoadMeshBuilder.BuildSidewalk(seg, groundFn, v.walkMesh, WalkInset(a, seg), WalkInset(b, seg));
    }

    SegView CreateView(RoadSegment seg, bool bad)
    {
        var v = new SegView();
        v.surfaceMesh = new Mesh { name = "Road " + seg.id };
        v.marksMesh = new Mesh { name = "Road marks " + seg.id };
        v.walkMesh = new Mesh { name = "Road sidewalk " + seg.id };
        RoadMeshBuilder.BuildSurface(seg, groundFn, v.surfaceMesh);
        RebuildMarks(v, seg);

        v.root = new GameObject("Road " + seg.id + " " + seg.type.name);
        v.root.transform.SetParent(surfaceRoot, false);
        v.root.AddComponent<MeshFilter>().sharedMesh = v.surfaceMesh;
        v.surfaceRenderer = v.root.AddComponent<MeshRenderer>();
        v.surfaceRenderer.shadowCastingMode = ShadowCastingMode.Off;

        v.marks = new GameObject("Road marks " + seg.id);
        v.marks.transform.SetParent(marksRoot, false);
        v.marks.AddComponent<MeshFilter>().sharedMesh = v.marksMesh;
        v.marksRenderer = v.marks.AddComponent<MeshRenderer>();
        v.marksRenderer.shadowCastingMode = ShadowCastingMode.Off;
        v.marksRenderer.receiveShadows = false;

        v.walk = new GameObject("Road sidewalk " + seg.id);
        v.walk.transform.SetParent(surfaceRoot, false);
        v.walk.AddComponent<MeshFilter>().sharedMesh = v.walkMesh;
        v.walkRenderer = v.walk.AddComponent<MeshRenderer>();
        v.walkRenderer.shadowCastingMode = ShadowCastingMode.Off;

        SetTint(v, seg, bad);
        return v;
    }

    void SetTint(SegView v, RoadSegment seg, bool bad)
    {
        v.bad = bad;
        v.surfaceRenderer.sharedMaterial = SurfaceMaterial(seg.type, bad);
        v.marksRenderer.sharedMaterial = bad ? marksBadMaterial : marksMaterial;
        v.walkRenderer.sharedMaterial = WalkMaterial(bad);
    }

    void DestroyView(SegView v)
    {
        Destroy(v.root);
        Destroy(v.marks);
        Destroy(v.walk);
        Destroy(v.surfaceMesh);
        Destroy(v.marksMesh);
        Destroy(v.walkMesh);
    }

    Material WalkMaterial(bool bad)
    {
        if (walkMats == null)
            walkMats = new[] { NewLit(RoadMeshBuilder.SidewalkColor), NewLit(Color.Lerp(RoadMeshBuilder.SidewalkColor, new Color(0.8f, 0.12f, 0.1f), 0.5f)) };
        return walkMats[bad ? 1 : 0];
    }

    Material Mat(Color c)
    {
        Material m;
        if (!litCache.TryGetValue(c, out m)) { m = NewLit(c); litCache[c] = m; }
        return m;
    }

    // Round asphalt pads at every corner and junction, plus the junction rules: stop lines and arrows
    // painted on the road, and 3D stop signs / traffic lights. Rebuilt whenever the road graph changes.
    void SyncJunctions()
    {
        if (junctionVersion == graph.version) return;
        junctionVersion = graph.version;
        for (int i = 0; i < junctionObjects.Count; i++) if (junctionObjects[i] != null) Destroy(junctionObjects[i]);
        for (int i = 0; i < junctionMeshes.Count; i++) if (junctionMeshes[i] != null) Destroy(junctionMeshes[i]);
        junctionObjects.Clear();
        junctionMeshes.Clear();

        var pv = new List<Vector3>();
        var pc = new List<Color>();
        var pi = new List<int>();
        var signRoot = new GameObject("Road signs");
        junctionObjects.Add(signRoot);

        foreach (var node in graph.nodes.Values)
        {
            int deg = node.segmentIds.Count;
            if (deg < 2) continue;

            // asphalt pad, in the surface of the widest road here
            RoadType widest = null;
            for (int i = 0; i < deg; i++)
            {
                RoadType rt = graph.segments[node.segmentIds[i]].type;
                if (widest == null || rt.width > widest.width) widest = rt;
            }
            var mesh = new Mesh { name = "Road pad " + node.id };
            RoadMeshBuilder.BuildPad(node.Plan, RoadJunctions.PadRadius(graph, node), groundFn, mesh);
            junctionMeshes.Add(mesh);
            var pad = new GameObject("Road pad " + node.id);
            pad.transform.SetParent(surfaceRoot, false);
            pad.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = pad.AddComponent<MeshRenderer>();
            mr.sharedMaterial = SurfaceMaterial(widest, !node.reachable);
            mr.shadowCastingMode = ShadowCastingMode.Off;
            junctionObjects.Add(pad);

            if (deg >= 3)
            {
                Junction j = RoadJunctions.Analyse(graph, node);
                if (j == null) continue;
                RoadJunctions.BuildPaint(j, groundFn, pv, pc, pi);
                RoadJunctions.BuildSigns(j, groundFn, signRoot.transform, Mat);
            }
        }

        if (pv.Count > 0)
        {
            var pm = new Mesh { name = "Junction paint" };
            RoadMeshBuilder.Apply(pm, pv, pc, pi, MeshTopology.Triangles);
            junctionMeshes.Add(pm);
            var po = new GameObject("Junction paint");
            po.transform.SetParent(marksRoot, false);
            po.AddComponent<MeshFilter>().sharedMesh = pm;
            var pr = po.AddComponent<MeshRenderer>();
            pr.sharedMaterial = marksMaterial;
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            junctionObjects.Add(po);
        }
    }

    Material SurfaceMaterial(RoadType t, bool bad)
    {
        Material[] m;
        if (!surfaceMats.TryGetValue(t, out m))
        {
            m = new Material[2];
            m[0] = NewLit(t.surface);
            m[1] = NewLit(Color.Lerp(t.surface, new Color(0.8f, 0.12f, 0.1f), 0.6f));
            surfaceMats[t] = m;
        }
        return m[bad ? 1 : 0];
    }

    static Material NewLit(Color color)
    {
        Material m;
        var rp = GraphicsSettings.currentRenderPipeline;
        if (rp != null && rp.defaultMaterial != null) m = new Material(rp.defaultMaterial);
        else m = new Material(Shader.Find("Standard"));
        m.color = color;
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.05f);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.05f);
        return m;
    }

    // ---------- Grid patch and node markers ----------

    // Faint grid lines draped on the terrain, only around the cursor.
    void UpdateGrid(Vector3 gp)
    {
        gridObject.SetActive(showGrid);
        if (!showGrid) return;
        float c = building.cellSize;
        int cx = Mathf.RoundToInt(gp.x / c), cz = Mathf.RoundToInt(gp.z / c);
        if (cx == gridCX && cz == gridCZ && !gridDirty) return;
        gridCX = cx;
        gridCZ = cz;
        gridDirty = false;

        int R = Mathf.Max(2, gridRadiusCells);
        int n = R * 2;
        var H = new float[n + 1, n + 1];
        for (int j = 0; j <= n; j++)
            for (int i = 0; i <= n; i++)
                H[i, j] = Ground((cx - R + i) * c, (cz - R + j) * c);

        gv.Clear(); gc.Clear(); gi.Clear();
        for (int j = 0; j <= n; j++)           // lines along x
        {
            for (int i = 0; i < n; i++)
            {
                Color col = GridColor(i + 0.5f - R, j - R, R);
                AddGridLine(new Vector3((cx - R + i) * c, H[i, j], (cz - R + j) * c),
                            new Vector3((cx - R + i + 1) * c, H[i + 1, j], (cz - R + j) * c), col);
            }
        }
        for (int i = 0; i <= n; i++)           // lines along z
        {
            for (int j = 0; j < n; j++)
            {
                Color col = GridColor(i - R, j + 0.5f - R, R);
                AddGridLine(new Vector3((cx - R + i) * c, H[i, j], (cz - R + j) * c),
                            new Vector3((cx - R + i) * c, H[i, j + 1], (cz - R + j + 1) * c), col);
            }
        }
        RoadMeshBuilder.Apply(gridMesh, gv, gc, gi, MeshTopology.Lines);
    }

    static Color GridColor(float dx, float dz, int R)
    {
        float d = Mathf.Sqrt(dx * dx + dz * dz) / R;     // fades out towards the edge of the patch
        return new Color(1f, 1f, 1f, Mathf.Clamp01(1.2f - d) * 0.35f);
    }

    void AddGridLine(Vector3 p, Vector3 q, Color col)
    {
        int s = gv.Count;
        gv.Add(p); gv.Add(q);
        gc.Add(col); gc.Add(col);
        gi.Add(s); gi.Add(s + 1);
    }

    // Connected (2+ roads) green, dead end (1) orange ring, isolated red. Shown in road mode only.
    void UpdateNodes()
    {
        nodeObject.SetActive(true);
        float r = markerRadius;
        if (!nodesDirty && nodeVersion == graph.version && Mathf.Approximately(nodeRadiusBuilt, r)) return;
        nodesDirty = false;
        nodeVersion = graph.version;
        nodeRadiusBuilt = r;

        tv.Clear(); tc.Clear(); ti.Clear();
        foreach (var node in graph.nodes.Values)
        {
            int degree = node.segmentIds.Count;
            if (degree >= 2)
                RoadMeshBuilder.AddDisc(tv, tc, ti, node.Plan, r * 0.8f, 0f, new Color(0.25f, 0.9f, 0.4f, 0.95f), groundFn);
            else if (degree == 1)
                RoadMeshBuilder.AddDisc(tv, tc, ti, node.Plan, r, r * 0.55f, new Color(1f, 0.6f, 0.1f, 0.95f), groundFn);
            else
                RoadMeshBuilder.AddDisc(tv, tc, ti, node.Plan, r * 0.8f, 0f, new Color(1f, 0.25f, 0.2f, 0.95f), groundFn);
        }
        RoadMeshBuilder.Apply(nodeMesh, tv, tc, ti, MeshTopology.Triangles);
    }

    // ---------- Toolbar and text (OnGUI) ----------

    static Vector2 ToVirtual(Vector2 screen)
    {
        float s = Screen.height / MenuUI.ScreenH;
        return new Vector2(screen.x / s, (Screen.height - screen.y) / s);
    }

    // The road toolbar sits right above the building bar, so the two never overlap.
    Rect BarRect()
    {
        float row1 = (types.Count + 2) * (TypeW + BtnGap) - BtnGap;   // road types + Junctions + Bulldoze
        float w = row1 + BarPad * 2f;
        float h = BtnH * 2f + BtnGap + BarPad * 2f;
        Rect bb = building.BarRect();
        return new Rect((MenuUI.ScreenW - w) * 0.5f, bb.y - 8f - h, w, h);
    }

    // The "T Roads" button, just right of the building bar (only while road mode is off).
    Rect RoadButtonRect()
    {
        Rect bb = building.BarRect();
        return new Rect(bb.xMax + 12f, bb.y + 12f, 170f, 70f);
    }

    // True when the mouse is over road UI, so BuildingSystem does not treat the click as a map click.
    public static bool OverUI(Vector2 screenMouse)
    {
        RoadSystem r = Instance;
        if (r == null || r.building == null) return false;
        Vector2 v = ToVirtual(screenMouse);
        if (ModeActive) return r.BarRect().Contains(v);
        return !BuildingSystem.ModeActive && r.RoadButtonRect().Contains(v);
    }

    void OnGUI()
    {
        if (PauseMenu.IsOpen || building == null || graph == null || types.Count == 0) return;

        MenuUI.Begin();

        if (graph.nodes.Count > 0)
        {
            string s = "Networks: " + graph.networks + " (" + graph.disconnected + " disconnected)";
            MenuUI.Hint(new Rect(MenuUI.ScreenW - 480f, 100f, 460f, 40f), s,
                graph.disconnected > 0 ? new Color(1f, 0.5f, 0.45f) : new Color(1f, 1f, 1f, 0.85f));
        }

        if (!ModeActive)
        {
            if (!BuildingSystem.ModeActive && MenuUI.ToolButton(RoadButtonRect(), "T  Roads", false))
                SetRoadMode(true);
            MenuUI.End();
            return;
        }

        Rect bar = BarRect();
        MenuUI.Panel(bar.width, bar.height, bar.center.y);

        // row 1: road types, Junctions, Bulldoze
        float x = bar.x + BarPad;
        float y = bar.y + BarPad;
        for (int i = 0; i < types.Count; i++)
        {
            if (MenuUI.ToolButton(new Rect(x, y, TypeW, BtnH), (i + 1) + "  " + types[i].name, cat == Cat.Road && typeIndex == i))
                PickType(i);
            x += TypeW + BtnGap;
        }
        if (MenuUI.ToolButton(new Rect(x, y, TypeW, BtnH), "Junctions", cat == Cat.Junction)) PickCategory(Cat.Junction);
        x += TypeW + BtnGap;
        if (MenuUI.ToolButton(new Rect(x, y, TypeW, BtnH), "Bulldoze", cat == Cat.Bulldoze)) PickCategory(Cat.Bulldoze);

        // row 2: what to pick next (left), grid / undo / redo (right)
        y += BtnH + BtnGap;
        x = bar.x + BarPad;
        if (cat == Cat.Road)
        {
            if (MenuUI.ToolButton(new Rect(x, y, ToolW, BtnH), "Straight", shapeChosen && !curvedShape)) PickShape(false);
            x += ToolW + BtnGap;
            if (MenuUI.ToolButton(new Rect(x, y, ToolW, BtnH), "Curved", shapeChosen && curvedShape)) PickShape(true);
        }
        else if (cat == Cat.Junction)
        {
            for (int j = 0; j < junctionNames.Length; j++)
            {
                if (MenuUI.ToolButton(new Rect(x, y, ToolW, BtnH), junctionNames[j], junctionPick == j)) junctionPick = j;
                x += ToolW + BtnGap;
            }
        }
        x = bar.xMax - BarPad - (3 * (ToolW + BtnGap) - BtnGap);
        if (MenuUI.ToolButton(new Rect(x, y, ToolW, BtnH), "G  Grid", showGrid)) { showGrid = !showGrid; gridDirty = true; }
        x += ToolW + BtnGap;
        if (MenuUI.ToolButton(new Rect(x, y, ToolW, BtnH), "Undo", false)) Undo();
        x += ToolW + BtnGap;
        if (MenuUI.ToolButton(new Rect(x, y, ToolW, BtnH), "Redo", false)) Redo();

        // hint lines
        bool drawing = cat == Cat.Road && shapeChosen;
        float cx = MenuUI.ScreenW * 0.5f;
        string top;
        if (drawing || cat == Cat.Bulldoze) top = infoText ?? "";
        else if (cat == Cat.Road) top = types[typeIndex].name + ": now choose Straight or Curved";
        else if (cat == Cat.Junction)
            top = (junctionPick >= 0 && junctionPick < junctionNames.Length ? junctionNames[junctionPick] : "Junctions") + " - coming soon";
        else top = "Choose a road type, Junctions or Bulldoze";
        MenuUI.Hint(new Rect(cx - 800f, 20f, 1600f, 40f), top, Color.white);
        if (drawing)
        {
            if (reasonText != null)
                MenuUI.Hint(new Rect(cx - 800f, 60f, 1600f, 40f), reasonText, new Color(1f, 0.45f, 0.4f));
            else if (warnText != null)
                MenuUI.Hint(new Rect(cx - 800f, 60f, 1600f, 40f), warnText, new Color(1f, 0.85f, 0.3f));
            else if (eval != null && eval.valid)
                MenuUI.Hint(new Rect(cx - 800f, 60f, 1600f, 40f), "OK - click to place", new Color(0.4f, 1f, 0.55f));
        }

        string help;
        if (cat == Cat.Bulldoze)
            help = "Click any road to remove it    Ctrl+Z undo    Right-click / Esc back";
        else if (cat == Cat.None)
            help = "1-" + types.Count + " pick a road type    Esc / T leave road mode";
        else if (cat == Cat.Junction)
            help = "Junction pieces will be added later    Right-click / Esc back";
        else if (!shapeChosen)
            help = "Pick Straight or Curved (or press Tab)    Right-click / Esc back";
        else if (stage == 0)
            help = "Click to start    green ring = connects, yellow = free-floating    Tab Straight / Curved    G grid    Esc back";
        else if (!curvedShape)
            help = "Click to place (keeps going from the end)    Right-click / Esc finish";
        else if (stage == 2)
            help = "Move to bend, click to confirm    Right-click cancel";
        else if (bendMode)
            help = "Click the end point, then move the mouse to bend the road    Right-click cancel";
        else
            help = "Click to place a smooth curve (follows the road's direction)    Right-click / Esc finish";
        MenuUI.Hint(new Rect(cx - 800f, bar.y - 50f, 1600f, 40f), help, new Color(1f, 1f, 1f, 0.85f));

        MenuUI.End();
    }
}
