using System.Collections.Generic;
using HuntingGame.Survival;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Four stalls in the castle courtyard, each with a keeper: guns, clothes, a tanner who skins
/// carcasses and buys pelts (the main source of coins), and a butcher who cooks.
/// Food and timber are sold at the Castle town market just outside (VillageMarket), so they
/// are not repeated here.
/// </summary>
public class CastleMarket : MonoBehaviour
{
    /// <summary>Centre of the castle market, if it has been placed.</summary>
    public static bool TryGetCenter(out Vector3 position)
    {
        position = center;
        return placed;
    }

    static Vector3 center;
    static bool placed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetMarket() { placed = false; center = Vector3.zero; station = null; wanted = false; posts.Clear(); escort = null; }

    /// <summary>Builds the castle market at the castle, once.</summary>
    public static void Place()
    {
        if (placed)
            return;

        Transform castle = FindCastle();
        if (castle == null)
            return;

        if (castle.Find("CastleShops") != null)
        {
            MarkPlaced(castle.Find("CastleShops"));
            return;
        }

        float step;
        float floorY;
        bool measured = TryMeasure(castle, out step, out floorY);
        if (!measured)
            return;

        GameObject root = new GameObject("CastleShops");
        root.transform.SetParent(castle, false);
        root.transform.localPosition = Vector3.zero;
        root.transform.localRotation = Quaternion.identity;
        root.transform.localScale = Vector3.one;

        float gap = Mathf.Max(5.1f / Mathf.Abs(root.transform.lossyScale.x), Mathf.Clamp(3.5f * step, 2.6f, 3.6f));
        float range = 2.8f;
        float z = Mathf.Clamp(-3f * step, -10f, -2f);
        float y = floorY;

        // Rooms have world-sized interiors even when the castle root is scaled.
        Add(root.transform, CastleShop.Kind.Guns, -1.5f * gap, y, z, range);
        Add(root.transform, CastleShop.Kind.Clothes, -0.5f * gap, y, z, range);
        Add(root.transform, CastleShop.Kind.Tanner, 0.5f * gap, y, z, range);
        Add(root.transform, CastleShop.Kind.Butchery, 1.5f * gap, y, z, range);

        MarkPlaced(root.transform);
    }

    static void MarkPlaced(Transform shops)
    {
        placed = true;
        center = shops.position;
        InstallGates(shops.parent);
        foreach (var castle in Object.FindObjectsByType<CastleBuilder>(FindObjectsInactive.Exclude))
            InstallGates(castle.transform);
        var stronghold = GameObject.Find("Stronghold");
        if (stronghold != null) InstallGates(stronghold.transform);
    }

    static void InstallGates(Transform castle)
    {
        foreach (Transform piece in castle)
        {
            if (!piece.name.StartsWith("Gate_2x4") || piece.name.Contains("doorway") || piece.GetComponent<CastleMarket>() != null) continue;
            Renderer mesh = piece.GetComponentInChildren<Renderer>();
            if (mesh == null) continue;
            var door = GameObject.CreatePrimitive(PrimitiveType.Cube);
            door.name = "Night gate";
            door.transform.SetPositionAndRotation(mesh.bounds.center, castle.rotation);
            Vector3 size = mesh.localBounds.size;
            float width = Mathf.Max(mesh.transform.TransformVector(Vector3.right * size.x).magnitude,
                mesh.transform.TransformVector(Vector3.forward * size.z).magnitude);
            door.transform.localScale = new Vector3(width, Mathf.Max(3f, mesh.bounds.size.y), 0.4f);
            door.transform.SetParent(piece, true);
            door.GetComponent<Renderer>().sharedMaterial = MeshForge.Lit("NightGateOak", new Color(0.28f,0.16f,0.08f), 0.2f);
            var guardPost = piece.gameObject.AddComponent<CastleMarket>();
            guardPost.gate = door;
            posts.Add(guardPost);
            if (station == null) station = guardPost;
            door.SetActive(false);
        }
    }

    GameObject gate;
    static CastleMarket station;
    static readonly List<CastleMarket> posts = new List<CastleMarket>();
    static Villager escort;
    static bool wanted;
    /// <summary>True while the player is being escorted to, entering, or held in the castle cell.</summary>
    public static bool InCustody => BeingEscorted || (station != null && (station.detained || station.enteringCell));
    /// <summary>True while a guard is leading the player to the cell.</summary>
    public static bool BeingEscorted => escort != null;
    /// <summary>
    /// True after the player has killed a villager. Guards arrest a wanted player on sight.
    /// </summary>
    public static bool Wanted => wanted;
    /// <summary>The spot at the cell door where escorted prisoners are taken.</summary>
    internal static Vector3 Intake { get; private set; }
    /// <summary>True if this guard is the one escorting the player.</summary>
    internal static bool IsEscort(Villager guard) => escort == guard && guard != null;
    bool detained, negotiated, sawNight;
    bool enteringCell;
    float entryTime;
    int bail;
    GameObject cell;
    Vector3 releasePoint;
    string answer;

    /// <summary>Marks the player as wanted for killing a villager.</summary>
    public static void ReportKilling()
    {
        if (InCustody) return;
        wanted = true;
        Inventory.Instance?.ShowNotice("Wanted for killing a villager. Guards will arrest you on sight.");
    }

    static CastleMarket NearestPost(Vector3 position)
    {
        CastleMarket nearest = null;
        float best = float.PositiveInfinity;
        foreach (var post in posts)
        {
            if (post == null || !post.isActiveAndEnabled || post.gate == null) continue;
            float d = (post.gate.transform.position - position).sqrMagnitude;
            if (d < best) { nearest = post; best = d; }
        }
        return nearest;
    }

    /// <summary>Gate position of the guard post nearest to a point, if there is one.</summary>
    public static bool TryCheckpoint(Vector3 position, out Vector3 point)
    {
        var post = NearestPost(position);
        point = post == null ? default : post.gate.transform.position;
        return post != null;
    }

    /// <summary>
    /// A guard catches a wanted player and starts leading them to the cell. Returns false if the arrest
    /// can't happen.
    /// </summary>
    internal static bool Catch(Villager guard, Transform player)
    {
        if (!wanted || InCustody || player == null || !guard.CanCatch(player)) return false;
        var post = NearestPost(guard.transform.position);
        if (post == null) return false;
        Vector3 outward = post.Outward();
        Vector3 gatePosition = post.gate.transform.position;
        float side = Vector3.Dot(guard.transform.position - gatePosition, outward) < 0f ? -1f : 1f;
        Vector3 approach = outward * (side * 3.5f);
        gatePosition.y = guard.transform.position.y;
        Vector3 threshold = WorldGround.Snap(gatePosition + approach);
        if (!guard.PrepareEscort(threshold, player))
        {
            threshold = WorldGround.Snap(gatePosition - approach);
            if (!guard.PrepareEscort(threshold, player)) return false;
        }
        Intake = threshold;
        if (GameHUD.ConversationPartner != null) GameHUD.Instance.EndConversation();
        Inventory.Instance?.CloseBag();
        if (RideableHorse.Mounted != null) RideableHorse.Mounted.Dismount();
        station = post;
        escort = guard;
        return true;
    }

    Vector3 Outward()
    {
        Vector3 direction = Vector3.ProjectOnPlane(gate.transform.position - transform.parent.position, Vector3.up);
        return direction.sqrMagnitude > 0.01f ? direction.normalized : transform.forward;
    }

    /// <summary>
    /// The escort has ended. If the guard and the player reached the cell door, the player is taken in.
    /// </summary>
    internal static void EndEscort(Villager guard, bool arrived)
    {
        if (!IsEscort(guard)) return;
        bool atDoor = arrived && station != null && PlayerView.Body() != null &&
            Vector3.Distance(guard.transform.position, Intake) < 1f &&
            Vector3.Distance(PlayerView.Position(), Intake) < 3f;
        escort = null;
        if (atDoor)
        {
            station.enteringCell = true;
            station.entryTime = 0f;
        }
    }

    void OnDisable()
    {
        if (station != this) return;
        enteringCell = false;
        if (detained && PlayerView.Body() != null) Release();
        escort = null;
        station = null;
    }

    void OnDestroy()
    {
        posts.Remove(this);
    }

    void Book()
    {
        if (RideableHorse.Mounted != null) RideableHorse.Mounted.Dismount();
        Vector3 outward = Outward();
        releasePoint = WorldGround.Snap(gate.transform.position + outward * 5f) + Vector3.up;
        if (cell == null)
        {
            cell = new GameObject("Castle dungeon");
            cell.transform.position = gate.transform.position - Vector3.up * 18f;
            cell.transform.SetParent(transform, true);
            CellPiece(new Vector3(0,-0.2f,0), new Vector3(5,0.4f,6));
            CellPiece(new Vector3(0,3.6f,0), new Vector3(5,0.3f,6));
            CellPiece(new Vector3(-2.5f,1.8f,0), new Vector3(0.3f,3.6f,6));
            CellPiece(new Vector3(2.5f,1.8f,0), new Vector3(0.3f,3.6f,6));
            CellPiece(new Vector3(0,1.8f,-3), new Vector3(5,3.6f,0.3f));
            for (int i = -5; i <= 5; i++) CellPiece(new Vector3(i*0.45f,1.8f,2),new Vector3(0.08f,3.6f,0.08f));
            var lamp = new GameObject("Lantern").AddComponent<Light>();
            lamp.transform.SetParent(cell.transform,false);
            lamp.transform.localPosition = new Vector3(1,2.8f,1);
            lamp.color = new Color(1f,0.76f,0.48f);
            lamp.range = 9f;
        }
        cell.SetActive(true);
        detained = true;
        wanted = negotiated = false;
        bail = 30;
        answer = "Guard: You're booked for killing a villager. Bail is 30 coins, or you can serve the night.";
        sawNight = DayNightCycle.Instance != null && DayNightCycle.Instance.IsNight;
        Relocate(cell.transform.position + Vector3.up, Vector3.forward);
    }

    void CellPiece(Vector3 offset, Vector3 size)
    {
        var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.transform.position = cell.transform.position + offset;
        part.transform.localScale = size;
        part.transform.SetParent(cell.transform,true);
        part.GetComponent<Renderer>().sharedMaterial = MeshForge.Lit("DungeonStone", Color.gray, 0.2f);
    }

    /// <summary>
    /// Moves the player to a point facing a direction (used to put the player in and out of the cell).
    /// </summary>
    internal static void Relocate(Vector3 point, Vector3 forward)
    {
        Transform player = PlayerView.Body();
        var controller = player.GetComponent<CharacterController>();
        bool active = controller != null && controller.enabled;
        if (active) controller.enabled = false;
        player.SetPositionAndRotation(point, Quaternion.LookRotation(forward));
        if (active) controller.enabled = true;
    }

    void Release()
    {
        detained = false;
        Relocate(releasePoint, gate.transform.forward);
        cell.SetActive(false);
        Inventory.Instance?.ShowNotice("Guard: Your sentence is settled. You're free to go.");
    }

    void OnGUI()
    {
        if (enteringCell && !GamePause.Active)
        {
            Color previous = GUI.color;
            GUI.depth = -100;
            GUI.color = new Color(0f, 0f, 0f, Mathf.Clamp01(Mathf.Min(entryTime, 1.6f - entryTime) / 0.5f));
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = previous;
            ScreenText.Centered("Entering the castle jail", Screen.height * 0.65f);
            return;
        }
        if (station == this && BeingEscorted && !GamePause.Active)
        {
            int metres = Mathf.CeilToInt(Vector3.ProjectOnPlane(PlayerView.Position() - Intake, Vector3.up).magnitude);
            ScreenText.Centered("Under arrest  ·  Castle checkpoint " + metres + " m", Screen.height * 0.80f);
        }
        if (!detained || GamePause.Active) return;
        GUILayout.BeginArea(new Rect((Screen.width-400)/2, Screen.height*0.55f, 400, 190), GUI.skin.box);
        GUILayout.Label("CASTLE PRISON");
        GUILayout.Label(answer);
        if (!negotiated && GUILayout.Button("Negotiate bail"))
        {
            negotiated = true;
            bail = VillageReputation.Trust >= 25 ? 10 : 20;
            answer = "Guard: I'll accept " + bail + " coins. That's my final offer.";
        }
        if (GUILayout.Button("Pay " + bail + " coins"))
        {
            if (Inventory.Instance != null && Inventory.Instance.SpendCoins(bail)) Release();
            else answer = "Guard: You don't have enough. You can serve the night.";
        }
        if (detained && DayNightCycle.Instance != null && GUILayout.Button("Serve the night until dawn"))
        {
            DayNightCycle.Instance.AdvanceToMorning();
            Release();
        }
        GUILayout.EndArea();
    }
    void Update()
    {
        if (gate == null) return;
        bool closed = DayNightCycle.Instance != null && DayNightCycle.Instance.IsNight;
        if (gate.activeSelf != closed) gate.SetActive(closed);
        if (enteringCell)
        {
            AdvanceEntry(Time.deltaTime);
            return;
        }
        if (detained && DayNightCycle.Instance != null)
        {
            if (closed) sawNight = true;
            else if (sawNight) Release();
        }
        if (!InCustody && Vector3.Distance(PlayerView.Position(), gate.transform.position) < 9f)
        {
            if (!wanted) GameHUD.Instance?.ShowWorldTag(gate.transform.position, "Castle checkpoint",
                closed ? "Guard: Halt. No entry until dawn." : "Guard: You may enter. Gates close at dusk.");
        }
    }

    void AdvanceEntry(float dt)
    {
        if (PlayerView.Body() == null || (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead))
        {
            enteringCell = false;
            return;
        }
        entryTime += dt;
        if (!detained && entryTime >= 0.6f) Book();
        if (entryTime >= 1.6f) enteringCell = false;
    }

    static void Add(Transform root, CastleShop.Kind kind, float x, float y, float z, float range)
    {
        GameObject stall = new GameObject(kind.ToString());
        stall.transform.SetParent(root, false);
        stall.transform.localPosition = new Vector3(x, y, z);
        stall.transform.localRotation = Quaternion.identity; // shopfronts face the courtyard, not the castle wall
        Vector3 parentScale = root.lossyScale;
        stall.transform.localScale = new Vector3(1f / Mathf.Max(0.001f, Mathf.Abs(parentScale.x)),
            1f / Mathf.Max(0.001f, Mathf.Abs(parentScale.y)), 1f / Mathf.Max(0.001f, Mathf.Abs(parentScale.z)));
        stall.transform.position = WorldGround.Snap(stall.transform.position);
        CastleShop shop = stall.AddComponent<CastleShop>();
        shop.Setup(kind, range);
    }

    static Transform FindCastle()
    {
        CastleBuilder[] builders = Object.FindObjectsByType<CastleBuilder>(FindObjectsInactive.Exclude);
        for (int i = 0; i < builders.Length; i++)
        {
            if (builders[i] != null && builders[i].transform.childCount > 0)
                return builders[i].transform;
        }

        string[] names = { "Stronghold", "newCastle", "Castle", "Castleie" };
        for (int i = 0; i < names.Length; i++)
        {
            GameObject go = GameObject.Find(names[i]);
            if (go != null && go.transform.childCount > 0)
                return go.transform;
        }

        return null;
    }

    static bool TryMeasure(Transform castle, out float step, out float floorY)
    {
        step = 0f;
        floorY = 0f;
        float maxX = 0f;
        bool foundPiece = false;
        for (int i = 0; i < castle.childCount; i++)
        {
            Transform child = castle.GetChild(i);
            if (child == null)
                continue;
            string name = child.name;
            if (!name.StartsWith("Tower") && !name.StartsWith("Wall") && !name.StartsWith("Gate"))
                continue;
            foundPiece = true;
            maxX = Mathf.Max(maxX, Mathf.Abs(child.localPosition.x));
        }

        if (!foundPiece || maxX < 1f)
            return false;

        step = maxX / 11f;
        return step > 0.05f && step < 20f;
    }
}

/// <summary>
/// One shop stall in the castle market with its keeper: guns, clothes, wood, meat, butcher, tanner or horse
/// tack. Handles walking in, the shop window and number-key purchases.
/// </summary>
public class CastleShop : MonoBehaviour
{
    // ---------------------------------------------------------------- prices
    // Testing mode (Escape > Settings) makes the whole market free; otherwise everything
    // costs coins, earned by selling pelts and meat.
    public static bool FreeMarket => GameSettings.TestingMode;

    static string Tag(int coins) => FreeMarket ? "FREE" : coins + " coins";

    static bool Charge(int coins)
    {
        if (FreeMarket || coins <= 0)
            return true;
        Inventory inv = Inventory.Instance;
        if (inv == null)
            return false;
        if (inv.coins < coins || !inv.SpendCoins(coins))
        {
            Notice("Need " + coins + " coins. Sell pelts at the tanner and meat at the butcher.");
            return false;
        }
        return true;
    }

    static void Refund(int coins)
    {
        if (!FreeMarket && coins > 0 && Inventory.Instance != null)
            Inventory.Instance.RefundCoins(coins);
    }

    static int GunPrice(HuntWeapon w)
    {
        switch (w)
        {
            case HuntWeapon.Pistol: return 20;
            case HuntWeapon.Shotgun: return 45;
            case HuntWeapon.SMG: return 70;
            case HuntWeapon.Brush: return 75;
            case HuntWeapon.Carbine: return 85;
            case HuntWeapon.Scout: return 95;
            case HuntWeapon.PatrolCarbine: return 100;
            case HuntWeapon.Rifle: return 110;
            case HuntWeapon.SportingRifle: return 120;
            case HuntWeapon.Sniper: return 160;
            case HuntWeapon.Alpine: return 180;
            case HuntWeapon.Sentinel: return 200;
            case HuntWeapon.Ridge: return 240;
            default: return 60;
        }
    }

    static int AmmoPrice(HuntWeapon w) => Mathf.Max(3, GunPrice(w) / 12);
    static int SkinPrice(int skin) => Mathf.Max(GunSkins.Price(skin), 20 + skin * 10);
    static readonly int[] ClothesPrice = { 35, 30, 25, 15, 45, 12, 12, 10, 28, 60 };
    const int SmallLogsPrice = 6, LargeLogsPrice = 9, RawMeatPrice = 6, CookedMeatPrice = 9;
    const int PickaxePrice = 15, BaitPrice = 6, LighterPrice = 18, LighterRentPrice = 3;

    /// <summary>Kinds of shop.</summary>
    public enum Kind
    {
        Guns,
        Clothes,
        Wood,
        Meat,
        Butchery,
        Tanner,
        Tack
    }

    static readonly List<CastleShop> Shops = new List<CastleShop>();
    /// <summary>The shop run by a villager, or null.</summary>
    public static CastleShop ForKeeper(Villager keeper) => Shops.Find(shop => shop != null && shop.Keeper == keeper);

    /// <summary>The shop of a kind closest to a point, or null if there is none.</summary>
    public static CastleShop Nearest(Kind kind, Vector3 from)
    {
        CastleShop best = null;
        float bestDistance = float.MaxValue;
        foreach (CastleShop shop in Shops)
        {
            if (shop == null || !shop.isActiveAndEnabled || shop.ShopKind != kind) continue;
            float distance = (shop.transform.position - from).sqrMagnitude;
            if (distance < bestDistance) { best = shop; bestDistance = distance; }
        }
        return best;
    }

    /// <summary>The shop of a kind closest to the player, for directions.</summary>
    public static CastleShop Find(Kind kind) => Nearest(kind, PlayerView.Position());

    /// <summary>What this shop sells.</summary>
    public Kind ShopKind { get; private set; }
    float range = 2.4f;
    bool numberKeys, hasRoom, entered;
    GameObject shopDoor;
    HorseTackShop saddler;
    bool skinShop, rifleRack, packShop;
    HuntWeapon skinWeapon = HuntWeapon.Pistol;
    /// <summary>The villager who runs the shop.</summary>
    public Villager Keeper { get; set; }
    Villager lighterKeeper => ShopKind == Kind.Guns ? Keeper : null;
    float nextKeeperStrike;
    float punchUntil;

    void LateUpdate()
    {
        if (lighterKeeper == null || ShopKind != Kind.Guns) return;
        Inventory inv = Inventory.Instance;
        PlayerHealth health = PlayerHealth.Instance;
        bool overdue = inv != null && inv.LighterDueBack && inv.lighterSeconds <= 0f;
        if (lighterKeeper.Down || lighterKeeper.Sleeping || !overdue || health == null || health.isDead || Time.timeScale <= 0f) return;
        Vector3 toward = health.transform.position - lighterKeeper.transform.position;
        toward.y = 0f;
        if (toward.sqrMagnitude > 9f || toward.sqrMagnitude < 0.001f) return;
        lighterKeeper.transform.rotation = Quaternion.LookRotation(toward);
        if (Time.time >= nextKeeperStrike)
        {
            // Only strike a player in reach, with an unobstructed line across the counter.
            Vector3 from = lighterKeeper.transform.position + Vector3.up * 1.4f;
            Vector3 to = health.transform.position + Vector3.up * 1.2f;
            bool clear = !Physics.Linecast(from, to, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore)
                || hit.transform == health.transform || hit.transform.IsChildOf(health.transform);
            if (clear)
            {
                nextKeeperStrike = Time.time + 1.5f;
                punchUntil = Time.time + 0.4f;
                health.TakeDamage(5f, "Overdue lighter rental");
                Notice("Return my lighter! Press 6 at the gun shop, or buy it.");
            }
        }
        if (Time.time < punchUntil && lighterKeeper.armR != null)
            lighterKeeper.armR.localRotation = Quaternion.Euler(-85f, 0f, 0f);
    }

    /// <summary>
    /// True when the number keys belong to a shop (or furniture placement), so they don't switch hotbar
    /// slots.
    /// </summary>
    public static bool BlockingHotbar()
    {
        if (FurniturePlacement.Active)
            return true;
        if (Inventory.IsOpen)
            return false;

        CastleShop shop = Closest();
        return shop != null && shop.numberKeys && shop.Ready();
    }

    /// <summary>True when the nearest shop is the butchery.</summary>
    public static bool AtButchery()
    {
        CastleShop shop = Closest();
        return shop != null && shop.ShopKind == Kind.Butchery;
    }

    /// <summary>Sets up a shop of a kind with its use range, optionally building its stall.</summary>
    public void Setup(Kind kind, float useRange, bool buildStall = true)
    {
        ShopKind = kind;
        range = useRange;
        numberKeys = kind != Kind.Butchery;
        if (kind == Kind.Tack) saddler = GetComponent<HorseTackShop>();
        hasRoom = buildStall;
        if (hasRoom)
            BuildRoom();
    }

    void OnEnable()
    {
        if (!Shops.Contains(this))
            Shops.Add(this);
    }

    void OnDisable()
    {
        Shops.Remove(this);
    }

    void Update()
    {
        if (hasRoom) UpdateDoor();
        PushHud();
        if (!Ready() || Keyboard.current == null)
            return;

        if (ShopKind == Kind.Guns)
            TickGuns();
        else if (ShopKind == Kind.Clothes)
            TickClothes();
        else if (ShopKind == Kind.Wood)
            TickWood();
        else if (ShopKind == Kind.Meat)
            TickMeat();
        else if (ShopKind == Kind.Tanner)
            TickTanner();
        else if (ShopKind == Kind.Tack)
            saddler.HandleKeys(Keyboard.current);
    }

    /// <summary>Sends the stall menu (or the gun-shop sign) to the HUD, which draws it in the game's style.</summary>
    bool AtDoor()
    {
        if (!hasRoom || entered || PlayerView.Body() == null || IntroCutscene.Playing ||
            GamePause.Active || Inventory.IsOpen || RideableHorse.IsRiding ||
            (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead)) return false;
        Vector3 p = transform.InverseTransformPoint(PlayerView.Position());
        return Mathf.Abs(p.x) < 1.1f && Mathf.Abs(p.y) < 2f && p.z >= 4.12f && p.z < 5.9f;
    }

    void UpdateDoor()
    {
        if (!hasRoom || PlayerView.Body() == null)
        {
            entered = false;
            return;
        }
        Vector3 p = transform.InverseTransformPoint(PlayerView.Position());
        entered = p.z < 4.6f && p.z > -1.6f && Mathf.Abs(p.x) < 2.4f && Mathf.Abs(p.y) < 2.5f;
    }

    /// <summary>True when the player is inside or right at the front of any castle shop.</summary>
    public static bool PlayerAtAnyShop()
    {
        if (PlayerView.Body() == null) return false;
        Vector3 at = PlayerView.Position();
        foreach (CastleShop s in Shops)
        {
            if (s == null || !s.hasRoom) continue;
            Vector3 p = s.transform.InverseTransformPoint(at);
            if (p.z < 8f && p.z > -2f && Mathf.Abs(p.x) < 3.5f && Mathf.Abs(p.y) < 3f) return true;
        }
        return false;
    }

    void PushHud()
    {
        GameHUD hud = GameHUD.Instance;
        if (hud == null)
            return;

        if (!Ready())
        {
            if (ShopKind == Kind.Guns && !Inventory.IsOpen)
            {
                float distance = Vector3.Distance(PlayerView.Position(), transform.position);
                if (distance < 65f)
                    hud.ShowWorldTag(transform.position + Vector3.up * 2.8f, "GUN SHOP  " + Mathf.RoundToInt(distance) + " m",
                                     "Gun skins  ·  Ammo  ·  Lighters");
            }
            return;
        }

        string status = ShopKind == Kind.Tack
            ? (RideableHorse.IsRiding ? "FITTING YOUR MOUNT" : "RIDE YOUR HORSE HERE FOR A FITTING")
            : FreeMarket ? "FREE MARKET (TESTING)" : (Inventory.Instance != null ? Inventory.Instance.coins + " COINS" : "");
        hud.ShowShop(Title(), status, OfferLines(), saddler != null ? saddler.Icons : null);
    }

    void OnGUI()
    {

        // With the HUD up, PushHud draws all of this in the game's style.
        if (GameHUD.Instance != null)
            return;

        if (!Ready())
        {
            if (ShopKind == Kind.Guns && Camera.main != null && !Inventory.IsOpen)
            {
                float distance = Vector3.Distance(PlayerView.Position(), transform.position);
                Vector3 label = Camera.main.WorldToScreenPoint(transform.position + Vector3.up * 2.8f);
                if (distance < 65f && label.z > 0f)
                    GUI.Box(new Rect(label.x - 110f, Screen.height - label.y - 22f, 220f, 44f),
                        "GUN SHOP  " + Mathf.RoundToInt(distance) + " m\nSkins / Ammo / Lighters");
            }
            return;
        }

        float y = Screen.height * 0.56f;
        float line = 22f * ScreenText.Scale;
        ScreenText.Centered(Title(), y, 26);
        string[] lines = OfferLines();
        for (int i = 0; i < lines.Length; i++)
            ScreenText.Centered(lines[i], y + line * (i + 1), 18);
    }

    bool Ready()
    {
        if (ShopKind == Kind.Tack && GamePause.Active) return false;
        if (Keeper != null && (Keeper.Down || Keeper.Sleeping)) return false;
        if (DayNightCycle.Instance != null && DayNightCycle.Instance.IsNight) return false;
        if (FurniturePlacement.Active)
            return false;
        if (Inventory.IsOpen)
            return false;
        if (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead)
            return false;
        return Closest() == this;
    }

    static CastleShop Closest()
    {
        Vector3 player = PlayerView.Position();
        CastleShop best = null;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < Shops.Count; i++)
        {
            CastleShop shop = Shops[i];
            if (shop == null)
                continue;
            Vector3 offset = player - shop.transform.position;
            if (Mathf.Abs(offset.y) > 2.5f) continue;
            if (shop.hasRoom)
            {
                Vector3 local = shop.transform.InverseTransformPoint(player);
                if (!shop.entered || Mathf.Abs(local.x) > 2.32f || local.z < -1.45f || local.z > 4.12f) continue;
            }
            offset.y = 0f;
            float distance = offset.magnitude;
            if ((!shop.hasRoom && distance > shop.range) || distance >= bestDistance)
                continue;
            best = shop;
            bestDistance = distance;
        }

        return best;
    }

    void TickGuns()
    {
        if (!skinShop && Keyboard.current.backquoteKey.wasPressedThisFrame) { rifleRack = !rifleRack; return; }
        if (rifleRack && !skinShop)
        {
            for (int i = 7; i < Rack.Length; i++)
                if (Keyboard.current[(Key)((int)Key.Digit1 + i - 7)].wasPressedThisFrame) GunOrAmmo(i);
            return;
        }
        if (!skinShop && Keyboard.current.minusKey.wasPressedThisFrame) { GunOrAmmo(5); return; }
        if (!skinShop && Keyboard.current.equalsKey.wasPressedThisFrame) { GunOrAmmo(6); return; }
        if (Keyboard.current.digit9Key.wasPressedThisFrame)
        {
            skinShop = !skinShop;
            return;
        }
        if (skinShop)
        {
            if (Keyboard.current.digit0Key.wasPressedThisFrame) NextSkinWeapon();
            else if (Keyboard.current.digit1Key.wasPressedThisFrame) BuySkin(0);
            else if (Keyboard.current.digit2Key.wasPressedThisFrame) BuySkin(1);
            else if (Keyboard.current.digit3Key.wasPressedThisFrame) BuySkin(2);
            else if (Keyboard.current.digit4Key.wasPressedThisFrame) BuySkin(3);
            else if (Keyboard.current.digit5Key.wasPressedThisFrame) BuySkin(4);
            else if (Keyboard.current.digit6Key.wasPressedThisFrame) BuySkin(5);
            else if (Keyboard.current.digit7Key.wasPressedThisFrame) BuySkin(6);
            else if (Keyboard.current.digit8Key.wasPressedThisFrame) BuySkin(7);
            return;
        }
        if (Keyboard.current.digit0Key.wasPressedThisFrame)
        {
            BuyNightVision();
            return;
        }
        if (Keyboard.current.digit1Key.wasPressedThisFrame)
            GunOrAmmo(0);
        else if (Keyboard.current.digit2Key.wasPressedThisFrame)
            GunOrAmmo(1);
        else if (Keyboard.current.digit3Key.wasPressedThisFrame)
            GunOrAmmo(2);
        else if (Keyboard.current.digit4Key.wasPressedThisFrame)
            GunOrAmmo(3);
        else if (Keyboard.current.digit7Key.wasPressedThisFrame)
            GunOrAmmo(4);
        else if (Keyboard.current.digit8Key.wasPressedThisFrame)
            BuyHuntingGear();
        else if (Keyboard.current.digit5Key.wasPressedThisFrame)
            BuyLighter();
        else if (Keyboard.current.digit6Key.wasPressedThisFrame)
            RentOrReturnLighter();
    }

    void TickClothes()
    {
        if (Keyboard.current.backquoteKey.wasPressedThisFrame) { packShop = !packShop; return; }
        if (packShop)
        {
            for (int i = 0; i < Inventory.PackFinishes.Length; i++)
                if (Keyboard.current[TailorStock[i].key].wasPressedThisFrame)
                    Inventory.Instance?.SelectPackFinish(i, FreeMarket);
            return;
        }
        for (int i = 0; i < TailorStock.Length; i++)
            if (Keyboard.current[TailorStock[i].key].wasPressedThisFrame)
            {
                SelectClothing(i);
                return;
            }
    }

    void TickWood()
    {
        if (Keyboard.current.digit1Key.wasPressedThisFrame)
        {
            if (Charge(SmallLogsPrice)) Notice("Collected " + Inventory.Instance.GiveWood(3) + " wood.");
        }
        else if (Keyboard.current.digit2Key.wasPressedThisFrame)
        {
            if (Charge(LargeLogsPrice)) Notice("Collected " + Inventory.Instance.GiveWood(5) + " wood.");
        }
        else if (Keyboard.current.digit3Key.wasPressedThisFrame)
            FurniturePlacement.Begin();
    }

    void TickMeat()
    {
        if (Keyboard.current.digit1Key.wasPressedThisFrame)
            BuyMeat(false);
        else if (Keyboard.current.digit2Key.wasPressedThisFrame)
            BuyMeat(true);
        else if (Keyboard.current.digit3Key.wasPressedThisFrame)
            SellMeat(false);
        else if (Keyboard.current.digit4Key.wasPressedThisFrame)
            SellMeat(true);
    }

    void SellMeat(bool cooked)
    {
        Inventory inv = Inventory.Instance;
        if (inv == null)
            return;
        if (!inv.TrySellMeatForCoins(cooked, out int coins))
        {
            Notice(cooked ? "No cooked meat to sell." : "No raw meat to sell.");
            return;
        }

        Notice("Sold " + (cooked ? "cooked" : "raw") + " meat for " + coins + " coins.");
    }

    // ---------------------------------------------------------------- tanner

    void TickTanner()
    {
        Inventory inv = Inventory.Instance;
        if (inv == null)
            return;

        if (Keyboard.current.digit1Key.wasPressedThisFrame)
        {
            int skinned = inv.SkinAllCarcasses(out int meat);
            Notice(skinned == 0
                ? "No carcasses to skin. Bring me whole animals: tap E on a kill to take it."
                : "Skinned " + skinned + (skinned == 1 ? " carcass" : " carcasses") + ". The pelts and " + meat
                  + " meat are in your bag. The butcher next door will cook the meat.");
        }
        else if (Keyboard.current.digit2Key.wasPressedThisFrame)
        {
            int earned = inv.SellAllPelts(out int sold);
            Notice(sold == 0
                ? "No pelts to sell."
                : "Sold " + sold + (sold == 1 ? " pelt" : " pelts") + " for " + earned + " coins.");
        }
    }

    string[] TannerLines()
    {
        Inventory inv = Inventory.Instance;
        if (inv == null)
            return new[] { "Bring me carcasses and pelts." };

        var lines = new List<string>();
        int carcasses = inv.CarcassCount;
        int pelts = inv.PeltCount;
        lines.Add(carcasses > 0
            ? "1  Skin " + carcasses + (carcasses == 1 ? " carcass" : " carcasses") + " cleanly   free"
            : "Bring whole carcasses and I skin them cleanly, for free.");
        lines.Add(pelts > 0
            ? "2  Sell " + pelts + (pelts == 1 ? " pelt" : " pelts") + "   +" + inv.TotalPeltValue() + " coins"
            : "No pelts to sell yet.");

        float now = Time.time;
        List<HuntGoods> best = inv.PeltsByValue();
        for (int i = 0; i < best.Count && i < 4; i++)
        {
            HuntGoods g = best[i];
            string title = g.Title.Substring(0, 1) + g.Title.Substring(1).ToLowerInvariant();
            lines.Add(title + " pelt · " + g.ConditionLabel.ToLowerInvariant() + "   worth " + g.PeltValue(now));
        }

        if (best.Count > 4)
            lines.Add("…and " + (best.Count - 4) + " more");
        return lines.ToArray();
    }

    struct GunOffer
    {
        public string key;
        public HuntWeapon weapon;
        public int box;
        public string ammo;
    }

    static readonly GunOffer[] Rack =
    {
        new GunOffer { key = "1", weapon = HuntWeapon.Shotgun, box = 8, ammo = "shotgun shells" },
        new GunOffer { key = "2", weapon = HuntWeapon.SMG, box = 30, ammo = "SMG rounds" },
        new GunOffer { key = "3", weapon = HuntWeapon.Rifle, box = 30, ammo = "rifle rounds" },
        new GunOffer { key = "4", weapon = HuntWeapon.Sniper, box = 5, ammo = "sniper rounds" },
        new GunOffer { key = "7", weapon = HuntWeapon.Pistol, box = 12, ammo = "pistol rounds" },
        new GunOffer { key = "-", weapon = HuntWeapon.Carbine, box = 12, ammo = "carbine rounds" },
        new GunOffer { key = "=", weapon = HuntWeapon.SportingRifle, box = 8, ammo = "sporting rounds" },
        new GunOffer { key = "1", weapon = HuntWeapon.Scout, box = 10, ammo = "scout rifle rounds" },
        new GunOffer { key = "2", weapon = HuntWeapon.Brush, box = 6, ammo = "brush rifle rounds" },
        new GunOffer { key = "3", weapon = HuntWeapon.PatrolCarbine, box = 20, ammo = "patrol carbine rounds" },
        new GunOffer { key = "4", weapon = HuntWeapon.Alpine, box = 4, ammo = "alpine sniper rounds" },
        new GunOffer { key = "5", weapon = HuntWeapon.Sentinel, box = 7, ammo = "sentinel sniper rounds" },
        new GunOffer { key = "6", weapon = HuntWeapon.Ridge, box = 3, ammo = "ridgeline sniper rounds" },
    };

    void GunOrAmmo(int index)
    {
        Inventory inv = Inventory.Instance;
        if (inv == null || PlayerShotgun.Instance == null)
            return;
        GunOffer o = Rack[index];
        if (inv.OwnsWeapon(o.weapon))
        {
            if (PlayerShotgun.Instance.CartridgeCount(o.weapon) + o.box > 240)
            {
                Notice("You can't carry more " + o.ammo + ".");
                return;
            }
            if (!Charge(AmmoPrice(o.weapon)))
                return;
            PlayerShotgun.Instance.AddCartridges(o.weapon, o.box);
            Notice("Bought " + o.box + " " + o.ammo + ". " + PlayerShotgun.Instance.CartridgeCount(o.weapon) + " carried.");
            return;
        }

        if (!Charge(GunPrice(o.weapon)))
            return;
        if (inv.TryAddWeapon(o.weapon, true))
            Notice(WeaponVisual.DisplayName(o.weapon) + " added to your bag.");
        else
        {
            Refund(GunPrice(o.weapon));
            Notice("Make room in your bag.");
        }
    }

    void BuyNightVision()
    {
        if (NightVision.Owned)
        {
            Notice("You already have night-vision goggles. Press N to wear them.");
            return;
        }
        if (!Charge(NightVision.Price))
            return;
        NightVision.Owned = true;
        Notice("Bought night-vision goggles. Press N to wear them after dark.");
    }


    static string RackLine(GunOffer o)
    {
        Inventory inv = Inventory.Instance;
        bool owns = inv != null && inv.OwnsWeapon(o.weapon);
        return o.key + "  " + (owns ? o.box + " " + o.ammo : WeaponVisual.DisplayName(o.weapon)) + "   " + Tag(owns ? AmmoPrice(o.weapon) : GunPrice(o.weapon));
    }

    void NextSkinWeapon()
    {
        Inventory inv = Inventory.Instance;
        for (int i = 1; i < WeaponVisual.Count; i++)
        {
            HuntWeapon next = (HuntWeapon)(((int)skinWeapon - 1 + i) % (WeaponVisual.Count - 1) + 1);
            if (inv != null && inv.OwnsWeapon(next))
            {
                skinWeapon = next;
                return;
            }
        }
    }

    void BuySkin(int skin)
    {
        Inventory inv = Inventory.Instance;
        if (inv != null) inv.BuyOrEquipSkin(skinWeapon, skin, FreeMarket ? 0 : SkinPrice(skin));
    }

    string SkinLine(int skin)
    {
        Inventory inv = Inventory.Instance;
        string price = inv != null && inv.OwnsSkin(skinWeapon, skin)
            ? (inv.SelectedSkin(skinWeapon) == skin ? "EQUIPPED" : "OWNED - EQUIP FREE")
            : Tag(SkinPrice(skin));
        return (skin + 1) + "  " + GunSkins.Name(skin) + " skin · " + WeaponVisual.DisplayName(skinWeapon) + "   " + price;
    }

    void BuyHuntingGear()
    {
        Inventory inv = Inventory.Instance;
        if (inv == null)
            return;

        if (!inv.hasPickaxe)
            BuyPickaxe();
        else
            BuyBait();
    }

    void BuyPickaxe()
    {
        Inventory inv = Inventory.Instance;
        if (inv == null)
            return;
        if (inv.hasPickaxe)
        {
            Notice("You already have a pickaxe.");
            return;
        }

        if (!Charge(PickaxePrice))
            return;
        inv.hasPickaxe = true;
        Notice("Bought a pickaxe.");
    }

    void BuyLighter()
    {
        Inventory inv = Inventory.Instance;
        if (inv == null)
            return;
        if (inv.ownsLighter)
        {
            Notice("You already own a lighter.");
            return;
        }

        if (!Charge(LighterPrice))
            return;
        inv.BuyLighter();
        Notice("Bought a lighter. Press F to lay wood and light it.");
    }

    void RentOrReturnLighter()
    {
        Inventory inv = Inventory.Instance;
        if (inv == null)
            return;
        if (inv.ownsLighter)
        {
            Notice("The lighter is yours. Nothing to return.");
            return;
        }

        if (inv.LighterDueBack)
        {
            inv.ReturnLighter();
            Notice("Lighter returned.");
            return;
        }

        if (!Charge(LighterRentPrice))
            return;
        if (!inv.BeginLighterRental())
        {
            Refund(LighterRentPrice);
            Notice("Return the rented lighter before taking another.");
            return;
        }

        Notice("Rented a lighter for 3 minutes. Bring it back here.");
    }

    void BuyBait()
    {
        Inventory inv = Inventory.Instance;
        if (inv == null)
            return;
        if (inv.SpaceForBait() < 3)
        {
            Notice("Make room for the bait.");
            return;
        }

        if (!Charge(BaitPrice))
            return;
        int bait = inv.GiveBait(3);
        if (bait <= 0)
        {
            Refund(BaitPrice);
            Notice("Make room for the bait.");
            return;
        }

        Notice("Bought bait. Press X to place it.");
    }

    static readonly (Key key, ClothingPiece piece, string name)[] TailorStock =
    {
        (Key.Digit1, ClothingPiece.HuntingCoat, "Hunting coat"),
        (Key.Digit2, ClothingPiece.Oilskin, "Oilskin"),
        (Key.Digit3, ClothingPiece.FieldVest, "Field vest"),
        (Key.Digit4, ClothingPiece.WoolCap, "Wool cap"),
        (Key.Digit5, ClothingPiece.TrailCloak, "Trail cloak"),
        (Key.Digit6, ClothingPiece.Scarf, "Rust wool scarf"),
        (Key.Digit7, ClothingPiece.Sash, "Indigo waist sash"),
        (Key.Digit8, ClothingPiece.Headband, "Ochre headband"),
        (Key.Digit9, ClothingPiece.Poncho, "Amber rain poncho"),
        (Key.Digit0, ClothingPiece.Greatcoat, "Burgundy greatcoat")
    };

    void SelectClothing(int index)
    {
        var offer = TailorStock[index];
        SurvivalStats body = SurvivalStats.Current;
        if (body == null) return;
        if (body.Wears(offer.piece))
        {
            body.TakeOff(offer.piece);
            Notice(offer.name + " taken off. You still own it.");
            return;
        }
        bool owned = body.Owns(offer.piece);
        if (!owned && !Charge(ClothesPrice[index % ClothesPrice.Length]))
            return;
        body.Wear(offer.piece);
        Notice(owned ? offer.name + " equipped." : "Bought and equipped " + offer.name.ToLowerInvariant() + (FreeMarket ? " for free." : "."));
    }

    void BuyMeat(bool cooked)
    {
        Inventory inv = Inventory.Instance;
        if (inv == null)
            return;

        int room = cooked ? inv.SpaceForCooked() : inv.SpaceForRaw();
        if (room < 1)
        {
            Notice("Make room in the bag.");
            return;
        }

        if (!Charge(cooked ? CookedMeatPrice : RawMeatPrice))
            return;
        int got = cooked ? inv.GiveCooked(1) : inv.GiveRawMeat(1);
        if (got < 1)
        {
            Refund(cooked ? CookedMeatPrice : RawMeatPrice);
            Notice("Make room in the bag.");
            return;
        }

        Notice(cooked ? "Bought cooked meat." : "Bought raw meat. Cook it before it spoils.");
    }


    static void Notice(string text)
    {
        if (Inventory.Instance != null)
            Inventory.Instance.ShowNotice(text);
    }

    string Title()
    {
        switch (ShopKind)
        {
            case Kind.Guns: return "GUN SHOP";
            case Kind.Clothes: return "CLOTHES";
            case Kind.Wood: return "TIMBER & FURNITURE";
            case Kind.Meat: return "MEAT MARKET";
            case Kind.Tanner: return "TANNER";
            case Kind.Tack: return "HORSE TACK";
            default: return "BUTCHERY";
        }
    }

    string[] OfferLines()
    {
        if (ShopKind == Kind.Tack) return saddler.OfferLines();
        if (ShopKind == Kind.Guns)
        {
            if (rifleRack && !skinShop) return new[] { RackLine(Rack[7]), RackLine(Rack[8]), RackLine(Rack[9]), RackLine(Rack[10]), RackLine(Rack[11]), RackLine(Rack[12]), "`  Back to main rack" };
            if (skinShop)
                return new[] { "0  Gun: " + WeaponVisual.DisplayName(skinWeapon) + " (next gun)",
                    SkinLine(0), SkinLine(1), SkinLine(2), SkinLine(3), SkinLine(4), SkinLine(5), SkinLine(6), SkinLine(7), "9  Back to ammo and supplies" };
            return new[]
            {
                "`  More rifles and snipers",
                RackLine(Rack[0]),
                RackLine(Rack[1]),
                RackLine(Rack[2]),
                RackLine(Rack[3]),
                RackLine(Rack[4]), RackLine(Rack[5]), RackLine(Rack[6]),
                "8  " + GearLine(),
                LighterBuyLine(),
                LighterRentLine(),
                NightVision.Owned ? "0  Night-vision goggles   owned, N to wear" : "0  Night-vision goggles   " + Tag(NightVision.Price),
                "9  Browse gun skins"
            };
        }

        if (ShopKind == Kind.Clothes)
        {
            if (packShop)
            {
                var packs = new string[Inventory.PackFinishes.Length + 1];
                var bag = Inventory.Instance;
                for (int i = 0; i < Inventory.PackFinishes.Length; i++)
                {
                    var finish = Inventory.PackFinishes[i];
                    string price = bag != null && bag.PackFinish == i ? "Equipped" :
                        bag != null && bag.OwnsPackFinish(i) ? "Owned · equip" : Tag(finish.price);
                    packs[i] = (i + 1) + "  " + finish.name + " backpack   " + price;
                }
                packs[packs.Length - 1] = "`  Back to clothing";
                return packs;
            }
            var lines = new string[TailorStock.Length + 1];
            SurvivalStats wearer = SurvivalStats.Current;
            for (int i = 0; i < TailorStock.Length; i++)
            {
                var item = TailorStock[i];
                string action = wearer != null && wearer.Wears(item.piece) ? "Worn · take off" :
                    wearer != null && wearer.Owns(item.piece) ? "Owned · equip" : Tag(ClothesPrice[i % ClothesPrice.Length]);
                lines[i] = ((i + 1) % 10) + "  " + item.name + "   " + action;
            }
            lines[lines.Length - 1] = "`  Backpack skins";
            return lines;
        }

        if (ShopKind == Kind.Wood)
        {
            return new[]
            {
                "1  Three logs   " + Tag(SmallLogsPrice),
                "2  Five logs   " + Tag(LargeLogsPrice),
                "3  Buy and place a wooden table   FREE"
            };
        }

        if (ShopKind == Kind.Meat)
        {
            return new[]
            {
                "1  Raw meat   " + Tag(RawMeatPrice),
                "2  Cooked meat   " + Tag(CookedMeatPrice),
                MeatOfferLine(3, false),
                MeatOfferLine(4, true),
                "Larger animals and cleaner shots pay more"
            };
        }

        if (ShopKind == Kind.Tanner)
            return TannerLines();

        return new[] { "Press C to cook the raw meat you are carrying" };
    }

    static string MeatOfferLine(int key, bool cooked, int woodBase = 0)
    {
        Inventory inv = Inventory.Instance;
        int quote = inv == null ? 0 : woodBase > 0 ? inv.MeatTradePrice(cooked, woodBase) : inv.MeatSalePrice(cooked);
        string label = key + (woodBase > 0 ? "  Trade 1 " : "  Sell 1 ") + (cooked ? "cooked" : "raw") + " meat";
        return label + "   " + (quote > 0 ? "+" + quote + (woodBase > 0 ? " wood" : " coins") : "none in bag");
    }

    string GearLine()
    {
        Inventory inv = Inventory.Instance;
        if (inv == null)
            return "Hunting supplies";
        if (!inv.hasPickaxe)
            return "Pickaxe   " + Tag(PickaxePrice);
        return "Bait x3   " + Tag(BaitPrice);
    }

    static string LighterBuyLine()
    {
        Inventory inv = Inventory.Instance;
        if (inv != null && inv.ownsLighter)
            return "You own a lighter";
        return "5  Buy a lighter   " + Tag(LighterPrice);
    }

    static string LighterRentLine()
    {
        Inventory inv = Inventory.Instance;
        if (inv != null && inv.ownsLighter)
            return "Yours to keep";
        if (inv == null)
            return "6  Rent a lighter   " + Tag(LighterRentPrice) + ", 3 min (owner attacks if overdue)";
        if (!inv.LighterDueBack)
            return "6  Rent a lighter   " + Tag(LighterRentPrice) + ", 3 min (owner attacks if overdue)";

        int seconds = Mathf.CeilToInt(Mathf.Max(0f, inv.lighterSeconds));
        if (seconds <= 0)
            return "6  Return the rented lighter";
        return "6  Return lighter   " + (seconds / 60) + ":" + (seconds % 60).ToString("00") + " left";
    }

    void BuildRoom()
    {
        Color roof = RoofColor();
        Color counter = CounterColor();
        Material wood = Mat(new Color(0.36f, 0.22f, 0.12f), 0.25f);
        Material roofMat = Mat(roof, 0.15f);
        Material counterMat = Mat(counter, 0.3f);
        Material cloth = Mat(roof, 0.1f);

        Material stone = Mat(new Color(0.47f, 0.44f, 0.39f), 0.15f);
        Box(transform, "Stone floor", stone, new Vector3(0f, -0.045f, 1.30f), new Vector3(4.82f, 0.1f, 5.68f), true);
        Box(transform, "Rear wall", stone, new Vector3(0f, 1.45f, -1.48f), new Vector3(4.82f, 2.9f, 0.14f), true);
        foreach (int side in new[] { -1, 1 })
        {
            Box(transform, "Side wall", stone, new Vector3(side * 2.34f, 1.45f, 1.30f), new Vector3(0.14f, 2.9f, 5.68f), true);
            // An open shopfront: slim pillars at the corners, so the lit interior shows from outside.
            Box(transform, "Door jamb", wood, new Vector3(side * 2.22f, 1.45f, 4.06f), new Vector3(0.36f, 2.9f, 0.3f), true);
        }
        Box(transform, "Roof", roofMat, new Vector3(0f, 2.96f, 1.30f), new Vector3(4.95f, 0.16f, 5.82f), true);
        Box(transform, "Shop sign board", wood, new Vector3(0f, 2.58f, 4.11f), new Vector3(2.6f, 0.65f, 0.1f), false);
        // One readable face on each side of the board; depth-tested so the back never bleeds through.
        for (int face = 0; face < 2; face++)
            SignText.Make(transform, Title(), new Vector3(0f, 2.58f, 4.11f + (face == 0 ? 0.056f : -0.056f)),
                          Quaternion.Euler(0f, face == 0 ? 180f : 0f, 0f), new Vector2(2.4f, 0.5f), new Color(1f, 0.87f, 0.58f));
        Box(transform, "Shop door", wood, new Vector3(0f, 1.13f, 4.06f), new Vector3(1.72f, 2.26f, 0.15f), true);
        shopDoor = transform.Find("Shop door").gameObject;
        shopDoor.SetActive(false); // no door: walk straight in
        Box(transform, "Counter front", wood, new Vector3(0f, 0.43f, 0.25f), new Vector3(1.7f, 0.8f, 0.1f), true);
        Box(transform, "Counter leg left", wood, new Vector3(-0.7f, 0.4f, 0f), new Vector3(0.12f, 0.8f, 0.5f), true);
        Box(transform, "Counter leg right", wood, new Vector3(0.7f, 0.4f, 0f), new Vector3(0.12f, 0.8f, 0.5f), true);
        if (ShopKind == Kind.Guns)
        {
            Material steel = Mat(new Color(0.25f, 0.28f, 0.3f), 0.6f);
            Box(transform, "Weapon rack", wood, new Vector3(0f, 1.15f, -1.2f), new Vector3(1.65f, 0.12f, 0.12f), false);
            for (int i = 0; i < 3; i++)
            {
                float x = -0.55f + i * 0.55f;
                Box(transform, "Rifle stock", wood, new Vector3(x, 0.85f, -1.16f), new Vector3(0.12f, 0.45f, 0.12f), false);
                Box(transform, "Rifle barrel", steel, new Vector3(x, 1.35f, -1.16f), new Vector3(0.045f, 0.65f, 0.045f), false);
                Box(transform, "Ammo box", roofMat, new Vector3(x, 1.0f, 0.1f), new Vector3(0.25f, 0.18f, 0.22f), false);
            }
        }
        Box(transform, "Counter", counterMat, new Vector3(0f, 0.85f, 0f), new Vector3(1.7f, 0.16f, 0.7f), true);
        // Every stall is staffed: the keeper stands behind the counter facing customers.
        var palette = new Villager.Palette
        {
            skin = new[] { Mat(KeeperSkin(), 0.1f) },
            cloth = new[] { ShopKind == Kind.Guns ? cloth : Mat(KeeperCloth(), 0.1f) },
            trousers = new[] { wood }, hair = new[] { wood },
            dark = wood, straw = roofMat, metal = counterMat, wood = wood
        };
        Villager keeper = Villager.Create(transform, transform.TransformPoint(new Vector3(0f, 0f, -0.8f)),
            transform.rotation, Villager.Role.Shopkeeper, palette, new System.Random(47 + (int)ShopKind * 13), KeeperName());
        keeper.snapToGround = false;
        Keeper = keeper;

        if (ShopKind == Kind.Tanner)
            BuildHides(wood);
        // Proper shopfront dressing: textures, awning, lanterns, shelves, goods on display.
        ShopDecor.Dress(transform, ShopKind, RoofColor(), CounterColor());

        if (ShopKind == Kind.Guns)
            Box(transform, "Rifle", Mat(new Color(0.18f, 0.18f, 0.2f), 0.6f), new Vector3(0.1f, 0.98f, 0.05f), new Vector3(0.9f, 0.05f, 0.08f), false);
        else if (ShopKind == Kind.Clothes)
        {
            Box(transform, "Clothing rail", wood, new Vector3(-1.21f, 2.04f, 0.7f), new Vector3(0.06f, 0.06f, 1.45f), false);
            for (int i = 0; i < 3; i++)
            {
                float z = 0.2f + i * 0.52f;
                Box(transform, "Rail hanger", wood, new Vector3(-1.21f, 2.47f, z), new Vector3(0.04f, 0.82f, 0.04f), false);
                Material fabric = i == 1 ? counterMat : cloth;
                Box(transform, "Hanging coat", fabric, new Vector3(-1.21f, 1.55f, z), new Vector3(0.20f, 0.94f, 0.35f), false);
                Box(transform, "Coat shoulders", fabric, new Vector3(-1.21f, 1.88f, z), new Vector3(0.24f, 0.20f, 0.46f), false);
            }
        }
        else if (ShopKind == Kind.Wood)
        {
            Box(transform, "Planks", wood, new Vector3(0f, 1.05f, 0.05f), new Vector3(0.9f, 0.18f, 0.4f), false);
            Box(transform, "Planks2", wood, new Vector3(0.05f, 1.2f, 0.02f), new Vector3(0.7f, 0.12f, 0.35f), false);
        }
        else if (ShopKind == Kind.Meat)
            Box(transform, "Slab", Mat(new Color(0.55f, 0.16f, 0.14f), 0.2f), new Vector3(0f, 1.0f, 0.05f), new Vector3(0.55f, 0.1f, 0.35f), false);
        else if (ShopKind == Kind.Butchery)
        {
            BuildHearth();
            Material cured = Mat(new Color(0.47f, 0.18f, 0.12f), 0.18f);
            Box(transform, "Butcher shelf", wood, new Vector3(1.29f, 0.78f, 0.9f), new Vector3(0.46f, 0.09f, 1.2f), true);
            for (int i = 0; i < 3; i++)
                Box(transform, "Meat cut", cured, new Vector3(1.29f, 0.91f, 0.54f + i * 0.36f), new Vector3(0.30f, 0.17f, 0.25f), false);
        }
    }

    string KeeperName()
    {
        switch (ShopKind)
        {
            case Kind.Guns: return "Gun shop owner";
            case Kind.Clothes: return "Tailor";
            case Kind.Wood: return "Carpenter";
            case Kind.Meat: return "Meat seller";
            case Kind.Tanner: return "Tanner";
            default: return "Butcher";
        }
    }

    Color KeeperSkin()
    {
        switch (ShopKind)
        {
            case Kind.Clothes: return new Color(0.86f, 0.68f, 0.55f);
            case Kind.Tanner: return new Color(0.72f, 0.52f, 0.38f);
            case Kind.Butchery: return new Color(0.55f, 0.38f, 0.27f);
            default: return new Color(0.65f, 0.43f, 0.3f);
        }
    }

    Color KeeperCloth()
    {
        switch (ShopKind)
        {
            case Kind.Clothes: return new Color(0.30f, 0.42f, 0.66f);
            case Kind.Tanner: return new Color(0.42f, 0.30f, 0.20f);
            case Kind.Butchery: return new Color(0.88f, 0.86f, 0.80f); // apron white
            default: return new Color(0.45f, 0.32f, 0.20f);
        }
    }

    // Hides stretched on a rack behind the counter, and one being scraped on it.
    void BuildHides(Material wood)
    {
        Box(transform, "Hide rack", wood, new Vector3(0f, 1.62f, -1.05f), new Vector3(1.7f, 0.08f, 0.08f), false);
        Color[] hides = { new Color(0.55f, 0.36f, 0.20f), new Color(0.78f, 0.44f, 0.18f), new Color(0.48f, 0.47f, 0.45f) };
        for (int i = 0; i < hides.Length; i++)
        {
            float x = -0.55f + i * 0.55f;
            Box(transform, "Hanging hide", Mat(hides[i], 0.05f), new Vector3(x, 1.22f, -1.05f), new Vector3(0.42f, 0.7f, 0.03f), false);
        }

        Box(transform, "Hide on counter", Mat(new Color(0.62f, 0.42f, 0.24f), 0.05f), new Vector3(0f, 0.95f, 0.02f),
            new Vector3(0.8f, 0.03f, 0.5f), false);
    }

    void BuildHearth()
    {
        Material stone = Mat(new Color(0.35f, 0.34f, 0.32f), 0.15f);
        Box(transform, "Hearth", stone, new Vector3(0f, 0.45f, 0.35f), new Vector3(0.8f, 0.5f, 0.55f), true);
        GameObject flame = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(flame.GetComponent<Collider>());
        flame.name = "Flame";
        flame.transform.SetParent(transform, false);
        flame.transform.localPosition = new Vector3(0f, 0.85f, 0.35f);
        flame.transform.localScale = new Vector3(0.22f, 0.32f, 0.22f);
        flame.GetComponent<Renderer>().sharedMaterial = Mat(new Color(1f, 0.45f, 0.12f), 0.1f);

        GameObject lightObj = new GameObject("HearthLight");
        lightObj.transform.SetParent(transform, false);
        lightObj.transform.localPosition = new Vector3(0f, 1.1f, 0.35f);
        Light light = lightObj.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.55f, 0.25f);
        light.range = 5f;
        light.intensity = 2.2f;
    }

    Color RoofColor()
    {
        switch (ShopKind)
        {
            case Kind.Guns: return new Color(0.22f, 0.24f, 0.28f);
            case Kind.Clothes: return new Color(0.25f, 0.38f, 0.62f);
            case Kind.Wood: return new Color(0.45f, 0.28f, 0.14f);
            case Kind.Meat: return new Color(0.55f, 0.18f, 0.16f);
            case Kind.Tanner: return new Color(0.50f, 0.36f, 0.20f);
            default: return new Color(0.42f, 0.28f, 0.18f);
        }
    }

    Color CounterColor()
    {
        switch (ShopKind)
        {
            case Kind.Guns: return new Color(0.28f, 0.27f, 0.25f);
            case Kind.Clothes: return new Color(0.55f, 0.32f, 0.38f);
            case Kind.Wood: return new Color(0.40f, 0.26f, 0.14f);
            case Kind.Meat: return new Color(0.72f, 0.7f, 0.64f);
            case Kind.Tanner: return new Color(0.46f, 0.34f, 0.22f);
            default: return new Color(0.32f, 0.31f, 0.29f);
        }
    }

    static void Box(Transform parent, string name, Material material, Vector3 pos, Vector3 scale, bool solid)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        if (!solid)
            Object.Destroy(box.GetComponent<Collider>());
        box.name = name;
        box.transform.SetParent(parent, false);
        box.transform.localPosition = pos;
        box.transform.localRotation = Quaternion.identity;
        box.transform.localScale = scale;
        box.GetComponent<Renderer>().sharedMaterial = material;
    }

    static Material Mat(Color color, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Unlit");
        Material mat = new Material(shader);
        mat.SetColor("_BaseColor", color);
        mat.SetColor("_Color", color);
        mat.SetFloat("_Smoothness", smoothness);
        return mat;
    }
}
