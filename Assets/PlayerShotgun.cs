using HuntingGame.Ballistics;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The hunter's guns (pistol, shotgun, rifle, sniper and others): equipping and holstering, aiming down
/// sights and scopes, firing, recoil, reloading, ammunition and skins. Builds a first-person view model and
/// a third-person model in the hands, and racks unused guns on the backpack.
/// </summary>
[DefaultExecutionOrder(150)]
public class PlayerShotgun : MonoBehaviour
{
    /// <summary>The player's gun controller.</summary>
    public static PlayerShotgun Instance { get; private set; }
    /// <summary>True while a gun is in the hunter's hands.</summary>
    public static bool IsEquipped => Instance != null && Instance.equipped;
    /// <summary>True while the aim button is held.</summary>
    public static bool IsAiming => Instance != null && Instance.aimHeld;
    /// <summary>How far the gun is raised to the shoulder, from 0 (carried) to 1 (fully aimed).</summary>
    public static float Mount => Instance != null ? Instance.mount : 0f;
    /// <summary>Recoil strength this frame, 0–1, for the body animation.</summary>
    public static float RecoilKick => Instance != null ? Mathf.Clamp01(Instance.recoil * Instance.kickScale) : 0f;
    /// <summary>How far the shotgun is broken open or pumped, 0–1, for the support hand.</summary>
    public static float PumpPull => Instance != null ? Instance.breakOpen : 0f;
    /// <summary>Upward camera kick from recoil, in degrees.</summary>
    public static float ViewKick { get; private set; }
    /// <summary>Camera roll from recoil, in degrees.</summary>
    public static float ViewRoll { get; private set; }
    /// <summary>How far the gun is drawn, from 0 (on the pack) to 1 (in the hands).</summary>
    public static float GunPresent { get; private set; } = 1f;
    /// <summary>How far the axe is drawn, from 0 (on the belt) to 1 (in the hand).</summary>
    public static float AxePresent { get; private set; }

    /// <summary>Field-of-view multiplier when fully aimed (scope or iron-sight zoom).</summary>
    public static float AimFovScale => Instance != null && Instance.active != null && Instance.equipped
        ? Instance.active.zoom
        : 1f;
    const float ScopeEntry = 0.88f;
    /// <summary>True while looking through a scope in first person.</summary>
    public static bool ScopeIsUp => PlayerView.IsFirstPerson() && Instance != null && Instance.equipped &&
        !Instance.reloading && !Instance.gunHolster && Instance.active != null && Instance.active.scope && Mount >= ScopeEntry;

    /// <summary>
    /// Field-of-view multiplier for the camera right now, blending into the scope as the gun is raised.
    /// </summary>
    public static float ViewFovScale(bool firstPerson)
    {
        if (Instance == null || !Instance.equipped || Instance.active == null) return 1f;
        if (!Instance.active.scope) return Mathf.Lerp(1f, AimFovScale, Mount);
        float frame = Mathf.Lerp(1f, 0.86f, Mount);
        return firstPerson ? Mathf.Lerp(frame, AimFovScale,
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ScopeEntry, 1f, Mount))) : frame;
    }

    /// <summary>True while the equipped gun is reloading.</summary>
    public static bool IsReloading => Instance != null && Instance.equipped && Instance.reloading;
    /// <summary>
    /// How much the hands should follow the gun's carry grip (less while aiming, drawing or reloading).
    /// </summary>
    public float CarryGripWeight
    {
        get
        {
            if (!equipped) return 0f;
            float reloadWeight = reloading ? ReloadPose01(Reload01) : 0f;
            return (1f - mount) * GunPresent * (1f - reloadWeight);
        }
    }
    /// <summary>How much the gun swings with the walking stride, 0–1.</summary>
    public float WalkingCarry => PlayerBodyAnimation.Instance != null
        ? Mathf.Clamp01(PlayerBodyAnimation.Instance.GroundGait) * CarryGripWeight : 0f;
    /// <summary>Name and ammunition of the equipped gun for the HUD.</summary>
    public static string ActiveLabel => Instance != null && Instance.equipped && Instance.active != null
        ? Instance.active.label
        : "";

    /// <summary>0 at the start of a reload, 1 when the gun is ready again.</summary>
    public static float Reload01
    {
        get
        {
            if (Instance == null || !Instance.reloading)
                return 1f;
            return Mathf.Clamp01(Instance.fireTime / Instance.ReloadSeconds());
        }
    }

    float ReloadSeconds()
    {
        if (active == null) return 2.15f;
        if (GunReloadVisual.LoadsSingleRounds(active.id)) return 0.85f + reloadRounds * 0.50f;
        if (active.id == HuntWeapon.Pistol) return 1.45f;
        return active.id == HuntWeapon.SMG ? 1.8f : 2.1f;
    }

    public int pellets = 24;
    public float spreadAngle = 10f;
    public float range = 120f;
    public float readyPitch = 30f;

    bool equipped;
    bool aimHeld;
    bool reloading;
    int reloadRounds, reloadClicks;
    int shells = 2;
    Transform viewGun;
    FirstPersonGunHands viewHands;
    Transform handGun;
    /// <summary>The third-person gun model in the hands, or null when no gun is out.</summary>
    public Transform HandGun => equipped ? handGun : null;
    Transform leftGrip;
    Transform cam;
    Rig active;
    Rig[] built;
    Texture2D scopeMask;

    class Rig
    {
        public HuntWeapon id;
        public Transform view;
        public Transform hand;
        public int rackLane;
        public bool onPack;
        public LineRenderer packStrap;
        public Transform leftGrip;
        public Transform viewLeftGrip;
        public GunReloadVisual viewReload;
        public GunReloadVisual handReload;
        public Vector3 stock;
        public Vector3 muzzle;
        public Vector3 rightGrip;
        public float scale;
        public int ammo;
        public int magSize;
        public int pelletCount;
        public float spread;
        public float gunRange;
        public float zoom;
        public bool scope;
        public string label;
        public int reserve;
        public bool auto;
        public float cycle;
    }

    Vector3 rightGripLocal = new Vector3(0f, 0.01f, -0.02f);
    float fireTime = -1f;
    float mount;
    float aimTravel;
    float recoil;
    float breakOpen;
    float follow;
    float kickScale = 1f;
    float rollSign = 1f;
    float recoilAtTrigger;
    float gunClock = -1f;
    float gunFrom = 1f;
    float gunTo = 1f;
    float gunDur = 0.45f;
    bool gunHolster;
    bool usesBackpackPose;
    bool hasPendingDraw;
    HuntWeapon pendingDraw;
    bool axeWanted;
    float axeClock = -1f;
    float axeFrom;
    float axeTo;
    float axeDur = 0.4f;
    MuzzleEffect muzzleEffect;

    // Held close and large, like a real first-person view down the gun.
    static readonly Vector3 ViewReadyPos = new Vector3(0.225f, -0.205f, 0.64f);
    static readonly Quaternion ViewReadyRot = Quaternion.Euler(8f, 3f, 0f);
    const float ViewGunScale = 1.7f;

    void Awake()
    {
        Instance = this;
    }

    void Start()
    {
        Camera playerCam = CameraViewSwitcher.Instance != null
            ? CameraViewSwitcher.Instance.PlayerCamera
            : null;
        if (playerCam == null)
            playerCam = PlayerView.GetCamera();
        if (playerCam == null)
            playerCam = GetComponentInChildren<Camera>();
        if (playerCam != null)
            cam = playerCam.transform;

        ClearLeftoverGuns();
        BuildGuns();
        SeedCartridges();
        if (Inventory.Instance != null)
            Inventory.Instance.ApplySelectedWeapon(false);
        else
            Equip(HuntWeapon.Pistol);
    }

    void OnDestroy()
    {
        if (viewHands != null) Destroy(viewHands.gameObject);
        if (Instance == this)
            Instance = null;
        if (scopeMask != null)
            Destroy(scopeMask);
    }

    void Update()
    {
        bool canAim = equipped && !gunHolster
            && !CampfireBuild.Busy
            && !Inventory.IsOpen
            && !BirdChallenge.Active
            && !WoodBuilder.IsBuilding
            && (PlayerHealth.Instance == null || !PlayerHealth.Instance.isDead);
        aimHeld = canAim && !reloading && !gunHolster && GunPresent > 0.9f
            && Mouse.current != null && Mouse.current.rightButton.isPressed;

        // R tops the gun up early instead of waiting for it to run dry.
        if (canAim && !reloading && GunPresent > 0.9f && active != null && shells < active.magSize
            && Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame
            && (fireTime < 0f || fireTime > 0.18f))
        {
            if (active.reserve <= 0)
            {
                if (Inventory.Instance != null)
                    Inventory.Instance.ShowNotice("Out of cartridges. The gun shop in the castle sells them.");
            }
            else
                StartReload();
        }

        TickAction(Time.deltaTime);
        TickHands(Time.deltaTime);
    }

    void LateUpdate()
    {
        if (!equipped || CampfireBuild.Busy)
        {
            SetVisible(false);
            if (viewHands != null) viewHands.gameObject.SetActive(false);
            return;
        }

        bool firstPerson = CameraViewSwitcher.Instance != null && CameraViewSwitcher.Instance.IsFirstPerson;
        bool scoped = ScopeIsUp;
        SetGunVisible(viewGun, firstPerson && !scoped);
        SetGunVisible(handGun, !firstPerson);

        float progress = reloading ? Reload01 : 0f;
        active.viewReload?.Pose(reloading, progress, reloadRounds, breakOpen);
        active.handReload.Pose(reloading, progress, reloadRounds, breakOpen);
        if (firstPerson)
            PoseFirstPerson();
        else
            PoseInHand();
        bool showHands = firstPerson && !scoped && viewGun != null;
        if (showHands && viewHands == null)
            viewHands = FirstPersonGunHands.Create(cam, ViewGunScale);
        if (viewHands != null)
        {
            viewHands.gameObject.SetActive(showHands);
            if (showHands) PoseViewHands();
        }
    }

    void PoseViewHands()
    {
        float progress = reloading ? Reload01 : 0f;
        Vector3 support = active.viewReload.SupportContact(active.viewLeftGrip.position, progress);
        Quaternion grip = Quaternion.LookRotation(viewGun.right + viewGun.up * 0.45f, viewGun.forward);
        float reach = GunReloadVisual.HandReach01(progress);
        if (reloading)
        {
            Vector3 fingers = viewGun.right * 0.75f + viewGun.forward * 0.50f + viewGun.up * 0.18f;
            Vector3 thumb = GunReloadVisual.LoadsSingleRounds(active.id) ? viewGun.forward : viewGun.up;
            grip = Quaternion.Slerp(grip, Quaternion.LookRotation(fingers, thumb), reach);
        }
        viewHands.Pose(viewGun, active.rightGrip, support, grip, 2.6f * reach * (1f - reach));
    }

    void TickAction(float dt)
    {
        HuntWeapon weapon = active != null ? active.id : HuntWeapon.None;
        float raiseTime = weapon == HuntWeapon.Sniper ? 0.42f :
            weapon == HuntWeapon.Shotgun || weapon == HuntWeapon.Rifle ? 0.32f : 0.24f;
        bool raising = equipped && aimHeld && !gunHolster && !reloading;
        aimTravel = Mathf.MoveTowards(aimTravel, raising ? 1f : 0f, dt / (raising ? raiseTime : raiseTime * 0.8f));
        mount = Mathf.SmoothStep(0f, 1f, aimTravel);
        if (fireTime < 0f)
        {
            recoil = Mathf.MoveTowards(recoil, 0f, dt * 6f);
            breakOpen = Mathf.MoveTowards(breakOpen, 0f, dt * 5f);
            follow = Mathf.MoveTowards(follow, 0f, dt * 6f);
            ApplyViewKick();
            return;
        }

        fireTime += dt;
        float window = KickWindow();
        float rise = 0.032f;
        if (reloading)
            recoil = Mathf.MoveTowards(recoil, 0f, dt * 6f);
        else if (fireTime < rise)
            recoil = Mathf.SmoothStep(recoilAtTrigger, 1f, fireTime / rise);
        else
        {
            float u = Mathf.Clamp01((fireTime - rise) / Mathf.Max(0.05f, window - rise));
            float decay = (1f + 6f * u) * Mathf.Exp(-6f * u);
            recoil = decay * (1f - u * u);
        }

        ApplyViewKick();

        if (reloading)
        {
            follow = Mathf.MoveTowards(follow, 0f, dt * 8f);
            float done = ReloadSeconds();
            float openStart = active != null && active.id == HuntWeapon.Shotgun ? 0.18f : 0.2f;
            float openEnd = active != null && active.id == HuntWeapon.Shotgun ? done * 0.3f : done * 0.45f;
            float shutStart = active != null && active.id == HuntWeapon.Shotgun ? done * 0.78f : done * 0.7f;
            if (fireTime < openStart)
                breakOpen = 0f;
            else if (fireTime < openEnd)
                breakOpen = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(openStart, openEnd, fireTime));
            else if (fireTime < shutStart)
                breakOpen = 1f;
            else
                breakOpen = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(shutStart, done, fireTime));

            int clicks = GunReloadVisual.SeatedCount(active.id, Reload01, reloadRounds);
            if (clicks > reloadClicks)
            {
                int rounds = GunReloadVisual.LoadsSingleRounds(active.id) ? clicks - reloadClicks : reloadRounds;
                int transferred = Mathf.Min(rounds, Mathf.Min(active.magSize - shells, active.reserve));
                shells += transferred;
                active.ammo = shells;
                active.reserve -= transferred;
                GameAudio.ReloadContact(active.id);
                reloadClicks = clicks;
            }
            if (fireTime >= done)
                FinishReload();
            return;
        }

        float followStart = 0.05f;
        float followEnd = window * 0.9f;
        if (fireTime > followStart && fireTime < followEnd)
        {
            float along = Mathf.InverseLerp(followStart, followEnd, fireTime);
            float amount = active != null && active.id == HuntWeapon.Shotgun ? 1f : 0.42f;
            follow = Mathf.Sin(along * Mathf.PI) * amount;
        }
        else
            follow = 0f;

        if (fireTime > window)
            fireTime = -1f;
    }

    float KickWindow()
    {
        if (active == null || active.id == HuntWeapon.Shotgun)
            return 0.56f;
        if (active.id == HuntWeapon.Sniper)
            return 0.36f;
        if (active.auto)
            return 0.16f;
        return 0.44f;
    }

    float RefireLock()
    {
        if (active == null)
            return 0.38f;
        return active.cycle > 0f ? active.cycle : 0.16f;
    }

    /// <summary>True while the equipped gun fires for as long as the trigger is held.</summary>
    public bool IsAutomatic => equipped && active != null && active.auto;

    // Relative game damage per trigger pull; automatic weapons trade impact for cadence.
    static float ShotPower(HuntWeapon weapon) => weapon switch
    {
        HuntWeapon.SMG => 0.52f,
        HuntWeapon.Pistol => 0.68f,
        HuntWeapon.PatrolCarbine => 0.76f,
        HuntWeapon.Carbine => 0.84f,
        HuntWeapon.Scout => 0.92f,
        HuntWeapon.SportingRifle => 1.00f,
        HuntWeapon.Rifle => 1.10f,
        HuntWeapon.Brush => 1.18f,
        HuntWeapon.Sentinel => 1.26f,
        HuntWeapon.Ridge => 1.35f,
        HuntWeapon.Alpine => 1.44f,
        HuntWeapon.Shotgun => 1.55f,
        HuntWeapon.Sniper => 1.70f,
        _ => 1f
    };
    float WeaponKick()
    {
        if (active != null && active.auto)
            return aimHeld ? 0.22f : 0.34f;
        if (active != null && active.id == HuntWeapon.Pistol)
            return aimHeld ? 0.45f : 0.6f;
        if (active == null || active.id == HuntWeapon.Shotgun)
            return aimHeld ? 0.8f : 1.08f;
        if (active.id == HuntWeapon.Sniper)
            return aimHeld ? 0.36f : 0.6f;
        return aimHeld ? 0.55f : 0.82f;
    }

    void ApplyViewKick()
    {
        float degrees = 2f;
        if (active == null || active.id == HuntWeapon.Shotgun)
            degrees = 3.5f;
        else if (active.id == HuntWeapon.Sniper)
            degrees = aimHeld ? 0.7f : 1.45f;
        ViewKick = recoil * degrees * kickScale;
        ViewRoll = recoil * rollSign * 1.2f * kickScale;
    }

    void FinishReload()
    {
        fireTime = -1f;
        reloading = false;
        aimTravel = mount = 0f;
        recoil = 0f;
        breakOpen = 0f;
        if (active == null)
            return;

        if (active.reserve <= 4 && Inventory.Instance != null)
            Inventory.Instance.ShowNotice(active.reserve == 0
                ? "That was the last of your cartridges."
                : active.reserve + " cartridges left.");
    }

    /// <summary>Spare cartridges carried for a gun, not counting the loaded magazine.</summary>
    public int CartridgeCount(HuntWeapon weapon)
    {
        Rig rig = RigFor(weapon);
        return rig != null ? rig.reserve : 0;
    }

    /// <summary>
    /// Adds (or with a negative amount, removes) spare cartridges for a gun, kept between 0 and 240.
    /// </summary>
    public void AddCartridges(HuntWeapon weapon, int amount)
    {
        Rig rig = RigFor(weapon);
        if (rig == null || amount == 0)
            return;

        rig.reserve = Mathf.Clamp(rig.reserve + amount, 0, 240);
    }

    Rig RigFor(HuntWeapon weapon)
    {
        if (built == null || weapon == HuntWeapon.None)
            return null;

        int index = (int)weapon;
        if (index < 0 || index >= built.Length)
            return null;

        return built[index];
    }

    void SeedCartridges()
    {
        // Only the starting pistol comes with spare magazines; bought guns come with a box each.
        SetReserve(HuntWeapon.Pistol, 48);
        SetReserve(HuntWeapon.Shotgun, 18);
        SetReserve(HuntWeapon.SMG, 60);
        SetReserve(HuntWeapon.Rifle, 60);
        SetReserve(HuntWeapon.Scout, 30);
        SetReserve(HuntWeapon.Brush, 18);
        SetReserve(HuntWeapon.PatrolCarbine, 60);
        SetReserve(HuntWeapon.Alpine, 12);
        SetReserve(HuntWeapon.Sentinel, 21);
        SetReserve(HuntWeapon.Ridge, 9);
        SetReserve(HuntWeapon.Carbine, 24);
        SetReserve(HuntWeapon.SportingRifle, 16);
        SetReserve(HuntWeapon.Sniper, 10);
    }

    void SetReserve(HuntWeapon weapon, int amount)
    {
        Rig rig = RigFor(weapon);
        if (rig != null)
            rig.reserve = amount;
    }

    /// <summary>The gun currently in the hands, or None.</summary>
    public HuntWeapon Equipped => equipped && active != null ? active.id : HuntWeapon.None;

    /// <summary>
    /// Reads a gun's loaded rounds, magazine size and range. Returns false if the hunter doesn't have that
    /// gun.
    /// </summary>
    public bool TryRounds(HuntWeapon weapon, out int rounds, out int mag, out float gunRange)
    {
        rounds = 0;
        mag = 0;
        gunRange = 0f;
        if (built == null || (!HuntProgress.WeaponUnlocked(weapon) && !(Inventory.Instance != null && Inventory.Instance.OwnsWeapon(weapon))))
            return false;

        int index = (int)weapon;
        if (index < 0 || index >= built.Length || built[index] == null)
            return false;

        Rig rig = built[index];
        // A gun you don't own can't be suggested or switched to.
        if (Inventory.Instance != null && !Inventory.Instance.OwnsWeapon(weapon))
            return false;
        mag = rig.magSize;
        gunRange = rig.gunRange;
        rounds = active == rig ? shells : rig.ammo;
        if (rounds < 0)
            rounds = 0;
        return true;
    }

    /// <summary>
    /// Draws a gun (or None to holster). Refused for guns that are locked, not on the hotbar, or while
    /// riding or swimming.
    /// </summary>
    public void Equip(HuntWeapon weapon)
    {
        if (built == null)
            return;
        if (weapon != HuntWeapon.None &&
            ((int)weapon < 0 || (int)weapon >= built.Length || built[(int)weapon] == null
            || (!HuntProgress.WeaponUnlocked(weapon) && !(Inventory.Instance != null && Inventory.Instance.OwnsWeapon(weapon)))
            || (Inventory.Instance != null && (Inventory.Instance.HotbarKeyFor(weapon) == 0 || RideableHorse.IsRiding || PlayerMove.Swimming))))
            return;

        if (active != null)
            active.ammo = shells;

        if (equipped && active != null && weapon != HuntWeapon.None && (weapon != active.id || gunHolster))
        {
            pendingDraw = weapon;
            hasPendingDraw = true;
            aimHeld = false;
            reloading = false;
            fireTime = -1f;
            BeginGunHolster();
            return;
        }
        if (weapon == HuntWeapon.None) hasPendingDraw = false;

        bool axe = weapon == HuntWeapon.None && Inventory.AxeInHand;
        bool sameGun = weapon != HuntWeapon.None && active != null && active.id == weapon && equipped && !gunHolster;
        if (sameGun)
        {
            SetAxe(false);
            return;
        }

        aimHeld = false;
        fireTime = -1f;
        reloading = false;
        aimTravel = mount = 0f;
        recoil = 0f;
        breakOpen = 0f;
        SetAxe(axe);

        if (weapon == HuntWeapon.None)
        {
            if (active != null)
                BeginGunHolster();
            else
                GunPresent = 0f;
            return;
        }

        active = built[(int)weapon];
        if (active == null)
        {
            equipped = false;
            return;
        }

        equipped = true;
        viewGun = active.view;
        handGun = active.hand;
        leftGrip = active.leftGrip;
        rightGripLocal = active.rightGrip;
        shells = active.ammo;
        pellets = active.pelletCount;
        spreadAngle = active.spread;
        range = active.gunRange;
        SetAllHidden();
        SetVisible(true);
        BeginGunDraw(weapon);
        if (CameraViewSwitcher.Instance != null)
            CameraViewSwitcher.Instance.RefreshBodyRenderers();
    }

    void BeginGunDraw(HuntWeapon weapon)
    {
        gunHolster = false;
        gunFrom = 0f;
        gunTo = 1f;
        gunDur = weapon == HuntWeapon.Shotgun ? 0.66f : weapon == HuntWeapon.Sniper ? 0.82f : weapon == HuntWeapon.Pistol ? 0.34f : 0.5f;
        gunClock = 0f;
        GunPresent = 0f;
    }

    void BeginGunHolster()
    {
        if (gunHolster)
            return;

        gunHolster = true;
        gunFrom = GunPresent;
        gunTo = 0f;
        gunDur = (active != null && active.id == HuntWeapon.Pistol ? 0.50f : 0.78f) * Mathf.Max(0.2f, gunFrom);
        gunClock = 0f;
    }

    void FinishHolster()
    {
        bool drawNext = hasPendingDraw;
        HuntWeapon next = pendingDraw;
        hasPendingDraw = false;
        gunHolster = false;
        active = null;
        equipped = false;
        viewGun = null;
        handGun = null;
        leftGrip = null;
        GunPresent = 0f;
        SetAllHidden();
        if (drawNext) Equip(next);
    }

    void SetAxe(bool want)
    {
        if (axeWanted == want)
            return;

        axeWanted = want;
        axeFrom = AxePresent;
        axeTo = want ? 1f : 0f;
        axeDur = want ? 0.42f : 0.24f;
        axeClock = 0f;
    }

    void TickHands(float dt)
    {
        if (gunClock >= 0f)
        {
            gunClock += dt;
            float along = Mathf.Clamp01(gunClock / Mathf.Max(0.05f, gunDur));
            float eased = Mathf.SmoothStep(0f, 1f, along);
            GunPresent = Mathf.Lerp(gunFrom, gunTo, eased);
            if (along >= 1f)
            {
                gunClock = -1f;
                GunPresent = gunTo;
                if (gunHolster)
                    FinishHolster();
            }
        }

        if (axeClock >= 0f)
        {
            axeClock += dt;
            float along = Mathf.Clamp01(axeClock / Mathf.Max(0.05f, axeDur));
            float eased = 1f - Mathf.Pow(1f - along, 3f);
            AxePresent = Mathf.Lerp(axeFrom, axeTo, eased);
            if (along >= 1f)
            {
                axeClock = -1f;
                AxePresent = axeTo;
            }
        }
    }

    void DrawBlends(out float place, out float level)
    {
        float present = Mathf.Clamp01(GunPresent);
        float rise = 1f - Mathf.Pow(1f - present, 3f);
        if (active != null && active.id == HuntWeapon.Sniper)
        {
            place = 1f - Mathf.Pow(1f - Mathf.Clamp01(present / 0.48f), 2f);
            level = rise;
            return;
        }

        place = rise;
        level = rise;
    }

    void DrawHip(out Vector3 pos, out Quaternion rot)
    {
        if (active != null && active.id == HuntWeapon.Shotgun)
        {
            pos = new Vector3(0.28f, -0.62f, -0.06f);
            rot = Quaternion.Euler(72f, 46f, 26f);
            return;
        }

        if (active != null && active.id == HuntWeapon.Sniper)
        {
            pos = new Vector3(0.05f, -0.22f, -0.2f);
            rot = Quaternion.Euler(62f, 8f, -6f);
            return;
        }

        pos = new Vector3(0.12f, -0.52f, 0.02f);
        rot = Quaternion.Euler(76f, 14f, 8f);
    }

    /// <summary>Draws or holsters the first gun on the hotbar.</summary>
    public void Toggle()
    {
        if (Inventory.Instance != null)
        {
            Inventory.Instance.SelectHotbar(equipped ? -1 : 0, true);
            return;
        }

        Equip(equipped ? HuntWeapon.None : HuntWeapon.Pistol);
    }

    /// <summary>
    /// World position of the muzzle of the gun the player sees. Returns false if no gun is out.
    /// </summary>
    public bool TryMuzzle(out Vector3 world)
    {
        Transform gun = CameraViewSwitcher.Instance != null && CameraViewSwitcher.Instance.IsFirstPerson
            ? viewGun
            : handGun;
        if (gun == null || active == null)
        {
            world = gun != null ? gun.position : transform.position;
            return gun != null;
        }

        world = gun.TransformPoint(active.muzzle);
        return true;
    }

    /// <summary>
    /// Fires the equipped gun if it is drawn, loaded and not reloading. Handles recoil, sound, tracers,
    /// hits and the empty click.
    /// </summary>
    public void TryFire()
    {
        if (!DeerChallenge.AllowFire())
            return;
        if (GunPresent < 0.84f)
            return;
        if (!equipped || reloading || gunHolster)
            return;
        if (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead)
            return;
        if (fireTime >= 0f && fireTime < RefireLock())
            return;

        if (shells <= 0)
        {
            if (active == null || active.reserve <= 0)
            {
                if (Inventory.Instance != null)
                    Inventory.Instance.ShowNotice("Out of cartridges. The gun shop in the castle sells them.");
                return;
            }

            StartReload();
            return;
        }

        fireTime = 0f;
        recoilAtTrigger = Mathf.Max(recoil, 0.22f);
        recoil = recoilAtTrigger;
        kickScale = WeaponKick() * Mathf.Sqrt(ShotPower(active?.id ?? HuntWeapon.Shotgun));
        rollSign = Random.value < 0.5f ? -1f : 1f;
        DeerChallenge.CountShot();
        HuntFeedback.ShotFired();
        shells--;
        if (active != null)
            active.ammo = shells;
        if (active == null || active.id == HuntWeapon.Shotgun)
            HuntCampBoard.RegisterShotgunBlast();
        WildlifeAlarm.NotifyShot(PlayerView.Position());
        Flash();
        GameAudio.Gunshot(active != null ? active.id : HuntWeapon.Shotgun);
        FirePellets();
        // The HUD weapon panel shows the rounds left, so only the empty gun needs a word.
        if (Inventory.Instance != null && shells <= 0)
            Inventory.Instance.ShowNotice(ShotLine());

        if (shells <= 0 && active != null && active.reserve > 0)
            StartReload();
        else if (shells <= 0 && Inventory.Instance != null)
            Inventory.Instance.ShowNotice("Out of cartridges. The gun shop in the castle sells them.");
    }

    void StartReload()
    {
        if (reloading || active == null || active.reserve <= 0 || shells >= active.magSize) return;
        GameAudio.Reload();
        recoil = fireTime >= 0f && fireTime < 0.06f ? 1f : 0f;
        reloading = true;
        reloadRounds = Mathf.Min(active.magSize - shells, active.reserve);
        reloadClicks = 0;
        fireTime = 0f;
        aimHeld = false;
    }

    void FirePellets()
    {
        GetAim(out Vector3 origin, out Vector3 forward, out Vector3 up, out Vector3 right);
        if (BallisticsGun.Current == null)
            return;

        float spread = aimHeld ? spreadAngle * 0.28f : spreadAngle;
        BallisticsGun.Current.Fire(origin, forward, up, right, spread, range, pellets, transform, ShotPower(active?.id ?? HuntWeapon.Shotgun));
    }

    void GetAim(out Vector3 origin, out Vector3 forward, out Vector3 up, out Vector3 right)
    {
        Camera cam = Camera.main;
        if (PlayerView.IsFirstPerson() && cam != null)
        {
            origin = cam.transform.position;
            forward = cam.transform.forward;
            up = cam.transform.up;
            right = cam.transform.right;
            return;
        }

        origin = PlayerView.AimOrigin();
        forward = PlayerView.AimDirection();
        right = Vector3.Cross(Vector3.up, forward);
        if (right.sqrMagnitude < 0.0001f)
            right = Vector3.right;
        right.Normalize();
        up = Vector3.Cross(forward, right).normalized;
    }

    void PoseFirstPerson()
    {
        if (viewGun == null)
            return;

        // Sight heights are measured on the normalized view meshes, in gun-local space.
        Vector3 sight = new Vector3(0f, 0.064f, 0f);
        float eyeDistance = 0.54f;
        switch (active.id)
        {
            case HuntWeapon.Rifle: sight = new Vector3(0.0011f, 0.082f, 0f); break;
            case HuntWeapon.SMG: sight.y = 0.083f; break;
            case HuntWeapon.Pistol: sight.y = 0.063f; eyeDistance = 0.62f; break;
            case HuntWeapon.Sniper: sight.y = 0.106f; eyeDistance = 0.45f; break;
        }
        Vector3 aligned = Vector3.forward * eyeDistance - sight * (active.scale * ViewGunScale);
        // Center the optic before the overlay takes over and magnification begins.
        float alignment = active.scope ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(mount / ScopeEntry)) : mount;
        Vector3 pos = Vector3.Lerp(ViewReadyPos, aligned, alignment);
        Quaternion rot = Quaternion.Slerp(ViewReadyRot, Quaternion.identity, alignment);
        var body = PlayerBodyAnimation.Instance;
        if (body != null)
        {
            float weight = WalkingCarry * Mathf.Lerp(1f, 1.45f, Mathf.Clamp01(body.GroundGait - 1f));
            float sway = Mathf.Sin(body.StridePhase) * weight;
            float rise = Mathf.Cos(2f * body.StridePhase) * weight;
            pos += new Vector3(0.014f * sway, 0.008f * rise, -0.018f * weight);
            rot *= Quaternion.Euler(3f * weight - 0.8f * rise, -1.2f * sway, -1.6f * sway);
        }
        float kick = recoil * kickScale;
        bool shotgun = active != null && active.id == HuntWeapon.Shotgun;
        // The stock travels back first; muzzle lift lingers as the hands settle.
        pos += new Vector3(0.009f * rollSign, 0.018f, -0.115f) * (kick * recoil);
        pos += new Vector3(0f, -0.02f, -0.09f) * follow;
        rot = Quaternion.Euler(-14f * kick, 1.4f * rollSign * kick, -2f * rollSign * kick) * rot;
        DrawBlends(out float place, out float level);
        DrawHip(out Vector3 hipPos, out Quaternion hipRot);
        float plant = Mathf.Sin(Mathf.Clamp01((GunPresent - 0.75f) / 0.25f) * Mathf.PI);
        pos = Vector3.Lerp(pos + hipPos, pos, place);
        pos.y += plant * 0.025f;
        rot = Quaternion.Slerp(hipRot * rot, rot, level);
        rot = Quaternion.Euler(-8f * plant, 0f, 4f * plant) * rot;
        if (reloading)
        {
            float tilt = ReloadPose01(Reload01);
            pos += new Vector3(-0.055f, 0.145f, 0.035f) * tilt;
            rot *= Quaternion.Euler(-9f * tilt, -15f * tilt, (shotgun ? -42f : -27f) * tilt);
        }
        viewGun.localPosition = pos;
        viewGun.localRotation = rot;
        WeaponHold.SetWorldScale(viewGun, (active != null ? active.scale : 1f) * ViewGunScale);

        if (cam != null)
        {
            Camera fp = cam.GetComponent<Camera>();
            if (fp != null)
                fp.nearClipPlane = 0.02f;
        }
    }

    /// <summary>Where the third-person gun is held, relative to the body.</summary>
    public Vector3 ThirdPersonAnchor { get; private set; }

    /// <summary>
    /// World positions for the right hand (grip) and left hand (fore-end), including the reload motion.
    /// </summary>
    public void GetGripTargets(out Vector3 rightTarget, out Vector3 leftTarget)
    {
        rightTarget = handGun.TransformPoint(rightGripLocal);
        leftTarget = leftGrip != null
            ? leftGrip.position
            : handGun.TransformPoint(new Vector3(0f, 0.03f, 0.28f));
        if (reloading && active != null)
        {
            leftTarget = active.handReload.SupportContact(leftTarget, Reload01);
        }
    }

    void PoseInHand()
    {
        if (handGun == null)
            return;

        WeaponHold hold = WeaponHold.Instance;
        if (hold == null)
            return;

        if (handGun.parent != transform) handGun.SetParent(transform, true);

        Vector3 up = transform.up;
        Vector3 right = transform.right;
        Vector3 fwd = transform.forward;
        Vector3 aim = PlayerView.AimDirection();
        if (aim.sqrMagnitude < 0.0001f)
            aim = fwd;
        aim.Normalize();

        Vector3 lowBarrel = (fwd * 0.78f - up * 0.42f + right * 0.05f).normalized;
        // Let the prop settle across the chest as the character starts moving.
        float carry = WalkingCarry;
        bool pistol = active != null && active.id == HuntWeapon.Pistol;
        lowBarrel = Vector3.Slerp(lowBarrel,
            (fwd - up * 0.60f - right * (pistol ? 0.18f : 0.58f)).normalized, carry);
        Vector3 barrel = Vector3.Slerp(lowBarrel, aim, mount).normalized;
        float kick = recoil * kickScale;
        bool shotgun = active != null && active.id == HuntWeapon.Shotgun;
        float open = shotgun ? breakOpen : 0f;
        float bolt = shotgun ? 0f : breakOpen;
        barrel = Quaternion.AngleAxis(-16f * kick + 22f * bolt - 18f * open, right) * barrel;
        if (open > 0.001f)
            barrel = Quaternion.AngleAxis(16f * open, up) * barrel;
        DrawBlends(out float place, out float level);
        // The visible humanoid carries the model around the shoulder. Give it the
        // normal hand pose as its endpoint instead of also drawing from the hip.
        if (usesBackpackPose) place = level = 1f;
        Vector3 hip = shotgun
            ? (right * 0.62f - up * 0.7f + fwd * 0.12f).normalized
            : (active != null && active.id == HuntWeapon.Sniper
                ? (fwd * 0.25f - up * 0.72f + right * 0.18f).normalized
                : (fwd * 0.16f - up * 0.92f + right * 0.22f).normalized);
        barrel = Vector3.Slerp(hip, barrel, level).normalized;
        Vector3 side = Vector3.Cross(up, barrel);
        if (side.sqrMagnitude < 0.0001f)
            side = right;
        Vector3 rolledUp = Vector3.Cross(barrel, side).normalized;
        Vector3 gunUp = Vector3.Slerp(up, rolledUp, 0.2f + 0.8f * mount);
        Quaternion rot = Quaternion.LookRotation(barrel, gunUp);
        float reloadPose = reloading ? ReloadPose01(Reload01) : 0f;
        rot *= Quaternion.Euler(-12f * reloadPose, -15f * reloadPose, -30f * reloadPose);

        Transform shoulder = hold.ShoulderAnchor();
        ThirdPersonAnchor = hold.RightArm != null ? hold.RightArm.position : shoulder.position;
        Vector3 pocket = ThirdPersonAnchor - right * 0.055f - up * 0.055f;
        Vector3 lowButt = pocket + fwd * 0.045f - up * (0.075f + 0.045f * carry);
        Vector3 aimButt = pocket + aim * 0.02f + up * 0.015f;
        Vector3 butt = Vector3.Lerp(lowButt, aimButt, mount);
        butt = Vector3.Lerp(pocket - up * 0.42f + right * 0.12f, butt, place);
        butt += up * (0.06f * kick) - barrel * (0.1f * kick + 0.05f * follow);
        // A pistol is held out at arm's length, not shouldered like a long gun.
        if (pistol)
            butt += barrel * Mathf.Lerp(0.22f, 0.42f, mount) - up * 0.06f;

        handGun.SetPositionAndRotation(butt - rot * (active != null ? active.stock : Vector3.zero), rot);
        WeaponHold.SetWorldScale(handGun, active != null ? active.scale : 1f);

        GetGripTargets(out Vector3 rightHandTarget, out Vector3 leftHandTarget);
        hold.HandsOnWeapon(rightHandTarget, leftHandTarget, barrel);
    }

    /// <summary>
    /// Reload pose weight from reload progress: eases in over the first 18% and out over the last 18%.
    /// </summary>
    public static float ReloadPose01(float progress) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.18f, progress))
        * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.82f, 1f, progress)));

    void BuildGuns()
    {
        if (built != null)
            return;

        built = new Rig[WeaponVisual.Count];
        MakeRig(HuntWeapon.Pistol, 6, 1, 1.3f, 70f, 0.92f, false, WeaponVisual.DisplayName(HuntWeapon.Pistol), false, 0.2f);
        MakeRig(HuntWeapon.Shotgun, 6, 18, 9f, 110f, 0.90f, false, WeaponVisual.DisplayName(HuntWeapon.Shotgun), false, 0.62f);
        MakeRig(HuntWeapon.SMG, 30, 1, 2.1f, 110f, 0.90f, false, WeaponVisual.DisplayName(HuntWeapon.SMG), true, 0.075f);
        MakeRig(HuntWeapon.Rifle, 30, 1, 0.75f, 260f, 0.86f, false, WeaponVisual.DisplayName(HuntWeapon.Rifle), true, 0.115f);
        MakeRig(HuntWeapon.Scout, 10, 1, 0.72f, 210f, 0.79f, false, "Scout rifle", false, 0.32f);
        MakeRig(HuntWeapon.Brush, 6, 1, 0.72f, 145f, 0.79f, false, "Brush rifle", false, 0.48f);
        MakeRig(HuntWeapon.PatrolCarbine, 20, 1, 0.72f, 180f, 0.79f, false, "Patrol carbine", false, 0.22f);
        MakeRig(HuntWeapon.Alpine, 4, 1, 0.12f, 480f, 0.23f, true, "Alpine sniper", false, 0.82f);
        MakeRig(HuntWeapon.Sentinel, 7, 1, 0.12f, 410f, 0.23f, true, "Sentinel sniper", false, 0.62f);
        MakeRig(HuntWeapon.Ridge, 3, 1, 0.12f, 600f, 0.23f, true, "Ridgeline sniper", false, 1.05f);
        MakeRig(HuntWeapon.Carbine, 12, 1, 0.8f, 190f, 0.82f, false, "Trail carbine", false, 0.26f);
        MakeRig(HuntWeapon.SportingRifle, 8, 1, 0.24f, 320f, 0.35f, true, "Sporting rifle", false, 0.68f);
        MakeRig(HuntWeapon.Sniper, 5, 1, 0.04f, 550f, 0.15f, true, WeaponVisual.DisplayName(HuntWeapon.Sniper), false, 0.95f);
        SetAllHidden();
    }

    void MakeRig(HuntWeapon id, int mag, int pelletCount, float spread, float gunRange, float zoom, bool scope, string label, bool auto, float cycle)
    {
        Rig rig = new Rig
        {
            id = id,
            auto = auto,
            cycle = cycle,
            magSize = mag,
            ammo = mag,
            pelletCount = pelletCount,
            spread = spread,
            gunRange = gunRange,
            zoom = zoom,
            scope = scope,
            label = label
        };

        WeaponModel hand = WeaponVisual.Build(id, transform);
        rig.hand = hand.root.transform;
        rig.stock = hand.stock;
        rig.muzzle = hand.muzzle;
        rig.rightGrip = hand.rightGrip;
        rig.scale = hand.scale;
        rig.leftGrip = new GameObject("LeftGrip").transform;
        rig.leftGrip.SetParent(rig.hand, false);
        rig.leftGrip.localPosition = hand.leftGrip;

        if (cam != null)
        {
            WeaponModel view = WeaponVisual.Build(id, cam);
            rig.view = view.root.transform;
            rig.viewLeftGrip = new GameObject("Support grip").transform;
            rig.viewLeftGrip.SetParent(rig.view, false);
            rig.viewLeftGrip.localPosition = view.leftGrip;
            rig.stock = view.stock;
            rig.muzzle = view.muzzle;
            rig.rightGrip = view.rightGrip;
            rig.scale = view.scale;
        }

        built[(int)id] = rig;
        rig.handReload = rig.hand.gameObject.AddComponent<GunReloadVisual>();
        rig.handReload.Build(id, rig.leftGrip);
        if (rig.view != null)
        {
            rig.viewReload = rig.view.gameObject.AddComponent<GunReloadVisual>();
            rig.viewReload.Build(id, rig.viewLeftGrip);
        }
        RefreshSkin(id);
    }

    /// <summary>Re-applies the chosen skin to a gun's models after it changes in the inventory.</summary>
    public void RefreshSkin(HuntWeapon weapon)
    {
        Rig rig = RigFor(weapon);
        if (rig == null) return;
        int skin = Inventory.Instance != null ? Inventory.Instance.SelectedSkin(weapon) : 0;
        ApplySkin(rig.hand, skin);
        ApplySkin(rig.view, skin);
    }

    static void ApplySkin(Transform model, int skin)
    {
        if (model == null) return;
        GunSkinVisual visual = model.GetComponent<GunSkinVisual>();
        if (visual == null) visual = model.gameObject.AddComponent<GunSkinVisual>();
        visual.Apply(skin);
    }

    void SetAllHidden()
    {
        if (built == null)
            return;

        for (int i = 0; i < built.Length; i++)
        {
            if (built[i] == null)
                continue;
            SetGunVisible(built[i].view, false);
            SetGunVisible(built[i].hand, false);
            built[i].onPack = false;
        }
    }

    // Use the same third-person model in the hands and on the pack so its skin
    // and moving parts follow it all the way through the handoff.
    public void PoseBackpackGuns(Inventory bag, Vector3 chest, Quaternion torso)
    {
        if (built == null || bag == null) return;
        usesBackpackPose = true;
        bool visible = CameraViewSwitcher.Instance == null || !CameraViewSwitcher.Instance.IsFirstPerson;
        int lane = 0;
        for (int i = 0; i < Inventory.HotbarSize; i++)
        {
            Rig rig = RigFor(bag.HotbarGun(i));
            if (rig == null) continue;
            rig.rackLane = lane++;
        }
        for (int i = 1; i < built.Length; i++)
        {
            Rig rig = built[i];
            if (rig == null) continue;
            bool stowed = visible && rig != active && bag.HotbarKeyFor(rig.id) > 0;
            if (gunHolster && active != null && rig.rackLane == active.rackLane) stowed = false;
            if (rig.packStrap != null) rig.packStrap.enabled = stowed;
            if (rig != active && (stowed != rig.onPack || stowed != rig.hand.gameObject.activeSelf))
                SetGunVisible(rig.hand, stowed);
            rig.onPack = stowed;
            if (!stowed && !(visible && rig == active && gunClock >= 0f && rig.hand.gameObject.activeSelf)) continue;

            // Outside lanes angle away from the head. The middle gun lies flat against the pack.
            float side = rig.rackLane == 0 ? 1f : rig.rackLane == 1 ? -1f : 0f;
            Vector3 barrel = new Vector3(side * 0.19f, 1f, 0.04f);
            Quaternion rackRotation = torso * Quaternion.LookRotation(barrel, Vector3.back);
            Vector3 center = chest + torso * new Vector3(side * 0.205f, -0.12f, side == 0f ? -0.37f : -0.29f);
            Vector3 localCenter = (rig.stock + rig.muzzle) * (0.5f * rig.scale);
            Vector3 rackPosition = center - rackRotation * localCenter;
            if (stowed)
            {
                rig.hand.SetPositionAndRotation(rackPosition, rackRotation);
                WeaponHold.SetWorldScale(rig.hand, rig.scale);
                FitPackStrap(rig, center, torso, side);
                continue;
            }
            float transfer = PackTransfer;
            float arc = Mathf.Sin(Mathf.PI * transfer);
            Vector3 clearance = torso * new Vector3((side < 0f ? -1f : 1f) * 0.32f, 0.28f, 0.04f);
            rig.hand.SetPositionAndRotation(Vector3.Lerp(rig.hand.position, rackPosition, transfer) + clearance * arc,
                Quaternion.Slerp(rig.hand.rotation, rackRotation, transfer));
        }
    }

    /// <summary>Progress of moving a gun between the backpack and the hands, or 0 when not moving.</summary>
    public float PackTransfer => gunClock >= 0f && active != null
        ? 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.18f, 1f, GunPresent)) : 0f;
    /// <summary>True if the active gun is racked on the left side of the backpack.</summary>
    public bool LeftPackLane => active != null && active.rackLane == 1;

    void FitPackStrap(Rig rig, Vector3 center, Quaternion torso, float side)
    {
        if (rig.packStrap == null)
        {
            var strap = new GameObject("Backpack equipment strap");
            strap.layer = rig.hand.gameObject.layer;
            strap.transform.SetParent(transform, false);
            rig.packStrap = strap.AddComponent<LineRenderer>();
            rig.packStrap.sharedMaterial = MeshForge.Lit("Pack webbing", new Color(0.18f, 0.16f, 0.12f), 0.12f);
            rig.packStrap.startWidth = rig.packStrap.endWidth = 0.029f;
            rig.packStrap.numCornerVertices = 2;
            rig.packStrap.positionCount = 4;
        }
        // The ends disappear into the canvas on either side of the model.
        Vector3 across = torso * Vector3.right;
        Vector3 back = torso * Vector3.back;
        center += torso * Vector3.down * (rig.id == HuntWeapon.Pistol ? 0.015f : 0.075f);
        rig.packStrap.SetPosition(0, center - across * 0.07f - back * 0.085f - across * (side * 0.025f));
        rig.packStrap.SetPosition(1, center - across * 0.045f + back * 0.045f);
        rig.packStrap.SetPosition(2, center + across * 0.045f + back * 0.045f);
        rig.packStrap.SetPosition(3, center + across * 0.07f - back * 0.085f - across * (side * 0.025f));
    }

    string ShotLine()
    {
        string name = active != null ? active.label : "Shot";
        if (shells > 0)
            return name + ". " + shells + " left.";
        return name + ". Reloading.";
    }

    void OnGUI()
    {
        bool firstPerson = CameraViewSwitcher.Instance == null || CameraViewSwitcher.Instance.IsFirstPerson;
        if (!equipped || reloading || gunHolster || !firstPerson || active == null || !active.scope || mount < 0.65f || Inventory.IsOpen)
            return;

        EnsureScopeMask();
        float alpha = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.65f, ScopeEntry, mount));
        float side = Mathf.Min(Screen.width, Screen.height) * 0.96f;
        float x = (Screen.width - side) * 0.5f;
        float y = (Screen.height - side) * 0.5f;
        Color prev = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, alpha);
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, y), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(0f, y + side, Screen.width, Screen.height - (y + side)), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(0f, y, x, side), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(x + side, y, Screen.width - (x + side), side), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(x, y, side, side), scopeMask);

        DrawReticle(alpha, side * 0.46f);
        GUI.color = prev;
    }

    /// <summary>
    /// A hunting scope reticle: thin crosshairs through the centre, heavy outer posts, mil-dots for
    /// judging range, holdover marks for long shots, and an illuminated centre dot.
    /// </summary>
    static void DrawReticle(float alpha, float radius)
    {
        float cx = Screen.width * 0.5f;
        float cy = Screen.height * 0.5f;
        float u = Mathf.Max(1f, Screen.height / 900f); // line weight scales with resolution
        Texture2D w = Texture2D.whiteTexture;
        float post = radius * 0.42f;   // where the heavy posts stop, toward the centre

        // Thin crosshairs, full width.
        GUI.color = new Color(0.03f, 0.03f, 0.03f, alpha);
        GUI.DrawTexture(new Rect(cx - radius, cy - 0.5f * u, radius * 2f, u), w);
        GUI.DrawTexture(new Rect(cx - 0.5f * u, cy - radius, u, radius * 2f), w);

        // Heavy posts from the edge inward (left, right, bottom; the top stays thin).
        float t = 5f * u;
        GUI.DrawTexture(new Rect(cx - radius, cy - t * 0.5f, radius - post, t), w);
        GUI.DrawTexture(new Rect(cx + post, cy - t * 0.5f, radius - post, t), w);
        GUI.DrawTexture(new Rect(cx - t * 0.5f, cy + post, t, radius - post), w);

        // Mil-dots along both axes inside the posts.
        float step = post / 5f;
        float dot = 3.5f * u;
        for (int i = 1; i <= 4; i++)
        {
            float d = step * i;
            GUI.DrawTexture(new Rect(cx + d - dot * 0.5f, cy - dot * 0.5f, dot, dot), w);
            GUI.DrawTexture(new Rect(cx - d - dot * 0.5f, cy - dot * 0.5f, dot, dot), w);
            GUI.DrawTexture(new Rect(cx - dot * 0.5f, cy - d - dot * 0.5f, dot, dot), w);
        }

        // Holdover marks below the centre for 200, 300 and 400 m shots.
        for (int i = 1; i <= 3; i++)
        {
            float y = cy + step * i;
            float half = step * (0.55f - i * 0.1f);
            GUI.DrawTexture(new Rect(cx - half, y - 0.5f * u, half * 2f, u * 1.5f), w);
        }

        // Illuminated centre dot with a soft glow.
        GUI.color = new Color(1f, 0.22f, 0.12f, 0.35f * alpha);
        float glow = 9f * u;
        GUI.DrawTexture(new Rect(cx - glow * 0.5f, cy - glow * 0.5f, glow, glow), w);
        GUI.color = new Color(1f, 0.3f, 0.18f, alpha);
        float core = 4f * u;
        GUI.DrawTexture(new Rect(cx - core * 0.5f, cy - core * 0.5f, core, core), w);
    }

    void EnsureScopeMask()
    {
        if (scopeMask != null)
            return;

        const int n = 256;
        scopeMask = new Texture2D(n, n, TextureFormat.RGBA32, false);
        scopeMask.wrapMode = TextureWrapMode.Clamp;
        Color[] pixels = new Color[n * n];
        Vector2 center = new Vector2(n * 0.5f, n * 0.5f);
        float radius = n * 0.46f;
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float dist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                float edge = Mathf.InverseLerp(radius - 2f, radius + 10f, dist);
                pixels[y * n + x] = new Color(0f, 0f, 0f, edge);
            }
        }

        scopeMask.SetPixels(pixels);
        scopeMask.Apply();
    }

    void ClearLeftoverGuns()
    {
        ClearNamedGuns(transform);
        if (cam != null && !cam.IsChildOf(transform))
            ClearNamedGuns(cam);
    }

    static void ClearNamedGuns(Transform root)
    {
        if (root == null)
            return;

        Transform[] kids = root.GetComponentsInChildren<Transform>(true);
        for (int i = kids.Length - 1; i >= 0; i--)
        {
            if (kids[i] == null)
                continue;
            string name = kids[i].name;
            if (name == ShotgunVisual.RootName || name == "Rifle" || name == "Sniper")
                Destroy(kids[i].gameObject);
        }
    }

    void Flash()
    {
        Transform gun = CameraViewSwitcher.Instance != null && CameraViewSwitcher.Instance.IsFirstPerson
            ? viewGun
            : handGun;
        if (gun == null)
            return;

        if (muzzleEffect == null)
        {
            var effect = new GameObject("Shot flash and smoke");
            effect.transform.SetParent(transform, false);
            muzzleEffect = effect.AddComponent<MuzzleEffect>();
        }
        Vector3 muzzle = gun.TransformPoint(active != null ? active.muzzle : ShotgunVisual.MuzzleLocal);
        muzzleEffect.Play(muzzle, gun.forward);
    }

    void SetVisible(bool on)
    {
        SetGunVisible(viewGun, on);
        SetGunVisible(handGun, on);
    }

    static void SetGunVisible(Transform gun, bool on)
    {
        if (gun == null)
            return;

        gun.gameObject.SetActive(on);
        if (!on)
            return;

        Renderer[] renderers = gun.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null)
                renderers[i].enabled = true;
        }
    }

}
