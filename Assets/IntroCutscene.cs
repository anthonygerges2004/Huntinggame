using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// Opening cutscene. Letterboxed camera flights over the real game world: the valley from the
/// air with the title and credits, the castle town, wildlife, the river, and finally a push-in to
/// the hunter at camp that hands over to the player's own camera. Built from whatever the world
/// holds (castle, nearest deer, the river, the camp), so it always shows the live game.
/// Hold SPACE (or press Enter) to skip.
/// </summary>
public class IntroCutscene : MonoBehaviour
{
    public const bool Enabled = true;
    public const string Title = "HUNTING GROUNDS";
    public const string Credit = "A GAME BY JOSEPH CHAMOUN & ANTHONY GERGES";

    public static bool Playing { get; private set; }

    struct Shot
    {
        public Vector3 from, to, lookFrom, lookTo;
        public float seconds, fov;
        public string caption, title, subtitle;
    }

    Camera cine;
    Camera playerCam;
    readonly List<Behaviour> paused = new List<Behaviour>();
    Canvas canvas;
    Image fade, skipFill;
    TMP_Text titleText, subText, captionText, skipText;
    RectTransform topBar, bottomBar;
    float skipHeld;
    bool skipping;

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
        // Let the world finish building (terrain, forests, animals) behind the black screen.
        yield return new WaitForSecondsRealtime(1.2f);

        TakeOver();
        List<Shot> shots = PlanShots();
        for (int i = 0; i < shots.Count && !skipping; i++)
            yield return Play(shots[i], i == 0, i == shots.Count - 1);

        yield return FadeTo(1f, 0.35f);
        Release();
        yield return FadeTo(0f, 0.6f);
        Destroy(gameObject);
    }

    // ---------------------------------------------------------------- world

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

        // 1. The valley from the air, with the title.
        Vector3 high = camp - toCastle * 120f + Vector3.up * 95f;
        shots.Add(new Shot
        {
            from = high - side * 60f, to = high + side * 60f + toCastle * 60f,
            lookFrom = camp + toCastle * 250f, lookTo = (hasCastle ? castle : camp + toCastle * 300f),
            seconds = 7.5f, fov = 55f, title = Title, subtitle = Credit
        });

        // 2. The castle town.
        if (hasCastle)
        {
            Vector3 c = castle + Vector3.up * 10f;
            shots.Add(new Shot
            {
                from = c + Quaternion.Euler(0f, -35f, 0f) * (-toCastle * 140f) + Vector3.up * 45f,
                to = c + Quaternion.Euler(0f, 25f, 0f) * (-toCastle * 110f) + Vector3.up * 30f,
                lookFrom = c, lookTo = c, seconds = 6f, fov = 45f,
                caption = "A living valley. Trade at the castle market."
            });
        }

        // 3. Wildlife: the nearest deer (or any animal), low and close.
        Animal subject = null;
        float best = 450f * 450f;
        foreach (Animal a in Object.FindObjectsByType<Animal>(FindObjectsInactive.Exclude))
        {
            if (a == null || a.Dead || a.kind == AnimalKind.Bird) continue;
            float d = (a.transform.position - camp).sqrMagnitude;
            if (a.kind == AnimalKind.Deer) d *= 0.4f; // prefer deer
            if (d < best) { best = d; subject = a; }
        }
        if (subject != null)
        {
            Vector3 a = subject.transform.position + Vector3.up * 1f;
            Vector3 off = Flat(subject.transform.right).normalized;
            if (off.sqrMagnitude < 0.01f) off = side;
            shots.Add(new Shot
            {
                from = a + off * 16f - subject.transform.forward * 6f + Vector3.up * 1.2f,
                to = a + off * 10f + subject.transform.forward * 4f + Vector3.up * 0.8f,
                lookFrom = a, lookTo = a, seconds = 6f, fov = 32f,
                caption = "Track. Stalk. Hunt."
            });
        }

        // 4. The river.
        RiverWater river = null;
        foreach (RiverWater r in Object.FindObjectsByType<RiverWater>(FindObjectsInactive.Exclude))
            if (r != null && r.points != null && r.points.Length > 1 && r.halfWidth <= 60f) { river = r; break; }
        if (river != null)
        {
            int k = 0;
            float nd = float.MaxValue;
            for (int i = 0; i < river.points.Length; i++)
            {
                float d = (river.points[i] - camp).sqrMagnitude;
                if (d < nd) { nd = d; k = i; }
            }
            int k2 = Mathf.Min(river.points.Length - 1, k + 4);
            int k0 = Mathf.Max(0, k - 4);
            Vector3 p0 = river.points[k0], p1 = river.points[k2];
            Vector3 along = Flat(p1 - p0).normalized;
            Vector3 bank = Vector3.Cross(Vector3.up, along) * (river.halfWidth + 6f);
            shots.Add(new Shot
            {
                from = p0 + bank + Vector3.up * 3f, to = p1 + bank * 0.6f + Vector3.up * 2f,
                lookFrom = river.points[k], lookTo = p1 + along * 30f, seconds = 6f, fov = 50f,
                caption = "Fish the river. Cook your catch by the fire."
            });
        }

        // 5. Back to camp: glide down into the player's own view and hand over seamlessly.
        Camera pc = PlayerView.GetCamera();
        Vector3 eye = pc != null ? pc.transform.position : player + Vector3.up * 1.6f;
        Vector3 view = pc != null ? pc.transform.forward : (body != null ? body.forward : toCastle);
        Vector3 back = -Flat(view).normalized;
        shots.Add(new Shot
        {
            from = eye + back * 22f + Vector3.up * 9f + side * 8f,
            to = eye,
            lookFrom = eye + Flat(view).normalized * 4f, lookTo = eye + view * 20f,
            seconds = 5.5f, fov = pc != null ? pc.fieldOfView : 60f,
            caption = "Survive the wild."
        });
        return shots;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    void TakeOver()
    {
        // Hide the game HUD and freeze the player while the film plays.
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

        playerCam = PlayerView.GetCamera();
        GameObject go = new GameObject("CutsceneCamera");
        go.transform.SetParent(transform, false);
        cine = go.AddComponent<Camera>();
        cine.depth = 100f;
        cine.nearClipPlane = 0.2f;
        cine.farClipPlane = 2500f;
        UniversalAdditionalCameraData data = cine.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        if (playerCam != null) { playerCam.enabled = false; paused.Add(playerCam); }
    }

    void Release()
    {
        foreach (Behaviour b in paused)
            if (b != null) b.enabled = true;
        paused.Clear();
        if (cine != null) Destroy(cine.gameObject);
        if (topBar != null) topBar.gameObject.SetActive(false);
        if (bottomBar != null) bottomBar.gameObject.SetActive(false);
        titleText.text = subText.text = captionText.text = skipText.text = "";
        skipFill.enabled = false;
        Playing = false;
    }

    // ---------------------------------------------------------------- playback

    IEnumerator Play(Shot s, bool first, bool last)
    {
        float t = 0f;
        titleText.text = s.title ?? "";
        subText.text = s.subtitle ?? "";
        captionText.text = s.caption ?? "";
        Place(s, 0f);
        yield return FadeTo(0f, first ? 1.2f : 0.5f);

        while (t < s.seconds && !skipping)
        {
            t += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(t / s.seconds);
            Place(s, u);

            // Text fades in after a beat and out before the cut.
            float textAlpha = Mathf.Clamp01((t - 0.8f) / 0.8f) * Mathf.Clamp01((s.seconds - t - 0.4f) / 0.6f);
            titleText.alpha = textAlpha;
            subText.alpha = Mathf.Clamp01((t - 1.8f) / 0.8f) * Mathf.Clamp01((s.seconds - t - 0.4f) / 0.6f);
            captionText.alpha = textAlpha;
            titleText.characterSpacing = Mathf.Lerp(28f, 18f, u);
            UpdateSkip();
            yield return null;
        }

        if (!last && !skipping)
            yield return FadeTo(1f, 0.45f);
    }

    void Place(Shot s, float u)
    {
        if (cine == null) return;
        float e = u * u * (3f - 2f * u); // ease in and out
        Vector3 pos = Vector3.Lerp(s.from, s.to, e);
        // Keep the camera above the ground.
        if (WorldGround.TryGetGround(pos, out Vector3 g, out _) && pos.y < g.y + 1.5f)
            pos.y = g.y + 1.5f;
        // A breath of handheld drift.
        pos += new Vector3(Mathf.PerlinNoise(Time.unscaledTime * 0.3f, 0f) - 0.5f,
                           Mathf.PerlinNoise(0f, Time.unscaledTime * 0.3f) - 0.5f, 0f) * 0.3f;
        Vector3 look = Vector3.Lerp(s.lookFrom, s.lookTo, e);
        cine.transform.position = pos;
        if ((look - pos).sqrMagnitude > 0.01f)
            cine.transform.rotation = Quaternion.LookRotation(look - pos, Vector3.up);
        cine.fieldOfView = s.fov;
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
            UpdateSkipIfPlaying();
            yield return null;
        }
        fade.color = new Color(0f, 0f, 0f, target);
    }

    void UpdateSkipIfPlaying()
    {
        if (Playing && cine != null)
            UpdateSkip();
    }

    // ---------------------------------------------------------------- UI

    void BuildUi()
    {
        GameObject go = new GameObject("CutsceneCanvas", typeof(Canvas), typeof(CanvasScaler));
        go.transform.SetParent(transform, false);
        canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5000;
        CanvasScaler scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        topBar = Bar("Top", new Vector2(0f, 1f));
        bottomBar = Bar("Bottom", new Vector2(0f, 0f));

        titleText = Label("Title", 96f, new Vector2(0.5f, 0.56f), FontStyles.Bold);
        titleText.characterSpacing = 24f;
        subText = Label("Subtitle", 24f, new Vector2(0.5f, 0.46f), FontStyles.Normal);
        subText.characterSpacing = 10f;
        subText.color = new Color(0.96f, 0.84f, 0.6f);
        captionText = Label("Caption", 34f, new Vector2(0.5f, 0.17f), FontStyles.Italic);
        captionText.characterSpacing = 4f;

        skipText = Label("Skip", 18f, new Vector2(0.9f, 0.06f), FontStyles.Normal);
        skipText.text = "HOLD SPACE TO SKIP";
        skipText.characterSpacing = 6f;
        skipText.color = new Color(1f, 1f, 1f, 0.6f);
        skipFill = new GameObject("SkipFill", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        skipFill.transform.SetParent(canvas.transform, false);
        RectTransform fr = skipFill.rectTransform;
        fr.anchorMin = fr.anchorMax = new Vector2(0.9f, 0.04f);
        fr.sizeDelta = new Vector2(240f, 3f);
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
    }

    RectTransform Bar(string name, Vector2 anchor)
    {
        Image img = new GameObject(name + "Bar", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        img.transform.SetParent(canvas.transform, false);
        img.color = Color.black;
        RectTransform r = img.rectTransform;
        r.anchorMin = new Vector2(0f, anchor.y);
        r.anchorMax = new Vector2(1f, anchor.y);
        r.pivot = new Vector2(0.5f, anchor.y);
        r.sizeDelta = new Vector2(0f, 120f);
        r.anchoredPosition = Vector2.zero;
        return r;
    }

    TMP_Text Label(string name, float size, Vector2 anchor, FontStyles style)
    {
        TextMeshProUGUI t = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        t.transform.SetParent(canvas.transform, false);
        t.fontSize = size;
        t.fontStyle = style;
        t.alignment = TextAlignmentOptions.Center;
        t.color = Color.white;
        t.raycastTarget = false;
        t.alpha = 0f;
        RectTransform r = t.rectTransform;
        r.anchorMin = r.anchorMax = anchor;
        r.sizeDelta = new Vector2(1800f, size * 1.6f);
        return t;
    }
}
