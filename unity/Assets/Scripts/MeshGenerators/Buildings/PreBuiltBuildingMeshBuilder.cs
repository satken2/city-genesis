using UnityEngine;
using System.Collections.Generic;
using GeneratedModels;

/// <summary>
/// Special building mesh generator using prebuilt parts.
/// Stack base-prebuilt / mid-prebuilt / top-prebuilt from the bottom.
///
/// Part meanings/scaling:
/// - base-prebuilt … first floor, placed at actual size without scaling.
/// - mid-prebuilt  … one repeated floor, scaled only in Y
///   to height_per_floor (XZ remain actual size). Repeated middle parts control height,
///   matching modular mid-level conventions.
/// - top-prebuilt  … top, placed at actual size (spires or complete models).
///
/// Exterior models: visual_variant selects the numbered folder; each level is taken from the highest folder at or below it that has the part.
/// Site decorations come from folder 0 whichever exterior is drawn.
///
/// Stacking rules:
/// - base/top each consume one logical floor (floors); mid repeats for remaining floors.
/// - Part Y always follows the floor-height grid (level × floor height). Unscaled base/top
///   dimensions differing from floor height may leave gaps/overlaps with the next level; accepted by design.
/// - Advance levels only for parts whose files exist, so top rests on the ground
///   when base/mid are absent (allowing a complete model in top alone).
/// - Collider extrudes the full parcel polygon (falling back to footprint) to COLLIDER_HEIGHT (5m),
///   keeping wide grounds pickable without blocking clicks above or behind tall models.
/// - Do not generate top-closing panels. Unlike modular wall parts, prebuilt parts
///   are complete 3D models and must close their visible top surfaces themselves.
///
/// Site decorations share ModularBodyBuilder.GenerateSiteDecorations with modular buildings:
/// parcel-perimeter fences (fence-w / fence-c), site tiles (tile), scatter outside the footprint (scatter),
/// and ground panels (floor). All are optional, rendered only when corresponding parts exist
/// (ground panels require floor parts; no default-material fallback).
///
/// Excluded from slope handling (IsApplicableModelType): buildings rest on center terrain elevation
/// (BuildingManager placement rules), with no concrete foundation.
/// Thus ultra-near (isDynamic) fences/tiles/ground panels follow terrain
/// (same treatment as MODEL_MODULAR_GROUND).
/// </summary>
public class PreBuiltBuildingMeshBuilder : IBuildingMeshGenerator
{
    internal const int OffshoreWind = 1071;
    internal static bool IsWindTurbine(int variant) => variant is 1055 or OffshoreWind;
    internal static bool IsStandingTurbine(int variant, int status) =>
        IsWindTurbine(variant) && status is Constants.STATUS_ACTIVE or Constants.STATUS_PAUSED;

    /// <summary>Collider extrusion height (m) for prebuilt buildings.</summary>
    public const float COLLIDER_HEIGHT = 5f;

    /// <summary>
    /// Generate the picking collider for a prebuilt building: the full parcel polygon (falling back to footprint)
    /// extruded to <see cref="COLLIDER_HEIGHT"/>. Extruding to the rendered top would turn wide grounds around tall
    /// models (e.g. civic hall forecourts or wind turbines) into oversized invisible blocks.
    /// </summary>
    public static Mesh GenerateCollider(Vector2[] parcelFootprint, Vector2[] footprint)
    {
        Vector2[] polygon = (parcelFootprint != null && parcelFootprint.Length >= 3) ? parcelFootprint : footprint;
        return BuildingMeshBuilder.GenerateColliderMesh(polygon, COLLIDER_HEIGHT);
    }

    /// <summary>
    /// Generate a prebuilt building mesh from BuildingSummary.
    /// With isDynamic=true, fences/tiles/ground panels follow terrain.
    /// </summary>
    public BuildingMeshResult Generate(BuildingSummary buildingData, bool isDynamic = false)
    {
        if (buildingData == null)
        {
            Debug.LogError("PreBuiltBuildingMeshBuilder: buildingData が null です。");
            return null;
        }

        BuildingMeshUtils.InitializeCache();

        int floors = Mathf.Max(1, buildingData.floors ?? 1);
        float floorHeight = BuildingMeshUtils.GetFloorHeight(buildingData);
        string glbPrefix = BuildingMeshUtils.GetGlbPrefix1(buildingData);

        int modelId = BuildingMeshUtils.ResolveModelId(glbPrefix, buildingData.visual_variant);

        GameObject baseModule = BuildingMeshUtils.GetPartBySuffixScan(glbPrefix, "base-prebuilt", modelId);
        GameObject middleModule = BuildingMeshUtils.GetPartBySuffixScan(glbPrefix, "mid-prebuilt", modelId);
        GameObject topModule = BuildingMeshUtils.GetPartBySuffixScan(glbPrefix, "top-prebuilt", modelId);

        if (baseModule == null && middleModule == null && topModule == null)
        {
            Debug.LogWarning($"PreBuiltBuildingMeshBuilder: プレハブモジュールが見つかりませんでした (prefix={glbPrefix})。白い箱にフォールバックします。");
            return GenerateFallbackBox(buildingData);
        }

        List<CombineInstance> combineInstances = new List<CombineInstance>();
        List<Material> materials = new List<Material>();
        List<Mesh> temporaryMeshes = new List<Mesh>();

        // --- Stacking ---
        // Stack parts on the floor-height grid. Advance levels only for parts with existing files,
        // so top rests on the ground even without base/mid.
        // Unscaled base/top dimensions may differ from floor height, leaving gaps/overlaps; intentional.
        float stackY = 0f;

        Vector2[] footprint = (buildingData.polygonArray != null && buildingData.polygonArray.Length >= 3)
            ? BuildingMeshUtils.GetFootprint(buildingData)
            : null;

        Quaternion? rotation = null;
        if (footprint != null && footprint.Length >= 2)
        {
            rotation = BuildingRoadAccess.PrebuiltRotation(footprint);
        }
        Vector2[] parcelFootprint = BuildingMeshUtils.ResolveParcelContext(
            buildingData, out ParcelSummary parcel, out Vector3 centerPointWorld);
        Vector3 planScale = SiteGrading.PrebuiltScale(buildingData, footprint);

        // fitHeight=null means actual size without scaling (base/top). Only mid Y-scales to floor height.
        // Use alignByOrigin: true to align model origin to ground (or previous level's top).
        if (baseModule != null)
        {
            BuildingMeshUtils.AddStackedModule(baseModule, stackY, null, combineInstances, materials, temporaryMeshes, rotation: rotation, alignByOrigin: true, planScale: planScale);
            stackY += floorHeight;
        }

        if (middleModule != null)
        {
            // base/top consume one floor each; mid fills remaining floors.
            int midCount = Mathf.Max(0, floors - (baseModule != null ? 1 : 0) - (topModule != null ? 1 : 0));
            for (int i = 0; i < midCount; i++)
            {
                BuildingMeshUtils.AddStackedModule(middleModule, stackY, floorHeight, combineInstances, materials, temporaryMeshes, rotation: rotation, alignByOrigin: true, planScale: planScale);
                stackY += floorHeight;
            }
        }

        if (topModule != null)
        {
            BuildingMeshUtils.AddStackedModule(topModule, stackY, null, combineInstances, materials, temporaryMeshes, rotation: rotation, alignByOrigin: true, planScale: planScale);
        }

        // --- Site decorations (fences/tiles/scatter/ground panels) ---
        // Share modular logic: parcel-perimeter fences, site tiles/ground panels, scatter outside the footprint.
        // Render fences/tiles/scatter only when parts exist in a{variant} (or fallback b{bd_type}).
        // Draw ground panels only for master draw_floor=yes; resolve floor-part materials
        // via a{variant}→b{bd_type}→common (draw only for non-null floorMaterial).
        // Prebuilt buildings rest at center terrain elevation (excluded from slope handling),
        // so ultra-near (isDynamic) fences/tiles/ground panels follow terrain. On a graded site they stand on the flat ground instead.
        if (buildingData.variant == Constants.VARIANT_STADIUM && footprint != null)
        {
            OpenSpaceBuildingMeshBuilder.AppendGrounds(buildingData, Constants.MODEL_PREBUILT,
                centerPointWorld, combineInstances, materials, temporaryMeshes);
        }
        else
        {
            Vector2[] flatGround = SiteGrading.Flat(buildingData, parcel, parcelFootprint, centerPointWorld);
            Vector2[] fenceFootprint = flatGround ?? parcelFootprint;
            Vector2[] sitePolygon = fenceFootprint is { Length: >= 3 } ? fenceFootprint : footprint;
            Material floorMaterial = BuildingMeshUtils.ResolveFloorMaterialFromMaster(buildingData, glbPrefix);
            ModularBodyBuilder.GenerateSiteDecorations(
                glbPrefix, 0,
                fenceFootprint, sitePolygon, sitePolygon,
                floorMaterial,
                centerPointWorld, deformToTerrain: isDynamic && flatGround == null,
                combineInstances, materials, temporaryMeshes,
                scatterFootprint: footprint, scatterSeed: buildingData.visual_variant2, frontFootprint: footprint);
        }

        if (combineInstances.Count == 0 && !BuildingExteriorRenderer.HasCapturedWork)
        {
            CleanupMeshes(temporaryMeshes);
            return GenerateFallbackBox(buildingData);
        }

        Mesh finalMesh = new Mesh();
        finalMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        if (combineInstances.Count > 0) finalMesh.CombineMeshes(combineInstances.ToArray(), false, true);
        finalMesh.RecalculateBounds();
        // 葉の板や接写の風車は、面から法線を作り直すとUVの切れ目で曲面の陰影が途切れる。
        bool closeTurbine = BuildingMeshUtils.CurrentDrawLod == DrawLod.Close && IsWindTurbine(buildingData.variant);
        if (!closeTurbine && !materials.Exists(BuildingManager.UsesFoliageShader)) finalMesh.RecalculateNormals();

        CleanupMeshes(temporaryMeshes);

        Mesh colliderMesh = GenerateCollider(parcelFootprint, footprint);

        return BuildingMeshBuilder.MergeSubMeshes(new BuildingMeshResult(finalMesh, materials.ToArray(), colliderMesh));
    }

    /// <summary>
    /// The building's own under-construction model (partName, one complete model at actual size with its origin on the ground at the
    /// plan center), placed as the completed parts are. Resolved from the exterior's folders like the completed parts.
    /// </summary>
    /// <returns>Drawn height (m), 0 when the building has no such model.</returns>
    public static float AppendSiteModel(BuildingSummary buildingData, string partName, Vector2[] footprint,
        List<CombineInstance> combineInstances, List<Material> materials, List<Mesh> temporaryMeshes)
    {
        string glbPrefix = BuildingMeshUtils.GetGlbPrefix1(buildingData);
        GameObject module = BuildingMeshUtils.GetPartBySuffixScan(glbPrefix, partName, BuildingMeshUtils.ResolveModelId(glbPrefix, buildingData.visual_variant));
        if (module == null || footprint == null || footprint.Length < 2) return 0f;
        return BuildingMeshUtils.AddStackedModule(module, 0f, null, combineInstances, materials, temporaryMeshes,
            rotation: BuildingRoadAccess.PrebuiltRotation(footprint), alignByOrigin: true,
            planScale: SiteGrading.PrebuiltScale(buildingData, footprint));
    }

    /// <summary>
    /// White-box fallback when no part could be obtained.
    /// </summary>
    private static BuildingMeshResult GenerateFallbackBox(BuildingSummary buildingData)
    {
        if (buildingData.polygonArray == null || buildingData.polygonArray.Length < 3)
        {
            Debug.LogWarning($"PreBuiltBuildingMeshBuilder: polygon が不正なため空メッシュを返します (agent_id={buildingData.agent_id})。");
            return new BuildingMeshResult(new Mesh(), null);
        }

        Vector2[] footprint = BuildingMeshUtils.GetFootprint(buildingData);
        int floors = Mathf.Max(1, buildingData.floors ?? 1);
        float floorHeight = BuildingMeshUtils.GetFloorHeight(buildingData);
        return BuildingMeshBuilder.GenerateSimpleBuilding(footprint, floors, floorHeight);
    }

    private static void CleanupMeshes(List<Mesh> meshes)
    {
        foreach (var mesh in meshes)
        {
            if (mesh != null)
            {
                Object.Destroy(mesh);
            }
        }
    }
}
