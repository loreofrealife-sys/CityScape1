using UnityEngine;

// Data about a building that has been placed. The road system will use the entrance
// (frontCenter / frontDirection) to connect buildings to roads.
public class PlacedBuilding : MonoBehaviour
{
    public BuildingType type;

    // Footprint in grid cells: from (cellX, cellZ) to (cellX + width, cellZ + depth), already rotated.
    public int cellX, cellZ, width, depth;
    public int clearance;     // free cells around the footprint
    public int rotation;      // 0..3, quarter turns clockwise
    public float cellSize;

    public Vector3 frontDirection;  // world direction the entrance faces
    public Vector3 frontCenter;     // world point at the middle of the entrance side

    [HideInInspector] public Renderer blockRenderer;
    [HideInInspector] public Color baseColor;

    public Bounds FootprintBounds()
    {
        Vector3 size = new Vector3(width * cellSize, 1f, depth * cellSize);
        Vector3 center = new Vector3((cellX + width * 0.5f) * cellSize, transform.position.y, (cellZ + depth * 0.5f) * cellSize);
        return new Bounds(center, size);
    }
}
