using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Will-o'-the-wisps. At night, away from camp, a cold blue light sometimes drifts between the
/// trees. Get close and it slips away, always a little ahead, always in the same direction.
/// Keep after it and it finally sinks into the earth, and something glints there: a small cache
/// (press E). Lose it, and it fades into the dark.
/// </summary>
public class WillOWisps : MonoBehaviour
{
    public const bool Enabled = true;

    GameObject wisp;
    Light glow;
    Vector3 goal;
    Vector3 heading;
    float life;
    float nextTry = 60f;
    GameObject cache;
    Vector3 cacheSpot;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (Enabled && Object.FindAnyObjectByType<WillOWisps>() == null)
            new GameObject("_WillOWisps").AddComponent<WillOWisps>();
    }

    void Update()
    {
        bool night = DayNightCycle.Instance != null && DayNightCycle.Instance.IsNight;
        Vector3 me = PlayerView.Position();

        if (cache != null)
            TickCache(me);

        if (wisp == null)
        {
            if (!night || cache != null || IntroCutscene.Playing || Campfire.PlayerIsSafe())
                return;
            nextTry -= Time.deltaTime;
            if (nextTry > 0f)
                return;
            nextTry = Random.Range(70f, 160f);
            if (Random.value < 0.5f)
                Spawn(me);
            return;
        }

        life += Time.deltaTime;
        Vector3 at = wisp.transform.position;
        float dist = Vector3.Distance(Flat(me), Flat(at));
        float toGoal = Vector3.Distance(Flat(at), Flat(goal));

        // Flee ahead when you close in, drift lazily otherwise; bob and flicker.
        float speed = dist < 14f ? 6.5f : dist < 30f ? 1.5f : 0.4f;
        Vector3 dir = Flat(goal - at).normalized;
        Vector3 next = at + dir * speed * Time.deltaTime;
        float ground = WorldGround.Snap(next).y;
        next.y = Mathf.Lerp(at.y, ground + 1.3f + Mathf.Sin(Time.time * 1.7f) * 0.35f, Time.deltaTime * 3f);
        next += new Vector3(Mathf.PerlinNoise(Time.time * 0.7f, 1f) - 0.5f, 0f, Mathf.PerlinNoise(2f, Time.time * 0.7f) - 0.5f) * Time.deltaTime * 2f;
        wisp.transform.position = next;
        glow.intensity = 2.2f + Mathf.PerlinNoise(Time.time * 6f, 0f) * 1.4f;

        if (toGoal < 1.5f && dist < 25f)
        {
            Settle();
            return;
        }
        if (dist > 75f || life > 240f || !night)
        {
            Notice("The light fades into the dark.");
            Destroy(wisp);
            wisp = null;
        }
    }

    void Spawn(Vector3 me)
    {
        Camera cam = PlayerView.GetCamera();
        Vector3 fwd = cam != null ? Flat(cam.transform.forward).normalized : Vector3.forward;
        Vector3 start = me + Quaternion.Euler(0f, Random.Range(-40f, 40f), 0f) * fwd * Random.Range(25f, 40f);
        Vector3 dir = Quaternion.Euler(0f, Random.Range(-60f, 60f), 0f) * fwd;
        goal = Vector3.zero;
        for (int tries = 0; tries < 20; tries++)
        {
            Vector3 g = start + dir * Random.Range(110f, 220f);
            if (!WorldGround.TryGetGround(g, out Vector3 gp, out _) || WaterBodies.InsideWater(gp))
            {
                dir = Quaternion.Euler(0f, 25f, 0f) * dir;
                continue;
            }
            goal = gp;
            break;
        }
        if (goal == Vector3.zero)
            return;

        wisp = new GameObject("WillOWisp");
        wisp.transform.position = WorldGround.Snap(start) + Vector3.up * 1.3f;
        glow = wisp.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.color = new Color(0.45f, 0.75f, 1f);
        glow.range = 9f;

        ParticleSystem ps = wisp.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
        main.startSpeed = 0.15f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.15f, 0.45f);
        main.startColor = new Color(0.55f, 0.85f, 1f, 0.8f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 80;
        var em = ps.emission;
        em.rateOverTime = 40f;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.12f;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g2 = new Gradient();
        g2.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.4f, 0.6f, 1f), 1f) },
                   new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = g2;
        wisp.GetComponent<ParticleSystemRenderer>().sharedMaterial = WildLegends.GlowMaterial();
        ps.Play();
        life = 0f;
        Notice("A pale blue light drifts between the trees...");
    }

    void Settle()
    {
        cacheSpot = WorldGround.Snap(wisp.transform.position);
        Destroy(wisp);
        wisp = null;
        cache = new GameObject("WispCache");
        cache.transform.position = cacheSpot;
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(box.GetComponent<Collider>());
        box.transform.SetParent(cache.transform, false);
        box.transform.localPosition = Vector3.up * 0.12f;
        box.transform.localScale = new Vector3(0.45f, 0.25f, 0.32f);
        box.transform.localRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 8f);
        box.GetComponent<Renderer>().sharedMaterial = MeshForge.Lit("WispCacheWood", new Color(0.3f, 0.24f, 0.18f), 0.2f);
        Light l = new GameObject("Glint").AddComponent<Light>();
        l.transform.SetParent(cache.transform, false);
        l.transform.localPosition = Vector3.up * 0.6f;
        l.color = new Color(0.5f, 0.8f, 1f);
        l.range = 3f;
        l.intensity = 1.5f;
        Notice("The light sank into the ground. Something glints there.");
    }

    void TickCache(Vector3 me)
    {
        float d = Vector3.Distance(Flat(me), Flat(cacheSpot));
        if (GameHUD.Instance != null && d < 40f)
            GameHUD.Instance.ShowWorldTag(cacheSpot + Vector3.up * 1.2f, "WISP CACHE", d < 2.5f ? "Press E to open" : Mathf.RoundToInt(d) + " m");
        if (d < 2.5f && Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame && !Inventory.IsOpen)
        {
            int coins = Random.Range(15, 45);
            if (Inventory.Instance != null) Inventory.Instance.AddCoins(coins);
            HuntProgress.AddXp(40);
            Notice("The wisp's cache: " + coins + " coins and an odd blue pebble. +40 XP");
            Destroy(cache);
            cache = null;
        }
        else if (d > 300f)
        {
            Destroy(cache);
            cache = null;
        }
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    static void Notice(string text)
    {
        if (Inventory.Instance != null)
            Inventory.Instance.ShowNotice(text);
    }
}
