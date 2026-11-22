using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Night-vision goggles, bought at the castle gun shop and worn with N. The world turns the
/// classic phosphor green: amplified light, heavy bloom on fires and the moon, grain, a round
/// tube vignette and faint scanlines. A battery drains while they are on and recharges while
/// they are off. They power up with a short flash and adapt in daylight so they never blind.
/// </summary>
public class NightVision : MonoBehaviour
{
    public const int Price = 80;
    const float BatterySeconds = 240f;
    const float RechargePerSecond = 1f / 120f;

    public static NightVision Instance { get; private set; }
    public static bool Owned { get; set; }
    public static bool On => Instance != null && Instance.wearing;

    bool wearing;
    float battery = 1f;
    float weight;
    float powerFlash;
    Volume volume;
    VolumeProfile profile;
    ColorAdjustments color;
    Texture2D scan;
    Texture2D dot;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        Owned = false;
        if (Object.FindAnyObjectByType<NightVision>() == null)
            new GameObject("_NightVision").AddComponent<NightVision>();
    }

    void Awake()
    {
        Instance = this;
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "NightVision";

        color = profile.Add<ColorAdjustments>(true);
        color.saturation.Override(-100f);
        color.colorFilter.Override(new Color(0.42f, 1f, 0.5f));
        color.contrast.Override(22f);
        color.postExposure.Override(2.4f);

        Bloom bloom = profile.Add<Bloom>(true);
        bloom.threshold.Override(0.55f);
        bloom.intensity.Override(1.6f);
        bloom.scatter.Override(0.75f);
        bloom.tint.Override(new Color(0.6f, 1f, 0.6f));

        FilmGrain grain = profile.Add<FilmGrain>(true);
        grain.type.Override(FilmGrainLookup.Large02);
        grain.intensity.Override(0.75f);
        grain.response.Override(0.4f);

        Vignette vignette = profile.Add<Vignette>(true);
        vignette.intensity.Override(0.58f);
        vignette.smoothness.Override(0.38f);
        vignette.rounded.Override(true);
        vignette.color.Override(Color.black);

        ChromaticAberration fringe = profile.Add<ChromaticAberration>(true);
        fringe.intensity.Override(0.35f);

        LensDistortion lens = profile.Add<LensDistortion>(true);
        lens.intensity.Override(-0.18f);

        GameObject go = new GameObject("NightVisionVolume");
        go.transform.SetParent(transform, false);
        volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 60f;
        volume.weight = 0f;
        volume.sharedProfile = profile;

        scan = new Texture2D(1, 4, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
        scan.SetPixels(new[] { new Color(0, 0, 0, 0.16f), new Color(0, 0, 0, 0f), new Color(0, 0, 0, 0f), new Color(0, 0, 0, 0f) });
        scan.Apply();
        dot = new Texture2D(1, 1);
        dot.SetPixel(0, 0, Color.white);
        dot.Apply();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (profile != null) Destroy(profile);
        if (scan != null) Destroy(scan);
        if (dot != null) Destroy(dot);
    }

    void Notice(string text)
    {
        if (Inventory.Instance != null)
            Inventory.Instance.ShowNotice(text);
    }

    void Update()
    {
        bool dead = PlayerHealth.Instance != null && PlayerHealth.Instance.isDead;
        if (Keyboard.current != null && Keyboard.current.nKey.wasPressedThisFrame && !Inventory.IsOpen && !dead)
        {
            if (!Owned)
                Notice("No night-vision goggles. The castle gun shop sells them (key 0).");
            else if (!wearing && battery < 0.05f)
                Notice("Goggle battery is flat. It recharges while they're off.");
            else
            {
                wearing = !wearing;
                if (wearing) powerFlash = 1f;
                Notice(wearing ? "Night vision on." : "Night vision off.");
            }
        }

        if (dead || IntroCutscene.Playing)
            wearing = false;

        if (wearing)
        {
            battery -= Time.deltaTime / BatterySeconds;
            if (battery <= 0f)
            {
                battery = 0f;
                wearing = false;
                Notice("Goggle battery died.");
            }
        }
        else
            battery = Mathf.Min(1f, battery + RechargePerSecond * Time.deltaTime);

        weight = Mathf.MoveTowards(weight, wearing ? 1f : 0f, Time.deltaTime * 5f);
        powerFlash = Mathf.MoveTowards(powerFlash, 0f, Time.deltaTime * 2.5f);
        volume.weight = weight;

        // Amplify more in the dark, almost nothing in daylight; the power-up flashes bright.
        float daylight = DayNightCycle.Instance != null ? Mathf.Clamp01(DayNightCycle.Instance.Daylight / 1.35f) : 0f;
        float flicker = 1f + (Mathf.PerlinNoise(Time.time * 9f, 0.3f) - 0.5f) * 0.08f;
        color.postExposure.value = (Mathf.Lerp(2.6f, -0.6f, daylight) + powerFlash * 2.5f) * flicker
            - (battery < 0.15f ? (0.15f - battery) * 6f : 0f);
    }

    void OnGUI()
    {
        if (weight <= 0.01f)
            return;
        Color old = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, weight);
        // Scanlines over the whole screen.
        GUI.DrawTextureWithTexCoords(new Rect(0, 0, Screen.width, Screen.height), scan,
            new Rect(0, Time.time * 0.5f, 1f, Screen.height / 4f));

        // Battery readout, phosphor green.
        float w = 150f, h = 6f, x = Screen.width - w - 40f, y = 40f;
        GUI.color = new Color(0.55f, 1f, 0.6f, 0.85f * weight);
        GUI.Label(new Rect(x, y - 20f, w, 18f), "NV  " + Mathf.RoundToInt(battery * 100f) + "%");
        GUI.color = new Color(0.1f, 0.25f, 0.1f, 0.8f * weight);
        GUI.DrawTexture(new Rect(x, y, w, h), dot);
        GUI.color = battery < 0.15f ? new Color(1f, 0.4f, 0.3f, weight) : new Color(0.55f, 1f, 0.6f, weight);
        GUI.DrawTexture(new Rect(x, y, w * battery, h), dot);
        GUI.color = old;
    }
}
