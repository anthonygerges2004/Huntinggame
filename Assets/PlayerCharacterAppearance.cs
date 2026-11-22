using System;
using UnityEngine;

/// <summary>Prepares the existing character materials without changing or duplicating their assets.</summary>
public static class PlayerCharacterAppearance
{
    static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
    static readonly int BaseMapTransform = Shader.PropertyToID("_BaseMap_ST");
    static readonly int Smoothness = Shader.PropertyToID("_Smoothness");

    public static void Configure(Transform root)
    {
        if (root == null)
            return;

        var properties = new MaterialPropertyBlock();
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = renderer.sharedMaterials;
            if (IsFirstPersonOrHelper(renderer.name, materials))
            {
                // Disable the duplicate mesh, not its object: some prefabs share a skeleton.
                renderer.enabled = false;
                continue;
            }

            if (renderer is SkinnedMeshRenderer skin)
                skin.updateWhenOffscreen = true;

            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null)
                    continue;

                properties.Clear();
                renderer.GetPropertyBlock(properties, i);

                // Keep the authored tint, normal, occlusion and metallic maps. Older imports
                // sometimes populated only the legacy albedo slot when converted to URP.
                if (material.HasProperty("_BaseMap") && material.GetTexture("_BaseMap") == null &&
                    material.HasProperty("_MainTex") && material.GetTexture("_MainTex") != null)
                {
                    properties.SetTexture(BaseMap, material.GetTexture("_MainTex"));
                    Vector2 scale = material.GetTextureScale("_MainTex");
                    Vector2 offset = material.GetTextureOffset("_MainTex");
                    properties.SetVector(BaseMapTransform, new Vector4(scale.x, scale.y, offset.x, offset.y));
                }

                if (material.HasProperty("_Smoothness") && TrySurfaceSmoothness(material.name, out float value))
                    properties.SetFloat(Smoothness, value);

                renderer.SetPropertyBlock(properties, i);
            }
        }
    }

    static bool IsFirstPersonOrHelper(string name, Material[] materials)
    {
        if (Contains(name, "FPS") || Contains(name, "Joints") || Contains(name, "BoneDisplay") || Contains(name, "RigDebug"))
            return true;
        foreach (Material material in materials)
            if (material != null && Contains(material.name, "FPS"))
                return true;
        return false;
    }

    static bool TrySurfaceSmoothness(string name, out float value)
    {
        if (Contains(name, "Eye"))
            value = 0.7f;
        else if (Contains(name, "Shirt") || Contains(name, "Vest") || Contains(name, "Pants") ||
                 Contains(name, "Trouser") || Contains(name, "Jacket") || Contains(name, "Backpack") || Contains(name, "Cap"))
            value = 0.28f;
        else if (Contains(name, "Boot") || Contains(name, "Glove") || Contains(name, "Pouch") || Contains(name, "Belt"))
            value = 0.32f;
        else if (Contains(name, "Head") || Contains(name, "Hand") || Contains(name, "Face") || Contains(name, "Skin"))
            value = 0.4f;
        else
        {
            value = 0f;
            return false; // Leave unspecified materials, including metal equipment, authored.
        }
        return true;
    }

    static bool Contains(string text, string part) =>
        text != null && text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
}
