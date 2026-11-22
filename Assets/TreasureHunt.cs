using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Message in a bottle. Now and then the fishing line brings up a corked bottle instead of a
/// fish. Inside is a weathered map: an X somewhere in the valley, 150-450 m away. A floating
/// marker shows the way; at the spot a mound of disturbed earth and a marker stake wait. Hold E
/// on the mound to dig, and a chest rises out of the ground with coins (and sometimes more).
/// </summary>
public class TreasureHunt : MonoBehaviour
{
    public const float BottleChance = 0.12f;
    const float DigSeconds = 1.6f;

    static TreasureHunt active;

    Vector3 spot;
    GameObject mound;
    float dig;
    bool opened;

    /// <summary>Called by fishing when a bottle comes up. Returns false if a hunt is already on.</summary>
    public static bool Begin(Vector3 from)
    {
        if (active != null)
            return false;
        if (!FindSpot(from, out Vector3 spot))
            return false;
        active = new GameObject("_TreasureHunt").AddComponent<TreasureHunt>();
        active.spot = spot;
        active.BuildMound();
        string dir = Compass(spot - from);
        Notice("A bottle! The map inside marks an X about " + Mathf.RoundToInt(Vector3.Distance(from, spot)) + " m to the " + dir + ".");
        return true;
    }

    static bool FindSpot(Vector3 from, out Vector3 spot)
    {
        for (int tries = 0; tries < 60; tries++)
        {
            Vector3 p = from + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * Random.Range(150f, 450f);
            if (!WorldGround.TryGetGround(p, out Vector3 g, out Vector3 n))
                continue;
            if (n.y < 0.85f || WaterBodies.InsideWater(g))
                continue;
            if (Physics.OverlapSphere(g + Vector3.up * 1.5f, 3f, ~0, QueryTriggerInteraction.Ignore).Length > 1)
                continue;
            spot = g;
            return true;
        }
        spot = default;
        return false;
    }

    static string Compass(Vector3 d)
    {
        float a = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        string[] names = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
        return names[Mathf.RoundToInt(Mathf.Repeat(a, 360f) / 45f) % 8];
    }

    void BuildMound()
    {
        mound = new GameObject("TreasureMound");
        mound.transform.position = spot;
        Material earth = MeshForge.Lit("DugEarth", new Color(0.33f, 0.24f, 0.15f), 0.05f);
        Material wood = MeshForge.Lit("StakeWood", new Color(0.45f, 0.33f, 0.2f), 0.15f);
        Material cloth = MeshForge.Lit("StakeCloth", new Color(0.8f, 0.15f, 0.1f), 0.2f);
        Part(PrimitiveType.Sphere, earth, new Vector3(0f, -0.15f, 0f), new Vector3(1.8f, 0.6f, 1.5f), Quaternion.identity);
        Part(PrimitiveType.Cube, wood, new Vector3(0.9f, 0.6f, 0.2f), new Vector3(0.07f, 1.4f, 0.07f), Quaternion.Euler(0f, 0f, 6f));
        Part(PrimitiveType.Cube, cloth, new Vector3(0.9f, 1.15f, 0.36f), new Vector3(0.02f, 0.22f, 0.3f), Quaternion.identity);
    }

    void Part(PrimitiveType type, Material mat, Vector3 pos, Vector3 scale, Quaternion rot)
    {
        GameObject g = GameObject.CreatePrimitive(type);
        Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(mound.transform, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = rot;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
    }

    void Update()
    {
        if (opened)
            return;
        Vector3 me = PlayerView.Position();
        float d = Vector3.Distance(Flat(me), Flat(spot));
        if (GameHUD.Instance != null)
            GameHUD.Instance.ShowWorldTag(spot + Vector3.up * 2.2f, "BURIED TREASURE",
                d < 3f ? "Hold E to dig" : Mathf.RoundToInt(d) + " m");

        bool holding = d < 3f && Keyboard.current != null && Keyboard.current.eKey.isPressed && !Inventory.IsOpen;
        dig = holding ? dig + Time.deltaTime : Mathf.Max(0f, dig - Time.deltaTime);
        if (holding && mound != null)
            mound.transform.localScale = new Vector3(1f, 1f - Mathf.Clamp01(dig / DigSeconds) * 0.6f, 1f);
        if (dig >= DigSeconds)
            Open();
    }

    void Open()
    {
        opened = true;
        int coins = Random.Range(45, 130);
        if (Inventory.Instance != null)
            Inventory.Instance.AddCoins(coins);
        HuntProgress.AddXp(100);
        string extra = "";
        if (!NightVision.Owned && Random.value < 0.25f)
        {
            NightVision.Owned = true;
            extra = " and a pair of night-vision goggles (N)";
        }
        Notice("You dug up an old chest: " + coins + " coins" + extra + "! +100 XP");

        // The chest rises out of the earth and stays as a memento.
        GameObject chest = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(chest.GetComponent<Collider>());
        chest.name = "TreasureChest";
        chest.transform.position = spot + Vector3.up * 0.25f;
        chest.transform.localScale = new Vector3(0.9f, 0.5f, 0.6f);
        chest.GetComponent<Renderer>().sharedMaterial = MeshForge.Lit("ChestWood", new Color(0.4f, 0.26f, 0.13f), 0.3f);
        GameObject lid = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(lid.GetComponent<Collider>());
        lid.transform.SetParent(chest.transform, false);
        lid.transform.localPosition = new Vector3(0f, 0.6f, -0.45f);
        lid.transform.localRotation = Quaternion.Euler(-65f, 0f, 0f);
        lid.transform.localScale = new Vector3(1f, 0.2f, 1f);
        lid.GetComponent<Renderer>().sharedMaterial = MeshForge.Lit("ChestBand", new Color(0.72f, 0.58f, 0.25f), 0.7f, 0.6f);
        Light shine = new GameObject("Gold").AddComponent<Light>();
        shine.transform.SetParent(chest.transform, false);
        shine.transform.localPosition = Vector3.up * 0.8f;
        shine.color = new Color(1f, 0.82f, 0.4f);
        shine.range = 4f;
        shine.intensity = 2f;
        Destroy(shine.gameObject, 6f);

        if (mound != null) Destroy(mound);
        active = null;
        Destroy(gameObject, 0.1f);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    static void Notice(string text)
    {
        if (Inventory.Instance != null)
            Inventory.Instance.ShowNotice(text);
    }
}
