using System.Collections.Generic;
using UnityEngine;

// The road network as a graph. No rendering and no input in here.
//
//   RoadNode     a point where roads start, end or meet
//   RoadSegment  one piece of road between two nodes: straight, or a quadratic Bezier curve
//                with one control point. Holds its sampled points (ground followed every ~2.5 m).
//   RoadCommand  a list of "add / remove node / segment" steps, so everything can be undone and redone
//   RoadGraph    the nodes and segments, plus connectivity (which roads are reachable from the first road)
//
// Made to grow: a roundabout later is a set of Curved segments around a node with a different
// RoadNodeKind, and RoadSegment.Rebuild is the only place that turns a segment into points.
//
// RoadGraph.OverlapsCells(...) is used by BuildingSystem to refuse buildings on top of roads.

public class RoadNode
{
    public int id;
    public Vector3 position;               // x, z = place on the map, y = ground height
    public RoadNodeKind kind = RoadNodeKind.Plain;
    public readonly List<int> segmentIds = new List<int>();

    [System.NonSerialized] public int network = -1;     // set by RoadGraph.Recompute
    [System.NonSerialized] public bool reachable = true;

    public Vector2 Plan { get { return new Vector2(position.x, position.z); } }
}

public class RoadSegment
{
    public int id;
    public RoadType type;
    public RoadShape shape;
    public int nodeA, nodeB;
    public Vector2 posA, posB;             // end points (x, z)
    public Vector2 control;                // Bezier control point (x, z), only used when shape is Curved

    public float length;                   // cached length of the sampled points, metres
    public Vector3[] points = new Vector3[0];   // sampled centre line, y = ground height
    public float[] ts = new float[0];           // Bezier parameter 0..1 at each sample
    public float[] along = new float[0];        // distance along the road at each sample
    public Vector2 boundsMin, boundsMax;        // box around the sampled points (x, z)

    public Vector2 PlanPoint(float t)
    {
        if (shape == RoadShape.Straight)
            return Vector2.Lerp(posA, posB, t);
        float u = 1f - t;
        return u * u * posA + 2f * u * t * control + t * t * posB;
    }

    public Vector2 PlanTangent(float t)
    {
        Vector2 d = shape == RoadShape.Straight
            ? posB - posA
            : 2f * (1f - t) * (control - posA) + 2f * t * (posB - control);
        if (d.sqrMagnitude < 1e-8f) d = posB - posA;
        return d.sqrMagnitude > 1e-8f ? d.normalized : Vector2.right;
    }

    // Direction the road leaves the given node in.
    public Vector2 TangentAwayFrom(int nodeId)
    {
        int n = points.Length;
        if (n < 2) return Vector2.right;
        Vector2 d = nodeId == nodeA
            ? RoadMath.P2(points[1] - points[0])
            : RoadMath.P2(points[n - 2] - points[n - 1]);
        return d.sqrMagnitude > 1e-8f ? d.normalized : Vector2.right;
    }

    // Samples the road every `spacing` metres, following the ground.
    public void Rebuild(System.Func<float, float, float> ground, float spacing)
    {
        const int fine = 48;
        int steps = shape == RoadShape.Straight ? 1 : fine;
        var cum = new float[steps + 1];
        Vector2 prev = posA;
        for (int i = 1; i <= steps; i++)
        {
            Vector2 p = PlanPoint(i / (float)steps);
            cum[i] = cum[i - 1] + Vector2.Distance(prev, p);
            prev = p;
        }
        float planLength = cum[steps];
        int n = Mathf.Max(2, Mathf.CeilToInt(planLength / Mathf.Max(spacing, 0.5f)) + 1);

        points = new Vector3[n];
        ts = new float[n];
        along = new float[n];

        int k = 0;
        for (int i = 0; i < n; i++)
        {
            // evenly spaced along the road (not evenly spaced in the Bezier parameter)
            float target = planLength * i / (n - 1);
            while (k < steps - 1 && cum[k + 1] < target) k++;
            float span = cum[k + 1] - cum[k];
            float f = span > 1e-5f ? Mathf.Clamp01((target - cum[k]) / span) : 0f;
            float t = (k + f) / steps;
            ts[i] = t;
            Vector2 p = PlanPoint(t);
            points[i] = new Vector3(p.x, ground(p.x, p.y), p.y);
        }

        length = 0f;
        along[0] = 0f;
        boundsMin = new Vector2(points[0].x, points[0].z);
        boundsMax = boundsMin;
        for (int i = 1; i < n; i++)
        {
            length += Vector3.Distance(points[i - 1], points[i]);
            along[i] = length;
            boundsMin = Vector2.Min(boundsMin, new Vector2(points[i].x, points[i].z));
            boundsMax = Vector2.Max(boundsMax, new Vector2(points[i].x, points[i].z));
        }
    }

    // Distance from a point to the centre line, with the Bezier parameter and the closest point.
    public float DistanceTo(Vector2 p, out float t, out Vector2 closest)
    {
        float best = float.MaxValue;
        t = 0f;
        closest = posA;
        for (int i = 0; i < points.Length - 1; i++)
        {
            Vector2 a = new Vector2(points[i].x, points[i].z);
            Vector2 b = new Vector2(points[i + 1].x, points[i + 1].z);
            Vector2 ab = b - a;
            float l2 = ab.sqrMagnitude;
            float f = l2 > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2) : 0f;
            Vector2 q = a + ab * f;
            float d = (p - q).sqrMagnitude;
            if (d < best)
            {
                best = d;
                closest = q;
                t = Mathf.Lerp(ts[i], ts[i + 1], f);
            }
        }
        return Mathf.Sqrt(best);
    }
}

// One undoable change to the network: an ordered list of "add / remove" steps.
public class RoadCommand
{
    struct Op
    {
        public bool add;
        public RoadNode node;
        public RoadSegment seg;
    }

    readonly List<Op> ops = new List<Op>();

    public void AddNode(RoadNode n) { ops.Add(new Op { add = true, node = n }); }
    public void RemoveNode(RoadNode n) { ops.Add(new Op { add = false, node = n }); }
    public void AddSegment(RoadSegment s) { ops.Add(new Op { add = true, seg = s }); }
    public void RemoveSegment(RoadSegment s) { ops.Add(new Op { add = false, seg = s }); }

    public void Do(RoadGraph g)
    {
        for (int i = 0; i < ops.Count; i++)
            Apply(g, ops[i], false);
        g.Recompute();
    }

    public void Undo(RoadGraph g)
    {
        for (int i = ops.Count - 1; i >= 0; i--)
            Apply(g, ops[i], true);
        g.Recompute();
    }

    static void Apply(RoadGraph g, Op op, bool invert)
    {
        bool add = op.add != invert;
        if (op.node != null)
        {
            if (add) g.AddNode(op.node); else g.RemoveNode(op.node);
        }
        else
        {
            if (add) g.AddSegment(op.seg); else g.RemoveSegment(op.seg);
        }
    }
}

public class RoadGraph
{
    // The graph of the running game. BuildingSystem asks it about roads through OverlapsCells.
    public static RoadGraph Current;

    public readonly Dictionary<int, RoadNode> nodes = new Dictionary<int, RoadNode>();
    public readonly Dictionary<int, RoadSegment> segments = new Dictionary<int, RoadSegment>();

    public int version;           // goes up on every change
    public int sourceId;          // the "source" node: roads are connected if they can be reached from it
    public int networks;          // groups of roads that touch each other
    public int disconnected;      // groups that cannot be reached from the source

    int nextNodeId = 1, nextSegmentId = 1;

    // ---------- creating (not added to the graph until a RoadCommand does it) ----------

    public RoadNode NewNode(Vector3 position)
    {
        return new RoadNode { id = nextNodeId++, position = position };
    }

    public RoadSegment NewSegment(RoadType type, RoadNode a, RoadNode b, RoadShape shape, Vector2 control,
                                  System.Func<float, float, float> ground, float spacing)
    {
        var s = new RoadSegment
        {
            id = nextSegmentId++,
            type = type,
            shape = shape,
            nodeA = a.id,
            nodeB = b.id,
            posA = a.Plan,
            posB = b.Plan,
            control = control
        };
        s.Rebuild(ground, spacing);
        return s;
    }

    // ---------- changing (used by RoadCommand) ----------

    public void AddNode(RoadNode n) { nodes[n.id] = n; }
    public void RemoveNode(RoadNode n) { nodes.Remove(n.id); }

    public void AddSegment(RoadSegment s)
    {
        segments[s.id] = s;
        nodes[s.nodeA].segmentIds.Add(s.id);
        nodes[s.nodeB].segmentIds.Add(s.id);
    }

    public void RemoveSegment(RoadSegment s)
    {
        segments.Remove(s.id);
        nodes[s.nodeA].segmentIds.Remove(s.id);
        nodes[s.nodeB].segmentIds.Remove(s.id);
    }

    // ---------- queries ----------

    public RoadNode FindNode(Vector2 p, float radius)
    {
        RoadNode best = null;
        float bestSqr = radius * radius;
        foreach (var n in nodes.Values)
        {
            float d = (n.Plan - p).sqrMagnitude;
            if (d <= bestSqr) { bestSqr = d; best = n; }
        }
        return best;
    }

    // The segment whose road surface is under (or within `padding` metres of) the point.
    public RoadSegment FindSegment(Vector2 p, float padding, out float t, out float dist)
    {
        RoadSegment best = null;
        float bestDist = float.MaxValue;
        t = 0f;
        dist = 0f;
        foreach (var s in segments.Values)
        {
            float reach = s.type.FullWidth * 0.5f + padding;
            if (p.x < s.boundsMin.x - reach || p.x > s.boundsMax.x + reach ||
                p.y < s.boundsMin.y - reach || p.y > s.boundsMax.y + reach)
                continue;
            float st;
            Vector2 q;
            float d = s.DistanceTo(p, out st, out q);
            if (d > reach || d >= bestDist) continue;
            bestDist = d;
            best = s;
            t = st;
            dist = d;
        }
        return best;
    }

    // ---------- connectivity ----------

    // Flood fill from the source node. Network 0 is the one the source is in.
    public void Recompute()
    {
        version++;
        if (!nodes.ContainsKey(sourceId))
        {
            sourceId = 0;
            foreach (var n in nodes.Values)
                if (sourceId == 0 || n.id < sourceId) sourceId = n.id;
        }

        foreach (var n in nodes.Values) n.network = -1;
        networks = 0;
        if (sourceId != 0)
        {
            Flood(nodes[sourceId], 0);
            networks = 1;
        }
        foreach (var n in nodes.Values)
        {
            if (n.network < 0)
            {
                Flood(n, networks);
                networks++;
            }
        }
        disconnected = Mathf.Max(0, networks - 1);
        foreach (var n in nodes.Values) n.reachable = n.network == 0;
    }

    void Flood(RoadNode start, int network)
    {
        var stack = new Stack<RoadNode>();
        start.network = network;
        stack.Push(start);
        while (stack.Count > 0)
        {
            RoadNode n = stack.Pop();
            for (int i = 0; i < n.segmentIds.Count; i++)
            {
                RoadSegment s = segments[n.segmentIds[i]];
                RoadNode o = nodes[s.nodeA == n.id ? s.nodeB : s.nodeA];
                if (o.network < 0)
                {
                    o.network = network;
                    stack.Push(o);
                }
            }
        }
    }

    // ---------- hook for BuildingSystem ----------

    // True if any road touches the rectangle of cells (cellX, cellZ) to (cellX + w, cellZ + d).
    public static bool OverlapsCells(int cellX, int cellZ, int w, int d, float cellSize)
    {
        RoadGraph g = Current;
        if (g == null) return false;
        Vector2 min = new Vector2(cellX * cellSize, cellZ * cellSize);
        Vector2 max = new Vector2((cellX + w) * cellSize, (cellZ + d) * cellSize);
        foreach (var s in g.segments.Values)
        {
            float hw = s.type.FullWidth * 0.5f;
            if (s.boundsMax.x + hw < min.x || s.boundsMin.x - hw > max.x ||
                s.boundsMax.y + hw < min.y || s.boundsMin.y - hw > max.y)
                continue;
            if (RoadMath.PolylineHitsRect(s.points, hw, min, max))
                return true;
        }
        return false;
    }
}

// Small geometry helpers (all in the x, z plane).
public static class RoadMath
{
    public static Vector2 P2(Vector3 v) { return new Vector2(v.x, v.z); }

    public static float PointSegmentDistanceSqr(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float l2 = ab.sqrMagnitude;
        float f = l2 > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2) : 0f;
        return (p - (a + ab * f)).sqrMagnitude;
    }

    public static float PointRectDistance(Vector2 p, Vector2 min, Vector2 max)
    {
        float dx = Mathf.Max(Mathf.Max(min.x - p.x, 0f), p.x - max.x);
        float dz = Mathf.Max(Mathf.Max(min.y - p.y, 0f), p.y - max.y);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    static bool Clip(float p, float q, ref float t0, ref float t1)
    {
        if (Mathf.Abs(p) < 1e-9f) return q >= 0f;
        float r = q / p;
        if (p < 0f)
        {
            if (r > t1) return false;
            if (r > t0) t0 = r;
        }
        else
        {
            if (r < t0) return false;
            if (r < t1) t1 = r;
        }
        return true;
    }

    public static bool SegmentIntersectsRect(Vector2 a, Vector2 b, Vector2 min, Vector2 max)
    {
        float t0 = 0f, t1 = 1f;
        Vector2 d = b - a;
        return Clip(-d.x, a.x - min.x, ref t0, ref t1) && Clip(d.x, max.x - a.x, ref t0, ref t1) &&
               Clip(-d.y, a.y - min.y, ref t0, ref t1) && Clip(d.y, max.y - a.y, ref t0, ref t1);
    }

    public static float SegmentRectDistance(Vector2 a, Vector2 b, Vector2 min, Vector2 max)
    {
        if (SegmentIntersectsRect(a, b, min, max)) return 0f;
        float d = Mathf.Min(PointRectDistance(a, min, max), PointRectDistance(b, min, max));
        Vector2 c1 = new Vector2(max.x, min.y), c3 = new Vector2(min.x, max.y);
        d = Mathf.Min(d, Mathf.Sqrt(PointSegmentDistanceSqr(min, a, b)));
        d = Mathf.Min(d, Mathf.Sqrt(PointSegmentDistanceSqr(c1, a, b)));
        d = Mathf.Min(d, Mathf.Sqrt(PointSegmentDistanceSqr(max, a, b)));
        d = Mathf.Min(d, Mathf.Sqrt(PointSegmentDistanceSqr(c3, a, b)));
        return d;
    }

    // Does a road of half-width `radius` along these points touch the rectangle?
    public static bool PolylineHitsRect(Vector3[] pts, float radius, Vector2 min, Vector2 max)
    {
        for (int i = 0; i < pts.Length - 1; i++)
            if (SegmentRectDistance(P2(pts[i]), P2(pts[i + 1]), min, max) < radius)
                return true;
        return false;
    }

    static float PointToPolylineSqr(Vector2 p, Vector3[] b)
    {
        float best = float.MaxValue;
        for (int j = 0; j < b.Length - 1; j++)
        {
            float d = PointSegmentDistanceSqr(p, P2(b[j]), P2(b[j + 1]));
            if (d < best) best = d;
        }
        return best;
    }

    // Smallest distance from (every `stride`-th point of) polyline a to polyline b.
    // Stops early once it is below stopBelow.
    public static float PolylineDistance(Vector3[] a, int stride, Vector3[] b, float stopBelow)
    {
        float best = float.MaxValue;
        float stopSqr = stopBelow * stopBelow;
        if (stride < 1) stride = 1;
        for (int i = 0; i < a.Length; i += stride)
        {
            best = Mathf.Min(best, PointToPolylineSqr(P2(a[i]), b));
            if (best < stopSqr) return Mathf.Sqrt(best);
        }
        best = Mathf.Min(best, PointToPolylineSqr(P2(a[a.Length - 1]), b));
        return Mathf.Sqrt(best);
    }

    // Tightest radius of a quadratic Bezier (metres). float.MaxValue for a straight one.
    public static float MinRadius(Vector2 a, Vector2 c, Vector2 b)
    {
        Vector2 acc = 2f * (a - 2f * c + b);
        float maxCurvature = 0f;
        for (int i = 0; i <= 32; i++)
        {
            float t = i / 32f;
            Vector2 d = 2f * (1f - t) * (c - a) + 2f * t * (b - c);
            float speed = d.magnitude;
            if (speed < 1e-4f) return 0f;
            float k = Mathf.Abs(d.x * acc.y - d.y * acc.x) / (speed * speed * speed);
            if (k > maxCurvature) maxCurvature = k;
        }
        return maxCurvature < 1e-6f ? float.MaxValue : 1f / maxCurvature;
    }
}
