using UnityEngine;

/// <summary>
/// The day and night cycle: moves the sun and moon, switches skyboxes, sets the light level and counts
/// days.
/// </summary>
public class DayNightCycle : MonoBehaviour
{
    public static DayNightCycle Instance;

    public Light sun;
    public Material skyboxDay;
    public Material skyboxSunset;
    public Material skyboxNight;
    [Tooltip("Real minutes for one full day and night.")]
    public float dayLengthMinutes = 12f;
    /// <summary>Length of one full day and night, in real seconds.</summary>
    public float dayLengthSeconds => Mathf.Max(0.1f, dayLengthMinutes) * 60f;
    /// <summary>True between sunset and sunrise.</summary>
    public bool IsNight { get; private set; }
    /// <summary>Days survived, starting at 1. Ticks over each time the clock wraps.</summary>
    public int Day { get; private set; } = 1;

    public Color ambientSky = new Color(0.68f, 0.73f, 0.80f);
    public Color ambientHorizon = new Color(0.58f, 0.58f, 0.54f);
    public Color ambientGround = new Color(0.38f, 0.35f, 0.30f);

    float timeOfDay;
    float ambientLevel = 1f;
    Material currentSkybox;

    /// <summary>Amount of sunlight, from 0 (night) to 1 (full day).</summary>
    public float Daylight { get; private set; } = 1f;
    /// <summary>Current ambient light level.</summary>
    public float AmbientLevel => ambientLevel;
    /// <summary>Time of day from 0 to 1. Sunset is at 0.5 and sunrise at 0.7.</summary>
    public float TimeOfDayNormalized => timeOfDay;

    /// <summary>
    /// Skips ahead to the next sunrise, for example when serving a night in the castle cell.
    /// </summary>
    public void AdvanceToMorning()
    {
        if (timeOfDay >= 0.7f) Day++;
        timeOfDay = 0.7f;
        IsNight = false;
        UpdateSkybox();
        UpdateLighting();
    }

    void Awake()
    {
        Instance = this;
        if (sun == null)
            sun = FindAnyObjectByType<Light>();

        // The sky images have a teal sea in their lower half, which tints shaded surfaces blue.
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.reflectionIntensity = 0.28f;
        RenderSettings.ambientIntensity = 1f;
    }

    void Update()
    {
        timeOfDay += Time.deltaTime / dayLengthSeconds;
        if (timeOfDay > 1f)
        {
            timeOfDay -= 1f;
            Day++;
        }

        IsNight = timeOfDay >= 0.5f && timeOfDay < 0.7f;

        UpdateSkybox();
        UpdateLighting();
    }

    void UpdateSkybox()
    {
        if (skyboxDay == null || skyboxSunset == null || skyboxNight == null)
            return;

        Material targetSkybox;
        if (timeOfDay < 0.2f)
            targetSkybox = skyboxDay;
        else if (timeOfDay < 0.5f)
            targetSkybox = skyboxSunset;
        else if (timeOfDay < 0.7f)
            targetSkybox = skyboxNight;
        else
            targetSkybox = skyboxSunset;

        if (targetSkybox != currentSkybox)
        {
            currentSkybox = targetSkybox;
            RenderSettings.skybox = currentSkybox;
        }
    }

    void UpdateLighting()
    {
        if (sun != null)
        {
            // The sun's path matches the clock: it rises at 0.7, crosses the sky and sets at 0.5
            // (night is 0.5-0.7). It used to spin a full circle out of step with the clock, so
            // for part of each day it shone up through the ground and the terrain went black.
            bool nightNow = timeOfDay >= 0.5f && timeOfDay < 0.7f;
            if (!nightNow)
            {
                float p = Mathf.Repeat(timeOfDay - 0.7f, 1f) / 0.8f;     // 0 sunrise .. 1 sunset
                float arc = Mathf.Sin(p * Mathf.PI);                       // 0 at the horizon, 1 at noon
                sun.transform.rotation = Quaternion.Euler(4f + arc * 62f, Mathf.Lerp(95f, 265f, p), 0f);
                float shaped = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(arc * 1.5f));
                Daylight = Mathf.Lerp(0.3f, 1.35f, shaped);
                sun.intensity = Daylight;
                // Low sun: long, soft shadows instead of a black ground.
                sun.shadowStrength = Mathf.Lerp(0.4f, 0.85f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(arc * 3f)));
            }
            else
            {
                // Moonlight from above, cool and dim.
                float q = (timeOfDay - 0.5f) / 0.2f;
                float moonArc = Mathf.Sin(q * Mathf.PI);
                sun.transform.rotation = Quaternion.Euler(28f + moonArc * 30f, Mathf.Lerp(265f, 455f, q), 0f);
                Daylight = 0.16f;
                float edge = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(q, 1f - q) * 8f));
                sun.intensity = Mathf.Lerp(0.12f, 0.32f, edge);
                sun.shadowStrength = 0.55f;
            }

            // Smooth color transitions across entire day
            Color targetColor = Color.white;

            if (timeOfDay < 0.18f)
            {
                targetColor = new Color(1f, 0.98f, 0.93f);
            }
            else if (timeOfDay < 0.52f)
            {
                float sunsetProgress = (timeOfDay - 0.18f) / 0.34f;
                targetColor = Color.Lerp(new Color(1f, 0.96f, 0.90f), new Color(1f, 0.48f, 0.26f), sunsetProgress);
            }
            else if (timeOfDay < 0.72f)
            {
                targetColor = new Color(0.58f, 0.62f, 0.90f);
            }
            else
            {
                float sunriseProgress = (timeOfDay - 0.72f) / 0.28f;
                targetColor = Color.Lerp(new Color(1f, 0.50f, 0.28f), new Color(1f, 0.97f, 0.92f), sunriseProgress);
            }

            sun.color = targetColor;
        }

        float targetLevel = IsNight ? 0.42f : 1f;
        ambientLevel = Mathf.Lerp(ambientLevel, targetLevel, Time.deltaTime * 0.45f);
        RenderSettings.ambientSkyColor = ambientSky * ambientLevel;
        RenderSettings.ambientEquatorColor = ambientHorizon * ambientLevel;
        RenderSettings.ambientGroundColor = ambientGround * ambientLevel;
    }

    // 0..1 through the day: night runs from 0.5 to 0.7.
    public float TimeOfDay01 => timeOfDay;

    /// <summary>Name of the current part of the day: Morning, Sunset, Night or Sunrise.</summary>
    public string TimeLabel()
    {
        if (timeOfDay < 0.2f)
            return "Morning";
        else if (timeOfDay < 0.5f)
            return "Sunset";
        else if (timeOfDay < 0.7f)
            return "Night";
        else
            return "Sunrise";
    }
}
