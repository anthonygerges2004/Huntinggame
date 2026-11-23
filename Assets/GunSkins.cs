using UnityEngine;

/// <summary>Cosmetic finishes only. Property blocks preserve the source materials and textures.</summary>
public static class GunSkins
{
    public const int Count = 8;
    static readonly string[] Names = { "Original", "Forest", "Desert", "Gold", "Glacier", "Copper", "Midnight", "Crimson" };
    public static string Name(int skin) => Names[Mathf.Clamp(skin, 0, Count - 1)];
    public static int Price(int skin) => skin == 1 ? 30 : skin == 2 ? 45 : skin == 3 ? 90 : 0;
    static readonly Color[] Colors = { Color.white, new Color(0.30f, 0.55f, 0.26f),
        new Color(0.85f, 0.67f, 0.40f), new Color(1f, 0.77f, 0.25f), new Color(0.64f, 0.86f, 0.96f),
        new Color(0.78f, 0.40f, 0.23f), new Color(0.18f, 0.22f, 0.40f), new Color(0.73f, 0.13f, 0.19f) };
    public static Color Tint(int skin) => Colors[Mathf.Clamp(skin, 0, Count - 1)];
}

