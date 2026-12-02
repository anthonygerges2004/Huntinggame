using System;
using UnityEngine;

/// <summary>The animal's size and shot location, kept with its meat through cooking and trading.</summary>
[Serializable]
public struct MeatSource : IEquatable<MeatSource>
{
    public float weightKg;
    public string shotPlace;

    /// <summary>
    /// Records an animal's weight and where it was shot. Unknown shot places count as a body shot.
    /// </summary>
    public MeatSource(float weightKg, string shotPlace)
    {
        this.weightKg = weightKg;
        this.shotPlace = CanonicalShotPlace(shotPlace);
    }

    /// <summary>
    /// True if the weight is a real positive number (meat from older saves may not have one).
    /// </summary>
    public bool IsKnown => weightKg > 0f && !float.IsNaN(weightKg) && !float.IsInfinity(weightKg);

    // Unrecognized shot labels use the conservative body-shot appraisal.
    internal static string CanonicalShotPlace(string place)
    {
        if (string.Equals(place, "Head", StringComparison.OrdinalIgnoreCase)) return "Head";
        if (string.Equals(place, "Chest", StringComparison.OrdinalIgnoreCase)) return "Chest";
        if (string.Equals(place, "Legs", StringComparison.OrdinalIgnoreCase)) return "Legs";
        return "Body";
    }

    /// <summary>
    /// Two sources are equal when both weight and shot place match, or when both are unknown.
    /// </summary>
    public bool Equals(MeatSource other)
    {
        if (!IsKnown || !other.IsKnown)
            return !IsKnown && !other.IsKnown;
        return weightKg.Equals(other.weightKg) && CanonicalShotPlace(shotPlace) == CanonicalShotPlace(other.shotPlace);
    }

    public override bool Equals(object obj) => obj is MeatSource other && Equals(other);

    public override int GetHashCode()
    {
        if (!IsKnown) return 0;
        unchecked { return (weightKg.GetHashCode() * 397) ^ CanonicalShotPlace(shotPlace).GetHashCode(); }
    }
}

/// <summary>
/// Nine-rule zero-order Sugeno appraisal. Product AND combines animal size (small, medium,
/// large) and meat damage (clean, moderate, damaged); weighted-average defuzzification
/// produces a price multiplier. These are game balance rules, not learned market prices.
/// </summary>
public static class MeatPriceFuzzy
{
    public const int RawBasePrice = 4;
    public const int CookedBasePrice = 7;

    /// <summary>
    /// Coin price of one piece of meat, raw or cooked, from the animal's size and the damage done by the
    /// shot.
    /// </summary>
    public static int Price(MeatSource source, bool cooked)
    {
        int basePrice = cooked ? CookedBasePrice : RawBasePrice;
        if (!source.IsKnown)
            return basePrice;
        return Mathf.Max(1, Mathf.RoundToInt(basePrice * Multiplier(source.weightKg, DamageFor(source.shotPlace))));
    }

    /// <summary>Head preserves meat best; chest, legs and body progressively reduce its value.</summary>
    public static float DamageFor(string shotPlace)
    {
        switch (MeatSource.CanonicalShotPlace(shotPlace))
        {
            case "Head": return 0f;
            case "Chest": return 0.35f;
            case "Legs": return 0.65f;
            default: return 1f;
        }
    }

    /// <summary>
    /// The fuzzy price multiplier (about 0.45 to 1.8) for an animal's weight and meat damage (0 clean to 1
    /// badly damaged).
    /// </summary>
    public static float Multiplier(float weightKg, float damage01)
    {
        // Saturating shoulders cover the whole input range, including invalid tool/save data.
        if (float.IsNaN(weightKg)) weightKg = 0f;
        weightKg = Mathf.Clamp(weightKg, 0f, 300f);
        if (float.IsNaN(damage01)) damage01 = 1f;
        damage01 = Mathf.Clamp01(damage01);

        float small = 1f - Mathf.Clamp01((weightKg - 10f) / 60f);
        float large = Mathf.Clamp01((weightKg - 70f) / 230f);
        float medium = Mathf.Clamp01((weightKg - 10f) / 60f) - large;

        float clean = 1f - Mathf.Clamp01(damage01 * 2f);
        float damaged = Mathf.Clamp01((damage01 - 0.5f) * 2f);
        float moderate = 1f - clean - damaged;

        float weighted = 0f, weights = 0f;
        AddRule(small * clean, 0.9f, ref weighted, ref weights);
        AddRule(small * moderate, 0.7f, ref weighted, ref weights);
        AddRule(small * damaged, 0.45f, ref weighted, ref weights);
        AddRule(medium * clean, 1.3f, ref weighted, ref weights);
        AddRule(medium * moderate, 1f, ref weighted, ref weights);
        AddRule(medium * damaged, 0.65f, ref weighted, ref weights);
        AddRule(large * clean, 1.8f, ref weighted, ref weights);
        AddRule(large * moderate, 1.4f, ref weighted, ref weights);
        AddRule(large * damaged, 0.9f, ref weighted, ref weights);
        return weights > 0f ? weighted / weights : 1f;
    }

    static void AddRule(float activation, float consequent, ref float weighted, ref float weights)
    {
        weighted += activation * consequent;
        weights += activation;
    }
}
