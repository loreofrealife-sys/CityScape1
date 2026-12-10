using System.Collections.Generic;
using UnityEngine;

// Road types: ONE data table. To add a road type, add one line to CreateDefaults() below
// (or edit the list on the RoadSystem component). Keys 1-9 pick the first nine types.
//
//   width         total width in metres, median included
//   lanes         total number of lanes (both directions)
//   median        width of the central strip in metres (0 = none)
//   speedLimit    km/h (not used by anything yet; traffic will read it later)
//   costPerMetre  money per metre of road
//   minRadius     tightest curve allowed, in metres
//   surface       colour of the asphalt
//   marking       what is painted on it
//   sidewalk      width of the pavement on EACH side, outside the asphalt (0 = none, like a highway)
public enum RoadMarking { None, DashedCentre, DoubleCentre, LanesAndMedian }

// How a segment is shaped. Only these two exist for now. A roundabout later can be
// a ring of Curved segments between special nodes (see RoadNodeKind).
public enum RoadShape { Straight, Curved }

// Reserved for later (roundabouts, special intersections). Everything is Plain for now.
public enum RoadNodeKind { Plain }

[System.Serializable]
public class RoadType
{
    public string name = "Road";
    [Tooltip("Total width in metres, median included.")]
    public float width = 8f;
    public int lanes = 2;
    [Tooltip("Central median strip in metres. 0 = none.")]
    public float median = 0f;
    [Tooltip("Speed limit in km/h.")]
    public float speedLimit = 50f;
    public float costPerMetre = 100f;
    [Tooltip("Tightest curve this road can take, in metres.")]
    public float minRadius = 20f;
    public Color surface = new Color(0.25f, 0.25f, 0.27f);
    public RoadMarking marking = RoadMarking.None;
    [Tooltip("Sidewalk width on each side, outside the road width. 0 = no sidewalks.")]
    public float sidewalk = 0f;

    public RoadType() { }

    public RoadType(string name, float width, int lanes, float median, float speedLimit,
                    float costPerMetre, float minRadius, Color surface, RoadMarking marking, float sidewalk = 0f)
    {
        this.name = name;
        this.width = width;
        this.lanes = lanes;
        this.median = median;
        this.speedLimit = speedLimit;
        this.costPerMetre = costPerMetre;
        this.minRadius = minRadius;
        this.surface = surface;
        this.marking = marking;
        this.sidewalk = sidewalk;
    }

    public float HalfWidth { get { return width * 0.5f; } }

    // Asphalt plus both sidewalks. Used for overlap and clearance checks.
    public float FullWidth { get { return width + 2f * sidewalk; } }
}

public static class RoadTypes
{
    public static List<RoadType> CreateDefaults()
    {
        return new List<RoadType>
        {
            //                 name              width lanes median speed cost  minR  surface colour                          marking                 sidewalk
            new RoadType("Narrow Lane",       5f,  1, 0f,   30f,  40f,  10f, new Color(0.42f, 0.40f, 0.38f), RoadMarking.None,           1.5f),
            new RoadType("Two-Lane Street",   8f,  2, 0f,   50f,  90f,  20f, new Color(0.26f, 0.26f, 0.28f), RoadMarking.DashedCentre,   2.5f),
            new RoadType("Avenue",           20f,  4, 3f,   70f, 260f,  60f, new Color(0.20f, 0.21f, 0.23f), RoadMarking.LanesAndMedian, 3.5f),
            new RoadType("Highway",          30f,  6, 4f,  120f, 520f, 150f, new Color(0.15f, 0.15f, 0.17f), RoadMarking.LanesAndMedian),
        };
    }
}
