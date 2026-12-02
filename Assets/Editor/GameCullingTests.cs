using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

public class GameCullingTests
{
    const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic;
    Camera camera;
    Terrain terrain;
    int originalLevel;

    [SetUp]
    public void SetUp()
    {
        originalLevel = GraphicsQuality.Level;
        var go = new GameObject("CullCamera");
        go.hideFlags = HideFlags.HideAndDontSave;
        camera = go.AddComponent<Camera>();
        camera.fieldOfView = 60f;
        camera.nearClipPlane = 0.3f;
        camera.aspect = 16f / 9f;
        camera.transform.SetPositionAndRotation(Vector3.zero, Quaternion.LookRotation(Vector3.forward));

        TerrainData data = new TerrainData();
        data.hideFlags = HideFlags.HideAndDontSave;
        data.size = new Vector3(64f, 16f, 64f);
        GameObject tile = Terrain.CreateTerrainGameObject(data);
        tile.hideFlags = HideFlags.HideAndDontSave;
        terrain = tile.GetComponent<Terrain>();
    }

    [TearDown]
    public void TearDown()
    {
        typeof(GraphicsQuality).GetField("level", Hidden).SetValue(null, originalLevel);
        if (camera != null)
            Object.DestroyImmediate(camera.gameObject);
        if (terrain != null)
        {
            TerrainData data = terrain.terrainData;
            Object.DestroyImmediate(terrain.gameObject);
            if (data != null)
                Object.DestroyImmediate(data);
        }
    }

    [Test]
    public void QualityPresets_SetCameraFarClipAndTerrainDistances()
    {
        FieldInfo level = typeof(GraphicsQuality).GetField("level", Hidden);
        for (int i = 0; i < GraphicsQuality.Count; i++)
        {
            level.SetValue(null, i);
            GameCulling.ApplyToCamera(camera, minimap: false);
            GameCulling.ApplyToTerrain(terrain);

            Assert.AreEqual(GraphicsQuality.FarClip, camera.farClipPlane, "far clip preset " + i);
            Assert.IsTrue(camera.useOcclusionCulling);
            Assert.AreEqual(GraphicsQuality.TreeDistance, terrain.treeDistance, "tree distance preset " + i);
            Assert.AreEqual(GraphicsQuality.TreeBillboard, terrain.treeBillboardDistance, "billboard preset " + i);
            Assert.AreEqual(GraphicsQuality.DetailDistance, terrain.detailObjectDistance, "detail preset " + i);
            Assert.AreEqual(GraphicsQuality.PixelError, terrain.heightmapPixelError, "pixel error preset " + i);
            Assert.IsFalse(terrain.enableHeightmapLODFrustumCulling);
            Assert.IsTrue(terrain.drawHeightmap);
            Assert.IsTrue(terrain.drawTreesAndFoliage);
        }
    }

    [Test]
    public void ViewDistance_IsMeasuredFromTheDrawingCamera_AndShrinksWhenZoomed()
    {
        Camera before = GameCulling.ViewOverride;
        try
        {
            GameCulling.ViewOverride = camera;
            camera.fieldOfView = 60f;
            Assert.AreEqual(100f, GameCulling.ViewDistance(new Vector3(0f, 0f, 100f)), 0.01f);
            camera.fieldOfView = 90f; // a wide view never hides things sooner
            Assert.AreEqual(100f, GameCulling.ViewDistance(new Vector3(0f, 0f, 100f)), 0.01f);
            camera.fieldOfView = 10f; // a scope keeps far subjects drawn
            Assert.Less(GameCulling.ViewDistance(new Vector3(0f, 0f, 300f)), 170f);
        }
        finally { GameCulling.ViewOverride = before; }
    }

    [Test]
    public void DistanceCulling_HasADeadBandSoNothingBlinksOnTheLine()
    {
        Assert.IsTrue(GameCulling.StaysVisible(false, 169f, 170f));
        Assert.IsFalse(GameCulling.StaysVisible(false, 171f, 170f));
        Assert.IsTrue(GameCulling.StaysVisible(true, 180f, 170f));
        Assert.IsFalse(GameCulling.StaysVisible(true, 190f, 170f));
    }

    [Test]
    public void MinimapCamera_UsesShorterFarClip()
    {
        GameCulling.ApplyToCamera(camera, minimap: true);
        Assert.AreEqual(GameCulling.MinimapCameraFarClip, camera.farClipPlane);
    }

    [Test]
    public void FarClip_HidesAPointPast1100_OnlyOnLowPresets()
    {
        FieldInfo level = typeof(GraphicsQuality).GetField("level", Hidden);
        Bounds far = new Bounds(new Vector3(0f, 0f, 1100f), Vector3.one);
        for (int i = 0; i < GraphicsQuality.Count; i++)
        {
            level.SetValue(null, i);
            GameCulling.ApplyToCamera(camera, minimap: false);
            bool inView = GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera), far);
            Assert.AreEqual(GraphicsQuality.FarClip > 1100f, inView, "preset " + i + " far=" + GraphicsQuality.FarClip);
        }
    }

    [Test]
    public void BehindTheCamera_IsCulledByTheFrustum()
    {
        GameCulling.ApplyToCamera(camera, minimap: false);
        Plane[] planes = GeometryUtility.CalculateFrustumPlanes(camera);
        Assert.IsFalse(HuntVisibility.Outside(planes, new Bounds(new Vector3(0f, 0f, 20f), Vector3.one * 2f)));
        Assert.IsTrue(HuntVisibility.Outside(planes, new Bounds(new Vector3(0f, 0f, -20f), Vector3.one * 2f)));
    }

    [Test]
    public void RoamingProps_UpdateShadowsAtTheCutoffAndIncludeNewTreeRenderers()
    {
        var root = new GameObject("Shadow distance test");
        root.SetActive(false);
        try
        {
            var world = root.AddComponent<OpenWorld>();
            var renderer = root.AddComponent<MeshRenderer>();
            var propType = typeof(OpenWorld).GetNestedType("Prop", BindingFlags.NonPublic);
            var prop = System.Activator.CreateInstance(propType, true);
            propType.GetField("root").SetValue(prop, root);
            var update = typeof(OpenWorld).GetMethod("ApplyPropLod", BindingFlags.NonPublic | BindingFlags.Instance);
            void At(float distance) => update.Invoke(world, new object[] { prop, distance });
            // The cutoff follows the Graphics preset's shadow distance.
            float cutoff = GraphicsQuality.ShadowCutoff;

            At(cutoff);
            Assert.AreEqual(ShadowCastingMode.Off, renderer.shadowCastingMode);
            At(cutoff - 1f);
            Assert.AreEqual(ShadowCastingMode.On, renderer.shadowCastingMode);
            propType.GetField("tree").SetValue(prop, true);
            At(cutoff + 1f);
            var cut = new GameObject("Fresh cut");
            cut.transform.SetParent(root.transform);
            var mark = cut.AddComponent<MeshRenderer>();
            mark.shadowCastingMode = ShadowCastingMode.On;
            At(cutoff + 1f);
            Assert.AreEqual(ShadowCastingMode.Off, mark.shadowCastingMode);
            At(cutoff - 1f);
            Assert.AreEqual(ShadowCastingMode.On, mark.shadowCastingMode);
        }
        finally { Object.DestroyImmediate(root); }
    }
}
