using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEditor;

public class HorseTackShopTests
{
    [Test]
    public void SaddlerFitsThePurchasedModelsAndBonusesToOneHorse()
    {
        var prefab = Resources.Load<GameObject>("HorseTackShop");
        Assert.IsNotNull(prefab);
        var shop = Object.Instantiate(prefab).GetComponent<HorseTackShop>();
        var horsePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ithappy/Animals_FREE/Prefabs/Horse_001.prefab");
        var horse = Object.Instantiate(horsePrefab).AddComponent<RideableHorse>();
        var player = new GameObject("Tack customer");
        player.SetActive(false);
        Inventory previous = Inventory.Instance;
        try
        {
            var wallet = player.AddComponent<Inventory>();
            Inventory.Instance = wallet;
            var rider = player.AddComponent<PlayerMove>();
            const BindingFlags lifecycle = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(HorseTackShop).GetMethod("Awake", lifecycle).Invoke(shop, null);
            Assert.AreEqual(3, shop.Icons.Length);
            foreach (Texture2D icon in shop.Icons) Assert.IsNotNull(icon);
            Assert.AreEqual(CastleShop.Kind.Tack, shop.GetComponent<CastleShop>().ShopKind);
            typeof(RideableHorse).GetMethod("Awake", lifecycle).Invoke(horse, null);
            wallet.coins = 20;
            shop.Buy(2);
            Assert.AreEqual(20, wallet.coins, "Browsing on foot must not buy gear.");
            horse.Mount(rider);
            shop.Buy(0);
            Assert.AreEqual(20, wallet.coins);
            Assert.IsFalse(horse.Wears(HorseTackShop.Gear.Saddle));
            shop.Buy(2);
            Assert.AreEqual(0, wallet.coins);
            Assert.AreEqual(48f, horse.staminaRecoverySeconds, 0.001f);
            wallet.coins = 100;
            shop.Buy(0);
            shop.Buy(1);
            Assert.AreEqual(30, wallet.coins);
            Assert.AreEqual(270f, horse.gallopDurationSeconds, 0.001f);
            Assert.AreEqual(7.5f * 1.15f, horse.runSpeed, 0.001f);
            foreach (var line in shop.OfferLines()) StringAssert.EndsWith("Fitted", line);
            Transform[] parts = horse.GetComponentsInChildren<Transform>();
            Assert.AreEqual(4, System.Array.FindAll(parts, p => p.name == "Racing wraps").Length);
            Assert.AreEqual(1, System.Array.FindAll(parts, p => p.name == "Trail saddle").Length);
            Assert.AreEqual(1, System.Array.FindAll(parts, p => p.name == "Wool saddle pad").Length);
            horse.Dismount();
            horse.Mount(rider);
            shop.Buy(0);
            Assert.AreEqual(30, wallet.coins);
            Assert.AreEqual(270f, horse.gallopDurationSeconds, 0.001f);
        }
        finally
        {
            if (RideableHorse.Mounted == horse) horse.Dismount();
            Object.DestroyImmediate(shop.gameObject);
            Object.DestroyImmediate(horse.gameObject);
            Object.DestroyImmediate(player);
            Inventory.Instance = previous;
        }
    }
}
