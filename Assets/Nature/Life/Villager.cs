using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A low-poly villager built from simple shapes, so it matches RPG Poly Pack Lite.
/// Wanderers walk between doors, stalls and the square of their Settlement; guards stand
/// watch; patrols pace between points; fishers sit at the end of a jetty; travellers walk
/// the roads between settlements. Distant villagers stop updating and hide.
/// </summary>
public partial class Villager : MonoBehaviour
{
    public enum Role { Wanderer, Guard, Patrol, Fisher, Traveler, Shopkeeper }

    public Role role;
    public Settlement settlement;
    public float walkSpeed = 1.3f;
    public Vector3[] path;            // Patrol / Traveler points
    public bool snapToGround = true;  // Fishers on a jetty keep their height
    [Tooltip("Hermit and other story NPCs stay visible from far away.")]
    public bool keepVisibleWhenFar;

    public Transform body, legL, legR, armL, armR, head;

    const float CullDistance = 170f;

    readonly List<Vector3> route = new List<Vector3>();
    int routeIndex;
    int pathIndex;
    int pathStep = 1;
    float waitUntil;
    float phase;
    float nextCull;
    float lookTimer;
    float headYaw;
    float headTarget;
    bool visible = true;
    Vector3 bodyRest;
    Renderer[] renderers;

    int health = 3;
    public bool Down => health == 0;
    public bool Sleeping { get; private set; }
    static int talkFrame = -1;
    float hurtUntil;
    Vector3 restSpot;
    readonly List<Vector3> nightRoute = new List<Vector3>();
    int nightStep;
    AudioSource voice;
    static readonly List<Villager> speakers = new List<Villager>();

    void OnEnable() => speakers.Add(this);
    void OnDisable()
    {
        speakers.Remove(this);
        if (speaking == this) EndExchange();
    }

    Villager answering;
    AudioSource turnVoice;
    string speakerLabel;
    Vector3 conversationFocus;

    void EndExchange()
    {
        if (turnVoice != null) turnVoice.Stop();
        if (answering != null) answering.speakingUntil = 0f;
        answering = null;
        speakingUntil = 0f;
        speaking = null;
        StopAllCoroutines();
    }

    System.Collections.IEnumerator Exchange(string greeting, string greetingClip)
    {
        speaking = this;
        Transform hunter = PlayerView.Body();
        if (hunter == null) { speaking = null; yield break; }
        yield return Say(transform, role.ToString(), greetingClip, greeting);
        string reply = role == Role.Guard || role == Role.Patrol ? "I will keep an eye on the gate." :
            role == Role.Fisher ? "I will watch for the float." : role == Role.Traveler ? "That is a long walk. Rest a while." :
            role == Role.Shopkeeper ? "Thanks. Let me see what you have." : "I was just heading to the market.";
        string key = role == Role.Patrol ? "Guard" : role.ToString();
        yield return Say(hunter, "Hunter", "Hunter" + key, reply);
        float nearest = 4f;
        foreach (Villager npc in speakers)
        {
            if (npc == this || npc.Down || npc.Sleeping) continue;
            float distance = Vector3.Distance(npc.transform.position, transform.position);
            if (distance >= nearest || Physics.Linecast(transform.position + Vector3.up * 1.9f,
                npc.transform.position + Vector3.up * 1.9f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
            answering = npc;
            nearest = distance;
        }
        if (answering != null)
        {
            yield return Say(answering.transform, answering.role.ToString(), "NeighborCall", "Are you two coming to the square later?");
            if (answering != null && answering.isActiveAndEnabled && !answering.Down && !answering.Sleeping)
                yield return Say(transform, role.ToString(), "SquareReply", "We might. Save us a seat.");
        }
        else yield return Say(transform, role.ToString(), "Farewell", "Safe travels, hunter.");
        if (answering != null) answering.speakingUntil = 0f;
        answering = null;
        speaking = null;
        speakingUntil = 0f;
    }

    System.Collections.IEnumerator Say(Transform actor, string label, string clip, string words)
    {
        if (actor == null) yield break;
        Villager npc = actor.GetComponent<Villager>();
        if (npc != null && npc.voice == null) npc.voice = actor.gameObject.AddComponent<AudioSource>();
        if (npc == null && hunterVoice == null) hunterVoice = actor.gameObject.AddComponent<AudioSource>();
        turnVoice = npc != null ? npc.voice : hunterVoice;
        turnVoice.spatialBlend = npc != null ? 1f : 0f;
        turnVoice.minDistance = 3f;
        turnVoice.clip = Resources.Load<AudioClip>("VillagerVoices/" + clip);
        speakingUntil = Time.time + (turnVoice.clip != null ? turnVoice.clip.length : 3f) + 0.18f;
        speakerLabel = label;
        subtitle = words;
        conversationFocus = answering != null ? answering.transform.position : PlayerView.Position();
        if (answering != null)
        {
            answering.speakingUntil = speakingUntil;
            answering.conversationFocus = transform.position;
        }
        if (turnVoice.clip != null) turnVoice.Play();
        Inventory.Instance?.ShowNotice(label + ": " + words);
        while (Time.time < speakingUntil)
        {
            if (Down || Sleeping || Vector3.Distance(PlayerView.Position(), transform.position) > 5f ||
                (answering != null && (answering.Down || answering.Sleeping || !answering.isActiveAndEnabled)))
            { EndExchange(); yield break; }
            yield return null;
        }
    }
    static AudioSource hunterVoice;

    static int focusFrame = -1;
    static Villager focus, speaking;
    string subtitle;
    float speakingUntil;
    static Villager TalkTarget()
    {
        Villager best = null;
        float bestScore = float.MaxValue;
        if (focusFrame == Time.frameCount) return focus;
        focusFrame = Time.frameCount;
        Camera camera = PlayerView.GetCamera();
        if (camera == null) return focus = null;
        Ray sight = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
        Transform player = PlayerView.Body();
        foreach (Villager npc in speakers)
        {
            if (npc == null || npc.Sleeping || npc.Down) continue;
            Vector3 chest = npc.transform.position + Vector3.up * 1.45f;
            float distance = Vector3.Distance(PlayerView.Position(), npc.transform.position);
            Vector3 offset = chest - sight.origin;
            float facing = Vector3.Dot(sight.direction, offset.normalized);
            if (distance > 3.2f || facing < 0.75f) continue;
            bool blocked = false;
            foreach (var hit in Physics.RaycastAll(sight.origin, offset.normalized, offset.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(npc.transform) || (player != null && hit.transform.IsChildOf(player))) continue;
                blocked = true;
                break;
            }
            if (blocked) continue;
            float score = distance * 0.08f + 12f * (1f - facing);
            if (score < bestScore) { bestScore = score; best = npc; }
        }
        return focus = best;
    }
    public void Hurt()
    {
        if (Down) return;
        if (speaking != null && (speaking == this || speaking.answering == this)) speaking.EndExchange();
        if (voice != null) voice.Stop();
        speakingUntil = 0f;
        health--;
        hurtUntil = Time.time + 2f;
        if (Down) CastleMarket.ReportKilling();
        else Inventory.Instance?.ShowNotice("Villager: That hurt!");
    }

    void Start()
    {
        renderers = GetComponentsInChildren<Renderer>();
        phase = Random.value * 10f;
        waitUntil = Time.time + Random.Range(0f, 5f);
        if (body != null)
            bodyRest = body.localPosition;
        if (path != null && path.Length > 1)
            pathIndex = Random.Range(0, path.Length);
        restSpot = transform.position;
        if (settlement != null && settlement.doors.Length > 0 && role == Role.Wanderer)
            restSpot = settlement.doors[Random.Range(0, settlement.doors.Length)];
        if (body != null && body.GetComponent<Collider>() == null)
        {
            var capsule = body.gameObject.AddComponent<CapsuleCollider>();
            capsule.height = 1.75f;
            capsule.center = Vector3.up * 0.87f;
            capsule.radius = 0.25f;
        }
        SetupOccupation();
    }

    void Update()
    {
        if (Time.time >= nextCull)
        {
            nextCull = Time.time + 0.5f + Random.value * 0.2f;
            bool near = keepVisibleWhenFar ||
                        Vector3.Distance(PlayerView.Position(), transform.position) < CullDistance;
            if (near != visible)
            {
                visible = near;
                foreach (Renderer r in renderers)
                {
                    if (r != null)
                        r.enabled = near;
                }
            }
        }

        if (!visible)
            return;

        float dt = Time.deltaTime;
        if (!Down && (role == Role.Guard || role == Role.Patrol) &&
            Vector3.Distance(PlayerView.Position(), transform.position) < 14f)
            CastleMarket.TryArrest();
        bool night = DayNightCycle.Instance != null && DayNightCycle.Instance.IsNight;
        bool withinReach = Vector3.Distance(PlayerView.Position(), transform.position) < 3.2f;
        if (Down || (night && role != Role.Guard && role != Role.Patrol))
        {
            if (!Down && !Sleeping && role == Role.Wanderer && settlement != null && nightRoute.Count == 0)
                settlement.RouteTo(transform.position, restSpot, nightRoute);
            if (!Down && !Sleeping && nightStep < nightRoute.Count)
            {
                if (MoveToward(nightRoute[nightStep], dt)) nightStep++;
                Animate(true, dt);
                return;
            }
            Sleeping = !Down;
            if (body != null)
            {
                body.localRotation = Quaternion.Euler(85f, 0f, 0f);
                body.localPosition = bodyRest + Vector3.up * 0.16f;
            }
            if (withinReach) GameHUD.Instance?.ShowWorldTag(transform.position + Vector3.up, role.ToString(), Down ? "Dead" : "Sleeping");
            return;
        }
        if (Sleeping && body != null) body.localRotation = Quaternion.identity;
        nightRoute.Clear();
        nightStep = 0;
        Sleeping = false;
        if (speaking == null && !GamePause.Active && withinReach && !Inventory.IsOpen && !IntroCutscene.Playing && !FurniturePlacement.Active && TalkTarget() == this)
        {
            if (Time.time >= speakingUntil) GameHUD.Instance?.ShowWorldTag(transform.position + Vector3.up * 2f, role.ToString(), "Enter  Talk");
            var keys = UnityEngine.InputSystem.Keyboard.current;
            if (keys != null && keys.enterKey.wasPressedThisFrame && talkFrame != Time.frameCount && Time.time >= speakingUntil)
            {
                talkFrame = Time.frameCount;
                string words = role == Role.Guard || role == Role.Patrol ? (night ? "The gate stays shut until dawn." : "Welcome. We close the gate at dusk.") :
                    role == Role.Shopkeeper ? "Take a look. Everything is free today." : role == Role.Fisher ? "Watch the float. Wait for it to go under." :
                    role == Role.Traveler ? "I've been walking since first light." : "Good to see you. Have you been to the market?";
                string clipName = role == Role.Guard || role == Role.Patrol ? (night ? "GuardNight" : "GuardDay") : role.ToString();
                StartCoroutine(Exchange(words, clipName));
            }
        }
        if (Time.time < speakingUntil)
        {
            Vector3 face = Vector3.ProjectOnPlane(conversationFocus - transform.position, Vector3.up);
            if (face.sqrMagnitude > 0.01f) transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(face), 220f * dt);
            Animate(false, dt);
            if (speaking == this && turnVoice != null)
                GameHUD.Instance?.ShowWorldTag(turnVoice.transform.position + Vector3.up * 2f, speakerLabel, subtitle);
            return;
        }
        if (Time.time < hurtUntil) { Animate(false, dt); return; }
        bool walking = false;
        switch (role)
        {
            case Role.Wanderer:
                walking = occupation >= 0 ? TickOccupation(dt) : TickWanderer(dt);
                break;
            case Role.Patrol:
            case Role.Traveler:
                walking = TickPath(dt);
                break;
        }

        Animate(walking, dt);
        AnimateOccupation(walking);
    }

    bool TickWanderer(float dt)
    {
        if (settlement == null)
            return false;

        if (routeIndex >= route.Count)
        {
            if (Time.time < waitUntil)
                return false;
            settlement.PickRoute(transform.position, route);
            routeIndex = 0;
            if (route.Count == 0)
            {
                waitUntil = Time.time + 3f;
                return false;
            }
        }

        if (MoveToward(route[routeIndex], dt))
        {
            routeIndex++;
            if (routeIndex >= route.Count)
                waitUntil = Time.time + Random.Range(3f, 11f);
        }

        return true;
    }

    bool TickPath(float dt)
    {
        if (path == null || path.Length < 2)
            return false;
        if (Time.time < waitUntil)
            return false;

        if (MoveToward(path[pathIndex], dt))
        {
            int next = pathIndex + pathStep;
            if (next < 0 || next >= path.Length)
            {
                pathStep = -pathStep;
                next = pathIndex + pathStep;
                waitUntil = Time.time + Random.Range(role == Role.Patrol ? 2f : 6f, role == Role.Patrol ? 5f : 14f);
            }

            pathIndex = next;
        }

        return true;
    }

    // Returns true on arrival.
    bool MoveToward(Vector3 target, float dt)
    {
        Vector3 p = transform.position;
        Vector3 to = target - p;
        to.y = 0f;
        float distance = to.magnitude;
        if (distance < 0.35f)
            return true;

        Vector3 dir = to / distance;
        Quaternion want = Quaternion.LookRotation(dir, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, want, 240f * dt);

        float step = Mathf.Min(distance, walkSpeed * dt);
        if (Physics.Raycast(p + Vector3.up * 0.8f, dir, out RaycastHit obstacle, step + 0.3f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && obstacle.transform.name == "Night gate")
            return false;
        p += dir * step;
        if (snapToGround && WorldGround.TryGetGround(p, out Vector3 g, out _))
            p.y = g.y;
        transform.position = p;
        return false;
    }

    void Animate(bool walking, float dt)
    {
        if (legL == null || legR == null || armL == null || armR == null)
            return;

        float swing = 0f;
        float bob = 0f;
        if (walking)
        {
            phase += dt * walkSpeed * 4.4f;
            swing = Mathf.Sin(phase);
            bob = Mathf.Abs(Mathf.Cos(phase)) * 0.035f;
        }
        else
        {
            phase = Mathf.MoveTowards(phase, Mathf.Round(phase / Mathf.PI) * Mathf.PI, dt * 4f);
        }

        float legAngle = swing * 28f;
        float armAngle = swing * 24f;
        legL.localRotation = Quaternion.Euler(legAngle, 0f, 0f);
        legR.localRotation = Quaternion.Euler(-legAngle, 0f, 0f);

        switch (role)
        {
            case Role.Guard:
                // Spear arm held forward, the other at rest.
                armR.localRotation = Quaternion.Euler(-35f, 0f, 0f);
                armL.localRotation = Quaternion.Euler(0f, 0f, 6f + Mathf.Sin(Time.time * 1.3f) * 1.5f);
                break;
            case Role.Shopkeeper:
                float greeting = Mathf.Clamp01(1f - Vector3.Distance(PlayerView.Position(), transform.position) / 5f);
                armR.localRotation = Quaternion.Euler(-35f * greeting + Mathf.Sin(Time.time * 2f + phase) * 8f * greeting, 0f, 12f * greeting);
                armL.localRotation = Quaternion.Euler(-15f * greeting, 0f, -5f);
                break;
            case Role.Fisher:
                armR.localRotation = Quaternion.Euler(-70f + Mathf.Sin(Time.time * 0.9f) * 4f, 0f, 0f);
                armL.localRotation = Quaternion.Euler(-60f, 0f, -10f);
                break;
            default:
                float breathe = walking ? 0f : Mathf.Sin(Time.time * 1.6f + phase) * 2f;
                armL.localRotation = Quaternion.Euler(-armAngle, 0f, -4f - breathe);
                armR.localRotation = Quaternion.Euler(armAngle, 0f, 4f + breathe);
                break;
        }

        if (body != null)
            body.localPosition = bodyRest + Vector3.up * bob;

        if (head != null)
        {
            lookTimer -= dt;
            if (lookTimer <= 0f)
            {
                lookTimer = Random.Range(1.5f, 4.5f);
                headTarget = walking ? 0f : Random.Range(-45f, 45f);
            }

            headYaw = Mathf.MoveTowards(headYaw, headTarget, 60f * dt);
            head.localRotation = Quaternion.Euler(0f, headYaw, 0f);
        }
    }

    // ------------------------------------------------------------------ construction

    /// <summary>Colours to dress villagers in. Create once and reuse so materials are shared.</summary>
    public class Palette
    {
        public Material[] skin;
        public Material[] cloth;
        public Material[] trousers;
        public Material[] hair;
        public Material dark;
        public Material straw;
        public Material metal;
        public Material wood;
    }

    /// <summary>Builds a villager's body under a new GameObject. Works in the editor and at runtime.</summary>
    public static Villager Create(Transform parent, Vector3 position, Quaternion rotation, Role role,
                                  Palette palette, System.Random rng, string name)
    {
        GameObject root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(position, rotation);
        Villager v = root.AddComponent<Villager>();
        v.role = role;
        v.walkSpeed = role == Role.Patrol ? 1.1f : role == Role.Traveler ? 1.5f : 1.15f + (float)rng.NextDouble() * 0.4f;

        Material skin = Pick(palette.skin, rng);
        Material shirt = role == Role.Guard || role == Role.Patrol ? palette.cloth[0] : Pick(palette.cloth, rng);
        Material pants = Pick(palette.trousers, rng);
        Material hair = Pick(palette.hair, rng);
        bool dress = role == Role.Wanderer && rng.NextDouble() < 0.4;
        float height = 0.92f + (float)rng.NextDouble() * 0.14f;

        Transform body = Empty("Body", root.transform, Vector3.zero);
        body.localScale = Vector3.one * height;
        v.body = body;

        // Legs swing from the hips.
        v.legL = Empty("LegL", body, new Vector3(-0.1f, 0.82f, 0f));
        v.legR = Empty("LegR", body, new Vector3(0.1f, 0.82f, 0f));
        foreach (Transform leg in new[] { v.legL, v.legR })
        {
            Part(PrimitiveType.Capsule, leg, new Vector3(0f, -0.4f, 0f), new Vector3(0.15f, 0.4f, 0.15f), pants);
            Part(PrimitiveType.Cube, leg, new Vector3(0f, -0.78f, 0.04f), new Vector3(0.14f, 0.08f, 0.24f), palette.dark);
        }

        // Torso, belt and (sometimes) a skirt.
        Part(PrimitiveType.Capsule, body, new Vector3(0f, 1.15f, 0f), new Vector3(0.42f, 0.34f, 0.3f), shirt);
        Part(PrimitiveType.Cylinder, body, new Vector3(0f, 0.93f, 0f), new Vector3(0.43f, 0.03f, 0.32f), palette.dark);
        if (dress)
            Part(PrimitiveType.Cylinder, body, new Vector3(0f, 0.7f, 0f), new Vector3(0.5f, 0.24f, 0.42f), shirt);

        // Arms swing from the shoulders.
        v.armL = Empty("ArmL", body, new Vector3(-0.27f, 1.42f, 0f));
        v.armR = Empty("ArmR", body, new Vector3(0.27f, 1.42f, 0f));
        foreach (Transform arm in new[] { v.armL, v.armR })
        {
            Part(PrimitiveType.Capsule, arm, new Vector3(0f, -0.27f, 0f), new Vector3(0.12f, 0.28f, 0.12f), shirt);
            Part(PrimitiveType.Sphere, arm, new Vector3(0f, -0.57f, 0f), Vector3.one * 0.1f, skin);
        }

        // Head with eyes, nose and hair or a hat.
        v.head = Empty("Head", body, new Vector3(0f, 1.5f, 0f));
        Part(PrimitiveType.Sphere, v.head, new Vector3(0f, 0.15f, 0f), Vector3.one * 0.28f, skin);
        Part(PrimitiveType.Sphere, v.head, new Vector3(-0.055f, 0.17f, 0.125f), Vector3.one * 0.04f, palette.dark);
        Part(PrimitiveType.Sphere, v.head, new Vector3(0.055f, 0.17f, 0.125f), Vector3.one * 0.04f, palette.dark);
        Part(PrimitiveType.Sphere, v.head, new Vector3(0f, 0.13f, 0.14f), new Vector3(0.05f, 0.06f, 0.05f), skin);

        if (role == Role.Guard || role == Role.Patrol)
        {
            Part(PrimitiveType.Sphere, v.head, new Vector3(0f, 0.21f, -0.01f), new Vector3(0.31f, 0.24f, 0.31f), palette.metal);
            Part(PrimitiveType.Cube, v.head, new Vector3(0f, 0.15f, 0.15f), new Vector3(0.03f, 0.1f, 0.02f), palette.metal);
            // Spear in the right hand.
            Part(PrimitiveType.Cylinder, v.armR, new Vector3(0f, -0.55f, 0.05f), new Vector3(0.035f, 1.1f, 0.035f), palette.wood);
            Part(PrimitiveType.Cube, v.armR, new Vector3(0f, 0.6f, 0.05f), new Vector3(0.06f, 0.18f, 0.02f), palette.metal);
        }
        else
        {
            double look = rng.NextDouble();
            if (look < 0.35)
            {
                // Straw hat.
                Part(PrimitiveType.Cylinder, v.head, new Vector3(0f, 0.25f, 0f), new Vector3(0.46f, 0.01f, 0.46f), palette.straw);
                Part(PrimitiveType.Cylinder, v.head, new Vector3(0f, 0.3f, 0f), new Vector3(0.25f, 0.05f, 0.25f), palette.straw);
            }
            else if (look < 0.55)
            {
                // Hood.
                Part(PrimitiveType.Sphere, v.head, new Vector3(0f, 0.17f, -0.035f), new Vector3(0.32f, 0.31f, 0.31f), Pick(palette.cloth, rng));
            }
            else
            {
                // Hair cap, longer at the back for some.
                Part(PrimitiveType.Sphere, v.head, new Vector3(0f, 0.22f, -0.025f), new Vector3(0.295f, 0.2f, 0.295f), hair);
                if (dress)
                    Part(PrimitiveType.Capsule, v.head, new Vector3(0f, 0.08f, -0.11f), new Vector3(0.22f, 0.14f, 0.1f), hair);
            }

            if (role == Role.Fisher)
                Part(PrimitiveType.Cylinder, v.armR, new Vector3(0f, -0.6f, 0.75f), new Vector3(0.02f, 0.85f, 0.02f), palette.wood,
                     Quaternion.Euler(80f, 0f, 0f));
        }

        return v;
    }

    static Material Pick(Material[] options, System.Random rng)
    {
        return options[rng.Next(options.Length)];
    }

    static Transform Empty(string name, Transform parent, Vector3 localPosition)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        return go.transform;
    }

    static void Part(PrimitiveType type, Transform parent, Vector3 localPosition, Vector3 localScale, Material mat,
                     Quaternion? localRotation = null)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        Collider c = part.GetComponent<Collider>();
        if (c != null)
        {
            if (Application.isPlaying)
                Destroy(c);
            else
                DestroyImmediate(c);
        }

        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localRotation = localRotation ?? Quaternion.identity;
        part.transform.localScale = localScale;
        MeshRenderer renderer = part.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
    }
}
