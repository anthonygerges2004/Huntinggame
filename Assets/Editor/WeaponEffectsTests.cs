using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using System.Reflection;

public class WeaponEffectsTests
{
    [Test]
    public void RepeatedShotsReuseOneEffectAndLeaveSmokeAtTheOriginalPosition()
    {
        var owner = new GameObject("Shot presentation test");
        try
        {
            var effect = owner.AddComponent<MuzzleEffect>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            if (typeof(MuzzleEffect).GetField("pulse", flags).GetValue(effect) == null)
                typeof(MuzzleEffect).GetMethod("Awake", flags).Invoke(effect, null);
            var particles = owner.GetComponent<ParticleSystem>();
            var light = owner.GetComponent<Light>();
            Vector3 first = new Vector3(6f, 2f, 1f);
            effect.Play(first, Vector3.forward);
            effect.Play(first + Vector3.right * 4f, Vector3.forward);
            Assert.IsTrue(light.enabled);
            Assert.AreEqual(LightShadows.None, light.shadows);
            Assert.AreEqual(1, owner.GetComponentsInChildren<Light>().Length);
            Assert.AreEqual(ParticleSystemSimulationSpace.World, particles.main.simulationSpace);
            var emitted = new ParticleSystem.Particle[particles.main.maxParticles];
            int count = particles.GetParticles(emitted);
            Assert.AreEqual(10, count);
            Assert.AreEqual(first, emitted[0].position);
            Assert.AreEqual(first + Vector3.right * 4f, emitted[count - 1].position);
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [Test]
    public void RightMouseRaisesAndLowersTheViewModelDuringShotRecovery()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var previousMouse = Mouse.current;
        var mouse = InputSystem.AddDevice<Mouse>();
        GameObject root = new GameObject("Aim input test");
        root.SetActive(false);
        var gun = root.AddComponent<PlayerShotgun>();
        var type = typeof(PlayerShotgun);
        var update = type.GetMethod("Update", flags);
        var tick = type.GetMethod("TickAction", flags);
        var held = type.GetField("aimHeld", flags);
        var mount = type.GetField("mount", flags);
        var present = type.GetProperty("GunPresent");
        float previousPresent = PlayerShotgun.GunPresent;
        float previousKick = PlayerShotgun.ViewKick, previousRoll = PlayerShotgun.ViewRoll;
        try
        {
            type.GetField("equipped", flags).SetValue(gun, true);
            present.SetValue(null, 1f);
            InputState.Change(mouse, new MouseState().WithButton(MouseButton.Right));
            mouse.MakeCurrent();
            update.Invoke(gun, null);
            Assert.IsTrue((bool)held.GetValue(gun));
            tick.Invoke(gun, new object[] { 0.5f });
            Assert.AreEqual(1f, (float)mount.GetValue(gun));

            type.GetField("fireTime", flags).SetValue(gun, 0.04f);
            InputState.Change(mouse, new MouseState());
            update.Invoke(gun, null);
            Assert.IsFalse((bool)held.GetValue(gun));
            tick.Invoke(gun, new object[] { 0.06f });
            Assert.Less((float)mount.GetValue(gun), 1f);
            tick.Invoke(gun, new object[] { 0.4f });
            Assert.AreEqual(0f, (float)mount.GetValue(gun));
        }
        finally
        {
            present.SetValue(null, previousPresent);
            type.GetProperty("ViewKick").SetValue(null, previousKick);
            type.GetProperty("ViewRoll").SetValue(null, previousRoll);
            Object.DestroyImmediate(root);
            InputSystem.RemoveDevice(mouse);
            previousMouse?.MakeCurrent();
        }
    }

    [Test]
    public void ReloadContactsMatchTheNumberOfRoundsAndReleaseTheSupportHandAtBothEnds()
    {
        Assert.AreEqual(0f, GunReloadVisual.HandReach01(0f));
        Assert.AreEqual(1f, GunReloadVisual.HandReach01(0.5f));
        Assert.AreEqual(0f, GunReloadVisual.HandReach01(1f));
        foreach (HuntWeapon weapon in new[] { HuntWeapon.Shotgun, HuntWeapon.Sniper })
        {
            Assert.AreEqual(0, GunReloadVisual.SeatedCount(weapon, 0.1f, 3));
            Assert.AreEqual(1, GunReloadVisual.SeatedCount(weapon, 0.40f, 3));
            Assert.AreEqual(2, GunReloadVisual.SeatedCount(weapon, 0.65f, 3));
            Assert.AreEqual(3, GunReloadVisual.SeatedCount(weapon, 1f, 3));
        }
        foreach (HuntWeapon weapon in new[] { HuntWeapon.Rifle, HuntWeapon.SMG, HuntWeapon.Pistol })
        {
            Assert.AreEqual(0, GunReloadVisual.SeatedCount(weapon, 0.50f, 6));
            Assert.AreEqual(1, GunReloadVisual.SeatedCount(weapon, 1f, 6));
        }
    }

    [TestCase(0f, 0f)]
    [TestCase(0.16f, 0f)]
    [TestCase(0.45f, 1f)]
    [TestCase(0.8f, 0f)]
    [TestCase(1f, 0f)]
    public void MagazineLeavesAndReturnsToItsSeat(float time, float expected)
    {
        Assert.AreEqual(expected, GunReloadVisual.Removal01(time), 0.001f);
    }

    [Test]
    public void ReloadPoseStartsAndEndsNeutral()
    {
        Assert.AreEqual(0f, PlayerShotgun.ReloadPose01(0f));
        Assert.AreEqual(0f, PlayerShotgun.ReloadPose01(1f));
        Assert.AreEqual(1f, PlayerShotgun.ReloadPose01(0.5f));
    }

    [Test]
    public void WaterPlaneFindsFastCrossingAndRejectsParallelOrMissedSegments()
    {
        Assert.IsTrue(WaterBodies.SegmentPlane(Vector3.up * 5f, Vector3.down * 5f, Vector3.zero, Vector3.up, out float t));
        Assert.AreEqual(0.5f, t, 0.0001f);
        Assert.IsFalse(WaterBodies.SegmentPlane(Vector3.up, Vector3.up + Vector3.right, Vector3.zero, Vector3.up, out _));
        Assert.IsFalse(WaterBodies.SegmentPlane(Vector3.up * 5f, Vector3.up * 2f, Vector3.zero, Vector3.up, out _));
    }

    [Test]
    public void LakeWithoutColliderStillReceivesBulletHit()
    {
        GameObject lake = new GameObject("Bullet lake test");
        try
        {
            lake.transform.position = new Vector3(100000f, 0f, 100000f);
            lake.transform.localScale = new Vector3(20f, 1f, 20f);
            lake.AddComponent<LakeWater>();
            Vector3 center = lake.transform.position;
            Assert.IsTrue(WaterBodies.SegmentSurface(center + Vector3.up * 5f, center - Vector3.up * 5f, out Vector3 hit, out _));
            Assert.AreEqual(1f, hit.y, 0.001f);
            Assert.IsFalse(WaterBodies.SegmentSurface(center + Vector3.right * 20f + Vector3.up * 5f,
                center + Vector3.right * 20f - Vector3.up * 5f, out _, out _));
        }
        finally { Object.DestroyImmediate(lake); }
    }

    [Test]
    public void SlopedRiverHitMatchesItsSampledHeight()
    {
        GameObject root = new GameObject("Bullet river test");
        try
        {
            RiverWater river = root.AddComponent<RiverWater>();
            river.points = new[] { new Vector3(200000f, 2f, 200000f), new Vector3(200010f, 4f, 200000f) };
            river.halfWidth = 3f;
            Vector3 p = new Vector3(200005f, 3f, 200000f);
            Assert.IsTrue(WaterBodies.SegmentSurface(p + Vector3.up * 5f, p - Vector3.up * 5f, out Vector3 hit, out _));
            Assert.AreEqual(3f, hit.y, 0.001f);
        }
        finally { Object.DestroyImmediate(root); }
    }
}
