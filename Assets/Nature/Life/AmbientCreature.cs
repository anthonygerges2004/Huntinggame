using UnityEngine;

/// <summary>
/// Village livestock (chickens, horses) from the ithappy animal pack. Wanders slowly around
/// its home with the pack's walk animation. It is not huntable: it has no Animal component.
/// The pack's own player-input and camera scripts are switched off.
/// </summary>
public class AmbientCreature : MonoBehaviour
{
    public Vector3 home;
    public float radius = 5f;
    public float speed = 0.6f;
    [Range(0f, 1f)] public float restChance = 0.6f;

    static readonly int Vert = Animator.StringToHash("Vert");
    static readonly int State = Animator.StringToHash("State");
    const float CullDistance = 140f;

    Animator animator;
    RideableHorse horse;
    Renderer[] renderers;
    Vector3 target;
    bool moving;
    bool visible = true;
    float waitUntil;
    float nextCull;

    /// <summary>When true (e.g. player is riding), grazing movement stops.</summary>
    public bool PauseWander { get; set; }

    void Start()
    {
        DisableImportedControls(gameObject);
        RideableHorse.TagHorseIfNeeded(gameObject);
        horse = GetComponent<RideableHorse>();
        animator = GetComponentInChildren<Animator>();
        RefreshRenderers();
        waitUntil = Time.time + Random.Range(0f, 4f);
    }

    /// <summary>
    /// Collects the creature's renderers again (after tack is fitted), so distance culling hides every
    /// part.
    /// </summary>
    public void RefreshRenderers()
    {
        // Include parts that are switched off right now, so they are hidden with the animal too.
        renderers = GetComponentsInChildren<Renderer>(true);
    }

    /// <summary>Turns off the animal pack's own player-control and camera scripts on a model.</summary>
    public static void DisableImportedControls(GameObject go)
    {
        foreach (MonoBehaviour behaviour in go.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (behaviour == null || behaviour is AmbientCreature)
                continue;
            string ns = behaviour.GetType().Namespace;
            if (ns != null && ns.StartsWith("ithappy"))
                behaviour.enabled = false;
        }

        foreach (CharacterController controller in go.GetComponentsInChildren<CharacterController>(true))
            controller.enabled = false;
        foreach (Camera cam in go.GetComponentsInChildren<Camera>(true))
            cam.enabled = false;
    }

    void Update()
    {
        if (Time.time >= nextCull)
        {
            nextCull = Time.time + 0.6f;
            bool near = PauseWander ||
                GameCulling.StaysVisible(visible, GameCulling.ViewDistance(transform.position + Vector3.up), CullDistance);
            if (near != visible)
            {
                visible = near;
                foreach (Renderer r in renderers)
                {
                    if (r != null)
                        r.enabled = near;
                }

                if (animator != null)
                    animator.enabled = near;
            }
        }

        if (!visible)
            return;

        if (PauseWander || (RideableHorse.Mounted != null && RideableHorse.Mounted.gameObject == gameObject))
            return;

        if (!moving)
        {
            SetWalk(0f);
            if (Time.time < waitUntil)
                return;

            Vector2 offset = Random.insideUnitCircle * radius;
            target = home + new Vector3(offset.x, 0f, offset.y);
            moving = true;
        }

        Vector3 p = transform.position;
        Vector3 to = target - p;
        to.y = 0f;
        if (to.magnitude < 0.25f)
        {
            moving = false;
            SetWalk(0f);
            waitUntil = Time.time + (Random.value < restChance ? Random.Range(3f, 9f) : Random.Range(0.5f, 1.5f));
            return;
        }

        Vector3 dir = to.normalized;
        transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir), 180f * Time.deltaTime);
        // Ease a wandering horse to a halt as it approaches its grazing spot.
        float stepSpeed = horse != null ? speed * Mathf.SmoothStep(0.4f, 1f, to.magnitude - 0.25f) : speed;
        p += transform.forward * stepSpeed * Time.deltaTime;
        Vector3 before = transform.position;
        if (WorldGround.TryGetGround(p, out Vector3 g, out _))
            p.y = g.y;
        transform.position = p;
        float strideSpeed = Time.deltaTime > 0f ? Vector3.Distance(before, p) / Time.deltaTime : 0f;
        SetWalk(strideSpeed);
    }

    void SetWalk(float strideSpeed)
    {
        if (horse != null)
        {
            horse.SetWanderGait(strideSpeed);
            return;
        }
        if (animator == null || !animator.isActiveAndEnabled)
            return;
        animator.SetFloat(Vert, strideSpeed > 0f ? 1f : 0f);
        animator.SetFloat(State, 0f);
    }
}
