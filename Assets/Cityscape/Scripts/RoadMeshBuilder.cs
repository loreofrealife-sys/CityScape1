using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Turns road segments into meshes. Nothing here knows about input or the graph.
//
//   Surface   the asphalt ribbon, a few vertices across so it follows the ground sideways too
//   Marks     dashed centre / double centre / lane lines / median, as flat vertex-coloured strips
//   Discs, lines  helpers for node markers, the grid patch and the preview
//
// Everything is built at ground height. RoadSystem lifts whole groups a little above the ground
// (more when zoomed out) so nothing flickers against the terrain.
public static class RoadMeshBuilder
{
    public static readonly Color MarkWhite = new Color(0.92f, 0.92f, 0.88f, 1f);
    public static readonly Color MarkYellow = new Color(0.95f, 0.78f, 0.15f, 1f);
    public static readonly Color MedianColor = new Color(0.45f, 0.50f, 0.40f, 1f);
    public static readonly Color SidewalkColor = new Color(0.64f, 0.64f, 0.61f, 1f);
    public static readonly Color CurbColor = new Color(0.80f, 0.80f, 0.77f, 1f);

    // Sideways direction at sample i (x, z).
    public static Vector2 Right(RoadSegment s, int i)
    {
        int n = s.points.Length;
        Vector3 a = s.points[Mathf.Max(i - 1, 0)];
        Vector3 b = s.points[Mathf.Min(i + 1, n - 1)];
        Vector2 f = new Vector2(b.x - a.x, b.z - a.z);
        if (f.sqrMagnitude < 1e-8f) return new Vector2(1f, 0f);
        f.Normalize();
        return new Vector2(f.y, -f.x);
    }

    // Position and sideways direction at a distance along the road.
    static void Frame(RoadSegment s, float d, out Vector2 pos, out Vector2 right)
    {
        int n = s.points.Length;
        int lo = 0, hi = n - 2;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (s.along[mid] <= d) lo = mid; else hi = mid - 1;
        }
        int i = lo;
        float span = s.along[i + 1] - s.along[i];
        float f = span > 1e-5f ? Mathf.Clamp01((d - s.along[i]) / span) : 0f;
        Vector3 p = Vector3.Lerp(s.points[i], s.points[i + 1], f);
        pos = new Vector2(p.x, p.z);
        right = Vector2.Lerp(Right(s, i), Right(s, i + 1), f);
        right = right.sqrMagnitude > 1e-6f ? right.normalized : Right(s, i);
    }

    public static void Apply(Mesh m, List<Vector3> v, List<Color> c, List<int> idx, MeshTopology topology)
    {
        m.Clear();
        m.indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        m.SetVertices(v);
        m.SetColors(c);
        m.SetIndices(idx, topology, 0);
        m.RecalculateBounds();
    }

    // ---------- surface ----------

    public static void AppendRibbon(List<Vector3> v, List<Color> c, List<int> idx, RoadSegment s,
                                    System.Func<float, float, float> ground, Color color)
    {
        int n = s.points.Length;
        if (n < 2) return;
        float width = s.type.width;
        float hw = width * 0.5f;
        int across = Mathf.Max(2, Mathf.CeilToInt(width / 6f) + 1);
        int start = v.Count;

        for (int i = 0; i < n; i++)
        {
            Vector2 r = Right(s, i);
            for (int k = 0; k < across; k++)
            {
                float off = -hw + width * k / (across - 1);
                float x = s.points[i].x + r.x * off;
                float z = s.points[i].z + r.y * off;
                v.Add(new Vector3(x, ground(x, z), z));
                c.Add(color);
            }
        }
        for (int i = 0; i < n - 1; i++)
        {
            for (int k = 0; k < across - 1; k++)
            {
                int a = start + i * across + k;     // near, left
                int b = a + 1;                      // near, right
                int a2 = a + across;                // far, left
                int b2 = b + across;                // far, right
                idx.Add(a); idx.Add(a2); idx.Add(b2);
                idx.Add(a); idx.Add(b2); idx.Add(b);
            }
        }
    }

    // The lit asphalt mesh of one segment.
    public static void BuildSurface(RoadSegment s, System.Func<float, float, float> ground, Mesh mesh)
    {
        var v = new List<Vector3>();
        var c = new List<Color>();
        var idx = new List<int>();
        AppendRibbon(v, c, idx, s, ground, Color.white);
        Apply(mesh, v, c, idx, MeshTopology.Triangles);
        mesh.RecalculateNormals();
    }

    // ---------- markings ----------

    // Lane markings of one segment (the sidewalks are a separate raised 3D mesh, see BuildSidewalk).
    public static void BuildMarks(RoadSegment s, System.Func<float, float, float> ground, Mesh mesh)
    {
        mesh.Clear();
        RoadType t = s.type;
        if (s.points.Length < 2) return;

        var v = new List<Vector3>();
        var c = new List<Color>();
        var idx = new List<int>();

        float hw = t.width * 0.5f;

        // lane markings (keep junction areas plain)
        float inset = Mathf.Min(hw * 0.6f, s.length * 0.25f);
        float d0 = inset, d1 = s.length - inset;
        if (t.marking != RoadMarking.None && d1 - d0 >= 1f)
        {
            switch (t.marking)
            {
                case RoadMarking.DashedCentre:
                    Dashed(v, c, idx, s, ground, 0f, 0.18f, d0, d1, 3f, 5f, MarkWhite);
                    break;

                case RoadMarking.DoubleCentre:
                    Strip(v, c, idx, s, ground, -0.18f, 0.12f, d0, d1, MarkYellow);
                    Strip(v, c, idx, s, ground, 0.18f, 0.12f, d0, d1, MarkYellow);
                    break;

                case RoadMarking.LanesAndMedian:
                    {
                        float median = Mathf.Max(0f, t.median);
                        if (median > 0.1f)
                        {
                            Strip(v, c, idx, s, ground, 0f, median, d0, d1, MedianColor);
                            Strip(v, c, idx, s, ground, -median * 0.5f, 0.25f, d0, d1, MarkWhite);
                            Strip(v, c, idx, s, ground, median * 0.5f, 0.25f, d0, d1, MarkWhite);
                        }
                        int perSide = Mathf.Max(1, t.lanes / 2);
                        float laneWidth = (t.width - median) / (perSide * 2f);
                        for (int side = -1; side <= 1; side += 2)
                            for (int k = 1; k < perSide; k++)
                                Dashed(v, c, idx, s, ground, side * (median * 0.5f + laneWidth * k), 0.15f, d0, d1, 3f, 5f, MarkWhite);
                        Strip(v, c, idx, s, ground, -(hw - 0.5f), 0.2f, d0, d1, MarkWhite);
                        Strip(v, c, idx, s, ground, hw - 0.5f, 0.2f, d0, d1, MarkWhite);
                    }
                    break;
            }
        }
        if (v.Count == 0) return;
        Apply(mesh, v, c, idx, MeshTopology.Triangles);
    }

    // ---------- 3D sidewalks and junction pads (lit meshes) ----------

    public const float SidewalkHeight = 0.16f;

    static void Tri(List<Vector3> v, List<int> idx, int a, int b, int c, Vector3 face)
    {
        Vector3 n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
        if (Vector3.Dot(n, face) >= 0f) { idx.Add(a); idx.Add(b); idx.Add(c); }
        else { idx.Add(a); idx.Add(c); idx.Add(b); }
    }

    static void QuadFace(List<Vector3> v, List<int> idx, int a, int b, int c, int d, Vector3 face)
    {
        Tri(v, idx, a, b, c, face);
        Tri(v, idx, a, c, d, face);
    }

    // A raised pavement with a curb face on each side of the road. insetA / insetB shorten it at the two
    // ends so it stops before a junction or corner instead of running across the other road.
    public static void BuildSidewalk(RoadSegment s, System.Func<float, float, float> ground, Mesh mesh,
                                     float insetA, float insetB)
    {
        mesh.Clear();
        RoadType t = s.type;
        if (t.sidewalk <= 0.05f || s.points.Length < 2) return;
        float d0 = Mathf.Min(insetA, s.length * 0.4f);
        float d1 = s.length - Mathf.Min(insetB, s.length * 0.4f);
        if (d1 - d0 < 1f) return;

        float hw = t.width * 0.5f, sw = t.sidewalk, H = SidewalkHeight;
        int pieces = Mathf.Max(1, Mathf.CeilToInt((d1 - d0) / 2.5f));
        var v = new List<Vector3>();
        var idx = new List<int>();

        for (int side = -1; side <= 1; side += 2)
        {
            int first = v.Count;
            // 6 vertices per ring: curb face (bottom, top), pavement top (inner, outer), outer face (top, bottom)
            for (int i = 0; i <= pieces; i++)
            {
                Vector2 pos, right;
                Frame(s, Mathf.Lerp(d0, d1, i / (float)pieces), out pos, out right);
                Vector2 p0 = pos + right * (side * hw);
                Vector2 p1 = pos + right * (side * (hw + sw));
                float g0 = ground(p0.x, p0.y), g1 = ground(p1.x, p1.y);
                Vector3 a0 = new Vector3(p0.x, g0, p0.y), a1 = new Vector3(p0.x, g0 + H, p0.y);
                Vector3 b1 = new Vector3(p1.x, g1 + H, p1.y), b0 = new Vector3(p1.x, g1 - 0.25f, p1.y);
                v.Add(a0); v.Add(a1);
                v.Add(a1); v.Add(b1);
                v.Add(b1); v.Add(b0);
            }
            for (int i = 0; i < pieces; i++)
            {
                int r0 = first + i * 6, r1 = r0 + 6;
                Vector2 pos, right;
                Frame(s, Mathf.Lerp(d0, d1, (i + 0.5f) / pieces), out pos, out right);
                Vector3 inward = new Vector3(-right.x * side, 0f, -right.y * side);
                QuadFace(v, idx, r0, r0 + 1, r1 + 1, r1, inward);                  // curb face (towards the road)
                QuadFace(v, idx, r0 + 2, r0 + 3, r1 + 3, r1 + 2, Vector3.up);      // pavement top
                QuadFace(v, idx, r0 + 4, r0 + 5, r1 + 5, r1 + 4, -inward);         // outer face
            }

            // end caps, so the pavement is not hollow when you look at its end
            for (int end = 0; end < 2; end++)
            {
                int r = first + (end == 0 ? 0 : pieces * 6);
                Vector2 pos, right;
                Frame(s, end == 0 ? d0 : d1, out pos, out right);
                Vector3 fwd = new Vector3(-right.y, 0f, right.x) * (end == 0 ? -1f : 1f);
                int n = v.Count;
                v.Add(v[r]); v.Add(v[r + 1]); v.Add(v[r + 4]); v.Add(v[r + 5]);
                QuadFace(v, idx, n, n + 1, n + 2, n + 3, fwd);
            }
        }
        mesh.Clear();
        mesh.indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(v);
        mesh.SetTriangles(idx, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
    }

    // A round asphalt pad that fills the corner where roads meet.
    public static void BuildPad(Vector2 center, float radius, System.Func<float, float, float> ground, Mesh mesh)
    {
        const int n = 28;
        var v = new List<Vector3>();
        var idx = new List<int>();
        v.Add(new Vector3(center.x, ground(center.x, center.y) + 0.03f, center.y));
        for (int k = 0; k < n; k++)
        {
            float a = k * Mathf.PI * 2f / n;
            float x = center.x + Mathf.Cos(a) * radius, z = center.y + Mathf.Sin(a) * radius;
            v.Add(new Vector3(x, ground(x, z) + 0.03f, z));
        }
        for (int k = 0; k < n; k++)
            Tri(v, idx, 0, k + 1, (k + 1) % n + 1, Vector3.up);
        mesh.Clear();
        mesh.SetVertices(v);
        mesh.SetTriangles(idx, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
    }

    // A flat strip along the road between two distances; offset is sideways from the centre line.
    static void Strip(List<Vector3> v, List<Color> c, List<int> idx, RoadSegment s,
                      System.Func<float, float, float> ground,
                      float offset, float width, float from, float to, Color color)
    {
        int pieces = Mathf.Max(1, Mathf.CeilToInt((to - from) / 2.5f));
        int start = v.Count;
        for (int i = 0; i <= pieces; i++)
        {
            float d = Mathf.Lerp(from, to, i / (float)pieces);
            Vector2 pos, right;
            Frame(s, d, out pos, out right);
            for (int side = -1; side <= 1; side += 2)
            {
                float o = offset + side * width * 0.5f;
                float x = pos.x + right.x * o;
                float z = pos.y + right.y * o;
                v.Add(new Vector3(x, ground(x, z), z));
                c.Add(color);
            }
        }
        for (int i = 0; i < pieces; i++)
        {
            int a = start + i * 2;      // near left, near right, far left, far right
            idx.Add(a); idx.Add(a + 2); idx.Add(a + 3);
            idx.Add(a); idx.Add(a + 3); idx.Add(a + 1);
        }
    }

    static void Dashed(List<Vector3> v, List<Color> c, List<int> idx, RoadSegment s,
                       System.Func<float, float, float> ground,
                       float offset, float width, float from, float to, float on, float off, Color color)
    {
        for (float d = from; d < to; d += on + off)
        {
            float e = Mathf.Min(d + on, to);
            if (e - d < 0.3f) break;
            Strip(v, c, idx, s, ground, offset, width, d, e, color);
        }
    }

    // ---------- discs and lines (node markers, snap rings, grid) ----------

    // A filled disc, or a ring when inner > 0, laid on the ground.
    public static void AddDisc(List<Vector3> v, List<Color> c, List<int> idx, Vector2 center,
                               float outer, float inner, Color color, System.Func<float, float, float> ground)
    {
        const int N = 20;
        bool ring = inner > 0.01f;
        int start = v.Count;
        for (int i = 0; i < N; i++)
        {
            float a = i * Mathf.PI * 2f / N;
            float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
            float x = center.x + cs * outer, z = center.y + sn * outer;
            v.Add(new Vector3(x, ground(x, z), z));
            c.Add(color);
            if (ring)
            {
                x = center.x + cs * inner;
                z = center.y + sn * inner;
                v.Add(new Vector3(x, ground(x, z), z));
                c.Add(color);
            }
        }
        if (ring)
        {
            for (int i = 0; i < N; i++)
            {
                int a0 = start + i * 2, a1 = start + ((i + 1) % N) * 2;
                idx.Add(a0); idx.Add(a1); idx.Add(a1 + 1);
                idx.Add(a0); idx.Add(a1 + 1); idx.Add(a0 + 1);
            }
        }
        else
        {
            int mid = v.Count;
            v.Add(new Vector3(center.x, ground(center.x, center.y), center.y));
            c.Add(color);
            for (int i = 0; i < N; i++)
            {
                idx.Add(mid); idx.Add(start + i); idx.Add(start + (i + 1) % N);
            }
        }
    }

    // A line draped on the ground (for MeshTopology.Lines).
    public static void AddLine(List<Vector3> v, List<Color> c, List<int> idx, Vector2 a, Vector2 b,
                               Color color, float step, System.Func<float, float, float> ground)
    {
        int pieces = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / Mathf.Max(step, 0.5f)));
        Vector2 prev = a;
        for (int i = 1; i <= pieces; i++)
        {
            Vector2 q = Vector2.Lerp(a, b, i / (float)pieces);
            int s = v.Count;
            v.Add(new Vector3(prev.x, ground(prev.x, prev.y), prev.y));
            v.Add(new Vector3(q.x, ground(q.x, q.y), q.y));
            c.Add(color); c.Add(color);
            idx.Add(s); idx.Add(s + 1);
            prev = q;
        }
    }
}
