using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

public partial class Villager
{
    public bool IsWatch => role == Role.Guard || role == Role.Patrol;
    public string SpeakerName => occupation >= 0 ? Profession : IsWatch ? "Castle guard" :
        role == Role.Shopkeeper ? gameObject.name : role == Role.Wanderer ? "Villager" : role.ToString();
    Transform referral;
    string referralName;

    public string Greet()
    {
        referral = null;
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
        if (IsWatch) return night ? "The gate stays shut until dawn." : "Welcome. We close the gate at dusk.";
        if (role == Role.Fisher) return "Watch the float. Wait for it to go under.";
        if (role == Role.Traveler) return "I've been walking since first light.";
        if (role == Role.Shopkeeper) return CastleShop.FreeMarket ? "Take a look. Everything is free today." : "Welcome. What are you looking for?";
        return "Good to see you. Have you been to the market?";
    }

    public void StopGreeting() { if (voice != null) voice.Stop(); }

    public string ReplyTo(string line)
    {
        // Match complete words and question intent. A mention of a fish is not always a fishing question.
        string phrase = Regex.Replace((line ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();
        var words = new HashSet<string>(phrase.Split(' '));
        bool Has(params string[] choices) => words.Overlaps(choices);
        bool direction = Has("where", "directions", "find", "reach", "locate", "nearest");
        bool technique = Has("tips", "advice", "teach") || phrase.Contains("how do") ||
            phrase.Contains("how can") || phrase.Contains("how to") || phrase.Contains("how should");
        bool fishing = Has("fish", "fishing", "bite", "float", "rod", "bait");
        bool gate = Has("gate", "gates", "checkpoint");
        bool jail = Has("jail", "prison", "dungeon", "bail", "arrest", "arrested", "sentence");
        if (phrase == "hello" || phrase == "hi" || phrase == "hey" || phrase == "good morning")
            return "Hello, hunter. What would you like to know?";
        if (phrase == "thanks" || phrase == "thank you") return "You're welcome.";
        if (phrase == "how are you" || phrase == "how are you doing")
            return health < 3 ? "I've been hurt. I could use some peace." : IsWatch ? "Keeping watch. It's good to see a familiar face." : "I'm doing well, thank you.";
        if (phrase == "help" || phrase == "can i ask a question" || phrase == "can you help" || phrase == "can you help me")
            return IsWatch ? "I can explain the gate hours, the checkpoint, and bail." :
                role == Role.Fisher ? "I can help you get started fishing. What would you like to know?" :
                "You can ask about my work or ask for directions around here.";
        if (phrase == "where is that" || phrase == "where are they" || phrase == "where is it" || phrase == "which way")
            return referral != null ? Directions(referralName, referral.position) : "Which place or person do you mean?";
        if (phrase == "am i wanted" || phrase == "why am i wanted" || phrase.Contains("why are you chasing me"))
            return !IsWatch ? "The watch keeps those records. Ask a guard." :
                CastleMarket.Wanted ? "The watch has orders to arrest you for killing a villager." : "There is no warrant for you.";
        if (phrase == "where are we" || phrase == "where am i")
            return settlement != null ? "This is " + settlement.title + "." : "I can point out a landmark if you tell me which one.";
        if (phrase.Contains("your job") || phrase.Contains("you do for") || phrase == "what do you do" || phrase == "who are you")
        {
            if (occupation >= 0) return "I'm the " + Profession.ToLowerInvariant() + ". I bring " + Product + " to market.";
            if (IsWatch) return "I keep watch at the castle and bring wanted people to the checkpoint.";
            if (role == Role.Shopkeeper) return "I run this stall. Ask me what I sell.";
            if (role == Role.Fisher) return "I fish from the jetty.";
            return role == Role.Traveler ? "I travel the roads between settlements." : "I live around here.";
        }
        if (Has("time", "day") && (phrase.Contains("what time") || phrase.Contains("what day")) && DayNightCycle.Instance != null)
            return "It's " + DayNightCycle.Instance.TimeLabel() + ", day " + DayNightCycle.Instance.Day + ".";
        bool fishingPlace = direction && Has("fish", "fishing", "fisher", "fisherman", "jetty") && !Has("sell", "buy", "price", "market");
        if (fishingPlace || (fishing && technique && !Has("cost", "sell", "buy", "cook", "many", "old")))
        {
            if (role != Role.Fisher)
            {
                Villager fisher = NearbyExpert(Role.Fisher);
                if (fisher != null)
                {
                    referral = fisher.transform;
                    referralName = "The fisher";
                    return "Fishing is the fisher's trade. " + Directions(referralName, referral.position);
                }
                return "I don't know much about fishing. Ask a fisher by the water.";
            }
            if (direction) return "I fish right here, off the jetty.";
            return "Cast into the water and watch the float. Reel in when it goes under.";
        }
        if (gate && Has("open", "opens", "shut", "close", "closes", "closed", "enter"))
        {
            if (!IsWatch && role != Role.Traveler) return "Ask a guard about the gate hours.";
            if (DayNightCycle.Instance != null && !Has("when", "hours", "time"))
                return DayNightCycle.Instance.IsNight ? "The gate is shut for the night. Come back at dawn." :
                    "The gate is open now. We close it at dusk.";
            return "The gates close at dusk and open again at dawn.";
        }
        if (jail && !direction && Has("bail", "pay", "release", "released", "leave", "sentence", "escape", "out"))
            return IsWatch ? "At booking, bail starts at 30 coins. You can negotiate or serve the night until dawn." :
                "I don't know the terms. The castle watch handles that.";
        if (direction && (gate || jail || Has("castle", "market", "shops")))
        {
            if ((gate || jail) && IsWatch && CastleMarket.TryCheckpoint(transform.position, out Vector3 post))
                return Directions("The checkpoint", post);
            if (Has("market") && !Has("castle") && settlement != null)
                return Directions("Our village square", settlement.center);
            if (!gate && !jail && (IsWatch || role == Role.Traveler || role == Role.Shopkeeper) && CastleMarket.TryGetCenter(out Vector3 castle))
                return Directions("The castle market", castle);
            return "I don't know the way from here. Ask a guard or a traveler.";
        }
        if ((phrase.Contains("you sell") || phrase.Contains("for sale") || phrase == "what can i buy") && role == Role.Shopkeeper)
        {
            var stall = CastleShop.ForKeeper(this);
            if (stall != null)
            {
                switch (stall.ShopKind)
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
        }
        if (occupation >= 0 && (phrase.Contains("you make") || phrase.Contains("you sell") || phrase.Contains("your work")))
            return "I bring " + Product + " to the square. " + (workStage == WorkStage.Selling ? "I'm selling there now." : "I'm preparing my next delivery.");
        return "I don't know the answer to that.";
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
}
