using System.Collections.Generic;
using UnityEngine;

// Junction rules, road paint and 3D signs.
//
// Wherever 3 or more roads meet at a node the junction is analysed:
//   - the two arms that point most nearly in opposite directions are the THROUGH road: they have the right of way
//   - every other arm is a side road and must STOP (stop sign + white stop line on its incoming lane)
//   - if all arms are big roads (4+ lanes), or it is a 4+ way junction with a big road, it gets TRAFFIC LIGHTS
//     instead (through arms show green, the others red) and big approaches get a painted left-turn arrow
//   - cars drive on the RIGHT, so the incoming lane of an arm is on its right-hand side as the car arrives
// The result (Junction / JunctionArm) is plain data, so the traffic code can read it later.
public enum JunctionControl { StopSigns, TrafficLights }

public class JunctionArm
{
    public int segmentId;
    public RoadType type;
    public float length;       // length of the road piece
    public Vector2 dir;        // unit direction leaving the node along this arm
    public bool priority;      // part of the through road
    public bool stop;          // must stop and give way
    public bool light;         // has a traffic light
    public bool leftTurn;      // paint a left-turn arrow in the left lane
}

public class Junction
{
    public RoadNode node;
    public Vector2 pos;
    public float radius;       // radius of the asphalt pad in the middle
    public JunctionControl control;
    public readonly List<JunctionArm> arms = new List<JunctionArm>();
}

public static class RoadJunctions
{
    // The tightest asphalt half-width among the roads at a node = radius of the round pad that fills the corner.
    public static float PadRadius(RoadGraph g, RoadNode n)
    {
        float r = 0f;
        for (int i = 0; i < n.segmentIds.Count; i++)
            r = Mathf.Max(r, g.segments[n.segmentIds[i]].type.width * 0.5f);
        return r;
    }

    public static Junction Analyse(RoadGraph g, RoadNode n)
    {
        int count = n.segmentIds.Count;
        if (count < 3) return null;
        var j = new Junction { node = n, pos = n.Plan, radius = PadRadius(g, n) };
        bool allBig = true;
        int maxLanes = 0;
        for (int i = 0; i < count; i++)
        {
            RoadSegment s = g.segments[n.segmentIds[i]];
            j.arms.Add(new JunctionArm { segmentId = s.id, type = s.type, length = s.length, dir = s.TangentAwayFrom(n.id) });
            if (s.type.lanes < 4) allBig = false;
            maxLanes = Mathf.Max(maxLanes, s.type.lanes);
        }

        // through road = the most "opposite" pair of arms (wider roads win ties)
        int bi = 0, bj = 1;
        float best = -1f;
        for (int a = 0; a < count; a++)
            for (int b = a + 1; b < count; b++)
            {
                float score = Vector2.Angle(j.arms[a].dir, j.arms[b].dir) + 0.05f * (j.arms[a].type.width + j.arms[b].type.width);
                if (score > best) { best = score; bi = a; bj = b; }
            }

        bool lights = allBig || (count >= 4 && maxLanes >= 4);
        j.control = lights ? JunctionControl.TrafficLights : JunctionControl.StopSigns;
        for (int k = 0; k < count; k++)
        {
            JunctionArm arm = j.arms[k];
            arm.priority = k == bi || k == bj;
            arm.light = lights;
            arm.stop = !lights && !arm.priority;

            // left-turn arrow: big approaches with another road leaving on the left
            if (arm.type.lanes >= 4)
            {
                Vector2 heading = -arm.dir;
                Vector2 left = new Vector2(-heading.y, heading.x);
                for (int o = 0; o < count; o++)
                    if (o != k && Vector2.Dot(j.arms[o].dir, left) > 0.35f) { arm.leftTurn = true; break; }
            }
        }
        return j;
    }

    // ---------- road paint (stop lines, left-turn arrows) ----------

    static void Tri(List<Vector3> v, List<Color> c, List<int> idx, Vector2 a, Vector2 b, Vector2 d, Color col,
                    System.Func<float, float, float> ground)
    {
        float cross = (b.x - a.x) * (d.y - a.y) - (b.y - a.y) * (d.x - a.x);
        if (cross > 0f) { Vector2 t = b; b = d; d = t; }   // keep the triangle facing up
        int s = v.Count;
        v.Add(new Vector3(a.x, ground(a.x, a.y), a.y));
        v.Add(new Vector3(b.x, ground(b.x, b.y), b.y));
        v.Add(new Vector3(d.x, ground(d.x, d.y), d.y));
        c.Add(col); c.Add(col); c.Add(col);
        idx.Add(s); idx.Add(s + 1); idx.Add(s + 2);
    }

    static void Quad(List<Vector3> v, List<Color> c, List<int> idx, Vector2 a, Vector2 b, Vector2 d, Vector2 e, Color col,
                     System.Func<float, float, float> ground)
    {
        Tri(v, c, idx, a, b, d, col, ground);
        Tri(v, c, idx, a, d, e, col, ground);
    }

    public static void BuildPaint(Junction j, System.Func<float, float, float> ground,
                                  List<Vector3> v, List<Color> c, List<int> idx)
    {
        Color white = RoadMeshBuilder.MarkWhite;
        foreach (var arm in j.arms)
        {
            Vector2 dir = arm.dir;
            Vector2 inSide = new Vector2(-dir.y, dir.x);      // right-hand side of a car arriving at the node
            float hw = arm.type.width * 0.5f;
            float med = Mathf.Max(0f, arm.type.median);
            float d0 = j.radius + 1.0f;                       // stop line distance from the middle of the junction
            if (arm.length < d0 + 8f) continue;

            if (arm.stop || arm.light)
            {
                float lat0 = Mathf.Max(med * 0.5f, 0.15f) + 0.1f, lat1 = hw - 0.25f;
                Vector2 b0 = j.pos + dir * d0;
                Quad(v, c, idx, b0 + inSide * lat0, b0 + inSide * lat1, b0 + inSide * lat1 + dir * 0.5f, b0 + inSide * lat0 + dir * 0.5f, white, ground);
            }

            if (arm.leftTurn)
            {
                int perSide = Mathf.Max(1, arm.type.lanes / 2);
                float laneW = (arm.type.width - med) / (perSide * 2f);
                float lat = med * 0.5f + laneW * 0.5f;        // the lane next to the median = the left lane
                Vector2 f = -dir;                             // the way the car is heading
                Vector2 l = new Vector2(-f.y, f.x);           // its left
                Vector2 P = j.pos + dir * (j.radius + 6.5f) + inSide * lat;
                Vector2 tail = P + dir * 1.8f, top = P - dir * 0.1f;
                const float t = 0.13f;
                Quad(v, c, idx, tail + l * t, tail - l * t, top - l * t, top + l * t, white, ground);                       // shaft
                Quad(v, c, idx, top - f * t - l * t, top - f * t + l * 1.0f, top + f * t + l * 1.0f, top + f * t - l * t, white, ground); // bend to the left
                Tri(v, c, idx, top + l * 1.0f + f * 0.45f, top + l * 1.0f - f * 0.45f, top + l * 1.6f, white, ground);     // arrow head
            }
        }
    }

    // ---------- 3D signs and traffic lights ----------

    static GameObject Prim(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Quaternion rot, Material m)
    {
        var go = GameObject.CreatePrimitive(type);
        Object.Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(pos, rot);
        go.transform.localScale = scale;
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    public static void BuildSigns(Junction j, System.Func<float, float, float> ground, Transform parent,
                                  System.Func<Color, Material> mat)
    {
        Material pole = mat(new Color(0.35f, 0.36f, 0.38f));
        foreach (var arm in j.arms)
        {
            if (!arm.stop && !arm.light) continue;
            Vector2 dir = arm.dir;
            Vector2 inSide = new Vector2(-dir.y, dir.x);
            float lateral = arm.type.width * 0.5f + Mathf.Max(arm.type.sidewalk * 0.5f, 0.8f);
            Vector2 p = j.pos + dir * (j.radius + 1.5f) + inSide * lateral;
            if (arm.length < j.radius + 6f) continue;
            float gy = ground(p.x, p.y) + (arm.type.sidewalk > 0.05f ? RoadMeshBuilder.SidewalkHeight : 0f);
            Vector3 face = new Vector3(dir.x, 0f, dir.y);      // the sign faces the cars that arrive
            Quaternion look = Quaternion.LookRotation(face);
            Vector3 b = new Vector3(p.x, gy, p.y);

            if (arm.stop)
            {
                Prim(PrimitiveType.Cylinder, parent, b + Vector3.up * 1.4f, new Vector3(0.12f, 1.4f, 0.12f), Quaternion.identity, pole);
                Vector3 c = b + Vector3.up * 2.7f + face * 0.1f;
                Quaternion disc = Quaternion.FromToRotation(Vector3.up, face);
                Prim(PrimitiveType.Cylinder, parent, c, new Vector3(0.95f, 0.03f, 0.95f), disc, mat(new Color(0.78f, 0.08f, 0.08f)));
                Prim(PrimitiveType.Cylinder, parent, c + face * 0.025f, new Vector3(0.8f, 0.03f, 0.8f), disc, mat(Color.white));
                Prim(PrimitiveType.Cylinder, parent, c + face * 0.05f, new Vector3(0.68f, 0.03f, 0.68f), disc, mat(new Color(0.78f, 0.08f, 0.08f)));
            }
            else
            {
                Prim(PrimitiveType.Cylinder, parent, b + Vector3.up * 1.7f, new Vector3(0.13f, 1.7f, 0.13f), Quaternion.identity, pole);
                Vector3 head = b + Vector3.up * 3.1f + face * 0.05f;
                Prim(PrimitiveType.Cube, parent, head, new Vector3(0.42f, 1.15f, 0.36f), look, mat(new Color(0.08f, 0.08f, 0.09f)));
                Color red = arm.priority ? new Color(0.25f, 0.05f, 0.05f) : new Color(1f, 0.12f, 0.1f);
                Color amber = new Color(0.3f, 0.22f, 0.04f);
                Color green = arm.priority ? new Color(0.15f, 1f, 0.3f) : new Color(0.04f, 0.2f, 0.07f);
                Vector3 front = head + face * 0.2f;
                Prim(PrimitiveType.Sphere, parent, front + Vector3.up * 0.38f, Vector3.one * 0.28f, look, mat(red));
                Prim(PrimitiveType.Sphere, parent, front, Vector3.one * 0.28f, look, mat(amber));
                Prim(PrimitiveType.Sphere, parent, front - Vector3.up * 0.38f, Vector3.one * 0.28f, look, mat(green));
            }
        }
    }
}
