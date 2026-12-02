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
    /// <summary>The horse the player is riding, or null on foot.</summary>
    public static RideableHorse Mounted { get; private set; }

    public float mountRange = 3.6f;
    public float walkSpeed = 3.2f;
    public float runSpeed = 7.5f;
    public float turnSpeed = 120f;
    public float gallopAnimSpeed = 1f;
    [Min(1f)] public float gallopDurationSeconds = 180f;
    [Min(1f)] public float staminaRecoverySeconds = 60f;

    /// <summary>Gallop stamina, from 0 (winded) to 1 (fresh).</summary>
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
    /// <summary>Which side the rider gets on and off: -1 left, 1 right.</summary>
    public float MountSide { get; private set; }
    // Dismounting plays the climb backwards (1 -> 0), so the rider's body, legs and hands
    // retrace the mount: rise off the seat, swing the leg back over, slide down the flank.
    public float MountProgress => dismounting
        ? Mathf.Clamp01(1f - dismountElapsed / DismountClimb)
        : Mathf.Clamp01((mountElapsed - approachDuration) / ClimbDuration);
    /// <summary>True while climbing on or off; steering and the mount key are ignored then.</summary>
    public bool IsMounting => rider != null && (dismounting || MountProgress < 1f);
    /// <summary>True while climbing off.</summary>
    public bool IsDismounting => rider != null && dismounting;
    const float DismountClimb = 1.2f, DismountStep = 0.6f;
    bool dismounting;
    float dismountElapsed;
    Vector3 dismountFlank, dismountStand;
    Quaternion dismountFacing;
    /// <summary>
    /// How fast the rider is walking during mount and dismount steps, for the leg animation.
    /// </summary>
    public float ApproachSpeed { get; private set; }
    /// <summary>Sideways lean into turns, -1 to 1, for the rider's body.</summary>
    public float TurnLean { get; private set; }
    static float nextLivestockScan;

    /// <summary>True while the player is on a horse.</summary>
    public static bool IsRiding => Mounted != null;

    /// <summary>True if an object looks like a horse, by its name or its animator.</summary>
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

    /// <summary>Makes a horse in the scene rideable and lets it wander when nobody rides it.</summary>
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

    /// <summary>
    /// Where the rider sits, on the saddle (raised a little if a saddle or pad is fitted).
    /// </summary>
    public Vector3 SeatPosition => saddle.position + transform.up * (SeatPadding * transform.lossyScale.y);
    float SeatPadding => (Wears(HorseTackShop.Gear.Saddle) ? 0.045f : 0f) + (Wears(HorseTackShop.Gear.Pad) ? 0.012f : 0f);

    /// <summary>True if this horse wears a piece of tack from the tack shop.</summary>
    public bool Wears(HorseTackShop.Gear gear) => tack.Contains(gear);

    /// <summary>
    /// Buys and fits a piece of tack (saddle, leg wraps or pad) and applies its bonus. Returns a message
    /// for the player.
    /// </summary>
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
    /// <summary>How much the horse is galloping, 0–1.</summary>
    public float GallopBlend => animState;
    /// <summary>How much the horse is walking (not galloping), 0–1.</summary>
    public float WalkBlend => animVert * (1f - animState);
    /// <summary>
    /// Current stride angle in radians, read from the horse animation, so the rider moves in time.
    /// </summary>
    public float StrideAngle { get; private set; }
    // The gallop has one suspension phase per stride, just as the leading foreleg leaves the ground.
    public float RiderLift => animState * (0.055f + 0.045f * Mathf.Cos(StrideAngle));

    /// <summary>
    /// True when the axe should not swing: while riding or when standing at a horse (E mounts instead).
    /// </summary>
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

    /// <summary>Handles the E key: mounts the nearest horse in reach or starts dismounting.</summary>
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
            // Keep a dismount moving even on frames the player can't drive (menus, freezes).
            if (dismounting)
                AdvanceDismount(Time.deltaTime);
            else if (rider != null)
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
        if (dismounting)
        {
            SyncDismount(seated, heading);
            return;
        }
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

    void SyncDismount(Vector3 seated, Quaternion heading)
    {
        Quaternion facingFlank = heading * Quaternion.Euler(0f, -MountSide * 38f, 0f);
        if (dismountElapsed < DismountClimb)
        {
            // The mount's curves run backwards: lift off the saddle, swing the leg back across,
            // then lower down the flank until the boots meet the ground.
            float p = MountProgress;
            float rise = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.18f, 0.60f, p));
            float cross = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.34f, 0.84f, p));
            float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.66f, 1f, p));
            Vector3 position = Vector3.Lerp(dismountFlank, seated, cross);
            position.y = Mathf.Lerp(dismountFlank.y, seated.y + 0.23f, rise) - 0.23f * settle;
            // A little give in the knees as the weight lands.
            float land = Mathf.InverseLerp(0.2f, 0f, p);
            position.y -= 0.05f * Mathf.Sin(Mathf.PI * land);
            rider.transform.SetPositionAndRotation(position, Quaternion.Slerp(facingFlank, heading, cross));
            return;
        }

        // Standing beside the horse: turn and take a step back to clear its side.
        float t = Mathf.Clamp01((dismountElapsed - DismountClimb) / DismountStep);
        float move = Mathf.SmoothStep(0f, 1f, t);
        rider.transform.SetPositionAndRotation(Vector3.Lerp(dismountFlank, dismountStand, move),
            Quaternion.Slerp(facingFlank, dismountFacing, Mathf.SmoothStep(0f, 1f, t / 0.7f)));
    }

    void AdvanceDismount(float deltaTime)
    {
        if (rider == null)
        {
            dismounting = false;
            return;
        }
        Vector3 before = rider.transform.position;
        dismountElapsed += Mathf.Max(0f, deltaTime);
        SyncRiderTransform();
        // While stepping away the legs walk at the speed the body actually moves.
        ApproachSpeed = dismountElapsed > DismountClimb && deltaTime > 0f
            ? HorizontalDistance(before, rider.transform.position) / deltaTime : 0f;
        RecoverStamina(deltaTime);
        if (dismountElapsed >= DismountClimb + DismountStep)
            FinishDismount(false);
    }

    Vector3 RiderFeetOffset()
    {
        return riderController == null ? Vector3.up * -1.05f :
            rider.transform.TransformVector(riderController.center - Vector3.up * (riderController.height * 0.5f));
    }

    // Where the rider's origin goes when their boots stand on the ground at this point.
    Vector3 StandingAt(Vector3 point, Vector3 feetOffset)
    {
        if (WorldGround.TryGetGround(point, out Vector3 ground, out _))
            point.y = ground.y;
        else
            point.y = transform.position.y;
        return point - feetOffset + Vector3.up * 0.02f;
    }

    // Step off on the side you got on from, unless a wall, tree or fence is in the way.
    float PickDismountSide(float flankDistance)
    {
        float preferred = MountSide != 0f ? MountSide : -1f;
        if (SideIsClear(preferred, flankDistance)) return preferred;
        if (SideIsClear(-preferred, flankDistance)) return -preferred;
        return preferred;
    }

    bool SideIsClear(float side, float flankDistance)
    {
        float radius = riderController != null ? riderController.radius : 0.3f;
        float height = riderController != null ? riderController.height : 1.8f;
        Vector3 point = transform.position + transform.right * (side * (flankDistance + 0.6f));
        float baseY = WorldGround.TryGetGround(point, out Vector3 ground, out _) ? ground.y : transform.position.y;
        Vector3 bottom = new Vector3(point.x, baseY + radius + 0.3f, point.z);
        Vector3 top = new Vector3(point.x, baseY + Mathf.Max(radius + 0.3f, height - radius), point.z);
        foreach (Collider hit in Physics.OverlapCapsule(bottom, top, radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.transform.IsChildOf(transform) || (rider != null && hit.transform.IsChildOf(rider.transform)))
                continue;
            return false;
        }
        return true;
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
            Dismount(instant: true);
    }

    /// <summary>Starts mounting: the player walks to the horse's side and climbs on.</summary>
    public void Mount(PlayerMove player)
    {
        if (player == null || Mounted != null)
            return;

        rider = player;
        riderController = player.GetComponent<CharacterController>();
        Mounted = this;
        dismounting = false;
        dismountElapsed = 0f;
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

    /// <summary>Makes this horse the hermit's fast steed.</summary>
    public void ConfigureHermitSteed()
    {
        walkSpeed = 5f;
        runSpeed = 16.5f;
        turnSpeed = 140f;
        gallopAnimSpeed = 1.45f;
        mountRange = 3.2f;
    }

    /// <summary>
    /// Climbs down from the horse. Normally animated: the rider reverses the mount, lands beside
    /// the horse and steps back, and the controls return when the boots are on the ground.
    /// <paramref name="instant"/> skips straight to standing (horse removed, scene change).
    /// </summary>
    public void Dismount(bool instant = false)
    {
        if (rider == null)
        {
            dismounting = false;
            Mounted = null;
            return;
        }
        if (instant)
        {
            FinishDismount(true);
            return;
        }
        if (dismounting)
            return;

        ResetGait();
        PlayerMove.SetGait(false, false, false, 1f);
        Vector3 feetOffset = RiderFeetOffset();
        float height = SeatPosition.y - transform.position.y;
        float flankDistance = Mathf.Clamp(height * 0.35f + 0.25f, 0.55f, 1.05f);
        MountSide = PickDismountSide(flankDistance);
        Vector3 flank = SeatPosition + transform.right * (MountSide * flankDistance) - transform.forward * 0.14f;
        dismountFlank = StandingAt(flank, feetOffset);
        Vector3 clear = flank + transform.right * (MountSide * 0.55f) - transform.forward * 0.25f;
        dismountStand = StandingAt(clear, feetOffset);
        // End up facing roughly where the horse faces, turned slightly away from it.
        dismountFacing = Quaternion.Euler(0f, transform.eulerAngles.y + MountSide * 25f, 0f);
        dismountElapsed = 0f;
        dismounting = true;
        mountElapsed = approachDuration + ClimbDuration;
        SyncRiderTransform();
    }

    void FinishDismount(bool teleport)
    {
        Transform body = rider.transform;
        if (teleport)
        {
            Vector3 off = transform.position + transform.right * 1.6f;
            if (WorldGround.TryGetGround(off, out Vector3 ground, out _))
                off = ground + Vector3.up * 1.05f;
            else
                off.y = body.position.y;
            body.position = off;
            body.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        }
        else
        {
            body.SetPositionAndRotation(dismountStand, dismountFacing);
        }
        dismounting = false;
        dismountElapsed = 0f;
        ApproachSpeed = 0f;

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

    /// <summary>
    /// Moves the ridden horse for one frame from the player's input (WASD, Shift to gallop), and runs the
    /// mount and dismount animations.
    /// </summary>
    public void Drive(Vector2 input, bool running, float deltaTime)
    {
        if (rider == null)
            return;

        lastDriveFrame = Time.frameCount;
        if (dismounting)
        {
            // The horse stands still while the rider climbs down.
            AdvanceDismount(deltaTime);
            return;
        }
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

    /// <summary>
    /// Plays the walk animation at the right speed while the horse wanders with nobody on it.
    /// </summary>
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

    /// <summary>Places a horse from the animal pack at a position and makes it rideable.</summary>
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

    /// <summary>
    /// Makes every horse among the village livestock rideable. Checks at most every 4 seconds unless
    /// forced.
    /// </summary>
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
