using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The valley's legends.
///
/// THE STONE CIRCLE: an ancient ring of standing stones on the highest hill near camp. Its runes
/// glow faintly every night.
///
/// THE SPIRIT STAG: on some clear nights an aurora ripples across the sky and a glowing white
/// stag appears. It cannot be shot. It waits for you, then walks toward the stone circle,
/// leaving hoofprints of light. Follow it all the way and it dissolves into the stones: the
/// circle flares and you are blessed (XP and coins). At dawn it fades if you never reached it.
///
/// SHOOTING STARS: on clear nights meteors streak across the sky. Look at one while it falls
/// to make a wish (a little XP).
/// </summary>
public class WildLegends : MonoBehaviour
{
    public const bool Enabled = true;
    const float SpiritNightChance = 0.4f;

    public static float AuroraAmount { get; private set; }
    public static Vector3 CirclePosition { get; private set; }

    Vector3 camp;
    readonly List<Renderer> runes = new List<Renderer>();
    Material runeMat;
    Light circleLight;
    float flare;

    // spirit night
    bool wasNight;
    bool spiritNight;
    bool blessedTonight;
    GameObject stag;
    Animator stagAnim;
    ParticleSystem hoofprints;
    Vector3 lastPrint;
    float auroraTarget;

    // shooting stars
    float nextStar = 20f;
    Transform star;
    Vector3 starFrom, starTo;
    float starT = -1f;
    bool wished;

    static readonly int Vert = Animator.StringToHash("Vert");
    static readonly int StateHash = Animator.StringToHash("State");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        AuroraAmount = 0f;
        if (Enabled && Object.FindAnyObjectByType<WildLegends>() == null)
            new GameObject("_WildLegends").AddComponent<WildLegends>();
    }

    System.Collections.IEnumerator Start()
    {
        yield return new WaitForSeconds(1f); // terrain and water settled
        GameObject tent = GameObject.Find("FCP_Tent_Type1_Color1");
        // Measured from where the player actually spawns, so the stones are close by.
        Transform body = PlayerView.Body();
        camp = body != null ? body.position : (tent != null ? tent.transform.position : PlayerView.Position());
        Vector3 hill = FindHill();
        BuildCircle(hill);
        Debug.Log("[WildLegends] Stone circle built " + Mathf.RoundToInt(Vector3.Distance(Flat(hill), Flat(camp))) + " m from spawn at " + hill);
    }

    // ---------------------------------------------------------------- stone circle

    Vector3 FindHill()
    {
        Vector3 best = WorldGround.Snap(camp + Vector3.forward * 100f);
        float bestScore = float.MinValue;
        for (int a = 0; a < 24; a++)
        {
            for (float d = 70f; d <= 160f; d += 15f)
            {
                Vector3 p = camp + Quaternion.Euler(0f, a * 15f, 0f) * Vector3.forward * d;
                if (!WorldGround.TryGetGround(p, out Vector3 g, out Vector3 n))
                    continue;
                if (WaterBodies.InsideWater(g) || n.y < 0.85f)
                    continue; // needs a fairly level hilltop
                if (Physics.OverlapSphere(g + Vector3.up * 3f, 10f, ~0, QueryTriggerInteraction.Ignore).Length > 1)
                    continue; // something built there already
                float score = g.y * 0.5f - d * 0.08f; // a rise nearby beats a peak far away
                if (score > bestScore) { bestScore = score; best = g; }
            }
        }
        return best;
    }

    void BuildCircle(Vector3 centre)
    {
        CirclePosition = centre;
        GameObject root = new GameObject("StoneCircle");
        root.transform.position = centre;
        Material stone = MeshForge.Lit("CircleStone", new Color(0.46f, 0.47f, 0.45f), 0.15f);
        runeMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "CircleRunes" };
        runeMat.color = new Color(0.25f, 0.6f, 0.7f);
        runeMat.EnableKeyword("_EMISSION");

        const int count = 9;
        for (int i = 0; i < count; i++)
        {
            float a = i / (float)count * Mathf.PI * 2f;
            Vector3 p = centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 8f;
            p.y = WorldGround.Snap(p).y;
            float h = 2.6f + Mathf.PerlinNoise(i * 1.7f, 3f) * 1.6f;
            GameObject s = GameObject.CreatePrimitive(PrimitiveType.Cube);
            s.name = "StandingStone";
            s.transform.SetParent(root.transform, true);
            s.transform.position = p + Vector3.up * (h * 0.5f - 0.3f);
            s.transform.rotation = Quaternion.Euler(Random.Range(-4f, 4f), a * Mathf.Rad2Deg + 90f, Random.Range(-5f, 5f));
            s.transform.localScale = new Vector3(1.2f, h, 0.55f);
            s.GetComponent<Renderer>().sharedMaterial = stone;

            // A carved rune on the inner face that glows at night.
            GameObject rune = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(rune.GetComponent<Collider>());
            rune.transform.SetParent(s.transform, false);
            rune.transform.localPosition = new Vector3(0f, 0.12f, -0.51f);
            rune.transform.localScale = new Vector3(0.35f, 0.18f, 1f);
            rune.GetComponent<Renderer>().sharedMaterial = runeMat;
            runes.Add(rune.GetComponent<Renderer>());
        }

        // Lintel over two stones, and a flat altar stone in the middle.
        GameObject altar = GameObject.CreatePrimitive(PrimitiveType.Cube);
        altar.name = "AltarStone";
        altar.transform.SetParent(root.transform, true);
        altar.transform.position = WorldGround.Snap(centre) + Vector3.up * 0.35f;
        altar.transform.localScale = new Vector3(2.2f, 0.7f, 1.3f);
        altar.GetComponent<Renderer>().sharedMaterial = stone;

        GameObject lightGo = new GameObject("CircleGlow");
        lightGo.transform.SetParent(root.transform, false);
        lightGo.transform.position = centre + Vector3.up * 3f;
        circleLight = lightGo.AddComponent<Light>();
        circleLight.type = LightType.Point;
        circleLight.color = new Color(0.4f, 0.9f, 1f);
        circleLight.range = 22f;
        circleLight.intensity = 0f;
    }

    // ---------------------------------------------------------------- update

    void Update()
    {
        if (runeMat == null)
            return;
        DayNightCycle day = DayNightCycle.Instance;
        bool night = day != null && day.IsNight;
        bool clear = RenderSettings.fogDensity < 0.003f;

        // A new night: maybe a spirit night.
        if (night && !wasNight)
        {
            spiritNight = clear && Random.value < SpiritNightChance;
            blessedTonight = false;
            if (spiritNight)
                Notice("The sky is shimmering... something walks in the valley tonight.");
        }
        if (!night && wasNight)
        {
            spiritNight = false;
            if (stag != null) Vanish(false);
        }
        wasNight = night;

        auroraTarget = spiritNight ? 1f : 0f;
        AuroraAmount = Mathf.MoveTowards(AuroraAmount, auroraTarget, Time.deltaTime * 0.05f);

        // Runes breathe softly at night and flare when the stag arrives.
        flare = Mathf.MoveTowards(flare, 0f, Time.deltaTime * 0.25f);
        float glow = (night ? 0.6f + 0.4f * Mathf.Sin(Time.time * 0.8f) : 0f) + flare * 6f + AuroraAmount * 0.8f;
        runeMat.SetColor("_EmissionColor", new Color(0.3f, 0.85f, 1f) * glow * 2f);
        circleLight.intensity = glow * 1.5f;

        Vector3 player = PlayerView.Position();
        float toCircle = Vector3.Distance(player, CirclePosition);
        if (toCircle < 250f && GameHUD.Instance != null)
            GameHUD.Instance.ShowWorldTag(CirclePosition + Vector3.up * 5f, "THE STONE CIRCLE",
                spiritNight ? "Something waits here tonight" : Mathf.RoundToInt(toCircle) + " m");

        if (spiritNight && !blessedTonight && stag == null && AuroraAmount > 0.5f && !IntroCutscene.Playing)
            SpawnStag(player);
        if (stag != null)
            TickStag(player);

        TickStars(night && clear);
    }

    // ---------------------------------------------------------------- spirit stag

    void SpawnStag(Vector3 player)
    {
        Animal template = null;
        foreach (Animal a in Object.FindObjectsByType<Animal>(FindObjectsInactive.Exclude))
            if (a != null && a.kind == AnimalKind.Deer && a.transform.Find(AnimalVisuals.ModelChildName) != null) { template = a; break; }
        if (template == null)
            return;

        Transform model = template.transform.Find(AnimalVisuals.ModelChildName);
        stag = Instantiate(model.gameObject);
        stag.name = "SpiritStag";
        foreach (Collider c in stag.GetComponentsInChildren<Collider>(true)) Destroy(c);
        foreach (MonoBehaviour b in stag.GetComponentsInChildren<MonoBehaviour>(true)) Destroy(b);
        stag.transform.localScale = model.lossyScale * 1.25f;

        // Ghostly white, glowing.
        Material spirit = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "SpiritStag" };
        spirit.color = new Color(0.85f, 0.95f, 1f);
        spirit.EnableKeyword("_EMISSION");
        spirit.SetColor("_EmissionColor", new Color(0.55f, 0.85f, 1f) * 2.2f);
        foreach (Renderer r in stag.GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = spirit;
            r.sharedMaterials = mats;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        Light aura = new GameObject("StagAura").AddComponent<Light>();
        aura.transform.SetParent(stag.transform, false);
        aura.transform.localPosition = Vector3.up * 1.2f;
        aura.type = LightType.Point;
        aura.color = new Color(0.6f, 0.9f, 1f);
        aura.range = 12f;
        aura.intensity = 2.5f;

        stagAnim = stag.GetComponentInChildren<Animator>();

        // Appear ahead of the player, between them and the circle.
        Vector3 toward = (CirclePosition - player);
        toward.y = 0f;
        Vector3 spot = player + toward.normalized * Mathf.Min(55f, toward.magnitude * 0.5f);
        stag.transform.position = WorldGround.Snap(spot);
        stag.transform.rotation = Quaternion.LookRotation(-toward.normalized);
        lastPrint = stag.transform.position;
        BuildHoofprints();
        Notice("A glowing stag is watching you. Follow it.");
    }

    void TickStag(Vector3 player)
    {
        Vector3 pos = stag.transform.position;
        float toPlayer = Vector3.Distance(Flat(pos), Flat(player));
        float toGoal = Vector3.Distance(Flat(pos), Flat(CirclePosition));
        float speed = 0f;

        if (toGoal > 2f)
        {
            if (toPlayer < 22f) speed = 3.2f;       // keep ahead of you
            else if (toPlayer < 60f) speed = 1.6f;  // lead the way
            // further than that, it waits and looks back for you
        }

        Vector3 facing;
        if (speed > 0f)
        {
            facing = Flat(CirclePosition - pos).normalized;
            Vector3 next = pos + facing * speed * Time.deltaTime;
            next = WorldGround.Snap(next);
            stag.transform.position = next;
            if (Vector3.Distance(next, lastPrint) > 1.3f)
            {
                EmitPrint(next);
                lastPrint = next;
            }
        }
        else
            facing = toGoal <= 2f ? Flat(player - pos).normalized : Flat(player - pos).normalized;

        if (facing.sqrMagnitude > 0.01f)
            stag.transform.rotation = Quaternion.Slerp(stag.transform.rotation, Quaternion.LookRotation(facing), Time.deltaTime * 3f);
        if (stagAnim != null)
        {
            stagAnim.SetFloat(Vert, speed > 0f ? Mathf.Clamp01(speed / 3.2f) : 0f);
            stagAnim.SetFloat(StateHash, speed > 2.5f ? 1f : 0f);
        }

        if (GameHUD.Instance != null && toPlayer < 120f)
            GameHUD.Instance.ShowWorldTag(pos + Vector3.up * 2.6f, "SPIRIT STAG", toGoal <= 2f ? "Go to it" : "Follow it");

        // At the circle with the player beside it: the blessing.
        if (toGoal <= 2f && toPlayer < 9f)
            Vanish(true);
    }

    void Vanish(bool blessed)
    {
        if (stag != null)
        {
            Burst(stag.transform.position + Vector3.up, blessed ? 140 : 40);
            Destroy(stag);
        }
        stag = null;
        if (!blessed)
            return;

        blessedTonight = true;
        spiritNight = false;
        flare = 1f;
        HuntProgress.AddXp(250);
        if (Inventory.Instance != null)
            Inventory.Instance.AddCoins(60);
        Notice("The Spirit Stag melts into the stones. You are blessed: +250 XP, +60 coins.");
    }

    void BuildHoofprints()
    {
        if (hoofprints != null)
            return;
        GameObject go = new GameObject("SpiritHoofprints");
        hoofprints = go.AddComponent<ParticleSystem>();
        hoofprints.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = hoofprints.main;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = 70f;
        main.startSpeed = 0f;
        main.startSize = 0.35f;
        main.maxParticles = 600;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startColor = new Color(0.55f, 0.9f, 1f, 0.9f);
        var em = hoofprints.emission;
        em.enabled = false;
        var shape = hoofprints.shape;
        shape.enabled = false;
        var col = hoofprints.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
        r.sharedMaterial = GlowMaterial();
    }

    void EmitPrint(Vector3 at)
    {
        if (hoofprints == null) return;
        var p = new ParticleSystem.EmitParams { position = at + Vector3.up * 0.04f, applyShapeToPosition = false };
        hoofprints.Emit(p, 1);
    }

    void Burst(Vector3 at, int count)
    {
        GameObject go = new GameObject("SpiritBurst");
        go.transform.position = at;
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.3f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 3.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 3f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.2f);
        main.startColor = new Color(0.6f, 0.92f, 1f, 1f);
        main.gravityModifier = -0.15f;
        main.stopAction = ParticleSystemStopAction.Destroy;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 1f;
        go.GetComponent<ParticleSystemRenderer>().sharedMaterial = GlowMaterial();
        ps.Play();
    }

    static Material glow;

    internal static Material GlowMaterial()
    {
        if (glow != null) return glow;
        const int s = 32;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), Vector2.one * s * 0.5f) / (s * 0.5f);
                float a = Mathf.Pow(Mathf.Clamp01(1f - d), 1.8f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        tex.Apply();
        glow = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")) { name = "SpiritGlow" };
        glow.SetTexture("_BaseMap", tex);
        glow.SetFloat("_Surface", 1f);
        glow.SetFloat("_Blend", 2f);
        glow.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        glow.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        glow.SetFloat("_ZWrite", 0f);
        glow.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        glow.renderQueue = 3000;
        return glow;
    }

    // ---------------------------------------------------------------- shooting stars

    void TickStars(bool allowed)
    {
        Camera cam = PlayerView.GetCamera();
        if (cam == null)
            return;

        if (starT >= 0f)
        {
            starT += Time.deltaTime / 1.3f;
            star.position = Vector3.Lerp(starFrom, starTo, starT);
            // Looking at it while it falls: make a wish.
            if (!wished && Vector3.Angle(cam.transform.forward, star.position - cam.transform.position) < 14f)
            {
                wished = true;
                HuntProgress.AddXp(25);
                Notice("A shooting star! You made a wish. +25 XP");
            }
            if (starT >= 1f)
            {
                Destroy(star.gameObject, 1f);
                star = null;
                starT = -1f;
            }
            return;
        }

        if (!allowed || IntroCutscene.Playing)
            return;
        nextStar -= Time.deltaTime;
        if (nextStar > 0f)
            return;
        nextStar = Random.Range(25f, 70f) * (spiritNight ? 0.5f : 1f);

        // A streak high in the sky, roughly in front of the player so it can be seen.
        Vector3 fwd = cam.transform.forward;
        fwd.y = 0f;
        fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
        Vector3 across = Vector3.Cross(Vector3.up, fwd) * (Random.value < 0.5f ? 1f : -1f);
        Vector3 c = cam.transform.position + Quaternion.Euler(0f, Random.Range(-50f, 50f), 0f) * fwd * 600f + Vector3.up * Random.Range(260f, 380f);
        starFrom = c - across * 180f + Vector3.up * 40f;
        starTo = c + across * 180f - Vector3.up * 60f;

        GameObject go = new GameObject("ShootingStar");
        go.transform.position = starFrom;
        TrailRenderer trail = go.AddComponent<TrailRenderer>();
        trail.time = 0.6f;
        trail.widthMultiplier = 2.2f;
        trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
        trail.material = GlowMaterial();
        trail.colorGradient = new Gradient
        {
            colorKeys = new[] { new GradientColorKey(new Color(0.9f, 0.95f, 1f), 0f), new GradientColorKey(new Color(0.6f, 0.8f, 1f), 1f) },
            alphaKeys = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) }
        };
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        star = go.transform;
        starT = 0f;
        wished = false;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    static void Notice(string text)
    {
        if (Inventory.Instance != null)
            Inventory.Instance.ShowNotice(text);
    }
}
