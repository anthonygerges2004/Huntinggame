using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Rod fishing on the river and the lake. Select the rod in the hotbar, face the water and click:
/// the float flies out on an arc and settles. Wait for a bite (nibbles, then the float plunges),
/// click to strike, then fight the fish: hold the mouse to reel, ease off when the line tension
/// runs red or it snaps. River fish (trout, grayling, salmon) and lake fish (perch, carp, pike)
/// have their own weights and fight. A landed fish goes in the bag as raw fish to cook on a fire.
/// Right-click reels in.
/// </summary>
public class RodFishing : MonoBehaviour
{
    enum State { Idle, Casting, Waiting, Nibble, Bite, Fight }

    struct Species
    {
        public string name;
        public float minKg, maxKg, fight;
        public Species(string n, float a, float b, float f) { name = n; minKg = a; maxKg = b; fight = f; }
    }

    static readonly Species[] RiverFish =
    {
        new Species("brown trout", 0.4f, 2.4f, 1.0f),
        new Species("grayling", 0.3f, 1.3f, 0.8f),
        new Species("rainbow trout", 0.5f, 3f, 1.15f),
        new Species("salmon", 2.5f, 7f, 1.5f),
    };

    static readonly Species[] LakeFish =
    {
        new Species("perch", 0.2f, 1.1f, 0.7f),
        new Species("carp", 1.2f, 5.5f, 1.2f),
        new Species("pike", 1.5f, 7.5f, 1.6f),
    };

    const float MaxCast = 24f;
    const float MinCast = 3.5f;

    State state;
    float timer;
    Vector3 castFrom, castTo;
    float castT;
    bool river;
    Species hooked;
    float hookedKg;
    float lineOut;      // metres of line between rod tip and fish
    float tension;      // 0..1, snaps at 1
    float surge;        // the fish's current pull
    float nextSurge;

    GameObject rodView, rodHand;
    Transform tipView, tipHand;
    GameObject bobber;
    LineRenderer line;
    Texture2D dot;
    float bobPhase;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (Object.FindAnyObjectByType<RodFishing>() == null)
            new GameObject("_RodFishing").AddComponent<RodFishing>();
    }

    void Awake()
    {
        dot = new Texture2D(1, 1);
        dot.SetPixel(0, 0, Color.white);
        dot.Apply();
    }

    // ---------------------------------------------------------------- models

    static Material Mat(string key, Color c, float smooth) => MeshForge.Lit(key, c, smooth);

    // A carbon rod with cork handle, reel and guides, along +Z from the grip.
    static GameObject BuildRod(out Transform tip)
    {
        GameObject root = new GameObject("FishingRod");
        Material carbon = Mat("RodCarbon", new Color(0.12f, 0.12f, 0.13f), 0.7f);
        Material cork = Mat("RodCork", new Color(0.72f, 0.55f, 0.35f), 0.2f);
        Material metal = Mat("RodReel", new Color(0.7f, 0.72f, 0.75f), 0.8f);
        Material wrap = Mat("RodWrap", new Color(0.55f, 0.12f, 0.1f), 0.5f);

        Part(root.transform, PrimitiveType.Cylinder, cork, new Vector3(0f, 0f, -0.05f), new Vector3(0.032f, 0.14f, 0.032f));
        Part(root.transform, PrimitiveType.Cylinder, carbon, new Vector3(0f, 0f, 0.55f), new Vector3(0.016f, 0.5f, 0.016f));
        Part(root.transform, PrimitiveType.Cylinder, carbon, new Vector3(0f, 0f, 1.45f), new Vector3(0.009f, 0.42f, 0.009f));
        Part(root.transform, PrimitiveType.Cylinder, wrap, new Vector3(0f, 0f, 0.12f), new Vector3(0.022f, 0.02f, 0.022f));
        GameObject reel = Part(root.transform, PrimitiveType.Cylinder, metal, new Vector3(0f, -0.06f, 0.02f), new Vector3(0.07f, 0.02f, 0.07f));
        reel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        Part(root.transform, PrimitiveType.Cube, metal, new Vector3(0f, -0.03f, 0.02f), new Vector3(0.012f, 0.05f, 0.02f));
        for (int i = 0; i < 4; i++)
            Part(root.transform, PrimitiveType.Sphere, metal, new Vector3(0f, -0.02f, 0.4f + i * 0.4f), Vector3.one * 0.012f);

        tip = new GameObject("Tip").transform;
        tip.SetParent(root.transform, false);
        tip.localPosition = new Vector3(0f, 0f, 1.87f);
        return root;
    }

    static GameObject Part(Transform parent, PrimitiveType type, Material mat, Vector3 pos, Vector3 scale)
    {
        GameObject g = GameObject.CreatePrimitive(type);
        Object.Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        if (type == PrimitiveType.Cylinder)
            g.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
        g.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return g;
    }

    void EnsureModels()
    {
        Camera cam = PlayerView.GetCamera();
        if (rodView == null && cam != null)
        {
            rodView = BuildRod(out tipView);
            rodView.transform.SetParent(cam.transform, false);
        }
        if (rodHand == null)
        {
            Transform hand = HandBone();
            if (hand != null)
            {
                rodHand = BuildRod(out tipHand);
                rodHand.transform.SetParent(hand, false);
                rodHand.transform.localPosition = Vector3.zero;
            }
        }
        if (bobber == null)
        {
            bobber = new GameObject("Float");
            Part(bobber.transform, PrimitiveType.Sphere, Mat("FloatRed", new Color(0.9f, 0.12f, 0.08f), 0.6f), new Vector3(0f, 0.03f, 0f), Vector3.one * 0.07f);
            Part(bobber.transform, PrimitiveType.Sphere, Mat("FloatWhite", new Color(0.95f, 0.95f, 0.92f), 0.6f), new Vector3(0f, -0.02f, 0f), Vector3.one * 0.065f);
            bobber.SetActive(false);

            line = new GameObject("FishingLine").AddComponent<LineRenderer>();
            line.positionCount = 14;
            line.widthMultiplier = 0.004f;
            line.numCapVertices = 0;
            line.material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            line.material.color = new Color(0.92f, 0.92f, 0.86f, 1f);
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.enabled = false;
        }
    }

    // The visible character's right hand.
    static Transform HandBone()
    {
        Transform body = PlayerView.Body();
        if (body == null)
            return null;
        Animator best = null;
        foreach (Animator a in body.GetComponentsInChildren<Animator>(true))
        {
            if (!a.isHuman) continue;
            if (best == null || a.name.Contains("Survivalist")) best = a;
        }
        return best != null ? best.GetBoneTransform(HumanBodyBones.RightHand) : null;
    }

    // ---------------------------------------------------------------- update

    void Update()
    {
        bool holding = Inventory.RodInHand && !Inventory.IsOpen && !IntroCutscene.Playing
            && (PlayerHealth.Instance == null || !PlayerHealth.Instance.isDead);
        if (holding)
            EnsureModels();
        bool firstPerson = PlayerView.IsFirstPerson();
        if (rodView != null) rodView.SetActive(holding && firstPerson);
        if (rodHand != null) rodHand.SetActive(holding && !firstPerson);

        if (!holding)
        {
            if (state != State.Idle) Reset(null);
            return;
        }

        PoseRods();

        Mouse mouse = Mouse.current;
        bool click = mouse != null && mouse.leftButton.wasPressedThisFrame;
        bool hold = mouse != null && mouse.leftButton.isPressed;
        if (mouse != null && mouse.rightButton.wasPressedThisFrame && state != State.Idle)
        {
            Reset(state == State.Fight ? "You let the fish go and reel in." : null);
            return;
        }

        float dt = Time.deltaTime;
        switch (state)
        {
            case State.Idle:
                if (click) TryCast();
                break;

            case State.Casting:
                castT += dt / 0.7f;
                float t = Mathf.Clamp01(castT);
                Vector3 p = Vector3.Lerp(castFrom, castTo, t) + Vector3.up * Mathf.Sin(t * Mathf.PI) * 3.5f;
                bobber.transform.position = p;
                if (t >= 1f)
                {
                    Splash(castTo, 8);
                    state = State.Waiting;
                    timer = Random.Range(river ? 3f : 4f, river ? 9f : 12f);
                }
                break;

            case State.Waiting:
                Float(0.012f);
                timer -= dt;
                if (timer <= 0f) { state = State.Nibble; timer = Random.Range(0.8f, 1.8f); }
                break;

            case State.Nibble:
                Float(0.03f + Mathf.Abs(Mathf.Sin(Time.time * 18f)) * 0.04f);
                timer -= dt;
                if (click) { Reset("Too early. The fish spooked."); break; }
                if (timer <= 0f)
                {
                    state = State.Bite;
                    timer = 1.1f;
                    Splash(castTo, 5);
                    Notice("Bite! Click to strike!");
                }
                break;

            case State.Bite:
                bobber.transform.position = castTo - Vector3.up * 0.12f;
                timer -= dt;
                if (click) Hook();
                else if (timer <= 0f) { state = State.Waiting; timer = Random.Range(3f, 7f); Notice("Missed it. Keep still, it may come back."); }
                break;

            case State.Fight:
                Fight(hold, dt);
                break;
        }

        DrawLine();
    }

    void PoseRods()
    {
        if (rodView != null)
        {
            float lift = state == State.Fight ? 0.15f + tension * 0.1f : 0f;
            float shake = state == State.Fight ? (Mathf.PerlinNoise(Time.time * 14f, 0f) - 0.5f) * tension * 0.04f : 0f;
            rodView.transform.localPosition = new Vector3(0.24f + shake, -0.32f + lift * 0.2f, 0.45f);
            rodView.transform.localRotation = Quaternion.Euler(-28f - lift * 40f, -8f, 0f);
        }
        if (rodHand != null)
            rodHand.transform.localRotation = Quaternion.Euler(-70f, 0f, 0f);
    }

    Transform Tip()
    {
        bool fp = PlayerView.IsFirstPerson();
        Transform t = fp ? tipView : tipHand;
        return t != null ? t : tipView;
    }

    void TryCast()
    {
        Vector3 origin = PlayerView.Position() + Vector3.up * 1.5f;
        Vector3 aim = PlayerView.AimDirection();
        Vector3 flat = new Vector3(aim.x, 0f, aim.z);
        if (flat.sqrMagnitude < 0.01f)
            return;
        flat.Normalize();

        // Aim higher to cast further.
        float pitch = Mathf.Clamp01((aim.y + 0.5f) / 0.7f);
        float want = Mathf.Lerp(MinCast + 2f, MaxCast, pitch);

        Vector3 hit = Vector3.zero;
        float best = float.MaxValue;
        bool found = false;
        for (float d = MinCast; d <= MaxCast + 4f; d += 0.5f)
        {
            Vector3 q = PlayerView.Position() + flat * d;
            if (!WaterBodies.SurfaceAt(q, 0.6f, out float surface, out _))
                continue;
            float score = Mathf.Abs(d - want);
            if (score < best)
            {
                best = score;
                hit = new Vector3(q.x, surface + 0.02f, q.z);
                found = true;
                river = !InLake(q);
            }
        }

        if (!found)
        {
            Notice("No water in reach. Walk to the river or the lake bank and face the water.");
            return;
        }

        Transform tip = Tip();
        castFrom = tip != null ? tip.position : origin;
        castTo = hit;
        castT = 0f;
        bobber.SetActive(true);
        state = State.Casting;
    }

    static bool InLake(Vector3 p)
    {
        foreach (LakeWater lake in WaterBodies.Lakes)
            if (lake != null && lake.Inside(p, 0f))
                return true;
        return false;
    }

    void Float(float dip)
    {
        bobPhase += Time.deltaTime * 2.2f;
        bobber.transform.position = castTo + Vector3.up * (Mathf.Sin(bobPhase) * 0.012f - dip);
    }

    void Hook()
    {
        Species[] pool = river ? RiverFish : LakeFish;
        // Big fish are rarer.
        hooked = pool[Random.Range(0, pool.Length)];
        float r = Random.value;
        hookedKg = Mathf.Lerp(hooked.minKg, hooked.maxKg, r * r);
        lineOut = Vector3.Distance(Tip() != null ? Tip().position : PlayerView.Position(), castTo);
        tension = 0.25f;
        surge = 0f;
        nextSurge = Time.time + Random.Range(0.6f, 1.6f);
        state = State.Fight;
        Notice("Fish on! Hold the mouse to reel. Ease off when the line goes red.");
    }

    void Fight(bool reeling, float dt)
    {
        float strength = hooked.fight * (0.6f + hookedKg / 4f);

        // The fish surges in bursts, then tires a little.
        if (Time.time >= nextSurge)
        {
            surge = Random.Range(0.6f, 1.2f) * strength;
            nextSurge = Time.time + Random.Range(1.2f, 3f);
        }
        surge = Mathf.MoveTowards(surge, 0.2f * strength, dt * 0.6f);

        if (reeling)
        {
            lineOut -= dt * Mathf.Lerp(3.2f, 1.2f, Mathf.Clamp01(hookedKg / 7f)) * (1f - surge * 0.4f);
            tension += dt * (0.18f + surge * 0.55f);
        }
        else
        {
            lineOut += dt * surge * 1.6f;
            tension -= dt * 0.45f;
        }
        tension = Mathf.Clamp(tension, 0f, 1.05f);

        if (tension >= 1f)
        {
            Reset("The line snapped! The " + hooked.name + " got away.");
            return;
        }
        if (lineOut > MaxCast + 8f)
        {
            Reset("It ran out all your line and threw the hook.");
            return;
        }

        // The float follows the fish toward the bank, zig-zagging.
        Vector3 player = PlayerView.Position();
        Vector3 toFish = castTo - player;
        toFish.y = 0f;
        Vector3 dir = toFish.sqrMagnitude > 0.01f ? toFish.normalized : Vector3.forward;
        Vector3 side = Vector3.Cross(Vector3.up, dir) * Mathf.Sin(Time.time * 1.7f) * Mathf.Min(3f, lineOut * 0.25f);
        Vector3 at = player + dir * Mathf.Max(1.2f, lineOut) + side;
        if (WaterBodies.SurfaceAt(at, 0f, out float surface, out _))
            at.y = surface - 0.05f;
        else
            at.y = castTo.y;
        bobber.transform.position = Vector3.Lerp(bobber.transform.position, at, dt * 4f);
        if (Random.value < dt * 2f * surge)
            Splash(bobber.transform.position, 3);

        if (lineOut <= 1.5f)
            Land();
    }

    void Land()
    {
        // Sometimes the line brings up a bottle with a treasure map instead.
        if (Random.value < TreasureHunt.BottleChance && TreasureHunt.Begin(PlayerView.Position()))
        {
            Splash(bobber.transform.position, 10);
            Reset(null);
            return;
        }

        int count = hookedKg >= 3f ? 2 : 1;
        bool stored = Inventory.Instance != null && Inventory.Instance.AddFish(count);
        Splash(bobber.transform.position, 12);
        string kg = hookedKg.ToString("0.0") + " kg " + hooked.name;
        Reset(stored
            ? "Landed a " + kg + "! +" + count + " raw fish. Cook it on a fire (C)."
            : "Landed a " + kg + ", but your bag is full. You let it go.");
    }

    void Reset(string message)
    {
        state = State.Idle;
        tension = 0f;
        if (bobber != null) bobber.SetActive(false);
        if (line != null) line.enabled = false;
        if (message != null) Notice(message);
    }

    void DrawLine()
    {
        if (line == null || bobber == null)
            return;
        Transform tip = Tip();
        bool show = state != State.Idle && tip != null && bobber.activeSelf;
        line.enabled = show;
        if (!show)
            return;
        Vector3 a = tip.position, b = bobber.transform.position;
        float sag = state == State.Fight ? Mathf.Lerp(0.6f, 0.02f, tension) : 0.8f;
        for (int i = 0; i < line.positionCount; i++)
        {
            float t = i / (float)(line.positionCount - 1);
            Vector3 p = Vector3.Lerp(a, b, t) - Vector3.up * Mathf.Sin(t * Mathf.PI) * sag;
            line.SetPosition(i, p);
        }
        line.material.color = state == State.Fight && tension > 0.8f
            ? Color.Lerp(new Color(0.92f, 0.92f, 0.86f), new Color(1f, 0.3f, 0.25f), (tension - 0.8f) / 0.2f)
            : new Color(0.92f, 0.92f, 0.86f);
    }

    void Splash(Vector3 at, int count)
    {
        GameObject go = new GameObject("Splash");
        go.transform.position = at;
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.2f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 0.8f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1f, 2.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.1f);
        main.startColor = new Color(0.85f, 0.92f, 0.95f, 0.8f);
        main.gravityModifier = 1f;
        main.stopAction = ParticleSystemStopAction.Destroy;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 30f;
        shape.radius = 0.05f;
        shape.rotation = new Vector3(-90f, 0f, 0f);
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = MountainHermit.SmokeMaterial();
        ps.Play();
    }

    static void Notice(string text)
    {
        if (Inventory.Instance != null)
            Inventory.Instance.ShowNotice(text);
    }

    // ---------------------------------------------------------------- HUD

    void OnGUI()
    {
        if (state == State.Idle || !Inventory.RodInHand || Inventory.IsOpen)
            return;

        float w = 320f, x = (Screen.width - w) * 0.5f, y = Screen.height - 190f;
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(new Rect(x - 12f, y - 30f, w + 24f, state == State.Fight ? 66f : 40f), dot);
        GUI.color = Color.white;

        string title = state == State.Fight ? "FISH ON  ·  " + Mathf.Max(0f, lineOut).ToString("0") + " m out"
            : state == State.Bite ? "BITE!  CLICK TO STRIKE"
            : state == State.Nibble ? "Something is nibbling…"
            : "Waiting for a bite   ·   right-click to reel in";
        GUIStyle style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, fontSize = 14 };
        style.normal.textColor = state == State.Bite ? new Color(1f, 0.82f, 0.35f) : Color.white;
        GUI.Label(new Rect(x, y - 26f, w, 22f), title, style);

        if (state != State.Fight)
            return;
        GUI.color = new Color(1f, 1f, 1f, 0.15f);
        GUI.DrawTexture(new Rect(x, y + 4f, w, 10f), dot);
        GUI.color = Color.Lerp(new Color(0.45f, 0.85f, 0.45f), new Color(1f, 0.3f, 0.25f), Mathf.InverseLerp(0.5f, 1f, tension));
        GUI.DrawTexture(new Rect(x, y + 4f, w * Mathf.Clamp01(tension), 10f), dot);
        GUI.color = Color.white;
        GUIStyle small = new GUIStyle(style) { fontSize = 11, fontStyle = FontStyle.Normal };
        small.normal.textColor = new Color(1f, 1f, 1f, 0.75f);
        GUI.Label(new Rect(x, y + 16f, w, 18f), "LINE TENSION   ·   hold to reel, release to ease off", small);
    }
}
