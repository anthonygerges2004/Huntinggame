using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Village horse the player can mount. Matches its stride to movement while ridden or wandering.
/// </summary>
[DisallowMultipleComponent]
public class RideableHorse : MonoBehaviour
{
    public static RideableHorse Mounted { get; private set; }

    public float mountRange = 3.6f;
    public float walkSpeed = 3.2f;
    public float runSpeed = 7.5f;
    public float turnSpeed = 120f;
    public float gallopAnimSpeed = 1f;
    [Min(1f)] public float gallopDurationSeconds = 180f;
    [Min(1f)] public float staminaRecoverySeconds = 60f;

    public float Stamina01 { get; private set; } = 1f;
    bool winded;
    float travelSpeed;

    const string HorsePrefabPath = "Assets/ithappy/Animals_FREE/Prefabs/Horse_001.prefab";

    static readonly int Vert = Animator.StringToHash("Vert");
    static readonly int State = Animator.StringToHash("State");
    static readonly int PlaybackDirection = Animator.StringToHash("PlaybackDirection");

    AmbientCreature ambient;
    Animator animator;
    CharacterController controller;
    Transform saddle;
    readonly HashSet<HorseTackShop.Gear> tack = new HashSet<HorseTackShop.Gear>();
    static readonly string[] WrapBones = { "front_foot.L", "front_foot.R", "foot.L", "foot.R" };
    PlayerMove rider;
    CharacterController riderController;
    float animVert;
    float animState;
    int lastDriveFrame = -1;
    const float ClimbDuration = 1.45f;
    Vector3 mountStart, mountFlank, approachCorner;
    Quaternion mountStartRotation;
    float approachDuration, mountElapsed, previousHeading;
    public float MountSide { get; private set; }
    public float MountProgress => Mathf.Clamp01((mountElapsed - approachDuration) / ClimbDuration);
    public bool IsMounting => rider != null && MountProgress < 1f;
    public float ApproachSpeed { get; private set; }
    public float TurnLean { get; private set; }
    static float nextLivestockScan;

    public static bool IsRiding => Mounted != null;

    public static bool IsHorse(GameObject go)
    {
        if (go == null)
            return false;
        string n = go.name;
        if (n.IndexOf("horse", System.StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        Animator anim = go.GetComponentInChildren<Animator>();
        return anim != null && anim.runtimeAnimatorController != null &&
               anim.runtimeAnimatorController.name.IndexOf("Horse", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static void TagHorseIfNeeded(GameObject go)
    {
        if (go == null || !IsHorse(go))
            return;
        if (go.GetComponent<RideableHorse>() != null)
            return;
        AmbientCreature creature = go.GetComponent<AmbientCreature>();
        if (creature == null)
        {
            AmbientCreature.DisableImportedControls(go);
            creature = go.AddComponent<AmbientCreature>();
            creature.home = go.transform.position;
            creature.radius = 4f;
            creature.speed = 0.55f;
            creature.restChance = 0.65f;
        }

        go.AddComponent<RideableHorse>();
    }

    public Vector3 SeatPosition => saddle.position + transform.up * (SeatPadding * transform.lossyScale.y);
    float SeatPadding => (Wears(HorseTackShop.Gear.Saddle) ? 0.045f : 0f) + (Wears(HorseTackShop.Gear.Pad) ? 0.012f : 0f);

    public bool Wears(HorseTackShop.Gear gear) => tack.Contains(gear);

    internal string FitTack(HorseTackShop.Offer offer, Inventory inventory)
    {
        if (Wears(offer.gear)) return offer.label + " is already fitted to this horse.";
        if (offer.model == null || offer.multiplier <= 1f || offer.coins <= 0 || saddle == null ||
            (uint)offer.gear > (uint)HorseTackShop.Gear.Pad)
            return "This item is unavailable.";

        Transform[] anchors = { saddle };
        if (offer.gear == HorseTackShop.Gear.Wraps)
        {
            Transform[] bones = GetComponentsInChildren<Transform>();
            anchors = new Transform[WrapBones.Length];
            for (int i = 0; i < anchors.Length; i++)
            {
                string name = WrapBones[i];
                anchors[i] = System.Array.Find(bones, bone => bone.name == name);
                if (anchors[i] == null) return "These wraps do not fit this horse.";
            }
        }
        if (inventory == null || !inventory.SpendCoins(offer.coins))
            return "You need " + offer.coins + " coins for " + offer.label.ToLowerInvariant() + ".";

        foreach (Transform anchor in anchors)
        {
            Transform model = Instantiate(offer.model, anchor, false).transform;
            model.name = offer.label;
            if (offer.gear == HorseTackShop.Gear.Wraps) model.localPosition = Vector3.up * 0.17f;
        }
        tack.Add(offer.gear);
        if (ambient != null) ambient.RefreshRenderers();
        switch (offer.gear)
        {
            case HorseTackShop.Gear.Saddle: gallopDurationSeconds *= offer.multiplier; break;
            case HorseTackShop.Gear.Wraps: runSpeed *= offer.multiplier; break;
            case HorseTackShop.Gear.Pad: staminaRecoverySeconds /= offer.multiplier; break;
        }
        return offer.label + " fitted. " + offer.Benefit + " for this horse.";
    }
    public float GallopBlend => animState;
    public float WalkBlend => animVert * (1f - animState);
    public float StrideAngle { get; private set; }
    // The gallop has one suspension phase per stride, just as the leading foreleg leaves the ground.
    public float RiderLift => animState * (0.055f + 0.045f * Mathf.Cos(StrideAngle));

    public static bool BlocksAxeSwing()
    {
        if (Mounted != null)
            return true;

        PlayerMove move = Object.FindAnyObjectByType<PlayerMove>();
        if (move == null)
            return false;

        RideableHorse near = Nearest(move.transform.position, mountOnly: true);
        return near != null;
    }

    public static void TryHandleMountKey(PlayerMove player)
    {
        if (player == null || Keyboard.current == null || !Keyboard.current.eKey.wasPressedThisFrame)
            return;

        if (Inventory.IsOpen || BirdChallenge.Active)
            return;

        if (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead)
            return;

        if (Mounted != null)
        {
            if (Mounted.rider == player && !Mounted.IsMounting)
                Mounted.Dismount();
            return;
        }

        EnsureOnLivestock();

        RideableHorse horse = Nearest(player.transform.position, mountOnly: true);
        if (horse == null)
            return;

        horse.Mount(player);
    }

    static RideableHorse Nearest(Vector3 position, bool mountOnly)
    {
        RideableHorse best = null;
        float bestDist = float.MaxValue;
        RideableHorse[] horses = Object.FindObjectsByType<RideableHorse>();
        for (int i = 0; i < horses.Length; i++)
        {
            RideableHorse h = horses[i];
            if (h == null || !h.isActiveAndEnabled)
                continue;
            if (mountOnly && h.rider != null)
                continue;

            float dist = HorizontalDistance(position, h.MountPoint());
            float limit = h.mountRange + h.MountSizeBonus();
            if (dist > limit || dist >= bestDist)
                continue;

            best = h;
            bestDist = dist;
        }

        return best;
    }

    static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    void Awake()
    {
        ambient = GetComponent<AmbientCreature>();
        animator = GetComponentInChildren<Animator>();
        controller = GetComponent<CharacterController>();
        EnsureSaddle();
    }

    void LateUpdate()
    {
        if (lastDriveFrame != Time.frameCount)
        {
            if (rider != null)
            {
                ResetGait();
                ApproachSpeed = 0f;
            }
            RecoverStamina(Time.deltaTime);
        }
        if (rider != null && animator != null && animator.isInitialized)
            StrideAngle = Mathf.Repeat(animator.GetCurrentAnimatorStateInfo(0).normalizedTime, 1f) * (2f * Mathf.PI);
        SyncRiderTransform();
    }

    Vector3 MountPoint()
    {
        return saddle != null ? saddle.position : transform.position + Vector3.up * 1.2f;
    }

    float MountSizeBonus()
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return 0f;
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
        {
            if (renderers[i] != null)
                bounds.Encapsulate(renderers[i].bounds);
        }

        return Mathf.Max(bounds.extents.x, bounds.extents.z) * 0.35f;
    }

    void SyncRiderTransform()
    {
        if (rider == null || saddle == null)
            return;

        Quaternion heading = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        // The player's origin is at the capsule center. Place the feet relative to the seat.
        Vector3 feetOffset = riderController == null ? Vector3.zero :
            rider.transform.TransformVector(riderController.center - Vector3.up * (riderController.height * 0.5f));
        Vector3 seated = SeatPosition - Vector3.up * 0.92f - feetOffset;
        if (!IsMounting)
        {
            rider.transform.SetPositionAndRotation(seated, heading);
            return;
        }

        // Approach outside the shoulder or haunch before lining up beside the back.
        Quaternion facingFlank = heading * Quaternion.Euler(0f, -MountSide * 38f, 0f);
        if (mountElapsed < approachDuration)
        {
            float t = Mathf.SmoothStep(0f, 1f, mountElapsed / approachDuration);
            Vector3 a = Vector3.Lerp(mountStart, approachCorner, t);
            Vector3 b = Vector3.Lerp(approachCorner, mountFlank, t);
            Vector3 forward = Vector3.ProjectOnPlane(b - a, Vector3.up);
            Quaternion path = forward.sqrMagnitude > 0.001f ? Quaternion.LookRotation(forward) : facingFlank;
            Quaternion rotation = Quaternion.Slerp(mountStartRotation, path, Mathf.SmoothStep(0f, 1f, t / 0.25f));
            rotation = Quaternion.Slerp(rotation, facingFlank, Mathf.SmoothStep(0f, 1f, (t - 0.65f) / 0.35f));
            rider.transform.SetPositionAndRotation(Vector3.Lerp(a, b, t), rotation);
            return;
        }

        float p = MountProgress;
        float rise = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.18f, 0.60f, p));
        float cross = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.34f, 0.84f, p));
        float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.66f, 1f, p));
        Vector3 position = Vector3.Lerp(mountFlank, seated, cross);
        position.y = Mathf.Lerp(mountFlank.y, seated.y + 0.23f, rise) - 0.23f * settle;
        rider.transform.SetPositionAndRotation(position, Quaternion.Slerp(facingFlank, heading, cross));
    }

    void EnsureSaddle()
    {
        Transform existing = transform.Find("Saddle");
        if (existing != null)
        {
            saddle = existing;
            return;
        }

        saddle = new GameObject("Saddle").transform;
        Transform back = transform.Find("Horse_001_rig/Root/spine.005/spine.006");
        saddle.SetParent(back != null ? back : transform, false);
        // The horse rig's local Z points out through the back at the seat.
        saddle.localPosition = back != null ? new Vector3(0f, -0.05f, 0.11f) : new Vector3(0f, 1.35f, -0.05f);
        if (back != null) saddle.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
    }

    void OnDisable()
    {
        if (Mounted == this)
            Dismount();
    }

    public void Mount(PlayerMove player)
    {
        if (player == null || Mounted != null)
            return;

        rider = player;
        riderController = player.GetComponent<CharacterController>();
        Mounted = this;
        mountStart = player.transform.position;
        mountStartRotation = player.transform.rotation;
        MountSide = Vector3.Dot(mountStart - SeatPosition, transform.right) <= 0f ? -1f : 1f;
        float height = SeatPosition.y - transform.position.y;
        float flankDistance = Mathf.Clamp(height * 0.35f + 0.25f, 0.55f, 1.05f);
        mountFlank = SeatPosition + transform.right * (MountSide * flankDistance) - transform.forward * 0.14f;
        mountFlank.y = mountStart.y;
        if (riderController != null && WorldGround.TryGetGround(mountStart, out Vector3 startGround, out _) &&
            WorldGround.TryGetGround(mountFlank, out Vector3 flankGround, out _))
        {
            float feetY = player.transform.TransformPoint(riderController.center -
                Vector3.up * (riderController.height * 0.5f)).y;
            // Riders on a floor, bridge, or in another scene need their own ground plane.
            if (Mathf.Abs(feetY - startGround.y) < 0.45f)
                mountFlank.y += flankGround.y - startGround.y;
        }
        approachCorner = mountFlank + transform.forward * Vector3.Dot(mountStart - mountFlank, transform.forward);
        float distance = HorizontalDistance(mountStart, mountFlank);
        approachDuration = Mathf.Max(0.45f, distance / 2.2f);
        previousHeading = transform.eulerAngles.y;
        ApproachSpeed = mountElapsed = 0f;
        ResetGait();
        PlayerMove.SetGait(false, false, false, 1f);

        if (ambient != null)
            ambient.PauseWander = true;

        if (riderController != null)
            riderController.enabled = false;

        SyncRiderTransform();

        if (CameraViewSwitcher.Instance != null)
            CameraViewSwitcher.Instance.PreferThirdPerson();

        if (Inventory.Instance != null)
        {
            Inventory.Instance.ApplySelectedWeapon(false);
            string msg = gallopAnimSpeed > 1.1f
                ? "Hermit's steed — E to dismount. Shift gallops fast."
                : "On the horse. E to dismount. Shift to gallop.";
            Inventory.Instance.ShowNotice(msg);
        }
    }

    public void ConfigureHermitSteed()
    {
        walkSpeed = 5f;
        runSpeed = 16.5f;
        turnSpeed = 140f;
        gallopAnimSpeed = 1.45f;
        mountRange = 3.2f;
    }

    public void Dismount()
    {
        if (rider == null)
        {
            Mounted = null;
            return;
        }

        Transform body = rider.transform;
        Vector3 off = transform.position + transform.right * 1.6f;
        if (WorldGround.TryGetGround(off, out Vector3 ground, out _))
            off = ground + Vector3.up * 1.05f;
        else
            off.y = body.position.y;

        body.position = off;
        body.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);

        if (riderController != null)
            riderController.enabled = true;

        if (controller != null)
            controller.enabled = false;

        if (ambient != null)
            ambient.PauseWander = false;

        ResetGait();
        rider = null;
        riderController = null;
        if (Mounted == this)
            Mounted = null;
        if (Inventory.Instance != null) Inventory.Instance.ApplySelectedWeapon(false);
    }

    public void Drive(Vector2 input, bool running, float deltaTime)
    {
        if (rider == null)
            return;

        lastDriveFrame = Time.frameCount;
        if (IsMounting)
        {
            Vector3 before = rider.transform.position;
            mountElapsed += Mathf.Max(0f, deltaTime);
            SyncRiderTransform();
            ApproachSpeed = mountElapsed < approachDuration && deltaTime > 0f
                ? HorizontalDistance(before, rider.transform.position) / deltaTime : 0f;
            RecoverStamina(deltaTime);
            return;
        }

        bool galloping = running && input.y > 0f && !winded;
        if (galloping)
        {
            Stamina01 = Mathf.Max(0f, Stamina01 - deltaTime / Mathf.Max(1f, gallopDurationSeconds));
            winded = Stamina01 <= 0f;
        }
        else
            RecoverStamina(deltaTime);

        float targetSpeed = input.y * (galloping ? runSpeed : walkSpeed);
        float acceleration = galloping ? runSpeed * 1.6f : Mathf.Max(walkSpeed * 5f, runSpeed * 2f);
        travelSpeed = Mathf.MoveTowards(travelSpeed, targetSpeed, deltaTime * acceleration);
        transform.Rotate(0f, input.x * turnSpeed * deltaTime, 0f);
        float heading = transform.eulerAngles.y;
        float yawSpeed = Mathf.DeltaAngle(previousHeading, heading) / Mathf.Max(0.001f, deltaTime);
        float turn = yawSpeed / Mathf.Max(0.01f, turnSpeed);
        float load = Mathf.Clamp01(Mathf.Abs(travelSpeed) / Mathf.Max(0.01f, runSpeed));
        TurnLean = Mathf.Lerp(TurnLean, Mathf.Clamp(turn, -1f, 1f) * load, 1f - Mathf.Exp(-6f * deltaTime));
        previousHeading = heading;
        Vector3 stepStart = transform.position;
        Vector3 p = stepStart + transform.forward * (travelSpeed * deltaTime);
        if (WorldGround.TryGetGround(p, out Vector3 g, out _))
            p.y = g.y;
        transform.position = p;
        SyncRiderTransform();

        float groundSpeed = deltaTime > 0f ? Vector3.Distance(stepStart, p) / deltaTime : 0f;
        // Even when pivoting on the spot the hooves have to step around the horse's center.
        float pivotSpeed = Mathf.Min(Mathf.Abs(yawSpeed), turnSpeed) * Mathf.Deg2Rad * 0.55f * Mathf.Abs(transform.lossyScale.z);
        float gallop = Mathf.InverseLerp(walkSpeed, runSpeed, travelSpeed);
        SetHorseAnim(Mathf.Max(groundSpeed, pivotSpeed), gallop, travelSpeed < 0f);
        PlayerMove.SetGait(Mathf.Abs(travelSpeed) > 0.01f, false, false, 1.15f);
    }

    void RecoverStamina(float deltaTime)
    {
        Stamina01 = Mathf.Min(1f, Stamina01 + deltaTime / Mathf.Max(1f, staminaRecoverySeconds));
        if (Stamina01 >= 0.2f)
            winded = false;
    }

    internal void SetWanderGait(float groundSpeed)
    {
        if (rider == null)
            SetHorseAnim(groundSpeed, 0f, false);
    }

    void SetHorseAnim(float groundSpeed, float gallop, bool backing)
    {
        float scale = Mathf.Max(0.01f, Mathf.Abs(transform.lossyScale.z));
        float localSpeed = groundSpeed / scale;
        // Shorten the step at grazing speeds. Use the full range of the legs at a riding walk.
        animVert = Mathf.Clamp01(localSpeed / 0.85f);
        animState = gallop;
        if (animator == null || !animator.isActiveAndEnabled)
            return;
        // The clips are in-place. Match the distance covered by a planted hoof per cycle.
        // Unity synchronizes the nested blend tree to its weighted clip duration.
        float stride = animVert * Mathf.Lerp(1.52f, 3.60f, gallop);
        float duration = Mathf.Lerp(239f / 30f, Mathf.Lerp(43f / 30f, 24f / 30f, gallop), animVert);
        float maxFrequency = Mathf.Lerp(2.25f, 2.8f * gallopAnimSpeed, gallop);
        animator.speed = stride > 0.001f ? duration * Mathf.Min(localSpeed / stride, maxFrequency) : 1f;
        animator.SetFloat(Vert, animVert);
        animator.SetFloat(State, animState);
        animator.SetFloat(PlaybackDirection, backing ? -1f : 1f);
    }

    void ResetGait()
    {
        travelSpeed = 0f;
        TurnLean = 0f;
        SetHorseAnim(0f, 0f, false);
    }

    public static GameObject SpawnByPath(Vector3 position, float height, Transform parent = null)
    {
        GameObject prefab = LoadHorsePrefab();
        if (prefab == null)
            return null;

        GameObject go = Object.Instantiate(prefab, parent);
        go.name = "Horse";
        go.transform.SetPositionAndRotation(WorldGround.Snap(position), Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));

        Renderer[] renderers = go.GetComponentsInChildren<Renderer>();
        if (renderers.Length > 0)
        {
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                    bounds.Encapsulate(renderers[i].bounds);
            }

            if (bounds.size.y > 0.01f)
            {
                float scale = height / bounds.size.y;
                go.transform.localScale *= scale;
            }
        }

        AmbientCreature.DisableImportedControls(go);
        AmbientCreature creature = go.GetComponent<AmbientCreature>();
        if (creature == null)
            creature = go.AddComponent<AmbientCreature>();
        creature.home = go.transform.position;
        creature.radius = 2.5f;
        creature.speed = 0.35f;
        creature.restChance = 0.85f;

        if (go.GetComponent<RideableHorse>() == null)
            go.AddComponent<RideableHorse>();

        return go;
    }

    static GameObject LoadHorsePrefab()
    {
#if UNITY_EDITOR
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HorsePrefabPath);
        if (prefab != null)
            return prefab;
#endif
        return Resources.Load<GameObject>("Animals/Horse_001");
    }

    public static void EnsureOnLivestock(bool force = false)
    {
        if (!force && Time.time < nextLivestockScan)
            return;
        nextLivestockScan = Time.time + 4f;

        AmbientCreature[] creatures = Object.FindObjectsByType<AmbientCreature>();
        for (int i = 0; i < creatures.Length; i++)
            TagHorseIfNeeded(creatures[i].gameObject);
    }
}
