using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>A saddler fits purchases directly to the horse at the counter.</summary>
[DisallowMultipleComponent]
public class HorseTackShop : MonoBehaviour
{
    public enum Gear { Saddle, Wraps, Pad }

    [System.Serializable]
    public struct Offer
    {
        public Gear gear;
        public string label;
        public GameObject model;
        public Texture2D icon;
        [Min(1)] public int coins;
        [Min(1f)] public float multiplier;

        public string Benefit
        {
            get
            {
                string stat = gear == Gear.Saddle ? "stamina" : gear == Gear.Wraps ? "speed" : "recovery";
                return "+" + Mathf.RoundToInt((multiplier - 1f) * 100f) + "% " + stat;
            }
        }
    }

    [SerializeField] Offer[] stock = new Offer[0];
    public Texture2D[] Icons { get; private set; }

    void Awake()
    {
        Icons = System.Array.ConvertAll(stock, offer => offer.icon);
        var counter = GetComponent<CastleShop>() ?? gameObject.AddComponent<CastleShop>();
        counter.Setup(CastleShop.Kind.Tack, 3.3f, false);
    }

    public string[] OfferLines()
    {
        var lines = new string[stock.Length];
        var horse = RideableHorse.Mounted;
        for (int i = 0; i < stock.Length; i++)
        {
            Offer offer = stock[i];
            string price = horse != null && horse.Wears(offer.gear) ? "Fitted" : offer.coins + " coins";
            lines[i] = (i + 1) + "  " + offer.label + " · " + offer.Benefit + "   " + price;
        }
        return lines;
    }

    public void HandleKeys(Keyboard keyboard)
    {
        for (int i = 0; i < stock.Length; i++)
        {
            if (!keyboard[(Key)((int)Key.Digit1 + i)].wasPressedThisFrame) continue;
            Buy(i);
            return;
        }
    }

    public void Buy(int index)
    {
        var inventory = Inventory.Instance;
        if (inventory == null || index < 0 || index >= stock.Length) return;
        RideableHorse horse = RideableHorse.Mounted;
        inventory.ShowNotice(horse == null ? "Ride your horse to the saddler for a fitting."
            : horse.FitTack(stock[index], inventory));
    }
}
