using UnityEngine;
using System.Collections.Generic;
using GeneratedModels;

/// <summary>
/// Construction-site mesh generator for constructing (STATUS_CONSTRUCTING) / demolishing (STATUS_DEMOLISHING) buildings.
/// BuildingMeshBuilder.Generate dispatches here by status before any model_type handling,
/// regardless of model_type (never generates the completed mesh).
///
/// Construction and demolition share composition and stacking logic; only parts, machinery types, what stands on the top, and
/// whether scaffolding grows or shrinks with progress differ. These differences are encapsulated in
/// <see cref="ConstructionSiteProfile"/> (passed to the constructor), allowing one builder to serve both states.
///
/// Output:
/// - Site dirt: a ground panel covering the entire site (parcel polygon, or footprint if unavailable), drawn by the same rule as
///   site ground panels (ModularBodyBuilder.AppendGroundPanel: terrain-following, deferred low-priority work).
///   Material: Resources/ConstructionDirt (falls back to ConstructionMaterial → BuildingMaterial if missing).
/// - Foundation: the same Y-extruded footprint base as completed buildings (BuildingMeshBuilder.GenerateFoundationMesh),
///   using dirt material. Only for model_type values supporting slopes (IsApplicableModelType).
/// - Scaffolding rings: place profile scaffold wall/corner parts around the footprint
///   with fence-style logic to make a one-floor ring, then stack vertically for the number of floors matching progress
///   (builtFloors; increases during construction and decreases to the remaining fraction during demolition).
///   The profile's top parts add one actual-size ring above them (the open lift erected ahead of the structure).
/// - Site top: a footprint-shaped panel at the last built floor's ceiling (construction), or at the slab of the floor being
///   broken, one floor below the scaffolding top (demolition; the ground on the last floor).
///   Construction erects the profile's frame parts on it: columns on a grid along the footprint's longest edge, beams between
///   neighboring columns, at actual size, so the frame rises above the scaffolding.
///   Demolition covers it with that floor's debris (CollapsedBuildingMeshBuilder, confined to the footprint).
/// - Ground parts: scatter the profile's standard part series (machinery, materials) over the parcel outside the scaffolding,
///   by the same rule as a building's scatter parts (ModularBodyBuilder.GenerateCommonScatter). Only sites with scaffolding.
/// - Machinery: selected by profile MachineKind.
///   StackedCrane (construction): stack crane-base / crane-mid / crane-top vertically using prebuilt rules.
///     Scale base/mid in Y to floor height; top stays actual size. Only buildings meeting MachineMinFloors.
///   RoofVehicle (demolition): place one actual-size excavator on the debris (top-down demolition, no floor-count gate).
/// - Huts (MODEL_HUTS): the share of the completed plan's huts matching progress, with the lanes, on the dirt
///   (OpenSpaceBuildingMeshBuilder.BuildStanding). Built in the plan's order, demolished in reverse.
///
/// Part fallbacks: a{variant} → b{bd_type} (existing prefix resolution) → standard parts.
/// Models/Buildings/common/（BuildingMeshUtils.GetPartWithCommonFallback）。
/// The site top takes its material from the standard part only.
/// Optional assets keep rendering functional even if part/material assets are missing
/// (skip scaffolding/machinery; render dirt with fallback materials).
///
/// Progress uses API construction_progress (= percentage of procured construction volume, calculated by the server).
/// The backend bumps version when progress increases, so each epoch's incremental load
/// reruns this builder, extending scaffolding/machinery (lowering them during demolition).
///
/// Known simplifications:
/// - MODEL_MODULAR_GROUND (fields/gardens), MODEL_PORT (quays), MODEL_RAIL_YARD (depots), and sites drawn from a placement plan
///   (BuildingMeshBuilder.UsesPlacementPlan: open spaces, facilities) have site dirt only (no scaffolding/machinery).
/// - MODEL_PORT sites include coastline, so dirt may be rendered above sea level.
/// </summary>
public class ConstructingBuildingMeshBuilder : IBuildingMeshGenerator
{
    private static readonly StageMarker scaffoldMarker = new StageMarker("Building.Site.Scaffold");
    private static readonly StageMarker craneMarker = new StageMarker("Building.Site.Crane");
    private static readonly StageMarker roofMachineMarker = new StageMarker("Building.Site.RoofMachine");
    private static readonly StageMarker frameMarker = new StageMarker("Building.Site.Frame");
    private static readonly StageMarker debrisMarker = new StageMarker("Building.Site.Debris");

    private const int MAX_FRAME_BAYS = 12;       // Wide sites stretch the beams instead of multiplying columns (bounds vertices per site).
    private const float DEBRIS_STOREY_MAX = 4f;  // Tallest storey (m) counted as floor debris; a prebuilt building's single floor is its whole height.
    private static readonly StageMarker combineMarker = new StageMarker("Building.Site.Combine");

    private readonly ConstructionSiteProfile profile;

    /// <summary>
    /// Shared construction/demolition builder. profile selects parts and machinery type.
    /// A null profile falls back to the construction preset.
    /// </summary>
    public ConstructingBuildingMeshBuilder(ConstructionSiteProfile profile)
    {
        this.profile = profile ?? ConstructionSiteProfile.Construction;
    }

    public BuildingMeshResult Generate(BuildingSummary buildingData, bool isDynamic = false)
    {
        return Generate(buildingData, isDynamic, false);
    }

    public BuildingMeshResult Generate(BuildingSummary buildingData, bool isDynamic, bool animateCrane)
    {
        if (buildingData == null)
        {
            Debug.LogError("ConstructingBuildingMeshBuilder: buildingData が null です。");
            return null;
        }

        BuildingMeshUtils.InitializeCache();

        int modelType = BuildingMeshBuilder.GetModelType(buildingData);

        // Building footprint (local coordinates, CCW). Allow null so site dirt still renders for invalid polygons.
        Vector2[] footprint = (buildingData.polygonArray != null && buildingData.polygonArray.Length >= 3)
            ? BuildingMeshUtils.GetFootprint(buildingData)
            : null;

        // Site context (parcel polygon in local XZ relative to center_point).
        // Use the completed-building height reference so switching from construction to completion does not shift the building vertically.
        Vector2[] parcelFootprint = BuildingMeshUtils.ResolveParcelContext(buildingData, out ParcelSummary parcel, out Vector3 centerPointWorld);

        // Dirt-mound polygon (local XZ). Use the footprint if no parcel exists.
        Vector2[] dirtPolygon = parcelFootprint ?? footprint;

        if (dirtPolygon == null)
        {
            Debug.LogWarning($"ConstructingBuildingMeshBuilder: polygon も parcel も不正なため空メッシュを返します (agent_id={buildingData.agent_id})。");
            return new BuildingMeshResult(new Mesh(), null);
        }

        // Progress % → standing floors. Show at least one level at 0% or null (unprocured), making a started site visible.
        int floors = Mathf.Max(1, buildingData.floors ?? 1);
        float floorHeight = BuildingMeshUtils.GetFloorHeight(buildingData);
        float progressPercent = GeneratedModelUtils.ToFloat(buildingData.construction_progress);
        float progress01 = Mathf.Clamp01(progressPercent / 100f);
        float standing01 = profile.ShrinksWithProgress ? 1f - progress01 : progress01;
        int builtFloors = Mathf.Clamp(Mathf.CeilToInt(standing01 * floors), 1, floors);

        List<CombineInstance> combineInstances = new List<CombineInstance>();
        List<Material> allMaterials = new List<Material>();
        List<Mesh> temporaryMeshes = new List<Mesh>();
        ConstructionCraneAnimator.Placement craneTop = null;

        Material dirtMaterial = BuildingMeshBuilder.GetConstructionDirtMaterial();

        // --- 1. Site dirt ---
        ModularBodyBuilder.AppendGroundPanel(dirtPolygon, dirtMaterial, centerPointWorld, isDynamic,
            combineInstances, allMaterials, temporaryMeshes);

        // --- 2. Foundation (slope base). Same footprint extrusion as completed buildings, with dirt material ---
        // model_type values without completed foundations (GROUND / PORT / PREBUILT) also omit them during construction
        // (so foundation presence stays consistent when construction completes).
        if (footprint != null && BuildingMeshBuilder.IsApplicableModelType(modelType))
        {
            Mesh foundationMesh = BuildingMeshBuilder.GenerateFoundationMesh(footprint, centerPointWorld);
            if (foundationMesh != null)
            {
                combineInstances.Add(new CombineInstance { mesh = foundationMesh, subMeshIndex = 0, transform = Matrix4x4.identity });
                allMaterials.Add(dirtMaterial);
                temporaryMeshes.Add(foundationMesh);
            }
        }

        // --- 3. Scaffolding rings and crane ---
        // Only where the footprint is one building's outline. Ground assets (fields/gardens), quays, depots, and sites drawn from
        // a placement plan have no scaffolding/crane (dirt-only site).
        bool wantsStructures = footprint != null
            && modelType != Constants.MODEL_MODULAR_GROUND
            && modelType != Constants.MODEL_PORT
            && modelType != Constants.MODEL_RAIL_YARD
            && !BuildingMeshBuilder.UsesPlacementPlan(modelType);

        // A cluster of huts goes up and comes down hut by hut: the standing share of the completed plan's huts stands on the dirt.
        BuildingMeshResult standingHuts = footprint != null && modelType == Constants.MODEL_HUTS
            ? OpenSpaceBuildingMeshBuilder.BuildStanding(buildingData, modelType, standing01, centerPointWorld)
            : null;
        if (standingHuts != null)
        {
            temporaryMeshes.Add(standingHuts.Mesh);
            for (int subIndex = 0; subIndex < standingHuts.Mesh.subMeshCount && subIndex < standingHuts.Materials.Length; subIndex++)
            {
                combineInstances.Add(new CombineInstance { mesh = standingHuts.Mesh, subMeshIndex = subIndex, transform = Matrix4x4.identity });
                allMaterials.Add(standingHuts.Materials[subIndex]);
            }
        }

        if (wantsStructures)
        {
            string prefix = BuildingMeshUtils.ResolveModelNaming(buildingData).Prefix;
            float visualVariant = buildingData.visual_variant;

            float scaffoldDepth = AddScaffoldRings(footprint, prefix, visualVariant, floorHeight, builtFloors,
                combineInstances, allMaterials, temporaryMeshes);

            // Machinery and materials on the site's vacant land, clear of the scaffolding.
            ModularBodyBuilder.GenerateCommonScatter(profile.GroundPartSeries, parcelFootprint,
                BuildingMeshUtils.OffsetPolygonOutward(footprint, scaffoldDepth), buildingData.visual_variant2, centerPointWorld, isDynamic,
                combineInstances, allMaterials, temporaryMeshes);

            float topY = (profile.BreaksTopFloor ? builtFloors - 1 : builtFloors) * floorHeight;
            float debrisBed = profile.BreaksTopFloor
                ? AddFloorDebris(footprint, floorHeight, buildingData.agent_id, topY, combineInstances, allMaterials, temporaryMeshes)
                : 0f;
            AddFrame(footprint, prefix, visualVariant, topY, combineInstances, allMaterials, temporaryMeshes);

            // Machinery. Selected by profile kind (construction=tower crane / demolition=excavator on the debris).
            // RoofVehicle has MachineMinFloors=0, so place it regardless of floor count.
            if (floors >= profile.MachineMinFloors)
            {
                if (profile.MachineKind == SiteMachineKind.StackedCrane)
                {
                    craneTop = AddCrane(footprint, prefix, visualVariant, buildingData.visual_variant2, floorHeight, builtFloors,
                        profile.CraneBasePart, profile.CraneMidPart, profile.CraneTopPart,
                        combineInstances, allMaterials, temporaryMeshes, animateCrane);
                }
                else // RoofVehicle
                {
                    AddRoofMachine(footprint, prefix, visualVariant, buildingData.visual_variant2, topY + debrisBed,
                        profile.RoofMachinePart, combineInstances, allMaterials, temporaryMeshes);
                }
            }

            // Close the site top with a footprint-shaped panel (ceil material).
            // Scaffolding rings are hollow; without this, the interior is visible from above.
            AddConstructionCeil(footprint, topY, profile.CeilPart, combineInstances, allMaterials, temporaryMeshes);
        }

        if (combineInstances.Count == 0 && !BuildingExteriorRenderer.HasCapturedWork)
        {
            foreach (Mesh temp in temporaryMeshes)
            {
                Object.Destroy(temp);
            }
            return new BuildingMeshResult(new Mesh(), null);
        }

        // --- 4. Combine ---
        Mesh finalMesh = new Mesh();
        finalMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        using (combineMarker.Auto())
        {
            // Dirt-only sites (no scaffolding) have nothing to combine until the deferred dirt panel is built.
            if (combineInstances.Count > 0) finalMesh.CombineMeshes(combineInstances.ToArray(), false, true);
            finalMesh.RecalculateNormals();
            finalMesh.RecalculateBounds();
        }

        foreach (Mesh temp in temporaryMeshes)
        {
            Object.Destroy(temp);
        }

        // --- 5. Collider ---
        // Use the scaffolding box for picking. Crane protrusions may remain outside the pickable area
        // (same approach as prebuilt top protrusions). ParcelObject handles site (dirt) picking.
        // Standing huts are picked as when completed: by the site's surface and each hut.
        Vector2[] colliderFootprint = footprint ?? dirtPolygon;
        float colliderHeight = Mathf.Max(builtFloors * floorHeight, floorHeight);
        Mesh colliderMesh = standingHuts?.ColliderMesh ?? BuildingMeshBuilder.GenerateColliderMesh(colliderFootprint, colliderHeight);

        var result = new BuildingMeshResult(finalMesh, allMaterials.ToArray(), colliderMesh) { CraneTop = craneTop };
        return BuildingMeshBuilder.MergeSubMeshes(result);
    }

    // ------------------------------------------------------------------
    // Scaffolding.
    // ------------------------------------------------------------------

    /// <summary>
    /// Generate/register builtFloors levels of scaffolding (profile wall/corner parts) and the profile's top ring on them.
    /// Use the same wall/corner placement logic as normal buildings (ModularBodyBuilder.GenerateScaffoldSegments)
    /// directly on the footprint. Do nothing if no wall part exists. Return the width the scaffolding occupies outside the footprint (m).
    /// </summary>
    private float AddScaffoldRings(Vector2[] footprint, string prefix, float visualVariant,
        float floorHeight, int builtFloors,
        List<CombineInstance> combineInstances, List<Material> allMaterials, List<Mesh> temporaryMeshes)
    {
        using var scope = scaffoldMarker.Auto();
        GameObject wallModule = BuildingMeshUtils.GetPartWithCommonFallback(prefix, profile.ScaffoldWallPart, visualVariant);
        if (wallModule == null)
        {
            UnityLog.If(LocalConstants.UNITY_LOG_BUILDING, $"[CBMB] 足場: {profile.ScaffoldWallPart} パーツなし (prefix={prefix})。足場をスキップします。");
            return 0f;
        }
        GameObject cornerModule = BuildingMeshUtils.GetPartWithCommonFallback(prefix, profile.ScaffoldCornerPart, visualVariant);
        GameObject topWallModule = profile.ScaffoldTopWallPart != null
            ? BuildingMeshUtils.GetPartWithCommonFallback(prefix, profile.ScaffoldTopWallPart, visualVariant) : null;
        GameObject topCornerModule = profile.ScaffoldTopCornerPart != null
            ? BuildingMeshUtils.GetPartWithCommonFallback(prefix, profile.ScaffoldTopCornerPart, visualVariant) : null;

        ModularBodyBuilder.GenerateScaffoldSegments(
            footprint, wallModule, ModuleMaterials(wallModule), cornerModule, ModuleMaterials(cornerModule),
            topWallModule, ModuleMaterials(topWallModule), topCornerModule, ModuleMaterials(topCornerModule),
            floorHeight, builtFloors, combineInstances, allMaterials, temporaryMeshes);
        return ModularBodyBuilder.WallPartDepth(wallModule);
    }

    private static Material[] ModuleMaterials(GameObject module)
        => module != null ? BuildingMeshUtils.GetModuleMaterials(module) : null;

    /// <summary>
    /// Erect the structural frame on the site top (profile frame parts; do nothing if the profile or the folders have none).
    /// Columns stand on a grid along the footprint's longest edge, at the grid points inside the footprint; beams join
    /// neighboring columns. The beam part's authored length sets the bay: each direction fits whole bays to the footprint's
    /// extent, inset by the column so the outer columns stand inside the footprint's line, and beams stretch in X to the fitted bay.
    /// Parts stay at actual height, whatever the floor height.
    /// </summary>
    private void AddFrame(Vector2[] footprint, string prefix, float visualVariant, float topY,
        List<CombineInstance> combineInstances, List<Material> allMaterials, List<Mesh> temporaryMeshes)
    {
        if (profile.FrameColumnPart == null || profile.FrameBeamPart == null) return;
        using var scope = frameMarker.Auto();
        Mesh columnMesh = BuildingMeshUtils.CombineModuleMeshes(
            BuildingMeshUtils.GetPartWithCommonFallback(prefix, profile.FrameColumnPart, visualVariant), out Material[] columnMaterials);
        Mesh beamMesh = BuildingMeshUtils.CombineModuleMeshes(
            BuildingMeshUtils.GetPartWithCommonFallback(prefix, profile.FrameBeamPart, visualVariant), out Material[] beamMaterials);
        if (columnMesh != null) temporaryMeshes.Add(columnMesh);
        if (beamMesh != null) temporaryMeshes.Add(beamMesh);
        if (columnMesh == null || beamMesh == null) return;

        CollapsedBuildingMeshBuilder.LongestEdgeFrame(footprint, out Vector2 along, out Vector2 across,
            out float minA, out float maxA, out float minB, out float maxB);
        float bay = beamMesh.bounds.size.x;
        float inset = Mathf.Max(columnMesh.bounds.extents.x, columnMesh.bounds.extents.z);
        float spanA = maxA - minA - 2f * inset, spanB = maxB - minB - 2f * inset;
        if (bay <= 0f || spanA <= 0f || spanB <= 0f) return;
        int baysA = Mathf.Clamp(Mathf.RoundToInt(spanA / bay), 1, MAX_FRAME_BAYS);
        int baysB = Mathf.Clamp(Mathf.RoundToInt(spanB / bay), 1, MAX_FRAME_BAYS);

        var points = new Vector2[baysA + 1, baysB + 1];
        var stands = new bool[baysA + 1, baysB + 1];
        for (int ia = 0; ia <= baysA; ia++)
        {
            for (int ib = 0; ib <= baysB; ib++)
            {
                points[ia, ib] = along * (minA + inset + spanA * ia / baysA) + across * (minB + inset + spanB * ib / baysB);
                stands[ia, ib] = PolygonUtils.Contains(footprint, points[ia, ib]);
            }
        }

        void Place(Mesh mesh, Material[] materials, Vector2 position, Vector2 direction, float lengthScale)
        {
            // Rotation taking the part's X to direction.
            Matrix4x4 transform = Matrix4x4.TRS(new Vector3(position.x, topY, position.y),
                Quaternion.LookRotation(new Vector3(-direction.y, 0f, direction.x), Vector3.up), new Vector3(lengthScale, 1f, 1f));
            for (int subIndex = 0; subIndex < mesh.subMeshCount; subIndex++)
            {
                combineInstances.Add(new CombineInstance { mesh = mesh, subMeshIndex = subIndex, transform = transform });
                allMaterials.Add(materials != null && materials.Length > 0
                    ? materials[Mathf.Min(subIndex, materials.Length - 1)]
                    : BuildingMeshBuilder.GetDefaultBuildingMaterial());
            }
        }

        for (int ia = 0; ia <= baysA; ia++)
        {
            for (int ib = 0; ib <= baysB; ib++)
            {
                if (!stands[ia, ib]) continue;
                Place(columnMesh, columnMaterials, points[ia, ib], along, 1f);
                if (ia < baysA && stands[ia + 1, ib])
                    Place(beamMesh, beamMaterials, (points[ia, ib] + points[ia + 1, ib]) * 0.5f, along, spanA / baysA / bay);
                if (ib < baysB && stands[ia, ib + 1])
                    Place(beamMesh, beamMaterials, (points[ia, ib] + points[ia, ib + 1]) * 0.5f, across, spanB / baysB / bay);
            }
        }
    }

    /// <summary>
    /// Lay the debris of the floor being broken on the site top: one storey's worth of collapse debris
    /// (CollapsedBuildingMeshBuilder), held inside the footprint by the walls and scaffolding still standing around it.
    /// Broken columns are close-up detail, as in a collapse. The seed (agent_id) keeps the layout as floors come down.
    /// Return the rubble bed's height above the top, where machinery stands.
    /// </summary>
    private static float AddFloorDebris(Vector2[] footprint, float floorHeight, int seed, float topY,
        List<CombineInstance> combineInstances, List<Material> allMaterials, List<Mesh> temporaryMeshes)
    {
        using var scope = debrisMarker.Auto();
        float storey = Mathf.Min(floorHeight, DEBRIS_STOREY_MAX);
        Mesh debris = CollapsedBuildingMeshBuilder.BuildDebrisMesh(footprint, storey, storey, seed, Vector3.zero, false,
            BuildingMeshUtils.CurrentDrawLod == DrawLod.Close, true, out float heapHeight);
        temporaryMeshes.Add(debris);

        Material[] materials =
        {
            BuildingMeshBuilder.GetCollapsedRubbleMaterial(),
            BuildingMeshBuilder.GetCollapsedSandMaterial(),
            BuildingMeshBuilder.GetCollapsedRebarMaterial(),
        };
        Matrix4x4 lift = Matrix4x4.Translate(new Vector3(0f, topY, 0f));
        for (int subIndex = 0; subIndex < debris.subMeshCount && subIndex < materials.Length; subIndex++)
        {
            if (debris.GetSubMesh(subIndex).indexCount == 0) continue;
            combineInstances.Add(new CombineInstance { mesh = debris, subMeshIndex = subIndex, transform = lift });
            allMaterials.Add(materials[subIndex]);
        }
        return heapHeight * CollapsedBuildingMeshBuilder.BED_SHARE;
    }

    /// <summary>
    /// Close the site top with a footprint-shaped horizontal panel (hide the construction interior from above).
    /// Get the material from the standard part only: the top is a bare slab, not the building's own roof (its ceil part).
    /// If unavailable, fall back to the default building material.
    /// </summary>
    private static void AddConstructionCeil(Vector2[] footprint, float height, string ceilPartName,
        List<CombineInstance> combineInstances, List<Material> allMaterials, List<Mesh> temporaryMeshes)
    {
        if (footprint == null || footprint.Length < 3) return;

        Mesh ceilMesh = BuildingMeshBuilder.GenerateHorizontalPolygonMesh(footprint, height);
        if (ceilMesh == null) return;

        Material ceilMat = null;
        GameObject ceilPart = BuildingMeshUtils.GetCommonPart(ceilPartName);
        if (ceilPart != null)
        {
            Material[] mats = BuildingMeshUtils.GetModuleMaterials(ceilPart);
            if (mats != null && mats.Length > 0) ceilMat = mats[0];
        }
        if (ceilMat == null) ceilMat = BuildingMeshBuilder.GetDefaultBuildingMaterial();

        combineInstances.Add(new CombineInstance { mesh = ceilMesh, subMeshIndex = 0, transform = Matrix4x4.identity });
        allMaterials.Add(ceilMat);
        temporaryMeshes.Add(ceilMesh);
    }

    // ------------------------------------------------------------------
    // Machinery (crane / ground machinery).
    // ------------------------------------------------------------------

    /// <summary>
    /// Determine machinery position/orientation (shared by cranes and ground machinery).
    /// Position is the footprint centroid plus a visual_variant2-seeded offset; yaw follows the first edge
    /// (same method as rooftop props in GenerateRoofprop).
    /// </summary>
    private static void ComputeMachinePlacement(Vector2[] footprint, float visualVariant2,
        out Vector2 xzOffset, out Quaternion rotation)
    {
        Vector2 centroid = Vector2.zero;
        for (int i = 0; i < footprint.Length; i++)
        {
            centroid += footprint[i];
        }
        centroid /= footprint.Length;

        float seed = Mathf.Clamp01(visualVariant2);
        float angle = seed * Mathf.PI * 2f;
        const float radius = 0.5f;
        xzOffset = new Vector2(centroid.x + Mathf.Cos(angle) * radius, centroid.y + Mathf.Sin(angle) * radius);

        Vector2 firstEdge = footprint.Length >= 2 ? (footprint[1] - footprint[0]).normalized : Vector2.right;
        float edgeAngle = Mathf.Atan2(firstEdge.y, firstEdge.x) * Mathf.Rad2Deg;
        rotation = Quaternion.Euler(0, -edgeAngle + 90, 0);
    }

    /// <summary>
    /// Register a tower crane (base/mid/top) using prebuilt stacking rules.
    /// Total levels = builtFloors + CONSTRUCTION_CRANE_EXTRA_LEVELS (tracks construction progress, always
    /// slightly taller than the building). base fills the first level; mid fills the rest (Y-only floor-height scaling);
    /// top rests above at actual size. Do nothing if both base and mid are missing
    /// (top alone would leave the jib on the ground).
    /// </summary>
    private static ConstructionCraneAnimator.Placement AddCrane(Vector2[] footprint, string prefix, float visualVariant, float visualVariant2,
        float floorHeight, int builtFloors,
        string basePart, string midPart, string topPart,
        List<CombineInstance> combineInstances, List<Material> allMaterials, List<Mesh> temporaryMeshes, bool animateCrane)
    {
        using var scope = craneMarker.Auto();
        GameObject baseModule = BuildingMeshUtils.GetPartWithCommonFallback(prefix, basePart, visualVariant);
        GameObject midModule = BuildingMeshUtils.GetPartWithCommonFallback(prefix, midPart, visualVariant);
        GameObject topModule = BuildingMeshUtils.GetPartWithCommonFallback(prefix, topPart, visualVariant);

        if (baseModule == null && midModule == null)
        {
            UnityLog.If(LocalConstants.UNITY_LOG_BUILDING, $"[CBMB] クレーン: {basePart} / {midPart} パーツなし (prefix={prefix})。クレーンをスキップします。");
            return null;
        }

        ComputeMachinePlacement(footprint, visualVariant2, out Vector2 xzOffset, out Quaternion rotation);

        int totalLevels = builtFloors + LocalConstants.CONSTRUCTION_CRANE_EXTRA_LEVELS;
        float stackY = 0f;
        int remainingLevels = totalLevels;

        // Stack crane parts with alignByOrigin=true, assuming origin (y=0) is the connection point (bottom).
        // This aligns connections precisely even for top parts projecting below the origin, avoiding gaps between levels.
        if (baseModule != null)
        {
            BuildingMeshUtils.AddStackedModule(baseModule, stackY, floorHeight,
                combineInstances, allMaterials, temporaryMeshes, xzOffset, rotation, alignByOrigin: true);
            stackY += floorHeight;
            remainingLevels--;
        }

        if (midModule != null)
        {
            for (int i = 0; i < remainingLevels; i++)
            {
                BuildingMeshUtils.AddStackedModule(midModule, stackY, floorHeight,
                    combineInstances, allMaterials, temporaryMeshes, xzOffset, rotation, alignByOrigin: true);
                stackY += floorHeight;
            }
        }

        if (topModule != null)
        {
            // For rendering-only rotation, separate the top, whose origin is the connection point, from the combined body.
            if (animateCrane)
                return new ConstructionCraneAnimator.Placement(topModule,
                    new Vector3(xzOffset.x, stackY, xzOffset.y), rotation);

            // Keep top at actual size without scaling; place origin (=top of the highest mid=connection point) at stackY.
            BuildingMeshUtils.AddStackedModule(topModule, stackY, null,
                combineInstances, allMaterials, temporaryMeshes, xzOffset, rotation, alignByOrigin: true);
        }
        return null;
    }

    /// <summary>
    /// Place one actual-size machine (e.g. demolition excavator) on the site top at topY (the rubble bed during demolition).
    /// Do not stack levels or scale Y as for cranes. Position/orientation use the same seeded logic as cranes.
    /// Do nothing if the part is absent (optional).
    /// </summary>
    private static void AddRoofMachine(Vector2[] footprint, string prefix, float visualVariant, float visualVariant2,
        float topY, string machinePart,
        List<CombineInstance> combineInstances, List<Material> allMaterials, List<Mesh> temporaryMeshes)
    {
        using var scope = roofMachineMarker.Auto();
        GameObject machineModule = BuildingMeshUtils.GetPartWithCommonFallback(prefix, machinePart, visualVariant);
        if (machineModule == null)
        {
            UnityLog.If(LocalConstants.UNITY_LOG_BUILDING, $"[CBMB] 屋上建機: {machinePart} パーツなし (prefix={prefix})。建機をスキップします。");
            return;
        }

        ComputeMachinePlacement(footprint, visualVariant2, out Vector2 xzOffset, out Quaternion rotation);

        // fitHeight=null avoids Y scaling; alignByOrigin=true places model origin (y=0)=contact point on the top surface.
        BuildingMeshUtils.AddStackedModule(machineModule, topY, null,
            combineInstances, allMaterials, temporaryMeshes, xzOffset, rotation, alignByOrigin: true);
    }
}
