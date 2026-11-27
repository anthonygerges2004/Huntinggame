using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The pilgrims' trail to the stone circle. When play starts it lays a winding dirt path from
/// camp up to the standing stones (painted into the ground, steering around water, trees
/// cleared off it) and plants wooden arrow signposts along the way: "STONE CIRCLE · 320 m",
/// each arrow pointing up the trail. A big signboard marks the trailhead at camp.
/// Works on the runtime terrain data; nothing on disk changes.
/// </summary>
public class StoneCircleTrail : MonoBehaviour
{
    public const bool Enabled = true;
    const float Step = 6f;
    const float HalfWidth = 1.6f;
    const float SignEvery = 30f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (Enabled && Object.FindAnyObjectByType<StoneCircleTrail>() == null)
            new GameObject("_StoneCircleTrail").AddComponent<StoneCircleTrail>();
    }

    IEnumerator Start()
    {
        // After the forest is planted and the circle is built.
        yield return new WaitForSeconds(3f);
        float waited = 0f;
        while (WildLegends.CirclePosition == Vector3.zero && waited < 20f)
        {
            waited += 0.5f;
            yield return new WaitForSeconds(0.5f);
        }
        if (WildLegends.CirclePosition == Vector3.zero)
            yield break;

        GameObject tent = GameObject.Find("FCP_Tent_Type1_Color1");
        Transform body = PlayerView.Body();
        Vector3 camp = body != null ? body.position : (tent != null ? tent.transform.position : PlayerView.Position());
        List<Vector3> path = Route(camp, WildLegends.CirclePosition);
        if (path.Count < 2)
            yield break;

        PaintPath(path);
        Signs(path);
    }

    // ---------------------------------------------------------------- route

    static List<Vector3> Route(Vector3 camp, Vector3 circle)
    {
        Vector3 dir = Flat(circle - camp);
        float len = dir.magnitude;
        dir /= Mathf.Max(0.01f, len);
        Vector3 side = Vector3.Cross(Vector3.up, dir);
        Vector3 start = camp + dir * 14f;
        Vector3 end = circle - dir * 11f;
        float run = Vector3.Distance(Flat(start), Flat(end));
        int n = Mathf.Max(2, Mathf.CeilToInt(run / Step));
        float wander = Mathf.Min(30f, run * 0.08f);

        var pts = new List<Vector3>(n + 1);
        for (int i = 0; i <= n; i++)
        {
            float t = i / (float)n;
            // A gentle S-bend, fading to zero at both ends.
            float bend = Mathf.Sin(t * Mathf.PI * 2f) * wander * Mathf.Sin(t * Mathf.PI);
            Vector3 p = Vector3.Lerp(start, end, t) + side * bend;
            // Step around water.
            if (WaterBodies.InsideWater(WorldGround.Snap(p)))
            {
                for (float push = 6f; push <= 60f; push += 6f)
                {
                    if (!WaterBodies.InsideWater(WorldGround.Snap(p + side * push))) { p += side * push; break; }
                    if (!WaterBodies.InsideWater(WorldGround.Snap(p - side * push))) { p -= side * push; break; }
                }
            }
            pts.Add(WorldGround.Snap(p));
        }
        return pts;
    }

    // ---------------------------------------------------------------- ground

    public static void PaintPath(List<Vector3> path)
    {
        PaintPaths(new List<List<Vector3>> { path }, null);
    }

    /// <summary>
    /// Paints many dirt paths in one pass (the ground texture map is read and written once per
    /// terrain), and clears trees off them and out of any (centre, radius) circles given.
    /// </summary>
    public static void PaintPaths(List<List<Vector3>> paths, List<Vector4> clearCircles)
    {
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            if (terrain == null || terrain.terrainData == null)
                continue;
            Vector3 o = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            bool touches = false;
            foreach (List<Vector3> pl in paths)
                foreach (Vector3 p in pl)
                    if (p.x > o.x - 5f && p.x < o.x + size.x + 5f && p.z > o.z - 5f && p.z < o.z + size.z + 5f) { touches = true; break; }
            if (clearCircles != null)
                foreach (Vector4 c in clearCircles)
                    if (c.x > o.x - c.w && c.x < o.x + size.x + c.w && c.z > o.z - c.w && c.z < o.z + size.z + c.w) touches = true;
            if (!touches)
                continue;

            // The forest step already made a runtime copy; otherwise make one now.
            TerrainData data = terrain.terrainData;
            if (!data.name.Contains("(alive)") && !data.name.Contains("(Clone)"))
            {
                data = Object.Instantiate(data);
                terrain.terrainData = data;
                TerrainCollider col = terrain.GetComponent<TerrainCollider>();
                if (col != null) col.terrainData = data;
            }

            int layer = PathLayer(data);
            int aw = data.alphamapWidth, ah = data.alphamapHeight;
            float[,,] alpha = data.GetAlphamaps(0, 0, aw, ah);
            int layers = alpha.GetLength(2);
            float cellX = size.x / aw, cellZ = size.z / ah;
            float reach = HalfWidth + 1.4f;

            foreach (List<Vector3> path in paths)
            for (int i = 0; i < path.Count - 1; i++)
            {
                Vector2 a = new Vector2(path[i].x, path[i].z), b = new Vector2(path[i + 1].x, path[i + 1].z);
                int x0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(a.x, b.x) - reach - o.x) / cellX), 0, aw - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(a.x, b.x) + reach - o.x) / cellX), 0, aw - 1);
                int z0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(a.y, b.y) - reach - o.z) / cellZ), 0, ah - 1);
                int z1 = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(a.y, b.y) + reach - o.z) / cellZ), 0, ah - 1);
                Vector2 ab = b - a;
                float len2 = Mathf.Max(0.0001f, ab.sqrMagnitude);
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        Vector2 w = new Vector2(o.x + (x + 0.5f) * cellX, o.z + (z + 0.5f) * cellZ);
                        float t = Mathf.Clamp01(Vector2.Dot(w - a, ab) / len2);
                        float d = Vector2.Distance(w, a + ab * t);
                        // Ragged edge so it reads as a worn trail, not a stripe.
                        float edge = HalfWidth + (Mathf.PerlinNoise(w.x * 0.3f, w.y * 0.3f) - 0.5f) * 1.2f;
                        float k = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(edge - 0.5f, edge + 0.9f, d));
                        if (k <= alpha[z, x, layer])
                            continue;
                        float rest = 1f - k;
                        float others = 0f;
                        for (int l = 0; l < layers; l++) if (l != layer) others += alpha[z, x, l];
                        for (int l = 0; l < layers; l++)
                            alpha[z, x, l] = l == layer ? k : (others > 0.0001f ? alpha[z, x, l] / others * rest : rest / (layers - 1));
                    }
            }
            data.SetAlphamaps(0, 0, alpha);

            // Clear trees off the trail. They are shrunk away rather than removed, so the
            // tree list keeps its order (the chopping system refers to trees by index).
            TreeInstance[] trees = data.treeInstances;
            bool changed = false;
            for (int i = 0; i < trees.Length; i++)
            {
                Vector3 w = o + Vector3.Scale(trees[i].position, size);
                bool clear = false;
                foreach (List<Vector3> path in paths)
                    if (NearPath(path, w, 3.4f)) { clear = true; break; }
                if (!clear && clearCircles != null)
                    foreach (Vector4 c in clearCircles)
                        if (new Vector2(w.x - c.x, w.z - c.z).sqrMagnitude < c.w * c.w) { clear = true; break; }
                if (clear)
                {
                    trees[i].heightScale = 0f;
                    trees[i].widthScale = 0f;
                    changed = true;
                }
            }
            if (changed)
                data.SetTreeInstances(trees, true);
            terrain.Flush();
        }
    }

    static bool NearPath(List<Vector3> path, Vector3 w, float r)
    {
        Vector2 p = new Vector2(w.x, w.z);
        for (int i = 0; i < path.Count - 1; i++)
        {
            Vector2 a = new Vector2(path[i].x, path[i].z), b = new Vector2(path[i + 1].x, path[i + 1].z);
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(0.0001f, ab.sqrMagnitude));
            if ((a + ab * t - p).sqrMagnitude < r * r)
                return true;
        }
        return false;
    }

    // An existing dirt/path ground layer, or a new packed-earth one.
    static int PathLayer(TerrainData data)
    {
        TerrainLayer[] layers = data.terrainLayers;
        for (int i = 0; i < layers.Length; i++)
        {
            if (layers[i] == null) continue;
            string n = (layers[i].name + " " + (layers[i].diffuseTexture != null ? layers[i].diffuseTexture.name : "")).ToLowerInvariant();
            if (n.Contains("path") || n.Contains("dirt") || n.Contains("road") || n.Contains("soil") || n.Contains("gravel"))
                return i;
        }

        var tex = new Texture2D(128, 128, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
        for (int y = 0; y < 128; y++)
            for (int x = 0; x < 128; x++)
            {
                float n = Mathf.PerlinNoise(x * 0.08f, y * 0.08f) * 0.6f + Mathf.PerlinNoise(x * 0.35f, y * 0.35f) * 0.4f;
                Color c = Color.Lerp(new Color(0.36f, 0.27f, 0.18f), new Color(0.52f, 0.42f, 0.3f), n);
                tex.SetPixel(x, y, c);
            }
        tex.Apply();
        var layer = new TerrainLayer { diffuseTexture = tex, tileSize = new Vector2(4f, 4f), name = "TrailDirt" };
        var list = new List<TerrainLayer>(layers) { layer };
        data.terrainLayers = list.ToArray();
        return list.Count - 1;
    }

    // ---------------------------------------------------------------- signs

    void Signs(List<Vector3> path)
    {
        float total = 0f;
        for (int i = 0; i < path.Count - 1; i++) total += Vector3.Distance(path[i], path[i + 1]);

        // The trailhead board at camp.
        Vector3 dir0 = Flat(path[Mathf.Min(2, path.Count - 1)] - path[0]).normalized;
        BuildSign(path[0] + Vector3.Cross(Vector3.up, dir0) * 3f, dir0, "STONE CIRCLE", Mathf.RoundToInt(total + 11f), true);

        float walked = 0f, nextSign = SignEvery;
        for (int i = 0; i < path.Count - 1; i++)
        {
            float seg = Vector3.Distance(path[i], path[i + 1]);
            walked += seg;
            if (walked < nextSign || total - walked < 15f)
                continue;
            nextSign += SignEvery;
            int ahead = Mathf.Min(path.Count - 1, i + 3);
            Vector3 dir = Flat(path[ahead] - path[i]).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, dir) * ((i / 2) % 2 == 0 ? 2.8f : -2.8f);
            BuildSign(path[i] + side, dir, "STONE CIRCLE", Mathf.RoundToInt(total - walked + 11f), false);
        }
    }

    static void BuildSign(Vector3 at, Vector3 pointing, string label, int metres, bool big)
    {
        at = WorldGround.Snap(at);
        GameObject root = new GameObject("TrailSign");
        root.transform.position = at;
        // The board's +X points up the trail.
        root.transform.rotation = Quaternion.LookRotation(Vector3.Cross(pointing, Vector3.up), Vector3.up);
        Material wood = MeshForge.Lit("SignPost", new Color(0.36f, 0.26f, 0.16f), 0.15f);
        Material board = MeshForge.Lit("SignBoard", new Color(0.62f, 0.48f, 0.3f), 0.2f);
        float h = big ? 2.6f : 2.1f;
        float w = big ? 1.9f : 1.4f;

        Box(root.transform, wood, new Vector3(0f, h * 0.5f, 0f), new Vector3(0.13f, h, 0.13f), Quaternion.identity, true);
        // Arrow board: a plank with a pointed end.
        Box(root.transform, board, new Vector3(w * 0.38f, h - 0.4f, 0f), new Vector3(w, 0.36f, 0.06f), Quaternion.identity, false);
        Box(root.transform, board, new Vector3(w * 0.88f, h - 0.4f, 0f), new Vector3(0.26f, 0.26f, 0.059f), Quaternion.Euler(0f, 0f, 45f), false);
        if (big)
            Box(root.transform, board, new Vector3(0f, h - 0.95f, 0f), new Vector3(1.5f, 0.42f, 0.06f), Quaternion.identity, false);

        string text = label + "  >";
        Color ink = new Color(0.16f, 0.1f, 0.05f);
        Vector2 area = new Vector2(w * 0.9f, 0.3f);
        Vector3 c = new Vector3(w * 0.36f, h - 0.4f, 0f);
        SignText.Make(root.transform, text, c + new Vector3(0f, 0f, -0.035f), Quaternion.identity, area, ink);
        SignText.Make(root.transform, "<  " + label, c + new Vector3(0f, 0f, 0.035f), Quaternion.Euler(0f, 180f, 0f), area, ink);
        string dist = metres + " m";
        if (big)
        {
            SignText.Make(root.transform, "ANCIENT STONES  -  " + dist, new Vector3(0f, h - 0.95f, -0.035f), Quaternion.identity, new Vector2(1.4f, 0.32f), ink);
            SignText.Make(root.transform, "ANCIENT STONES  -  " + dist, new Vector3(0f, h - 0.95f, 0.035f), Quaternion.Euler(0f, 180f, 0f), new Vector2(1.4f, 0.32f), ink);
        }
        else
        {
            // Distance on a small plate under the arrow.
            Box(root.transform, board, new Vector3(0f, h - 0.8f, 0f), new Vector3(0.62f, 0.24f, 0.06f), Quaternion.identity, false);
            SignText.Make(root.transform, dist, new Vector3(0f, h - 0.8f, -0.035f), Quaternion.identity, new Vector2(0.55f, 0.2f), ink);
            SignText.Make(root.transform, dist, new Vector3(0f, h - 0.8f, 0.035f), Quaternion.Euler(0f, 180f, 0f), new Vector2(0.55f, 0.2f), ink);
        }
    }

    static void Box(Transform parent, Material mat, Vector3 pos, Vector3 scale, Quaternion rot, bool keepCollider)
    {
        GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        if (!keepCollider) Object.Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = rot;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
}
