using HuntingGame.Animals;
using HuntingGame.Senses;
using HuntingGame.Wind;
using UnityEngine;

/// <summary>
/// Looks at the animal in front of the hunter and asks the fuzzy gun picker
/// which inventory weapon fits that distance, that animal, and the rounds still loaded.
/// </summary>
public class GunAdvisor : MonoBehaviour
{
    /// <summary>
    /// The advice line shown on the HUD, for example "Use 2 Rifle · Deer · 80 m". Empty when nothing is in
    /// the sights.
    /// </summary>
    public static string Line { get; private set; } = "";

    [Tooltip("Seconds between looks. 0.2 is five times a second.")]
    public float lookInterval = 0.2f;

    public GunChoiceFuzzy.Bands bands = GunChoiceFuzzy.Bands.Standard();

    [Tooltip("Print each gun's score when a target is in front of the hunter.")]
    public bool logScores;

    [Tooltip("Equip the recommended gun through the hotbar. Off leaves the choice as a hint.")]
    public bool autoSwitch;

    [Header("Hypothetical")]
    public float hypotheticalDistance = 16f;
    public float hypotheticalSize = 0.5f;
    public float hypotheticalSpeed;
    public float hypotheticalAlert;
    public float hypotheticalWind = 0.2f;
    public int hypotheticalShotgunRounds = 2;
    public int hypotheticalRifleRounds = 5;
    public int hypotheticalSniperRounds = 4;

    float nextLook;

    void Awake()
    {
        if (bands.shotgunCloseGone <= bands.shotgunCloseFull)
            bands = GunChoiceFuzzy.Bands.Standard();
        // Scenes saved before the wind bands were matched to WindSystem keep the old
        // 0.35/0.6 values, which ruled the sniper out for most of the game. Upgrade them.
        if (Mathf.Approximately(bands.windCalmFull, 0.35f) && Mathf.Approximately(bands.windCalmGone, 0.6f))
        {
            GunChoiceFuzzy.Bands standard = GunChoiceFuzzy.Bands.Standard();
            bands.windCalmFull = standard.windCalmFull;
            bands.windCalmGone = standard.windCalmGone;
        }
    }

    // The animal in the sights last look, to measure how fast it is really moving.
    static Animal tracked;
    static Vector3 trackedFrom;
    static float trackedAt;
    static float trackedSpeed01;

    void LateUpdate()
    {
        if (Time.time < nextLook)
            return;

        float interval = lookInterval > 0.02f ? lookInterval : 0.2f;
        nextLook = Time.time + interval;
        Line = BuildLine();
    }

    string BuildLine()
    {
        if (PlayerShotgun.Instance == null || !TryAim(out Animal animal, out float distance))
            return "";

        PlayerShotgun guns = PlayerShotgun.Instance;
        guns.TryRounds(HuntWeapon.Shotgun, out int shotgunRounds, out int shotgunMag, out float shotgunRange);
        guns.TryRounds(HuntWeapon.Rifle, out int rifleRounds, out int rifleMag, out float rifleRange);
        guns.TryRounds(HuntWeapon.Sniper, out int sniperRounds, out int sniperMag, out float sniperRange);
        if (shotgunMag == 0 && rifleMag == 0 && sniperMag == 0) return "";

        GunChoiceFuzzy.Choice choice = GunChoiceFuzzy.Choose(new GunChoiceFuzzy.Sample
        {
            distance = distance,
            shotgunRounds = shotgunRounds,
            shotgunMag = shotgunMag,
            shotgunRange = shotgunRange,
            rifleRounds = rifleRounds,
            rifleMag = rifleMag,
            rifleRange = rifleRange,
            sniperRounds = sniperRounds,
            sniperMag = sniperMag,
            sniperRange = sniperRange,
            equipped = guns.Equipped
        }, TargetOf(animal), bands);

        if (logScores)
            Debug.Log(ScoreLine(choice, animal.kind.ToString(), distance));

        if (autoSwitch && !Inventory.IsOpen && choice.weapon != HuntWeapon.None && choice.weapon != guns.Equipped)
            TrySwitch(choice.weapon);

        int meters = Mathf.RoundToInt(distance);
        string who = animal.kind.ToString();
        if (choice.weapon == HuntWeapon.None)
            return (choice.loadedButOutOfReach ? "Too far" : choice.loadedButPoorFit ? "No clear recommendation" : "None loaded")
                + "  ·  " + who + "  ·  " + meters + " m";

        string name = WeaponName(choice.weapon);
        if (guns.Equipped == choice.weapon)
            return name + " fits  ·  " + who + "  ·  " + meters + " m";

        int key = Inventory.Instance != null ? Inventory.Instance.HotbarKeyFor(choice.weapon) : 0;
        string keyText = key > 0 ? key + "  " : "";
        return "Use " + keyText + name + "  ·  " + who + "  ·  " + meters + " m";
    }

    static void TrySwitch(HuntWeapon weapon)
    {
        if (Inventory.Instance == null)
            return;

        int key = Inventory.Instance.HotbarKeyFor(weapon);
        if (key > 0)
            Inventory.Instance.SelectHotbar(key - 1, false);
    }

    static GunChoiceFuzzy.Target TargetOf(Animal animal)
    {
        float wind = WindSystem.Current != null ? WindSystem.Current.Strength : 0.2f;
        return new GunChoiceFuzzy.Target
        {
            size = SizeOf(animal),
            speed = SpeedOf(animal),
            alertness = AlertOf(animal),
            wind = wind
        };
    }

    static float SizeOf(Animal animal)
    {
        switch (animal.kind)
        {
            case AnimalKind.Bird:
                return FlyerProfile.Of(animal.flyer).gunSize;
            case AnimalKind.Game:
                return QuarryProfile.Of(animal.quarry).gunSize;
            case AnimalKind.Large:
            case AnimalKind.Legendary:
                return 1f;
            default:
                return 0.5f;
        }
    }

    /// <summary>
    /// 0 standing, 1 at the animal's full flight speed, measured from how far it moved
    /// since the last look. A new target starts from its state until it can be measured.
    /// </summary>
    static float SpeedOf(Animal animal)
    {
        Vector3 here = animal.transform.position;
        float now = Time.time;
        if (animal != tracked || now - trackedAt > 1f)
        {
            tracked = animal;
            trackedFrom = here;
            trackedAt = now;
            trackedSpeed01 = animal.Fleeing && !animal.Limping ? 1f : animal.Limping ? 0.35f : 0f;
            return trackedSpeed01;
        }

        float elapsed = now - trackedAt;
        if (elapsed < 0.05f)
            return trackedSpeed01;
        Vector3 moved = here - trackedFrom;
        moved.y = 0f;
        float metresPerSecond = moved.magnitude / elapsed;
        float measured = Mathf.Clamp01(metresPerSecond / Mathf.Max(0.5f, animal.fleeSpeed));
        // Light smoothing so one stumble or a bound does not flip the advice.
        trackedSpeed01 = Mathf.Lerp(trackedSpeed01, measured, 0.6f);
        trackedFrom = here;
        trackedAt = now;
        return trackedSpeed01;
    }

    /// <summary>The deer's own fuzzy threat score (0–1), so a wary animal reads as wary.</summary>
    static float AlertOf(Animal animal)
    {
        AnimalBrain brain = animal.GetComponent<AnimalBrain>();
        if (brain == null)
            return animal.Fleeing ? 1f : 0f;
        return Mathf.Max(brain.Alertness, animal.Fleeing ? 0.9f : 0f);
    }

    static bool TryAim(out Animal aimed, out float distance)
    {
        aimed = null;
        distance = 0f;
        Ray ray = PlayerView.AimRay();
        if (Physics.Raycast(ray, out RaycastHit hit, 520f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            Animal struck = hit.collider.GetComponentInParent<Animal>();
            if (struck != null && !struck.Dead)
            {
                aimed = struck;
                distance = hit.distance;
                return true;
            }
        }

        Animal[] animals = Object.FindObjectsByType<Animal>(FindObjectsInactive.Exclude);
        float bestAngle = 8f;
        float bestLength = 520f;
        bool found = false;
        for (int i = 0; i < animals.Length; i++)
        {
            Animal animal = animals[i];
            if (animal == null || animal.Dead)
                continue;

            Vector3 to = animal.transform.position + Vector3.up * 1.05f - ray.origin;
            float length = to.magnitude;
            if (length < 1.5f || length > 500f)
                continue;

            float angle = Vector3.Angle(ray.direction, to);
            if (angle > 8f)
                continue;

            bool tighter = angle < bestAngle - 0.5f;
            bool sameAimAndCloser = angle <= bestAngle + 0.5f && length < bestLength;
            if (found && !tighter && !sameAimAndCloser)
                continue;

            bestAngle = angle;
            bestLength = length;
            aimed = animal;
            found = true;
        }

        if (!found)
            return false;

        distance = bestLength;
        return true;
    }

    [ContextMenu("Score Hypothetical")]
    void ScoreHypothetical()
    {
        if (bands.shotgunCloseGone <= bands.shotgunCloseFull)
            bands = GunChoiceFuzzy.Bands.Standard();

        GunChoiceFuzzy.Choice choice = GunChoiceFuzzy.Choose(new GunChoiceFuzzy.Sample
        {
            distance = hypotheticalDistance,
            shotgunRounds = hypotheticalShotgunRounds,
            shotgunMag = 2,
            shotgunRange = 120f,
            rifleRounds = hypotheticalRifleRounds,
            rifleMag = 5,
            rifleRange = 240f,
            sniperRounds = hypotheticalSniperRounds,
            sniperMag = 4,
            sniperRange = 500f
        }, new GunChoiceFuzzy.Target
        {
            size = hypotheticalSize,
            speed = hypotheticalSpeed,
            alertness = hypotheticalAlert,
            wind = hypotheticalWind
        }, bands);

        Debug.Log(ScoreLine(choice, "hypothetical", hypotheticalDistance));
    }

    static string WeaponName(HuntWeapon weapon)
    {
        if (weapon == HuntWeapon.Shotgun)
            return "Shotgun";
        if (weapon == HuntWeapon.Rifle)
            return "Rifle";
        if (weapon == HuntWeapon.Sniper)
            return "Sniper";
        return "None";
    }

    static string ScoreLine(GunChoiceFuzzy.Choice choice, string who, float distance)
    {
        int meters = Mathf.RoundToInt(distance);
        return "Gun scores (" + who + ", " + meters + " m)  shotgun " + choice.shotgun.ToString("0.00")
            + "  rifle " + choice.rifle.ToString("0.00")
            + "  sniper " + choice.sniper.ToString("0.00")
            + "  → " + WeaponName(choice.weapon);
    }
}
