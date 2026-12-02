using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

/// <summary>
/// Switches between first- and third-person cameras, keeps the third-person camera out of walls and hides
/// the body or held tools that would block the first-person view.
/// </summary>
[DefaultExecutionOrder(50)]
public class CameraViewSwitcher : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Camera playerCamera;
    [SerializeField] private Transform eyePoint;
    [SerializeField] private Transform thirdPersonPoint;
    [SerializeField] private Renderer[] bodyRenderers;

    [Header("Settings")]
    [SerializeField] private bool startInFirstPerson = false;
    [SerializeField] private float thirdPersonPitch = 12f;
    [SerializeField] private float cameraPadding = 0.35f;

    [Header("Third Person Follow")]
    [SerializeField] private float followDistance = 4.4f;
    [SerializeField] private float lookHeight = 1.2f;
    [SerializeField] private float minPitch = -20f;
    [SerializeField] private float maxPitch = 50f;
    [SerializeField] private float minDistance = 2.2f;
    [SerializeField] private float maxDistance = 7f;
    [SerializeField] private float zoomSpeed = 0.012f;
    [SerializeField] private float followSmooth = 0.08f;
    [SerializeField, Min(0.01f)] private float collisionRadius = 0.18f;
    [SerializeField] private LayerMask collisionMask = ~0;

    /// <summary>The active camera switcher on the player.</summary>
    public static CameraViewSwitcher Instance { get; private set; }
    /// <summary>True while the first-person view is active.</summary>
    public bool IsFirstPerson => isFirstPerson;
    /// <summary>The player's camera, used for both views.</summary>
    public Camera PlayerCamera => playerCamera;
    /// <summary>The eye position used by the first-person camera.</summary>
    public Transform EyePoint => eyePoint;
    /// <summary>Lowest allowed look angle for the current view, in degrees.</summary>
    public float MinLookPitch => isFirstPerson ? -85f : minPitch;
    /// <summary>Highest allowed look angle for the current view, in degrees.</summary>
    public float MaxLookPitch => isFirstPerson ? 85f : maxPitch;

    /// <summary>Switches to third person, used when mounting a horse.</summary>
    public void PreferThirdPerson()
    {
        if (isFirstPerson)
        {
            isFirstPerson = false;
            ApplyParenting();
            ApplyBodyVisibility();
            SnapCamera();
        }
    }

    private bool isFirstPerson;
    bool showingWorkArms;
    private Renderer[] weaponRenderers;
    private Renderer[] handAxeRenderers;
    private Transform cameraParent;
    private float boomVelocity;
    private float boomDistance;
    private readonly RaycastHit[] collisionHits = new RaycastHit[64];
    private float orbitPitch;
    private float currentDistance;
    const float ShoulderDistance = 3.3f;
    const float ShoulderOffset = 0.48f;
    private PlayerMove playerMove;

    private void Awake()
    {
        Instance = this;
    }

    private void Start()
    {
        isFirstPerson = startInFirstPerson;
        playerMove = GetComponent<PlayerMove>();
        if (playerCamera == null)
            playerCamera = GetComponentInChildren<Camera>();
        if (playerCamera != null)
            cameraParent = playerCamera.transform.parent;
        orbitPitch = thirdPersonPitch;
        // Over-the-shoulder framing: close enough that the hunter fills the shot (scroll to zoom out).
        currentDistance = Mathf.Clamp(Mathf.Min(followDistance, ShoulderDistance), minDistance, maxDistance);

        CacheWeaponRenderers();
        CreateHandAxe();
        RefreshBodyRenderers();
        ApplyParenting();
        ApplyBodyVisibility();
        SnapCamera();
    }

    private void Update()
    {
        if (Inventory.IsOpen)
            return;

        if (Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame)
        {
            isFirstPerson = !isFirstPerson;
            ApplyParenting();
            ApplyBodyVisibility();
            SnapCamera();
        }

        if (!isFirstPerson && Mouse.current != null)
        {
            float scroll = Mouse.current.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
                currentDistance = Mathf.Clamp(currentDistance - scroll * zoomSpeed, minDistance, maxDistance);
        }
    }

    private void LateUpdate()
    {
        if (playerCamera == null)
            return;

        if (isFirstPerson)
            UpdateFirstPerson();
        else
            UpdateThirdPerson();

        ApplyWeaponVisibility();
        ApplyAimZoom();
    }

    float savedFov = -1f;

    /// <summary>The unzoomed field of view the camera returns to when not aiming.</summary>
    public float BaseFov => savedFov > 1f ? savedFov : (playerCamera != null ? playerCamera.fieldOfView : 70f);

    void ApplyAimZoom()
    {
        if (playerCamera == null)
            return;

        if (savedFov < 1f)
            savedFov = playerCamera.fieldOfView;
        // The pause menu FOV slider overrides the scene's camera once the player has set it.
        if (GameSettings.Fov > 1f)
            savedFov = GameSettings.Fov;

        playerCamera.fieldOfView = savedFov * PlayerShotgun.ViewFovScale(isFirstPerson);
    }

    private void UpdateFirstPerson()
    {
        Transform cam = playerCamera.transform;
        playerCamera.nearClipPlane = 0.02f;

        Vector3 targetLocal = cam.parent != null
            ? cam.parent.InverseTransformPoint(eyePoint != null ? eyePoint.position : transform.position + Vector3.up * 1.6f)
            : (eyePoint != null ? eyePoint.position : transform.position + Vector3.up * 1.6f);
        // A slow lerp chases the head bob and the view vibrates. Snap to the eye.
        cam.localPosition = targetLocal;
        var build = CampfireBuild.Active;
        if (build != null)
        {
            float blend = build.Kneel;
            Vector3 pile = build.transform.position;
            Vector3 lowEye = pile + build.transform.forward * 0.55f + Vector3.up * 0.98f;
            cam.position = Vector3.Lerp(cam.position, lowEye, blend);
            Quaternion look = Quaternion.LookRotation(pile + Vector3.up * 0.14f - lowEye);
            cam.rotation = Quaternion.Slerp(cam.rotation, look, blend);
        }
        if (showingWorkArms != (build != null))
            ApplyBodyVisibility();
    }

    private void UpdateThirdPerson()
    {
        Transform cam = playerCamera.transform;
        orbitPitch = Mathf.Clamp(ReadLookPitch(), minPitch, maxPitch);

        float aim = PlayerShotgun.Mount;
        float height = Mathf.Lerp(lookHeight, lookHeight + 0.12f, aim);
        float distance = Mathf.Lerp(currentDistance, Mathf.Min(currentDistance, 2.0f), aim);
        Vector3 lookPoint = transform.position + Vector3.up * height;
        Quaternion orbit = Quaternion.Euler(orbitPitch, transform.eulerAngles.y, 0f);
        // The camera sits over the right shoulder, so the crosshair has a clear line past the hunter.
        float shoulder = Mathf.Lerp(ShoulderOffset, ShoulderOffset + 0.12f, aim);
        Vector3 pivot = lookPoint + Vector3.up * 0.2f + transform.right * shoulder;
        Vector3 direction = orbit * Vector3.back;
        Vector3 safePosition = ResolveCollision(pivot, pivot + direction * distance);
        float safeDistance = Vector3.Distance(pivot, safePosition);
        // Follow translation and orbit together. Lagging world position while applying yaw
        // immediately makes the player slide across the frame whenever they turn.
        // Only ease the boom outward; retract immediately to avoid passing through walls.
        boomDistance = FollowBoom(boomDistance, safeDistance, ref boomVelocity, followSmooth, Time.deltaTime);
        cam.position = pivot + direction * boomDistance;
        cam.rotation = orbit * Quaternion.Euler(-PlayerShotgun.ViewKick, 0f, PlayerShotgun.ViewRoll * 0.35f);

        playerCamera.nearClipPlane = 0.05f;
    }

    private void SnapCamera()
    {
        if (playerCamera == null)
            return;

        boomVelocity = 0f;
        Transform cam = playerCamera.transform;
        if (isFirstPerson)
        {
            UpdateFirstPerson();
            cam.localRotation = Quaternion.Euler(ReadLookPitch(), 0f, 0f);
            return;
        }

        orbitPitch = Mathf.Clamp(ReadLookPitch(), minPitch, maxPitch);
        Vector3 lookPoint = transform.position + Vector3.up * lookHeight;
        Quaternion orbit = Quaternion.Euler(orbitPitch, transform.eulerAngles.y, 0f);
        Vector3 pivot = lookPoint + Vector3.up * 0.2f + transform.right * ShoulderOffset;
        Vector3 desired = pivot + orbit * Vector3.back * currentDistance;
        cam.position = ResolveCollision(pivot, desired);
        boomDistance = Vector3.Distance(pivot, cam.position);
        cam.rotation = Quaternion.Euler(orbitPitch, transform.eulerAngles.y, 0f);
    }

    private void ApplyParenting()
    {
        if (playerCamera == null)
            return;

        Transform cam = playerCamera.transform;
        if (isFirstPerson)
        {
            Transform parent = cameraParent != null ? cameraParent : transform;
            cam.SetParent(parent, true);
        }
        else
        {
            cam.SetParent(null, true);
        }
    }

    private float ReadLookPitch()
    {
        if (playerMove != null)
            return playerMove.LookPitch;
        return thirdPersonPitch;
    }

    private Vector3 ResolveCollision(Vector3 from, Vector3 desired)
    {
        Vector3 offset = desired - from;
        float distance = offset.magnitude;
        if (distance < 0.05f)
            return desired;

        Vector3 direction = offset / distance;
        RaycastHit[] hits = collisionHits;
        int hitCount = Physics.SphereCastNonAlloc(from, collisionRadius, direction, hits, distance,
            collisionMask, QueryTriggerInteraction.Ignore);
        // A full NonAlloc buffer is unordered and may omit the nearest obstacle. Keep
        // correctness in unusually dense geometry; the normal path allocates nothing.
        if (hitCount == hits.Length)
        {
            hits = Physics.SphereCastAll(from, collisionRadius, direction, distance, collisionMask, QueryTriggerInteraction.Ignore);
            hitCount = hits.Length;
        }
        float closest = distance;
        for (int i = 0; i < hitCount; i++)
        {
            Transform hitTransform = hits[i].transform;
            if (hitTransform == transform || hitTransform.IsChildOf(transform))
                continue;
            if (hits[i].distance < closest)
                closest = hits[i].distance;
        }

        if (closest >= distance)
            return desired;

        float allowed = Mathf.Max(0f, closest - cameraPadding);
        return from + direction * allowed;
    }

    /// <summary>
    /// Smooths the third-person camera distance. It snaps in at once when a wall gets close and eases back
    /// out when the way is clear.
    /// </summary>
    public static float FollowBoom(float current, float safeDistance, ref float velocity, float smoothTime, float deltaTime)
    {
        safeDistance = Mathf.Max(0f, safeDistance);
        if (current >= safeDistance || smoothTime <= 0f)
        {
            velocity = 0f;
            return safeDistance;
        }
        if (deltaTime <= 0f) return current;
        return Mathf.Clamp(Mathf.SmoothDamp(current, safeDistance, ref velocity, smoothTime,
            Mathf.Infinity, deltaTime), 0f, safeDistance);
    }

    private void CacheWeaponRenderers()
    {
        var found = new List<Renderer>();
        if (playerCamera != null)
        {
            foreach (Transform child in playerCamera.transform)
            {
                if (!UnderName(child, "Axe") && child.GetComponentInChildren<AxeSwing>(true) == null)
                    continue;
                found.AddRange(child.GetComponentsInChildren<Renderer>(true));
            }
        }
        weaponRenderers = found.ToArray();
    }

    private void CreateHandAxe()
    {
        if (playerCamera == null || GetComponentInChildren<HandAxeGrip>(true) != null)
            return;

        if (GetComponent<WeaponHold>() == null)
            gameObject.AddComponent<WeaponHold>();

        Transform axe = FindCameraAxe();
        Transform hand = FindRightHand();
        if (axe == null || hand == null)
            return;

        GameObject copy = Instantiate(axe.gameObject, hand, false);
        copy.name = "HandAxe";

        AxeSwing[] swings = copy.GetComponentsInChildren<AxeSwing>(true);
        for (int i = 0; i < swings.Length; i++)
        {
            swings[i].enabled = false;
            Destroy(swings[i]);
        }

        Collider[] colliders = copy.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
            Destroy(colliders[i]);

        copy.transform.localPosition = Vector3.zero;
        copy.transform.localRotation = Quaternion.identity;
        copy.transform.localScale = Vector3.one;
        float grip = 0.3f;
        MeshFilter[] filters = copy.GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < filters.Length; i++)
        {
            if (filters[i].sharedMesh == null)
                continue;
            Vector3 size = filters[i].sharedMesh.bounds.size;
            grip = Mathf.Max(size.x, size.y, size.z) * 0.38f;
        }

        HandAxeGrip hold = copy.GetComponent<HandAxeGrip>();
        if (hold == null)
            hold = copy.AddComponent<HandAxeGrip>();
        hold.Setup(hand, transform, grip);
        handAxeRenderers = copy.GetComponentsInChildren<Renderer>(true);
    }

    private Transform FindCameraAxe()
    {
        Transform[] cameraKids = playerCamera.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < cameraKids.Length; i++)
        {
            Transform child = cameraKids[i];
            if (child == playerCamera.transform)
                continue;
            if (child.GetComponentInChildren<Renderer>(true) == null)
                continue;
            if (child.name.IndexOf("Axe", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                child.GetComponent<AxeSwing>() != null)
                return child;
        }

        return null;
    }

    private Transform FindRightHand()
    {
        Transform left = null;
        Transform right = null;
        Transform[] bones = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < bones.Length; i++)
        {
            string boneName = bones[i].name;
            if (boneName == "mixamorig:LeftHand" || boneName == "LeftHand")
                left = bones[i];
            if (boneName == "mixamorig:RightHand" || boneName == "RightHand")
                right = bones[i];
        }

        return right != null ? right : left;
    }

    /// <summary>
    /// Collects the body renderers again after clothes or gear change, so first person hides the right
    /// parts.
    /// </summary>
    public void RefreshBodyRenderers()
    {
        var found = new List<Renderer>();
        Renderer[] all = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < all.Length; i++)
        {
            Renderer r = all[i];
            if (r == null)
                continue;
            if (playerCamera != null && r.transform.IsChildOf(playerCamera.transform))
                continue;
            if (UnderName(r.transform, "HandAxe") || UnderName(r.transform, "FallingAxe") || UnderName(r.transform, "Shotgun") || UnderName(r.transform, "Rifle") || UnderName(r.transform, "Sniper") || UnderName(r.transform, "Pistol") || UnderName(r.transform, "SMG"))
                continue;
            found.Add(r);
        }

        bodyRenderers = found.ToArray();
        ApplyBodyVisibility();
    }

    private void ApplyBodyVisibility()
    {
        if (bodyRenderers == null)
            return;

        var mode = isFirstPerson ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
        showingWorkArms = isFirstPerson && CampfireBuild.Active != null;
        foreach (var r in bodyRenderers)
        {
            if (r != null)
                r.shadowCastingMode = showingWorkArms && r.name.StartsWith("SK_Military_Male_Arms")
                    ? ShadowCastingMode.On : mode;
        }

        ApplyWeaponVisibility();
    }

    private void ApplyWeaponVisibility()
    {
        if (weaponRenderers == null)
            return;

        bool axeOut = AxeSwing.HasAxe && !PlayerShotgun.IsEquipped && Inventory.AxeInHand && !CampfireBuild.Busy;
        SetRenderersEnabled(weaponRenderers, isFirstPerson && axeOut);
        SetRenderersEnabled(handAxeRenderers, !isFirstPerson && axeOut);
    }

    private static bool UnderName(Transform t, string name)
    {
        while (t != null)
        {
            if (t.name.IndexOf(name, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            t = t.parent;
        }

        return false;
    }

    private static void SetRenderersEnabled(Renderer[] renderers, bool enabled)
    {
        if (renderers == null)
            return;

        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null)
                renderers[i].enabled = enabled;
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }
}

