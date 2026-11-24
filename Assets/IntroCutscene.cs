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
///   - over black, the opening lines fade in as the music rises;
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
        StartScore();

        // Prologue over black while the world finishes building behind it.
        yield return Prologue("In the heart of a forgotten valley…", 3.2f);
        yield return Prologue("…the old ways of the hunt still live.", 3.2f);

        TakeCamera();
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
        cine.farClipPlane = 3000f;
        UniversalAdditionalCameraData data = cine.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        data.antialiasingQuality = AntialiasingQuality.High;
        if (playerCam != null) { playerCam.enabled = false; paused.Add(playerCam); }
    }

    void Release()
    {
        foreach (Behaviour b in paused)
            if (b != null) b.enabled = true;
        paused.Clear();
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

    IEnumerator Prologue(string line, float seconds)
    {
        prologueText.text = line;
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
