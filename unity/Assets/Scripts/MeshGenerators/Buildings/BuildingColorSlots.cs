using System;
using System.Collections.Generic;
using System.Globalization;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Building colors (API color1 / color2, "#RRGGBB"). Model faces whose material names start with SLOT_COLOR1 / SLOT_COLOR2
/// are drawn in the building's color 1 / color 2; the model decides which faces take which color. The color replaces the
/// material's base color, so slot materials are authored with achromatic textures. Buildings without colors and distant
/// buildings keep the model's own colors. One copy per source material and color is shared by all buildings and retained across sessions; its name
/// carries the color so that pooling materials by name never merges two colors.
/// </summary>
public static class BuildingColorSlots
{
    public const string COLOR1_PREFIX = "SLOT_COLOR1";
    public const string COLOR2_PREFIX = "SLOT_COLOR2";

    private static readonly Dictionary<(Material, int), Material> painted = new Dictionary<(Material, int), Material>();

    /// <summary>Replace the slot materials of a generated building mesh with the copies in the building's colors.</summary>
    public static BuildingMeshResult Paint(BuildingMeshResult result, BuildingSummary building)
    {
        Material[] materials = result?.Materials;
        if (materials == null) return result;
        int? color1 = Parse(building.color1);
        int? color2 = Parse(building.color2);
        if (color1 == null && color2 == null) return result;
        Material[] colored = null;
        for (int i = 0; i < materials.Length; i++)
        {
            Material source = materials[i];
            if (source == null) continue;
            int? rgb = source.name.StartsWith(COLOR1_PREFIX, StringComparison.Ordinal) ? color1
                : source.name.StartsWith(COLOR2_PREFIX, StringComparison.Ordinal) ? color2
                : null;
            if (rgb is not int value) continue;
            colored ??= (Material[])materials.Clone();
            colored[i] = PaintedCopy(source, value);
        }
        if (colored != null) result.Materials = colored;
        return result;
    }

    private static Material PaintedCopy(Material source, int rgb)
    {
        if (painted.TryGetValue((source, rgb), out Material copy) && copy != null) return copy;
        copy = new Material(source)
        {
            name = $"{source.name}#{rgb:X6}",
            color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255),
        };
        painted[(source, rgb)] = copy;
        return copy;
    }

    private static int? Parse(string hex)
        => hex != null && hex.Length == 7 && hex[0] == '#'
            && int.TryParse(hex.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb) ? rgb : null;
}
