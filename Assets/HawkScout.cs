using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Your hawk. Press U and it launches from your shoulder, climbs, and circles high above you,
/// calling out every animal within 200 m: each one is tagged with its species and distance for
/// as long as the hawk is up. Then it returns and rests (cooldown). It only flies in daylight;
/// at night it stays on your shoulder.
/// </summary>
public class HawkScout : MonoBehaviour
{
    public const bool Enabled = true;
    const float FlightSeconds = 14f;
    const float CooldownSeconds = 75f;
    const float ScoutRange = 200f;

    float flightLeft;
    float cooldown;
    float angle;
    GameObject hawk;
    Transform wingL, wingR;
    Animal[] seen = System.Array.Empty<Animal>();
    float nextScan;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (Enabled && Object.FindAnyObjectByType<HawkScout>() == null)
            new GameObject("_HawkScout").AddComponent<HawkScout>();
    }

    void Update()
    {
        Keyboard kb = Keyboard.current;
        cooldown = Mathf.Max(0f, cooldown - Time.deltaTime);
        bool dead = PlayerHealth.Instance != null && PlayerHealth.Instance.isDead;

        if (kb != null && kb.uKey.wasPressedThisFrame && !Inventory.IsOpen && !IntroCutscene.Playing && !dead)
        {
            bool night = DayNightCycle.Instance != null && DayNightCycle.Instance.IsNight;
            if (flightLeft > 0f)
                Notice("Your hawk is already up.");
            else if (night)
                Notice("Your hawk won't fly in the dark.");
            else if (cooldown > 0f)
                Notice("Your hawk is resting. Ready in " + Mathf.CeilToInt(cooldown) + " s.");
            else
                Launch();
        }

        if (flightLeft <= 0f)
            return;

        flightLeft -= Time.deltaTime;
        Fly();
        Scout();
        if (flightLeft <= 0f)
        {
            cooldown = CooldownSeconds;
            if (hawk != null) Destroy(hawk);
            Notice("Your hawk returns to your shoulder.");
        }
    }

    void Launch()
    {
        flightLeft = FlightSeconds;
        angle = Random.value * 360f;
        nextScan = 0f;
        if (hawk == null)
            hawk = BuildHawk();
        hawk.transform.position = PlayerView.Position() + Vector3.up * 2f;
        Notice("Your hawk takes flight, scanning the valley...");
    }

    void Fly()
    {
        if (hawk == null)
            return;
        float elapsed = FlightSeconds - flightLeft;
        float climb = Mathf.SmoothStep(2f, 38f, Mathf.Clamp01(elapsed / 2.5f));
        float radius = Mathf.SmoothStep(0f, 32f, Mathf.Clamp01(elapsed / 2.5f));
        angle += Time.deltaTime * 32f;
        Vector3 centre = PlayerView.Position();
        Vector3 target = centre + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * radius + Vector3.up * climb;
        Vector3 vel = target - hawk.transform.position;
        hawk.transform.position = Vector3.Lerp(hawk.transform.position, target, Time.deltaTime * 4f);
        if (vel.sqrMagnitude > 0.01f)
            hawk.transform.rotation = Quaternion.Slerp(hawk.transform.rotation,
                Quaternion.LookRotation(vel.normalized) * Quaternion.Euler(0f, 0f, -25f), Time.deltaTime * 5f);

        // Flap while climbing, then glide with the odd beat.
        float flap = elapsed < 2.5f || Mathf.Repeat(elapsed, 4f) < 0.6f ? Mathf.Sin(Time.time * 18f) * 35f : 4f;
        wingL.localRotation = Quaternion.Euler(0f, 0f, flap);
        wingR.localRotation = Quaternion.Euler(0f, 0f, -flap);
    }

    void Scout()
    {
        if (Time.time >= nextScan)
        {
            nextScan = Time.time + 0.5f;
            seen = Object.FindObjectsByType<Animal>(FindObjectsInactive.Exclude);
        }
        if (GameHUD.Instance == null)
            return;
        Vector3 me = PlayerView.Position();
        for (int i = 0; i < seen.Length; i++)
        {
            Animal a = seen[i];
            if (a == null || a.Dead || !a.IsPresent()) continue;
            float d = Vector3.Distance(me, a.transform.position);
            if (d > ScoutRange) continue;
            GameHUD.Instance.ShowWorldTag(a.transform.position + Vector3.up * 2.2f,
                HuntFeedback.SpeciesTitle(a), Mathf.RoundToInt(d) + " m");
        }
    }

    static GameObject BuildHawk()
    {
        GameObject root = new GameObject("Hawk");
        Material feather = MeshForge.Lit("HawkFeather", new Color(0.36f, 0.25f, 0.16f), 0.2f);
        Material belly = MeshForge.Lit("HawkBelly", new Color(0.82f, 0.74f, 0.6f), 0.2f);
        Part(root.transform, PrimitiveType.Sphere, belly, Vector3.zero, new Vector3(0.18f, 0.16f, 0.5f));
        Part(root.transform, PrimitiveType.Sphere, feather, new Vector3(0f, 0.04f, 0.26f), new Vector3(0.14f, 0.13f, 0.16f));
        Part(root.transform, PrimitiveType.Cube, feather, new Vector3(0f, 0f, -0.32f), new Vector3(0.2f, 0.02f, 0.22f));
        Transform l = new GameObject("WingL").transform;
        l.SetParent(root.transform, false);
        Part(l, PrimitiveType.Cube, feather, new Vector3(-0.42f, 0f, 0f), new Vector3(0.8f, 0.02f, 0.28f));
        Transform r = new GameObject("WingR").transform;
        r.SetParent(root.transform, false);
        Part(r, PrimitiveType.Cube, feather, new Vector3(0.42f, 0f, 0f), new Vector3(0.8f, 0.02f, 0.28f));
        HawkScout scout = Object.FindAnyObjectByType<HawkScout>();
        if (scout != null) { scout.wingL = l; scout.wingR = r; }
        return root;
    }

    static void Part(Transform parent, PrimitiveType type, Material mat, Vector3 pos, Vector3 scale)
    {
        GameObject g = GameObject.CreatePrimitive(type);
        Object.Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
    }

    static void Notice(string text)
    {
        if (Inventory.Instance != null)
            Inventory.Instance.ShowNotice(text);
    }
}
