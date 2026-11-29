using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;

public class VillageInteractionTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void SubmittingTypedTextDisplaysTheHunterThenTheNpcAndReleasesTheConversation()
    {
        var hud = new GameObject("Conversation HUD").AddComponent<GameHUD>();
        var npc = new GameObject("Fisher").AddComponent<Villager>();
        var player = new GameObject("Hunter").AddComponent<PlayerHealth>();
        var previousPlayer = PlayerHealth.Instance;
        var previousHud = GameHUD.Instance;
        var instance = typeof(GameHUD).GetProperty("Instance").GetSetMethod(true);
        var canvas = typeof(GameHUD).GetField("conversationCanvas", Private);
        var closedFrame = typeof(GameHUD).GetField("closedConversationFrame", BindingFlags.Static | BindingFlags.NonPublic);
        float volume = GameSettings.Volume;
        try
        {
            GameSettings.Volume = 0f;
            instance.Invoke(null, new object[] { hud });
            PlayerHealth.Instance = player;
            npc.role = Villager.Role.Fisher;
            closedFrame.SetValue(null, -1);
            typeof(GameHUD).GetField("built", Private).SetValue(hud, true);
            typeof(GameHUD).GetField("font", Private).SetValue(hud, TMP_Settings.defaultFontAsset);
            hud.BeginConversation(npc);
            Assert.AreSame(npc, GameHUD.ConversationPartner);
            Assert.IsTrue(Inventory.IsOpen);
            var field = (TMP_InputField)typeof(GameHUD).GetField("messageField", Private).GetValue(hud);
            const string words = "How do I fish?";
            field.text = words;
            field.onSubmit.Invoke(field.text);
            var hunter = (TMP_Text)typeof(GameHUD).GetField("hunterLine", Private).GetValue(hud);
            var reply = (TMP_Text)typeof(GameHUD).GetField("npcLine", Private).GetValue(hud);
            StringAssert.EndsWith(words, hunter.text);
            Assert.IsEmpty(reply.text);
            typeof(GameHUD).GetField("answerAfter", Private).SetValue(hud, -1f);
            typeof(GameHUD).GetMethod("TickConversation", Private).Invoke(hud, null);
            StringAssert.Contains("float", reply.text);
            hud.EndConversation();
            Assert.IsNull(GameHUD.ConversationPartner);
            Assert.IsFalse(((Canvas)canvas.GetValue(hud)).gameObject.activeSelf);
        }
        finally
        {
            if (GameHUD.ConversationPartner == npc) hud.EndConversation();
            if (canvas.GetValue(hud) is Canvas ui) Object.DestroyImmediate(ui.gameObject);
            canvas.SetValue(hud, null);
            Object.DestroyImmediate(hud.gameObject); Object.DestroyImmediate(player.gameObject); Object.DestroyImmediate(npc.gameObject);
            instance.Invoke(null, new object[] { previousHud }); PlayerHealth.Instance = previousPlayer;
            closedFrame.SetValue(null, -1);
            GameSettings.Volume = volume;
        }
    }

    [Test]
    public void QuestionsDependOnTheSpeakersKnowledgeAndActualLocation()
    {
        var local = new GameObject("Local").AddComponent<Villager>();
        var village = new GameObject("Village").AddComponent<Settlement>();
        try
        {
            local.role = Villager.Role.Fisher;
            StringAssert.Contains("float", local.ReplyTo("HOW do I fish?"));
            StringAssert.Contains("don't know", local.ReplyTo("Who invented fishing?"));
            local.role = Villager.Role.Guard;
            StringAssert.Contains("fisher", local.ReplyTo("How do I fish?"));
            StringAssert.Contains("dawn", local.ReplyTo("When do the gates open?"));
            StringAssert.Contains("30 coins", local.ReplyTo("How much is bail?"));
            local.settlement = village;
            village.title = "Lakeside hamlet";
            StringAssert.Contains(village.title, local.ReplyTo("Where are we?"));
            StringAssert.Contains("don't know", local.ReplyTo("Who owns the moon?"));
        }
        finally { Object.DestroyImmediate(local.gameObject); Object.DestroyImmediate(village.gameObject); }
    }

    [Test]
    public void WantedPlayerMustBeSeenCaughtAndEscortedBeforeBooking()
    {
        var castle = new GameObject("Test courtyard");
        var player = new GameObject("Hunter").AddComponent<PlayerHealth>();
        var guard = new GameObject("Gate guard").AddComponent<Villager>();
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        PlayerHealth previous = PlayerHealth.Instance;
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        var reset = typeof(CastleMarket).GetMethod("ResetMarket", statics);
        var tick = typeof(Villager).GetMethod("TickGuardDuty", Private);
        try
        {
            reset.Invoke(null, null);
            PlayerHealth.Instance = player;
            var origin = new Vector3(4000, 200, 4000);
            castle.transform.position = origin + Vector3.back * 18;
            var gate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            gate.name = "Gate_2x4";
            gate.transform.SetParent(castle.transform);
            gate.transform.position = origin + Vector3.back * 12 + Vector3.up;
            typeof(CastleMarket).GetMethod("InstallGates", statics).Invoke(null, new object[] { castle.transform });
            guard.role = Villager.Role.Guard;
            guard.transform.position = origin;
            player.transform.position = origin + Vector3.forward * 8 + Vector3.up;
            player.gameObject.AddComponent<CharacterController>();
            floor.transform.position = origin + Vector3.down * 0.5f;
            floor.transform.localScale = new Vector3(40, 1, 40);
            wall.transform.position = origin + Vector3.forward * 4 + Vector3.up;
            wall.transform.localScale = new Vector3(4, 4, 0.4f);
            Physics.SyncTransforms();
            CastleMarket.ReportKilling();
            tick.Invoke(guard, new object[] { 0.1f });
            Assert.AreEqual(origin, guard.transform.position, "A guard cannot see through a wall.");
            wall.SetActive(false);
            Physics.SyncTransforms();
            tick.Invoke(guard, new object[] { 0.1f });
            Assert.Greater(guard.transform.position.z, origin.z);
            Assert.IsFalse(CastleMarket.InCustody, "Being seen starts a chase.");
            for (int i = 0; i < 60 && !CastleMarket.BeingEscorted; i++)
                tick.Invoke(guard, new object[] { 0.05f });
            Assert.IsTrue(CastleMarket.BeingEscorted);
            Assert.IsNull(castle.transform.GetComponentInChildren<Light>(), "The cell is built at booking.");
            Vector3 caught = player.transform.position;
            typeof(Villager).GetField("holdUntil", Private).SetValue(guard, -1f);
            for (int i = 0; i < 500 && CastleMarket.BeingEscorted; i++)
            {
                var before = player.transform.position;
                tick.Invoke(guard, new object[] { 0.05f });
                if (CastleMarket.BeingEscorted) Assert.Less(Vector3.Distance(before, player.transform.position), 0.25f);
            }
            Assert.IsFalse(CastleMarket.BeingEscorted);
            Assert.IsTrue(CastleMarket.InCustody);
            var post = gate.GetComponent<CastleMarket>();
            typeof(CastleMarket).GetMethod("AdvanceEntry", Private).Invoke(post, new object[] { 1.7f });
            Assert.IsFalse(CastleMarket.Wanted);
            Assert.Greater(caught.z - guard.transform.position.z, 8f);
            typeof(CastleMarket).GetMethod("Release", Private).Invoke(post, null);
            Assert.IsFalse(CastleMarket.InCustody);
        }
        finally
        {
            Object.DestroyImmediate(guard.gameObject); Object.DestroyImmediate(castle);
            Object.DestroyImmediate(player.gameObject); Object.DestroyImmediate(wall); Object.DestroyImmediate(floor);
            PlayerHealth.Instance = previous;
            reset.Invoke(null, null);
        }
    }
}
