using System;
using System.Collections.Generic;
using System.Reflection;
using HuntingGame.Survival;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Animal provenance stays attached to each cut across the meat economy.</summary>
public class MeatEconomyTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const BindingFlags StaticPrivate = BindingFlags.Static | BindingFlags.NonPublic;
    static readonly MeatSource SmallBody = new MeatSource(5f, "Body");
    static readonly MeatSource LargeHead = new MeatSource(300f, "Head");
    readonly List<GameObject> created = new List<GameObject>();
    GameObject root;
    Inventory inventory;
    Inventory previousInventory;
    PlayerHealth previousHealth;
    object previousHud, previousGun, previousRawPlayer, previousCookedPlayer, previousPause, previousSurvival;
    int previousEarnings;

    [SetUp]
    public void SetUp()
    {
        previousInventory = Inventory.Instance;
        previousHealth = PlayerHealth.Instance;
        previousEarnings = HuntProgress.CoinsEarned;
        previousHud = GetStatic(typeof(GameHUD), "<Instance>k__BackingField");
        previousGun = GetStatic(typeof(PlayerShotgun), "<Instance>k__BackingField");
        previousRawPlayer = GetStatic(typeof(MeatPickup), "player");
        previousCookedPlayer = GetStatic(typeof(InventoryWorldDrop), "player");
        previousPause = GetStatic(typeof(GamePause), "<Active>k__BackingField");
        previousSurvival = GetStatic(typeof(SurvivalStats), "<Current>k__BackingField");
        SetStatic(typeof(GameHUD), "<Instance>k__BackingField", null);
        SetStatic(typeof(PlayerShotgun), "<Instance>k__BackingField", null);
        SetStatic(typeof(GamePause), "<Active>k__BackingField", false);
        SetStatic(typeof(SurvivalStats), "<Current>k__BackingField", null);
        PlayerHealth.Instance = null;
        root = Track("MeatEconomyTest");
        root.SetActive(false);
        inventory = root.AddComponent<Inventory>();
        inventory.coins = 0;
        Inventory.Instance = inventory;
    }

    [TearDown]
    public void TearDown()
    {
        foreach (GameObject go in created)
            if (go != null) Object.DestroyImmediate(go);
        created.Clear();
        Inventory.Instance = previousInventory;
        PlayerHealth.Instance = previousHealth;
        HuntProgress.CoinsEarned = previousEarnings;
        SetStatic(typeof(GameHUD), "<Instance>k__BackingField", previousHud);
        SetStatic(typeof(PlayerShotgun), "<Instance>k__BackingField", previousGun);
        SetStatic(typeof(MeatPickup), "player", previousRawPlayer);
        SetStatic(typeof(InventoryWorldDrop), "player", previousCookedPlayer);
        SetStatic(typeof(GamePause), "<Active>k__BackingField", previousPause);
        SetStatic(typeof(SurvivalStats), "<Current>k__BackingField", previousSurvival);
    }

    [Test]
    public void MeatFromDifferentAnimals_RemainsDistinctWhileMatchingCutsStack()
    {
        inventory.GiveRawMeat(2, SmallBody);
        inventory.GiveRawMeat(3, LargeHead);
        inventory.GiveRawMeat(4, SmallBody);
        Assert.AreEqual(9, inventory.meat);
        AssertSlot(0, "RawMeat", 6, SmallBody);
        AssertSlot(1, "RawMeat", 3, LargeHead);
    }

    [Test]
    public void Cooking_KeepsEachAnimalsWeightAndShotPlacement()
    {
        inventory.GiveRawMeat(1, SmallBody);
        inventory.GiveRawMeat(1, LargeHead);
        Assert.IsTrue(inventory.CookOneMeat());
        Assert.IsTrue(inventory.CookOneMeat());
        Assert.AreEqual(0, inventory.meat);
        Assert.AreEqual(2, inventory.cookedMeat);
        AssertSlot(0, "CookedMeat", 1, SmallBody);
        AssertSlot(1, "CookedMeat", 1, LargeHead);
        Assert.AreEqual(MeatPriceFuzzy.Price(SmallBody, true), inventory.MeatSalePrice(true));
        Assert.IsTrue(inventory.SpendCooked(1));
        Assert.AreEqual(MeatPriceFuzzy.Price(LargeHead, true), inventory.MeatSalePrice(true));
    }

    [Test]
    public void CoinSale_PaysTheOfferAndUpdatesTheNextCutsOffer()
    {
        inventory.GiveRawMeat(1, SmallBody);
        inventory.GiveRawMeat(1, LargeHead);
        int offered = inventory.MeatSalePrice(false);
        Assert.AreEqual(MeatPriceFuzzy.Price(SmallBody, false), offered);
        Assert.IsTrue(inventory.TrySellMeatForCoins(false, out int first));
        Assert.AreEqual(offered, first);
        Assert.AreEqual(first, inventory.coins);
        Assert.AreEqual(MeatPriceFuzzy.Price(LargeHead, false), inventory.MeatSalePrice(false));
        Assert.IsTrue(inventory.TrySellMeatForCoins(false, out int second));
        Assert.AreEqual(first + second, inventory.coins);
        Assert.AreEqual(0, inventory.MeatSalePrice(false));
        Assert.IsFalse(inventory.TrySellMeatForCoins(false, out int none));
        Assert.AreEqual(0, none);
    }

    [Test]
    public void FieldSkinning_TransfersTheCarcassesMeatSource()
    {
        HuntGoods goods = Goods(5, LargeHead);
        AnimalCarcass carcass = Track("FieldSkinCarcass").AddComponent<AnimalCarcass>();
        carcass.goods = goods;
        inventory.FieldSkin(carcass);
        Assert.AreEqual(3, inventory.meat);
        Assert.AreEqual(1, inventory.PeltCount);
        Assert.AreEqual(MeatPriceFuzzy.Price(LargeHead, false), inventory.MeatSalePrice(false));
        Assert.AreEqual(LargeHead, SourceAt(0));
    }

    [Test]
    public void TannerSkinning_TransfersTheCarcassesMeatSource()
    {
        HuntGoods goods = Goods(4, LargeHead);
        Type kind = typeof(Inventory).GetNestedType("ItemKind", BindingFlags.NonPublic);
        Assert.IsTrue((bool)Invoke(inventory, "PutGoods", Enum.Parse(kind, "Carcass"), goods));
        Assert.AreEqual(1, inventory.SkinAllCarcasses(out int meat));
        Assert.AreEqual(4, meat);
        Assert.AreEqual(4, inventory.meat);
        Assert.AreEqual(1, inventory.PeltCount);
        Assert.AreEqual(LargeHead, SourceAt(0));
        Assert.AreEqual(MeatPriceFuzzy.Price(LargeHead, false), inventory.MeatSalePrice(false));
    }

    [Test]
    public void PartialAndFullBag_RejectDifferentSourcesWithoutChangingExistingMeat()
    {
        inventory.GiveWood(24 * 64);
        inventory.GiveRawMeat(63, LargeHead);
        Assert.AreEqual(0, inventory.CollectItem("RawMeat", 3, SmallBody));
        Assert.AreEqual(1, inventory.CollectItem("RawMeat", 3, LargeHead));
        Assert.AreEqual(0, inventory.CollectItem("RawMeat", 1, LargeHead));
        Assert.AreEqual(64, inventory.meat);
        AssertSlot(24, "RawMeat", 64, LargeHead);
        Assert.AreEqual(MeatPriceFuzzy.Price(LargeHead, false), inventory.MeatSalePrice(false));
    }

    [Test]
    public void FailedCooking_PreservesSourceUntilTheLastRawCutFreesItsSlot()
    {
        inventory.GiveWood(24 * 64);
        inventory.GiveRawMeat(2, LargeHead);
        int offer = inventory.MeatSalePrice(false);
        Assert.IsFalse(inventory.CookOneMeat());
        AssertSlot(24, "RawMeat", 2, LargeHead);
        Assert.AreEqual(offer, inventory.MeatSalePrice(false));
        Assert.AreEqual(0, inventory.cookedMeat);
        Assert.IsTrue(inventory.SpendRaw(1));
        Assert.IsTrue(inventory.CookOneMeat());
        AssertSlot(24, "CookedMeat", 1, LargeHead);
    }

    [Test]
    public void FailedWoodTrade_RollsBackPartialPaymentAndMeatAppraisal()
    {
        inventory.GiveWood(24 * 64 - 1);
        inventory.GiveRawMeat(2, LargeHead);
        int quote = inventory.MeatSalePrice(false);
        int woodQuote = inventory.MeatTradePrice(false, 3);
        Assert.Greater(woodQuote, 1);
        Assert.IsFalse(inventory.TryTradeMeatForWood(false, 3, out int earned));
        Assert.AreEqual(0, earned);
        Assert.AreEqual(24 * 64 - 1, inventory.wood);
        Assert.AreEqual(2, inventory.meat);
        Assert.AreEqual(quote, inventory.MeatSalePrice(false));
        Assert.AreEqual(woodQuote, inventory.MeatTradePrice(false, 3));
        AssertSlot(24, "RawMeat", 2, LargeHead);
    }

    [Test]
    public void RawDropAndPartialPickup_PreserveTheOriginalSource()
    {
        inventory.GiveRawMeat(3, LargeHead);
        MeatPickup drop = Drop<MeatPickup>(0, 2);
        Assert.AreEqual(LargeHead, drop.meatSource);
        inventory.GiveWood(24 * 64);
        inventory.GiveRawMeat(62, LargeHead);
        PreparePickup(drop);
        SetStatic(typeof(MeatPickup), "player", root.transform);
        Invoke(drop, "Update");
        Assert.AreEqual(1, drop.amount);
        AssertSlot(0, "RawMeat", 64, LargeHead);
    }

    [Test]
    public void CookedDropAndPartialPickup_PreserveTheOriginalSource()
    {
        inventory.GiveCooked(3, LargeHead);
        InventoryWorldDrop drop = Drop<InventoryWorldDrop>(0, 2);
        Assert.AreEqual(LargeHead, drop.meatSource);
        inventory.GiveWood(24 * 64);
        inventory.GiveCooked(62, LargeHead);
        PreparePickup(drop);
        SetStatic(typeof(InventoryWorldDrop), "player", root.transform);
        Invoke(drop, "Update");
        Assert.AreEqual(1, drop.amount);
        AssertSlot(0, "CookedMeat", 64, LargeHead);
    }

    [Test]
    public void DraggingDifferentMeatSources_SwapsWithoutMergingOrLosingAppraisals()
    {
        inventory.GiveRawMeat(1, SmallBody);
        inventory.GiveRawMeat(2, LargeHead);
        Array slots = Slots();
        object dragged = slots.GetValue(0);
        slots.SetValue(Activator.CreateInstance(dragged.GetType()), 0);
        SetField(inventory, "draggedSlot", dragged);
        SetField(inventory, "dragFromIndex", 0);
        SetField(inventory, "dragging", true);
        Invoke(inventory, "PlaceDraggedIntoSlot", 1);
        AssertSlot(0, "RawMeat", 2, LargeHead);
        AssertSlot(1, "RawMeat", 1, SmallBody);
        Assert.AreEqual(3, inventory.meat);
        Assert.AreEqual(MeatPriceFuzzy.Price(LargeHead, false), inventory.MeatSalePrice(false));
    }

    [Test]
    public void EatingFromDetails_ConsumesTheSelectedRawAndCookedCuts()
    {
        inventory.GiveRawMeat(1, LargeHead);
        inventory.GiveRawMeat(1, SmallBody);
        inventory.GiveCooked(1, LargeHead);
        inventory.GiveCooked(1, SmallBody);
        int rawOffer = inventory.MeatSalePrice(false);
        int cookedOffer = inventory.MeatSalePrice(true);
        Invoke(inventory, "UseSlot", 1);
        Invoke(inventory, "UseSlot", 3);
        Assert.AreEqual(1, inventory.meat);
        Assert.AreEqual(1, inventory.cookedMeat);
        AssertSlot(0, "RawMeat", 1, LargeHead);
        AssertSlot(2, "CookedMeat", 1, LargeHead);
        Assert.AreEqual(rawOffer, inventory.MeatSalePrice(false));
        Assert.AreEqual(cookedOffer, inventory.MeatSalePrice(true));
    }

    GameObject Track(string name)
    {
        GameObject go = new GameObject(name);
        created.Add(go);
        return go;
    }

    static HuntGoods Goods(int meat, MeatSource source) => new HuntGoods
    {
        kind = AnimalKind.Deer, meat = meat, weightKg = source.weightKg,
        shotPlace = source.shotPlace, killedAt = Time.time
    };

    T Drop<T>(int index, int amount) where T : Component
    {
        var before = new HashSet<T>(Object.FindObjectsByType<T>(FindObjectsInactive.Include));
        Invoke(inventory, "DropFromSlot", index, amount);
        foreach (T candidate in Object.FindObjectsByType<T>(FindObjectsInactive.Include))
            if (!before.Contains(candidate))
            {
                created.Add(candidate.gameObject);
                return candidate;
            }
        Assert.Fail("Dropping a cut did not create the expected world pickup.");
        return null;
    }

    void PreparePickup(Component pickup)
    {
        Invoke(pickup, "Start");
        root.transform.position = pickup.transform.position;
    }

    Array Slots() => (Array)typeof(Inventory).GetField("slots", Private).GetValue(inventory);
    MeatSource SourceAt(int index)
    {
        object slot = Slots().GetValue(index);
        return (MeatSource)slot.GetType().GetField("meatSource").GetValue(slot);
    }

    void AssertSlot(int index, string kind, int count, MeatSource source)
    {
        object slot = Slots().GetValue(index);
        Type type = slot.GetType();
        Assert.AreEqual(kind, type.GetField("kind").GetValue(slot).ToString());
        Assert.AreEqual(count, type.GetField("count").GetValue(slot));
        Assert.AreEqual(source, SourceAt(index));
    }

    static object Invoke(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, Private).Invoke(target, args);
    static void SetField(object target, string field, object value) =>
        target.GetType().GetField(field, Private).SetValue(target, value);
    static object GetStatic(Type type, string field) => type.GetField(field, StaticPrivate).GetValue(null);
    static void SetStatic(Type type, string field, object value) => type.GetField(field, StaticPrivate).SetValue(null, value);
}
