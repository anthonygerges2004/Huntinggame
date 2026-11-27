using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Landmarks across the valley, built after the villages:
///   WATCHTOWERS      stone towers from the castle kit guarding each village's entrance road;
///   THE RUINED FORT  four towers (some broken), curtain walls (some crumbled) and a gate on a
///                    commanding hill, with an abandoned camp inside;
///   ANCIENT RUINS    fallen wall sections and a toppled tower half-sunk in the wild;
///   BRIDGES          walkable timber bridges with posts and railings where roads cross water;
///   THE LAKE JETTY   a dock out over the lake, a fishing hut on the shore, barrels, a bench;
///   HUNTERS' CAMPS   tents, a campfire, log seats, a pelt drying rack and a lantern in the woods;
///   CHICKENS         pecking and wandering around every village.
/// Castle pieces come from the same kit the castle was built from (CastleBuilder.kit) and are
/// measured at runtime, so they fit whatever scale the kit has. Enabled = false to turn off.
/// </summary>
public class WorldLandmarks : MonoBehaviour
{
    public const bool Enabled = true;

    GameObject kit;
    float kitScale = 2f;
    readonly List<Vector3> taken = new List<Vector3>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (Enabled && Object.FindAnyObjectByType<WorldLandmarks>() == null)
            new GameObject("_WorldLandmarks").AddComponent<WorldLandmarks>();
    }

    IEnumerator Start()
    {
        // After the villages (and their roads) exist.
        float waited = 0f;
        while (!VillageBuilder.Done && waited < 25f)
        {
            waited += 0.5f;
            yield return new WaitForSeconds(0.5f);
        }

        foreach (CastleBuilder b in Object.FindObjectsByType<CastleBuilder>(FindObjectsInactive.Include))
            if (b != null && b.kit != null) { kit = b.kit; kitScale = b.scale; break; }

        Transform body = PlayerView.Body();
        Vector3 spawn = body != null ? body.position : Vector3.zero;
        taken.Add(spawn);
        foreach (var v in VillageBuilder.Villages) taken.Add(v.centre);
        if (WildLegends.CirclePosition != Vector3.zero) taken.Add(WildLegends.CirclePosition);

        var clear = new List<Vector4>();
        Try(() => Watchtowers(clear));
        yield return null;
        Try(() => RuinedFort(spawn, clear));
        yield return null;
        Try(() => Ruins(spawn, clear));
        yield return null;
        Try(Bridges);
        yield return null;
        Try(() => LakeJetty(spawn));
        yield return null;
        Try(() => HuntersCamps(spawn, clear));
        yield return null;
        Try(Chickens);
        if (clear.Count > 0)
            StoneCircleTrail.PaintPaths(new List<List<Vector3>>(), clear);
        Debug.Log("[WorldLandmarks] Landmarks built" + (kit == null ? " (no castle kit found: towers and fort skipped)." : "."));
    }

    static void Try(System.Action a)
    {
        try { a(); }
        catch (System.Exception e) { Debug.LogWarning("[WorldLandmarks] " + e.Message); }
    }

    // ---------------------------------------------------------------- castle-kit pieces

    static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        for (int i = 0; i < t.childCount; i++)
        {
            Transform f = FindDeep(t.GetChild(i), name);
            if (f != null) return f;
        }
        return null;
    }

    /// <summary>A castle piece, scaled like the castle, its footprint centred on xz, sitting at baseY.</summary>
    GameObject Piece(string name, Vector3 centreXZ, float baseY, Quaternion rot, Transform parent, bool collide = true)
    {
        if (kit == null) return null;
        Transform src = FindDeep(kit.transform, name);
        if (src == null) return null;
        GameObject holder = new GameObject(name);
        holder.transform.SetParent(parent, true);
        holder.transform.SetPositionAndRotation(Vector3.zero, rot);
        holder.transform.localScale = Vector3.one * kitScale;
        GameObject copy = Instantiate(src.gameObject, holder.transform, false);
        copy.transform.localPosition = Vector3.zero;
        Bounds b = Bounds(holder);
        holder.transform.position = new Vector3(centreXZ.x - b.center.x, baseY - b.min.y, centreXZ.z - b.center.z);
        if (collide)
            foreach (MeshFilter mf in copy.GetComponentsInChildren<MeshFilter>())
                if (mf.GetComponent<Collider>() == null) mf.gameObject.AddComponent<MeshCollider>();
        return holder;
    }

    static Bounds Bounds(GameObject g)
    {
        Renderer[] rs = g.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(g.transform.position, Vector3.one);
        Bounds b = rs[0].bounds;
        for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
        return b;
    }

    // Rotation that lays a piece's long horizontal axis along dir.
    Quaternion Along(string name, Vector3 dir)
    {
        GameObject probe = Piece(name, Vector3.zero, -500f, Quaternion.identity, transform, false);
        if (probe == null) return Quaternion.LookRotation(dir);
        Vector3 size = Bounds(probe).size;
        Destroy(probe);
        Quaternion look = Quaternion.LookRotation(Flat(dir).normalized);
        return size.x > size.z ? look * Quaternion.Euler(0f, -90f, 0f) : look;
    }

    float LengthOf(string name)
    {
        GameObject probe = Piece(name, Vector3.zero, -500f, Quaternion.identity, transform, false);
        if (probe == null) return 8f;
        Vector3 s = Bounds(probe).size;
        Destroy(probe);
        return Mathf.Max(s.x, s.z);
    }

    // A tower of stacked mid sections with a top.
    void Tower(Vector3 at, int levels, bool ruined, Transform parent)
    {
        float y = LowestUnder(at, 3f) - 0.3f;
        for (int i = 0; i < levels; i++)
        {
            string part = ruined && i == levels - 1 ? "Tower_mid_hollow_ruined" : "Tower_Mid";
            GameObject p = Piece(part, at, y, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), parent);
            if (p == null) return;
            y = Bounds(p).max.y - 0.02f;
        }
        if (!ruined)
            Piece(Random.value < 0.5f ? "Tower_top_1" : "Roof_Cone", at, y, Quaternion.identity, parent);
    }

    // ---------------------------------------------------------------- landmarks

    void Watchtowers(List<Vector4> clear)
    {
        if (kit == null) return;
        foreach (var v in VillageBuilder.Villages)
        {
            Vector3 at = v.centre - Vector3.forward * (v.ring + 12f) + Vector3.right * 7f;
            if (WaterBodies.InsideWater(WorldGround.Snap(at))) continue;
            GameObject root = new GameObject("Watchtower " + v.name);
            Tower(at, v.town ? 3 : 2, false, root.transform);
            clear.Add(new Vector4(at.x, 0f, at.z, 6f));
        }
    }

    void RuinedFort(Vector3 spawn, List<Vector4> clear)
    {
        if (kit == null) return;
        Vector3 site = HighGround(spawn, 180f, 420f, 70f);
        if (site == Vector3.zero) return;
        taken.Add(site);
        GameObject root = new GameObject("Ruined fort");
        root.transform.position = site;
        float wall = LengthOf("Wall_2x4_walkway");
        float half = wall * 0.5f + 3f;
        Vector3[] corners = { new Vector3(-half, 0, -half), new Vector3(half, 0, -half), new Vector3(half, 0, half), new Vector3(-half, 0, half) };
        for (int i = 0; i < 4; i++)
            Tower(site + corners[i], i == 1 ? 1 : 2, i == 1 || i == 3, root.transform);

        for (int i = 0; i < 4; i++)
        {
            Vector3 a = corners[i], b = corners[(i + 1) % 4];
            Vector3 mid = site + (a + b) * 0.5f;
            Vector3 dir = b - a;
            string part = i == 0 ? "Gate_2x4_doorway" : (i == 2 ? "Wall_2x4_ruined" : "Wall_2x4_walkway");
            if (FindDeep(kit.transform, part) == null) part = "Wall_2x4_walkway";
            Piece(part, mid, LowestUnder(mid, wall * 0.5f) - 0.3f, Along(part, dir), root.transform);
        }

        // An abandoned camp inside the walls.
        Prop("FCP_Campfire_Type1_Color1", site + new Vector3(1.5f, 0f, 1f), root.transform, false);
        Prop("rpgpp_lt_crate_01", site + new Vector3(-3f, 0f, 2f), root.transform, true);
        Prop("rpgpp_lt_barrel_01", site + new Vector3(-3.5f, 0f, -1.5f), root.transform, true);
        Prop("rpgpp_lt_banner_01a", site + new Vector3(0f, 0f, -half + 2f), root.transform, true);
        clear.Add(new Vector4(site.x, 0f, site.z, half + 8f));
        Sign(site + new Vector3(0f, 0f, -half - 9f), "THE OLD FORT", root.transform);
    }

    void Ruins(Vector3 spawn, List<Vector4> clear)
    {
        if (kit == null) return;
        for (int n = 0; n < 3; n++)
        {
            Vector3 site = OpenGround(spawn, 140f, 420f, 90f);
            if (site == Vector3.zero) return;
            taken.Add(site);
            GameObject root = new GameObject("Ancient ruins");
            for (int k = 0; k < 3; k++)
            {
                Vector3 p = site + Quaternion.Euler(0f, k * 120f + Random.Range(-20f, 20f), 0f) * Vector3.forward * Random.Range(3f, 7f);
                string part = k == 0 ? "Wall_2x4_ruined" : (k == 1 ? "Wall_2x4_walkway" : "Tower_mid_hollow_ruined");
                GameObject g = Piece(part, p, LowestUnder(p, 3f) - 0.9f, Quaternion.Euler(Random.Range(-8f, 8f), Random.Range(0f, 360f), Random.Range(-10f, 10f)), root.transform);
            }
            Prop("FCP_RockCluster_Type1_Color1", site + Vector3.right * 4f, root.transform, true);
            clear.Add(new Vector4(site.x, 0f, site.z, 10f));
        }
    }

    void Bridges()
    {
        Material deck = MeshForge.Lit("BridgeDeck", Color.white, 0.25f, 0f,
            MeshForge.WoodGrain(new Color(0.5f, 0.36f, 0.22f), new Color(0.3f, 0.2f, 0.11f)));
        Material post = MeshForge.Lit("BridgePost", new Color(0.3f, 0.21f, 0.13f), 0.2f);
        foreach (List<Vector3> road in VillageBuilder.Roads)
        {
            int i = 0;
            while (i < road.Count)
            {
                if (!WaterBodies.InsideWater(road[i])) { i++; continue; }
                int start = Mathf.Max(0, i - 1);
                while (i < road.Count && WaterBodies.InsideWater(road[i])) i++;
                int end = Mathf.Min(road.Count - 1, i);
                Bridge(road[start], road[end], deck, post);
            }
        }
    }

    void Bridge(Vector3 a, Vector3 b, Material deck, Material post)
    {
        // Ends a little back on dry land, deck just above the water.
        Vector3 dir = Flat(b - a);
        float len = dir.magnitude;
        if (len < 4f || len > 80f) return;
        dir /= len;
        a -= dir * 3f; b += dir * 3f; len += 6f;
        float surface = float.MinValue;
        for (float t = 0f; t <= 1f; t += 0.1f)
            if (WaterBodies.SurfaceAt(Vector3.Lerp(a, b, t), 0f, out float s, out _)) surface = Mathf.Max(surface, s);
        float y = Mathf.Max(WorldGround.Snap(a).y, WorldGround.Snap(b).y, surface + 0.8f);

        GameObject root = new GameObject("Bridge");
        root.transform.position = Vector3.Lerp(a, b, 0.5f);
        root.transform.rotation = Quaternion.LookRotation(dir);
        int planks = Mathf.CeilToInt(len / 0.5f);
        for (int k = 0; k < planks; k++)
        {
            float z = -len * 0.5f + (k + 0.5f) * len / planks;
            float arch = Mathf.Sin((k + 0.5f) / planks * Mathf.PI) * Mathf.Min(1.2f, len * 0.04f);
            GameObject p = Prim(PrimitiveType.Cube, root.transform, deck, new Vector3(0f, y - root.transform.position.y + arch, z),
                new Vector3(3.2f, 0.12f, len / planks * 0.92f), true);
            p.transform.localRotation = Quaternion.Euler(Random.Range(-1f, 1f), 0f, Random.Range(-1.5f, 1.5f));
        }
        for (float z = -len * 0.5f; z <= len * 0.5f + 0.01f; z += 3f)
        {
            float arch = Mathf.Sin((z / len + 0.5f) * Mathf.PI) * Mathf.Min(1.2f, len * 0.04f);
            foreach (int s in new[] { -1, 1 })
            {
                float top = y - root.transform.position.y + arch + 1.0f;
                float bottom = Mathf.Min(top - 1f, (surface > float.MinValue ? surface : y) - root.transform.position.y - 1.5f);
                Prim(PrimitiveType.Cube, root.transform, post, new Vector3(s * 1.6f, (top + bottom) * 0.5f, z), new Vector3(0.18f, top - bottom, 0.18f), true);
            }
        }
        foreach (int s in new[] { -1, 1 })
            Prim(PrimitiveType.Cube, root.transform, post, new Vector3(s * 1.6f, y - root.transform.position.y + Mathf.Min(1.2f, len * 0.04f) * 0.7f + 0.95f, 0f),
                new Vector3(0.1f, 0.1f, len), false);
    }

    void LakeJetty(Vector3 spawn)
    {
        LakeWater lake = null;
        foreach (LakeWater l in WaterBodies.Lakes)
            if (l != null && (lake == null || l.Radius > lake.Radius)) lake = l;
        if (lake == null) return;

        // The shore point nearest spawn.
        Vector3 toSpawn = Flat(spawn - lake.Center).normalized;
        if (toSpawn.sqrMagnitude < 0.01f) toSpawn = Vector3.forward;
        Vector3 shore = lake.Center + toSpawn * lake.Radius;
        Vector3 outDir = -toSpawn;
        float y = lake.SurfaceY + 0.6f;
        Material deck = MeshForge.Lit("BridgeDeck", Color.white, 0.25f, 0f,
            MeshForge.WoodGrain(new Color(0.5f, 0.36f, 0.22f), new Color(0.3f, 0.2f, 0.11f)));
        Material post = MeshForge.Lit("BridgePost", new Color(0.3f, 0.21f, 0.13f), 0.2f);

        GameObject root = new GameObject("Lake jetty");
        root.transform.position = new Vector3(shore.x, y, shore.z);
        root.transform.rotation = Quaternion.LookRotation(outDir);
        float length = Mathf.Min(14f, lake.Radius * 0.6f);
        for (float z = -3f; z < length; z += 0.5f)
            Prim(PrimitiveType.Cube, root.transform, deck, new Vector3(0f, 0f, z + 0.25f), new Vector3(2.2f, 0.1f, 0.46f), true);
        for (float z = -2f; z <= length; z += 2.5f)
            foreach (int s in new[] { -1, 1 })
                Prim(PrimitiveType.Cube, root.transform, post, new Vector3(s * 1.05f, -1.2f, z), new Vector3(0.16f, 2.8f, 0.16f), true);
        Prop("rpgpp_lt_bench_wood_01", root.transform.TransformPoint(new Vector3(0f, 0f, length - 1f)), root.transform, true, y);
        Prop("rpgpp_lt_barrel_02", root.transform.TransformPoint(new Vector3(0.7f, 0f, 1f)), root.transform, true, y);
        Prop("rpgpp_lt_basket_01", root.transform.TransformPoint(new Vector3(-0.7f, 0f, 3f)), root.transform, true, y);
        Vector3 hut = shore - outDir * 8f + Vector3.Cross(Vector3.up, outDir) * 5f;
        Prop("rpgpp_lt_shed_wood_01", hut, root.transform, true);
        Sign(shore - outDir * 5f, "FISHING JETTY", root.transform);
    }

    void HuntersCamps(Vector3 spawn, List<Vector4> clear)
    {
        GameObject tent = GameObject.Find("FCP_Tent_Type1_Color1");
        for (int n = 0; n < 3; n++)
        {
            Vector3 site = OpenGround(spawn, 110f, 380f, 90f);
            if (site == Vector3.zero) return;
            taken.Add(site);
            GameObject root = new GameObject("Hunters' camp");
            root.transform.position = site;
            if (tent != null)
            {
                GameObject t = Instantiate(tent, WorldGround.Snap(site + new Vector3(-3f, 0f, 2f)), Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), root.transform);
                t.name = "Hunter tent";
            }
            Prop("FCP_Campfire_Type1_Color1", site, root.transform, false);
            for (int k = 0; k < 3; k++)
            {
                Vector3 p = site + Quaternion.Euler(0f, k * 120f + 30f, 0f) * Vector3.forward * 2.2f;
                GameObject log = Prop("rpgpp_lt_log_wood_01", p, root.transform, true);
                if (log != null) log.transform.rotation = Quaternion.LookRotation(Flat(site - p)) * Quaternion.Euler(0f, 90f, 0f);
            }
            Prop("rpgpp_lt_crate_02", site + new Vector3(3f, 0f, -1.5f), root.transform, true);
            PeltRack(site + new Vector3(2.5f, 0f, 3f), root.transform);
            clear.Add(new Vector4(site.x, 0f, site.z, 7f));
        }
    }

    void PeltRack(Vector3 at, Transform parent)
    {
        Material wood = MeshForge.Lit("RackWood", new Color(0.35f, 0.25f, 0.15f), 0.2f);
        Material pelt = MeshForge.Lit("RackPelt", new Color(0.55f, 0.38f, 0.22f), 0.05f);
        Transform root = new GameObject("Pelt rack").transform;
        root.SetParent(parent, true);
        root.position = WorldGround.Snap(at);
        foreach (int s in new[] { -1, 1 })
            Prim(PrimitiveType.Cube, root, wood, new Vector3(s * 0.9f, 0.9f, 0f), new Vector3(0.08f, 1.8f, 0.08f), true);
        Prim(PrimitiveType.Cube, root, wood, new Vector3(0f, 1.75f, 0f), new Vector3(2f, 0.07f, 0.07f), false);
        Prim(PrimitiveType.Cube, root, pelt, new Vector3(-0.35f, 1.2f, 0f), new Vector3(0.6f, 1f, 0.03f), false);
        Prim(PrimitiveType.Cube, root, MeshForge.Lit("RackPelt2", new Color(0.7f, 0.42f, 0.2f), 0.05f), new Vector3(0.4f, 1.25f, 0f), new Vector3(0.55f, 0.9f, 0.03f), false);
    }

    void Chickens()
    {
        GameObject chicken = Resources.Load<GameObject>("Village/Chicken_001");
        if (chicken == null) return;
        foreach (var v in VillageBuilder.Villages)
        {
            int count = v.town ? 8 : 5;
            for (int k = 0; k < count; k++)
            {
                Vector3 p = v.centre + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * Random.Range(4f, v.ring - 4f);
                GameObject c = Instantiate(chicken, WorldGround.Snap(p), Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                // The model ships with its own mover that requires its CharacterController:
                // remove the scripts first (immediately), then the colliders can go.
                foreach (MonoBehaviour mb in c.GetComponentsInChildren<MonoBehaviour>()) DestroyImmediate(mb);
                foreach (Collider col in c.GetComponentsInChildren<Collider>()) DestroyImmediate(col);
                c.AddComponent<Chicken>().home = v.centre;
                c.GetComponent<Chicken>().radius = v.ring - 3f;
            }
        }
    }

    // ---------------------------------------------------------------- placing

    GameObject Prop(string name, Vector3 at, Transform parent, bool collide, float y = float.NaN)
    {
        GameObject p = Resources.Load<GameObject>("Village/" + name);
        if (p == null) return null;
        Vector3 pos = float.IsNaN(y) ? WorldGround.Snap(at) : new Vector3(at.x, y, at.z);
        GameObject g = Instantiate(p, pos, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), parent);
        if (float.IsNaN(y)) VillageBuilder.Ground(g); // flush on slopes, never hovering
        if (!collide)
            foreach (Collider c in g.GetComponentsInChildren<Collider>()) Destroy(c);
        return g;
    }

    void Sign(Vector3 at, string text, Transform parent)
    {
        at = WorldGround.Snap(at);
        Transform root = new GameObject("Landmark sign").transform;
        root.SetParent(parent, true);
        root.position = at;
        Material wood = MeshForge.Lit("SignPost", new Color(0.36f, 0.26f, 0.16f), 0.15f);
        Material board = MeshForge.Lit("SignBoard", new Color(0.62f, 0.48f, 0.3f), 0.2f);
        Prim(PrimitiveType.Cube, root, wood, new Vector3(0f, 1.1f, 0f), new Vector3(0.13f, 2.2f, 0.13f), true);
        Prim(PrimitiveType.Cube, root, board, new Vector3(0f, 1.9f, 0f), new Vector3(1.8f, 0.42f, 0.07f), false);
        Color ink = new Color(0.16f, 0.1f, 0.05f);
        SignText.Make(root, text, new Vector3(0f, 1.9f, -0.04f), Quaternion.identity, new Vector2(1.65f, 0.34f), ink);
        SignText.Make(root, text, new Vector3(0f, 1.9f, 0.04f), Quaternion.Euler(0f, 180f, 0f), new Vector2(1.65f, 0.34f), ink);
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

    float LowestUnder(Vector3 at, float r)
    {
        float low = WorldGround.Snap(at).y;
        for (int k = 0; k < 8; k++)
        {
            float a = k / 8f * Mathf.PI * 2f;
            low = Mathf.Min(low, WorldGround.Snap(at + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r).y);
        }
        return low;
    }

    bool Free(Vector3 p, float spacing)
    {
        foreach (Vector3 t in taken)
            if (Vector3.Distance(Flat(t), Flat(p)) < spacing) return false;
        return true;
    }

    // The highest reasonably level ground in a ring around spawn.
    Vector3 HighGround(Vector3 spawn, float min, float max, float spacing)
    {
        Vector3 best = Vector3.zero;
        float bestY = float.MinValue;
        for (int a = 0; a < 36; a++)
            for (float d = min; d <= max; d += 40f)
            {
                Vector3 p = spawn + Quaternion.Euler(0f, a * 10f, 0f) * Vector3.forward * d;
                if (!WorldGround.TryGetGround(p, out Vector3 g, out Vector3 n) || n.y < 0.9f || WaterBodies.InsideWater(g)) continue;
                if (!Free(g, spacing + 120f)) continue;
                if (g.y > bestY) { bestY = g.y; best = g; }
            }
        return best;
    }

    Vector3 OpenGround(Vector3 spawn, float min, float max, float spacing)
    {
        for (int tries = 0; tries < 80; tries++)
        {
            Vector3 p = spawn + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * Random.Range(min, max);
            if (!WorldGround.TryGetGround(p, out Vector3 g, out Vector3 n) || n.y < 0.9f || WaterBodies.InsideWater(g)) continue;
            if (!Free(g, spacing)) continue;
            return g;
        }
        return Vector3.zero;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
}

/// <summary>A village chicken: pecks, then trots a few steps somewhere else near home.</summary>
public class Chicken : MonoBehaviour
{
    public Vector3 home;
    public float radius = 15f;
    Vector3 target;
    float wait;

    void Start() { target = transform.position; wait = Random.Range(0f, 3f); }

    void Update()
    {
        if ((transform.position - PlayerView.Position()).sqrMagnitude > 120f * 120f)
            return;
        Vector3 to = target - transform.position;
        to.y = 0f;
        if (to.magnitude < 0.2f)
        {
            wait -= Time.deltaTime;
            // Peck: a quick bob forward.
            transform.localRotation = Quaternion.Euler(Mathf.Max(0f, Mathf.Sin(Time.time * 9f)) * 25f, transform.eulerAngles.y, 0f);
            if (wait <= 0f)
            {
                target = home + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * Random.Range(1f, radius);
                wait = Random.Range(1.5f, 5f);
            }
            return;
        }
        Vector3 step = to.normalized * 1.2f * Time.deltaTime;
        Vector3 next = WorldGround.Snap(transform.position + step);
        transform.SetPositionAndRotation(next, Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(to.normalized), Time.deltaTime * 8f));
    }
}
