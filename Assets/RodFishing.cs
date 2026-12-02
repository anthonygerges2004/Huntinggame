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
[DefaultExecutionOrder(2100)] // Place the grip and line after the visible humanoid and camera settle.
/// <summary>
/// Fishing with a rod: casting at open water, the float drifting, fish nibbling and biting, striking,
/// fighting the fish with line tension, and landing it. Also animates the rod in both views and exposes the
/// pose values that drive the angler's body.
/// </summary>
public class RodFishing : MonoBehaviour
{
    enum State { Idle, Windup, Casting, Waiting, Nibble, Bite, Fight }

    struct Species
    {
        public string name;
        public float minKg, maxKg, fight;
        /// <summary>A kind of fish: name, weight range in kg, and how hard it fights.</summary>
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
    const float SpoolLength = 32f;
    // Overhead cast: lift the rod back over the shoulder, let the line load for a beat,
    // then drive forward; the line is released as the rod passes about 45 degrees.
    const float BackCastTime = 0.42f;
    const float LoadPause = 0.1f;
    const float ForwardCastTime = 0.2f;
    const float WindupTime = BackCastTime + LoadPause + ForwardCastTime;
    const float FollowThrough = 0.3f;
    const float SettleTime = 0.8f;
    const float StrikeRise = 0.12f;
    const float StrikeHold = 0.35f;

    /// <summary>Extra tip-up angle of the rod above its carry angle, in degrees.</summary>
    public static float RodLift { get; private set; }
    /// <summary>Turn of the rod toward the float, in degrees from the hunter's facing.</summary>
    public static float RodYaw { get; private set; }
    /// <summary>Body pose weights (0–1) for the back cast, forward cast and follow-through.</summary>
    public static float CastBack { get; private set; }
    /// <summary>Weight of the forward-stroke pose, 0–1.</summary>
    public static float CastDrive { get; private set; }
    /// <summary>Weight of the follow-through pose, 0–1.</summary>
    public static float CastFollow { get; private set; }
    /// <summary>0–1 weight of the fish-fighting stance, line tension, and the strike.</summary>
    public static float FightPose { get; private set; }
    /// <summary>Line tension during the fight, 0–1. The line snaps at 1.</summary>
    public static float Tension01 { get; private set; }
    /// <summary>Weight of the strike (setting the hook), 0–1.</summary>
    public static float StrikeKick { get; private set; }
    /// <summary>True while the player is reeling in during a fight.</summary>
    public static bool Reeling { get; private set; }
    /// <summary>True while a line is out (from the cast until it is reeled in).</summary>
    public static bool LineOut { get; private set; }

    float castClock = -1f;
    float strikeClock = -1f;

    State state;
    float timer;
    Vector3 castFrom, castTo;
    float flightTime, flightDuration;
    LakeWater lake;
    LakeFish interestedFish;
    Vector3 current;
    Species hooked;
    float hookedKg;
    float lineOut;      // paid-out line, including slack
    float tension;      // 0..1, snaps at 1
    float surge;        // the fish's current pull
    float nextSurge;

    GameObject rodView, rodHand;
    Transform tipView, tipHand;
    Transform crankView, crankHand, viewGrip;
    FirstPersonGunHands viewHands;
    SurvivalistBody visibleBody;
    Transform hand, index, middle, little;
    GameObject bobber;
    LineRenderer line;
    Texture2D dot;
    float bobPhase;
    float reelAngle;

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
    static GameObject BuildRod(out Transform tip, out Transform crank)
    {
        GameObject root = new GameObject("FishingRod");
        Material carbon = Mat("RodCarbon", new Color(0.12f, 0.12f, 0.13f), 0.7f);
        Material cork = Mat("RodCork", new Color(0.72f, 0.55f, 0.35f), 0.2f);
        Material metal = Mat("RodReel", new Color(0.7f, 0.72f, 0.75f), 0.8f);
        Material wrap = Mat("RodWrap", new Color(0.55f, 0.12f, 0.1f), 0.5f);

        Part(root.transform, PrimitiveType.Cylinder, cork, new Vector3(0f, 0f, -0.05f), new Vector3(0.032f, 0.14f, 0.032f));
        Part(root.transform, PrimitiveType.Cylinder, carbon, new Vector3(0f, 0f, 0.55f), new Vector3(0.016f, 0.5f, 0.016f));
        Transform upper = new GameObject("Flexible tip section").transform;
        upper.SetParent(root.transform, false);
        upper.localPosition = Vector3.forward * 1.03f;
        Part(upper, PrimitiveType.Cylinder, carbon, Vector3.forward * 0.42f, new Vector3(0.009f, 0.42f, 0.009f));
        Part(root.transform, PrimitiveType.Cylinder, wrap, new Vector3(0f, 0f, 0.12f), new Vector3(0.022f, 0.02f, 0.022f));
        GameObject reel = Part(root.transform, PrimitiveType.Cylinder, metal, new Vector3(0f, -0.06f, 0.02f), new Vector3(0.07f, 0.02f, 0.07f));
        reel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        Part(root.transform, PrimitiveType.Cube, metal, new Vector3(0f, -0.03f, 0.02f), new Vector3(0.012f, 0.05f, 0.02f));
        crank = new GameObject("Reel crank").transform;
        crank.SetParent(root.transform, false);
        crank.localPosition = new Vector3(-0.033f, -0.06f, 0.02f);
        Part(crank, PrimitiveType.Cube, metal, new Vector3(0f, -0.022f, 0f), new Vector3(0.012f, 0.052f, 0.012f));
        Part(crank, PrimitiveType.Sphere, cork, new Vector3(-0.022f, -0.044f, 0f), new Vector3(0.052f, 0.021f, 0.021f));
        for (int i = 0; i < 4; i++)
        {
            float z = 0.4f + i * 0.4f;
            Transform section = i < 2 ? root.transform : upper;
            Part(section, PrimitiveType.Sphere, metal, new Vector3(0f, -0.02f, i < 2 ? z : z - 1.03f), Vector3.one * 0.012f);
        }

        tip = new GameObject("Tip").transform;
        tip.SetParent(upper, false);
        tip.localPosition = Vector3.forward * 0.84f;
        return root;
    }

    static GameObject Part(Transform parent, PrimitiveType type, Material mat, Vector3 pos, Vector3 scale)
    {
        GameObject g = GameObject.CreatePrimitive(type);
        Collider collider = g.GetComponent<Collider>();
        collider.enabled = false;
        Object.Destroy(collider);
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
            rodView = BuildRod(out tipView, out crankView);
            rodView.transform.SetParent(cam.transform, false);
            viewGrip = new GameObject("Cork grip").transform;
            viewGrip.SetParent(rodView.transform, false);
            viewGrip.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
        }
        Transform player = PlayerView.Body();
        if (player != null && (hand == null || rodHand == null))
        {
            visibleBody = player.GetComponent<SurvivalistBody>();
            Animator rig = visibleBody != null ? visibleBody.VisibleAnimator : player.GetComponentInChildren<Animator>();
            if (rig != null && rig.isHuman)
            {
                hand = rig.GetBoneTransform(HumanBodyBones.RightHand);
                index = rig.GetBoneTransform(HumanBodyBones.RightIndexProximal);
                middle = rig.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                little = rig.GetBoneTransform(HumanBodyBones.RightLittleProximal);
            }
            if (hand != null && rodHand == null)
            {
                rodHand = BuildRod(out tipHand, out crankHand);
                rodHand.transform.SetParent(hand, false);
                WeaponHold.SetWorldScale(rodHand.transform, 1f);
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

    // ---------------------------------------------------------------- update

    void LateUpdate()
    {
        bool holding = Inventory.RodInHand && !Inventory.IsOpen && !IntroCutscene.Playing && !RideableHorse.IsRiding
            && (PlayerHealth.Instance == null || !PlayerHealth.Instance.isDead);
        if (holding)
            EnsureModels();
        bool firstPerson = PlayerView.IsFirstPerson();
        if (rodView != null) rodView.SetActive(holding && firstPerson);
        if (rodHand != null) rodHand.SetActive(holding && !firstPerson);
        if (holding && firstPerson && rodView != null && viewHands == null)
            viewHands = FirstPersonGunHands.Create(rodView.transform.parent, 1f);
        if (viewHands != null) viewHands.gameObject.SetActive(holding && firstPerson);

        if (!holding)
        {
            if (state != State.Idle) ResetFishing(null);
            return;
        }

        PoseRods();

        Mouse mouse = Mouse.current;
        bool click = mouse != null && mouse.leftButton.wasPressedThisFrame;
        bool hold = mouse != null && mouse.leftButton.isPressed;
        if (mouse != null && mouse.rightButton.wasPressedThisFrame && state != State.Idle)
        {
            ResetFishing(state == State.Fight ? "You let the fish go and reel in." : null);
            return;
        }

        float dt = Time.deltaTime;
        if (state != State.Idle && state != State.Windup && state != State.Casting &&
            Vector3.Distance(LineAnchor(), castTo) > SpoolLength)
        {
            ResetFishing("You ran out of line.");
            return;
        }
        switch (state)
        {
            case State.Idle:
                if (click) TryCast();
                break;

            case State.Windup:
                timer -= dt;
                if (timer <= 0f) Launch();
                break;

            case State.Casting:
                Fly(dt);
                break;

            case State.Waiting:
                Float(0.012f);
                timer -= dt;
                if (timer <= 0f && FishAtFloat()) { state = State.Nibble; timer = Random.Range(0.8f, 1.8f); }
                break;

            case State.Nibble:
                Float(0.03f + Mathf.Abs(Mathf.Sin(Time.time * 18f)) * 0.04f);
                timer -= dt;
                if (click) { ResetFishing("Too early. The fish spooked."); break; }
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
                else if (timer <= 0f)
                {
                    if (interestedFish != null) interestedFish.Release();
                    interestedFish = null;
                    state = State.Waiting;
                    timer = Random.Range(3f, 7f);
                    Notice("Missed it. Keep still, it may come back.");
                }
                break;

            case State.Fight:
                Fight(hold, dt);
                break;
        }

        DrawLine();
    }

    void PoseRods()
    {
        var animation = PlayerBodyAnimation.Instance;
        float gait = animation != null ? animation.GroundGait : 0f;
        float stride = animation != null ? animation.StridePhase : 0f;
        float sway = Mathf.Sin(stride) * gait;
        float step = Mathf.Cos(2f * stride) * gait;
        float dt = Time.deltaTime;
        UpdateCastPose(dt, out float castLift);

        // Hold angle: low while walking with the rod, about 35° up once a line is out.
        float targetLift = LineOut ? 11f + 1f * Mathf.Sin(Time.time * 1.3f) : 0f;
        // A nibble twitches the tip; a bite tugs it down.
        if (state == State.Nibble) targetLift += 1.5f * Mathf.Sin(Time.time * 18f);
        if (state == State.Bite) targetLift -= 4f + 2f * Mathf.Sin(Time.time * 30f);
        // Playing a fish: pump the rod up to gain line, lower it while reeling in.
        Reeling = state == State.Fight && Mouse.current != null && Mouse.current.leftButton.isPressed;
        float fightLift = Reeling ? 26f + 8f * tension : 42f + 18f * tension;
        FightPose = Mathf.MoveTowards(FightPose, state == State.Fight ? 1f : 0f, dt * 3f);
        Tension01 = state == State.Fight ? tension : Mathf.MoveTowards(Tension01, 0f, dt * 2f);
        targetLift = Mathf.Lerp(targetLift, fightLift, FightPose);
        if (castClock >= 0f) targetLift = castLift;
        targetLift += 35f * StrikeKick;
        // The cast is a fast, deliberate stroke: follow it tightly; everything else eases.
        float follow = castClock >= 0f || StrikeKick > 0f ? 40f : 9f;
        RodLift = Mathf.Lerp(RodLift, targetLift, 1f - Mathf.Exp(-follow * dt));

        // Point the rod at the float (or at the cast target during the cast).
        float yaw = 0f;
        Transform body = PlayerView.Body();
        if (state != State.Idle && body != null)
        {
            Vector3 toFloat = Vector3.ProjectOnPlane(castTo - body.position, Vector3.up);
            if (toFloat.sqrMagnitude > 0.25f)
                yaw = Mathf.Clamp(Vector3.SignedAngle(Vector3.ProjectOnPlane(body.forward, Vector3.up), toFloat, Vector3.up), -35f, 35f);
        }
        RodYaw = Mathf.Lerp(RodYaw, yaw, 1f - Mathf.Exp(-6f * dt));

        if (rodView != null)
        {
            // In first person keep the back cast in view instead of swinging the rod behind the camera.
            float viewLift = Mathf.Min(RodLift, 70f);
            rodView.transform.localPosition = new Vector3(0.24f + 0.012f * sway, -0.32f + 0.009f * step + 0.0015f * viewLift, 0.45f);
            rodView.transform.localRotation = Quaternion.Euler(-22f - viewLift + step, -8f + sway + RodYaw * 0.5f, -sway);
        }
        if (rodHand != null && rodHand.activeSelf && body != null)
        {
            Quaternion carry = body.rotation * Quaternion.Euler(-24f - RodLift + step, 8f + sway + RodYaw, 0f);
            PlaceGrip(rodHand.transform, carry, hand, index, middle, little);
        }
        bool firstPerson = PlayerView.IsFirstPerson();
        Transform tip = firstPerson ? tipView : tipHand;
        if (tip != null)
        {
            Transform section = tip.parent;
            Vector3 pull = section.parent.InverseTransformDirection(castTo - section.position);
            // Fight: the tip bows toward the fish. Cast: the tip lags behind the forward stroke
            // (the rod loads), then springs past straight after the line is released.
            Quaternion flex = state == State.Fight && pull.sqrMagnitude > 0.001f
                ? Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(Vector3.forward, pull), 24f * tension)
                : Quaternion.Euler(-14f * CastDrive + 24f * CastFollow * (1f - CastFollow), 0f, 0f);
            float bendRate = castClock >= 0f ? 30f : 14f;
            section.localRotation = Quaternion.Slerp(section.localRotation, flex, 1f - Mathf.Exp(-bendRate * Time.deltaTime));
        }
        Transform crank = firstPerson ? crankView : crankHand;
        if (crank != null)
        {
            if (state == State.Fight && Mouse.current != null && Mouse.current.leftButton.isPressed)
                reelAngle = Mathf.Repeat(reelAngle + 360f * Time.deltaTime, 360f);
            crank.localRotation = Quaternion.Euler(reelAngle, 0f, 0f);
            Vector3 knob = crank.TransformPoint(new Vector3(-0.022f, -0.044f, 0f));
            Quaternion wrist = Quaternion.LookRotation(crank.parent.right, crank.parent.forward);
            if (firstPerson && viewHands != null)
                viewHands.Pose(viewGrip, Vector3.zero, knob, wrist, 0f);
            else if (!firstPerson && state != State.Idle && visibleBody != null)
                visibleBody.PlaceReelHand(knob, wrist);
        }
    }

    static float Ease(float t) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));

    /// <summary>
    /// Runs the cast timeline: back cast (rod from carry to ~15° past vertical), a short pause
    /// while the line loads, an accelerating forward stroke to ~45° where the line is released,
    /// a follow-through to just below level, then a settle to the 35° fishing angle.
    /// Also runs the strike, a quick upward sweep when you set the hook.
    /// </summary>
    void UpdateCastPose(float dt, out float lift)
    {
        lift = 0f;
        float back = 0f, drive = 0f, follow = 0f;
        if (castClock >= 0f)
        {
            castClock += dt;
            float c = castClock;
            float driveStart = BackCastTime + LoadPause;
            if (c < BackCastTime)
            {
                back = Ease(c / BackCastTime);
                lift = 81f * back;
            }
            else if (c < driveStart)
            {
                back = 1f;
                lift = 81f + 3f * (c - BackCastTime) / LoadPause; // the line drags the tip back
            }
            else if (c < WindupTime)
            {
                // The stroke accelerates; the rod is fastest as the line leaves.
                float d = Mathf.Pow(Mathf.Clamp01((c - driveStart) / ForwardCastTime), 1.7f);
                back = 1f - d;
                drive = d;
                lift = Mathf.Lerp(84f, 21f, d);
            }
            else if (c < WindupTime + FollowThrough)
            {
                float f = Ease((c - WindupTime) / FollowThrough);
                drive = 1f - f;
                follow = f;
                lift = Mathf.Lerp(21f, -14f, f);
            }
            else if (c < WindupTime + FollowThrough + SettleTime)
            {
                float s = Ease((c - WindupTime - FollowThrough) / SettleTime);
                follow = 1f - s;
                lift = Mathf.Lerp(-14f, 11f, s);
            }
            else
            {
                castClock = -1f;
            }
        }
        CastBack = back;
        CastDrive = drive;
        CastFollow = follow;

        float kick = 0f;
        if (strikeClock >= 0f)
        {
            strikeClock += dt;
            kick = strikeClock < StrikeRise
                ? Ease(strikeClock / StrikeRise)
                : 1f - Ease((strikeClock - StrikeRise) / StrikeHold);
            if (strikeClock >= StrikeRise + StrikeHold)
                strikeClock = -1f;
        }
        StrikeKick = kick;
    }

    /// <summary>Puts the rod in the hand's palm, pointing along the given carry rotation.</summary>
    public static void PlaceGrip(Transform rod, Quaternion carry, Transform hand, Transform index,
        Transform middle, Transform little)
    {
        Vector3 grip = hand.position;
        if (HandAxeGrip.TryPalmFrame(hand, index, middle, little, out Vector3 center, out Quaternion palm))
        {
            Quaternion align = Quaternion.FromToRotation(palm * Vector3.up, carry * Vector3.forward);
            hand.rotation = align * hand.rotation;
            grip += align * (center - hand.position);
        }
        rod.SetPositionAndRotation(grip, carry);
    }

    Transform Tip()
    {
        bool fp = PlayerView.IsFirstPerson();
        Transform t = fp ? tipView : tipHand;
        return t != null ? t : tipView;
    }

    void TryCast()
    {
        Camera camera = PlayerView.GetCamera();
        if (camera == null || Tip() == null)
            return;
        Ray sight = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        if (!TryCastTarget(sight, LineAnchor(), out Vector3 hit))
        {
            Notice("Aim the crosshair at open water between 3.5 and 24 m away.");
            return;
        }
        castTo = hit;
        timer = WindupTime;
        castClock = 0f;
        LineOut = true;
        state = State.Windup;
    }

    static Vector3 LineAnchor() => PlayerView.Position() + Vector3.up * 1.2f;

    /// <summary>
    /// Finds where a cast aimed along the crosshair would land on open water. Fails if the spot is too
    /// near, too far, too shallow or blocked.
    /// </summary>
    public static bool TryCastTarget(Ray sight, Vector3 anchor, out Vector3 hit)
    {
        hit = default;
        float reach = MaxCast + Vector3.Distance(anchor, sight.origin);
        if (sight.direction.y >= 0f ||
            !WaterBodies.SegmentSurface(sight.origin, sight.GetPoint(reach), out hit, out _))
            return false;
        float distance = Vector3.Distance(anchor, hit);
        return distance >= MinCast && distance <= MaxCast &&
            WaterBodies.GroundY(hit) <= hit.y - 0.3f && !Blocked(sight.origin, hit);
    }

    static bool Blocked(Vector3 from, Vector3 to)
    {
        Vector3 delta = to - from;
        Transform player = PlayerView.Body();
        foreach (RaycastHit hit in Physics.RaycastAll(from, delta.normalized, delta.magnitude,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (player != null && hit.transform.IsChildOf(player)) continue;
            if (hit.collider.GetComponentInParent<LakeWater>() != null ||
                hit.collider.GetComponentInParent<RiverWater>() != null) continue;
            return true;
        }
        return false;
    }

    void Launch()
    {
        Transform tip = Tip();
        if (tip == null) { ResetFishing(null); return; }
        castFrom = tip.position;
        flightTime = 0f;
        flightDuration = Mathf.Clamp(Vector3.Distance(castFrom, castTo) / 12f, 0.45f, 2f);
        bobber.transform.position = castFrom;
        bobber.SetActive(true);
        state = State.Casting;
    }

    void Fly(float dt)
    {
        flightTime = Mathf.Min(flightTime + dt, flightDuration);
        float t = flightTime / flightDuration;
        Vector3 next = Vector3.Lerp(castFrom, castTo, t)
            + Vector3.up * (0.5f * Mathf.Abs(Physics.gravity.y) * flightTime * (flightDuration - flightTime));
        Vector3 previous = bobber.transform.position;
        if (Blocked(previous, next))
        {
            ResetFishing("The float hit an obstacle. Find a clear cast.");
            return;
        }
        bobber.transform.position = next;
        if (flightTime < flightDuration) return;
        lake = null;
        foreach (var water in WaterBodies.Lakes)
            if (water != null && water.Inside(castTo, 0f)) { lake = water; break; }
        WaterBodies.SurfaceAt(castTo, 0f, out _, out current);
        lineOut = Mathf.Min(SpoolLength, Vector3.Distance(LineAnchor(), castTo) + 2f);
        Splash(castTo, 8);
        state = State.Waiting;
        timer = lake == null ? Random.Range(3f, 9f) : Random.Range(4f, 12f);
        AttractFish();
    }

    void AttractFish()
    {
        if (lake == null) return;
        interestedFish = lake.ClosestFreeFish(castTo);
        if (interestedFish != null) interestedFish.GoTo(castTo - Vector3.up * 0.25f);
    }

    bool FishAtFloat()
    {
        if (lake == null) return true;
        if (interestedFish == null)
        {
            AttractFish();
            timer = 1f;
        }
        return interestedFish != null && interestedFish.AtLure;
    }

    bool MoveFloat(Vector3 destination)
    {
        if (!WaterBodies.SurfaceAt(destination, 0f, out float surface, out Vector3 flow) ||
            WaterBodies.GroundY(destination) > surface - 0.12f)
            return false;
        castTo = new Vector3(destination.x, surface, destination.z);
        current = flow;
        return true;
    }

    void Float(float dip)
    {
        Vector3 anchor = LineAnchor();
        Vector3 next = castTo + current * Time.deltaTime;
        Vector3 offset = next - anchor;
        if (offset.magnitude > lineOut)
        {
            // A tethered float can still drift sideways in the current.
            Vector3 horizontal = Vector3.ProjectOnPlane(offset, Vector3.up);
            float radius = Mathf.Sqrt(Mathf.Max(0f, lineOut * lineOut - offset.y * offset.y));
            next = anchor + horizontal.normalized * radius;
        }
        if ((next.x != castTo.x || next.z != castTo.z) && MoveFloat(next) && interestedFish != null)
            interestedFish.GoTo(castTo - Vector3.up * 0.25f);
        bobPhase += Time.deltaTime * 2.2f;
        bobber.transform.position = castTo + Vector3.up * (Mathf.Sin(bobPhase) * 0.012f - dip);
    }

    void Hook()
    {
        Species[] pool = lake == null ? RiverFish : LakeFish;
        // Big fish are rarer.
        hooked = pool[Random.Range(0, pool.Length)];
        float r = Random.value;
        hookedKg = Mathf.Lerp(hooked.minKg, hooked.maxKg, r * r);
        lineOut = Vector3.Distance(LineAnchor(), castTo);
        tension = 0.25f;
        surge = 0f;
        nextSurge = Time.time + Random.Range(0.6f, 1.6f);
        timer = 0f;
        strikeClock = 0f;
        state = State.Fight;
        Notice("Fish on! Hold the mouse to reel. Ease off when the line goes red.");
    }

    void Fight(bool reeling, float dt)
    {
        float strength = hooked.fight * (0.6f + hookedKg / 4f);
        timer += dt;
        strength *= Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(timer / 32f));
        if (Time.time >= nextSurge)
        {
            surge = Random.Range(0.6f, 1.2f) * strength;
            nextSurge = Time.time + Random.Range(1.2f, 3f);
        }
        surge = Mathf.MoveTowards(surge, 0.2f * strength, dt * 0.6f);

        Vector3 anchor = LineAnchor();
        Vector3 outward = Vector3.ProjectOnPlane(castTo - anchor, Vector3.up).normalized;
        Vector3 lateral = Vector3.Cross(Vector3.up, outward) * Mathf.Sin(timer * 1.7f);
        float distance = Vector3.Distance(anchor, castTo);
        if (reeling)
            lineOut = Mathf.Max(0.7f, lineOut - dt * 2.6f);
        else if (distance > lineOut - 0.1f)
            lineOut = Mathf.Min(SpoolLength, lineOut + dt * (1f + surge * 1.5f));

        // Slack lets the fish run. A tight line pulls it toward the angler, including
        // when the angler backs up. Fish position always stays in world space.
        Vector3 drift = current * 0.45f + (outward + lateral * 0.8f) * surge;
        float stretch = Mathf.Max(0f, distance - lineOut);
        float pull = Mathf.Min(stretch * 7f, 4.8f);
        if (!MoveFloat(castTo + (drift - outward * pull) * dt))
            MoveFloat(castTo - outward * (pull * dt));

        float load = stretch * 0.8f + Mathf.Min(stretch * 4f, 1f) * surge * 0.32f;
        tension = Mathf.MoveTowards(tension, load, dt * (load > tension ? 0.7f : 1.2f));

        if (tension >= 1f)
        {
            ResetFishing("The line snapped! The " + hooked.name + " got away.");
            return;
        }
        bobber.transform.position = castTo - Vector3.up * 0.05f;
        if (interestedFish != null) interestedFish.FollowHook(castTo - Vector3.up * 0.12f);
        if (Random.value < dt * 2f * surge)
            Splash(bobber.transform.position, 3);

        if (reeling && lineOut <= 3f && Vector3.Distance(anchor, castTo) <= 3f)
            Land();
    }

    void Land()
    {
        // Sometimes the line brings up a bottle with a treasure map instead.
        if (Random.value < TreasureHunt.BottleChance && TreasureHunt.Begin(PlayerView.Position()))
        {
            Splash(bobber.transform.position, 10);
            ResetFishing(null);
            return;
        }

        int count = hookedKg >= 3f ? 2 : 1;
        bool stored = Inventory.Instance != null && Inventory.Instance.AddFish(count);
        if (stored && lake != null && interestedFish != null)
        {
            lake.Catch(interestedFish);
            interestedFish = null;
        }
        Splash(bobber.transform.position, 12);
        string kg = hookedKg.ToString("0.0") + " kg " + hooked.name;
        ResetFishing(stored
            ? "Landed a " + kg + "! +" + count + " raw fish. Cook it on a fire (C)."
            : "Landed a " + kg + ", but your bag is full. You let it go.");
    }

    void ResetFishing(string message)
    {
        state = State.Idle;
        if (interestedFish != null) interestedFish.Release();
        interestedFish = null;
        lake = null;
        // The rod eases back down to the carry angle instead of jumping.
        tension = 0f;
        castClock = -1f;
        strikeClock = -1f;
        LineOut = false;
        Reeling = false;
        CastBack = CastDrive = CastFollow = StrikeKick = 0f;
        if (bobber != null) bobber.SetActive(false);
        if (line != null) line.enabled = false;
        if (message != null) Notice(message);
    }

    void OnDisable()
    {
        ResetFishing(null);
        if (rodView != null) rodView.SetActive(false);
        if (rodHand != null) rodHand.SetActive(false);
        if (viewHands != null) viewHands.gameObject.SetActive(false);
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
        float slack = Mathf.Max(0f, lineOut - Vector3.Distance(LineAnchor(), castTo));
        float sag = state == State.Casting ? 0.22f : Mathf.Min(0.65f, slack * 0.3f);
        for (int i = 0; i < line.positionCount; i++)
        {
            float t = i / (float)(line.positionCount - 1);
            Vector3 p = Vector3.Lerp(a, b, t) - Vector3.up * Mathf.Sin(t * Mathf.PI) * sag;
            if (state != State.Casting) p.y = Mathf.Max(p.y, Mathf.Min(a.y, b.y));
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
            : state == State.Casting || state == State.Windup ? "Casting"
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
