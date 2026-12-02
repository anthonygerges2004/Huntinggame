using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// First-person and third-person movement for the hunter: walking, sprinting with stamina, crouching,
/// jumping, swimming, mouse look and riding input. Also publishes the player's gait and noise so animals
/// can hear the hunter.
/// </summary>
[DefaultExecutionOrder(-50)]
public class PlayerMove : MonoBehaviour
{
    public const float WalkSpeed = 2f;
    public const float RunSpeed = 6f;
    public float speed = WalkSpeed;
    public float runSpeed = RunSpeed;
    public float crouchSpeed = 0.8f;
    public float jumpHeight = 1.4f;
    public float mouseSensitivity = 0.15f;
    public float gravity = -20f;
    public float swimSpeed = 3f;
    public float swimVerticalSpeed = 2f;
    public float sprintMultiplier = 2.2f;
    public float sprintDurationSeconds = 10f;
    public float sprintRechargeSeconds = 15f;

    public static bool IsCrouching;
    public static bool IsMoving;
    public static bool IsSprinting;
    /// <summary>
    /// True while sprinting on foot or galloping on a horse. Used by animal hearing and by weapon sway.
    /// </summary>
    public static bool IsMovingFast => IsSprinting || (RideableHorse.Mounted != null && RideableHorse.Mounted.GallopBlend > 0.5f);
    public static bool Frozen;
    /// <summary>Sprint stamina from 0 (exhausted) to 1 (full).</summary>
    public static float Stamina01 { get; private set; } = 1f;
    /// <summary>
    /// How loud the ground underfoot is (grass is quieter than rock); 1 is normal. Scales footstep noise
    /// for animal hearing.
    /// </summary>
    public static float SurfaceNoise { get; private set; } = 1f;

    /// <summary>
    /// Publishes the current gait. Called by the player each frame and by the horse while riding, so
    /// animals and animations read one shared state.
    /// </summary>
    public static void SetGait(bool moving, bool sprinting, bool crouching, float surfaceNoise)
    {
        IsMoving = moving;
        IsSprinting = sprinting;
        IsCrouching = crouching;
        SurfaceNoise = surfaceNoise < 0.05f ? 0.05f : surfaceNoise;
    }

    /// <summary>Current up/down look angle of the camera, in degrees.</summary>
    public float LookPitch => xRotation;

    CharacterController controller;
    Transform cam;
    CameraViewSwitcher views;
    float xRotation;
    float verticalSpeed;
    float sprintRemaining;
    float surfaceTimer;
    float fallSpeed;
    bool wasSwimming;
    bool diveKeyHeldOnExit;

    /// <summary>True while the hunter is in deep water. Hands are free: tools go on the pack.</summary>
    public static bool Swimming { get; private set; }

    static void SetSwimming(bool swimming)
    {
        if (Swimming == swimming)
            return;
        Swimming = swimming;
        // Guns, axe and rod go onto the pack in the water and come back on land.
        if (Inventory.Instance != null)
            Inventory.Instance.ApplySelectedWeapon(false);
    }

    void Start()
    {
        controller = GetComponent<CharacterController>();
        views = GetComponent<CameraViewSwitcher>();
        if (GetComponent<PlayerBodyAnimation>() == null)
            gameObject.AddComponent<PlayerBodyAnimation>();
        if (GetComponent<PlayerHunterLook>() == null)
            gameObject.AddComponent<PlayerHunterLook>();
        if (GetComponent<WeaponHold>() == null)
            gameObject.AddComponent<WeaponHold>();
        if (GetComponent<PlayerShotgun>() == null)
            gameObject.AddComponent<PlayerShotgun>();
        RideableHorse.EnsureOnLivestock();
        if (GetComponent<PlayerScentTrail>() == null)
            gameObject.AddComponent<PlayerScentTrail>();
        if (GetComponent<ScentWindForecast>() == null)
            gameObject.AddComponent<ScentWindForecast>();
        cam = GetComponentInChildren<Camera>().transform;
        sprintRemaining = sprintDurationSeconds;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        Vector3 grounded = WorldGround.Snap(transform.position);
        grounded.y += 1f;
        controller.enabled = false;
        transform.position = grounded;
        controller.enabled = true;
    }

    void Update()
    {
        VillageReputation.Tick(transform.position);
        RefreshSurface();

        if (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead)
        {
            SetNoise(false, false);
            return;
        }

        if (Keyboard.current == null || Mouse.current == null)
        {
            SetNoise(false, false);
            return;
        }

        if (Inventory.IsOpen)
        {
            UpdateSprint(false);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            IsCrouching = false;
            SetNoise(false, false);
            return;
        }

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        if (RideableHorse.IsRiding || (!InventoryWorldDrop.WoodInReach && !MountainHermit.TryTalk()))
            RideableHorse.TryHandleMountKey(this);

        float lookScale = PlayerShotgun.ViewFovScale(views == null || views.IsFirstPerson);
        Vector2 look = CampfireBuild.Busy ? Vector2.zero :
            Mouse.current.delta.ReadValue() * mouseSensitivity * lookScale * GameSettings.Sensitivity;
        if (GameSettings.InvertY)
            look.y = -look.y;
        Transform yawRoot = RideableHorse.Mounted != null ? RideableHorse.Mounted.transform : transform;
        if (RideableHorse.Mounted == null || !RideableHorse.Mounted.IsMounting)
            yawRoot.Rotate(0f, look.x, 0f);

        bool firstPerson = views == null || views.IsFirstPerson;
        xRotation -= look.y;
        xRotation = Mathf.Clamp(xRotation, views != null ? views.MinLookPitch : -85f,
            views != null ? views.MaxLookPitch : 85f);
        Vector2 sway = ScopeSteady.Tick(Time.deltaTime, firstPerson, Keyboard.current.leftShiftKey.isPressed);
        if (firstPerson && cam != null)
            cam.localRotation = Quaternion.Euler(
                xRotation + sway.x - PlayerShotgun.ViewKick,
                sway.y,
                PlayerShotgun.ViewRoll);

        if (Frozen || CarcassBackCarry.IsHandling)
        {
            UpdateSprint(false);
            IsCrouching = false;
            SetNoise(false, false);
            return;
        }

        if (RideableHorse.Mounted != null)
        {
            IsCrouching = false;
            bool galloping = !PlayerShotgun.IsAiming && Keyboard.current.leftShiftKey.isPressed;
            Vector2 rideInput = Vector2.zero;
            if (Keyboard.current.aKey.isPressed) rideInput.x -= 1f;
            if (Keyboard.current.dKey.isPressed) rideInput.x += 1f;
            if (Keyboard.current.sKey.isPressed) rideInput.y -= 1f;
            if (Keyboard.current.wKey.isPressed) rideInput.y += 1f;
            UpdateSprint(false);
            RideableHorse.Mounted.Drive(rideInput, galloping, Time.deltaTime);
            return;
        }

        if (!Keyboard.current.leftCtrlKey.isPressed) diveKeyHeldOnExit = false;
        IsCrouching = !wasSwimming && !diveKeyHeldOnExit && Keyboard.current.leftCtrlKey.isPressed;
        // A heavy carcass load rules out sprinting.
        bool carrying = CarcassBackCarry.IsCarrying;
        bool running = !IsCrouching && !PlayerShotgun.IsAiming && !Inventory.TooHeavyToSprint && Keyboard.current.leftShiftKey.isPressed;

        Vector2 moveInput = Vector2.zero;
        if (Keyboard.current.aKey.isPressed) moveInput.x -= 1f;
        if (Keyboard.current.dKey.isPressed) moveInput.x += 1f;
        if (Keyboard.current.sKey.isPressed) moveInput.y -= 1f;
        if (Keyboard.current.wKey.isPressed) moveInput.y += 1f;

        Vector3 move = transform.right * moveInput.x + transform.forward * moveInput.y;
        if (move.sqrMagnitude > 1f)
            move.Normalize();

        bool isSwimming = WaterBodies.TryGetSwim(transform.position, out float surface, out Vector3 current);
        if (isSwimming)
        {
            UpdateSprint(false);
            SetNoise(false, false);
            fallSpeed = 0f; // water breaks the fall
            wasSwimming = true;
            SetSwimming(true);
            Swim(move, surface, current);
            return;
        }

        if (wasSwimming)
        {
            wasSwimming = false;
            SetSwimming(false);
            diveKeyHeldOnExit = Keyboard.current.leftCtrlKey.isPressed;
            verticalSpeed = Mathf.Min(0f, verticalSpeed);
        }

        if (controller.isGrounded && verticalSpeed < 0f)
            verticalSpeed = -2f;

        if (!carrying && controller.isGrounded && Keyboard.current.spaceKey.wasPressedThisFrame)
            verticalSpeed = Mathf.Sqrt(jumpHeight * -2f * gravity);

        verticalSpeed += gravity * Time.deltaTime;
        verticalSpeed = Mathf.Max(verticalSpeed, -30f);

        bool sprinting = running && move.sqrMagnitude > 0.0001f && sprintRemaining > 0f;
        UpdateSprint(sprinting);
        SetNoise(move.sqrMagnitude > 0.0001f, sprinting);

        float currentSpeed = IsCrouching ? crouchSpeed : (sprinting ? runSpeed : speed);
        if (sprinting && carrying)
            currentSpeed = Mathf.Lerp(speed, runSpeed, 0.5f);
        currentSpeed *= Mathf.Lerp(1f, 0.55f, PlayerShotgun.Mount);
        if (HuntingGame.Survival.SurvivalStats.Current != null)
            currentSpeed *= HuntingGame.Survival.SurvivalStats.Current.MoveSpeedMultiplier;
        currentSpeed *= Inventory.CarrySpeedMultiplier;
        Vector3 motion = move * currentSpeed;
        motion.y = verticalSpeed;
        bool wasGrounded = controller.isGrounded;
        controller.Move(motion * Time.deltaTime);
        CheckFall(wasGrounded);
    }

    // Landing hard hurts: anything faster than a ~4-5 m drop does damage.
    void CheckFall(bool wasGrounded)
    {
        if (!controller.isGrounded)
        {
            fallSpeed = Mathf.Min(fallSpeed, verticalSpeed);
            return;
        }

        float impact = -fallSpeed;
        fallSpeed = 0f;
        if (wasGrounded || Time.timeSinceLevelLoad < 6f || PlayerHealth.Instance == null)
            return;

        HuntingGame.Survival.SurvivalStats stats = HuntingGame.Survival.SurvivalStats.Current;
        float safe = stats != null ? stats.Settings.safeFallSpeed : 13f;
        float perUnit = stats != null ? stats.Settings.fallDamagePerMetrePerSecond : 6f;
        if (impact <= safe)
            return;

        float damage = (impact - safe) * perUnit;
        PlayerHealth.Instance.TakeDamage(damage, "Died from a fall");
        if (Inventory.Instance != null && !PlayerHealth.Instance.isDead)
            Inventory.Instance.ShowNotice(damage > 25f ? "That was a bad fall." : "Ouch. Hard landing.");
    }

    void UpdateSprint(bool sprinting)
    {
        if (sprinting)
            sprintRemaining -= Time.deltaTime;
        else
        {
            float recovery = HuntingGame.Survival.SurvivalStats.Current != null
                ? HuntingGame.Survival.SurvivalStats.Current.StaminaRecoveryMultiplier
                : 1f;
            sprintRemaining += Time.deltaTime * recovery * (sprintDurationSeconds / Mathf.Max(0.01f, sprintRechargeSeconds));
        }

        sprintRemaining = Mathf.Clamp(sprintRemaining, 0f, sprintDurationSeconds);
        Stamina01 = sprintRemaining / Mathf.Max(0.01f, sprintDurationSeconds);
    }

    static void SetNoise(bool moving, bool sprinting)
    {
        IsMoving = moving;
        IsSprinting = sprinting;
    }

    void RefreshSurface()
    {
        surfaceTimer -= Time.deltaTime;
        if (surfaceTimer > 0f)
            return;

        surfaceTimer = 0.4f;
        SurfaceNoise = SampleSurface(transform.position) * HuntProgress.FootstepNoise;
    }

    static float SampleSurface(Vector3 position)
    {
        if (WaterBodies.InsideWater(position))
            return 1.65f;

        Terrain terrain = WorldGround.TerrainAt(position);
        if (terrain == null || terrain.terrainData == null)
            return 1f;

        Vector3 origin = terrain.transform.position;
        Vector3 size = terrain.terrainData.size;
        if (size.x < 1f || size.z < 1f || size.y < 0.01f)
            return 1f;

        float nx = Mathf.Clamp01((position.x - origin.x) / size.x);
        float nz = Mathf.Clamp01((position.z - origin.z) / size.z);
        float steep = 1f - terrain.terrainData.GetInterpolatedNormal(nx, nz).y;
        float height = terrain.terrainData.GetInterpolatedHeight(nx, nz) / size.y;
        float rock = Mathf.Clamp01(steep * 2.4f + Mathf.InverseLerp(0.32f, 0.72f, height));
        if (rock > 0.55f)
            return 1.3f;

        float grass = Mathf.Clamp01((1f - rock) * (1.15f - height));
        if (grass > 0.55f)
            return 0.75f;

        return 1f;
    }

    void Swim(Vector3 move, float surface, Vector3 current)
    {
        IsCrouching = false;
        float floatY = surface - 0.35f;
        float y = transform.position.y;

        float up = 0f;
        if (Keyboard.current.spaceKey.isPressed && y < floatY) up += 1f;
        if (Keyboard.current.leftCtrlKey.isPressed) up -= 1f;

        verticalSpeed = up != 0f
            ? up * swimVerticalSpeed
            : Mathf.Clamp((floatY - y) * 2f, -swimVerticalSpeed, swimVerticalSpeed);

        Vector3 motion = move * swimSpeed + current;
        motion.y = verticalSpeed;
        controller.Move(motion * Time.deltaTime);
    }

    void OnGUI()
    {
        if (cam == null || !WaterBodies.Underwater(cam.position))
            return;

        GUI.color = new Color(0.1f, 0.32f, 0.45f, 0.55f);
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = Color.white;
    }
}
