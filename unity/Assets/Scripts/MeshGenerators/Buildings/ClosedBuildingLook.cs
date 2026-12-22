using System;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Look of a closed building (STATUS_PAUSED), made by rules shared by every building instead of closed models: signs lose their pictures,
/// weeds take the open ground of the site, and fields go to grass (<see cref="OpenSpaceBuildingMeshBuilder"/>). Lowered shutters are drawn
/// by the wall shader (<see cref="BuildingWindowLights"/>). Buildings are rebuilt when they close or reopen, because the status raises their version.
/// </summary>
public static class ClosedBuildingLook
{
    /// <summary>Grass that takes over a closed farm's fields.</summary>
    public const string FieldMaterial = "BD_GRASS";

    private static readonly HashSet<string> SignMaterials = new() { "BD_SIGN_ATLAS", "BD_LABEL_ATLAS", "BD_MALL_ADS", "BD_PARKING_SIGN" };
    private static readonly Color BlankSign = new(0.60f, 0.58f, 0.53f);
    private static readonly Dictionary<Material, Material> blanks = new();

    // Resource paths and selection weights of the clumps (Models/Props).
    private static readonly (string path, float weight)[] Weeds =
        { ("Models/Props/weed_0", .45f), ("Models/Props/weed_2", .35f), ("Models/Props/weed_1", .20f) };
    private const float WeedCell = 1.9f;        // Grid cell holding at most one clump (m).
    private const int MaxWeeds = 600;           // Clumps per building; larger sites use larger cells.
    private const float WeedFill = .62f;        // Mean share of cells holding a clump.
    private const float WeedPatch = 14f;        // Size of the thick and thin patches (m).
    private const float WallClearance = .4f;    // Gap kept to the building's walls (m).
    private const int WeedSeed = 7331;

    // An unannexed suburb block is also paused, but it is land awaiting annexation.
    public static bool IsClosed(BuildingSummary building) =>
        building.status == Constants.STATUS_PAUSED && building.variant != Constants.VARIANT_SUBURB_BLOCK;

    /// <summary>Apply to a generated building. Weeds go to result.Scatter, so results generated without instancing (previews) and distant shapes have none.</summary>
    public static BuildingMeshResult Apply(BuildingMeshResult result, BuildingSummary building, int modelType, bool far)
    {
        if (result == null || !IsClosed(building)) return result;
        BlankSigns(result);
        if (!far && result.Scatter != null) AddWeeds(result.Scatter, building, modelType);
        return result;
    }

    private static void BlankSigns(BuildingMeshResult result)
    {
        Material[] materials = result.Materials, blanked = null;
        for (int i = 0; materials != null && i < materials.Length; i++)
        {
            if (materials[i] == null || !SignMaterials.Contains(materials[i].name)) continue;
            blanked ??= (Material[])materials.Clone();
            blanked[i] = Blank(materials[i]);
        }
        if (blanked != null) result.Materials = blanked;
    }

    private static Material Blank(Material source)
    {
        if (blanks.TryGetValue(source, out Material blank) && blank != null) return blank;
        blank = new Material(source) { name = source.name + " (Blank)" };
        foreach (string map in new[] { "_BaseMap", "_MainTex", "_EmissionMap" })
            if (blank.HasProperty(map)) blank.SetTexture(map, null);
        blank.DisableKeyword("_EMISSION");
        blank.color = BlankSign;
        blanks[source] = blank;
        return blank;
    }

    /// <summary>
    /// One clump per cell of a world-fixed grid over the site, thick and thin in patches. Sites whose footprint is ground with things standing
    /// on it are covered whole: clumps under a unit are hidden inside it.
    /// </summary>
    private static void AddWeeds(List<InstancedPartRenderer.Instance> scatter, BuildingSummary building, int modelType)
    {
        Vector2[] footprint = building.polygonArray is { Length: >= 3 } ? BuildingMeshUtils.GetFootprint(building) : null;
        Vector2[] site = ModularBuildingMeshBuilder.SitePolygon(building, modelType, out Vector3 center, out _) ?? footprint;
        if (site == null || site.Length < 3) return;
        bool whole = footprint == null || BuildingMeshBuilder.HasGroundSite(modelType) || modelType == Constants.MODEL_PORT
            || building.sub_buildings is { Count: > 0 };

        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        float area = 0f;
        for (int i = 0, j = site.Length - 1; i < site.Length; j = i++)
        {
            min = Vector2.Min(min, site[i]);
            max = Vector2.Max(max, site[i]);
            area += site[j].x * site[i].y - site[i].x * site[j].y;
        }
        float cell = Mathf.Max(WeedCell, Mathf.Sqrt(Mathf.Abs(area) * .5f * WeedFill / MaxWeeds));
        var origin = new Vector2(center.x, center.z);
        float groundY = Utils.GetGroundHeight(new Vector3(center.x, 1000f, center.z));
        Vector2 from = (min + origin) / cell, to = (max + origin) / cell;
        for (int row = Mathf.FloorToInt(from.y); row <= Mathf.FloorToInt(to.y); row++)
            for (int column = Mathf.FloorToInt(from.x); column <= Mathf.FloorToInt(to.x); column++)
            {
                PropGeometry.Point point = PropGeometry.Sample(column, row, cell, WeedSeed);
                float thickness = Mathf.PerlinNoise(point.position.x / WeedPatch + 311.7f, point.position.y / WeedPatch + 97.3f);
                if (point.edgeRank >= WeedFill + (thickness - .5f) * 1.3f) continue;
                Vector2 at = point.position - origin;
                if (!PolygonUtils.Contains(site, at) || (!whole && PolygonUtils.Contains(footprint, at, WallClearance))) continue;
                float ground = Utils.GetGroundHeight(new Vector3(point.position.x, 1000f, point.position.y));
                if (ground <= 0f) continue; // The sea beyond a quay.
                scatter.Add(new InstancedPartRenderer.Instance
                {
                    path = Pick(point.waterRank),
                    local = Matrix4x4.TRS(new Vector3(at.x, ground - groundY, at.y), Quaternion.Euler(0f, point.rotation, 0f), Vector3.one * point.scale),
                });
            }
    }

    private static string Pick(float rank)
    {
        foreach (var (path, weight) in Weeds)
        {
            if (rank < weight) return path;
            rank -= weight;
        }
        return Weeds[0].path;
    }
}
