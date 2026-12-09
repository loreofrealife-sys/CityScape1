using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Builds the starter world the first time the project opens.
//
// THE PLAYABLE MAP: 14 km x 14 km in the middle. It copies the character of the Colorado
// Front Range, where the Rocky Mountains meet the Great Plains: plains in the east, foothills
// with hogback ridges, then high ridged mountains in the west. Two rivers run out of the
// mountains and end in a big lake in the south-east corner. The lake is inspired by Lake Ohrid:
// long, deep, with a mountain range on its far shore. A quarter of it is inside the map.
//
// THE WORLD AROUND IT: 24 more tiles of land (about 35 km from the centre in every direction):
// open sea to the north, mountains to the west, lower mountains to the east and south.
// Fog hides the far edge, so the world looks endless. The camera cannot leave the playable map.
//
// Menu: Cityscape > Regenerate Starter Terrain (this REPLACES the saved scene).
public static class CityscapeTerrainGenerator
{
    const string Root = "Assets/Cityscape";
    const string ScenePath = Root + "/Scenes/Terrain.unity";
    const string TerrainDir = Root + "/Terrain";
    const string TextureDir = Root + "/Textures";

    // The playable map is 14 km wide. Tiles around it use the same size, in a 5 x 5 grid.
    const float Size = 14000f;
    const int Grid = 2; // tiles run from -2 to +2 in each direction; (0,0) is the playable map

    // Height samples per tile. The playable map is fine, the outside gets coarser with distance.
    // If generating is too slow, change 4097 to 2049.
    const int PlayableResolution = 4097;
    const int Ring1Resolution = 1025;
    const int Ring2Resolution = 513;

    // Heights are stored with an offset so the sea floor can go below zero.
    // World height 0 is sea level.
    const float Floor = 150f;
    const float MaxHeight = 1400f;

    const float LakeLevel = 34f;
    const float LakeX = Size;      // lake centre: the south-east corner of the map
    const float LakeZ = 0f;
    const float LakeA = 4500f;     // half width (east-west)
    const float LakeB = 9000f;     // half length (north-south)
    const float LakeTilt = 12f * Mathf.Deg2Rad;

    [InitializeOnLoadMethod]
    static void AutoRun()
    {
        if (File.Exists(ScenePath))
            return;
        EditorApplication.delayCall += Generate;
    }

    [MenuItem("Cityscape/Regenerate Starter Terrain")]
    static void Regenerate()
    {
        if (!EditorUtility.DisplayDialog("Regenerate terrain",
            "This replaces the starter world and scene with a fresh one. Any sculpting you did on it is lost. Continue?",
            "Replace", "Cancel"))
            return;
        Generate();
    }

    static int RingOf(int i, int j) { return Mathf.Max(Mathf.Abs(i), Mathf.Abs(j)); }

    static int ResolutionOf(int ring)
    {
        return ring == 0 ? PlayableResolution : (ring == 1 ? Ring1Resolution : Ring2Resolution);
    }

    static int AlphaOf(int ring) { return ring == 0 ? 2048 : (ring == 1 ? 512 : 256); }

    static void Generate()
    {
        try
        {
            Directory.CreateDirectory(Root + "/Scenes");
            Directory.CreateDirectory(TerrainDir);
            Directory.CreateDirectory(TextureDir);
            AssetDatabase.DeleteAsset(TerrainDir + "/StarterTerrainData.asset");

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            EditorUtility.DisplayProgressBar("Cityscape", "Making ground textures...", 0f);
            var layers = BuildLayers();

            var tiles = new Terrain[Grid * 2 + 1, Grid * 2 + 1];
            var outerParent = new GameObject("Outer land");
            Terrain playable = null;
            int done = 0;
            int total = (Grid * 2 + 1) * (Grid * 2 + 1);

            for (int j = -Grid; j <= Grid; j++)
            {
                for (int i = -Grid; i <= Grid; i++)
                {
                    int ring = RingOf(i, j);
                    int res = ResolutionOf(ring);
                    string label = ring == 0 ? "the playable map" : "outer tile " + (done + 1) + " of " + total;
                    EditorUtility.DisplayProgressBar("Cityscape", "Shaping " + label + "...", done / (float)total);

                    string dataPath = TerrainDir + "/Tile_" + i + "_" + j + ".asset";
                    AssetDatabase.DeleteAsset(dataPath);
                    var data = new TerrainData();
                    AssetDatabase.CreateAsset(data, dataPath);
                    data.heightmapResolution = res;
                    data.size = new Vector3(Size, MaxHeight, Size);
                    data.SetHeights(0, 0, BuildHeights(i, j, res));

                    data.terrainLayers = layers;
                    data.alphamapResolution = AlphaOf(ring);
                    data.SetAlphamaps(0, 0, BuildAlphamaps(data, i, j, AlphaOf(ring)));
                    EditorUtility.SetDirty(data);

                    var go = Terrain.CreateTerrainGameObject(data);
                    go.name = ring == 0 ? "Terrain" : "Outer " + i + "," + j;
                    go.transform.position = new Vector3(i * Size - Size / 2f, -Floor, j * Size - Size / 2f);
                    var terrain = go.GetComponent<Terrain>();
                    terrain.drawInstanced = true;
                    terrain.basemapDistance = ring == 0 ? 3000f : 1500f;
                    terrain.heightmapPixelError = ring == 0 ? 5f : 12f;
                    if (ring > 0)
                    {
                        Object.DestroyImmediate(go.GetComponent<TerrainCollider>());
                        go.transform.SetParent(outerParent.transform, true);
                    }
                    else
                    {
                        playable = terrain;
                    }
                    tiles[i + Grid, j + Grid] = terrain;
                    done++;
                }
            }

            // Let neighbouring tiles blend their level of detail across the seams.
            for (int j = -Grid; j <= Grid; j++)
            {
                for (int i = -Grid; i <= Grid; i++)
                {
                    tiles[i + Grid, j + Grid].SetNeighbors(
                        Tile(tiles, i - 1, j), Tile(tiles, i, j + 1), Tile(tiles, i + 1, j), Tile(tiles, i, j - 1));
                }
            }

            EditorUtility.DisplayProgressBar("Cityscape", "Adding water...", 0.97f);
            var riverMaterial = BuildWaterMaterial("RiverWater", new Color(0.12f, 0.32f, 0.45f));
            var lakeMaterial = BuildWaterMaterial("LakeWater", new Color(0.07f, 0.26f, 0.40f));
            var seaMaterial = BuildWaterMaterial("SeaWater", new Color(0.05f, 0.20f, 0.33f));

            var waterParent = new GameObject("Water");
            for (int r = 0; r < Rivers.Length; r++)
                BuildRiverObject(Rivers[r], r, riverMaterial).transform.SetParent(waterParent.transform, false);
            BuildLakeObject(lakeMaterial).transform.SetParent(waterParent.transform, false);

            var sea = GameObject.CreatePrimitive(PrimitiveType.Plane);
            sea.name = "Sea";
            Object.DestroyImmediate(sea.GetComponent<Collider>());
            sea.transform.position = Vector3.zero;
            sea.transform.localScale = new Vector3(8400f, 1f, 8400f); // 84 km wide
            sea.GetComponent<MeshRenderer>().sharedMaterial = seaMaterial;
            sea.transform.SetParent(waterParent.transform, true);

            // Fog hides the far edge of the world so it looks endless.
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 12000f;
            RenderSettings.fogEndDistance = 28000f;
            RenderSettings.fogColor = new Color(0.72f, 0.80f, 0.88f);

            var light = Object.FindFirstObjectByType<Light>();
            if (light != null)
                light.transform.rotation = Quaternion.Euler(42f, -35f, 0f);

            var cam = Camera.main;
            if (cam != null)
            {
                cam.nearClipPlane = 2f;
                cam.farClipPlane = 60000f;
                var city = cam.gameObject.AddComponent<CityCamera>();
                city.terrain = playable;
                city.mapSize = Size;
            }

            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.Refresh();
            CityscapeMenuSetup.Ensure();
            Debug.Log("Cityscape: world created in " + ScenePath + ". Press Play to fly around.");
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    static Terrain Tile(Terrain[,] tiles, int i, int j)
    {
        if (Mathf.Abs(i) > Grid || Mathf.Abs(j) > Grid)
            return null;
        return tiles[i + Grid, j + Grid];
    }

    // ---------- Rivers ----------

    sealed class River
    {
        // Near the lake the river opens up into a wide, irregular mouth (like an estuary).
        const float FlareLength = 2600f;  // how far upstream of the lake the widening starts
        const float FlareScale = 5.5f;    // how many times wider the river is right at the lake

        readonly float baseZ;
        readonly float[] amplitude;
        readonly float[] frequency;
        readonly float[] phase;
        readonly float seed;
        float mouthX = float.NaN;

        public River(float baseZ, float[] amplitude, float[] frequency, float[] phase, float seed)
        {
            this.baseZ = baseZ;
            this.amplitude = amplitude;
            this.frequency = frequency;
            this.phase = phase;
            this.seed = seed;
        }

        // Where the river runs north-south at a given east-west position.
        public float Center(float x)
        {
            float z = baseZ;
            for (int i = 0; i < amplitude.Length; i++)
                z += amplitude[i] * Mathf.Sin(x * frequency[i] + phase[i]);
            return z;
        }

        public float Slope(float x)
        {
            float s = 0f;
            for (int i = 0; i < amplitude.Length; i++)
                s += amplitude[i] * frequency[i] * Mathf.Cos(x * frequency[i] + phase[i]);
            return s;
        }

        // The east-west position where the river centre line first reaches the lake shore.
        public float MouthX
        {
            get
            {
                if (float.IsNaN(mouthX))
                {
                    mouthX = Size + 800f;
                    for (float x = 0f; x <= Size + 800f; x += 10f)
                    {
                        if (LakeR(x, Center(x)) < 1f) { mouthX = x; break; }
                    }
                }
                return mouthX;
            }
        }

        // 0 far from the lake, 1 at the lake. Eases in so the widening is gradual.
        public float Flare(float x)
        {
            float t = 1f - Smooth(0f, FlareLength, MouthX - x);
            return t * t;
        }

        // Height of the water surface. It falls steadily from the mountains down to the lake,
        // and settles exactly on the lake level before it arrives so there is no step.
        public float Surface(float x)
        {
            float raw = Mathf.Max(Baseline(x) - 30f, LakeLevel);
            return Mathf.Lerp(raw, LakeLevel, 1f - Smooth(0f, 1500f, MouthX - x));
        }

        // Rivers start as thin streams far up in the western mountains and widen downstream.
        // Near the lake each bank swings out by a different, noisy amount, so the mouth is
        // lopsided with bays and points, not a neat funnel. side is -1 or +1 (which bank).
        public float HalfWidth(float x, float side)
        {
            float width = Mathf.Lerp(14f, 44f, Mathf.Clamp01(x / Size)) * Smooth(-12000f, -6000f, x);
            width = Mathf.Max(width, 3f);

            float f = Flare(x);
            float n = Fbm(x * 0.0011f + seed + side * 40f, seed * 0.7f + side * 9f, 3);
            float lobes = Mathf.Lerp(0.55f, 1.45f, n);
            float bankNoise = Mathf.Lerp(0.9f, 1.1f, Fbm(x * 0.004f + seed * 2f + side * 13f, 4.4f, 2));
            return width * bankNoise * (1f + (FlareScale - 1f) * f * lobes);
        }

        public float Depth(float x)
        {
            return Mathf.Lerp(2.5f, 5f, Mathf.Clamp01(x / Size)) * (1f + 0.6f * Flare(x));
        }

        // -1 or +1: which bank of the river this point is on.
        public float Side(float x, float z) { return z >= Center(x) ? 1f : -1f; }

        // Distance from the river's centre line, measured sideways across the bank.
        public float Distance(float x, float z)
        {
            float s = Slope(x);
            return Mathf.Abs(z - Center(x)) / Mathf.Sqrt(1f + s * s);
        }
    }

    // Both rivers end in the lake in the south-east.
    static readonly River[] Rivers =
    {
        new River(Size * 0.40f, new[] { 600f, 200f, 60f }, new[] { 0.0005f, 0.0013f, 0.004f }, new[] { 0.8f, 2.1f, 0.3f }, 11f),
        new River(Size * 0.18f, new[] { 450f, 150f }, new[] { 0.0006f, 0.0017f }, new[] { 3.0f, 0.4f }, 37f),
    };

    static float ApplyRivers(float ground, float x, float z)
    {
        if (x > Size + 800f || x < -12500f)
            return ground;
        float edgeFade = 1f - Smooth(Size + 300f, Size + 800f, x);

        foreach (var river in Rivers)
        {
            float d = river.Distance(x, z);
            if (d > 2600f)
                continue;

            float water = river.Surface(x);
            float halfWidth = river.HalfWidth(x, river.Side(x, z));
            float depth = river.Depth(x);

            // Never let the land right beside the river sit lower than the water.
            float keep = 1f - Smooth(600f, 1000f, d);
            float level = Mathf.Lerp(ground, Mathf.Max(ground, water + 0.6f), keep);

            // 0 on the plains, 1 deep in the mountains
            float steep = Smooth(25f, 240f, ground - water);

            float carved;
            if (d < halfWidth)
            {
                // The river channel itself
                float t = d / halfWidth;
                carved = water - depth * (1f - t * t);
            }
            else
            {
                // The valley wall. It wobbles, changes steepness and grows spurs and gullies,
                // so the mountain sides next to the river are never smooth straight slopes.
                float away = d - halfWidth;
                float wobble = (Fbm(x * 0.0009f + 17f, z * 0.0009f + 17f, 3) - 0.5f) * 500f * steep * Smooth(0f, 200f, away);
                float lateral = Mathf.Max(away + wobble, 0f);
                float variety = Mathf.Lerp(0.55f, 1.5f, Smooth(0.3f, 0.7f, Fbm(x * 0.0016f, z * 0.0016f, 4)));
                float bank = Mathf.Lerp(0.035f, 0.55f, steep) * variety;
                carved = water + bank * lateral;
                carved += steep * 110f * Ridged(x * 0.0011f + 40f, z * 0.0011f + 40f, 5) * Smooth(40f, 400f, away);
            }

            float result = SmoothMin(level, carved, Mathf.Lerp(6f, 60f, steep));
            ground = Mathf.Lerp(ground, result, (1f - Smooth(1800f, 2600f, d)) * edgeFade);
        }
        return ground;
    }

    // ---------- Lake ----------

    // 1.0 exactly on the shore, smaller inside the lake, larger outside it.
    static float LakeR(float x, float z)
    {
        float dx = x - LakeX;
        float dz = z - LakeZ;
        float c = Mathf.Cos(LakeTilt);
        float s = Mathf.Sin(LakeTilt);
        float ex = (dx * c + dz * s) / LakeA;
        float ez = (-dx * s + dz * c) / LakeB;
        float r = Mathf.Sqrt(ex * ex + ez * ez);
        float angle = Mathf.Atan2(dz, dx);
        // Makes the shoreline irregular instead of a perfect oval
        float wobble = Mathf.PerlinNoise(Mathf.Cos(angle) * 1.7f + 10f, Mathf.Sin(angle) * 1.7f + 10f) - 0.5f;
        return r / (1f + 0.5f * wobble);
    }

    // ---------- Shape ----------

    static float[,] BuildHeights(int i, int j, int res)
    {
        var heights = new float[res, res];
        float x0 = i * Size;
        float z0 = j * Size;
        for (int iz = 0; iz < res; iz++)
        {
            float z = z0 + iz / (float)(res - 1) * Size;
            for (int ix = 0; ix < res; ix++)
            {
                float x = x0 + ix / (float)(res - 1) * Size;
                heights[iz, ix] = Mathf.Clamp01((Elevation(x, z) + Floor) / MaxHeight);
            }
        }

        // Tiles next to a coarser tile copy its edge, so there are no cracks between them.
        MatchEdge(heights, res, i, j, -1, 0);
        MatchEdge(heights, res, i, j, 1, 0);
        MatchEdge(heights, res, i, j, 0, -1);
        MatchEdge(heights, res, i, j, 0, 1);
        return heights;
    }

    static void MatchEdge(float[,] h, int res, int i, int j, int di, int dj)
    {
        int ni = i + di;
        int nj = j + dj;
        if (Mathf.Abs(ni) > Grid || Mathf.Abs(nj) > Grid)
            return;
        int neighbourRing = RingOf(ni, nj);
        if (neighbourRing <= RingOf(i, j))
            return;

        int step = (res - 1) / (ResolutionOf(neighbourRing) - 1);
        for (int k = 0; k < res; k++)
        {
            int k0 = (k / step) * step;
            int k1 = Mathf.Min(k0 + step, res - 1);
            float t = k1 == k0 ? 0f : (k - k0) / (float)step;
            if (di != 0)
            {
                int col = di < 0 ? 0 : res - 1;
                h[k, col] = Mathf.Lerp(h[k0, col], h[k1, col], t);
            }
            else
            {
                int row = dj < 0 ? 0 : res - 1;
                h[row, k] = Mathf.Lerp(h[row, k0], h[row, k1], t);
            }
        }
    }

    // The plains slope gently up toward the mountains in the west.
    static float Baseline(float x)
    {
        float u = Mathf.Clamp(x / Size, -1f, 1f);
        return 50f + 90f * Mathf.Pow(1f - u, 1.5f);
    }

    // Height in metres above sea level at a point. x and z are measured from the south-west
    // corner of the playable map, and can be negative or larger than Size out in the world.
    static float Elevation(float x, float z)
    {
        float ground = Baseline(x);

        // Where the plains end and the mountains start (the "front"), wavy from north to south.
        float frontNoise = Fbm(77f, z * 0.00025f, 3) - 0.5f;
        float frontX = Size * 0.30f + frontNoise * 2200f;
        float d = frontX - x; // metres into the mountains; negative out on the plains

        // Rolling hills that grow strongest in the foothills
        float foothill = Smooth(-800f, 600f, d) * (1f - Smooth(2500f, 4500f, d));
        float hillAmp = 12f + 55f * foothill;
        ground += (Fbm(x * 0.00022f, z * 0.00022f, 2) - 0.5f) * 24f;
        ground += (Fbm(x * 0.0007f, z * 0.00035f, 3) - 0.5f) * 3f * hillAmp;
        ground += (Fbm(x * 0.003f, z * 0.003f, 3) - 0.5f) * 5f;

        // The mountains rise steadily west of the front...
        ground += 460f * Smooth(500f, 5200f, d);

        // ...with sharp ridges and peaks on top, bent a little so they don't look regular.
        float wx = x + (Fbm(x * 0.0004f, z * 0.0004f, 3) - 0.5f) * 1400f;
        float wz = z + (Fbm(x * 0.0004f + 31f, z * 0.0004f + 31f, 3) - 0.5f) * 1400f;
        ground += 360f * Smooth(900f, 3600f, d) * Ridged(wx * 0.0007f, wz * 0.0007f, 6);

        // Hogbacks: long tilted ridges that line the mountain front, running north to south.
        float hogMask = Smooth(0f, 300f, d) * (1f - Smooth(1500f, 2600f, d));
        if (hogMask > 0f)
        {
            float bend = (Fbm(z * 0.0008f, 5f, 2) - 0.5f) * 3f;
            float strike = 1f - Mathf.Abs(2f * Mathf.PerlinNoise(x * 0.0016f + bend + 200f, z * 0.00022f + 200f) - 1f);
            ground += 55f * hogMask * strike * strike * strike;
        }

        // Far away from the map, in every direction, the land rises into lower mountains.
        float outside = Mathf.Max(Mathf.Max(-x, x - Size), Mathf.Max(-z, z - Size));
        float far = Smooth(8000f, 20000f, outside);
        if (far > 0f)
        {
            float fx = x + (Fbm(x * 0.0003f + 71f, z * 0.0003f + 71f, 3) - 0.5f) * 2500f;
            float fz = z + (Fbm(x * 0.0003f + 93f, z * 0.0003f + 93f, 3) - 0.5f) * 2500f;
            ground += far * (110f + 300f * Ridged(fx * 0.0004f, fz * 0.0004f, 6));
        }

        // A mountain range along the far (east) shore of the lake, like Ohrid's Galicica.
        float lakeR = LakeR(x, z);
        if (lakeR < 3.4f)
        {
            float angle = Mathf.Atan2(z - LakeZ, x - LakeX);
            float east = Smooth(0.15f, 0.75f, Mathf.Cos(angle));
            float rim = Smooth(1.05f, 1.6f, lakeR) * (1f - Smooth(2.4f, 3.4f, lakeR));
            if (east * rim > 0f)
                ground += 170f * east * rim * (0.35f + 1.4f * Ridged(x * 0.0006f, z * 0.0006f, 6));
        }

        ground = ApplyRivers(ground, x, z);
        ground = Mathf.Max(ground, 2f);

        // The lake basin: a shallow shelf near the shore, then a deep bowl.
        if (lakeR < 1.45f)
        {
            if (lakeR < 1f)
                ground = LakeLevel - 140f * (1f - Smooth(0.55f, 1f, lakeR));
            else
                ground = Mathf.Lerp(LakeLevel, ground, Smooth(1f, 1.45f, lakeR));
        }

        // The sea to the north: the land slopes down to a beach, then the sea floor drops away.
        float coastZ = Size + 4500f + (Fbm(x * 0.00012f, 3.3f, 3) - 0.5f) * 4000f;
        float over = z - coastZ;
        float toSea = Smooth(-3500f, 0f, over);
        float profile = 5f - 150f * Smooth(0f, 6000f, over);
        ground = Mathf.Lerp(ground, profile, toSea);

        return Mathf.Max(ground, -Floor + 2f);
    }

    static float Fbm(float x, float z, int octaves)
    {
        float sum = 0f, amplitude = 0.5f, frequency = 1f, total = 0f;
        for (int i = 0; i < octaves; i++)
        {
            sum += Mathf.PerlinNoise(x * frequency + 500f, z * frequency + 500f) * amplitude;
            total += amplitude;
            amplitude *= 0.5f;
            frequency *= 2f;
        }
        return sum / total;
    }

    // Noise with sharp crests, like mountain ridgelines.
    static float Ridged(float x, float z, int octaves)
    {
        float sum = 0f, amplitude = 0.5f, frequency = 1f, total = 0f, weight = 1f;
        for (int i = 0; i < octaves; i++)
        {
            float n = Mathf.PerlinNoise(x * frequency + 900f, z * frequency + 900f);
            n = 1f - Mathf.Abs(2f * n - 1f);
            n *= n;
            sum += n * amplitude * weight;
            weight = Mathf.Clamp01(n * 2f);
            total += amplitude;
            amplitude *= 0.5f;
            frequency *= 2.1f;
        }
        return sum / total;
    }

    static float Smooth(float from, float to, float value)
    {
        float t = Mathf.Clamp01((value - from) / (to - from));
        return t * t * (3f - 2f * t);
    }

    static float SmoothMin(float a, float b, float k)
    {
        float h = Mathf.Max(k - Mathf.Abs(a - b), 0f) / k;
        return Mathf.Min(a, b) - h * h * k * 0.25f;
    }

    // ---------- Ground paint ----------

    // Layer order: grass, dirt, sand, rock, snow
    static float[,,] BuildAlphamaps(TerrainData data, int i, int j, int res)
    {
        var maps = new float[res, res, 5];
        for (int y = 0; y < res; y++)
        {
            for (int x = 0; x < res; x++)
            {
                float nx = x / (float)(res - 1);
                float ny = y / (float)(res - 1);
                float wx = (i + nx) * Size;
                float wz = (j + ny) * Size;
                float height = data.GetInterpolatedHeight(nx, ny) - Floor;
                float slope = data.GetSteepness(nx, ny);
                float patch = Mathf.PerlinNoise(wx * 0.0029f + 300f, wz * 0.0029f + 300f);

                // Sand along river banks, the lake shore and the sea beach
                float margin = 10000f;
                foreach (var river in Rivers)
                    margin = Mathf.Min(margin, river.Distance(wx, wz) - river.HalfWidth(wx, river.Side(wx, wz)));
                float sand = 1f - Smooth(0f, 14f, margin);
                sand = Mathf.Max(sand, 1f - Smooth(3f, 9f, height));
                if (LakeR(wx, wz) < 1.4f)
                    sand = Mathf.Max(sand, 1f - Smooth(LakeLevel + 0.3f, LakeLevel + 3f, height));

                float rock = Mathf.Max(Smooth(26f, 40f, slope), Smooth(480f, 640f, height) * 0.6f);
                float alpine = Smooth(300f, 520f, height);
                float dirtPatches = Mathf.Clamp01((patch - 0.58f) * 3f) * 0.8f;
                float snow = Smooth(590f, 680f, height + (patch - 0.5f) * 60f) * (1f - Smooth(34f, 50f, slope));

                float open = (1f - sand) * (1f - rock);
                float dirt = open * Mathf.Max(dirtPatches, alpine * 0.7f);
                float grass = open - dirt;
                float sandWeight = sand * (1f - rock);

                maps[y, x, 0] = grass * (1f - snow);
                maps[y, x, 1] = dirt * (1f - snow);
                maps[y, x, 2] = sandWeight * (1f - snow);
                maps[y, x, 3] = rock * (1f - snow);
                maps[y, x, 4] = snow;
            }
        }
        return maps;
    }

    static TerrainLayer[] BuildLayers()
    {
        return new[]
        {
            MakeLayer("Grass", new Color(0.20f, 0.34f, 0.10f), new Color(0.38f, 0.48f, 0.18f), 1),
            MakeLayer("Dirt", new Color(0.34f, 0.25f, 0.15f), new Color(0.48f, 0.37f, 0.23f), 2),
            MakeLayer("Sand", new Color(0.66f, 0.60f, 0.42f), new Color(0.78f, 0.72f, 0.54f), 3),
            MakeLayer("Rock", new Color(0.34f, 0.33f, 0.32f), new Color(0.55f, 0.53f, 0.50f), 4),
            MakeLayer("Snow", new Color(0.82f, 0.85f, 0.90f), new Color(0.96f, 0.97f, 0.99f), 5),
        };
    }

    static TerrainLayer MakeLayer(string name, Color dark, Color light, int seed)
    {
        string texturePath = TextureDir + "/" + name + ".png";
        File.WriteAllBytes(texturePath, MakeTexture(dark, light, seed).EncodeToPNG());
        AssetDatabase.ImportAsset(texturePath);

        var layer = new TerrainLayer();
        layer.diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
        layer.tileSize = new Vector2(16f, 16f);
        string layerPath = TerrainDir + "/" + name + ".terrainlayer";
        AssetDatabase.DeleteAsset(layerPath);
        AssetDatabase.CreateAsset(layer, layerPath);
        return layer;
    }

    // A simple repeating noise texture. These are placeholders for your own textures.
    static Texture2D MakeTexture(Color dark, Color light, int seed)
    {
        const int n = 256;
        var texture = new Texture2D(n, n, TextureFormat.RGBA32, true);
        var pixels = new Color[n * n];
        float offset = 100f + seed * 37f;
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float u = x / (float)n;
                float v = y / (float)n;
                float broad = Tileable(u, v, 5f, offset);
                float fine = Tileable(u, v, 32f, offset + 11f);
                float t = Mathf.Clamp01(broad * 0.55f + fine * 0.45f);
                pixels[y * n + x] = Color.Lerp(dark, light, t);
            }
        }
        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    // Noise that repeats seamlessly across the texture edges.
    static float Tileable(float u, float v, float frequency, float offset)
    {
        float x = u * frequency;
        float y = v * frequency;
        float a = Mathf.PerlinNoise(offset + x, offset + y);
        float b = Mathf.PerlinNoise(offset + x - frequency, offset + y);
        float c = Mathf.PerlinNoise(offset + x, offset + y - frequency);
        float d = Mathf.PerlinNoise(offset + x - frequency, offset + y - frequency);
        return a * (1f - u) * (1f - v) + b * u * (1f - v) + c * (1f - u) * v + d * u * v;
    }

    // ---------- Water ----------

    static Vector3 ToWorld(float x, float y, float z)
    {
        return new Vector3(x - Size / 2f, y, z - Size / 2f);
    }

    // A river is a flat ribbon that follows the river downhill. It starts as a thin stream
    // in the far western mountains and stops where it meets the lake.
    static GameObject BuildRiverObject(River river, int index, Material material)
    {
        const float step = 12f;
        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();

        for (float x = -12000f; x <= Size + 800f; x += step)
        {
            float z = river.Center(x);

            Vector2 side = new Vector2(-river.Slope(x), 1f).normalized;
            float halfL = river.HalfWidth(x, -1f) + 8f;
            float halfR = river.HalfWidth(x, 1f) + 8f;
            float y = river.Surface(x) - 0.02f;

            Vector2 left = new Vector2(x - side.x * halfL, z - side.y * halfL);
            Vector2 right = new Vector2(x + side.x * halfR, z + side.y * halfR);

            vertices.Add(ToWorld(left.x, y, left.y));
            vertices.Add(ToWorld(right.x, y, right.y));
            uvs.Add(new Vector2(0f, x / 40f));
            uvs.Add(new Vector2(1f, x / 40f));

            int count = vertices.Count;
            if (count >= 4)
            {
                int a = count - 4, b = count - 3, c = count - 2, d = count - 1;
                triangles.Add(a); triangles.Add(b); triangles.Add(c);
                triangles.Add(b); triangles.Add(d); triangles.Add(c);
            }

            // Keep going until both banks are out in the lake, so the wide mouth has no gap.
            if (LakeR(left.x, left.y) < 0.98f && LakeR(right.x, right.y) < 0.98f)
                break;
        }

        var normals = new Vector3[vertices.Count];
        for (int i = 0; i < normals.Length; i++)
            normals[i] = Vector3.up;

        var mesh = new Mesh();
        mesh.name = "River " + (index + 1);
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();

        string meshPath = TerrainDir + "/River" + (index + 1) + ".asset";
        AssetDatabase.DeleteAsset(meshPath);
        AssetDatabase.CreateAsset(mesh, meshPath);

        var go = new GameObject("River " + (index + 1));
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    // The lake surface is a flat shape that follows the shoreline exactly.
    static GameObject BuildLakeObject(Material material)
    {
        const int n = 256;
        var vertices = new Vector3[n + 1];
        var normals = new Vector3[n + 1];
        var uvs = new Vector2[n + 1];
        vertices[0] = ToWorld(LakeX, LakeLevel, LakeZ);
        normals[0] = Vector3.up;
        uvs[0] = Vector2.zero;
        for (int k = 0; k < n; k++)
        {
            float angle = k * Mathf.PI * 2f / n;
            float dirX = Mathf.Cos(angle);
            float dirZ = Mathf.Sin(angle);
            // The lake's size grows evenly along a straight line from its centre,
            // so the shore is where that line reaches 1.02.
            float distance = 1.02f / LakeR(LakeX + dirX, LakeZ + dirZ);
            vertices[k + 1] = ToWorld(LakeX + dirX * distance, LakeLevel, LakeZ + dirZ * distance);
            normals[k + 1] = Vector3.up;
            uvs[k + 1] = new Vector2(dirX, dirZ);
        }

        var triangles = new int[n * 3];
        for (int k = 0; k < n; k++)
        {
            triangles[k * 3] = 0;
            triangles[k * 3 + 1] = (k + 1) % n + 1;
            triangles[k * 3 + 2] = k + 1;
        }

        var mesh = new Mesh();
        mesh.name = "Lake";
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();

        string meshPath = TerrainDir + "/Lake.asset";
        AssetDatabase.DeleteAsset(meshPath);
        AssetDatabase.CreateAsset(mesh, meshPath);

        var go = new GameObject("Lake");
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    static Material BuildWaterMaterial(string name, Color color)
    {
        Shader shader = GraphicsSettings.defaultRenderPipeline != null
            ? Shader.Find("Universal Render Pipeline/Lit")
            : Shader.Find("Standard");
        var material = new Material(shader);
        material.color = color;
        string path = TerrainDir + "/" + name + ".mat";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }
}
