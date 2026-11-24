using UnityEngine;

/// <summary>
/// The Watcher. Some nights, far from the fire, a tall thin figure with branching antlers and two
/// faint eyes stands at the edge of the trees, 60-95 m away, just watching. A low drone hangs in
/// the air while it is there. Stare at it too long or walk toward it and it is simply gone,
/// leaving a crude totem of crossed sticks where it stood. It never attacks. Nobody knows what
/// it is; the Lost Hunter's journal has a guess.
/// </summary>
public class TheWatcher : MonoBehaviour
{
    public const bool Enabled = true;

    float nextTry = 120f;
    GameObject figure;
    Light eyeLight;
    float seenFor;
    float life;
    AudioSource drone;
    int sightings;

    public static int Sightings { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        Sightings = 0;
        if (Enabled && Object.FindAnyObjectByType<TheWatcher>() == null)
            new GameObject("_TheWatcher").AddComponent<TheWatcher>();
    }

    void Start()
    {
        drone = gameObject.AddComponent<AudioSource>();
        drone.clip = MakeDrone();
        drone.loop = true;
        drone.volume = 0f;
        drone.spatialBlend = 0f;
        drone.Play();
    }

    void Update()
    {
        bool night = DayNightCycle.Instance != null && DayNightCycle.Instance.IsNight;
        drone.volume = Mathf.MoveTowards(drone.volume, figure != null ? 0.22f : 0f, Time.deltaTime * 0.15f);

        if (figure == null)
        {
            if (!night || IntroCutscene.Playing || Campfire.PlayerIsSafe())
                return;
            nextTry -= Time.deltaTime;
            if (nextTry > 0f)
                return;
            nextTry = Random.Range(180f, 420f);
            if (Random.value < 0.45f)
                Appear();
            return;
        }

        life += Time.deltaTime;
        Camera cam = PlayerView.GetCamera();
        Vector3 me = PlayerView.Position();
        Vector3 at = figure.transform.position;
        figure.transform.rotation = Quaternion.LookRotation(Flat(me - at).normalized);
        eyeLight.intensity = 0.25f + (NightVision.On ? 1.2f : 0f) + Mathf.PerlinNoise(Time.time * 3f, 0f) * 0.2f;

        bool looking = cam != null && Vector3.Angle(cam.transform.forward, at + Vector3.up * 2.5f - cam.transform.position) < 9f;
        seenFor = looking ? seenFor + Time.deltaTime : Mathf.Max(0f, seenFor - Time.deltaTime * 0.5f);
        float dist = Vector3.Distance(Flat(me), Flat(at));

        if (seenFor > 2.2f || dist < 38f || life > 90f || !night)
            Vanish(dist < 38f || seenFor > 2.2f);
    }

    void Appear()
    {
        Camera cam = PlayerView.GetCamera();
        Vector3 me = PlayerView.Position();
        Vector3 fwd = cam != null ? Flat(cam.transform.forward).normalized : Vector3.forward;
        // Off to the side or behind, so it is found, not shown.
        for (int tries = 0; tries < 20; tries++)
        {
            Vector3 dir = Quaternion.Euler(0f, Random.Range(70f, 290f), 0f) * fwd;
            Vector3 p = me + dir * Random.Range(60f, 95f);
            if (!WorldGround.TryGetGround(p, out Vector3 g, out _) || WaterBodies.InsideWater(g))
                continue;
            figure = Build(g);
            life = 0f;
            seenFor = 0f;
            sightings++;
            Sightings = sightings;
            Notice(sightings == 1 ? "The night goes quiet. You feel watched." : "You feel watched again.");
            return;
        }
    }

    void Vanish(bool seen)
    {
        Vector3 at = figure.transform.position;
        Destroy(figure);
        figure = null;
        Totem(at);
        if (seen)
            Notice(sightings == 1 ? "...it's gone. Something was standing there." : "Gone again. It left another totem.");
    }

    // ---------------------------------------------------------------- models

    static GameObject Build(Vector3 ground)
    {
        GameObject root = new GameObject("TheWatcher");
        root.transform.position = ground;
        Material dark = MeshForge.Lit("WatcherSkin", new Color(0.03f, 0.03f, 0.035f), 0.05f);
        Material bone = MeshForge.Lit("WatcherAntler", new Color(0.55f, 0.52f, 0.46f), 0.1f);

        Limb(root.transform, dark, new Vector3(0f, 2.3f, 0f), new Vector3(0.38f, 1.0f, 0.26f), Vector3.zero);     // torso
        Limb(root.transform, dark, new Vector3(-0.12f, 0.75f, 0f), new Vector3(0.1f, 0.8f, 0.1f), new Vector3(0f, 0f, 3f));
        Limb(root.transform, dark, new Vector3(0.12f, 0.75f, 0f), new Vector3(0.1f, 0.8f, 0.1f), new Vector3(0f, 0f, -3f));
        Limb(root.transform, dark, new Vector3(-0.3f, 1.9f, 0f), new Vector3(0.07f, 1.05f, 0.07f), new Vector3(0f, 0f, 6f)); // long arms
        Limb(root.transform, dark, new Vector3(0.3f, 1.9f, 0f), new Vector3(0.07f, 1.05f, 0.07f), new Vector3(0f, 0f, -6f));
        GameObject head = Limb(root.transform, dark, new Vector3(0f, 3.5f, 0.02f), new Vector3(0.22f, 0.3f, 0.26f), Vector3.zero);
        head.GetComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");

        // Antlers: branching tines.
        for (int s = -1; s <= 1; s += 2)
        {
            Limb(root.transform, bone, new Vector3(0.1f * s, 3.85f, 0f), new Vector3(0.03f, 0.35f, 0.03f), new Vector3(0f, 0f, -25f * s));
            Limb(root.transform, bone, new Vector3(0.28f * s, 4.15f, 0f), new Vector3(0.025f, 0.28f, 0.025f), new Vector3(0f, 0f, -55f * s));
            Limb(root.transform, bone, new Vector3(0.2f * s, 4.25f, 0f), new Vector3(0.025f, 0.22f, 0.025f), new Vector3(0f, 0f, -10f * s));
        }

        // Two dim eyes.
        Material eyeMat = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "WatcherEyes" };
        eyeMat.color = new Color(0.85f, 0.95f, 0.75f);
        for (int s = -1; s <= 1; s += 2)
        {
            GameObject eye = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(eye.GetComponent<Collider>());
            eye.transform.SetParent(root.transform, false);
            eye.transform.localPosition = new Vector3(0.06f * s, 3.55f, 0.13f);
            eye.transform.localScale = Vector3.one * 0.035f;
            eye.GetComponent<Renderer>().sharedMaterial = eyeMat;
        }
        Light l = new GameObject("Eyes").AddComponent<Light>();
        l.transform.SetParent(root.transform, false);
        l.transform.localPosition = new Vector3(0f, 3.55f, 0.3f);
        l.type = LightType.Point;
        l.range = 3f;
        l.color = new Color(0.8f, 1f, 0.7f);
        TheWatcher self = Object.FindAnyObjectByType<TheWatcher>();
        if (self != null) self.eyeLight = l;
        return root;
    }

    static GameObject Limb(Transform parent, Material mat, Vector3 pos, Vector3 scale, Vector3 euler)
    {
        GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = Quaternion.Euler(euler);
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
        g.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return g;
    }

    // A crude totem of lashed sticks left where it stood.
    static void Totem(Vector3 at)
    {
        GameObject root = new GameObject("WatcherTotem");
        root.transform.position = WorldGround.Snap(at);
        Material wood = MeshForge.Lit("TotemSticks", new Color(0.28f, 0.2f, 0.13f), 0.1f);
        Limb(root.transform, wood, new Vector3(0f, 0.75f, 0f), new Vector3(0.06f, 1.5f, 0.06f), Vector3.zero);
        Limb(root.transform, wood, new Vector3(0f, 1.15f, 0f), new Vector3(0.9f, 0.05f, 0.05f), new Vector3(0f, 0f, 20f));
        Limb(root.transform, wood, new Vector3(0f, 1.15f, 0f), new Vector3(0.9f, 0.05f, 0.05f), new Vector3(0f, 0f, -20f));
        Limb(root.transform, wood, new Vector3(0f, 1.45f, 0f), new Vector3(0.05f, 0.05f, 0.5f), new Vector3(30f, 45f, 0f));
    }

    // A low, uneasy drone: two detuned tones and a slow breath of noise.
    static AudioClip MakeDrone()
    {
        const int rate = 44100;
        const float seconds = 6f;
        int n = (int)(rate * seconds);
        float[] d = new float[n];
        System.Random r = new System.Random(13);
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            lp += 0.01f * ((float)(r.NextDouble() * 2.0 - 1.0) - lp);
            float swell = 0.6f + 0.4f * Mathf.Sin(t / seconds * Mathf.PI * 2f);
            d[i] = (Mathf.Sin(2f * Mathf.PI * 55f * t) * 0.35f + Mathf.Sin(2f * Mathf.PI * 58.3f * t) * 0.3f
                    + Mathf.Sin(2f * Mathf.PI * 110.5f * t) * 0.08f + lp * 2.5f) * swell * 0.6f;
        }
        AudioClip clip = AudioClip.Create("WatcherDrone", n, 1, rate, false);
        clip.SetData(d, 0);
        return clip;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    static void Notice(string text)
    {
        if (Inventory.Instance != null)
            Inventory.Instance.ShowNotice(text);
    }
}
