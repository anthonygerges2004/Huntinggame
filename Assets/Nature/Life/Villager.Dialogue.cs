using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

// What villagers say: their greeting, answers to what the player types, suggested questions, and the
// short exchanges two villagers have when they pass each other.
public partial class Villager
{
    static readonly string[] Names =
    {
        "Mara", "Tomas", "Elin", "Bram", "Ines", "Oskar", "Liese", "Aldo", "Nora", "Pavel", "Greta", "Ivo",
        "Sanne", "Hugo", "Wren", "Edda", "Felix", "Runa", "Matteo", "Yara", "Otto", "Kaia", "Lukas", "Saoirse"
    };

    public bool IsWatch => role == Role.Guard || role == Role.Patrol;
    /// <summary>The name shown over the villager and on the conversation card.</summary>
    public string SpeakerName
    {
        get
        {
            if (IsWatch) return "Castle guard";
            if (role == Role.Shopkeeper) return gameObject.name;
            if (occupation >= 0) return FirstName + "  ·  " + Profession;
            if (role == Role.Fisher || role == Role.Traveler) return FirstName + "  ·  " + role;
            // Story characters such as the hermit live outside any settlement and keep their own name.
            return settlement != null ? FirstName : gameObject.name;
        }
    }

    string firstName;
    /// <summary>A first name picked from the villager's spawn, so it stays the same every session.</summary>
    public string FirstName
    {
        get
        {
            if (firstName == null)
            {
                int hash = 17;
                unchecked
                {
                    foreach (char c in gameObject.name) hash = hash * 31 + c;
                    hash = hash * 31 + Mathf.RoundToInt(transform.position.x * 10f);
                    hash = hash * 31 + Mathf.RoundToInt(transform.position.z * 10f);
                }
                firstName = Names[(hash & 0x7fffffff) % Names.Length];
            }
            return firstName;
        }
    }

    /// <summary>True after the villager has said goodbye; the conversation card closes shortly after.</summary>
    public bool Farewell { get; private set; }
    Transform referral;
    string referralName;
    bool metPlayer;
    int newsIndex;

    static bool IsMorning => DayNightCycle.Instance == null || DayNightCycle.Instance.TimeOfDay01 < 0.1f || DayNightCycle.Instance.TimeOfDay01 >= 0.7f;
    static bool NearDusk => DayNightCycle.Instance != null && DayNightCycle.Instance.TimeOfDay01 > 0.42f && DayNightCycle.Instance.TimeOfDay01 < 0.5f;
    static string Hello => IsMorning ? "Good morning" : NearDusk ? "Good evening" : "Good day";

    public string Greet()
    {
        referral = null;
        Farewell = false;
        bool night = DayNightCycle.Instance != null && DayNightCycle.Instance.IsNight;
        string clip = IsWatch ? (night ? "GuardNight" : "GuardDay") : role.ToString();
        if (role != Role.Shopkeeper || CastleShop.FreeMarket)
        {
            if (voice == null) voice = gameObject.AddComponent<AudioSource>();
            voice.spatialBlend = 1f;
            voice.minDistance = 3f;
            voice.clip = Resources.Load<AudioClip>("VillagerVoices/" + clip);
            if (voice.clip != null) voice.Play();
        }
        bool again = metPlayer;
        metPlayer = true;
        if (IsWatch)
        {
            if (CastleMarket.Wanted) return "Keep your hands where I can see them.";
            return night ? "The gate stays shut until dawn." : again ? "Back again? Stay out of trouble." : "Welcome. We close the gate at dusk.";
        }
        if (role == Role.Fisher) return again ? "Still here? Pull up a crate and watch the float." : Hello + ". I'm " + FirstName + ". Quiet now, the fish can hear you.";
        if (role == Role.Traveler) return again ? "We meet again on the road." : Hello + ". I'm " + FirstName + ". I've been walking since first light.";
        if (role == Role.Shopkeeper) return CastleShop.FreeMarket ? "Take a look. Everything is free today." : again ? "Welcome back. What can I get you?" : "Welcome. What are you looking for?";
        if (occupation >= 0)
        {
            if (again) return "Back again, hunter? " + WorkSmallTalk();
            return Hello + ". I'm " + FirstName + ", the " + Profession.ToLowerInvariant() + ". " + WorkSmallTalk();
        }
        return again ? "Hello again, hunter." : Hello + ". I'm " + FirstName + ". Have you been to the market?";
    }

    string WorkSmallTalk()
    {
        if (occupation == WaterCarrier) return "The households need water, so I keep moving.";
        switch (workStage)
        {
            case WorkStage.Working: return Tasks[occupation] + " keeps my hands busy.";
            case WorkStage.Selling: return "Fresh " + Product + " at my stand, if you know anyone buying.";
            case WorkStage.GoingToMarket: return "I'm taking " + Product + " to market.";
            default: return "I'm on my way to work.";
        }
    }

    public void StopGreeting() { if (voice != null) voice.Stop(); }

    /// <summary>Questions the conversation card offers as one-click buttons, suited to this villager.</summary>
    public string[] Topics()
    {
        if (IsWatch) return new[] { "When does the gate close?", "Am I wanted?", "How does bail work?", "Any news?" };
        if (role == Role.Shopkeeper) return new[] { "What do you sell?", "Any news?", "Where is the tanner?", "What's your name?" };
        if (role == Role.Fisher) return new[] { "How do I fish?", "Any news?", "Where is the castle market?", "What's your name?" };
        if (role == Role.Traveler) return new[] { "Where are you going?", "Any news?", "Where is the castle market?", "Where can I hunt?" };
        if (occupation >= 0) return new[] { "What do you do?", "How is business?", "Any news?", "Where is the tanner?" };
        return new[] { "Who are you?", "Any news?", "Where is the castle market?", "Where can I hunt?" };
    }

    /// <summary>The villager's answer to a typed line, matched by whole words and question intent.</summary>
    public string ReplyTo(string line) => Answer(line).Trim();

    string Answer(string line)
    {
        Farewell = false;
        // Match complete words and question intent. A mention of a fish is not always a fishing question.
        string phrase = Regex.Replace((line ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();
        var words = new HashSet<string>(phrase.Split(' '));
        bool Has(params string[] choices) => words.Overlaps(choices);
        bool Says(params string[] parts) { foreach (string part in parts) if (phrase.Contains(part)) return true; return false; }
        bool question = Has("what", "where", "when", "why", "how", "who", "which", "can", "do", "does", "is", "are");
        bool direction = Has("where", "directions", "find", "reach", "locate", "nearest", "way");
        bool technique = Has("tips", "advice", "teach") || Says("how do", "how can", "how to", "how should");
        bool fishing = Has("fish", "fishing", "bite", "float", "rod", "bait");
        bool gate = Has("gate", "gates", "checkpoint");
        bool jail = Has("jail", "prison", "dungeon", "bail", "arrest", "arrested", "sentence");
        CastleShop myShop = role == Role.Shopkeeper ? CastleShop.ForKeeper(this) : null;

        if (phrase.Length == 0) return "Pardon?";
        if (Has("bye", "goodbye", "farewell") || phrase == "see you" || phrase == "see you later" || phrase == "later")
        {
            Farewell = true;
            return IsWatch ? "Move along, then." : NearDusk ? "Get inside before dark, hunter." : "Safe travels, hunter.";
        }
        if (!question && words.Count <= 3 && Has("hello", "hi", "hey", "greetings", "morning", "evening", "howdy"))
            return Hello + ", hunter. What would you like to know?";
        if (Has("thanks", "thank", "cheers"))
            return IsWatch ? "Just doing my duty." : "You're welcome. Come by any time.";
        if (Says("how are you", "how is it going", "how s it going", "how are things", "you ok", "you alright"))
        {
            if (health < 3) return "I've been hurt. I could use some peace.";
            if (IsWatch) return "Keeping watch. It's good to see a familiar face.";
            if (occupation >= 0) return (sales > 3 ? "Busy, and business is good. " : "Well enough. ") + WorkSmallTalk();
            return "I'm doing well, thank you.";
        }
        if (phrase == "help" || Says("can i ask", "can you help", "what can i ask", "what should i ask"))
            return IsWatch ? "I can explain the gate hours, the checkpoint, and bail." :
                role == Role.Fisher ? "I can help you get started fishing, or tell you the local news." :
                "Ask me about my work, the news, hunting, or the way to the market and the tanner.";
        if (phrase == "where is that" || phrase == "where are they" || phrase == "where is it" || phrase == "which way" || phrase == "where")
            return referral != null ? Directions(referralName, referral.position) : "Which place or person do you mean?";
        if (phrase == "am i wanted" || phrase == "why am i wanted" || Says("why are you chasing me", "is there a warrant"))
            return !IsWatch ? "The watch keeps those records. Ask a guard." :
                CastleMarket.Wanted ? "The watch has orders to arrest you for killing a villager." : "There is no warrant for you.";
        if (phrase == "where are we" || phrase == "where am i")
            return settlement != null ? "This is " + settlement.title + "." : "I can point out a landmark if you tell me which one.";

        if (Says("your name", "who are you", "what are you called", "what do they call you"))
        {
            if (IsWatch) return "A guard of the castle watch. On duty, that's all the name I need.";
            if (role == Role.Shopkeeper) return "I keep this stall. Folk just call me the " + gameObject.name.ToLowerInvariant() + ".";
            if (occupation >= 0) return "I'm " + FirstName + ", the " + Profession.ToLowerInvariant() + " of " + SettlementName + ".";
            if (role == Role.Fisher) return "I'm " + FirstName + ". I've fished this water for years.";
            if (role == Role.Traveler) return "I'm " + FirstName + ". I carry news and letters between the settlements.";
            return "I'm " + FirstName + ". I live in " + SettlementName + ".";
        }
        if (Says("your job", "what do you do", "you do for", "your work", "your trade", "what are you doing", "doing now", "are you busy"))
        {
            if (occupation >= 0)
            {
                if (occupation == WaterCarrier) return "I draw water at the square and carry it to every door. " + WorkSmallTalk();
                return "I'm the " + Profession.ToLowerInvariant() + ". I make " + Product + " for my market stand. Right now I'm " + WorkAction().ToLowerInvariant() + ".";
            }
            if (IsWatch) return "I keep watch at the castle and bring wanted people to the checkpoint.";
            if (role == Role.Shopkeeper) return "I run this stall. Ask me what I sell.";
            if (role == Role.Fisher) return "I fish from the jetty. " + FisherAction() + ", as you can see. " + fishCaught + " so far today.";
            return role == Role.Traveler ? "I travel the roads between settlements, carrying news." : "I live around here.";
        }
        if (Says("you going", "you headed", "you heading", "where to"))
        {
            if (role == Role.Traveler) return "On along the road to the next settlement. The roads are safer by day.";
            if (occupation >= 0) return WorkSmallTalk();
            return "Nowhere in a hurry.";
        }
        if (Has("business", "earn", "earned", "earnings", "money", "coins", "profit", "sales"))
        {
            if (occupation == WaterCarrier)
                return sales == 0 ? "No deliveries yet today." : sales + (sales == 1 ? " delivery" : " deliveries") + " today. The households pay a coin each.";
            if (occupation >= 0)
                return sales == 0 ? "No sales yet today. Folk will come round." :
                    "I've made " + sales + (sales == 1 ? " sale" : " sales") + " today, " + earnings + " coins in all. " + (sales > 3 ? "A good day." : "Steady.");
            if (role == Role.Fisher) return "I trade my catch for bread. " + fishCaught + " fish today.";
            return "Ask the tradesfolk. I keep my coins in my boot.";
        }
        if (Has("news", "gossip", "rumour", "rumor", "rumours", "rumors", "happening", "heard", "new"))
            return News();
        if (Has("time", "day") && Says("what time", "what day", "which day") && DayNightCycle.Instance != null)
            return "It's " + DayNightCycle.Instance.TimeLabel().ToLowerInvariant() + ", day " + DayNightCycle.Instance.Day + ".";
        if (Has("weather", "rain", "raining", "fog", "foggy", "sunny", "storm", "cloudy"))
            return WeatherTalk();

        bool fishingPlace = direction && Has("fish", "fishing", "fisher", "fisherman", "jetty") && !Has("sell", "buy", "price", "market");
        if (fishingPlace || (fishing && technique && !Has("cost", "sell", "buy", "cook", "many", "old")))
        {
            if (role != Role.Fisher)
            {
                Villager fisher = NearbyExpert(Role.Fisher);
                if (fisher != null)
                {
                    referral = fisher.transform;
                    referralName = fisher.FirstName + " the fisher";
                    return "Fishing is " + fisher.FirstName + "'s trade. " + Directions(referralName, referral.position);
                }
                return "I don't know much about fishing. Ask a fisher by the water.";
            }
            if (direction) return "I fish right here, off the jetty.";
            return "Cast past the reeds and watch the float. When it dips, wait a heartbeat, then strike and reel steady. Don't yank, or the line snaps.";
        }
        if (gate && Has("open", "opens", "shut", "close", "closes", "closed", "enter", "hours"))
        {
            if (!IsWatch && role != Role.Traveler) return "Ask a guard about the gate hours. I know they shut it at dusk.";
            if (DayNightCycle.Instance != null && !Has("when", "hours", "time"))
                return DayNightCycle.Instance.IsNight ? "The gate is shut for the night. Come back at dawn." :
                    "The gate is open now. We close it at dusk.";
            return "The gates close at dusk and open again at dawn.";
        }
        if (jail && !direction && Has("bail", "pay", "release", "released", "leave", "sentence", "escape", "out", "work"))
            return IsWatch ? "At booking, bail starts at 30 coins. You can negotiate or serve the night until dawn." :
                "I don't know the terms. The castle watch handles that.";

        if ((Says("you sell", "for sale", "what can i buy", "you have") || Has("buy", "price", "cost", "stock")) && myShop != null)
        {
            switch (myShop.ShopKind)
            {
                case CastleShop.Kind.Tanner: return "Bring me carcasses to skin or pelts to sell.";
                case CastleShop.Kind.Butchery: return "Bring me raw meat to cook.";
                case CastleShop.Kind.Wood: return "I sell timber here.";
                case CastleShop.Kind.Meat: return "I sell meat here.";
                case CastleShop.Kind.Clothes: return "I sell clothes here.";
                case CastleShop.Kind.Tack: return "Bring your horse here for a saddle, pad, or leg wraps.";
                case CastleShop.Kind.Guns: return "I sell hunting equipment and ammunition here.";
            }
        }
        if (role == Role.Shopkeeper && Says("you sell", "for sale", "what can i buy"))
            return "Have a look at the counter. Everything for sale is laid out there.";
        if (occupation >= 0 && (Says("you sell", "you make", "for sale", "what can i buy", "your goods") || Has("buy", "price", "cost", "stock")))
        {
            if (occupation == WaterCarrier) return "Water's free for the households here. I just carry it.";
            return "I sell " + Product + " to the neighbours, " + UnitPrice[occupation] + (UnitPrice[occupation] == 1 ? " coin" : " coins") +
                   " a piece. For hunting gear, the castle market is the place. " +
                   (workStage == WorkStage.Selling ? "I'm at my stand now." : "My next batch is coming along.");
        }

        if (Has("tanner", "butcher", "butchery", "pelt", "pelts", "carcass", "carcasses", "hide", "hides", "skin", "meat"))
        {
            bool butcher = Has("butcher", "butchery", "cook") || (Has("meat") && !Has("pelt", "pelts", "carcass", "tanner"));
            CastleShop.Kind kind = butcher ? CastleShop.Kind.Butchery : CastleShop.Kind.Tanner;
            if (myShop != null && myShop.ShopKind == kind)
                return butcher ? "That's me. Bring the raw meat over the counter." : "That's me. Lay the carcass on the counter and I'll skin it, or sell me your pelts.";
            string advice = butcher ? "The butchery in the castle market cooks raw meat. " :
                "Take whole carcasses and pelts to the tanner in the castle market. Fresh ones pay best. ";
            CastleShop shop = CastleShop.Find(kind);
            if (shop == null) return advice;
            referral = shop.transform;
            referralName = butcher ? "The butchery" : "The tanner";
            return advice + Directions(referralName, shop.transform.position);
        }
        if (Has("hunt", "hunting", "hunter", "hunters", "rowan", "deer", "animals", "animal", "game", "prey", "boar", "wolf", "wolves", "track", "tracks"))
            return HuntingTalk(direction);

        if (direction && (gate || jail || Has("castle", "market", "shops", "shop", "square", "village")))
        {
            if ((gate || jail) && IsWatch && CastleMarket.TryCheckpoint(transform.position, out Vector3 post))
                return Directions("The checkpoint", post);
            if (Has("square", "village") || (Has("market") && !Has("castle") && settlement != null && settlement.title != "Castle courtyard"))
            {
                if (settlement != null) { referralName = "Our square"; return Directions(referralName, settlement.center); }
            }
            if (!jail && CastleMarket.TryGetCenter(out Vector3 castle))
                return Directions("The castle market", castle);
            return "I don't know the way from here. Ask a guard or a traveler.";
        }

        if (IsWatch) return "I don't know the answer to that. Ask me about the gate, the checkpoint, or bail.";
        if (role == Role.Shopkeeper) return "I don't know about that. Ask me what I sell, or where the tanner is.";
        return "I don't know about that. Ask me about my work, the news, hunting, or the way to the market.";
    }

    string SettlementName => settlement != null ? settlement.title.ToLowerInvariant().Replace("castle courtyard", "the castle courtyard") : "these parts";

    string HuntingTalk(bool direction)
    {
        RivalHunter rowan = RivalHunter.Instance;
        string rowanLine = "";
        if (rowan != null)
        {
            referral = rowan.transform;
            referralName = "Rowan";
            rowanLine = rowan.Hauling ? "Rowan is hauling a " + rowan.HaulName + " to the castle right now. " + Directions("Rowan", rowan.transform.position) :
                "Rowan, the wilderness hunter, knows every trail. " + Directions("Rowan", rowan.transform.position);
        }
        if (IsWatch) return "Hunt outside the walls, never near the houses. " + rowanLine;
        if (direction || rowan == null)
            return "Deer and boar keep to the forest past the fields, wolves to the hills. " + rowanLine;
        return "Stay downwind, follow fresh tracks, and take one clean shot. Then haul the carcass to the tanner before it spoils. " + rowanLine;
    }

    string WeatherTalk()
    {
        string label = WorldWeather.Instance != null ? WorldWeather.Instance.Label : "Clear";
        switch (label)
        {
            case "Rain": return "Rain. The deer shelter under the trees, and tracks wash out fast.";
            case "Fog": return "Fog this thick, the wolves come close. Keep your rifle near.";
            case "Overcast": return "Grey skies. Good light for hunting, no glare.";
            default: return IsMorning ? "Clear skies. A fine morning." : "Clear skies. It should hold until dark.";
        }
    }

    string News()
    {
        var items = new List<string>();
        RivalHunter rowan = RivalHunter.Instance;
        if (CastleMarket.Wanted) items.Add("The watch is after a hunter who killed a villager. Everyone's on edge.");
        if (rowan != null && rowan.Hauling) items.Add("Rowan is hauling a " + rowan.HaulName + " to the castle. A fine catch.");
        if (rowan != null && rowan.LastSale != null && Time.time - rowan.LastSaleTime < 600f) items.Add(rowan.LastSale);
        if (VillageReputation.LivestockDefended > 0) items.Add("Folk say you've kept the predators off our animals. We're grateful.");
        if (NearDusk) items.Add("The sun's low. The gate closes at dusk, so don't get caught outside.");
        if (WorldWeather.Instance != null && WorldWeather.Instance.Label != "Clear") items.Add(WeatherTalk());
        Villager busiest = null;
        foreach (Villager npc in speakers)
            if (npc != null && npc != this && npc.occupation >= 0 && npc.settlement == settlement && (busiest == null || npc.earnings > busiest.earnings))
                busiest = npc;
        if (busiest != null && busiest.sales > 0) items.Add(busiest.FirstName + " the " + busiest.Profession.ToLowerInvariant() + " has sold " + busiest.sales + " lots today. Business is good.");
        items.Add("Wolves have been bold near the river lately. Watch yourself out there.");
        items.Add("The traders say a great beast roams the far woods. Nobody's brought it down yet.");
        string news = items[newsIndex % items.Count];
        newsIndex++;
        return news;
    }

    Villager NearbyExpert(Role profession)
    {
        Villager nearest = null;
        float range = 45f;
        foreach (Villager npc in speakers)
        {
            if (npc == null || npc.Down || npc.role != profession) continue;
            float distance = Vector3.Distance(transform.position, npc.transform.position);
            if (distance >= range) continue;
            nearest = npc;
            range = distance;
        }
        return nearest;
    }

    static string Directions(string landmark, Vector3 point)
    {
        Transform player = PlayerView.Body();
        if (player == null) return landmark + " is at the castle.";
        Vector3 offset = Vector3.ProjectOnPlane(point - player.position, Vector3.up);
        if (offset.magnitude < 4f) return landmark + " is right here.";
        float angle = Vector3.SignedAngle(player.forward, offset, Vector3.up);
        string bearing = Mathf.Abs(angle) < 40f ? "ahead of you" : Mathf.Abs(angle) > 140f ? "behind you" :
            angle > 0f ? "to your right" : "to your left";
        return landmark + " is about " + Mathf.RoundToInt(offset.magnitude) + " metres " + bearing + ".";
    }

    // ------------------------------------------------------------------ villagers talking to each other

    Villager chatPartner;
    float chatStart, chatUntil, nextChatCheck, chatCooldownUntil;
    string chatLine;
    bool chatOpener;

    bool CanChat => !Down && !Sleeping && visible && chatPartner == null && GameHUD.ConversationPartner != this &&
                    Time.time >= chatCooldownUntil && Time.time >= hurtUntil &&
                    (role == Role.Wanderer && settlement != null || role == Role.Traveler || role == Role.Patrol) &&
                    !(occupation >= 0 && workStage == WorkStage.Working) && !CastleMarket.IsEscort(this);

    // Two villagers who meet stop, face each other and trade a line each. Returns true while talking.
    bool TickChat(float dt)
    {
        if (chatPartner != null)
        {
            if (Time.time >= chatUntil || chatPartner.Down || chatPartner.Sleeping || !chatPartner.isActiveAndEnabled ||
                chatPartner.chatPartner != this || GameHUD.ConversationPartner == chatPartner)
            {
                EndChat();
                return false;
            }
            Face(chatPartner.transform.position, dt);
            return true;
        }
        if (Time.time < nextChatCheck) return false;
        nextChatCheck = Time.time + 1f + Random.value * 0.6f;
        if (!CanChat || Random.value > 0.45f) return false;
        foreach (Villager other in speakers)
        {
            if (other == null || other == this || !other.CanChat) continue;
            if ((other.transform.position - transform.position).sqrMagnitude > 6.25f) continue;
            StartChat(other, false);
            return true;
        }
        return false;
    }

    void StartChat(Villager other, bool sale)
    {
        float length = sale ? 4.5f : 5.5f + Random.value * 2f;
        chatPartner = other;
        other.chatPartner = this;
        chatStart = other.chatStart = Time.time;
        chatUntil = other.chatUntil = Time.time + length;
        chatOpener = true;
        other.chatOpener = false;
        chatLine = sale ? SaleLine() : OpeningLine(other);
        other.chatLine = sale ? other.BuyerLine(this) : other.AnswerLine(this);
    }

    void EndChat()
    {
        Villager other = chatPartner;
        chatPartner = null;
        chatCooldownUntil = Time.time + 25f + Random.value * 25f;
        if (other != null && other.chatPartner == this) other.EndChat();
    }

    string remarkLine;
    float remarkUntil;

    /// <summary>Shows a short spoken line over the villager, e.g. a shopkeeper answering a customer.</summary>
    public void Remark(string line, float seconds)
    {
        remarkLine = line;
        remarkUntil = Time.time + seconds;
    }

    // The opener speaks during the first half, the other villager answers in the second.
    string CurrentChatLine()
    {
        if (remarkLine != null && Time.time < remarkUntil) return remarkLine;
        if (chatPartner == null || chatLine == null) return null;
        bool firstHalf = Time.time < (chatStart + chatUntil) * 0.5f;
        return firstHalf == chatOpener ? chatLine : null;
    }

    string OpeningLine(Villager other)
    {
        string name = other.FirstName;
        switch (Random.Range(0, 5))
        {
            case 0: return Hello + ", " + name + "!";
            case 1: return occupation >= 0 ? name + "! " + WorkSmallTalk() : "How's the family, " + name + "?";
            case 2:
                RivalHunter rowan = RivalHunter.Instance;
                if (rowan != null && rowan.Hauling) return "Did you see Rowan? Hauling a " + rowan.HaulName + " to the castle!";
                return CastleMarket.Wanted ? "Did you hear? The watch is hunting a killer." : "Heard wolves again last night, " + name + ".";
            case 3: return role == Role.Patrol ? "All quiet, " + name + "?" : WorldWeather.Instance != null && WorldWeather.Instance.Label == "Rain" ? "Wet one today, eh?" : "Lovely day for it, " + name + ".";
            default: return NearDusk ? "Getting dark. Heading home soon?" : "Off somewhere, " + name + "?";
        }
    }

    string AnswerLine(Villager opener)
    {
        if (opener.role == Role.Patrol) return "All quiet, sir.";
        if (occupation >= 0 && Random.value < 0.5f) return "Can't stop long. " + WorkSmallTalk();
        switch (Random.Range(0, 4))
        {
            case 0: return "And to you, " + opener.FirstName + ".";
            case 1: return "Can't complain. You?";
            case 2: return "I'll keep my door barred tonight.";
            default: return NearDusk ? "Soon. Don't want to be caught outside." : "Just to the square and back.";
        }
    }

    string SaleLine() => occupation == 0 ? "A fine table, solid oak. Eight coins." : "Fresh " + Product + "! " + UnitPrice[occupation] + " coins each.";
    string BuyerLine(Villager seller) => Random.value < 0.5f ? "I'll take one, " + seller.FirstName + "." : "Go on then. Here you are.";
}
