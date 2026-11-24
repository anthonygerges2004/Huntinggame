using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Blood Moon. On rare nights the moon rises huge and red and the whole valley takes a crimson
/// cast. Wolves are heard all night, and every kill under the blood moon is worth bonus XP.
/// It never falls on a spirit night (the Spirit Stag avoids it).
/// </summary>
public class BloodMoon : MonoBehaviour
{
    public const bool Enabled = true;
    const float Chance = 0.14f;
    const int BonusXp = 40;

    public static bool Active { get; private set; }
    public static float Amount { get; private set; }

    bool wasNight;
    Volume volume;
    VolumeProfile profile;
    readonly HashSet<Animal> alive = new HashSet<Animal>();
    float nextScan;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        Active = false;
        Amount = 0f;
        if (Enabled && Object.FindAnyObjectByType<BloodMoon>() == null)
            new GameObject("_BloodMoon").AddComponent<BloodMoon>();
    }

    void Awake()
    {
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "BloodMoon";
        ColorAdjustments c = profile.Add<ColorAdjustments>(true);
        c.colorFilter.Override(new Color(1f, 0.62f, 0.58f));
        c.saturation.Override(-12f);
        c.contrast.Override(10f);
        Vignette v = profile.Add<Vignette>(true);
        v.color.Override(new Color(0.25f, 0f, 0f));
        v.intensity.Override(0.32f);
        GameObject go = new GameObject("BloodMoonVolume");
        go.transform.SetParent(transform, false);
        volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 30f;
        volume.weight = 0f;
        volume.sharedProfile = profile;
    }

    void OnDestroy()
    {
        if (profile != null) Destroy(profile);
    }

    void Update()
    {
        DayNightCycle day = DayNightCycle.Instance;
        bool night = day != null && day.IsNight;
        if (night && !wasNight)
        {
            // Decide a moment after nightfall so the Spirit Stag's roll goes first.
            Invoke(nameof(Roll), 2f);
        }
        if (!night && wasNight && Active)
        {
            Active = false;
            Notice("The blood moon sets.");
        }
        wasNight = night;

        Amount = Mathf.MoveTowards(Amount, Active ? 1f : 0f, Time.deltaTime * 0.08f);
        volume.weight = Amount * (NightVision.On ? 0.3f : 1f);

        if (Active && Time.time >= nextScan)
        {
            nextScan = Time.time + 0.5f;
            ScanKills();
        }
    }

    void Roll()
    {
        if (DayNightCycle.Instance == null || !DayNightCycle.Instance.IsNight)
            return;
        if (WildLegends.AuroraAmount > 0.05f || Random.value >= Chance)
            return;
        Active = true;
        alive.Clear();
        foreach (Animal a in Object.FindObjectsByType<Animal>(FindObjectsInactive.Exclude))
            if (a != null && !a.Dead) alive.Add(a);
        Notice("A blood moon rises. Every kill tonight is worth +" + BonusXp + " XP.");
    }

    // Any animal that was alive and is now dead fell under the blood moon.
    void ScanKills()
    {
        var current = Object.FindObjectsByType<Animal>(FindObjectsInactive.Exclude);
        foreach (Animal a in current)
        {
            if (a == null) continue;
            if (!a.Dead) { alive.Add(a); continue; }
            if (alive.Remove(a) && Vector3.Distance(a.transform.position, PlayerView.Position()) < 400f)
            {
                HuntProgress.AddXp(BonusXp);
                Notice("Blood moon kill: +" + BonusXp + " XP");
            }
        }
    }

    static void Notice(string text)
    {
        if (Inventory.Instance != null)
            Inventory.Instance.ShowNotice(text);
    }
}
