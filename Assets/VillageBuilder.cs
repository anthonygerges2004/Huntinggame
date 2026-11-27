using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Settles the valley. When play starts it finds open, level meadows across the whole map and
/// builds a real village on each from the RPG Poly Pack models (Resources/Village):
///   - a ring of houses turned to face a central square, sheds and log piles behind them;
///   - a well in the middle of a packed-dirt square, market stalls with crates, sacks and barrels,
///     benches, banners, a wagon and a trough;
///   - fence runs on the outskirts, lantern posts that light up after dusk;
///   - villagers living there and walking the square (with houses to go home to at night);
///   - a welcome sign with the village's name, and dirt roads to its neighbours.
/// The first village found nearest camp becomes a bigger MARKET TOWN with a full market square.
/// Everything is built at runtime; the scene on disk is unchanged. Enabled = false to turn off.
/// </summary>
public class VillageBuilder : MonoBehaviour
{
    public const bool Enabled = true;
    /// <summary>If the houses turn their backs to the square, flip this.</summary>
    public const bool DoorFacesPlusZ = true;

    const int MaxVillages = 5;
    const float MinSpacing = 150f;

    static readonly string[] Names =
    {
        "Oakhollow", "Fenwick", "Brackenford", "Ashby Mere", "Thornwell", "Elderbrook", "Highmoor", "Willowmere", "Kestrel Rise"
    };

    /// <summary>Built villages (centre, ring radius, name, is the market town), for other builders.</summary>
    public static readonly List<(Vector3 centre, float ring, string name, bool town)> Villages = new List<(Vector3, float, string, bool)>();
    /// <summary>Road polylines between villages, for bridge building.</summary>
    public static readonly List<List<Vector3>> Roads = new List<List<Vector3>>();
    public static bool Done { get; private set; }

    readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>();
    readonly List<List<Vector3>> paths = new List<List<Vector3>>();
    readonly List<Vector4> clearings = new List<Vector4>();
    Villager.Palette palette;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        Villages.Clear();
        Roads.Clear();
        Done = false;
        if (Enabled && Object.FindAnyObjectByType<VillageBuilder>() == null)
            new GameObject("_VillageBuilder").AddComponent<VillageBuilder>();
    }

    GameObject P(string name)
    {
        if (!prefabs.TryGetValue(name, out GameObject g))
        {
            g = Resources.Load<GameObject>("Village/rpgpp_lt_" + name);
            prefabs[name] = g;
        }
        return g;
    }

    IEnumerator Start()
    {
        yield return new WaitForSeconds(2.5f); // terrain, water and forest in place first
        if (P("building_01") == null)
        {
            Debug.LogWarning("[VillageBuilder] Village models not found in Resources/Village.");
            yield break;
        }
        palette = BuildPalette();

        Transform body = PlayerView.Body();
        Vector3 spawn = body != null ? body.position : Vector3.zero;
        List<Vector3> sites = FindSites(spawn);
        var built = new List<Vector3>();
        for (int i = 0; i < sites.Count; i++)
        {
            bool town = i == 0;
            BuildVillage(sites[i], Names[i % Names.Length], town, new System.Random(1000 + i * 77));
            built.Add(sites[i]);
            yield return null; // spread the work over frames
        }

        // Dirt roads: each village to its nearest built neighbour, and the town to spawn.
        for (int i = 1; i < built.Count; i++)
        {
            int nearest = 0;
            float best = float.MaxValue;
            for (int j = 0; j < i; j++)
            {
                float d = (built[i] - built[j]).sqrMagnitude;
                if (d < best) { best = d; nearest = j; }
            }
            Road(built[i], built[nearest]);
        }
        if (built.Count > 0)
            Road(spawn, built[0]);
        StoneCircleTrail.PaintPaths(paths, clearings);
        Done = true;
        Debug.Log("[VillageBuilder] Built " + built.Count + " villages.");
    }

    // ---------------------------------------------------------------- sites

    // The best village spots around spawn. Uneven ground is fine (every building is grounded
    // under all its corners), so this always finds places; it just prefers gentler ones.
    List<Vector3> FindSites(Vector3 spawn)
    {
        var found = new List<(Vector3 p, float score)>();
        for (int a = 0; a < 48; a++)
            for (float d = 130f; d <= 450f; d += 20f)
            {
                Vector3 c = spawn + Quaternion.Euler(0f, a * 7.5f, 0f) * Vector3.forward * d;
                if (!WorldGround.TryGetGround(c, out Vector3 g, out Vector3 n) || n.y < 0.82f || WaterBodies.InsideWater(g))
                    continue;
                float lo = float.MaxValue, hi = float.MinValue;
                bool wet = false;
                for (int k = 0; k < 10; k++)
                {
                    float ang = k / 10f * Mathf.PI * 2f;
                    Vector3 q = g + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 26f;
                    if (!WorldGround.TryGetGround(q, out Vector3 qg, out _) || WaterBodies.InsideWater(qg)) { wet = true; break; }
                    lo = Mathf.Min(lo, qg.y); hi = Mathf.Max(hi, qg.y);
                }
                if (wet || hi - lo > 18f || Built(g, 35f) > 3)
                    continue;
                found.Add((g, (hi - lo) + d * 0.015f));
            }
        found.Sort((x, y) => x.score.CompareTo(y.score));

        var sites = new List<Vector3>();
        Vector3 town = TownSite(spawn);
        if (town != Vector3.zero) sites.Add(town);
        foreach (var f in found)
        {
            if (sites.Count >= MaxVillages) break;
            bool clear = true;
            foreach (Vector3 s in sites)
                if (Vector3.Distance(Flat(s), Flat(f.p)) < MinSpacing) { clear = false; break; }
            if (clear) sites.Add(f.p);
        }
        Debug.Log("[VillageBuilder] " + found.Count + " candidate spots near spawn, " + sites.Count + " chosen.");
        return sites;
    }

    Vector3 TownSite(Vector3 spawn)
    {
        Vector3 best = Vector3.zero;
        float bestScore = float.MaxValue;
        for (int a = 0; a < 36; a++)
            for (float d = 90f; d <= 280f; d += 12f)
            {
                Vector3 c = spawn + Quaternion.Euler(0f, a * 10f, 0f) * Vector3.forward * d;
                if (!WorldGround.TryGetGround(c, out Vector3 g, out _) || WaterBodies.InsideWater(g))
                    continue;
                float lo = float.MaxValue, hi = float.MinValue;
                bool wet = false;
                for (int k = 0; k < 12; k++)
                {
                    float ang = k / 12f * Mathf.PI * 2f;
                    Vector3 q = g + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 36f;
                    if (!WorldGround.TryGetGround(q, out Vector3 qg, out _) || WaterBodies.InsideWater(qg)) { wet = true; break; }
                    lo = Mathf.Min(lo, qg.y); hi = Mathf.Max(hi, qg.y);
                }
                if (wet || hi - lo > 14f || Built(g, 40f) > 3)
                    continue;
                // Gentle ground first; lower than spawn reads as "below", so it is visible from there.
                float score = (hi - lo) * 6f + d * 0.03f + Mathf.Max(0f, g.y - spawn.y) * 0.3f;
                if (score < bestScore) { bestScore = score; best = g; }
            }
        return best;
    }

    // Flattens the ground under a village into a terrace that blends into the slope around it.
    static void Level(Vector3 centre, float radius)
    {
        float target = 0f;
        int n = 0;
        for (int k = 0; k < 16; k++)
        {
            float a = k / 16f * Mathf.PI * 2f;
            target += WorldGround.Snap(centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius * 0.6f).y;
            n++;
        }
        target = (target + WorldGround.Snap(centre).y) / (n + 1);
        float outer = radius * 1.7f;

        // Small props on this ground (grass clumps, rocks, bushes, flowers) move with it, so
        // nothing is left floating or buried when the terrace is cut.
        var riders = new List<(Transform t, float ground)>();
        Transform player = PlayerView.Body();
        foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
        {
            if (r == null || r is ParticleSystemRenderer) continue;
            Vector3 p = r.transform.position;
            if (new Vector2(p.x - centre.x, p.z - centre.z).sqrMagnitude > outer * outer) continue;
            if (Mathf.Max(r.bounds.size.x, r.bounds.size.z) > 6f) continue;
            if (player != null && r.transform.IsChildOf(player)) continue;
            if (r.GetComponentInParent<Terrain>() != null || r.GetComponentInParent<Animal>() != null) continue;
            riders.Add((r.transform, WorldGround.Snap(p).y));
        }

        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            if (terrain == null || terrain.terrainData == null) continue;
            Vector3 o = terrain.transform.position;
            Vector3 s = terrain.terrainData.size;
            if (centre.x + outer < o.x || centre.x - outer > o.x + s.x || centre.z + outer < o.z || centre.z - outer > o.z + s.z)
                continue;
            TerrainData data = terrain.terrainData;
            if (!data.name.Contains("(alive)") && !data.name.Contains("(Clone)"))
            {
                data = Object.Instantiate(data);
                terrain.terrainData = data;
                TerrainCollider col = terrain.GetComponent<TerrainCollider>();
                if (col != null) col.terrainData = data;
            }
            int res = data.heightmapResolution;
            int x0 = Mathf.Clamp(Mathf.FloorToInt((centre.x - outer - o.x) / s.x * (res - 1)), 0, res - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((centre.x + outer - o.x) / s.x * (res - 1)), 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((centre.z - outer - o.z) / s.z * (res - 1)), 0, res - 1);
            int z1 = Mathf.Clamp(Mathf.CeilToInt((centre.z + outer - o.z) / s.z * (res - 1)), 0, res - 1);
            int w = x1 - x0 + 1, h = z1 - z0 + 1;
            float[,] hts = data.GetHeights(x0, z0, w, h);
            float targetN = Mathf.Clamp01((target - o.y) / s.y);
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                {
                    float wx = o.x + (x0 + x) / (float)(res - 1) * s.x;
                    float wz = o.z + (z0 + z) / (float)(res - 1) * s.z;
                    float d = new Vector2(wx - centre.x, wz - centre.z).magnitude;
                    float k = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(radius, outer, d));
                    hts[z, x] = Mathf.Lerp(hts[z, x], targetN, k);
                }
            data.SetHeights(x0, z0, hts);
            // Trees and bushes keep their old height when the ground moves; put them back on it.
            data.SetTreeInstances(data.treeInstances, true);
            terrain.Flush();
        }

        foreach (var rider in riders)
        {
            if (rider.t == null) continue;
            float now = WorldGround.Snap(rider.t.position).y;
            rider.t.position += Vector3.up * (now - rider.ground);
        }
    }

    static int Built(Vector3 at, float r)
    {
        int n = 0;
        foreach (Collider c in Physics.OverlapSphere(at + Vector3.up * 2f, r, ~0, QueryTriggerInteraction.Ignore))
            if (!(c is TerrainCollider)) n++;
        return n;
    }

    // ---------------------------------------------------------------- village

    void BuildVillage(Vector3 centre, string name, bool town, System.Random rng)
    {
        Villages.Add((centre, town ? 30f : 22f, name, town));
        GameObject root = new GameObject((town ? "Market town " : "Village ") + name);
        root.transform.position = centre;
        float ring = town ? 30f : 22f;
        int houses = town ? 12 : 7 + rng.Next(3);

        // A packed-dirt square (concentric rings fill it) and a cross of lanes through it.
        float squareR = town ? 14f : 9f;
        for (float sr = 2f; sr <= squareR; sr += 2.6f)
        {
            var ringPts = new List<Vector3>();
            for (int k = 0; k <= 24; k++)
            {
                float a = k / 24f * Mathf.PI * 2f;
                ringPts.Add(centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * sr);
            }
            paths.Add(ringPts);
        }
        paths.Add(new List<Vector3> { centre - Vector3.right * ring, centre + Vector3.right * ring });
        paths.Add(new List<Vector3> { centre - Vector3.forward * ring, centre + Vector3.forward * ring });
        // No forest trees inside the village.
        clearings.Add(new Vector4(centre.x, 0f, centre.z, ring + 12f));

        // Houses on a ring, facing the square.
        var doors = new List<Vector3>();
        float offset = (float)rng.NextDouble() * 360f;
        for (int i = 0; i < houses; i++)
        {
            float a = (offset + i * 360f / houses + (float)(rng.NextDouble() - 0.5) * 12f) * Mathf.Deg2Rad;
            float r = ring + (float)(rng.NextDouble() - 0.5) * 5f;
            Vector3 p = centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
            // Leave the four road mouths open.
            if (Mathf.Abs(Mathf.Sin(a * 2f)) < 0.18f)
                continue;
            Quaternion facing = Face(p, centre) * Quaternion.Euler(0f, (float)(rng.NextDouble() - 0.5) * 12f, 0f);
            GameObject house = Place("building_0" + (1 + rng.Next(5)), p, facing, root.transform, 0.92f + (float)rng.NextDouble() * 0.16f);
            if (house == null) continue;
            Vector3 door = Vector3.Lerp(p, centre, 4.5f / r);
            doors.Add(door);
            paths.Add(new List<Vector3> { Vector3.Lerp(p, centre, 2.5f / r), Vector3.Lerp(p, centre, (r - (town ? 14f : 9f)) / r) });

            // Behind it: a shed, a log pile or a fence run.
            Vector3 back = p + (p - centre).normalized * 7f;
            int extra = rng.Next(4);
            if (extra == 0) Place("shed_wood_0" + (1 + rng.Next(2)), back, Face(back, centre), root.transform, 1f);
            else if (extra == 1) Place("log_wood_0" + (rng.Next(2) == 0 ? "1" : "2a"), back, Quaternion.Euler(0f, rng.Next(360), 0f), root.transform, 1f);
            else if (extra == 2) Fence(back, (p - centre).normalized, root.transform, rng);
        }

        // The square: well, stalls, benches, banners, wagon, trough, lantern posts.
        Place("well_01", centre, Quaternion.Euler(0f, rng.Next(360), 0f), root.transform, 1f);
        int stalls = town ? 8 : 2;
        var spots = new List<Vector3> { centre };
        for (int i = 0; i < stalls; i++)
        {
            float a = (i + 0.5f) / stalls * Mathf.PI * 2f + 0.3f;
            float r = town ? 9.5f : 6.5f;
            Vector3 p = centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
            Quaternion facing = Face(p, centre);
            Place("awning_standing_01" + (i % 2 == 0 ? "a" : "b"), p, facing, root.transform, 1f);
            Stock(p, facing, root.transform, rng);
            spots.Add(Vector3.Lerp(p, centre, 0.35f));
        }
        for (int i = 0; i < (town ? 6 : 3); i++)
        {
            float a = (float)rng.NextDouble() * Mathf.PI * 2f;
            Vector3 p = centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (town ? 13f : 8.5f);
            Place("bench_wood_0" + (1 + rng.Next(3)), p, Face(p, centre), root.transform, 1f);
        }
        Place("wagon_01", centre + new Vector3(ring * 0.55f, 0f, ring * 0.25f), Quaternion.Euler(0f, rng.Next(360), 0f), root.transform, 1f);
        Place("trough_01", centre + new Vector3(-ring * 0.45f, 0f, ring * 0.35f), Quaternion.Euler(0f, rng.Next(360), 0f), root.transform, 1f);
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
            Vector3 p = centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (town ? 15f : 10f);
            LampPost(p, root.transform);
        }
        foreach (int s in new[] { -1, 1 })
            Place("banner_01" + (s < 0 ? "a" : "b"), centre + Vector3.right * s * (ring + 3f) + Vector3.forward * 3f,
                Quaternion.Euler(0f, s < 0 ? 90f : -90f, 0f), root.transform, 1f);

        WelcomeSign(centre - Vector3.forward * (ring + 6f), name, town, root.transform);

        // Farmland around the village: fenced fields of crops, haystacks.
        int fields = town ? 5 : 3;
        for (int f = 0; f < fields; f++)
        {
            float a = (f + 0.5f) / fields * Mathf.PI * 2f + (float)rng.NextDouble() * 0.4f;
            Vector3 c = centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (ring + 26f);
            if (!WorldGround.TryGetGround(c, out Vector3 cg, out Vector3 cn) || cn.y < 0.93f || WaterBodies.InsideWater(cg))
                continue;
            Field(cg, Quaternion.LookRotation(Flat(centre - cg).normalized), root.transform, rng);
            clearings.Add(new Vector4(cg.x, 0f, cg.z, 16f));
        }

        // People: a settlement so wanderers know the square and their doors.
        Settlement settlement = root.AddComponent<Settlement>();
        settlement.title = name;
        settlement.center = centre;
        settlement.ringRadius = town ? 12f : 8f;
        settlement.doors = doors.ToArray();
        settlement.spots = spots.ToArray();
        int people = town ? 10 : 4 + rng.Next(3);
        for (int i = 0; i < people; i++)
        {
            Vector3 p = settlement.RandomPoint();
            Villager v = Villager.Create(root.transform, WorldGround.Snap(p), Quaternion.Euler(0f, rng.Next(360), 0f),
                Villager.Role.Wanderer, palette, rng, name + " villager");
            v.settlement = settlement;
        }
    }

    // A field: furrows painted into the ground, crops as one merged mesh where every stalk or head
    // sits on the real ground, a fence around it, sacks and a barrel at the corner.
    void Field(Vector3 centre, Quaternion rot, Transform parent, System.Random rng)
    {
        Transform root = new GameObject("Field").transform;
        root.SetParent(parent, true);
        root.SetPositionAndRotation(centre, rot);
        int crop = rng.Next(2); // 0 wheat, 1 cabbages
        const float w = 22f, d = 14f;
        const int rows = 10;

        // Furrows: dirt rows in the terrain itself, so they follow the slope.
        for (int r = 0; r < rows; r++)
        {
            float x = -w * 0.5f + 1.2f + r * (w - 2.4f) / (rows - 1);
            paths.Add(new List<Vector3> { root.TransformPoint(new Vector3(x, 0f, -d * 0.5f + 0.8f)), root.TransformPoint(new Vector3(x, 0f, d * 0.5f - 0.8f)) });
        }

        Mesh unit = Resources.GetBuiltinResource<Mesh>(crop == 0 ? "Cube.fbx" : "Sphere.fbx");
        var parts = new List<CombineInstance>(600);
        Matrix4x4 toLocal = root.worldToLocalMatrix;
        for (int r = 0; r < rows; r++)
        {
            float x = -w * 0.5f + 1.2f + r * (w - 2.4f) / (rows - 1);
            int count = crop == 0 ? 34 : 14;
            for (int p = 0; p < count; p++)
            {
                float z = -d * 0.5f + 1f + p * (d - 2f) / (count - 1) + (float)(rng.NextDouble() - 0.5) * 0.25f;
                Vector3 local = new Vector3(x + (float)(rng.NextDouble() - 0.5) * 0.35f, 0f, z);
                Vector3 world = WorldGround.Snap(root.TransformPoint(local));
                Matrix4x4 m;
                if (crop == 0)
                {
                    float h = 0.55f + (float)rng.NextDouble() * 0.3f;
                    Quaternion lean = Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 14f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 14f);
                    m = Matrix4x4.TRS(world + Vector3.up * h * 0.5f, lean, new Vector3(0.07f, h, 0.07f));
                }
                else
                {
                    float s = 0.32f + (float)rng.NextDouble() * 0.12f;
                    m = Matrix4x4.TRS(world + Vector3.up * s * 0.35f, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), new Vector3(s, s * 0.75f, s));
                }
                parts.Add(new CombineInstance { mesh = unit, transform = toLocal * m });
            }
        }
        var mesh = new Mesh { name = "Crops", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.CombineMeshes(parts.ToArray(), true, true);
        GameObject crops = new GameObject("Crops");
        crops.transform.SetParent(root, false);
        crops.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = crops.AddComponent<MeshRenderer>();
        mr.sharedMaterial = crop == 0
            ? MeshForge.Lit("Wheat", new Color(0.82f, 0.68f, 0.34f), 0.1f)
            : MeshForge.Lit("Cabbage", new Color(0.4f, 0.6f, 0.3f), 0.15f);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        // Fence: posts on the ground, rails between neighbouring posts.
        Material fence = MeshForge.Lit("FieldFence", new Color(0.4f, 0.29f, 0.17f), 0.15f);
        foreach (int s in new[] { -1, 1 })
        {
            Vector3 prev = Vector3.zero;
            bool havePrev = false;
            for (float x = -w * 0.5f; x <= w * 0.5f + 0.01f; x += 2.75f)
            {
                Vector3 post = WorldGround.Snap(root.TransformPoint(new Vector3(x, 0f, s * d * 0.5f)));
                GameObject p = GameObject.CreatePrimitive(PrimitiveType.Cube);
                p.transform.SetParent(root, true);
                p.transform.position = post + Vector3.up * 0.55f;
                p.transform.rotation = rot;
                p.transform.localScale = new Vector3(0.1f, 1.1f, 0.1f);
                p.GetComponent<Renderer>().sharedMaterial = fence;
                Vector3 top = post + Vector3.up * 0.85f;
                if (havePrev)
                {
                    GameObject rail = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Destroy(rail.GetComponent<Collider>());
                    rail.transform.SetParent(root, true);
                    rail.transform.position = (prev + top) * 0.5f;
                    rail.transform.rotation = Quaternion.LookRotation(top - prev);
                    rail.transform.localScale = new Vector3(0.06f, 0.06f, Vector3.Distance(prev, top));
                    rail.GetComponent<Renderer>().sharedMaterial = fence;
                }
                prev = top;
                havePrev = true;
            }
        }

        // Sacks of harvest and a barrel at the corner.
        Place("sack_02_set", root.TransformPoint(new Vector3(w * 0.5f + 1.8f, 0f, -d * 0.5f + 1.5f)), rot, root, 1f);
        Place("barrel_01", root.TransformPoint(new Vector3(w * 0.5f + 1.8f, 0f, -d * 0.5f + 3.2f)), rot, root, 1f);
    }

    void Stock(Vector3 stall, Quaternion facing, Transform parent, System.Random rng)
    {
        string[] goods = { "crate_01", "crate_02", "crate_03", "barrel_01", "barrel_02", "sack_02_set", "basket_01" };
        Vector3 right = facing * Vector3.right;
        for (int k = 0; k < 3; k++)
        {
            Vector3 p = stall + right * (-1.1f + k * 1.1f) + facing * Vector3.back * 0.6f;
            Place(goods[rng.Next(goods.Length)], p, facing * Quaternion.Euler(0f, rng.Next(-20, 20), 0f), parent, 1f);
        }
    }

    void Fence(Vector3 at, Vector3 outward, Transform parent, System.Random rng)
    {
        Vector3 along = Vector3.Cross(Vector3.up, outward);
        Quaternion rot = Quaternion.LookRotation(along);
        for (int k = -1; k <= 1; k++)
            Place("fence_wood_0" + (rng.Next(2) + 1) + "a", at + along * k * 2.2f, rot, parent, 1f);
    }

    void LampPost(Vector3 at, Transform parent)
    {
        at = WorldGround.Snap(at);
        Material wood = MeshForge.Lit("LampPostWood", new Color(0.3f, 0.21f, 0.13f), 0.2f);
        Material iron = MeshForge.Lit("LanternIron", new Color(0.08f, 0.08f, 0.09f), 0.45f, 0.6f);
        Material glass = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "VillageLanternGlass" };
        glass.color = new Color(1f, 0.78f, 0.45f);
        glass.EnableKeyword("_EMISSION");
        Transform root = new GameObject("Lamp post").transform;
        root.SetParent(parent, true);
        root.position = at;
        Prim(PrimitiveType.Cube, root, wood, new Vector3(0f, 1.4f, 0f), new Vector3(0.14f, 2.8f, 0.14f), true);
        Prim(PrimitiveType.Cube, root, wood, new Vector3(0.3f, 2.7f, 0f), new Vector3(0.6f, 0.08f, 0.08f), false);
        Prim(PrimitiveType.Cube, root, iron, new Vector3(0.55f, 2.52f, 0f), new Vector3(0.2f, 0.05f, 0.2f), false);
        Prim(PrimitiveType.Cube, root, glass, new Vector3(0.55f, 2.36f, 0f), new Vector3(0.15f, 0.24f, 0.15f), false);
        Light l = new GameObject("Lamp").AddComponent<Light>();
        l.transform.SetParent(root, false);
        l.transform.localPosition = new Vector3(0.55f, 2.3f, 0f);
        l.type = LightType.Point;
        l.color = new Color(1f, 0.68f, 0.35f);
        l.range = 9f;
        l.shadows = LightShadows.None;
        root.gameObject.AddComponent<NightLamp>().Init(l, glass);
    }

    void WelcomeSign(Vector3 at, string name, bool town, Transform parent)
    {
        at = WorldGround.Snap(at);
        Transform root = new GameObject("Welcome sign").transform;
        root.SetParent(parent, true);
        root.position = at;
        root.rotation = Quaternion.LookRotation(Vector3.forward);
        Material wood = MeshForge.Lit("SignPost", new Color(0.36f, 0.26f, 0.16f), 0.15f);
        Material board = MeshForge.Lit("SignBoard", new Color(0.62f, 0.48f, 0.3f), 0.2f);
        foreach (int s in new[] { -1, 1 })
            Prim(PrimitiveType.Cube, root, wood, new Vector3(s * 1.2f, 1.2f, 0f), new Vector3(0.14f, 2.4f, 0.14f), true);
        Prim(PrimitiveType.Cube, root, board, new Vector3(0f, 2.0f, 0f), new Vector3(2.7f, 0.7f, 0.08f), false);
        string text = (town ? "MARKET TOWN OF\n" : "WELCOME TO\n") + name.ToUpperInvariant();
        Color ink = new Color(0.16f, 0.1f, 0.05f);
        SignText.Make(root, text, new Vector3(0f, 2.0f, -0.045f), Quaternion.identity, new Vector2(2.5f, 0.6f), ink);
        SignText.Make(root, text, new Vector3(0f, 2.0f, 0.045f), Quaternion.Euler(0f, 180f, 0f), new Vector2(2.5f, 0.6f), ink);
    }

    void Road(Vector3 from, Vector3 to)
    {
        var pts = new List<Vector3>();
        var course = new List<Vector3>();
        Vector3 dir = Flat(to - from);
        float len = dir.magnitude;
        if (len < 20f) return;
        dir /= len;
        Vector3 side = Vector3.Cross(Vector3.up, dir);
        int n = Mathf.CeilToInt(len / 8f);
        for (int i = 0; i <= n; i++)
        {
            float t = i / (float)n;
            Vector3 p = Vector3.Lerp(from, to, t) + side * Mathf.Sin(t * Mathf.PI * 3f) * Mathf.Min(18f, len * 0.04f) * Mathf.Sin(t * Mathf.PI);
            course.Add(WorldGround.Snap(p));
            if (WaterBodies.InsideWater(WorldGround.Snap(p))) continue;
            pts.Add(WorldGround.Snap(p));
        }
        Roads.Add(course);
        if (pts.Count > 1)
            paths.Add(pts);
    }

    // ---------------------------------------------------------------- helpers

    Quaternion Face(Vector3 from, Vector3 target)
    {
        Vector3 d = Flat(target - from);
        if (d.sqrMagnitude < 0.01f) return Quaternion.identity;
        Quaternion q = Quaternion.LookRotation(d.normalized);
        return DoorFacesPlusZ ? q : q * Quaternion.Euler(0f, 180f, 0f);
    }

    GameObject Place(string prefab, Vector3 at, Quaternion rot, Transform parent, float scale)
    {
        GameObject p = P(prefab);
        if (p == null) return null;
        Vector3 g = WorldGround.Snap(at);
        GameObject go = Instantiate(p, g, rot, parent);
        go.transform.localScale *= scale;
        if (prefab.StartsWith("building_") || prefab.StartsWith("shed_"))
            Foundation(go);
        else
            Ground(go);
        return go;
    }

    // Sits an object on the lowest ground under its real footprint (corners and centre), so no
    // edge hovers over a slope; on uneven ground it is slightly sunk on the high side instead.
    public static void Ground(GameObject go)
    {
        Renderer[] rs = go.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return;
        Bounds b = rs[0].bounds;
        for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
        float low = float.MaxValue;
        for (int ix = -1; ix <= 1; ix++)
            for (int iz = -1; iz <= 1; iz++)
            {
                Vector3 probe = new Vector3(b.center.x + ix * b.extents.x * 0.95f, 0f, b.center.z + iz * b.extents.z * 0.95f);
                if (WorldGround.TryGetGround(probe, out Vector3 pg, out _))
                    low = Mathf.Min(low, pg.y);
            }
        if (low < float.MaxValue)
            go.transform.position += Vector3.up * (low - 0.08f - b.min.y);
    }

    static Material foundationMat;

    // Buildings: level with the highest ground under them (never buried), on a stone foundation
    // that runs down to the lowest ground (never floating).
    public static void Foundation(GameObject go)
    {
        // Footprint measured in the building's own axes, so a turned house gets a fitted base.
        Transform tr = go.transform;
        bool any = false;
        Bounds lb = new Bounds();
        foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue;
            Bounds mb = mf.sharedMesh.bounds;
            for (int k = 0; k < 8; k++)
            {
                Vector3 c = mb.center + Vector3.Scale(mb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                Vector3 l = tr.InverseTransformPoint(mf.transform.TransformPoint(c));
                if (!any) { lb = new Bounds(l, Vector3.zero); any = true; } else lb.Encapsulate(l);
            }
        }
        if (!any) { Ground(go); return; }

        float low = float.MaxValue, high = float.MinValue;
        for (int ix = -1; ix <= 1; ix++)
            for (int iz = -1; iz <= 1; iz++)
            {
                Vector3 probe = tr.TransformPoint(new Vector3(lb.center.x + ix * lb.extents.x * 0.95f, lb.min.y, lb.center.z + iz * lb.extents.z * 0.95f));
                if (!WorldGround.TryGetGround(probe, out Vector3 pg, out _)) continue;
                low = Mathf.Min(low, pg.y);
                high = Mathf.Max(high, pg.y);
            }
        if (low == float.MaxValue) return;

        float minY = tr.TransformPoint(new Vector3(lb.center.x, lb.min.y, lb.center.z)).y;
        float baseY = high + 0.05f;
        tr.position += Vector3.up * (baseY - minY);

        if (foundationMat == null)
            foundationMat = MeshForge.Lit("HouseFoundation", new Color(0.62f, 0.6f, 0.56f), 0.1f, 0f, ShopDecor.StoneBlocks());
        float depth = baseY - low + 0.6f;
        float sy = Mathf.Max(0.0001f, tr.lossyScale.y);
        GameObject f = GameObject.CreatePrimitive(PrimitiveType.Cube);
        f.name = "Foundation";
        f.transform.SetParent(tr, false);
        f.transform.localRotation = Quaternion.identity;
        f.transform.localScale = new Vector3(lb.size.x * 0.93f, depth / sy, lb.size.z * 0.93f);
        f.transform.localPosition = new Vector3(lb.center.x, lb.min.y - (depth * 0.5f - 0.12f) / sy, lb.center.z);
        f.GetComponent<Renderer>().sharedMaterial = foundationMat;
    }

    static GameObject Prim(PrimitiveType type, Transform parent, Material mat, Vector3 pos, Vector3 scale, bool solid)
    {
        GameObject g = GameObject.CreatePrimitive(type);
        if (!solid) Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
        return g;
    }

    static Villager.Palette BuildPalette()
    {
        Material M(string k, Color c) => MeshForge.Lit("Villager" + k, c, 0.15f);
        return new Villager.Palette
        {
            skin = new[] { M("Skin1", new Color(0.86f, 0.68f, 0.55f)), M("Skin2", new Color(0.65f, 0.45f, 0.32f)), M("Skin3", new Color(0.45f, 0.3f, 0.2f)) },
            cloth = new[] { M("Cloth1", new Color(0.55f, 0.2f, 0.18f)), M("Cloth2", new Color(0.25f, 0.38f, 0.6f)), M("Cloth3", new Color(0.4f, 0.48f, 0.25f)), M("Cloth4", new Color(0.75f, 0.62f, 0.38f)) },
            trousers = new[] { M("Trousers1", new Color(0.3f, 0.24f, 0.17f)), M("Trousers2", new Color(0.22f, 0.22f, 0.26f)) },
            hair = new[] { M("Hair1", new Color(0.15f, 0.1f, 0.06f)), M("Hair2", new Color(0.55f, 0.35f, 0.15f)), M("Hair3", new Color(0.7f, 0.7f, 0.68f)) },
            dark = M("Dark", new Color(0.12f, 0.1f, 0.08f)),
            straw = M("Straw", new Color(0.82f, 0.7f, 0.4f)),
            metal = M("Metal", new Color(0.5f, 0.5f, 0.52f)),
            wood = M("Wood", new Color(0.4f, 0.27f, 0.15f)),
        };
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
}
