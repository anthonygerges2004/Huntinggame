using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// The opening film. Shot live in the game world with its own score:
///   - a voiced exchange between father and daughter, followed by the prologue over black;
///   - an aerial reveal of the valley, the title letters drawn in on a timpani hit;
///   - a low glide through the grass toward the castle, then a crane over the town;
///   - a telephoto shot tracking a living deer with a focus pull;
///   - a skim low over the river;
///   - a slow orbit of the ancient stone circle, then the hermit's mountain;
///   - a descent from the sky straight into the hunter's own eyes: BEGIN THE HUNT.
/// Curved camera paths, real depth of field focused on each subject, sliding letterbox bars,
/// lower-third captions. Shots without a subject in this world are skipped. Hold SPACE to skip.
/// </summary>
public class IntroCutscene : MonoBehaviour
{
    public const bool Enabled = true;
    public const string Title = "HUNTING GROUNDS";
    public const string Credit = "A GAME BY JOSEPH CHAMOUN & ANTHONY GERGES";

    /// <summary>
    /// True while the opening film is playing. Gameplay, HUD prompts and notices wait until it ends.
    /// </summary>
    public static bool Playing { get; private set; }

    sealed class Shot
    {
        public Vector3[] path;          // camera positions along a curve
        public Vector3[] look;          // where it looks, along a curve
        public Transform track;         // or: a live subject to keep in frame
        public Vector3 trackOffset;
        public float seconds = 6f, fov = 50f, focus = -1f, aperture = 5.6f;
        public string caption, title, subtitle, finale;
        public bool groundHug;          // keep a fixed height over the ground (low glides)
        public float hugHeight = 2f;
    }

    /// <summary>
    /// Acting layer for one person in the opening conversation. Every frame it blends toward its
    /// targets instead of jumping: breathing and a slow weight shift, eased head turns, speech
    /// gestures, a lip-sync that opens fast and closes softly, and natural blinks.
    /// </summary>
    sealed class Performer
    {
        public readonly Villager actor;
        readonly Transform mouth;
        readonly Transform[] eyes;
        readonly Vector3 bodyRest;
        readonly Vector3[] eyeScale;
        readonly float seed;
        readonly System.Random rng;

        public Vector3 headEuler;          // where the head should point, local Euler angles
        public Quaternion? headWorld;      // or a world rotation to look along (overrides headEuler)
        public float talk;                 // 0..1 mouth target from the voice
        public float gesture;              // 0..1 how animated the hands are
        public bool posed;                 // body and right arm driven by a scripted move (the throw)

        Quaternion head;
        float mouthNow, gestureNow, nextBlink, blinkStart = -1f, emphasis;

        /// <summary>
        /// Prepares a character for acting: remembers its rest pose and finds its eyes for blinking.
        /// </summary>
        public Performer(Villager actor, Transform mouth, float seed)
        {
            this.actor = actor;
            this.mouth = mouth;
            this.seed = seed;
            rng = new System.Random((int)(seed * 1000f));
            bodyRest = actor.body.localPosition;
            head = actor.head.localRotation;
            var found = new List<Transform>();
            foreach (Transform part in actor.head)
            {
                Vector3 p = part.localPosition;
                if (Mathf.Abs(Mathf.Abs(p.x) - 0.055f) < 0.01f && Mathf.Abs(p.y - 0.17f) < 0.01f && p.z > 0.1f)
                    found.Add(part);
            }
            eyes = found.ToArray();
            eyeScale = new Vector3[eyes.Length];
            for (int i = 0; i < eyes.Length; i++) eyeScale[i] = eyes[i].localScale;
            nextBlink = Time.unscaledTime + 0.8f + seed;
        }

        static float Ease(float speed, float dt) => 1f - Mathf.Exp(-speed * dt);

        /// <summary>
        /// Moves the character one frame toward its targets: breathing, weight shift, head turn, gestures,
        /// lip-sync and blinks.
        /// </summary>
        public void Tick(float dt)
        {
            float time = Time.unscaledTime + seed * 7f;
            float breath = Mathf.Sin(time * 1.65f);             // ~16 breaths a minute
            float sway = Mathf.Sin(time * 0.37f) + 0.4f * Mathf.Sin(time * 0.83f + 1.3f);

            // Lip-sync: open quickly on a syllable, close a little slower, never flicker.
            float open = Mathf.Clamp01(talk);
            mouthNow = Mathf.Lerp(mouthNow, open, Ease(open > mouthNow ? 28f : 14f, dt));
            mouth.localScale = new Vector3(0.064f - mouthNow * 0.013f, 0.01f + mouthNow * 0.043f, 0.017f);
            // Loud syllables give a small head emphasis, as people do when they stress a word.
            emphasis = Mathf.Lerp(emphasis, Mathf.Max(0f, open - 0.45f), Ease(open > emphasis ? 10f : 4f, dt));

            // Chest rises with each breath; the weight drifts gently between the feet.
            actor.body.localPosition = bodyRest + new Vector3(0.006f * sway, 0.005f * (breath + 1f), 0f);
            if (!posed)
                actor.body.localRotation = Quaternion.Euler(0.7f * breath, 1.2f * sway, 1.1f * sway);

            // Head eases toward its target like a real neck: fast start, soft landing.
            Quaternion want = headWorld.HasValue
                ? Quaternion.Inverse(actor.head.parent.rotation) * headWorld.Value
                : Quaternion.Euler(headEuler);
            head = Quaternion.Slerp(head, want, Ease(headWorld.HasValue ? 9f : 6f, dt));
            actor.head.localRotation = head * Quaternion.Euler(5f * emphasis + 0.6f * breath, 0f, 0f);

            // Hands: relaxed at the sides, lifting into an open gesture while speaking.
            gestureNow = Mathf.Lerp(gestureNow, Mathf.Clamp01(gesture), Ease(gesture > gestureNow ? 5f : 3f, dt));
            float g = gestureNow;
            float beat = Mathf.Sin(time * 3.1f) * 0.5f + Mathf.Sin(time * 4.7f + 0.8f) * 0.3f;
            if (!posed)
                actor.armR.localRotation = Quaternion.Euler(-(34f + 7f * beat) * g - 1.5f * breath, -14f * g, 5f + 9f * g + breath);
            actor.armL.localRotation = Quaternion.Euler(-(12f + 4f * beat) * g * 0.6f + 1.2f * breath, 6f * g, -5f - 4f * g - breath);

            // Blink every few seconds (sometimes twice), about 130 ms each.
            float now = Time.unscaledTime;
            if (now >= nextBlink)
            {
                blinkStart = now;
                nextBlink = now + (rng.NextDouble() < 0.2 ? 0.3f : 2.2f + (float)rng.NextDouble() * 3.4f);
            }
            float shut = blinkStart >= 0f ? Mathf.Sin(Mathf.PI * Mathf.Clamp01((now - blinkStart) / 0.13f)) : 0f;
            for (int i = 0; i < eyes.Length; i++)
                eyes[i].localScale = new Vector3(eyeScale[i].x, eyeScale[i].y * (1f - 0.9f * shut), eyeScale[i].z);
        }
    }

    Camera cine;
    readonly List<Behaviour> paused = new List<Behaviour>();
    Canvas canvas;
    Image fade, skipFill, captionRule;
    TMP_Text titleText, subText, captionText, skipText, prologueText, finaleText;
    RectTransform topBar, bottomBar;
    Volume lens;
    VolumeProfile lensProfile;
    DepthOfField dof;
    AudioSource score;
    float skipHeld;
    bool skipping;
    float bars;
    bool finaleHit;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        Playing = false;
        if (!Enabled || Object.FindAnyObjectByType<IntroCutscene>() != null)
            return;
        Playing = true;
        new GameObject("_IntroCutscene").AddComponent<IntroCutscene>();
    }

    IEnumerator Start()
    {
        BuildUi();
        fade.color = Color.black;
        HideGame();
        BuildLens();
        yield return null; // Let player and terrain startup finish before placing the actors.
        TakeCamera();
        yield return Conversation();
        StartScore();
        yield return Prologue("In the heart of a forgotten valley…", 3.2f);
        yield return Prologue("…the old ways of the hunt still live.", 3.2f);

        List<Shot> shots = PlanShots();
        for (int i = 0; i < shots.Count && !skipping; i++)
            yield return Play(shots[i], i == 0, i == shots.Count - 1);

        yield return FadeTo(1f, skipping ? 0.3f : 0.6f);
        Release();
        yield return FadeTo(0f, 0.9f);
        for (float t = 0f; t < 1.5f && score != null; t += Time.unscaledDeltaTime)
        {
            score.volume = Mathf.Lerp(score.volume, 0f, t / 1.5f);
            yield return null;
        }
        Destroy(gameObject);
    }

    // ---------------------------------------------------------------- shots

    List<Shot> PlanShots()
    {
        var shots = new List<Shot>();
        Transform body = PlayerView.Body();
        Vector3 player = body != null ? body.position : Vector3.zero;
        GameObject tent = GameObject.Find("FCP_Tent_Type1_Color1");
        Vector3 camp = tent != null ? tent.transform.position : player;

        CastleShop[] shops = Object.FindObjectsByType<CastleShop>(FindObjectsInactive.Exclude);
        Vector3 castle = Vector3.zero;
        foreach (CastleShop s in shops) castle += s.transform.position;
        bool hasCastle = shops.Length > 0;
        if (hasCastle) castle /= shops.Length;
        Vector3 toCastle = hasCastle ? Flat(castle - camp).normalized : Vector3.forward;
        Vector3 side = Vector3.Cross(Vector3.up, toCastle);
        Vector3 target = hasCastle ? castle : camp + toCastle * 300f;

        // 1. Aerial reveal: rising over the forest, the valley opening up, the title.
        Vector3 a0 = camp - toCastle * 260f - side * 90f + Vector3.up * 40f;
        shots.Add(new Shot
        {
            path = new[] { a0, a0 + toCastle * 90f + Vector3.up * 35f + side * 30f, a0 + toCastle * 200f + Vector3.up * 70f + side * 70f },
            look = new[] { camp + toCastle * 60f, Vector3.Lerp(camp, target, 0.6f), target },
            seconds = 9f, fov = 52f, focus = 400f, aperture = 11f,
            title = Title, subtitle = Credit
        });

        // 2. Low glide through the grass toward the castle.
        Vector3 g0 = camp + toCastle * 40f + side * 12f;
        shots.Add(new Shot
        {
            path = new[] { g0, g0 + toCastle * 25f - side * 6f, g0 + toCastle * 55f + side * 4f },
            look = new[] { target + Vector3.up * 20f, target + Vector3.up * 15f, target + Vector3.up * 10f },
            seconds = 6f, fov = 58f, groundHug = true, hugHeight = 1.1f, focus = 30f, aperture = 2.8f,
            caption = "A living valley, wild and unclaimed."
        });

        // 3. Crane over the castle town.
        if (hasCastle)
        {
            Vector3 c = castle + Vector3.up * 8f;
            Vector3 o = Quaternion.Euler(0f, -50f, 0f) * (-toCastle);
            shots.Add(new Shot
            {
                path = new[] { c + o * 120f + Vector3.up * 8f, c + Quaternion.Euler(0f, 30f, 0f) * o * 100f + Vector3.up * 35f, c + Quaternion.Euler(0f, 70f, 0f) * o * 90f + Vector3.up * 60f },
                look = new[] { c, c + Vector3.up * 4f, c },
                seconds = 6.5f, fov = 44f, focus = 100f, aperture = 8f,
                caption = "Trade your hides at the castle market."
            });
        }

        // 4. Telephoto on a living deer, focus pulled onto it.
        Animal deer = Nearest(camp, 500f);
        if (deer != null)
        {
            Vector3 d = deer.transform.position;
            Vector3 off = Flat(deer.transform.right).normalized;
            if (off.sqrMagnitude < 0.01f) off = side;
            Vector3 cam = d + off * 34f + Vector3.up * 1.6f;
            shots.Add(new Shot
            {
                path = new[] { cam - deer.transform.forward * 6f, cam, cam + deer.transform.forward * 6f },
                track = deer.transform, trackOffset = Vector3.up * 1f,
                seconds = 6.5f, fov = 16f, focus = 34f, aperture = 2f,
                caption = "Track.  Stalk.  Hunt."
            });
        }

        // 5. Skim low over the river.
        RiverWater river = null;
        foreach (RiverWater r in Object.FindObjectsByType<RiverWater>(FindObjectsInactive.Exclude))
            if (r != null && r.points != null && r.points.Length > 6 && r.halfWidth <= 60f) { river = r; break; }
        if (river != null)
        {
            int k = 0;
            float nd = float.MaxValue;
            for (int i = 0; i < river.points.Length; i++)
            {
                float dd = (river.points[i] - camp).sqrMagnitude;
                if (dd < nd) { nd = dd; k = i; }
            }
            int k0 = Mathf.Clamp(k - 6, 0, river.points.Length - 1), k1 = Mathf.Clamp(k, 0, river.points.Length - 1), k2 = Mathf.Clamp(k + 6, 0, river.points.Length - 1);
            Vector3 up = Vector3.up * 1.6f;
            Vector3 ahead = Flat(river.points[k2] - river.points[k0]).normalized;
            shots.Add(new Shot
            {
                path = new[] { river.points[k0] + up, river.points[k1] + up, river.points[k2] + up },
                look = new[] { river.points[k1] + ahead * 20f, river.points[k2] + ahead * 20f, river.points[k2] + ahead * 60f },
                seconds = 6f, fov = 62f, focus = 25f, aperture = 4f,
                caption = "Fish the river. Cook your catch by the fire."
            });
        }

        // 6. The stone circle: something older than the castle.
        if (WildLegends.CirclePosition != Vector3.zero)
        {
            Vector3 s = WildLegends.CirclePosition + Vector3.up * 2f;
            shots.Add(new Shot
            {
                path = new[] { s + new Vector3(30f, 6f, 0f), s + new Vector3(0f, 10f, 28f), s + new Vector3(-26f, 14f, 6f) },
                look = new[] { s, s, s + Vector3.up * 1f },
                seconds = 7f, fov = 40f, focus = 28f, aperture = 2.8f,
                caption = "Some legends are older than the castle…"
            });
        }

        // 7. The hermit's mountain.
        if (MountainHermit.SpawnPosition != Vector3.zero)
        {
            Vector3 h = MountainHermit.SpawnPosition + Vector3.up * 2f;
            Vector3 away = Flat(h - camp).normalized;
            Vector3 hs = Vector3.Cross(Vector3.up, away);
            shots.Add(new Shot
            {
                path = new[] { h - away * 90f + hs * 40f + Vector3.up * 30f, h - away * 60f + hs * 10f + Vector3.up * 20f },
                look = new[] { h, h + Vector3.up * 2f },
                seconds = 5.5f, fov = 38f, focus = 60f, aperture = 5.6f,
                caption = "…and someone on the mountain still remembers them."
            });
        }

        // 8. Down from the sky into the hunter's own eyes.
        Camera pc = PlayerView.GetCamera();
        Vector3 eye = pc != null ? pc.transform.position : player + Vector3.up * 1.6f;
        Vector3 view = pc != null ? pc.transform.forward : (body != null ? body.forward : toCastle);
        Vector3 back = -Flat(view).normalized;
        Vector3 ps = Vector3.Cross(Vector3.up, back);
        shots.Add(new Shot
        {
            path = new[] { eye + back * 40f + Vector3.up * 30f + ps * 20f, eye + back * 12f + Vector3.up * 6f + ps * 5f, eye },
            look = new[] { eye, eye + Flat(view).normalized * 6f, eye + view * 25f },
            seconds = 6.5f, fov = pc != null ? pc.fieldOfView : 60f, focus = 12f, aperture = 8f,
            finale = "BEGIN THE HUNT"
        });
        return shots;
    }

    static Animal Nearest(Vector3 from, float range)
    {
        Animal best = null;
        float bestD = range * range;
        foreach (Animal a in Object.FindObjectsByType<Animal>(FindObjectsInactive.Exclude))
        {
            if (a == null || a.Dead || a.kind == AnimalKind.Bird) continue;
            float d = (a.transform.position - from).sqrMagnitude * (a.kind == AnimalKind.Deer ? 0.35f : 1f);
            if (d < bestD) { bestD = d; best = a; }
        }
        return best;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    // Catmull-Rom through the points (clamped ends).
    static Vector3 Curve(Vector3[] p, float u)
    {
        if (p.Length == 1) return p[0];
        float f = Mathf.Clamp01(u) * (p.Length - 1);
        int i = Mathf.Min(Mathf.FloorToInt(f), p.Length - 2);
        float t = f - i;
        Vector3 p0 = p[Mathf.Max(0, i - 1)], p1 = p[i], p2 = p[i + 1], p3 = p[Mathf.Min(p.Length - 1, i + 2)];
        return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t * t + (-p0 + 3f * p1 - 3f * p2 + p3) * t * t * t);
    }

    // ---------------------------------------------------------------- playback

    void HideGame()
    {
        foreach (Canvas c in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
            if (c != canvas && c.isRootCanvas && c.enabled) { c.enabled = false; paused.Add(c); }
        foreach (MonoBehaviour b in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude))
        {
            if (b == null || !b.enabled) continue;
            if (b is PlayerMove || b is PlayerShoot || b is PlayerShotgun || b is CameraViewSwitcher || b is Inventory)
            {
                b.enabled = false;
                paused.Add(b);
            }
        }
    }

    void TakeCamera()
    {
        // Canvases created after the first pass (late HUD pieces) are hidden too.
        foreach (Canvas c in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
            if (c != canvas && c.isRootCanvas && c.enabled && !paused.Contains(c)) { c.enabled = false; paused.Add(c); }

        Camera playerCam = PlayerView.GetCamera();
        GameObject go = new GameObject("CutsceneCamera");
        go.transform.SetParent(transform, false);
        cine = go.AddComponent<Camera>();
        cine.depth = 100f;
        cine.nearClipPlane = 0.1f;
        GameCulling.ApplyToCamera(cine, minimap: false);
        UniversalAdditionalCameraData data = cine.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        data.antialiasingQuality = AntialiasingQuality.High;
        if (playerCam != null) { playerCam.enabled = false; paused.Add(playerCam); }
        // Villagers and horses decide whether to draw by distance from this camera now.
        GameCulling.ViewOverride = cine;
    }

    void Release()
    {
        foreach (Behaviour b in paused)
            if (b != null) b.enabled = true;
        paused.Clear();
        if (GameCulling.ViewOverride == cine) GameCulling.ViewOverride = null;
        if (cine != null) Destroy(cine.gameObject);
        if (lens != null) Destroy(lens.gameObject);
        if (lensProfile != null) Destroy(lensProfile);
        topBar.gameObject.SetActive(false);
        bottomBar.gameObject.SetActive(false);
        titleText.text = subText.text = captionText.text = skipText.text = finaleText.text = prologueText.text = "";
        captionRule.enabled = false;
        skipFill.enabled = false;
        Playing = false;
    }

    IEnumerator Conversation()
    {
        var stage = new GameObject("Hunter and daughter");
        stage.transform.SetParent(transform, false);
        Vector3 center = WorldGround.Snap(PlayerView.Position() + Vector3.forward * 6f);
        var materials = new List<Material>();
        Material Tint(Color color)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = color };
            materials.Add(mat);
            return mat;
        }
        Material earth = Tint(new Color(0.17f, 0.10f, 0.08f));
        Material linen = Tint(new Color(0.87f, 0.82f, 0.70f));
        Material navy = Tint(new Color(0.10f, 0.14f, 0.20f));
        Material copper = Tint(new Color(0.59f, 0.23f, 0.09f));
        Material scarlet = Tint(new Color(0.64f, 0.13f, 0.09f));
        void Detail(Transform parent, string name, Vector3 position, Vector3 scale, Material material, float tilt = 0f)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            part.name = name;
            Destroy(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            part.transform.localRotation = Quaternion.Euler(0f, 0f, tilt);
            part.GetComponent<Renderer>().sharedMaterial = material;
        }
        var palette = new Villager.Palette {
            skin = new[] { Tint(new Color(0.78f, 0.56f, 0.42f)) },
            hair = new[] { earth }, dark = earth, wood = earth, metal = earth,
            trousers = new[] { earth }, straw = Tint(new Color(0.47f, 0.35f, 0.18f))
        };
        Villager Actor(bool daughter)
        {
            palette.cloth = new[] { daughter ? linen : navy };
            palette.hair = new[] { daughter ? copper : earth };
            float side = daughter ? -1f : 1f;
            Vector3 feet = WorldGround.Snap(center + Vector3.right * side * 0.83f);
            var actor = Villager.Create(stage.transform, feet, Quaternion.LookRotation(new Vector3(-side * 0.65f, 0f, -1f)),
                Villager.Role.Wanderer, palette, new System.Random(daughter ? 3 : 9), daughter ? "Daughter" : "Father");
            actor.enabled = false;
            actor.transform.localScale = Vector3.one * (daughter ? 0.89f : 1.04f);
            if (daughter)
            {
                Detail(actor.head, "Ponytail", new Vector3(0f, 0.11f, -0.17f), new Vector3(0.135f, 0.29f, 0.12f), copper);
                Detail(actor.body, "Scarf", new Vector3(0f, 1.48f, 0f), new Vector3(0.28f, 0.095f, 0.24f), scarlet);
                Detail(actor.body, "Scarf end", new Vector3(0.053f, 1.37f, 0.134f), new Vector3(0.065f, 0.215f, 0.035f), scarlet, 18f);
                for (int stripe = 0; stripe < 5; stripe++)
                    Detail(actor.body, "Shirt stripe", new Vector3(0f, 1.05f + stripe * 0.048f, 0f),
                        new Vector3(0.427f, 0.019f, 0.308f), navy);
            }
            else
            {
                Detail(actor.body, "Shirt front", new Vector3(0f, 1.34f, 0.132f), new Vector3(0.15f, 0.26f, 0.05f), linen);
                Detail(actor.body, "Tie", new Vector3(0f, 1.34f, 0.16f), new Vector3(0.042f, 0.195f, 0.02f), navy);
                for (int lapel = -1; lapel <= 1; lapel += 2)
                    Detail(actor.body, "Jacket lapel", new Vector3(lapel * 0.075f, 1.33f, 0.145f),
                        new Vector3(0.052f, 0.26f, 0.039f), navy, -lapel * 22f);
            }
            return actor;
        }
        Transform Mouth(Villager actor)
        {
            GameObject mouth = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            mouth.name = "Mouth";
            Destroy(mouth.GetComponent<Collider>());
            mouth.transform.SetParent(actor.head, false);
            mouth.transform.localPosition = new Vector3(0f, 0.093f, 0.127f);
            mouth.transform.localScale = new Vector3(0.064f, 0.01f, 0.017f);
            mouth.GetComponent<Renderer>().sharedMaterial = earth;
            return mouth.transform;
        }
        Villager daughter = Actor(true), father = Actor(false);
        Transform daughterMouth = Mouth(daughter), fatherMouth = Mouth(father);
        var voice = stage.AddComponent<AudioSource>();
        voice.playOnAwake = false;
        float[] samples = new float[256];
        string[] lines = {
            "Have you tried throwing with your other arm instead?",
            "If you could hit the Paintress directly, this would actually be useful.",
            "You know, hobbies don't always have to be useful.",
            "I'm enjoying the usefulness of today and readying my usefulness for tomorrow."
        };
        Vector3 eyes = (daughter.head.position + father.head.position) * 0.5f + Vector3.up * 0.14f;
        var fill = new GameObject("Conversation fill").AddComponent<Light>();
        fill.transform.SetParent(stage.transform, false);
        fill.transform.position = eyes + new Vector3(-0.6f, 1.3f, -1.9f);
        fill.type = LightType.Point;
        fill.color = new Color(1f, 0.87f, 0.72f);
        fill.intensity = 2f;
        fill.range = 6f;
        Vector3 wide = eyes + new Vector3(0f, 0.04f, -2.9f);
        cine.transform.SetPositionAndRotation(wide, Quaternion.LookRotation(eyes - wide));
        cine.fieldOfView = 39f;
        dof.focusDistance.value = 2.9f;
        RectTransform subtitle = prologueText.rectTransform;
        Vector2 originalMin = subtitle.anchorMin, originalMax = subtitle.anchorMax;
        subtitle.anchorMin = new Vector2(0.10f, 0.04f);
        subtitle.anchorMax = new Vector2(0.90f, 0.23f);
        prologueText.outlineWidth = 0.15f;
        var her = new Performer(daughter, daughterMouth, 0.31f);
        var him = new Performer(father, fatherMouth, 1.73f);
        yield return OpeningThrow(stage.transform, him, her, earth, eyes);
        // Facing each other: she turns left toward him and looks up a little, he turns right and looks down.
        Vector3 herToHim = new Vector3(-3f, -27f, 0f), himToHer = new Vector3(4f, 27f, 0f);
        float level = 0f;
        for (int i = 0; i < lines.Length && !skipping; i++)
        {
            bool girl = i < 2;
            Performer speaker = girl ? her : him;
            Performer listener = girl ? him : her;
            voice.clip = Resources.Load<AudioClip>("VillagerVoices/Opening" + i);
            voice.panStereo = girl ? -0.15f : 0.15f;
            if (voice.clip != null) voice.Play();
            float duration = voice.clip != null ? voice.clip.length : 4.8f;
            prologueText.text = lines[i];
            prologueText.alpha = 1f;
            bool twoShot = i == 0 || i == 3;
            Vector3 focus = twoShot ? eyes : Vector3.Lerp(eyes, speaker.actor.head.position + Vector3.up * 0.12f, 0.78f);
            Vector3 cameraPoint = twoShot ? wide : focus + new Vector3(girl ? 0.60f : -0.60f, 0.03f, -1.65f);
            cine.transform.SetPositionAndRotation(cameraPoint, Quaternion.LookRotation(focus - cameraPoint));
            dof.focusDistance.value = Vector3.Distance(focus, cameraPoint);
            // A short beat after each line so the reply doesn't tread on it.
            float hold = duration + 0.35f;
            for (float t = 0f; t < hold && !skipping; t += Time.unscaledDeltaTime)
            {
                UpdateSkip();
                float dt = Time.unscaledDeltaTime;
                float loud = 0f;
                if (voice.isPlaying)
                {
                    voice.GetOutputData(samples, 0);
                    float sum = 0f;
                    foreach (float sample in samples) sum += sample * sample;
                    loud = Mathf.Clamp01(7f * Mathf.Sqrt(sum / samples.Length));
                }
                level = Mathf.Lerp(level, loud, 1f - Mathf.Exp(-3f * dt)); // phrase energy, for the hands
                float u = Mathf.Clamp01(t / duration);
                float arc = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.15f, u)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.85f, 1f, u)));

                speaker.talk = loud;
                speaker.gesture = arc * Mathf.Lerp(girl ? 0.55f : 0.35f, 1f, level);
                Vector3 toOther = girl ? herToHim : himToHer;
                // The speaker looks at the other person, with a brief glance away mid-sentence as people do.
                float aside = Mathf.Sin(Mathf.PI * Mathf.InverseLerp(0.35f, 0.6f, u)) * (twoShot ? 0f : 1f);
                speaker.headEuler = toOther + new Vector3(-2f * aside, -Mathf.Sign(toOther.y) * 14f * aside, (girl ? 2f : -2f) * arc);
                speaker.headWorld = null;

                listener.talk = 0f;
                listener.gesture = 0f;
                Vector3 back = girl ? himToHer : herToHim;
                // The listener nods once at the end of a phrase and tilts their head while listening.
                float nod = Mathf.Sin(Mathf.PI * Mathf.InverseLerp(0.72f, 0.92f, u));
                listener.headEuler = back + new Vector3(4f * nod, 0f, (girl ? -3f : 3f) * arc);
                listener.headWorld = null;

                her.Tick(dt);
                him.Tick(dt);
                yield return null;
            }
        }
        voice.Stop();
        her.talk = him.talk = her.gesture = him.gesture = 0f;
        Vector3 listening = her.headEuler;
        // Let her take in the last line before the valley prologue begins.
        for (float t = 0f; t < 1.1f && !skipping; t += Time.unscaledDeltaTime)
        {
            UpdateSkip();
            float nod = Mathf.Sin(Mathf.PI * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.18f, 0.95f, t)));
            her.headEuler = listening + new Vector3(6f * nod, 0f, 0f);
            her.Tick(Time.unscaledDeltaTime);
            him.Tick(Time.unscaledDeltaTime);
            prologueText.alpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.15f, 0.7f, t));
            yield return null;
        }
        prologueText.alpha = 0f;
        subtitle.anchorMin = originalMin;
        subtitle.anchorMax = originalMax;
        prologueText.outlineWidth = 0f;
        yield return FadeTo(1f, skipping ? 0.15f : 0.5f);
        stage.SetActive(false);
        Destroy(stage);
        foreach (Material mat in materials) Destroy(mat);
    }

    IEnumerator OpeningThrow(Transform stage, Performer him, Performer her, Material stone, Vector3 eyes)
    {
        Villager father = him.actor, daughter = her.actor;
        him.posed = true;
        Quaternion rest = father.transform.rotation;
        Vector3 direction = new Vector3(1f, 0f, 0.35f).normalized;
        Quaternion aim = Quaternion.LookRotation(direction);
        father.transform.rotation = aim;
        GameObject pebble = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        pebble.name = "Skipping stone";
        Destroy(pebble.GetComponent<Collider>());
        pebble.GetComponent<Renderer>().sharedMaterial = stone;
        pebble.transform.SetParent(father.armR, false);
        pebble.transform.localPosition = new Vector3(0f, -0.59f, 0.055f);
        pebble.transform.localScale = new Vector3(0.12f, 0.083f, 0.10f);
        Vector3 frame = eyes + Vector3.right * 1.05f - Vector3.up * 0.48f;
        cine.transform.position = frame + new Vector3(0.2f, 0.7f, -5.2f);
        cine.transform.LookAt(frame);
        dof.focusDistance.value = Vector3.Distance(frame, cine.transform.position);
        // She watches his hand as he winds up; he looks out to where the stone will go.
        him.headEuler = new Vector3(6f, 0f, 0f);
        her.headEuler = new Vector3(4f, -30f, 0f);
        Coroutine fadeIn = StartCoroutine(FadeTo(0f, 0.55f));
        for (float t = 0f; t < 0.55f; t += Time.unscaledDeltaTime)
        {
            her.Tick(Time.unscaledDeltaTime);
            him.Tick(Time.unscaledDeltaTime);
            yield return null;
        }
        yield return fadeIn;

        Quaternion cock = Quaternion.Euler(68f, -18f, 58f);
        Quaternion reach = Quaternion.Euler(-105f, -5f, 14f);
        for (float t = 0f; t < 0.9f && !skipping; t += Time.unscaledDeltaTime)
        {
            UpdateSkip();
            float wind = Mathf.SmoothStep(0f, 1f, t / 0.66f);
            float drive = Mathf.Clamp01((t - 0.66f) / 0.24f);
            float snap = drive * drive * (3f - 2f * drive);
            father.armR.localRotation = Quaternion.Slerp(Quaternion.Slerp(Quaternion.identity, cock, wind), reach, snap);
            // Hips lead the arm: the body coils back, then uncoils and leans into the throw.
            father.body.localRotation = Quaternion.Euler(6f * snap, Mathf.Lerp(-22f * wind, 18f, snap), -4f * wind * (1f - snap));
            him.headEuler = new Vector3(6f - 4f * snap, 10f * wind * (1f - snap), 0f);
            her.headWorld = Quaternion.LookRotation(father.armR.position + Vector3.down * 0.5f - daughter.head.position);
            her.Tick(Time.unscaledDeltaTime);
            him.Tick(Time.unscaledDeltaTime);
            yield return null;
        }
        father.armR.localRotation = reach;
        pebble.transform.SetParent(stage, true);
        Vector3 release = pebble.transform.position;
        Vector3 land = WorldGround.Snap(father.transform.position + direction * 2.9f) + Vector3.up * 0.045f;
        for (float t = 0f; t < 1.30f && !skipping; t += Time.unscaledDeltaTime)
        {
            UpdateSkip();
            float flight = Mathf.Clamp01(t / 0.88f);
            pebble.transform.position = Vector3.Lerp(release, land, flight) + Vector3.up * (2.7f * flight * (1f - flight));
            pebble.transform.rotation = Quaternion.AngleAxis(320f * flight, Vector3.forward);
            float settle = Mathf.SmoothStep(0f, 1f, t / 1.25f);
            father.armR.localRotation = Quaternion.Slerp(reach, Quaternion.identity, settle);
            father.body.localRotation = Quaternion.Euler(0f, 18f * (1f - settle), 0f);
            father.transform.rotation = Quaternion.Slerp(aim, rest, Mathf.SmoothStep(0f, 1f, (t - 0.55f) / 0.75f));
            // Both follow the stone; their eyes lag behind it a little, like real eyes do.
            her.headWorld = Quaternion.LookRotation(pebble.transform.position - daughter.head.position);
            him.headWorld = t < 0.9f ? Quaternion.LookRotation(pebble.transform.position - father.head.position) : (Quaternion?)null;
            him.headEuler = new Vector3(5f, 0f, 0f);
            her.Tick(Time.unscaledDeltaTime);
            him.Tick(Time.unscaledDeltaTime);
            yield return null;
        }
        father.transform.rotation = rest;
        father.body.localRotation = father.armR.localRotation = Quaternion.identity;
        pebble.transform.position = land;
        // Hand both back to the conversation; their heads blend over instead of snapping.
        him.posed = false;
        her.headWorld = him.headWorld = null;
    }

    IEnumerator Prologue(string line, float seconds, string speaker = null)
    {
        prologueText.text = speaker == null ? line : $"<size=65%><b>{speaker}</b></size>\n{line}";
        for (float t = 0f; t < seconds && !skipping; t += Time.unscaledDeltaTime)
        {
            prologueText.alpha = Mathf.Clamp01(t / 0.9f) * Mathf.Clamp01((seconds - t) / 0.7f);
            UpdateSkip();
            yield return null;
        }
        prologueText.alpha = 0f;
    }

    IEnumerator Play(Shot s, bool first, bool last)
    {
        titleText.text = s.title ?? "";
        subText.text = s.subtitle ?? "";
        captionText.text = s.caption ?? "";
        finaleText.text = s.finale ?? "";
        titleText.maxVisibleCharacters = 0;
        Place(s, 0f);
        if (first) Timpani();
        yield return FadeTo(0f, first ? 1.6f : 0.45f);

        for (float t = 0f; t < s.seconds && !skipping; t += Time.unscaledDeltaTime)
        {
            float u = Mathf.Clamp01(t / s.seconds);
            Place(s, u);

            float outFade = Mathf.Clamp01((s.seconds - t - 0.3f) / 0.6f);
            // Title: letters drawn in one by one, spacing settling.
            if (s.title != null)
            {
                titleText.maxVisibleCharacters = Mathf.FloorToInt(Mathf.Clamp01((t - 1.2f) / 1.6f) * s.title.Length);
                titleText.alpha = outFade;
                titleText.characterSpacing = Mathf.Lerp(40f, 20f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 1.2f) / 3f)));
                subText.alpha = Mathf.Clamp01((t - 3.4f) / 0.9f) * outFade;
            }
            // Lower-third caption with a gold rule that draws out.
            float capIn = Mathf.Clamp01((t - 0.7f) / 0.7f);
            captionText.alpha = s.caption != null ? capIn * outFade : 0f;
            captionText.rectTransform.anchoredPosition = new Vector2(Mathf.Lerp(-30f, 0f, capIn), 0f);
            captionRule.enabled = s.caption != null;
            captionRule.rectTransform.sizeDelta = new Vector2(Mathf.Lerp(0f, 420f, capIn) * outFade, 2f);
            if (s.finale != null)
            {
                float f = Mathf.Clamp01((t - (s.seconds - 2.6f)) / 0.8f);
                finaleText.alpha = f;
                finaleText.characterSpacing = Mathf.Lerp(50f, 24f, f);
                if (f > 0f && !finaleHit) { finaleHit = true; Timpani(); }
            }
            UpdateBars(last && t > s.seconds - 1.2f ? 0f : 1f);
            UpdateSkip();
            yield return null;
        }

        if (!last && !skipping)
            yield return FadeTo(1f, 0.35f);
    }

    void Place(Shot s, float u)
    {
        if (cine == null) return;
        float e = u * u * (3f - 2f * u);
        Vector3 pos = Curve(s.path, e);
        if (s.groundHug && WorldGround.TryGetGround(pos, out Vector3 hg, out _))
            pos.y = hg.y + s.hugHeight;
        if (WorldGround.TryGetGround(pos, out Vector3 g, out _) && pos.y < g.y + 0.9f)
            pos.y = g.y + 0.9f;
        // Breath of a hand-held camera.
        float tt = Time.unscaledTime;
        pos += new Vector3(Mathf.PerlinNoise(tt * 0.25f, 0f) - 0.5f, Mathf.PerlinNoise(0f, tt * 0.25f) - 0.5f, 0f) * 0.25f;

        Vector3 look = s.track != null ? s.track.position + s.trackOffset : Curve(s.look, e);
        cine.transform.position = pos;
        if ((look - pos).sqrMagnitude > 0.01f)
        {
            Quaternion want = Quaternion.LookRotation(look - pos, Vector3.up);
            // A tracked subject is followed with a slight lag, like a real operator.
            cine.transform.rotation = s.track != null && u > 0f
                ? Quaternion.Slerp(cine.transform.rotation, want, Time.unscaledDeltaTime * 4f)
                : want;
        }
        cine.fieldOfView = s.fov;

        if (dof != null)
        {
            float focus = s.track != null ? Vector3.Distance(pos, look) : s.focus > 0f ? s.focus : Vector3.Distance(pos, look);
            dof.focusDistance.value = Mathf.Lerp(dof.focusDistance.value, focus, u <= 0f ? 1f : Time.unscaledDeltaTime * 3f);
            dof.aperture.value = s.aperture;
            dof.focalLength.value = Mathf.Clamp(24f / Mathf.Tan(s.fov * 0.5f * Mathf.Deg2Rad), 20f, 200f);
        }
    }

    void UpdateBars(float target)
    {
        bars = Mathf.MoveTowards(bars, target, Time.unscaledDeltaTime * 1.2f);
        float h = Mathf.SmoothStep(0f, 1f, bars) * 130f;
        topBar.sizeDelta = new Vector2(0f, h);
        bottomBar.sizeDelta = new Vector2(0f, h);
    }

    void UpdateSkip()
    {
        Keyboard kb = Keyboard.current;
        if (GamePause.Active || (kb != null && (kb.enterKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)))
        {
            skipping = true;
            return;
        }
        bool held = kb != null && kb.spaceKey.isPressed;
        skipHeld = held ? skipHeld + Time.unscaledDeltaTime : Mathf.Max(0f, skipHeld - Time.unscaledDeltaTime * 2f);
        skipFill.fillAmount = Mathf.Clamp01(skipHeld / 0.8f);
        if (skipHeld >= 0.8f)
            skipping = true;
    }

    IEnumerator FadeTo(float target, float seconds)
    {
        float start = fade.color.a;
        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
        {
            fade.color = new Color(0f, 0f, 0f, Mathf.Lerp(start, target, t / seconds));
            if (cine != null) UpdateSkip();
            yield return null;
        }
        fade.color = new Color(0f, 0f, 0f, target);
    }

    // ---------------------------------------------------------------- lens

    void BuildLens()
    {
        lensProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        dof = lensProfile.Add<DepthOfField>(true);
        dof.mode.Override(DepthOfFieldMode.Bokeh);
        dof.focusDistance.Override(50f);
        dof.aperture.Override(5.6f);
        dof.focalLength.Override(50f);
        Vignette v = lensProfile.Add<Vignette>(true);
        v.intensity.Override(0.3f);
        v.smoothness.Override(0.5f);
        GameObject go = new GameObject("CutsceneLens");
        go.transform.SetParent(transform, false);
        lens = go.AddComponent<Volume>();
        lens.isGlobal = true;
        lens.priority = 80f;
        lens.sharedProfile = lensProfile;
    }

    // ---------------------------------------------------------------- score

    const int Rate = 44100;
    float[] scoreData;

    void StartScore()
    {
        score = gameObject.AddComponent<AudioSource>();
        score.spatialBlend = 0f;
        score.volume = 0.55f;
        scoreData = ComposeScore(64f);
        AudioClip clip = AudioClip.Create("IntroScore", scoreData.Length, 1, Rate, false);
        clip.SetData(scoreData, 0);
        score.clip = clip;
        score.Play();
    }

    // An original score: a D-minor string pad that swells, a sparse piano line, low pulses.
    static float[] ComposeScore(float seconds)
    {
        int n = (int)(Rate * seconds);
        float[] d = new float[n];
        // Chords (root frequencies): Dm, Bb, F, C, Dm, Gm, Bb, A.
        float[][] chords =
        {
            new[] { 73.42f, 110f, 174.61f, 220f }, new[] { 58.27f, 116.54f, 146.83f, 233.08f },
            new[] { 87.31f, 130.81f, 174.61f, 220f }, new[] { 65.41f, 130.81f, 164.81f, 196f },
            new[] { 73.42f, 110f, 174.61f, 220f }, new[] { 98f, 146.83f, 196f, 233.08f },
            new[] { 58.27f, 116.54f, 174.61f, 233.08f }, new[] { 55f, 110f, 164.81f, 220f },
        };
        float chordLen = 8f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            int c = Mathf.Min(chords.Length - 1, (int)(t / chordLen));
            float local = t - c * chordLen;
            float swell = Mathf.Clamp01(t / 6f) * (0.75f + 0.25f * Mathf.Sin(t * 0.6f));
            float xf = Mathf.Clamp01(local / 1.5f);
            float s = 0f;
            float[] cur = chords[c], prev = chords[Mathf.Max(0, c - 1)];
            for (int k = 0; k < 4; k++)
            {
                float f = Mathf.Lerp(prev[k], cur[k], xf);
                // Slightly detuned pair per voice = string ensemble.
                s += (Mathf.Sin(2f * Mathf.PI * f * t) + Mathf.Sin(2f * Mathf.PI * f * 1.004f * t + 1f)) * 0.5f / (1f + k * 0.4f);
            }
            float end = Mathf.Clamp01((seconds - t) / 4f);
            d[i] = s * 0.11f * swell * end;
        }

        // Piano line: soft plucked notes over the chords.
        float[] melody = { 293.66f, 349.23f, 440f, 392f, 349.23f, 293.66f, 261.63f, 293.66f, 349.23f, 392f, 440f, 466.16f, 440f, 392f, 349.23f, 329.63f };
        for (int m = 0; m < melody.Length; m++)
        {
            float start = 6.5f + m * 3.2f;
            AddPluck(d, start, melody[m], 0.18f);
            AddPluck(d, start + 1.6f, melody[m] * 0.5f, 0.08f);
        }

        // Low pulses like a distant drum, building toward the end.
        for (float beat = 8f; beat < seconds - 3f; beat += 2f)
            AddDrum(d, beat, 0.12f + 0.25f * Mathf.Clamp01((beat - 8f) / 40f));
        return d;
    }

    static void AddPluck(float[] d, float start, float f, float amp)
    {
        int s0 = (int)(start * Rate);
        int len = (int)(2.6f * Rate);
        for (int i = 0; i < len && s0 + i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float env = (1f - Mathf.Exp(-t * 300f)) * Mathf.Exp(-t * 2.2f);
            float v = Mathf.Sin(2f * Mathf.PI * f * t) + 0.35f * Mathf.Sin(2f * Mathf.PI * f * 2f * t) * Mathf.Exp(-t * 4f)
                      + 0.12f * Mathf.Sin(2f * Mathf.PI * f * 3f * t) * Mathf.Exp(-t * 7f);
            d[s0 + i] += v * env * amp;
        }
    }

    static void AddDrum(float[] d, float start, float amp)
    {
        int s0 = (int)(start * Rate);
        int len = (int)(1.2f * Rate);
        System.Random r = new System.Random(s0);
        for (int i = 0; i < len && s0 + i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float f = Mathf.Lerp(90f, 48f, Mathf.Clamp01(t * 6f));
            float env = (1f - Mathf.Exp(-t * 500f)) * Mathf.Exp(-t * 4f);
            float noise = ((float)r.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 40f) * 0.3f;
            d[s0 + i] += (Mathf.Sin(2f * Mathf.PI * f * t) + noise) * env * amp;
        }
    }

    // A big timpani hit layered over whatever is playing (title, finale).
    void Timpani()
    {
        if (score == null) return;
        AudioClip hit = AudioClip.Create("Timpani", (int)(Rate * 2.5f), 1, Rate, false);
        float[] d = new float[(int)(Rate * 2.5f)];
        AddDrum(d, 0f, 0.9f);
        AddDrum(d, 0.02f, 0.4f);
        hit.SetData(d, 0);
        score.PlayOneShot(hit, 0.9f);
    }

    // ---------------------------------------------------------------- UI

    void BuildUi()
    {
        GameObject go = new GameObject("CutsceneCanvas", typeof(Canvas), typeof(CanvasScaler));
        go.transform.SetParent(transform, false);
        canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        CanvasScaler scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        topBar = Bar("Top", 1f);
        bottomBar = Bar("Bottom", 0f);

        titleText = Label("Title", 104f, new Vector2(0.5f, 0.57f), FontStyles.Bold, TextAlignmentOptions.Center);
        subText = Label("Subtitle", 22f, new Vector2(0.5f, 0.47f), FontStyles.Normal, TextAlignmentOptions.Center);
        subText.characterSpacing = 12f;
        subText.color = new Color(0.96f, 0.82f, 0.55f);
        prologueText = Label("Prologue", 38f, new Vector2(0.5f, 0.5f), FontStyles.Italic, TextAlignmentOptions.Center);
        prologueText.color = new Color(0.92f, 0.9f, 0.85f);
        RectTransform prologueRect = prologueText.rectTransform;
        prologueRect.anchorMin = new Vector2(0.12f, 0.25f);
        prologueRect.anchorMax = new Vector2(0.88f, 0.75f);
        prologueRect.offsetMin = prologueRect.offsetMax = Vector2.zero;
        finaleText = Label("Finale", 70f, new Vector2(0.5f, 0.5f), FontStyles.Bold, TextAlignmentOptions.Center);

        captionText = Label("Caption", 30f, new Vector2(0.08f, 0.2f), FontStyles.Italic, TextAlignmentOptions.Left);
        captionText.rectTransform.pivot = new Vector2(0f, 0.5f);
        captionText.characterSpacing = 3f;
        captionRule = new GameObject("CaptionRule", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        captionRule.transform.SetParent(canvas.transform, false);
        captionRule.color = new Color(0.96f, 0.77f, 0.4f, 0.95f);
        RectTransform rr = captionRule.rectTransform;
        rr.anchorMin = rr.anchorMax = new Vector2(0.08f, 0.17f);
        rr.pivot = new Vector2(0f, 0.5f);
        rr.sizeDelta = new Vector2(0f, 2f);
        captionRule.enabled = false;

        skipText = Label("Skip", 16f, new Vector2(0.9f, 0.055f), FontStyles.Normal, TextAlignmentOptions.Center);
        skipText.text = "HOLD SPACE TO SKIP";
        skipText.characterSpacing = 8f;
        skipText.color = new Color(1f, 1f, 1f, 0.55f);
        skipFill = new GameObject("SkipFill", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        skipFill.transform.SetParent(canvas.transform, false);
        RectTransform fr = skipFill.rectTransform;
        fr.anchorMin = fr.anchorMax = new Vector2(0.9f, 0.038f);
        fr.sizeDelta = new Vector2(220f, 3f);
        skipFill.color = new Color(0.96f, 0.77f, 0.4f, 0.9f);
        skipFill.type = Image.Type.Filled;
        skipFill.fillMethod = Image.FillMethod.Horizontal;
        skipFill.fillAmount = 0f;

        fade = new GameObject("Fade", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        fade.transform.SetParent(canvas.transform, false);
        RectTransform r = fade.rectTransform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
        fade.raycastTarget = false;
        // Prologue sits above the black.
        prologueText.transform.SetAsLastSibling();
    }

    RectTransform Bar(string name, float y)
    {
        Image img = new GameObject(name + "Bar", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        img.transform.SetParent(canvas.transform, false);
        img.color = Color.black;
        RectTransform r = img.rectTransform;
        r.anchorMin = new Vector2(0f, y);
        r.anchorMax = new Vector2(1f, y);
        r.pivot = new Vector2(0.5f, y);
        r.sizeDelta = Vector2.zero;
        r.anchoredPosition = Vector2.zero;
        return r;
    }

    TMP_Text Label(string name, float size, Vector2 anchor, FontStyles style, TextAlignmentOptions align)
    {
        TextMeshProUGUI t = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        t.transform.SetParent(canvas.transform, false);
        t.fontSize = size;
        t.fontStyle = style;
        t.alignment = align;
        t.color = Color.white;
        t.raycastTarget = false;
        t.alpha = 0f;
        RectTransform r = t.rectTransform;
        r.anchorMin = r.anchorMax = anchor;
        r.sizeDelta = new Vector2(1700f, size * 1.7f);
        return t;
    }
}
