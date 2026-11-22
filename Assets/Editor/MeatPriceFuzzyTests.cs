using NUnit.Framework;

public class MeatPriceFuzzyTests
{
    [Test]
    public void LargerAnimals_NeverReduceAppraisedPrice()
    {
        for (int damage = 0; damage <= 20; damage++)
        {
            float previous = 0f;
            for (int kg = 0; kg <= 350; kg++)
            {
                float value = MeatPriceFuzzy.Multiplier(kg, damage / 20f);
                Assert.GreaterOrEqual(value + 0.00001f, previous);
                previous = value;
            }
        }
    }

    [Test]
    public void MoreMeatDamage_NeverRaisesAppraisedPrice()
    {
        for (int kg = 0; kg <= 350; kg += 5)
        {
            float previous = float.PositiveInfinity;
            for (int damage = 0; damage <= 100; damage++)
            {
                float value = MeatPriceFuzzy.Multiplier(kg, damage / 100f);
                Assert.LessOrEqual(value, previous + 0.00001f);
                Assert.That(value, Is.InRange(0.44999f, 1.80001f));
                previous = value;
            }
        }
    }

    [Test]
    public void MembershipBoundaries_BlendWithoutPriceJumps()
    {
        foreach (float kg in new[] { 10f, 70f, 300f })
            foreach (float damage in new[] { 0f, 0.35f, 0.5f, 0.65f, 1f })
                Assert.AreEqual(MeatPriceFuzzy.Multiplier(kg - 0.001f, damage),
                    MeatPriceFuzzy.Multiplier(kg + 0.001f, damage), 0.0001f);

        foreach (float kg in new[] { 2f, 40f, 70f, 180f, 320f })
            Assert.AreEqual(MeatPriceFuzzy.Multiplier(kg, 0.49999f),
                MeatPriceFuzzy.Multiplier(kg, 0.50001f), 0.0001f);
    }

    [Test]
    public void RuleCenters_ReturnTheirConfiguredConsequents()
    {
        Assert.AreEqual(0.9f, MeatPriceFuzzy.Multiplier(10f, 0f), 0.00001f);
        Assert.AreEqual(0.7f, MeatPriceFuzzy.Multiplier(10f, 0.5f), 0.00001f);
        Assert.AreEqual(0.45f, MeatPriceFuzzy.Multiplier(10f, 1f), 0.00001f);
        Assert.AreEqual(1.3f, MeatPriceFuzzy.Multiplier(70f, 0f), 0.00001f);
        Assert.AreEqual(1f, MeatPriceFuzzy.Multiplier(70f, 0.5f), 0.00001f);
        Assert.AreEqual(0.65f, MeatPriceFuzzy.Multiplier(70f, 1f), 0.00001f);
        Assert.AreEqual(1.8f, MeatPriceFuzzy.Multiplier(300f, 0f), 0.00001f);
        Assert.AreEqual(1.4f, MeatPriceFuzzy.Multiplier(300f, 0.5f), 0.00001f);
        Assert.AreEqual(0.9f, MeatPriceFuzzy.Multiplier(300f, 1f), 0.00001f);
    }

    [Test]
    public void ShotLocations_DistinguishCleanAndDamagedMeat()
    {
        Assert.Greater(MeatPriceFuzzy.DamageFor("Body"), MeatPriceFuzzy.DamageFor("Legs"));
        Assert.Greater(MeatPriceFuzzy.DamageFor("Legs"), MeatPriceFuzzy.DamageFor("Chest"));
        Assert.Greater(MeatPriceFuzzy.DamageFor("Chest"), MeatPriceFuzzy.DamageFor("Head"));
        Assert.Greater(MeatPriceFuzzy.Price(new MeatSource(300f, "Head"), false),
            MeatPriceFuzzy.Price(new MeatSource(300f, "Chest"), false));
        Assert.Greater(MeatPriceFuzzy.Price(new MeatSource(300f, "Chest"), false),
            MeatPriceFuzzy.Price(new MeatSource(300f, "Legs"), false));
        Assert.Greater(MeatPriceFuzzy.Price(new MeatSource(300f, "Legs"), false),
            MeatPriceFuzzy.Price(new MeatSource(300f, "Body"), false));
    }

    [Test]
    public void UnknownSource_UsesExistingRawAndCookedBasePrices()
    {
        Assert.AreEqual(4, MeatPriceFuzzy.Price(default, false));
        Assert.AreEqual(7, MeatPriceFuzzy.Price(default, true));
        Assert.AreEqual(4, MeatPriceFuzzy.Price(new MeatSource(float.NaN, "Head"), false));
        Assert.AreEqual(7, MeatPriceFuzzy.Price(new MeatSource(float.PositiveInfinity, "Head"), true));
    }

    [Test]
    public void Cooking_PreservesAppraisalAndRaisesBaseValue()
    {
        foreach (float kg in new[] { 2f, 70f, 300f })
            foreach (string place in new[] { "Head", "Chest", "Legs", "Body" })
            {
                MeatSource source = new MeatSource(kg, place);
                Assert.Greater(MeatPriceFuzzy.Price(source, true), MeatPriceFuzzy.Price(source, false));
            }
    }

    [Test]
    public void InvalidInputs_RemainFiniteAndWithinRuleBounds()
    {
        foreach (float kg in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -500f, float.MaxValue })
            foreach (float damage in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -500f, float.MaxValue })
            {
                float value = MeatPriceFuzzy.Multiplier(kg, damage);
                Assert.IsFalse(float.IsNaN(value));
                Assert.IsFalse(float.IsInfinity(value));
                Assert.That(value, Is.InRange(0.44999f, 1.80001f));
            }
        Assert.AreEqual(MeatPriceFuzzy.Multiplier(0f, 1f), MeatPriceFuzzy.Multiplier(float.NaN, float.NaN));
        Assert.AreEqual(MeatPriceFuzzy.Multiplier(300f, 1f), MeatPriceFuzzy.Multiplier(float.PositiveInfinity, float.PositiveInfinity));
    }

    [Test]
    public void SourceEquality_PreservesSizeAndShotWhileCanonicalizingUnknownData()
    {
        Assert.AreEqual(new MeatSource(70f, "Head"), new MeatSource(70f, "head"));
        Assert.AreEqual(new MeatSource(70f, null), new MeatSource(70f, "Body"));
        Assert.AreEqual(new MeatSource(70f, "Head").GetHashCode(), new MeatSource(70f, "head").GetHashCode());
        Assert.AreNotEqual(new MeatSource(70f, "Head"), new MeatSource(70f, "Body"));
        Assert.AreNotEqual(new MeatSource(70f, "Head"), new MeatSource(80f, "Head"));
        Assert.AreEqual(default(MeatSource), new MeatSource(float.NaN, "Head"));
        Assert.IsFalse(new MeatSource(-1f, "Head").IsKnown);
        Assert.IsTrue(new MeatSource(70f, "Head").IsKnown);
    }
}
