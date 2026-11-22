using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public class PlayerCharacterAppearanceTests
{
    GameObject root;
    Material authored;
    Texture2D albedo;

    [SetUp]
    public void SetUp()
    {
        root = new GameObject("CharacterAppearanceTest");
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        Assert.IsNotNull(shader);
        authored = new Material(shader) { name = "Shirt3_Skin1" };
        albedo = new Texture2D(2, 2);
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(root);
        Object.DestroyImmediate(authored);
        Object.DestroyImmediate(albedo);
    }

    MeshRenderer Part(string name, Material material)
    {
        var part = new GameObject(name);
        part.transform.SetParent(root.transform, false);
        var renderer = part.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        return renderer;
    }

    static MaterialPropertyBlock Properties(Renderer renderer)
    {
        var properties = new MaterialPropertyBlock();
        renderer.GetPropertyBlock(properties, 0);
        return properties;
    }

    [Test]
    public void Clothing_PreservesAuthoredColorTexturesAndMetallicResponse()
    {
        Color tint = new Color(0.7f, 0.8f, 0.65f, 1f);
        authored.SetColor("_BaseColor", tint);
        authored.SetTexture("_BaseMap", albedo);
        authored.SetTexture("_BumpMap", albedo);
        authored.SetTexture("_OcclusionMap", albedo);
        authored.SetTexture("_MetallicGlossMap", albedo);
        authored.SetFloat("_Metallic", 0.45f);
        authored.SetFloat("_Smoothness", 0.5f);
        MeshRenderer renderer = Part("Body shirt", authored);

        PlayerCharacterAppearance.Configure(root.transform);

        Assert.AreSame(authored, renderer.sharedMaterial);
        Assert.AreEqual(tint, authored.GetColor("_BaseColor"));
        Assert.AreSame(albedo, authored.GetTexture("_BaseMap"));
        Assert.AreSame(albedo, authored.GetTexture("_BumpMap"));
        Assert.AreSame(albedo, authored.GetTexture("_OcclusionMap"));
        Assert.AreSame(albedo, authored.GetTexture("_MetallicGlossMap"));
        Assert.AreEqual(0.45f, authored.GetFloat("_Metallic"));
        Assert.AreEqual(0.5f, authored.GetFloat("_Smoothness"));
        Assert.AreEqual(0.28f, Properties(renderer).GetFloat("_Smoothness"), 0.001f);
    }

    [Test]
    public void LegacyAlbedoRepair_PreservesItsUvTransformWithoutChangingTheMaterial()
    {
        authored.SetTexture("_BaseMap", null);
        authored.SetTexture("_MainTex", albedo);
        authored.SetTextureScale("_MainTex", new Vector2(2f, 3f));
        authored.SetTextureOffset("_MainTex", new Vector2(0.2f, 0.4f));
        MeshRenderer renderer = Part("Body shirt", authored);

        PlayerCharacterAppearance.Configure(root.transform);

        MaterialPropertyBlock properties = Properties(renderer);
        Assert.AreSame(albedo, properties.GetTexture("_BaseMap"));
        Assert.AreEqual(new Vector4(2f, 3f, 0.2f, 0.4f), properties.GetVector("_BaseMap_ST"));
        Assert.IsNull(authored.GetTexture("_BaseMap"));
        Assert.AreSame(albedo, authored.GetTexture("_MainTex"));
    }

    [Test]
    public void ExistingUrpAlbedo_IsNotReplacedByTheLegacySlot()
    {
        authored.SetTexture("_BaseMap", albedo);
        authored.SetTexture("_MainTex", Texture2D.blackTexture);
        authored.SetTextureScale("_BaseMap", new Vector2(4f, 5f));
        MeshRenderer renderer = Part("Body shirt", authored);

        PlayerCharacterAppearance.Configure(root.transform);

        Assert.IsNull(Properties(renderer).GetTexture("_BaseMap"));
        Assert.AreSame(albedo, authored.GetTexture("_BaseMap"));
        Assert.AreEqual(new Vector2(4f, 5f), authored.GetTextureScale("_BaseMap"));
    }

    [Test]
    public void DuplicateFirstPersonMeshesAndJointHelpers_AreHiddenWithoutDisablingTheirSkeleton()
    {
        MeshRenderer fps = Part("SK_Miliary_Military_FPS_Shirt3", authored);
        MeshRenderer joints = Part("Joints display", authored);
        var handsMaterial = new Material(authored) { name = "FPS_Hands1_Skin1" };
        try
        {
            MeshRenderer fpsByMaterial = Part("Imported arms", handsMaterial);
            MeshRenderer visible = Part("SK_Military_Shirt3", authored);
            PlayerCharacterAppearance.Configure(root.transform);
            Assert.IsFalse(fps.enabled);
            Assert.IsFalse(joints.enabled);
            Assert.IsFalse(fpsByMaterial.enabled);
            Assert.IsTrue(visible.enabled);
            Assert.IsTrue(fps.gameObject.activeSelf);
            Assert.IsTrue(joints.gameObject.activeSelf);
        }
        finally { Object.DestroyImmediate(handsMaterial); }
    }

    [Test]
    public void RepeatedConfiguration_KeepsSharedMaterialsAndUnrelatedOverrides()
    {
        MeshRenderer first = Part("First shirt", authored);
        MeshRenderer second = Part("Second shirt", authored);
        var properties = new MaterialPropertyBlock();
        properties.SetColor("_EmissionColor", Color.red);
        first.SetPropertyBlock(properties, 0);
        var skinPart = new GameObject("Visible skin");
        skinPart.transform.SetParent(root.transform, false);
        var skin = skinPart.AddComponent<SkinnedMeshRenderer>();
        skin.sharedMaterial = authored;

        PlayerCharacterAppearance.Configure(root.transform);
        PlayerCharacterAppearance.Configure(root.transform);

        Assert.AreSame(authored, first.sharedMaterial);
        Assert.AreSame(first.sharedMaterial, second.sharedMaterial);
        Assert.AreEqual(Color.red, Properties(first).GetColor("_EmissionColor"));
        Assert.IsTrue(skin.updateWhenOffscreen);
        Object.DestroyImmediate(root);
        Assert.IsTrue(authored != null, "Destroying a character must not destroy shared material assets.");
    }

    [Test]
    public void EyesAndSkin_RetainDistinctSurfacesWhileMetalRemainsAuthored()
    {
        foreach (string materialName in new[] { "Head1", "Hands1_Skin1", "Eyes1", "Metal buckle" })
        {
            var material = new Material(authored) { name = materialName };
            material.SetFloat("_Smoothness", 0.6f);
            try
            {
                MeshRenderer renderer = Part(materialName, material);
                PlayerCharacterAppearance.Configure(root.transform);
                float expected = materialName == "Eyes1" ? 0.7f : materialName == "Metal buckle" ? 0f : 0.4f;
                Assert.AreEqual(expected, Properties(renderer).GetFloat("_Smoothness"), 0.001f);
                Assert.AreEqual(0.6f, material.GetFloat("_Smoothness"), 0.001f);
            }
            finally { Object.DestroyImmediate(material); }
        }
    }
}
