using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Dresses every castle-market shop after its room is built, so it reads as a real medieval
/// shopfront instead of grey boxes:
///   surfaces   flagstone floor, coursed stone walls, grained timber, plank ceiling and beams;
///   outside    a striped canvas awning with a scalloped edge in the shop's colour, and a pair of
///              wrought-iron lanterns either side of the door that light up after dusk;
///   inside     a warm hanging lantern (always lit), a woven rug, wall shelves with crates, jars
///              and sacks, and goods for the trade: real guns on the rack, hams on hooks, hides on
///              a stretching frame, bolts of cloth, logs and tools.
/// Room layout (local): floor 4.8 x 5.7 m, rear wall z -1.48, door z 4.06, counter at z 0.
/// </summary>
public static class ShopDecor
{
    static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();

    public static void Dress(Transform shop, CastleShop.Kind kind, Color accent, Color counterTint)
    {
        Reskin(shop, kind, counterTint);
        Beams(shop);
        Awning(shop, accent);
        DoorLanterns(shop);
        InteriorLight(shop);
        Rug(shop, accent);
        Shelves(shop, kind, accent);
        Goods(shop, kind, accent);
        Frontage(shop, accent);
        Signage(shop, kind, accent);
    }

    static string Trade(CastleShop.Kind kind)
    {
        switch (kind)
        {
            case CastleShop.Kind.Guns: return "GUNSMITH";
            case CastleShop.Kind.Clothes: return "TAILOR";
            case CastleShop.Kind.Tanner: return "TANNERY";
            case CastleShop.Kind.Butchery: return "BUTCHER";
            case CastleShop.Kind.Meat: return "MEAT MARKET";
            case CastleShop.Kind.Wood: return "CARPENTER";
            case CastleShop.Kind.Tack: return "SADDLER";
            default: return "TRADER";
        }
    }

    static string Specials(CastleShop.Kind kind)
    {
        switch (kind)
        {
            case CastleShop.Kind.Guns: return "RIFLES\nAMMUNITION\nGUN SKINS";
            case CastleShop.Kind.Clothes: return "COATS\nCLOAKS\nWARM WOOL";
            case CastleShop.Kind.Tanner: return "PELTS BOUGHT\nSKINNING\nFAIR PRICES";
            case CastleShop.Kind.Butchery: return "COOKING\nFRESH CUTS\nGAME MEAT";
            case CastleShop.Kind.Meat: return "VENISON\nPORK\nSAUSAGES";
            case CastleShop.Kind.Wood: return "FIREWOOD\nTABLES\nTIMBER";
            default: return "OPEN";
        }
    }

    // A wrought-iron projecting sign that swings, a chalkboard easel at the entrance, and a
    // framed emblem of the trade inside on the back wall.
    static void Signage(Transform shop, CastleShop.Kind kind, Color accent)
    {
        Material iron = MeshForge.Lit("LanternIron", new Color(0.08f, 0.08f, 0.09f), 0.45f, 0.6f);
        Material board = MeshForge.Lit("HangingBoard" + ColorKey(accent), Color.Lerp(accent, new Color(0.15f, 0.1f, 0.06f), 0.55f), 0.25f);
        Material gold = MeshForge.Lit("SignGilt", new Color(0.86f, 0.68f, 0.32f), 0.7f, 0.7f);

        // Bracket out from the front corner pillar.
        Box(shop, "Sign bracket", iron, new Vector3(2.22f, 2.7f, 4.6f), new Vector3(0.05f, 0.05f, 1.0f));
        Box(shop, "Sign brace", iron, new Vector3(2.22f, 2.5f, 4.35f), new Vector3(0.04f, 0.04f, 0.6f)).transform.localRotation = Quaternion.Euler(-35f, 0f, 0f);
        Transform swing = new GameObject("Hanging sign").transform;
        swing.SetParent(shop, false);
        swing.localPosition = new Vector3(2.22f, 2.66f, 4.95f);
        Box(swing, "Chain", iron, new Vector3(0f, -0.1f, 0f), new Vector3(0.015f, 0.2f, 0.015f));
        Box(swing, "Board", board, new Vector3(0f, -0.45f, 0f), new Vector3(0.05f, 0.5f, 0.85f));
        Box(swing, "Trim", gold, new Vector3(0f, -0.45f, 0f), new Vector3(0.045f, 0.56f, 0.91f));
        Color ink = new Color(0.98f, 0.86f, 0.55f);
        SignText.Make(swing, Trade(kind), new Vector3(0.03f, -0.45f, 0f), Quaternion.Euler(0f, -90f, 0f), new Vector2(0.78f, 0.36f), ink);
        SignText.Make(swing, Trade(kind), new Vector3(-0.03f, -0.45f, 0f), Quaternion.Euler(0f, 90f, 0f), new Vector2(0.78f, 0.36f), ink);
        swing.gameObject.AddComponent<SignSway>();

        // Chalkboard easel by the entrance.
        Material easelWood = MeshForge.Lit("EaselWood", new Color(0.4f, 0.28f, 0.16f), 0.2f);
        Material slate = MeshForge.Lit("Chalkboard", new Color(0.09f, 0.11f, 0.1f), 0.15f);
        Transform easel = new GameObject("Chalkboard").transform;
        easel.SetParent(shop, false);
        easel.localPosition = new Vector3(-1.3f, 0f, 5.6f);
        easel.localRotation = Quaternion.Euler(0f, 160f, 0f);
        foreach (int s in new[] { -1, 1 })
            Box(easel, "Leg", easelWood, new Vector3(s * 0.32f, 0.55f, 0f), new Vector3(0.05f, 1.1f, 0.05f)).transform.localRotation = Quaternion.Euler(-10f, 0f, 0f);
        Box(easel, "Frame", easelWood, new Vector3(0f, 0.72f, -0.07f), new Vector3(0.72f, 0.82f, 0.04f)).transform.localRotation = Quaternion.Euler(-10f, 0f, 0f);
        Transform face = Box(easel, "Slate", slate, new Vector3(0f, 0.72f, -0.095f), new Vector3(0.64f, 0.74f, 0.01f)).transform;
        face.localRotation = Quaternion.Euler(-10f, 0f, 0f);
        SignText.Make(easel, Trade(kind) + "\n\n" + Specials(kind), new Vector3(0f, 0.72f, -0.105f), Quaternion.Euler(-10f, 0f, 0f), new Vector2(0.56f, 0.64f), new Color(0.95f, 0.95f, 0.9f));

        // Framed emblem on the back wall above the keeper.
        Material frame = MeshForge.Lit("EmblemFrame", new Color(0.55f, 0.42f, 0.2f), 0.6f, 0.5f);
        Box(shop, "Emblem frame", frame, new Vector3(0f, 2.25f, -1.38f), new Vector3(1.3f, 0.5f, 0.05f));
        Box(shop, "Emblem panel", board, new Vector3(0f, 2.25f, -1.35f), new Vector3(1.2f, 0.42f, 0.03f));
        SignText.Make(shop, Trade(kind), new Vector3(0f, 2.25f, -1.33f), Quaternion.Euler(0f, 180f, 0f), new Vector2(1.1f, 0.34f), ink);
    }

    // Market life outside each shop: a string of pennant flags across the front, flower boxes
    // under the sign, and crates of stock by the door.
    static void Frontage(Transform shop, Color accent)
    {
        Color[] flags = { accent, new Color(0.95f, 0.85f, 0.4f), new Color(0.85f, 0.25f, 0.2f), new Color(0.25f, 0.45f, 0.75f), new Color(0.93f, 0.9f, 0.82f) };
        Material cord = MeshForge.Lit("BuntingCord", new Color(0.3f, 0.25f, 0.2f), 0.1f);
        Box(shop, "Bunting cord", cord, new Vector3(0f, 2.95f, 5.1f), new Vector3(3.3f, 0.015f, 0.015f));
        for (int i = 0; i < 9; i++)
        {
            float x = -1.45f + i * 0.36f;
            float sag = 0.12f * (1f - Mathf.Pow((x / 1.6f), 2f));
            Material flag = MeshForge.Lit("Pennant" + (i % flags.Length) + ColorKey(accent), flags[i % flags.Length], 0.1f);
            GameObject p = Box(shop, "Pennant", flag, new Vector3(x, 2.84f - sag, 5.1f), new Vector3(0.2f, 0.2f, 0.01f));
            p.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            p.transform.localScale = new Vector3(0.17f, 0.17f, 0.01f);
        }

        Material planter = MeshForge.Lit("Planter", new Color(0.4f, 0.27f, 0.15f), 0.2f);
        Material leaves = MeshForge.Lit("PlanterLeaves", new Color(0.24f, 0.45f, 0.18f), 0.1f);
        Color[] blooms = { new Color(0.9f, 0.25f, 0.3f), new Color(0.98f, 0.85f, 0.3f), new Color(0.75f, 0.45f, 0.9f) };
        foreach (int s in new[] { -1, 1 })
        {
            Vector3 at = new Vector3(s * 1.6f, 0.25f, 4.45f);
            Box(shop, "Flower box", planter, at, new Vector3(0.9f, 0.3f, 0.3f));
            Box(shop, "Flower leaves", leaves, at + Vector3.up * 0.2f, new Vector3(0.82f, 0.14f, 0.24f));
            for (int k = 0; k < 5; k++)
                Round(shop, "Bloom", MeshForge.Lit("Bloom" + (k % 3), blooms[k % 3], 0.2f),
                    at + new Vector3(-0.32f + k * 0.16f, 0.3f, ((k % 2) - 0.5f) * 0.08f), Vector3.one * 0.09f);
        }

        Material crate = MeshForge.Lit("Crate", Color.white, 0.2f, 0f,
            MeshForge.WoodGrain(new Color(0.6f, 0.45f, 0.28f), new Color(0.42f, 0.3f, 0.17f)));
        Box(shop, "Front crate", crate, new Vector3(2.0f, 0.22f, 5.3f), new Vector3(0.45f, 0.44f, 0.45f));
        Box(shop, "Front crate", crate, new Vector3(2.05f, 0.62f, 5.32f), new Vector3(0.36f, 0.36f, 0.36f));
    }

    // ---------------------------------------------------------------- surfaces

    static void Reskin(Transform shop, CastleShop.Kind kind, Color counterTint)
    {
        Material floor = Textured("ShopFloor", Flagstones(), 0.12f);
        Material wall = Textured("ShopWall", StoneBlocks(), 0.08f);
        Material timber = MeshForge.Lit("ShopTimber", Color.white, 0.3f, 0f,
            MeshForge.WoodGrain(new Color(0.46f, 0.3f, 0.17f), new Color(0.26f, 0.16f, 0.08f)));
        Material counter = MeshForge.Lit("ShopCounter" + kind, Color.Lerp(Color.white, counterTint, 0.35f), 0.35f, 0f,
            MeshForge.WoodGrain(new Color(0.52f, 0.36f, 0.2f), new Color(0.3f, 0.19f, 0.1f)));
        Material planks = Textured("ShopCeiling", Planks(), 0.15f);

        foreach (Transform c in shop)
        {
            Renderer r = c.GetComponent<Renderer>();
            if (r == null) continue;
            string n = c.name;
            if (n == "Stone floor") { r.sharedMaterial = floor; Tile(r, c.localScale.x / 1.6f, c.localScale.z / 1.6f); }
            else if (n == "Rear wall" || n == "Side wall") { r.sharedMaterial = wall; Tile(r, Mathf.Max(c.localScale.x, c.localScale.z) / 1.6f, c.localScale.y / 1.6f); }
            else if (n == "Roof") r.sharedMaterial = planks;
            else if (n == "Counter") r.sharedMaterial = counter;
            else if (n.StartsWith("Counter") || n.StartsWith("Door jamb") || n == "Shop door" || n == "Shop sign board") r.sharedMaterial = timber;
        }
    }

    static void Tile(Renderer r, float x, float y)
    {
        // Per-renderer tiling without breaking the shared material.
        var block = new MaterialPropertyBlock();
        r.GetPropertyBlock(block);
        block.SetVector("_BaseMap_ST", new Vector4(Mathf.Max(1f, x), Mathf.Max(1f, y), 0f, 0f));
        r.SetPropertyBlock(block);
    }

    static void Beams(Transform shop)
    {
        Material beam = MeshForge.Lit("ShopBeam", Color.white, 0.2f, 0f,
            MeshForge.WoodGrain(new Color(0.34f, 0.22f, 0.12f), new Color(0.18f, 0.11f, 0.06f)));
        for (int i = 0; i < 3; i++)
            Box(shop, "Ceiling beam", beam, new Vector3(0f, 2.78f, -0.6f + i * 1.9f), new Vector3(4.6f, 0.2f, 0.22f));
        Box(shop, "Ridge beam", beam, new Vector3(0f, 2.8f, 1.3f), new Vector3(0.22f, 0.18f, 5.6f));
        foreach (int s in new[] { -1, 1 })
            Box(shop, "Corner post", beam, new Vector3(s * 2.2f, 1.4f, -1.35f), new Vector3(0.2f, 2.8f, 0.2f));
    }

    // ---------------------------------------------------------------- outside

    static void Awning(Transform shop, Color accent)
    {
        Material canvas = Textured("Awning" + ColorKey(accent), Stripes(accent), 0.1f);
        Material wood = MeshForge.Lit("AwningPole", new Color(0.33f, 0.22f, 0.13f), 0.2f);
        Transform root = new GameObject("Awning").transform;
        root.SetParent(shop, false);
        root.localPosition = new Vector3(0f, 2.45f, 4.15f);
        root.localRotation = Quaternion.Euler(22f, 0f, 0f);

        Box(root, "Canvas", canvas, new Vector3(0f, 0f, 0.55f), new Vector3(3.3f, 0.03f, 1.1f));
        // Scalloped valance along the front edge.
        for (int i = 0; i < 11; i++)
        {
            float x = -1.5f + i * 0.3f;
            GameObject tab = Box(root, "Scallop", canvas, new Vector3(x, -0.07f, 1.1f), new Vector3(0.28f, 0.16f, 0.02f));
            tab.transform.localRotation = Quaternion.Euler(-22f, 0f, 0f);
        }
        // Two slim poles holding it up.
        foreach (int s in new[] { -1, 1 })
        {
            GameObject pole = Box(shop, "Awning pole", wood, new Vector3(s * 1.6f, 1.15f, 5.1f), new Vector3(0.07f, 2.3f, 0.07f));
            pole.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }
    }

    static void DoorLanterns(Transform shop)
    {
        foreach (int s in new[] { -1, 1 })
        {
            Vector3 at = new Vector3(s * 1.2f, 2.1f, 4.25f);
            Lantern(shop, at, true);
        }
    }

    // A wrought-iron lantern on a bracket; outside ones only glow after dusk.
    static void Lantern(Transform parent, Vector3 at, bool night)
    {
        Material iron = MeshForge.Lit("LanternIron", new Color(0.08f, 0.08f, 0.09f), 0.45f, 0.6f);
        Material glass = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "LanternGlass" };
        glass.color = new Color(1f, 0.78f, 0.45f);
        glass.EnableKeyword("_EMISSION");
        glass.SetColor("_EmissionColor", new Color(1f, 0.62f, 0.25f) * 2.5f);

        Transform root = new GameObject("Lantern").transform;
        root.SetParent(parent, false);
        root.localPosition = at;
        Box(root, "Bracket", iron, new Vector3(0f, 0.25f, -0.12f), new Vector3(0.04f, 0.04f, 0.3f));
        Box(root, "Cap", iron, new Vector3(0f, 0.16f, 0f), new Vector3(0.2f, 0.06f, 0.2f));
        Box(root, "Glass", glass, Vector3.zero, new Vector3(0.15f, 0.24f, 0.15f));
        Box(root, "Base", iron, new Vector3(0f, -0.14f, 0f), new Vector3(0.18f, 0.04f, 0.18f));

        Light l = new GameObject("LanternLight").AddComponent<Light>();
        l.transform.SetParent(root, false);
        l.type = LightType.Point;
        l.color = new Color(1f, 0.66f, 0.32f);
        l.range = night ? 7f : 9f;
        l.intensity = night ? 0f : 3.2f;
        l.shadows = LightShadows.None;
        if (night)
            root.gameObject.AddComponent<NightLamp>().Init(l, glass);
    }

    static void InteriorLight(Transform shop)
    {
        Material iron = MeshForge.Lit("LanternIron", new Color(0.08f, 0.08f, 0.09f), 0.45f, 0.6f);
        Box(shop, "Lantern chain", iron, new Vector3(0f, 2.55f, 0.9f), new Vector3(0.02f, 0.45f, 0.02f));
        Lantern(shop, new Vector3(0f, 2.2f, 0.9f), false);
        // Soft fill so the keeper, counter and shelves are never in the dark.
        foreach (Vector3 at in new[] { new Vector3(0f, 2.1f, -0.6f), new Vector3(0f, 2.2f, 3.0f) })
        {
            Light fill = new GameObject("ShopFill").AddComponent<Light>();
            fill.transform.SetParent(shop, false);
            fill.transform.localPosition = at;
            fill.type = LightType.Point;
            fill.color = new Color(1f, 0.84f, 0.66f);
            fill.range = 7f;
            fill.intensity = 1.6f;
            fill.shadows = LightShadows.None;
        }
        // A broad light from the ceiling floods the counter, keeper and goods.
        Light flood = new GameObject("ShopFlood").AddComponent<Light>();
        flood.transform.SetParent(shop, false);
        flood.transform.localPosition = new Vector3(0f, 2.7f, 1.2f);
        flood.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        flood.type = LightType.Spot;
        flood.spotAngle = 150f;
        flood.innerSpotAngle = 90f;
        flood.range = 6f;
        flood.intensity = 3f;
        flood.color = new Color(1f, 0.9f, 0.76f);
        flood.shadows = LightShadows.None;
    }

    static void Rug(Transform shop, Color accent)
    {
        Material rug = Textured("Rug" + ColorKey(accent), RugPattern(accent), 0.05f);
        GameObject r = Box(shop, "Rug", rug, new Vector3(0f, 0.012f, 2.3f), new Vector3(2.0f, 0.012f, 2.6f));
        r.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    // ---------------------------------------------------------------- inside

    static void Shelves(Transform shop, CastleShop.Kind kind, Color accent)
    {
        Material wood = MeshForge.Lit("ShopTimber2", Color.white, 0.3f, 0f,
            MeshForge.WoodGrain(new Color(0.44f, 0.29f, 0.16f), new Color(0.25f, 0.15f, 0.08f)));
        Material crate = MeshForge.Lit("Crate", Color.white, 0.2f, 0f,
            MeshForge.WoodGrain(new Color(0.6f, 0.45f, 0.28f), new Color(0.42f, 0.3f, 0.17f)));
        Material sack = MeshForge.Lit("Sack", new Color(0.72f, 0.62f, 0.45f), 0.05f);
        Material jar = MeshForge.Lit("Jar", new Color(0.55f, 0.32f, 0.2f), 0.6f);
        Material accentMat = MeshForge.Lit("ShopAccent" + ColorKey(accent), accent, 0.3f);

        // A shelf unit on the right wall (the left wall belongs to the tailor's rail).
        float x = 2.05f;
        for (int level = 0; level < 3; level++)
        {
            float y = 0.55f + level * 0.62f;
            Box(shop, "Shelf", wood, new Vector3(x, y, 1.6f), new Vector3(0.42f, 0.05f, 1.9f));
            for (int i = 0; i < 4; i++)
            {
                float z = 0.85f + i * 0.5f;
                int pick = (level * 4 + i + (int)kind) % 4;
                if (pick == 0) Box(shop, "Crate", crate, new Vector3(x, y + 0.14f, z), new Vector3(0.32f, 0.24f, 0.32f));
                else if (pick == 1) Round(shop, "Jar", jar, new Vector3(x, y + 0.1f, z), new Vector3(0.14f, 0.18f, 0.14f));
                else if (pick == 2) Round(shop, "Sack", sack, new Vector3(x, y + 0.12f, z), new Vector3(0.28f, 0.24f, 0.24f));
                else Box(shop, "Bundle", accentMat, new Vector3(x, y + 0.08f, z), new Vector3(0.26f, 0.12f, 0.2f));
            }
        }
        foreach (int s in new[] { -1, 1 })
            Box(shop, "Shelf upright", wood, new Vector3(x, 1.15f, 1.6f + s * 0.95f), new Vector3(0.42f, 2.3f, 0.05f));

        // A barrel and a stack of crates by the door.
        Material barrel = MeshForge.Lit("Barrel", Color.white, 0.25f, 0f,
            MeshForge.WoodGrain(new Color(0.48f, 0.32f, 0.18f), new Color(0.3f, 0.19f, 0.1f)));
        GameObject b = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        b.name = "Barrel";
        b.transform.SetParent(shop, false);
        b.transform.localPosition = new Vector3(-1.85f, 0.45f, 3.4f);
        b.transform.localScale = new Vector3(0.6f, 0.45f, 0.6f);
        b.GetComponent<Renderer>().sharedMaterial = barrel;
        Material band = MeshForge.Lit("BarrelBand", new Color(0.12f, 0.12f, 0.12f), 0.4f, 0.6f);
        foreach (float h in new[] { 0.2f, 0.7f })
        {
            GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.Destroy(ring.GetComponent<Collider>());
            ring.transform.SetParent(shop, false);
            ring.transform.localPosition = new Vector3(-1.85f, h, 3.4f);
            ring.transform.localScale = new Vector3(0.62f, 0.02f, 0.62f);
            ring.GetComponent<Renderer>().sharedMaterial = band;
        }
    }

    static void Goods(Transform shop, CastleShop.Kind kind, Color accent)
    {
        switch (kind)
        {
            case CastleShop.Kind.Guns:
            {
                // Real guns from the armoury, standing in a rack on the rear wall.
                foreach (Transform old in shop.GetComponentsInChildren<Transform>())
                    if (old.name == "Rifle stock" || old.name == "Rifle barrel")
                        Object.Destroy(old.gameObject);
                HuntWeapon[] show = { HuntWeapon.Shotgun, HuntWeapon.Rifle, HuntWeapon.Sniper, HuntWeapon.SMG };
                for (int i = 0; i < show.Length; i++)
                {
                    WeaponModel model = WeaponVisual.Build(show[i], shop);
                    if (model.root == null) continue;
                    model.root.name = "Display " + show[i];
                    Transform g = model.root.transform;
                    g.localPosition = new Vector3(-0.9f + i * 0.6f, 1.25f, -1.3f);
                    g.localRotation = Quaternion.Euler(-80f, 90f, 0f);
                    foreach (Collider c in g.GetComponentsInChildren<Collider>()) Object.Destroy(c);
                }
                Material crate = MeshForge.Lit("AmmoCrate", new Color(0.3f, 0.36f, 0.24f), 0.2f);
                for (int i = 0; i < 3; i++)
                    Box(shop, "Ammo crate", crate, new Vector3(-1.85f + (i % 2) * 0.05f, 0.18f + i * 0.34f, 1.4f), new Vector3(0.5f, 0.32f, 0.4f));
                break;
            }
            case CastleShop.Kind.Butchery:
            case CastleShop.Kind.Meat:
            {
                // Hams and sausages hanging on hooks from the front beam.
                Material ham = MeshForge.Lit("Ham", new Color(0.55f, 0.24f, 0.15f), 0.35f);
                Material sausage = MeshForge.Lit("Sausage", new Color(0.45f, 0.18f, 0.12f), 0.4f);
                Material iron = MeshForge.Lit("LanternIron", new Color(0.08f, 0.08f, 0.09f), 0.45f, 0.6f);
                for (int i = 0; i < 4; i++)
                {
                    float x = -1.2f + i * 0.8f;
                    Box(shop, "Hook", iron, new Vector3(x, 2.55f, -0.6f), new Vector3(0.015f, 0.3f, 0.015f));
                    if (i % 2 == 0) Round(shop, "Ham", ham, new Vector3(x, 2.15f, -0.6f), new Vector3(0.26f, 0.42f, 0.22f));
                    else
                        for (int k = 0; k < 3; k++)
                            Round(shop, "Sausage", sausage, new Vector3(x - 0.08f + k * 0.08f, 2.2f, -0.6f), new Vector3(0.06f, 0.36f, 0.06f));
                }
                break;
            }
            case CastleShop.Kind.Tanner:
            {
                // A pelt laced into a stretching frame.
                Material wood = MeshForge.Lit("FrameWood", new Color(0.4f, 0.27f, 0.15f), 0.2f);
                Material pelt = MeshForge.Lit("FramePelt", new Color(0.62f, 0.43f, 0.26f), 0.05f);
                Vector3 c = new Vector3(-1.7f, 1.3f, 1.4f);
                Box(shop, "Frame top", wood, c + new Vector3(0f, 0.7f, 0f), new Vector3(0.08f, 0.08f, 1.3f));
                Box(shop, "Frame bottom", wood, c + new Vector3(0f, -0.7f, 0f), new Vector3(0.08f, 0.08f, 1.3f));
                Box(shop, "Frame left", wood, c + new Vector3(0f, 0f, -0.65f), new Vector3(0.08f, 1.48f, 0.08f));
                Box(shop, "Frame right", wood, c + new Vector3(0f, 0f, 0.65f), new Vector3(0.08f, 1.48f, 0.08f));
                Box(shop, "Stretched pelt", pelt, c, new Vector3(0.02f, 1.1f, 0.95f));
                break;
            }
            case CastleShop.Kind.Clothes:
            {
                // Bolts of cloth on the counter in the tailor's colours.
                Color[] bolts = { accent, new Color(0.62f, 0.2f, 0.18f), new Color(0.82f, 0.74f, 0.55f), new Color(0.25f, 0.35f, 0.22f) };
                for (int i = 0; i < bolts.Length; i++)
                {
                    GameObject bolt = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    Object.Destroy(bolt.GetComponent<Collider>());
                    bolt.name = "Cloth bolt";
                    bolt.transform.SetParent(shop, false);
                    bolt.transform.localPosition = new Vector3(-0.55f + i * 0.36f, 1.02f, 0.05f);
                    bolt.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    bolt.transform.localScale = new Vector3(0.14f, 0.28f, 0.14f);
                    bolt.GetComponent<Renderer>().sharedMaterial = Textured("Bolt" + i, MeshForge.Fabric(bolts[i], "Bolt" + i), 0.1f);
                }
                break;
            }
            case CastleShop.Kind.Wood:
            {
                Material log = MeshForge.Lit("ShopLog", new Color(0.36f, 0.24f, 0.14f), 0.15f);
                for (int row = 0; row < 3; row++)
                    for (int i = 0; i < 4 - row; i++)
                    {
                        GameObject l = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        Object.Destroy(l.GetComponent<Collider>());
                        l.transform.SetParent(shop, false);
                        l.transform.localPosition = new Vector3(-1.85f, 0.14f + row * 0.24f, 0.7f + i * 0.26f + row * 0.13f);
                        l.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                        l.transform.localScale = new Vector3(0.24f, 0.4f, 0.24f);
                        l.GetComponent<Renderer>().sharedMaterial = log;
                    }
                Material iron = MeshForge.Lit("ToolIron", new Color(0.3f, 0.31f, 0.32f), 0.6f, 0.7f);
                Material handle = MeshForge.Lit("ToolHandle", new Color(0.45f, 0.3f, 0.16f), 0.3f);
                for (int i = 0; i < 3; i++)
                {
                    float z = -0.5f + i * 0.45f;
                    Box(shop, "Tool handle", handle, new Vector3(0.6f + i * 0.4f, 1.6f, -1.38f), new Vector3(0.05f, 0.8f, 0.05f));
                    Box(shop, "Tool head", iron, new Vector3(0.6f + i * 0.4f, 1.98f, -1.38f), new Vector3(0.22f, 0.1f, 0.05f));
                }
                break;
            }
        }
    }

    // ---------------------------------------------------------------- helpers

    static GameObject Box(Transform parent, string name, Material mat, Vector3 pos, Vector3 scale)
    {
        GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.Destroy(g.GetComponent<Collider>());
        g.name = name;
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
        return g;
    }

    static GameObject Round(Transform parent, string name, Material mat, Vector3 pos, Vector3 scale)
    {
        GameObject g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(g.GetComponent<Collider>());
        g.name = name;
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
        return g;
    }

    static string ColorKey(Color c) => ((int)(c.r * 255)).ToString("X2") + ((int)(c.g * 255)).ToString("X2") + ((int)(c.b * 255)).ToString("X2");

    static Material Textured(string key, Texture2D tex, float smooth)
    {
        if (cache.TryGetValue(key, out Material m) && m != null)
            return m;
        m = MeshForge.Lit(key, Color.white, smooth, 0f, tex);
        cache[key] = m;
        return m;
    }

    static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();

    static Texture2D Make(string key, int size, System.Func<int, int, Color> paint)
    {
        if (textures.TryGetValue(key, out Texture2D t) && t != null)
            return t;
        t = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = key, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, anisoLevel = 4 };
        var px = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                px[y * size + x] = paint(x, y);
        t.SetPixels(px);
        t.Apply(true);
        textures[key] = t;
        return t;
    }

    // Irregular flagstones with dark grout.
    static Texture2D Flagstones() => Make("Flagstones", 256, (x, y) =>
    {
        float u = x / 64f, v = y / 64f;
        int cx = Mathf.FloorToInt(u), cy = Mathf.FloorToInt(v);
        float best = 9f, second = 9f;
        int seed = 0;
        for (int j = -1; j <= 1; j++)
            for (int i = -1; i <= 1; i++)
            {
                int gx = cx + i, gy = cy + j;
                float hx = Hash(gx & 3, gy & 3) * 0.7f + 0.15f, hy = Hash((gy & 3) + 7, (gx & 3) + 3) * 0.7f + 0.15f;
                float d = new Vector2(gx + hx - u, gy + hy - v).magnitude;
                if (d < best) { second = best; best = d; seed = (gx & 3) * 5 + (gy & 3); }
                else if (d < second) second = d;
            }
        float edge = second - best;
        float tone = 0.62f + Hash(seed, 11) * 0.12f + (Mathf.PerlinNoise(x * 0.08f, y * 0.08f) - 0.5f) * 0.08f;
        Color stone = new Color(tone, tone * 0.96f, tone * 0.9f);
        return edge < 0.05f ? stone * 0.62f : stone;
    });

    // Coursed stone blocks.
    internal static Texture2D StoneBlocks() => Make("StoneBlocks", 256, (x, y) =>
    {
        int row = y / 32;
        int offset = (row % 2) * 32;
        int col = (x + offset) / 64;
        bool mortar = y % 32 < 3 || (x + offset) % 64 < 3;
        // Warm pale limestone, so the shops read clearly even on an overcast day.
        float tone = 0.74f + Hash(col, row) * 0.1f + (Mathf.PerlinNoise(x * 0.1f, y * 0.1f) - 0.5f) * 0.08f;
        Color c = new Color(tone, tone * 0.93f, tone * 0.82f);
        return mortar ? new Color(0.86f, 0.83f, 0.76f) : c;
    });

    static Texture2D Planks() => Make("CeilingPlanks", 256, (x, y) =>
    {
        int board = x / 32;
        bool gap = x % 32 < 2;
        float grain = Mathf.PerlinNoise(board * 3.1f, y * 0.04f) * 0.5f + Mathf.PerlinNoise(x * 0.4f, y * 0.02f) * 0.2f;
        Color c = Color.Lerp(new Color(0.36f, 0.24f, 0.13f), new Color(0.58f, 0.41f, 0.24f), grain + Hash(board, 2) * 0.3f);
        return gap ? c * 0.4f : c;
    });

    static Texture2D Stripes(Color accent) => Make("Stripes" + ColorKey(accent), 128, (x, y) =>
    {
        bool stripe = (x / 16) % 2 == 0;
        Color cream = new Color(0.93f, 0.89f, 0.8f);
        float weave = 0.94f + 0.06f * ((x + y) % 2);
        return (stripe ? accent : cream) * weave;
    });

    static Texture2D RugPattern(Color accent) => Make("Rug" + ColorKey(accent), 128, (x, y) =>
    {
        float u = Mathf.Abs(x - 63.5f) / 64f, v = Mathf.Abs(y - 63.5f) / 64f;
        float m = Mathf.Max(u, v);
        Color deep = new Color(0.45f, 0.1f, 0.08f), cream = new Color(0.86f, 0.78f, 0.6f);
        Color c = m > 0.9f ? cream : m > 0.82f ? accent : m > 0.55f ? deep : ((u + v) * 8f % 2f < 1f ? accent : deep);
        return c * (0.92f + 0.08f * ((x * 7 + y * 3) % 2));
    });

    static float Hash(int a, int b)
    {
        int h = a * 374761393 + b * 668265263;
        h = (h ^ (h >> 13)) * 1274126177;
        return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
    }
}

/// <summary>Outside lanterns: dark by day, lit warmly after dusk with a faint flicker.</summary>
public class NightLamp : MonoBehaviour
{
    Light lamp;
    Material glass;
    float seed;

    public void Init(Light light, Material glassMat)
    {
        lamp = light;
        glass = glassMat;
        seed = Random.value * 10f;
    }

    void Update()
    {
        if (lamp == null) return;
        DayNightCycle day = DayNightCycle.Instance;
        float dark = day != null ? Mathf.Clamp01(1f - day.Daylight / 0.75f) : 0f;
        if (day != null && day.IsNight) dark = 1f;
        float f = 0.9f + 0.1f * Mathf.PerlinNoise(Time.time * 2.5f + seed, 0f);
        lamp.intensity = 2.2f * dark * f;
        lamp.enabled = dark > 0.02f;
        if (glass != null)
            glass.SetColor("_EmissionColor", new Color(1f, 0.62f, 0.25f) * Mathf.Lerp(0.15f, 2.5f, dark) * f);
    }
}

/// <summary>A hanging shop sign rocking gently in the breeze.</summary>
public class SignSway : MonoBehaviour
{
    float seed;
    void Start() { seed = Random.value * 10f; }
    void Update()
    {
        float wind = HuntingGame.Wind.WindSystem.Current != null ? Mathf.Clamp01(HuntingGame.Wind.WindSystem.Current.Strength) : 0.4f;
        transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(Time.time * 1.3f + seed) * (3f + wind * 7f));
    }
}
