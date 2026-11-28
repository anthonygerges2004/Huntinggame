using UnityEngine;

/// <summary>
/// Lays a crib of logs in front of the player, then lights it with the lighter.
/// </summary>
[DefaultExecutionOrder(2200)] // Fit the working hand after the visible character has been retargeted.
public class CampfireBuild : MonoBehaviour
{
    public static bool Busy { get; private set; }

    public static CampfireBuild Active { get; private set; }
    const float PlaceDelay = 0.65f;
    const float PlaceEach = 1.02f;
    const int LogCount = 4;
    const float LighterStart = PlaceDelay + LogCount * PlaceEach;
    const float CatchAt = LighterStart + 1.10f;
    const float StandAt = CatchAt + 0.45f;
    const float DoneAt = StandAt + 0.75f;
    public float Kneel => Ease(age, 0f, PlaceDelay) * (1f - Ease(age, StandAt, DoneAt));
    public float Grip
    {
        get
        {
            if (age < PlaceDelay) return 0f;
            if (age >= LighterStart) return Ease(age, LighterStart, LighterStart + 0.12f) *
                (1f - Ease(age, StandAt + 0.32f, DoneAt));
            float t = Mathf.Repeat((age - PlaceDelay) / PlaceEach, 1f);
            return Ease(t, 0.14f, 0.24f) * (1f - Ease(t, 0.73f, 0.83f));
        }
    }

    static float Ease(float time, float start, float end) =>
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, time));

    static readonly Vector3[] LogPos =
    {
        new Vector3(0f, 0.055f, -0.1f),
        new Vector3(0f, 0.055f, 0.1f),
        new Vector3(-0.1f, 0.17f, 0f),
        new Vector3(0.1f, 0.17f, 0f)
    };

    static readonly Vector3[] LogEuler =
    {
        new Vector3(0f, 0f, 90f),
        new Vector3(0f, 0f, 90f),
        new Vector3(90f, 0f, 0f),
        new Vector3(90f, 0f, 0f)
    };

    Campfire fire;
    int woodSpent;
    float age;
    bool finished;
    bool caught;
    SurvivalistBody visibleBody;
    bool froze;
    Transform logsRoot;
    Transform[] logs;
    Transform lighter;
    Transform lid;
    Light wick;
    Transform wickFlame;
    static Material flameMaterial;
    static Material woodMat;
    static Material steelMat;

    public static bool Begin(Campfire campfire, int woodSpent)
    {
        if (Busy || campfire == null || PlayerHealth.Instance == null)
            return false;

        Transform player = PlayerHealth.Instance.transform;
        Vector3 spot = player.position + player.forward * 0.68f + player.right * 0.10f;
        if (WaterBodies.InsideWater(spot))
        {
            Notice("Too wet there to lay a fire.");
            return false;
        }

        if (!WorldGround.TryGetGround(spot, out Vector3 ground, out Vector3 normal) || normal.y < 0.65f)
        {
            Notice("Need flatter ground to lay the wood.");
            return false;
        }

        Vector3 face = Vector3.ProjectOnPlane(player.position - ground, normal);
        if (face.sqrMagnitude < 0.01f)
            face = player.forward;
        Quaternion rot = Quaternion.LookRotation(face.normalized, normal);

        GameObject pile = new GameObject("CampfirePile");
        pile.transform.SetPositionAndRotation(ground + normal * 0.02f, rot);
        CampfireBuild build = pile.AddComponent<CampfireBuild>();
        build.fire = campfire;
        build.woodSpent = woodSpent;
        build.visibleBody = player.GetComponentInChildren<SurvivalistBody>();
        build.froze = !PlayerMove.Frozen;
        if (build.froze)
            PlayerMove.Frozen = true;
        Active = build;
        Busy = true;
        PlayerBodyAnimation.PlayLightFire();
        Notice("Laying the wood.");
        return true;
    }

    void Awake()
    {
        EnsureMaterials();
        logsRoot = new GameObject("LaidLogs").transform;
        logsRoot.SetParent(transform, false);
        logs = new Transform[LogCount];
        for (int i = 0; i < LogCount; i++)
        {
            GameObject log = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Collider solid = log.GetComponent<Collider>();
            if (solid != null)
                Destroy(solid);
            log.name = "LaidLog";
            log.transform.SetParent(logsRoot, false);
            log.transform.localScale = new Vector3(0.11f, 0.29f, 0.11f);
            log.GetComponent<Renderer>().sharedMaterial = woodMat;
            log.transform.localPosition = StagedLog(i);
            log.transform.localRotation = Quaternion.Euler(0f, i * 5f, 90f);
            logs[i] = log.transform;
        }

        BuildLighter();
    }

    void LateUpdate()
    {
        if (finished)
            return;

        if (GamePause.Active)
            return;

        if (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead)
        {
            if (caught) Destroy(this); else Destroy(gameObject);
            return;
        }

        age += Time.deltaTime;
        LayLogs();
        HoldLighter();

        if (!caught && age >= CatchAt && fire != null)
        {
            caught = true;
            fire.AdoptPile(gameObject);
        }
        if (age >= DoneAt)
            Finish();
    }

    void LayLogs()
    {
        for (int i = 0; i < LogCount; i++)
        {
            float start = PlaceDelay + i * PlaceEach;
            float t = (age - start) / PlaceEach;
            Transform log = logs[i];
            if (t <= 0f)
            {
                continue;
            }

            log.gameObject.SetActive(true);
            Quaternion rest = logsRoot.rotation * Quaternion.Euler(LogEuler[i]);
            Vector3 home = logsRoot.TransformPoint(LogPos[i]);
            if (t >= 1f)
            {
                log.localPosition = LogPos[i];
                log.localRotation = Quaternion.Euler(LogEuler[i]);
                continue;
            }

            Vector3 source = transform.TransformPoint(StagedLog(i));
            Vector3 ready = HandPoint();
            float carry = Ease(t, 0.22f, 0.74f);
            Vector3 center = Vector3.Lerp(source, home, carry) + transform.up * (0.13f * Mathf.Sin(carry * Mathf.PI));
            Vector3 grip = center + transform.up * 0.04f;
            float contact = Ease(t, 0f, 0.22f) * (1f - Ease(t, 0.76f, 1f));
            Vector3 palm = Reach(Vector3.Lerp(ready, grip, contact), contact);
            // Once lifted, the wood rests in the glove until it settles on the pile.
            float held = Ease(t, 0.22f, 0.30f) * (1f - Ease(t, 0.68f, 0.75f));
            log.position = Vector3.Lerp(center, palm - transform.up * 0.04f, held);
            log.rotation = Quaternion.Slerp(transform.rotation * Quaternion.Euler(0f, i * 5f, 90f), rest, carry);
        }
    }

    void HoldLighter()
    {
        float t = age - LighterStart;
        if (lighter == null)
            return;

        bool show = t > 0f;
        lighter.gameObject.SetActive(show);
        if (!show)
            return;

        float open = Ease(t, 0.08f, 0.25f) * (1f - Ease(age, StandAt + 0.12f, StandAt + 0.36f));
        if (lid != null)
            lid.localRotation = Quaternion.Euler(-58f * open, 0f, 0f);

        Vector3 hand = HandPoint();
        Vector3 wickAt = transform.TransformPoint(new Vector3(-0.06f, 0.15f, 0.15f));
        float reach = Ease(t, 0.28f, 0.88f) * (1f - Ease(age, CatchAt + 0.12f, StandAt + 0.22f));
        lighter.position = Reach(Vector3.Lerp(hand, wickAt, reach), Ease(t, 0f, 0.2f) * Kneel);
        lighter.rotation = Quaternion.LookRotation(transform.forward, transform.up) * Quaternion.Euler(-35f - 25f * reach, 0f, 0f);

        if (wick != null)
        {
            bool flame = t > 0.26f && age < StandAt;
            wick.enabled = flame;
            float shimmer = Mathf.PerlinNoise(age * 13f, 0.37f);
            wick.intensity = flame ? 0.32f + shimmer * 0.16f : 0f;
            wickFlame.gameObject.SetActive(flame);
            wickFlame.localScale = new Vector3(0.008f, 0.026f + shimmer * 0.01f, 0.008f);
            wickFlame.rotation = Quaternion.identity;
        }
    }

    void Finish()
    {
        if (finished)
            return;

        finished = true;
        for (int i = 0; i < LogCount; i++)
        {
            if (logs[i] == null)
                continue;
            logs[i].gameObject.SetActive(true);
            logs[i].localPosition = LogPos[i];
            logs[i].localRotation = Quaternion.Euler(LogEuler[i]);
        }

        ReleaseFeet();
        Destroy(this);
    }

    void OnDestroy()
    {
        if (Active == this)
        {
            Active = null;
            Busy = false;
            PlayerBodyAnimation.EndLightFire();
        }
        ReleaseFeet();
        if (lighter != null) Destroy(lighter.gameObject);
        if (finished || caught)
            return;

        if (woodSpent > 0 && Inventory.Instance != null)
            Inventory.Instance.GiveWood(woodSpent);
    }

    void ReleaseFeet()
    {
        if (!froze)
            return;

        froze = false;
        PlayerMove.Frozen = false;
    }

    Vector3 HandPoint()
    {
        return transform.TransformPoint(new Vector3(-0.22f, 0.49f, 0.32f));
    }

    static Vector3 StagedLog(int i) => new Vector3(-0.23f, 0.055f, 0.31f + (3 - i) * 0.114f);

    Vector3 Reach(Vector3 target, float weight)
    {
        Quaternion grip = Quaternion.LookRotation(-transform.forward, transform.up);
        if (visibleBody != null) return visibleBody.PlaceCampfireHand(target, grip, weight);
        return PlayerBodyAnimation.Instance != null ? PlayerBodyAnimation.Instance.PlaceCampfireHand(target, weight) : target;
    }

    void BuildLighter()
    {
        EnsureMaterials();
        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Collider solid = body.GetComponent<Collider>();
        if (solid != null)
            Destroy(solid);
        lighter = new GameObject("Lighter").transform;
        lighter.SetParent(transform, false);
        body.name = "Case";
        body.transform.SetParent(lighter, false);
        body.transform.localScale = new Vector3(0.028f, 0.07f, 0.016f);
        body.GetComponent<Renderer>().sharedMaterial = steelMat;

        GameObject cap = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Collider capSolid = cap.GetComponent<Collider>();
        if (capSolid != null)
            Destroy(capSolid);
        cap.name = "Lid";
        lid = new GameObject("Hinge").transform;
        lid.SetParent(lighter, false);
        lid.localPosition = new Vector3(0f, 0.035f, -0.008f);
        cap.transform.SetParent(lid, false);
        cap.transform.localPosition = new Vector3(0f, 0.009f, 0.008f);
        cap.transform.localScale = new Vector3(0.028f, 0.018f, 0.016f);
        cap.GetComponent<Renderer>().sharedMaterial = steelMat;

        GameObject glow = new GameObject("Wick");
        glow.transform.SetParent(lighter, false);
        glow.transform.localPosition = new Vector3(0f, 0.038f, 0.004f);
        wick = glow.AddComponent<Light>();
        wick.type = LightType.Point;
        wick.color = new Color(1f, 0.62f, 0.2f);
        wick.range = 1.4f;
        wick.intensity = 0f;
        wick.enabled = false;
        GameObject tip = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(tip.GetComponent<Collider>());
        tip.name = "Lighter flame";
        wickFlame = tip.transform;
        wickFlame.SetParent(glow.transform, false);
        wickFlame.localPosition = Vector3.up * 0.014f;
        if (flameMaterial == null)
            flameMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default"))
                { color = new Color(1f, 0.74f, 0.28f) };
        tip.GetComponent<Renderer>().sharedMaterial = flameMaterial;
        tip.SetActive(false);
        lighter.gameObject.SetActive(false);
    }

    static void EnsureMaterials()
    {
        if (woodMat != null && steelMat != null)
            return;

        woodMat = MakeMat(new Color(0.34f, 0.2f, 0.1f), 0.2f);
        steelMat = MakeMat(new Color(0.55f, 0.56f, 0.58f), 0.7f);
    }

    static Material MakeMat(Color color, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Unlit");
        Material mat = new Material(shader);
        mat.SetColor("_BaseColor", color);
        mat.SetColor("_Color", color);
        mat.SetFloat("_Smoothness", smoothness);
        return mat;
    }

    static void Notice(string text)
    {
        if (Inventory.Instance != null)
            Inventory.Instance.ShowNotice(text);
    }
}
