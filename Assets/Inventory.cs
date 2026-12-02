using HuntingGame.Animals;
using HuntingGame.Ballistics;
using HuntingGame.Crafting;
using HuntingGame.Survival;
using HuntingGame.Tracking;
using HuntingGame.Wounds;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The hunter's bag and hotbar: item slots and stacking, meat (raw, cooked, spoiled) with spoilage and
/// fuzzy pricing, fish, wood, coins, guns and skins, the lighter, carried carcasses, and on-screen notices.
/// The bag screen and other parts live in the other Inventory partial files.
/// </summary>
public partial class Inventory : MonoBehaviour
{
    enum ItemKind
    {
        None,
        RawMeat,
        CookedMeat,
        SpoiledMeat,
        Wood,
        Shotgun,
        Rifle,
        Sniper,
        Axe,
        Carcass,
        Pelt,
        Pistol,
        SMG,
        FishingRod,
        RawFish,
        CookedFish,
        Carbine,
        SportingRifle,
        Scout,
        Brush,
        PatrolCarbine,
        Alpine,
        Sentinel,
        Ridge,
    }

    struct Slot
    {
        public ItemKind kind;
        public int count;
        public HuntGoods goods; // carcasses and pelts: the one animal this slot holds
        public MeatSource meatSource; // raw/cooked cuts keep their animal's size and shot placement
    }

    public static Inventory Instance;
    // True while the bag or the pause menu is open; gameplay input everywhere checks this.
    public static bool IsOpen => GamePause.Active || CastleMarket.InCustody || GameHUD.ConversationInput || (Instance != null && Instance.inventoryOpen);

    /// <summary>The fishing rod is out while its hotbar slot is selected.</summary>
    public static bool RodInHand
    {
        get
        {
            if (Instance == null || CarcassBackCarry.IsCarrying || PlayerMove.Swimming) return false;
            int i = Instance.selectedHotbar;
            return i >= 0 && i < Instance.slots.Length && Instance.slots[i].count > 0 && Instance.slots[i].kind == ItemKind.FishingRod;
        }
    }

    /// <summary>Number of raw fish carried.</summary>
    public int RawFishCount => CountItems(ItemKind.RawFish);
    /// <summary>Number of cooked fish carried.</summary>
    public int CookedFishCount => CountItems(ItemKind.CookedFish);

    int CountItems(ItemKind kind)
    {
        int n = 0;
        for (int i = 0; i < slots.Length; i++)
            if (slots[i].kind == kind) n += slots[i].count;
        return n;
    }

    /// <summary>A landed fish goes into the bag; false if there is no room.</summary>
    public bool AddFish(int amount = 1)
    {
        return amount > 0 && GetSpaceFor(ItemKind.RawFish) >= amount && AddItem(ItemKind.RawFish, amount) == amount;
    }

    /// <summary>Cooks one raw fish. Returns false if there is none or no room for the cooked fish.</summary>
    public bool CookOneFish()
    {
        if (CountItems(ItemKind.RawFish) <= 0)
            return false;
        if (RemoveItem(ItemKind.RawFish, 1) != 1)
            return false;
        if (AddItem(ItemKind.CookedFish, 1) != 1)
        {
            AddItem(ItemKind.RawFish, 1);
            return false;
        }
        return true;
    }

    // Cooked fish is light, clean food: it fills you a little and heals properly.
    bool EatCookedFish()
    {
        if (CountItems(ItemKind.CookedFish) <= 0 || (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead))
            return false;
        if (RemoveItem(ItemKind.CookedFish, 1) != 1)
            return false;
        if (SurvivalStats.Current != null)
            SurvivalStats.Current.EatCooked();
        if (PlayerHealth.Instance != null)
            PlayerHealth.Instance.Heal(30f);
        return true;
    }

    /// <summary>The hand axe is out only while its hotbar slot is selected.</summary>
    public static bool AxeInHand
    {
        get
        {
            if (CarcassBackCarry.IsCarrying || PlayerMove.Swimming) return false;
            if (Instance == null)
                return true;
            int i = Instance.selectedHotbar;
            return i >= 0 && i < Instance.slots.Length && Instance.slots[i].count > 0 && Instance.slots[i].kind == ItemKind.Axe;
        }
    }

    public int meat;
    public int cookedMeat;
    public int spoiledMeat;
    public int wood;
    public bool hasPickaxe = true;
    public bool ownsLighter;
    public bool rentedLighter;
    public float lighterSeconds;
    bool toldLighterExpired;

    [Tooltip("Starter matches: each lights one fire, so the first nights are survivable before a lighter is bought.")]
    public int matches = 3;
    /// <summary>
    /// True if the lighter can light a fire: it is owned, or rented and the rental hasn't run out.
    /// </summary>
    public bool LighterLit => ownsLighter || (rentedLighter && lighterSeconds > 0f);
    /// <summary>True if a fire can be lit with the lighter or with matches.</summary>
    public bool LighterWorks => LighterLit || matches > 0;

    /// <summary>Uses a match if there is no working lighter. Returns a line to show, or null.</summary>
    public string StrikeFire()
    {
        if (LighterLit || matches <= 0)
            return null;
        matches--;
        return matches > 0
            ? "Struck a match. " + matches + (matches == 1 ? " match" : " matches") + " left."
            : "That was your last match. Buy or rent a lighter at the castle gun shop.";
    }
    /// <summary>True while a rented lighter still has to be returned.</summary>
    public bool LighterDueBack => rentedLighter && !ownsLighter;

    public const float LighterRentSeconds = 180f;
    [Tooltip("Real minutes raw meat stays fresh. Cooked meat keeps.")]
    public float rawMeatFreshMinutes = 6f;
    /// <summary>Seconds before raw meat spoils.</summary>
    public float meatSpoilSeconds => Mathf.Max(0.1f, rawMeatFreshMinutes) * 60f;
    float rawConfirmUntil;
    public int maxStackSize = 64;

    const int GridColumns = 5;
    public const int HotbarSize = GridColumns;
    public const int MaxCarriedGuns = 3;
    bool loadoutChecked;
    const int GridRows = 5;
    const int SlotCount = GridColumns * GridRows;

    public int selectedHotbar;
    Slot[] slots = new Slot[SlotCount];
    float spoilTimer;
    string notice;
    readonly System.Collections.Generic.List<string> heldNotices = new System.Collections.Generic.List<string>();
    float nextHeldNotice;
    float noticeUntil;
    bool inventoryOpen;

    /// <summary>The bag itself, not counting the pause menu.</summary>
    public bool BagOpen => inventoryOpen;

    /// <summary>Closes the bag screen, putting back any item being dragged.</summary>
    public void CloseBag()
    {
        if (!inventoryOpen)
            return;
        if (dragging)
            ReturnDraggedToSource();
        inventoryOpen = false;
    }
    bool dragging;
    Slot draggedSlot;
    int dragFromIndex = -1;

    void Awake()
    {
        Instance = this;
        spoilTimer = meatSpoilSeconds;
        Overhunt.ResetProgress();

        if (GetComponent<HuntWorldDressing>() == null)
            gameObject.AddComponent<HuntWorldDressing>();
        if (GetComponent<HuntChallenges>() == null)
            gameObject.AddComponent<HuntChallenges>();
        if (GetComponent<BirdChallenge>() == null)
            gameObject.AddComponent<BirdChallenge>();
        if (GetComponent<DeerChallenge>() == null)
            gameObject.AddComponent<DeerChallenge>();
        if (GetComponent<AmbientFlyers>() == null)
            gameObject.AddComponent<AmbientFlyers>();
        if (GetComponent<AmbientGame>() == null)
            gameObject.AddComponent<AmbientGame>();
        if (GetComponent<FoliageDistanceCull>() == null)
            gameObject.AddComponent<FoliageDistanceCull>();
        if (GetComponent<OpenWorld>() == null)
            gameObject.AddComponent<OpenWorld>();
        if (GetComponent<AnimalAiScheduler>() == null)
            gameObject.AddComponent<AnimalAiScheduler>();
        if (GetComponent<TrackPool>() == null)
            gameObject.AddComponent<TrackPool>();
        if (GetComponent<WoundPool>() == null)
            gameObject.AddComponent<WoundPool>();
        if (GetComponent<CraftBook>() == null)
            gameObject.AddComponent<CraftBook>();
        if (GetComponent<BallisticsGun>() == null)
            gameObject.AddComponent<BallisticsGun>();
        if (GetComponent<GunAdvisor>() == null)
            gameObject.AddComponent<GunAdvisor>();

        // Start with a pistol and axe; further guns are free career rewards.
        slots[0] = new Slot { kind = ItemKind.Pistol, count = 1 };
        slots[1] = new Slot { kind = ItemKind.Axe, count = 1 };
        slots[2] = new Slot { kind = ItemKind.FishingRod, count = 1 };
        selectedHotbar = 0;

        int startMeat = meat;
        int startCooked = cookedMeat;
        int startWood = wood;
        meat = 0;
        cookedMeat = 0;
        wood = 0;
        if (startMeat > 0)
            AddItem(ItemKind.RawMeat, startMeat);
        if (startCooked > 0)
            AddItem(ItemKind.CookedMeat, startCooked);
        if (startWood > 0)
            AddItem(ItemKind.Wood, startWood);
        RecalculatePublicCounts();
        GrantRankWeapons();
    }

    void OnDisable()
    {
        if (dragging)
            ReturnDraggedToSource();
        inventoryOpen = false;
    }

    void Update()
    {
        if (!loadoutChecked)
        {
            NormalizeCarriedGuns();
            loadoutChecked = true;
        }
        if (heldNotices.Count > 0 && !IntroCutscene.Playing && Time.time >= nextHeldNotice)
        {
            string held = heldNotices[0];
            heldNotices.RemoveAt(0);
            nextHeldNotice = Time.time + 3.5f;
            ShowNotice(held);
        }
        if (Time.time >= nextRankRewardCheck)
        {
            nextRankRewardCheck = Time.time + 1f;
            GrantRankWeapons();
        }
        // Gun pictures are photographed once from the real models. Rendering has to happen here, not in OnGUI.
        WeaponIcons.Warm();
        UpdateView();
        if (!GamePause.Active)
            TickLighter();

        if (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead)
        {
            if (dragging)
                ReturnDraggedToSource();
            inventoryOpen = false;
            return;
        }

        if (GamePause.Active || GameHUD.ConversationInput || CastleMarket.InCustody)
            return;

        if (Keyboard.current != null && Keyboard.current.gKey.wasPressedThisFrame)
        {
            if (inventoryOpen && dragging)
                ReturnDraggedToSource();
            inventoryOpen = !inventoryOpen;
        }

        if (Keyboard.current != null && Keyboard.current.qKey.wasPressedThisFrame)
        {
            if (!inventoryOpen)
                EatSomething();
        }

        if (Keyboard.current != null && Keyboard.current.xKey.wasPressedThisFrame
            && !inventoryOpen && !BirdChallenge.Active)
            PlaceOneBait();

        TryHotbarKeys();
        TickGoods();
        if (!inventoryOpen)
            AnimalCarcass.Tick(this);

        if (meat <= 0)
        {
            spoilTimer = meatSpoilSeconds;
            return;
        }

        spoilTimer -= Time.deltaTime;
        if (spoilTimer <= 0f)
        {
            int spoiled = meat;
            RemoveItem(ItemKind.RawMeat, spoiled);
            AddItem(ItemKind.SpoiledMeat, spoiled);
            spoilTimer = meatSpoilSeconds;
            ShowNotice("Meat spoiled. Press X to place it as bait.");
        }
    }

    /// <summary>Adds raw meat and restarts the spoil timer.</summary>
    public void AddMeat(int amount)
    {
        int added = AddItem(ItemKind.RawMeat, amount);
        if (added > 0)
            spoilTimer = meatSpoilSeconds;
    }

    // Return the accepted count so world pickups keep anything that does not fit.
    public int CollectItem(string itemId, int amount, MeatSource source = default)
    {
        if (amount <= 0 || !System.Enum.TryParse(itemId, out ItemKind kind) ||
            !System.Enum.IsDefined(typeof(ItemKind), kind) || kind == ItemKind.None)
            return 0;
        int added = AddItem(kind, amount, source);
        if (kind == ItemKind.RawMeat && added > 0)
            spoilTimer = meatSpoilSeconds;
        return added;
    }

    /// <summary>Adds wood.</summary>
    public void AddWood(int amount)
    {
        AddItem(ItemKind.Wood, amount);
    }

    /// <summary>Adds cooked meat.</summary>
    public void AddCookedMeat(int amount)
    {
        AddItem(ItemKind.CookedMeat, amount);
    }

    /// <summary>Adds spoiled meat (used as bait).</summary>
    public void AddSpoiledMeat(int amount)
    {
        AddItem(ItemKind.SpoiledMeat, amount);
    }

    /// <summary>Removes spoiled meat. Returns false if there isn't enough.</summary>
    public bool RemoveSpoiledMeat(int amount)
    {
        return amount > 0 && spoiledMeat >= amount && RemoveItem(ItemKind.SpoiledMeat, amount) == amount;
    }

    /// <summary>Uses wood. Returns false if there isn't enough.</summary>
    public bool UseWood(int amount)
    {
        if (amount <= 0)
            return true;
        if (wood < amount)
            return false;
        return RemoveItem(ItemKind.Wood, amount) == amount;
    }

    /// <summary>
    /// Cooks one piece of raw meat, or a fish if there is no meat. Returns false if nothing could be
    /// cooked.
    /// </summary>
    public bool CookOneMeat()
    {
        if (meat <= 0)
            return CookOneFish(); // no meat: the fire cooks a fish instead

        int rawSlot = FirstMeatSlot(false);
        if (rawSlot < 0)
            return false;
        MeatSource source = slots[rawSlot].meatSource;
        Slot[] before = (Slot[])slots.Clone();
        if (RemoveItem(ItemKind.RawMeat, 1) != 1)
            return false;

        if (AddItem(ItemKind.CookedMeat, 1, source) != 1)
        {
            slots = before;
            RecalculatePublicCounts();
            return false;
        }
        spoilTimer = meat > 0 ? meatSpoilSeconds : spoilTimer;
        return true;
    }

    /// <summary>Eats one piece of cooked meat. Returns false if there is none.</summary>
    public bool EatCookedMeat()
    {
        return EatCookedMeatAt(FirstMeatSlot(true));
    }

    bool EatCookedMeatAt(int index)
    {
        if (cookedMeat <= 0)
            return false;

        if (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead)
            return false;

        if (!RemoveOneFromSlot(index, ItemKind.CookedMeat))
            return false;

        if (SurvivalStats.Current != null)
            SurvivalStats.Current.EatCooked();
        else if (PlayerHealth.Instance != null)
            PlayerHealth.Instance.Heal(10f);
        return true;
    }

    // Q: eat cooked meat; with none, a second Q within a few seconds eats raw meat (risky).
    void EatSomething()
    {
        if (SurvivalStats.Current != null && SurvivalStats.Current.Hunger01 > 0.97f)
        {
            ShowNotice("You're full.");
            return;
        }

        // Hurt: fish first, it heals. Otherwise meat first, it fills you up.
        bool hurt = PlayerHealth.Instance != null && PlayerHealth.Instance.health < PlayerHealth.Instance.maxHealth * 0.9f;
        if (hurt && EatCookedFish())
        {
            ShowNotice("Ate grilled fish. +30 health.");
            rawConfirmUntil = 0f;
            return;
        }

        if (EatCookedMeat())
        {
            ShowNotice("Ate cooked meat.");
            rawConfirmUntil = 0f;
            return;
        }

        if (EatCookedFish())
        {
            ShowNotice("Ate grilled fish. +30 health.");
            rawConfirmUntil = 0f;
            return;
        }

        if (CountItems(ItemKind.RawFish) > 0 && meat <= 0)
        {
            ShowNotice("Cook the fish on a fire first (C).");
            return;
        }

        if (meat <= 0)
        {
            ShowNotice(spoiledMeat > 0 ? "Spoiled meat isn't edible. Use it as bait (X)." : "Nothing to eat. Hunt, then cook meat on a fire.");
            return;
        }

        if (Time.time > rawConfirmUntil)
        {
            rawConfirmUntil = Time.time + 3f;
            ShowNotice("No cooked meat. Press Q again to eat it raw (risky).");
            return;
        }

        rawConfirmUntil = 0f;
        if (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead)
            return;
        if (RemoveItem(ItemKind.RawMeat, 1) != 1)
            return;

        bool sick = SurvivalStats.Current != null && SurvivalStats.Current.EatRaw();
        ShowNotice(sick ? "That raw meat made you sick. Food poisoning!" : "Ate raw meat. You got lucky this time.");
    }

    /// <summary>Removes one piece of meat to sell, cooked first. Returns false if there is none.</summary>
    public bool RemoveOneSellableMeat()
    {
        if (RemoveItem(ItemKind.CookedMeat, 1) == 1)
            return true;

        return RemoveItem(ItemKind.RawMeat, 1) == 1;
    }

    /// <summary>
    /// Sells one piece of meat (cooked first) to the camp trader for wood. Returns false if there is no
    /// meat or no room for the wood.
    /// </summary>
    public bool TrySellMeatForWood(int price)
    {
        if (price <= 0)
            return false;
        if (FirstMeatSlot(true) >= 0)
            return TryTradeMeatForWood(true, price, out _);
        if (FirstMeatSlot(false) >= 0)
            return TryTradeMeatForWood(false, price, out _);
        Slot[] before = (Slot[])slots.Clone();
        bool removed = spoiledMeat >= 2 && RemoveSpoiledMeat(2);
        if (removed && AddItem(ItemKind.Wood, price) == price)
            return true;
        slots = before;
        RecalculatePublicCounts();
        return false;
    }

    static bool IsPricedMeat(ItemKind kind) => kind == ItemKind.RawMeat || kind == ItemKind.CookedMeat;

    static bool CanStack(Slot a, Slot b) => a.kind == b.kind &&
        (!IsPricedMeat(a.kind) || a.meatSource.Equals(b.meatSource));

    int FirstMeatSlot(bool cooked)
    {
        ItemKind kind = cooked ? ItemKind.CookedMeat : ItemKind.RawMeat;
        for (int i = 0; i < slots.Length; i++)
            if (slots[i].kind == kind && slots[i].count > 0)
                return i;
        return -1;
    }

    bool RemoveOneFromSlot(int index, ItemKind kind)
    {
        if (index < 0 || index >= slots.Length || slots[index].kind != kind || slots[index].count <= 0)
            return false;
        slots[index].count--;
        if (slots[index].count <= 0)
            slots[index] = default;
        RecalculatePublicCounts();
        return true;
    }

    /// <summary>Exact coin offer for the next cut consumed by the meat market; zero means none.</summary>
    public int MeatSalePrice(bool cooked)
    {
        int index = FirstMeatSlot(cooked);
        return index < 0 ? 0 : MeatPriceFuzzy.Price(slots[index].meatSource, cooked);
    }

    /// <summary>
    /// Sells one piece of meat for coins and returns the amount earned. Returns false if there is none.
    /// </summary>
    public bool TrySellMeatForCoins(bool cooked, out int earned)
    {
        earned = MeatSalePrice(cooked);
        if (earned <= 0)
            return false;
        RemoveItem(cooked ? ItemKind.CookedMeat : ItemKind.RawMeat, 1);
        AddCoins(earned);
        return true;
    }

    /// <summary>
    /// Wood the trader pays for the next piece of meat, adjusted by the fuzzy meat price. Returns 0 if
    /// there is no meat.
    /// </summary>
    public int MeatTradePrice(bool cooked, int baseWood)
    {
        int index = FirstMeatSlot(cooked);
        if (index < 0 || baseWood <= 0)
            return 0;
        MeatSource source = slots[index].meatSource;
        float multiplier = source.IsKnown
            ? MeatPriceFuzzy.Multiplier(source.weightKg, MeatPriceFuzzy.DamageFor(source.shotPlace)) : 1f;
        return Mathf.Max(1, Mathf.RoundToInt(baseWood * multiplier));
    }

    /// <summary>Roll back both the cut and its appraisal when the wood cannot fit.</summary>
    public bool TryTradeMeatForWood(bool cooked, int baseWood, out int earned)
    {
        earned = MeatTradePrice(cooked, baseWood);
        if (earned <= 0)
            return false;
        Slot[] before = (Slot[])slots.Clone();
        RemoveItem(cooked ? ItemKind.CookedMeat : ItemKind.RawMeat, 1);
        if (AddItem(ItemKind.Wood, earned) == earned)
            return true;
        slots = before;
        RecalculatePublicCounts();
        earned = 0;
        return false;
    }

    int AddItem(ItemKind kind, int amount, MeatSource source = default)
    {
        int remaining = Mathf.Max(0, amount);
        if (remaining <= 0 || kind == ItemKind.None)
            return 0;

        if (!IsPricedMeat(kind) || !source.IsKnown)
            source = default;
        Slot incoming = new Slot { kind = kind, meatSource = source };

        int cap = IsGear(kind) ? 1 : maxStackSize;
        if (IsGear(kind))
        {
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].kind == kind && slots[i].count > 0)
                    return 0;
            }
        }

        int firstEmpty = IsWeapon(kind) && CarriedGunCount >= MaxCarriedGuns ? GridColumns : 0;
        for (int i = 0; i < slots.Length && remaining > 0; i++)
        {
            if (slots[i].count <= 0 || !CanStack(slots[i], incoming) || slots[i].count >= cap)
                continue;

            int add = Mathf.Min(cap - slots[i].count, remaining);
            slots[i].count += add;
            remaining -= add;
        }

        for (int i = firstEmpty; i < slots.Length && remaining > 0; i++)
        {
            if (slots[i].count > 0 || (dragging && i == dragFromIndex))
                continue;

            int add = Mathf.Min(cap, remaining);
            slots[i] = new Slot { kind = kind, count = add, meatSource = source };
            remaining -= add;
        }

        RecalculatePublicCounts();
        return amount - remaining;
    }

    int RemoveItem(ItemKind kind, int amount)
    {
        int need = Mathf.Max(0, amount);
        if (need <= 0 || kind == ItemKind.None)
            return 0;

        for (int i = 0; i < slots.Length && need > 0; i++)
        {
            if (slots[i].kind != kind || slots[i].count <= 0)
                continue;

            int take = Mathf.Min(slots[i].count, need);
            slots[i].count -= take;
            need -= take;
            if (slots[i].count <= 0)
            {
                slots[i] = default;
            }
        }

        RecalculatePublicCounts();
        return amount - need;
    }

    int GetSpaceFor(ItemKind kind, MeatSource source = default)
    {
        int total = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].count <= 0)
                total += maxStackSize;
            else if (CanStack(slots[i], new Slot { kind = kind, meatSource = source }))
                total += maxStackSize - slots[i].count;
        }
        return total;
    }

    void RecalculatePublicCounts()
    {
        meat = 0;
        cookedMeat = 0;
        spoiledMeat = 0;
        wood = 0;

        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].count <= 0)
                continue;

            switch (slots[i].kind)
            {
                case ItemKind.RawMeat:
                    meat += slots[i].count;
                    break;
                case ItemKind.CookedMeat:
                    cookedMeat += slots[i].count;
                    break;
                case ItemKind.SpoiledMeat:
                    spoiledMeat += slots[i].count;
                    break;
                case ItemKind.Wood:
                    wood += slots[i].count;
                    break;
            }
        }
    }

    /// <summary>
    /// Shows a short message on screen. Messages during the opening film are held and shown afterwards.
    /// </summary>
    public void ShowNotice(string text)
    {
        // Nothing interrupts the opening film: hold messages and replay them after it.
        if (IntroCutscene.Playing)
        {
            if (!heldNotices.Contains(text)) heldNotices.Add(text);
            return;
        }
        if (GameHUD.Instance != null && GameHUD.Instance.Toast(text))
            return;

        notice = text;
        noticeUntil = Time.time + 2f;
    }

    void OnGUI()
    {
        if (GamePause.Active || (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead))
            return;

        // The backpack and hotbar are drawn by Inventory.View.cs on their own canvas.
        // With the HUD up, the gun tip lives in its weapon panel and notices in its message feed.
        if (GameHUD.Instance == null)
            DrawGunTip();

        if (Time.time <= noticeUntil && !string.IsNullOrEmpty(notice))
            ScreenText.Centered(notice, Screen.height * 0.7f);
    }

    void DrawGunTip()
    {
        if (string.IsNullOrEmpty(GunAdvisor.Line))
            return;

        float y = inventoryOpen ? Screen.height * 0.92f : Screen.height - 130f;

        ScreenText.Centered(GunAdvisor.Line, y, 20);
    }

    /// <summary>Hotbar key number holding a gun, or 0 if it's not on the hotbar.</summary>
    public int HotbarKeyFor(HuntWeapon weapon)
    {
        if (weapon == HuntWeapon.None)
            return 0;

        for (int i = 0; i < GridColumns; i++)
            if (HotbarGun(i) == weapon) return i + 1;

        return 0;
    }

    Slot ItemAt(int index) => dragging && index == dragFromIndex ? draggedSlot : slots[index];

    /// <summary>The gun in a hotbar slot, or None.</summary>
    public HuntWeapon HotbarGun(int index)
    {
        if (index < 0 || index >= GridColumns) return HuntWeapon.None;
        Slot slot = ItemAt(index);
        return slot.count > 0 ? ToWeapon(slot.kind) : HuntWeapon.None;
    }

    /// <summary>Number of guns on the hotbar.</summary>
    public int CarriedGunCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < GridColumns; i++)
                if (HotbarGun(i) != HuntWeapon.None) count++;
            return count;
        }
    }

    void NormalizeCarriedGuns()
    {
        bool changed = false;
        for (int i = GridColumns - 1; i >= 0 && CarriedGunCount > MaxCarriedGuns; i--)
        {
            if (i == selectedHotbar || HotbarGun(i) == HuntWeapon.None) continue;
            int target = System.Array.FindIndex(slots, GridColumns, slot => slot.count == 0);
            if (target < 0) target = System.Array.FindIndex(slots, GridColumns, slot => !IsWeapon(slot.kind));
            if (target < 0) break;
            (slots[i], slots[target]) = (slots[target], slots[i]);
            changed = true;
        }
        if (changed) ApplySelectedWeapon(false);
    }

    bool CanSwapLoadout(int a, int b)
    {
        if ((a < GridColumns) == (b < GridColumns)) return true;
        int bar = a < GridColumns ? a : b;
        Slot incoming = ItemAt(a < GridColumns ? b : a);
        return incoming.count == 0 || !IsWeapon(incoming.kind) || HotbarGun(bar) != HuntWeapon.None
            || CarriedGunCount < MaxCarriedGuns;
    }

    const string GunLimitNotice = "Three guns are ready. Swap with a gun on the hotbar.";

    void PlaceDraggedIntoSlot(int target)
    {
        if (!dragging || target < 0 || target >= slots.Length)
            return;

        if (!CanSwapLoadout(dragFromIndex, target))
        {
            ReturnDraggedToSource();
            ShowNotice(GunLimitNotice);
            return;
        }

        if (target == dragFromIndex)
        {
            slots[dragFromIndex] = draggedSlot;
            ClearDrag();
            RecalculatePublicCounts();
            return;
        }

        Slot targetSlot = slots[target];
        if (targetSlot.count <= 0)
        {
            slots[target] = draggedSlot;
            ClearDrag();
            RecalculatePublicCounts();
            return;
        }

        int stackCap = IsSingle(targetSlot.kind) ? 1 : maxStackSize;
        if (CanStack(targetSlot, draggedSlot) && targetSlot.count < stackCap)
        {
            int move = Mathf.Min(stackCap - targetSlot.count, draggedSlot.count);
            targetSlot.count += move;
            draggedSlot.count -= move;
            slots[target] = targetSlot;

            if (draggedSlot.count > 0)
                slots[dragFromIndex] = draggedSlot;

            ClearDrag();
            RecalculatePublicCounts();
            return;
        }

        slots[dragFromIndex] = targetSlot;
        slots[target] = draggedSlot;
        ClearDrag();
        RecalculatePublicCounts();
    }

    void DropDraggedStack()
    {
        if (IsGoods(draggedSlot.kind))
        {
            ReturnDraggedToSource();
            ShowNotice("Sell it to the tanner, or use Discard in its details.");
            return;
        }

        if (IsGear(draggedSlot.kind))
        {
            ReturnDraggedToSource();
            ShowNotice("That stays in the bag.");
            return;
        }

        DropItemToWorld(draggedSlot.kind, draggedSlot.count, draggedSlot.meatSource);
        ShowNotice("Dropped " + draggedSlot.count + " " + ItemShortName(draggedSlot.kind));
        ClearDrag();
        RecalculatePublicCounts();
    }

    void ReturnDraggedToSource()
    {
        slots[dragFromIndex] = draggedSlot;
        ClearDrag();
        RecalculatePublicCounts();
    }

    void ClearDrag()
    {
        dragging = false;
        draggedSlot = default;
        dragFromIndex = -1;
        ApplySelectedWeapon(false);
    }

    string ItemShortName(ItemKind kind)
    {
        switch (kind)
        {
            case ItemKind.RawMeat:
                return "Raw";
            case ItemKind.CookedMeat:
                return "Cooked";
            case ItemKind.SpoiledMeat:
                return "Spoiled";
            case ItemKind.Wood:
                return "Wood";
            case ItemKind.Shotgun:
                return "Shotgun";
            case ItemKind.Rifle:
                return "Rifle";
            case ItemKind.Sniper:
                return "Sniper";
            case ItemKind.Pistol:
                return "Pistol";
            case ItemKind.Scout: return "Scout rifle";
            case ItemKind.Brush: return "Brush rifle";
            case ItemKind.PatrolCarbine: return "Patrol carbine";
            case ItemKind.Alpine: return "Alpine sniper";
            case ItemKind.Sentinel: return "Sentinel sniper";
            case ItemKind.Ridge: return "Ridgeline sniper";
            case ItemKind.Carbine: return "Carbine";
            case ItemKind.SportingRifle: return "Sporting rifle";
            case ItemKind.SMG:
                return "SMG";
            case ItemKind.Axe:
                return "Axe";
            case ItemKind.Carcass:
                return "Carcass";
            case ItemKind.Pelt:
                return "Pelt";
            case ItemKind.FishingRod:
                return "Rod";
            case ItemKind.RawFish:
                return "Fish";
            case ItemKind.CookedFish:
                return "Grilled";
            default:
                return "";
        }
    }

    Color ItemColor(ItemKind kind)
    {
        switch (kind)
        {
            case ItemKind.RawMeat:
                return new Color(0.53f, 0.18f, 0.16f, 1f);
            case ItemKind.CookedMeat:
                return new Color(0.55f, 0.38f, 0.16f, 1f);
            case ItemKind.SpoiledMeat:
                return new Color(0.32f, 0.34f, 0.14f, 1f);
            case ItemKind.Wood:
                return new Color(0.34f, 0.25f, 0.14f, 1f);
            case ItemKind.Shotgun:
                return new Color(0.28f, 0.30f, 0.32f, 1f);
            case ItemKind.Rifle:
                return new Color(0.36f, 0.24f, 0.14f, 1f);
            case ItemKind.Sniper:
                return new Color(0.12f, 0.16f, 0.20f, 1f);
            case ItemKind.Pistol:
                return new Color(0.22f, 0.22f, 0.24f, 1f);
            case ItemKind.SMG:
                return new Color(0.18f, 0.20f, 0.18f, 1f);
            default:
                return new Color(0.24f, 0.24f, 0.24f, 1f);
        }
    }

    /// <summary>Selects a hotbar slot (-1 for empty hands) and takes out its item.</summary>
    public void SelectHotbar(int index, bool announce)
    {
        if (index < -1 || index >= GridColumns)
            return;

        selectedHotbar = index;
        ApplySelectedWeapon(announce);
    }

    /// <summary>
    /// Takes out the item in the selected hotbar slot. Guns stay on the backpack while riding, swimming or
    /// carrying a carcass.
    /// </summary>
    public void ApplySelectedWeapon(bool announce)
    {
        HuntWeapon weapon = HuntWeapon.None;
        string line = "Empty hands.";
        if (selectedHotbar >= 0 && selectedHotbar < GridColumns && slots[selectedHotbar].count > 0)
        {
            ItemKind kind = slots[selectedHotbar].kind;
            weapon = ToWeapon(kind);
            if (kind == ItemKind.FishingRod)
                line = "Fishing rod. Aim at open water and click to cast.";
            else if (kind == ItemKind.Axe)
                line = AxeSwing.HasAxe ? "Hand axe. Click or E to chop, right-click to throw." : "Your axe is out there. Walk over it to pick it up.";
            else
                line = weapon == HuntWeapon.None ? ItemShortName(kind) : WeaponNotice(weapon);
        }

        if (RideableHorse.IsRiding && weapon != HuntWeapon.None)
        {
            weapon = HuntWeapon.None;
            line = "Gun secured on the backpack.";
        }
        if (PlayerMove.Swimming && weapon != HuntWeapon.None)
        {
            weapon = HuntWeapon.None;
            line = "Gun secured on the backpack while you swim.";
        }
        if (CarcassBackCarry.IsCarrying)
        {
            weapon = HuntWeapon.None;
            line = "Hands supporting the carcass. E to put it down.";
        }
        if (PlayerShotgun.Instance != null)
            PlayerShotgun.Instance.Equip(weapon);

        if (announce)
            ShowNotice(selectedHotbar < 0 ? line : (selectedHotbar + 1) + "  " + line);
    }

    void TryHotbarKeys()
    {
        if (Keyboard.current == null || dragging || BirdChallenge.Active || WoodBuilder.IsBuilding || NearTrader() || CastleShop.BlockingHotbar())
            return;

        int key = -1;
        if (Keyboard.current.digit1Key.wasPressedThisFrame) key = 0;
        else if (Keyboard.current.digit2Key.wasPressedThisFrame) key = 1;
        else if (Keyboard.current.digit3Key.wasPressedThisFrame) key = 2;
        else if (Keyboard.current.digit4Key.wasPressedThisFrame) key = 3;
        else if (Keyboard.current.digit5Key.wasPressedThisFrame) key = 4;
        if (key < 0) return;

        if (inventoryOpen && hoverIndex >= 0)
        {
            if (!CanSwapLoadout(hoverIndex, key))
            {
                ShowNotice(GunLimitNotice);
                return;
            }
            if (key != hoverIndex)
            {
                (slots[key], slots[hoverIndex]) = (slots[hoverIndex], slots[key]);
                RecalculatePublicCounts();
                ApplySelectedWeapon(false);
            }
            detailIndex = key;
            return;
        }
        bool stow = !inventoryOpen && key == selectedHotbar && HotbarGun(key) != HuntWeapon.None;
        SelectHotbar(stow ? -1 : key, true);
    }

    /// <summary>Buys the lighter for good. Returns false if it is already owned.</summary>
    public bool BuyLighter()
    {
        if (ownsLighter)
            return false;

        ownsLighter = true;
        rentedLighter = false;
        lighterSeconds = 0f;
        toldLighterExpired = false;
        return true;
    }

    /// <summary>
    /// Rents the lighter for a limited time (LighterRentSeconds). Returns false if one is already owned or
    /// rented.
    /// </summary>
    public bool BeginLighterRental()
    {
        if (ownsLighter || rentedLighter)
            return false;

        rentedLighter = true;
        lighterSeconds = LighterRentSeconds;
        toldLighterExpired = false;
        return true;
    }

    /// <summary>Returns a rented lighter. Returns false if there is none to return.</summary>
    public bool ReturnLighter()
    {
        if (!rentedLighter || ownsLighter)
            return false;

        rentedLighter = false;
        lighterSeconds = 0f;
        toldLighterExpired = false;
        return true;
    }

    void TickLighter()
    {
        if (ownsLighter || !rentedLighter || lighterSeconds <= 0f)
            return;

        lighterSeconds -= Time.deltaTime;
        if (lighterSeconds > 0f)
            return;

        lighterSeconds = 0f;
        if (toldLighterExpired)
            return;

        toldLighterExpired = true;
        ShowNotice("Lighter overdue! The gun shop owner will attack if you approach. Press 6 at his shop to return it.");
    }

    /// <summary>True if the gun is anywhere in the bag or hotbar (or being dragged).</summary>
    public bool OwnsWeapon(HuntWeapon weapon)
    {
        if (weapon == HuntWeapon.None) return false;
        if (dragging && ToWeapon(draggedSlot.kind) == weapon) return true;

        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].count > 0 && ToWeapon(slots[i].kind) == weapon)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Adds a gun to the bag. Guns from the shop skip the rank requirement. Returns false if it's locked,
    /// already owned or there's no room.
    /// </summary>
    public bool TryAddWeapon(HuntWeapon weapon, bool fromShop = false)
    {
        if (weapon == HuntWeapon.None || (!fromShop && !HuntProgress.WeaponUnlocked(weapon)) || OwnsWeapon(weapon))
            return false;

        ItemKind kind = ItemKind.None;
        if (weapon == HuntWeapon.Shotgun)
            kind = ItemKind.Shotgun;
        else if (weapon == HuntWeapon.Rifle)
            kind = ItemKind.Rifle;
        else if (weapon == HuntWeapon.Sniper)
            kind = ItemKind.Sniper;
        else if (weapon == HuntWeapon.Pistol)
            kind = ItemKind.Pistol;
        else if (weapon == HuntWeapon.SMG)
            kind = ItemKind.SMG;
        else if (weapon == HuntWeapon.Scout) kind = ItemKind.Scout;
        else if (weapon == HuntWeapon.Brush) kind = ItemKind.Brush;
        else if (weapon == HuntWeapon.PatrolCarbine) kind = ItemKind.PatrolCarbine;
        else if (weapon == HuntWeapon.Alpine) kind = ItemKind.Alpine;
        else if (weapon == HuntWeapon.Sentinel) kind = ItemKind.Sentinel;
        else if (weapon == HuntWeapon.Ridge) kind = ItemKind.Ridge;
        else if (weapon == HuntWeapon.Carbine) kind = ItemKind.Carbine;
        else if (weapon == HuntWeapon.SportingRifle) kind = ItemKind.SportingRifle;
        if (kind == ItemKind.None) return false;

        return AddItem(kind, 1) == 1;
    }

    /// <summary>Adds wood and returns how much fitted.</summary>
    public int GiveWood(int amount)
    {
        return AddItem(ItemKind.Wood, amount);
    }

    /// <summary>
    /// Adds raw meat (with its animal's weight and shot place for pricing) and returns how much fitted.
    /// </summary>
    public int GiveRawMeat(int amount, MeatSource source = default)
    {
        int added = AddItem(ItemKind.RawMeat, amount, source);
        if (added > 0)
            spoilTimer = meatSpoilSeconds;
        return added;
    }

    /// <summary>Adds cooked meat and returns how much fitted.</summary>
    public int GiveCooked(int amount, MeatSource source = default)
    {
        return AddItem(ItemKind.CookedMeat, amount, source);
    }

    /// <summary>Adds bait (spoiled meat) and returns how much fitted.</summary>
    public int GiveBait(int amount)
    {
        return AddItem(ItemKind.SpoiledMeat, amount);
    }

    /// <summary>Removes raw meat. Returns false if there isn't enough.</summary>
    public bool SpendRaw(int amount)
    {
        return amount > 0 && meat >= amount && RemoveItem(ItemKind.RawMeat, amount) == amount;
    }

    /// <summary>Removes cooked meat. Returns false if there isn't enough.</summary>
    public bool SpendCooked(int amount)
    {
        return amount > 0 && cookedMeat >= amount && RemoveItem(ItemKind.CookedMeat, amount) == amount;
    }

    /// <summary>How much more wood fits in the bag.</summary>
    public int SpaceForWood()
    {
        return GetSpaceFor(ItemKind.Wood);
    }

    /// <summary>How much more raw meat fits in the bag.</summary>
    public int SpaceForRaw()
    {
        return GetSpaceFor(ItemKind.RawMeat);
    }

    /// <summary>How much more cooked meat fits in the bag.</summary>
    public int SpaceForCooked()
    {
        return GetSpaceFor(ItemKind.CookedMeat);
    }

    /// <summary>How much more bait fits in the bag.</summary>
    public int SpaceForBait()
    {
        return GetSpaceFor(ItemKind.SpoiledMeat);
    }

    static bool NearTrader()
    {
        return Trader.Instance != null
            && Vector3.Distance(Trader.Instance.transform.position, PlayerView.Position()) <= Trader.Instance.tradeRange;
    }

    /// <summary>One-of-a-kind items that never stack or drop: the guns and the axe.</summary>
    static bool IsGear(ItemKind kind)
    {
        return IsWeapon(kind) || kind == ItemKind.Axe || kind == ItemKind.FishingRod;
    }

    static bool IsWeapon(ItemKind kind)
    {
        return kind == ItemKind.Shotgun || kind == ItemKind.Rifle || kind == ItemKind.Sniper || kind == ItemKind.Pistol || kind == ItemKind.SMG || kind == ItemKind.Carbine || kind == ItemKind.SportingRifle || (kind >= ItemKind.Scout && kind <= ItemKind.Ridge);
    }

    static HuntWeapon ToWeapon(ItemKind kind)
    {
        switch (kind)
        {
            case ItemKind.Shotgun:
                return HuntWeapon.Shotgun;
            case ItemKind.Rifle:
                return HuntWeapon.Rifle;
            case ItemKind.Sniper:
                return HuntWeapon.Sniper;
            case ItemKind.Pistol:
                return HuntWeapon.Pistol;
            case ItemKind.Scout: return HuntWeapon.Scout;
            case ItemKind.Brush: return HuntWeapon.Brush;
            case ItemKind.PatrolCarbine: return HuntWeapon.PatrolCarbine;
            case ItemKind.Alpine: return HuntWeapon.Alpine;
            case ItemKind.Sentinel: return HuntWeapon.Sentinel;
            case ItemKind.Ridge: return HuntWeapon.Ridge;
            case ItemKind.Carbine: return HuntWeapon.Carbine;
            case ItemKind.SportingRifle: return HuntWeapon.SportingRifle;
            case ItemKind.SMG:
                return HuntWeapon.SMG;
            default:
                return HuntWeapon.None;
        }
    }

    static string WeaponNotice(HuntWeapon weapon)
    {
        switch (weapon)
        {
            case HuntWeapon.Scout: return "Scout rifle.";
            case HuntWeapon.Brush: return "Brush rifle.";
            case HuntWeapon.PatrolCarbine: return "Patrol carbine.";
            case HuntWeapon.Alpine: return "Alpine sniper.";
            case HuntWeapon.Sentinel: return "Sentinel sniper.";
            case HuntWeapon.Ridge: return "Ridgeline sniper.";
            case HuntWeapon.Carbine: return "Trail carbine.";
            case HuntWeapon.SportingRifle: return "Sporting rifle.";
            case HuntWeapon.Pistol:
                return "Pistol. Twelve rounds, quick to draw.";
            case HuntWeapon.Shotgun:
                return "Combat shotgun. Six shells of buckshot.";
            case HuntWeapon.SMG:
                return "SMG. Hold the trigger for full auto.";
            case HuntWeapon.Rifle:
                return "Assault rifle. Thirty rounds, full auto.";
            case HuntWeapon.Sniper:
                return "Sniper rifle. Hold right mouse for the scope.";
            default:
                return "Empty hands.";
        }
    }

    void DropItemToWorld(ItemKind kind, int amount, MeatSource source = default)
    {
        if (amount <= 0 || kind == ItemKind.None)
            return;

        Transform body = PlayerView.Body();
        Vector3 origin = body != null
            ? body.position + body.forward * 1.5f + Vector3.up * 0.4f
            : PlayerView.AimOrigin() + PlayerView.AimDirection() * 1.5f;
        origin = WorldGround.Sit(origin);

        if (kind == ItemKind.RawMeat)
            MeatPickup.Spawn(origin, amount, source);
        else if (kind == ItemKind.SpoiledMeat)
            MeatBait.Place(origin, amount);
        else
            InventoryWorldDrop.Spawn(origin, kind.ToString(), amount, source);
    }

    /// <summary>Seconds until the raw meat spoils, or 0 if there is none.</summary>
    public float SpoilSecondsLeft()
    {
        return meat > 0 ? spoilTimer : 0f;
    }

    void PlaceOneBait()
    {
        if (spoiledMeat <= 0)
        {
            ShowNotice("No spoiled meat. Let raw meat spoil, then press X.");
            return;
        }

        if (!RemoveSpoiledMeat(1))
            return;

        Transform body = PlayerView.Body();
        Vector3 origin = body != null
            ? body.position + body.forward * 2.2f + Vector3.up * 0.4f
            : PlayerView.AimOrigin() + PlayerView.AimDirection() * 2.2f;
        origin = WorldGround.Sit(origin);
        MeatBait.Place(origin, 1);

        bool nightAway = DayNightCycle.Instance != null
            && DayNightCycle.Instance.IsNight
            && !Campfire.Covers(origin);
        ShowNotice(nightAway
            ? "Bait placed away from the fire. A large animal may come."
            : "Bait placed. Nearby prey will come for a short time.");
    }
}
