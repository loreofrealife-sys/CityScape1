using UnityEngine;

// One kind of building. Edit these in the Inspector on the BuildingSystem component,
// or change the defaults at the top of BuildingSystem.cs.
[System.Serializable]
public class BuildingType
{
    public string name = "Building";
    [Tooltip("Footprint width in grid cells. This is the building only, not parking or surroundings.")]
    public int width = 6;
    [Tooltip("Footprint depth in grid cells.")]
    public int depth = 6;
    [Tooltip("Height in metres.")]
    public float height = 60f;
    [Tooltip("Free space kept around the building, in cells. -1 = use the system default.")]
    public int clearance = -1;
    public Color color = Color.gray;

    public BuildingType() { }

    public BuildingType(string name, int width, int depth, float height, Color color, int clearance = -1)
    {
        this.name = name;
        this.width = width;
        this.depth = depth;
        this.height = height;
        this.color = color;
        this.clearance = clearance;
    }
}
