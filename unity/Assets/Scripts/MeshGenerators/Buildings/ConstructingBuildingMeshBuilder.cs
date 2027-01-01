using UnityEngine;
using System.Collections.Generic;
using GeneratedModels;

/// <summary>
/// Construction-site mesh generator for constructing (STATUS_CONSTRUCTING) / demolishing (STATUS_DEMOLISHING) buildings.
/// BuildingMeshBuilder.Generate dispatches here by status before any model_type handling,
/// regardless of model_type (never generates the completed mesh).
///
/// Construction and demolition share the dirt, scaffolding rings, and site top; parts, machinery, and what stands on the top
/// are encapsulated in <see cref="ConstructionSiteProfile"/> (passed to the constructor), allowing one builder to serve both states.
///
/// Every site: a dirt ground panel over the whole site (parcel polygon, or footprint if unavailable), drawn by the same rule as
/// site ground panels (ModularBodyBuilder.AppendGroundPanel), the profile's hoarding around it through every stage, and, for
/// model_type values supporting slopes, the footprint's foundation (dirt until the building's own body stands on its concrete one).
///
/// Construction draws what <see cref="ConstructionSiteStage.Construction"/> stands at the progress, by the site's kind:
/// - Earthworks (every kind's first stage; to the end for <see cref="SiteKind.Earthwork"/>): earthwork machines scattered over the
///   whole site, the footprint included. Where a structure is to stand (every kind but <see cref="SiteKind.Earthwork"/>), pile
///   drivers stand on the footprint.
/// - <see cref="SiteKind.Building"/> / <see cref="SiteKind.Tower"/>: bottom to top, the finished floors of the building's own body
///   (ModularBuildingMeshBuilder.GenerateShell; the whole body with its roof once all floors are finished).
///   上部の施工階は高層ビルではコンクリートの床と柱、それ以外では足場と鉄骨を積み上げる。
///   All of these stand on the outline of the body's walls, which is set back from the footprint for the entrance and exterior stairs.
///   Machinery and materials are scattered over the parcel outside the scaffolding.
/// - <see cref="SiteKind.Facility"/>: the share of the completed plan's units (OpenSpaceBuildingMeshBuilder.BuildStanding) or wings
///   (MashupBuildingMeshBuilder.AppendStanding) matching progress, the earthwork machines on the ground they leave open, and
///   tower cranes standing from the ground. Ports and depots have no units and keep the machines and cranes only.
/// - <see cref="SiteKind.Prebuilt"/>: the building's own under-construction model with machinery around it; without the model,
///   earthworks to the end.
///
/// Demolition keeps scaffolding around the floors still standing (at least one), the slab of the floor being broken one floor
/// below the scaffolding top covered with its debris (CollapsedBuildingMeshBuilder, confined to the footprint), and an excavator
/// on it. Only where the footprint is one building's outline; other sites are dirt only, and a cluster of huts
/// keeps the huts not yet taken down.
///
/// Part fallbacks: a{variant} → b{bd_type} (existing prefix resolution) → standard parts.
/// Models/Buildings/common/（BuildingMeshUtils.GetPartWithCommonFallback）。
/// The site top takes its material from the standard part only.
/// Optional assets keep rendering functional even if part/material assets are missing
/// (skip scaffolding/machinery; render dirt with fallback materials).
///
/// Progress uses API construction_progress (= percentage of procured construction volume, calculated by the server).
/// The render reuse key holds what the site stands at the progress (<see cref="SiteKey"/>), not the progress itself, so a site is
/// rebuilt only when a new progress stands something else.
///
/// Known simplifications:
/// - MODEL_PORT sites include coastline, so dirt may be rendered above sea level.
/// </summary>
public class ConstructingBuildingMeshBuilder : IBuildingMeshGenerator
{
    private static readonly StageMarker scaffoldMarker = new StageMarker("Building.Site.Scaffold");
    private static readonly StageMarker craneMarker = new StageMarker("Building.Site.Crane");
    private static readonly StageMarker pileDriverMarker = new StageMarker("Building.Site.PileDriver");
    private static readonly StageMarker roofMachineMarker = new StageMarker("Building.Site.RoofMachine");
    private static readonly StageMarker frameMarker = new StageMarker("Building.Site.Frame");
    private static readonly StageMarker debrisMarker = new StageMarker("Building.Site.Debris");

    private const int MAX_FRAME_BAYS = 12;       // Wide sites stretch the beams instead of multiplying columns (bounds vertices per site).
    private const int FAR_FRAME_BAYS = 2;        // 遠景は外周と中央の柱だけで、骨組みの開いた輪郭を残す。
    private const float DEBRIS_STOREY_MAX = 4f;  // Tallest storey (m) counted as floor debris; a prebuilt building's single floor is its whole height.
    private const string FAR_SUFFIX = "_far";    // Suffix of the crane parts' distant models.
    private static readonly StageMarker combineMarker = new StageMarker("Building.Site.Combine");

    private readonly ConstructionSiteProfile profile;

    /// <summary>What one generation adds to: the combine lists, and the crane tops left out of them for animation (null combines them).</summary>
    private sealed class Site
    {
        public readonly List<CombineInstance> Instances = new List<CombineInstance>();
        public readonly List<Material> Materials = new List<Material>();
        public readonly List<Mesh> Temporary = new List<Mesh>();
        public List<ConstructionCraneAnimator.Placement> CraneTops;
        public BuildingMeshParts FarParts;
        public List<InstancedPartRenderer.Instance> Lights;
        public int BuildingId;
        /// <summary>Highest thing standing (local Y), for the collider.</summary>
        public float Top;

        public void Append(BuildingMeshResult result)
        {
            if (result?.Mesh == null) return;
            Temporary.Add(result.Mesh);
            for (int subIndex = 0; subIndex < result.Mesh.subMeshCount; subIndex++)
            {
                Instances.Add(new CombineInstance { mesh = result.Mesh, subMeshIndex = subIndex, transform = Matrix4x4.identity });
                Materials.Add(result.Materials != null && subIndex < result.Materials.Length ? result.Materials[subIndex] : null);
            }
        }
    }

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

        int floors = Mathf.Max(1, buildingData.floors ?? 1);
        float floorHeight = BuildingMeshUtils.GetFloorHeight(buildingData);
        ConstructionSiteStage stage = ResolveStage(modelType, floors, Progress01(buildingData));

        var site = new Site
        {
            CraneTops = animateCrane ? new List<ConstructionCraneAnimator.Placement>() : null,
            Lights = InstancedPartRenderer.Sink,
            BuildingId = buildingData.agent_id,
        };
        Material dirtMaterial = BuildingMeshBuilder.GetConstructionDirtMaterial();

        // --- 1. Site dirt, and the profile's hoarding around it (through every stage) ---
        ModularBodyBuilder.AppendGroundPanel(dirtPolygon, dirtMaterial, centerPointWorld, isDynamic,
            site.Instances, site.Materials, site.Temporary);
        if (profile.HoardingWallPart != null)
        {
            AddWorkLights(site.Lights, dirtPolygon, centerPointWorld);
            ModularBodyBuilder.GenerateEnclosure(
                BuildingMeshUtils.GetPartWithCommonFallback(BuildingMeshUtils.ResolveModelNaming(buildingData).Prefix,
                    profile.HoardingWallPart, buildingData.visual_variant),
                dirtPolygon, centerPointWorld, isDynamic, site.Instances, site.Materials, site.Temporary);
        }

        // --- 2. What stands on it ---
        Mesh standingCollider = null;
        bool hasBody = false;
        if (profile.ShrinksWithProgress)
        {
            // Only where the footprint is one building's outline. Ground assets (fields/gardens), quays, depots, and sites drawn from
            // a placement plan are dirt only, except a cluster of huts, which comes down hut by hut.
            if (footprint != null && modelType == Constants.MODEL_HUTS)
            {
                BuildingMeshResult huts = OpenSpaceBuildingMeshBuilder.BuildStanding(buildingData, modelType, stage.StandingShare, centerPointWorld);
                site.Append(huts);
                standingCollider = huts?.ColliderMesh;
            }
            else if (footprint != null && BuildingMeshBuilder.IsOneStructure(modelType))
            {
                AddStructure(buildingData, stage, footprint, parcelFootprint, floorHeight, centerPointWorld, isDynamic, site);
            }
        }
        else if (footprint != null)
        {
            if (stage.Groundwork)
            {
                AddGroundwork(buildingData, stage.Kind, footprint, dirtPolygon, centerPointWorld, isDynamic, site);
            }
            else if (stage.Kind == SiteKind.Facility)
            {
                standingCollider = AddFacility(buildingData, modelType, stage, footprint, dirtPolygon, centerPointWorld, isDynamic, site);
            }
            else if (stage.Kind == SiteKind.Prebuilt)
            {
                site.Top = PreBuiltBuildingMeshBuilder.AppendSiteModel(buildingData, profile.PrebuiltSitePart, footprint,
                    site.Instances, site.Materials, site.Temporary);
                if (site.Top > 0f)
                {
                    ModularBodyBuilder.GenerateCommonScatter(profile.GroundPartSeries, parcelFootprint, footprint, false, null,
                        buildingData.visual_variant2, centerPointWorld, isDynamic, site.Instances, site.Materials, site.Temporary);
                }
                else
                {
                    AddGroundwork(buildingData, stage.Kind, footprint, dirtPolygon, centerPointWorld, isDynamic, site);
                }
            }
            else
            {
                if (stage.FinishedFloors > 0)
                {
                    BuildingMeshResult shell = ModularBuildingMeshBuilder.GenerateShell(buildingData, stage.FinishedFloors);
                    site.Append(shell);
                    if (shell?.ColliderMesh != null) Object.Destroy(shell.ColliderMesh);
                    hasBody = shell != null;
                }
                AddStructure(buildingData, stage, footprint, parcelFootprint, floorHeight, centerPointWorld, isDynamic, site);
            }
        }

        // --- 3. Foundation (slope base). Same footprint extrusion as completed buildings, with dirt material ---
        // model_type values without completed foundations (GROUND / PORT / PREBUILT) also omit them during construction
        // (so foundation presence stays consistent when construction completes).
        if (!hasBody && footprint != null && BuildingMeshBuilder.IsApplicableModelType(modelType))
        {
            Mesh foundationMesh = BuildingMeshBuilder.GenerateFoundationMesh(footprint, centerPointWorld);
            if (foundationMesh != null)
            {
                site.Instances.Add(new CombineInstance { mesh = foundationMesh, subMeshIndex = 0, transform = Matrix4x4.identity });
                site.Materials.Add(dirtMaterial);
                site.Temporary.Add(foundationMesh);
            }
        }

        if (site.Instances.Count == 0 && !BuildingExteriorRenderer.HasCapturedWork)
        {
            foreach (Mesh temp in site.Temporary)
            {
                Object.Destroy(temp);
            }
            if (standingCollider != null) Object.Destroy(standingCollider);
            return new BuildingMeshResult(new Mesh(), null);
        }

        // --- 4. Combine ---
        Mesh finalMesh = new Mesh();
        finalMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        using (combineMarker.Auto())
        {
            // Dirt-only sites have nothing to combine until the deferred dirt panel is built.
            if (site.Instances.Count > 0) finalMesh.CombineMeshes(site.Instances.ToArray(), false, true);
            finalMesh.RecalculateNormals();
            finalMesh.RecalculateBounds();
        }

        foreach (Mesh temp in site.Temporary)
        {
            Object.Destroy(temp);
        }

        // --- 5. Collider ---
        // Use the box of what stands for picking. Crane protrusions may remain outside the pickable area.
        // Prebuilt buildings keep their completed picking volume (full parcel × fixed height) so tall site models
        // or single-floor full-height height_per_floor values do not create oversized blocks.
        // Standing units are picked as when completed: by the site's surface and each unit.
        Mesh colliderMesh = standingCollider
            ?? (modelType == Constants.MODEL_PREBUILT
                ? PreBuiltBuildingMeshBuilder.GenerateCollider(parcelFootprint, footprint)
                : BuildingMeshBuilder.GenerateColliderMesh(footprint ?? dirtPolygon, Mathf.Max(site.Top, floorHeight)));

        var result = new BuildingMeshResult(finalMesh, site.Materials.ToArray(), colliderMesh) { CraneTops = site.CraneTops };
        return BuildingMeshBuilder.MergeSubMeshes(result);
    }

    /// <summary>
    /// 遠景でも土は敷地全体に敷く。施設では敷地自体に高さを持たせない。
    /// </summary>
    public BuildingMeshResult GenerateFar(BuildingSummary buildingData, bool separateExterior = false)
    {
        Vector2[] footprint = buildingData.polygonArray is { Length: >= 3 } ? BuildingMeshUtils.GetFootprint(buildingData) : null;
        Vector2[] ground = BuildingMeshUtils.ResolveParcelContext(buildingData, out _, out Vector3 center) ?? footprint;
        if (ground == null) return new BuildingMeshResult(new Mesh(), null);

        int floors = Mathf.Max(1, buildingData.floors ?? 1);
        float floorHeight = BuildingMeshUtils.GetFloorHeight(buildingData);
        int modelType = BuildingMeshBuilder.GetModelType(buildingData);
        ConstructionSiteStage stage = ResolveStage(modelType, floors, Progress01(buildingData));
        var parts = new BuildingMeshParts();
        var site = new Site
        {
            FarParts = parts,
            Lights = separateExterior ? new List<InstancedPartRenderer.Instance>() : null,
            BuildingId = buildingData.agent_id,
        };
        AddWorkLights(site.Lights, ground, center);
        float Ground(Vector2 at) => Utils.GetGroundHeight(new Vector3(center.x + at.x, 1000f, center.z + at.y)) - center.y;
        FarBuildingMeshBuilder.AddGround(ground, BuildingMeshBuilder.GetConstructionDirtMaterial(), Ground, parts, ModularBodyBuilder.GROUND_UV_SCALE);
        if (footprint != null && !stage.Groundwork)
        {
            string prefix = BuildingMeshUtils.GetGlbPrefix1(buildingData);
            if (stage.Kind == SiteKind.Facility)
            {
                FarBuildingMeshBuilder.AddPlacements(buildingData, modelType, prefix, Ground, parts, stage.StandingShare);
                AddSiteCranes(buildingData, ground, center, site);
            }
            else if (stage.Kind is SiteKind.Building or SiteKind.Tower)
            {
                AddFarStructure(buildingData, stage, footprint, prefix, floorHeight, site);
            }
        }

        Mesh collider = BuildingMeshBuilder.GenerateColliderMesh(footprint ?? ground, Mathf.Max(1, stage.DeckFloor) * floorHeight);
        return BuildingMeshBuilder.MergeSubMeshes(new BuildingMeshResult(parts.ToMesh(), parts.materials.ToArray(), collider) { Scatter = site.Lights });
    }

    private void AddFarStructure(BuildingSummary data, ConstructionSiteStage stage, Vector2[] footprint, string prefix,
        float floorHeight, Site site)
    {
        var parts = site.FarParts;
        float finishedY = stage.FinishedFloors * floorHeight;
        if (stage.FinishedFloors > 0 && !FarBuildingMeshBuilder.AddWhole(data, prefix, finishedY, parts))
        {
            BuildingMeshBuilder.AppendExtrudedFootprint(footprint, finishedY, Vector3.zero, parts.vertices,
                parts.TrianglesFor(BuildingMeshBuilder.GetCommonConcreteMaterial()));
            while (parts.uvs.Count < parts.vertices.Count) parts.uvs.Add(Vector2.zero);
        }
        if (stage.HasScaffold)
        {
            var wall = BuildingMeshUtils.GetPartWithCommonFallback(prefix, profile.ScaffoldWallPart, data.visual_variant);
            AddFarScaffold(footprint, stage, floorHeight, ModuleMaterials(wall), parts);
        }
        if (!stage.Cranes && stage.FrameLevels == 0) return;
        Vector2[] body = ModularBuildingMeshBuilder.ResolveBodyOutline(data, footprint);
        AddUpperStructure(data, stage, body, prefix, floorHeight, site);
    }

    // 遠景では細いパイプが消えるため、足場の暗い色を側面に広げ、シートの色で階の境と天面を示す。
    private static void AddFarScaffold(Vector2[] footprint, ConstructionSiteStage stage, float floorHeight,
        Material[] materials, BuildingMeshParts parts)
    {
        Material pipe = null, sheet = null;
        if (materials != null)
        {
            foreach (Material material in materials)
            {
                if (material == null) continue;
                if (material.name.Contains("PIPE")) pipe = material;
                else sheet ??= material;
            }
        }
        sheet ??= pipe ?? BuildingMeshBuilder.GetCommonConcreteMaterial();
        var sides = parts.TrianglesFor(pipe ?? sheet);
        var seams = parts.TrianglesFor(sheet);
        for (int i = 0; i < footprint.Length; i++)
        {
            Vector2 a = footprint[i], b = footprint[(i + 1) % footprint.Length];
            float width = Vector2.Distance(a, b);
            void Edge(float y)
            {
                parts.vertices.Add(new Vector3(a.x, y, a.y));
                parts.vertices.Add(new Vector3(b.x, y, b.y));
                parts.uvs.Add(new Vector2(0, y));
                parts.uvs.Add(new Vector2(width, y));
            }
            void Band(float y, List<int> triangles)
            {
                int first = parts.vertices.Count - 2;
                Edge(y);
                triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 1);
                triangles.Add(first + 1); triangles.Add(first + 2); triangles.Add(first + 3);
            }
            Edge(stage.FinishedFloors * floorHeight);
            for (int floor = stage.FinishedFloors; floor < stage.ScaffoldTop; floor++)
            {
                Band((floor + .9f) * floorHeight, sides);
                Band((floor + 1) * floorHeight, seams);
            }
        }
        BuildingMeshBuilder.AddHorizontalSurface(parts.vertices, seams, footprint, BuildingMeshBuilder.TriangulateOrFan(footprint),
            stage.ScaffoldTop * floorHeight, true);
        for (int i = parts.uvs.Count; i < parts.vertices.Count; i++)
            parts.uvs.Add(new Vector2(parts.vertices[i].x, parts.vertices[i].z));
    }

    /// <summary>
    /// Reuse key fragment of the site: what it stands at its progress. Progresses that stand the same things share it, so the drawn
    /// site is kept. Units and wings follow the same construction progress at every LOD.
    /// </summary>
    public string SiteKey(BuildingSummary buildingData, DrawLod lod)
    {
        int modelType = BuildingMeshBuilder.GetModelType(buildingData);
        ConstructionSiteStage stage = ResolveStage(modelType, Mathf.Max(1, buildingData.floors ?? 1), Progress01(buildingData));
        bool standsUnits = profile.ShrinksWithProgress ? lod != DrawLod.Far && modelType == Constants.MODEL_HUTS
            : stage.Kind == SiteKind.Facility && !stage.Groundwork;
        int units = standsUnits ? ConstructionSiteStage.StandingCount(stage.StandingShare, UnitCount(buildingData, modelType)) : -1;
        return string.Join(",", stage.Groundwork ? 1 : 0, stage.FinishedFloors, stage.ScaffoldTop, stage.FrameLevels, stage.Cranes ? 1 : 0, units);
    }

    /// <summary>Units or wings of the completed plan that a site stands one by one (none for ports and depots).</summary>
    private static int UnitCount(BuildingSummary buildingData, int modelType)
    {
        if (modelType == Constants.MODEL_MASHUP) return MashupBuildingMeshBuilder.WingCount(buildingData);
        return OpenSpaceLayout.IsFacilityModel(modelType) ? OpenSpaceBuildingMeshBuilder.UnitCount(buildingData, modelType) : 0;
    }

    private static float Progress01(BuildingSummary buildingData)
    {
        return Mathf.Clamp01(GeneratedModelUtils.ToFloat(buildingData.construction_progress) / 100f);
    }

    private ConstructionSiteStage ResolveStage(int modelType, int floors, float progress01)
    {
        // Demolition keeps at least one level, making the site visible to the end.
        return profile.ShrinksWithProgress
            ? ConstructionSiteStage.Demolition(Mathf.Clamp(Mathf.CeilToInt((1f - progress01) * floors), 1, floors), 1f - progress01)
            : ConstructionSiteStage.Construction(modelType, floors, progress01);
    }

    /// <summary>
    /// A site where nothing stands yet: pile drivers on the footprint where a structure is to stand, and the earthwork machines
    /// around them.
    /// </summary>
    private void AddGroundwork(BuildingSummary buildingData, SiteKind kind, Vector2[] footprint, Vector2[] dirtPolygon,
        Vector3 centerPointWorld, bool isDynamic, Site site)
    {
        string prefix = BuildingMeshUtils.ResolveModelNaming(buildingData).Prefix;
        List<Vector2[]> pileDrivers = kind != SiteKind.Earthwork ? AddPileDrivers(buildingData, prefix, footprint, centerPointWorld, site) : null;
        AddEarthworks(buildingData, footprint, dirtPolygon, pileDrivers, centerPointWorld, isDynamic, site);
    }

    /// <summary>
    /// Pile drivers on the footprint: one per CONSTRUCTION_PILE_DRIVER_AREA (one at least), each at its own terrain height and facing
    /// its own direction, seeded by visual_variant2. A footprint smaller than that area gets a machine scaled down with its side length.
    /// Return the ground each occupies, for the machines scattered around them.
    /// </summary>
    private List<Vector2[]> AddPileDrivers(BuildingSummary buildingData, string prefix, Vector2[] footprint, Vector3 centerPointWorld, Site site)
    {
        using var scope = pileDriverMarker.Auto();
        var occupied = new List<Vector2[]>();
        GameObject module = BuildingMeshUtils.GetPartWithCommonFallback(prefix, profile.PileDriverPart, buildingData.visual_variant);
        Mesh mesh = BuildingMeshUtils.CombineModuleMeshes(module, out _);
        if (mesh == null) return occupied;
        Bounds bounds = mesh.bounds;
        Object.Destroy(mesh);

        float areaShare = Mathf.Abs(PolygonUtils.SignedArea(footprint)) / LocalConstants.CONSTRUCTION_PILE_DRIVER_AREA;
        int count = Mathf.Clamp(Mathf.FloorToInt(areaShare), 1, LocalConstants.CONSTRUCTION_PILE_DRIVER_MAX);
        float scale = Mathf.Clamp(Mathf.Sqrt(areaShare), LocalConstants.CONSTRUCTION_PILE_DRIVER_MIN_SCALE, 1f);
        var scaled = new Bounds(bounds.center * scale, bounds.size * scale);
        float height = BuildingMeshUtils.StackedHeightByOrigin(module) * scale;
        int seed = Mathf.FloorToInt(Mathf.Clamp01(buildingData.visual_variant2) * 1000000f);
        List<Vector2> positions = CranePositions(footprint, count, buildingData.visual_variant2);
        for (int i = 0; i < positions.Count; i++)
        {
            Vector2 at = positions[i];
            Quaternion rotation = Quaternion.Euler(0f, CollapsedBuildingMeshBuilder.Hash01(seed, i, 0, 41) * 360f, 0f);
            float groundY = Utils.GetGroundHeight(new Vector3(centerPointWorld.x + at.x, 1000f, centerPointWorld.z + at.y)) - centerPointWorld.y;
            BuildingMeshUtils.AddStackedModule(module, groundY, height, site.Instances, site.Materials, site.Temporary,
                at, rotation, alignByOrigin: true, planScale: new Vector3(scale, 1f, scale));
            occupied.Add(PortLayout.RotatedRect(at, rotation, scaled));
        }
        return occupied;
    }

    /// <summary>Earthwork machines over the whole site, the footprint included, clear of what already stands (standing; may be null).</summary>
    private void AddEarthworks(BuildingSummary buildingData, Vector2[] footprint, Vector2[] dirtPolygon, List<Vector2[]> standing,
        Vector3 centerPointWorld, bool isDynamic, Site site)
    {
        ModularBodyBuilder.GenerateCommonScatter(profile.GroundworkPartSeries, dirtPolygon, footprint, true, standing,
            buildingData.visual_variant2, centerPointWorld, isDynamic, site.Instances, site.Materials, site.Temporary);
    }

    /// <summary>
    /// A facility's standing units or wings, the earthwork machines around them, and the site's tower cranes.
    /// Return the collider of a plan's standing units (the site's surface and each unit), null for sites without one.
    /// </summary>
    private Mesh AddFacility(BuildingSummary buildingData, int modelType, ConstructionSiteStage stage, Vector2[] footprint, Vector2[] dirtPolygon,
        Vector3 centerPointWorld, bool isDynamic, Site site)
    {
        var standing = new List<Vector2[]>();
        Mesh collider = null;
        if (modelType == Constants.MODEL_MASHUP)
        {
            site.Top = MashupBuildingMeshBuilder.AppendStanding(buildingData, stage.StandingShare, centerPointWorld,
                site.Instances, site.Materials, site.Temporary, standing);
        }
        else if (OpenSpaceLayout.IsFacilityModel(modelType))
        {
            BuildingMeshResult units = OpenSpaceBuildingMeshBuilder.BuildStanding(buildingData, modelType, stage.StandingShare, centerPointWorld, standing);
            site.Append(units);
            collider = units?.ColliderMesh;
        }
        AddEarthworks(buildingData, footprint, dirtPolygon, standing, centerPointWorld, isDynamic, site);
        AddSiteCranes(buildingData, dirtPolygon, centerPointWorld, site);
        return collider;
    }

    /// <summary>
    /// One building's structure above its finished floors: scaffolding, the site top with what the profile stands on it, and the
    /// machinery and materials on the parcel's vacant land clear of the scaffolding.
    /// The structure stands on the outline of the body's walls (ModularBuildingMeshBuilder.ResolveBodyOutline), flush with the finished
    /// floors below it; the scatter keeps clear of the whole footprint, where the entrance and exterior stairs stand.
    /// </summary>
    private void AddStructure(BuildingSummary buildingData, ConstructionSiteStage stage, Vector2[] footprint, Vector2[] parcelFootprint,
        float floorHeight, Vector3 centerPointWorld, bool isDynamic, Site site)
    {
        string prefix = BuildingMeshUtils.ResolveModelNaming(buildingData).Prefix;
        float visualVariant = buildingData.visual_variant;
        Vector2[] body = ModularBuildingMeshBuilder.ResolveBodyOutline(buildingData, footprint);

        float scaffoldDepth = stage.HasScaffold
            ? AddScaffoldRings(body, prefix, visualVariant, floorHeight, stage.FinishedFloors, stage.ScaffoldTop, site)
            : 0f;
        ModularBodyBuilder.GenerateCommonScatter(profile.GroundPartSeries, parcelFootprint,
            scaffoldDepth > 0f ? BuildingMeshUtils.OffsetPolygonOutward(footprint, scaffoldDepth) : footprint, false, null,
            buildingData.visual_variant2, centerPointWorld, isDynamic, site.Instances, site.Materials, site.Temporary);

        float topY = (profile.BreaksTopFloor ? stage.ScaffoldTop - 1 : stage.ScaffoldTop) * floorHeight;
        site.Top = stage.TopFloor * floorHeight;
        if (profile.BreaksTopFloor)
        {
            float debrisBed = AddFloorDebris(body, floorHeight, buildingData.agent_id, topY, site);
            AddRoofMachine(body, prefix, visualVariant, buildingData.visual_variant2, topY + debrisBed, profile.RoofMachinePart, site);
        }
        AddUpperStructure(buildingData, stage, body, prefix, floorHeight, site);

        // Close the site top with a panel shaped like the body's outline (ceil material).
        // Scaffolding rings are hollow; without this, the interior is visible from above.
        if (stage.HasScaffold) AddConstructionCeil(body, topY, profile.CeilPart, site);
    }

    // クレーンの設置面は鉄骨の下、高層ビルでは最上段の床。遠景も同じ高さで組み立てる。
    private void AddUpperStructure(BuildingSummary data, ConstructionSiteStage stage, Vector2[] body, string prefix,
        float floorHeight, Site site)
    {
        if (stage.FrameLevels == 0 && !stage.Cranes) return;
        float topY = stage.DeckFloor * floorHeight;
        if (stage.Kind == SiteKind.Tower)
        {
            using var scope = frameMarker.Auto();
            var parts = site.FarParts ?? new BuildingMeshParts();
            TowerConstructionMesh.Append(body, stage, floorHeight, site.FarParts != null, parts, site.Lights);
            if (site.FarParts == null) site.Append(new BuildingMeshResult(parts.ToMesh(), parts.materials.ToArray()));
        }
        else
        {
            AddFrame(body, prefix, data.visual_variant, topY, stage.FrameLevels, floorHeight, (data.floors ?? 1) * floorHeight, site);
        }
        if (stage.Cranes) AddBuildingCranes(data, body, topY, site);
    }

    // ------------------------------------------------------------------
    // Scaffolding.
    // ------------------------------------------------------------------

    /// <summary>
    /// Generate/register the scaffolding levels from startFloor up to builtFloors (profile wall/corner parts) and the profile's top ring on them.
    /// Use the same wall/corner placement logic as normal buildings (ModularBodyBuilder.GenerateScaffoldSegments)
    /// directly on the footprint. Do nothing if no wall part exists. Return the width the scaffolding occupies outside the footprint (m).
    /// </summary>
    private float AddScaffoldRings(Vector2[] footprint, string prefix, float visualVariant,
        float floorHeight, int startFloor, int builtFloors, Site site)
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
            floorHeight, startFloor, builtFloors, site.Instances, site.Materials, site.Temporary);
        return ModularBodyBuilder.WallPartDepth(wallModule);
    }

    private static Material[] ModuleMaterials(GameObject module)
        => module != null ? BuildingMeshUtils.GetModuleMaterials(module) : null;

    /// <summary>
    /// Erect levels of the structural frame from the site top, one per floor height (profile frame parts; do nothing if the profile or the folders have none).
    /// Columns stand on a grid along the footprint's longest edge, at the grid points inside the footprint; beams join
    /// neighboring columns. The beam part's authored length sets the bay: each direction fits whole bays to the footprint's
    /// extent, inset by the column so the outer columns stand inside the footprint's line, and beams stretch in X to the fitted bay.
    /// Parts stay at actual height, whatever the floor height, and are shortened only where they would rise above the roof (roofY).
    /// </summary>
    private void AddFrame(Vector2[] footprint, string prefix, float visualVariant, float topY, int levels, float floorHeight, float roofY, Site site)
    {
        if (levels < 1 || profile.FrameColumnPart == null || profile.FrameBeamPart == null) return;
        using var scope = frameMarker.Auto();
        System.Action<Matrix4x4> FramePart(string name, out Bounds bounds)
        {
            var model = BuildingMeshUtils.GetPartWithCommonFallback(prefix, name, visualVariant);
            if (site.FarParts != null) return FarBuildingMeshBuilder.PartPlacer(model, site.FarParts, out bounds);
            Mesh mesh = BuildingMeshUtils.CombineModuleMeshes(model, out Material[] materials);
            bounds = mesh != null ? mesh.bounds : default;
            if (mesh == null) return null;
            site.Temporary.Add(mesh);
            return transform =>
            {
                for (int subIndex = 0; subIndex < mesh.subMeshCount; subIndex++)
                {
                    site.Instances.Add(new CombineInstance { mesh = mesh, subMeshIndex = subIndex, transform = transform });
                    site.Materials.Add(materials != null && materials.Length > 0
                        ? materials[Mathf.Min(subIndex, materials.Length - 1)]
                        : BuildingMeshBuilder.GetDefaultBuildingMaterial());
                }
            };
        }
        var column = FramePart(profile.FrameColumnPart, out Bounds columnBounds);
        var beam = FramePart(profile.FrameBeamPart, out Bounds beamBounds);
        if (column == null || beam == null) return;

        void Place(System.Action<Matrix4x4> append, float height, Vector2 position, Vector2 direction, float lengthScale)
        {
            for (int level = 0; level < levels; level++)
            {
                float baseY = topY + level * floorHeight;
                // Rotation taking the part's X to direction. Parts stand on their origin, so scaling Y keeps their foot on the level.
                Matrix4x4 transform = Matrix4x4.TRS(new Vector3(position.x, baseY, position.y),
                    Quaternion.LookRotation(new Vector3(-direction.y, 0f, direction.x), Vector3.up),
                    new Vector3(lengthScale, Mathf.Min(1f, (roofY - baseY) / height), 1f));
                append(transform);
            }
        }

        float inset = Mathf.Max(columnBounds.extents.x, columnBounds.extents.z);
        PlaceFrameGrid(footprint, beamBounds.size.x, inset, site.FarParts != null,
            (p, axis) => Place(column, columnBounds.max.y, p, axis, 1f),
            (p, axis, scale) => Place(beam, beamBounds.max.y, p, axis, scale));
    }

    // 鉄骨もコンクリート柱も最長辺にそろえる。床が梁を兼ねるときは柱の位置だけを使う。
    internal static void PlaceFrameGrid(Vector2[] footprint, float bay, float inset, bool far,
        System.Action<Vector2, Vector2> column, System.Action<Vector2, Vector2, float> beam = null)
    {
        CollapsedBuildingMeshBuilder.LongestEdgeFrame(footprint, out Vector2 along, out Vector2 across,
            out float minA, out float maxA, out float minB, out float maxB);
        float spanA = maxA - minA - 2f * inset, spanB = maxB - minB - 2f * inset;
        if (bay <= 0f || spanA <= 0f || spanB <= 0f) return;
        int maxBays = far ? FAR_FRAME_BAYS : MAX_FRAME_BAYS;
        int baysA = Mathf.Clamp(Mathf.RoundToInt(spanA / bay), 1, maxBays);
        int baysB = Mathf.Clamp(Mathf.RoundToInt(spanB / bay), 1, maxBays);
        var points = new Vector2?[baysA + 1, baysB + 1];
        for (int ia = 0; ia <= baysA; ia++)
        for (int ib = 0; ib <= baysB; ib++)
        {
            Vector2 p = along * (minA + inset + spanA * ia / baysA) + across * (minB + inset + spanB * ib / baysB);
            if (PolygonUtils.Contains(footprint, p)) points[ia, ib] = p;
        }
        for (int ia = 0; ia <= baysA; ia++)
        {
            for (int ib = 0; ib <= baysB; ib++)
            {
                if (points[ia, ib] is not Vector2 p) continue;
                column(p, along);
                if (beam == null) continue;
                if (ia < baysA && points[ia + 1, ib] is Vector2 nextA)
                    beam((p + nextA) * .5f, along, spanA / baysA / bay);
                if (ib < baysB && points[ia, ib + 1] is Vector2 nextB)
                    beam((p + nextB) * .5f, across, spanB / baysB / bay);
            }
        }
    }

    /// <summary>
    /// Lay the debris of the floor being broken on the site top: one storey's worth of collapse debris
    /// (CollapsedBuildingMeshBuilder), held inside the footprint by the walls and scaffolding still standing around it.
    /// Broken columns are close-up detail, as in a collapse. The seed (agent_id) keeps the layout as floors come down.
    /// Return the rubble bed's height above the top, where machinery stands.
    /// </summary>
    private static float AddFloorDebris(Vector2[] footprint, float floorHeight, int seed, float topY, Site site)
    {
        List<CombineInstance> combineInstances = site.Instances;
        List<Material> allMaterials = site.Materials;
        List<Mesh> temporaryMeshes = site.Temporary;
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
    private static void AddConstructionCeil(Vector2[] footprint, float height, string ceilPartName, Site site)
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

        site.Instances.Add(new CombineInstance { mesh = ceilMesh, subMeshIndex = 0, transform = Matrix4x4.identity });
        site.Materials.Add(ceilMat);
        site.Temporary.Add(ceilMesh);
    }

    // ------------------------------------------------------------------
    // Machinery (cranes / machinery on the site top).
    // ------------------------------------------------------------------

    /// <summary>Yaw following the polygon's first edge (same method as rooftop props in GenerateRoofprop).</summary>
    private static Quaternion FrontRotation(Vector2[] polygon)
    {
        Vector2 firstEdge = (polygon[1] - polygon[0]).normalized;
        return Quaternion.Euler(0, -Mathf.Atan2(firstEdge.y, firstEdge.x) * Mathf.Rad2Deg + 90, 0);
    }

    /// <summary>
    /// Where count cranes stand in a polygon: spaced evenly along its longest edge's direction, near the middle across it, shifted
    /// across by a visual_variant2-seeded amount so sites do not line their cranes up alike. A point falling outside a concave
    /// polygon moves to the centroid.
    /// </summary>
    private static List<Vector2> CranePositions(Vector2[] polygon, int count, float visualVariant2)
    {
        var positions = new List<Vector2>();
        CollapsedBuildingMeshBuilder.LongestEdgeFrame(polygon, out Vector2 along, out Vector2 across,
            out float minA, out float maxA, out float minB, out float maxB);
        Vector2 centroid = Vector2.zero;
        foreach (Vector2 point in polygon) centroid += point;
        centroid /= polygon.Length;
        for (int i = 0; i < count; i++)
        {
            float shift = CollapsedBuildingMeshBuilder.Hash01(Mathf.FloorToInt(Mathf.Clamp01(visualVariant2) * 1000000f), i, 0, 40) - 0.5f;
            Vector2 at = along * Mathf.Lerp(minA, maxA, (i + 0.5f) / count) + across * Mathf.Lerp(minB, maxB, 0.5f + 0.3f * shift);
            positions.Add(PolygonUtils.Contains(polygon, at) ? at : centroid);
        }
        return positions;
    }

    /// <summary>
    /// Cranes on a building's top at topY: the profile's mast with the slewing part on it, one per
    /// CONSTRUCTION_BUILDING_CRANE_AREA of footprint (one at least), scaled with the floor count (CONSTRUCTION_CRANE_MIN_SCALE).
    /// </summary>
    private void AddBuildingCranes(BuildingSummary buildingData, Vector2[] footprint, float topY, Site site)
    {
        string prefix = BuildingMeshUtils.ResolveModelNaming(buildingData).Prefix;
        GameObject mast = CranePart(prefix, profile.BuildingCraneMastPart, buildingData.visual_variant, site);
        GameObject top = CranePart(prefix, profile.BuildingCraneTopPart, buildingData.visual_variant, site);
        int count = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(PolygonUtils.SignedArea(footprint)) / LocalConstants.CONSTRUCTION_BUILDING_CRANE_AREA),
            1, LocalConstants.CONSTRUCTION_BUILDING_CRANE_MAX);
        float scale = Mathf.Lerp(LocalConstants.CONSTRUCTION_CRANE_MIN_SCALE, 1f, Mathf.InverseLerp(
            LocalConstants.CONSTRUCTION_CRANE_MIN_FLOORS, LocalConstants.CONSTRUCTION_TOWER_MIN_FLOORS, buildingData.floors ?? 1));
        Quaternion rotation = FrontRotation(footprint);
        foreach (Vector2 at in CranePositions(footprint, count, buildingData.visual_variant2))
        {
            AddCrane(null, mast, top, 1, scale, at, topY, rotation, site, cityBeacons);
        }
    }

    /// <summary>
    /// Tower cranes standing from the ground of a facility's site: the profile's base, middles up to
    /// CONSTRUCTION_FACILITY_CRANE_HEIGHT at actual size, and the top; one per CONSTRUCTION_FACILITY_CRANE_AREA of site.
    /// Each stands at its own terrain height, as a facility's units do.
    /// </summary>
    private void AddSiteCranes(BuildingSummary buildingData, Vector2[] sitePolygon, Vector3 centerPointWorld, Site site)
    {
        string prefix = BuildingMeshUtils.ResolveModelNaming(buildingData).Prefix;
        GameObject baseModule = CranePart(prefix, profile.SiteCraneBasePart, buildingData.visual_variant, site);
        GameObject midModule = CranePart(prefix, profile.SiteCraneMidPart, buildingData.visual_variant, site);
        GameObject topModule = CranePart(prefix, profile.SiteCraneTopPart, buildingData.visual_variant, site);
        // A top alone would leave the jib on the ground.
        if (baseModule == null && midModule == null) return;

        int count = Mathf.Min(Mathf.FloorToInt(Mathf.Abs(PolygonUtils.SignedArea(sitePolygon)) / LocalConstants.CONSTRUCTION_FACILITY_CRANE_AREA),
            LocalConstants.CONSTRUCTION_FACILITY_CRANE_MAX);
        float levelHeight = BuildingMeshUtils.StackedHeightByOrigin(midModule != null ? midModule : baseModule);
        int levels = Mathf.Max(1, Mathf.RoundToInt(LocalConstants.CONSTRUCTION_FACILITY_CRANE_HEIGHT / Mathf.Max(levelHeight, 0.1f)));
        Quaternion rotation = FrontRotation(sitePolygon);
        foreach (Vector2 at in CranePositions(sitePolygon, count, buildingData.visual_variant2))
        {
            float groundY = Utils.GetGroundHeight(new Vector3(centerPointWorld.x + at.x, 1000f, centerPointWorld.z + at.y)) - centerPointWorld.y;
            AddCrane(baseModule, midModule, topModule, levels, 1f, at, groundY, rotation, site,
                site.FarParts == null ? siteBeacons : farSiteBeacons);
        }
    }

    // 短い辺の連なる輪郭でも、辺の分割数にかかわらず外周の長さで仮設灯の台数を決める。
    internal static IEnumerable<(Vector2 point, Vector2 inward)> LightPositions(Vector2[] outline,
        float interval, int limit, float inset, float cornerMargin, float minEdge = 0f)
    {
        float perimeter = 0;
        for (int i = 0; i < outline.Length; i++)
            perimeter += Vector2.Distance(outline[i], outline[(i + 1) % outline.Length]);
        if (perimeter < 10f) yield break;
        float spacing = perimeter / Mathf.Clamp(Mathf.RoundToInt(perimeter / interval), 2, limit);
        float next = spacing * .5f;
        float winding = Mathf.Sign(PolygonUtils.SignedArea(outline));
        for (int i = 0; i < outline.Length; i++)
        {
            Vector2 edge = outline[(i + 1) % outline.Length] - outline[i];
            float length = edge.magnitude;
            if (length < .001f) continue;
            var inward = new Vector2(-edge.y, edge.x) * (winding / length);
            for (; next < length; next += spacing)
            {
                if (length < minEdge) continue;
                float margin = Mathf.Min(cornerMargin, length * .5f);
                var at = outline[i] + edge * (Mathf.Clamp(next, margin, length - margin) / length) + inward * inset;
                if (PolygonUtils.Contains(outline, at)) yield return (at, inward);
            }
            next -= length;
        }
    }

    private static void AddWorkLights(List<InstancedPartRenderer.Instance> lights, Vector2[] ground, Vector3 center)
    {
        if (lights == null || ground.Length < 3) return;
        string path = BuildingMeshUtils.PartPath("a3008", "site_floodlight", 0);
        var model = InstancedPartRenderer.GetModel(path);
        if (model?.render == null || model.layout.max.y < .1f) return;
        Vector3 scale = Vector3.one * (3.8f / model.layout.max.y);
        foreach (var (at, inward) in LightPositions(ground, 36f, 10, .85f, 8f, minEdge: 2f))
        {
            var heading = Quaternion.LookRotation(new Vector3(inward.x, 0, inward.y));
            float y = Utils.GetGroundHeight(new Vector3(center.x + at.x, 1000f, center.z + at.y)) - center.y;
            lights.Add(new InstancedPartRenderer.Instance
            {
                path = path, local = Matrix4x4.TRS(new Vector3(at.x, y, at.y), heading, scale),
                lamp = RoadLightBatch.Kind.WorkLight,
            });
        }
    }

    // 旋回部の原点から見たジブ先端、支柱の頂部、カウンターウェイトの上。水平ジブは遠景で桁が低くなる。
    private static readonly Vector3[] cityBeacons = { new(-17.25f, 30.85f, 0), new(1.5f, 8.88f, 0), new(5.25f, 3.26f, 0) };
    private static readonly Vector3[] siteBeacons = { new(-19.4f, 5.95f, 0), new(0, 8.92f, 0), new(7.8f, 5.84f, 0) };
    private static readonly Vector3[] farSiteBeacons = { new(-19.4f, 3.56f, 0), new(0, 8.86f, 0), new(7.8f, 2.96f, 0) };

    private static GameObject CranePart(string prefix, string partName, float visualVariant, Site site)
        => partName != null ? BuildingMeshUtils.GetPartWithCommonFallback(prefix, site.FarParts != null ? partName + FAR_SUFFIX : partName, visualVariant) : null;

    /// <summary>
    /// Stack one crane uniformly scaled by scale from baseY: the base, middles up to levels in all, then the top.
    /// Parts stack by origin (y=0 is the connection at the bottom), so connections align even for tops projecting below the origin.
    /// With <see cref="Site.CraneTops"/> the top is left out of the combined body for rendering-only rotation about its origin.
    /// </summary>
    private static void AddCrane(GameObject baseModule, GameObject midModule, GameObject topModule, int levels, float scale,
        Vector2 xzOffset, float baseY, Quaternion rotation, Site site, Vector3[] beacons)
    {
        using var scope = craneMarker.Auto();
        float Stack(GameObject module, float y)
        {
            float height = BuildingMeshUtils.StackedHeightByOrigin(module) * scale;
            if (site.FarParts == null)
                return BuildingMeshUtils.AddStackedModule(module, y, height, site.Instances, site.Materials, site.Temporary,
                    xzOffset, rotation, alignByOrigin: true, planScale: new Vector3(scale, 1f, scale));

            // 遠景の各段は共有モデルの頂点を直接書き込み、段ごとの一時メッシュを作らない。
            var matrix = Matrix4x4.TRS(new Vector3(xzOffset.x, y, xzOffset.y), rotation, Vector3.one * scale);
            FarBuildingMeshBuilder.AddPart(module, matrix, site.FarParts);
            return height;
        }

        float stackY = baseY;
        int remainingLevels = levels;
        if (baseModule != null)
        {
            stackY += Stack(baseModule, stackY);
            remainingLevels--;
        }
        if (midModule != null)
        {
            for (int i = 0; i < remainingLevels; i++) stackY += Stack(midModule, stackY);
        }
        if (topModule == null) return;
        var pivot = new Vector3(xzOffset.x, stackY, xzOffset.y);
        if (site.CraneTops != null)
        {
            site.CraneTops.Add(new ConstructionCraneAnimator.Placement(topModule, pivot, rotation, scale, beacons));
            return;
        }
        Stack(topModule, stackY);
        if (site.Lights == null) return;
        foreach (var at in beacons)
            site.Lights.Add(new InstancedPartRenderer.Instance
            {
                lamp = RoadLightBatch.Kind.Crane,
                local = RoadLightBatch.BlinkPose(pivot + rotation * (at * scale), site.BuildingId),
            });
    }

    /// <summary>
    /// Place one actual-size machine (e.g. demolition excavator) on the site top at topY (the rubble bed during demolition),
    /// at the footprint centroid plus a visual_variant2-seeded offset. Do nothing if the part is absent (optional).
    /// </summary>
    private static void AddRoofMachine(Vector2[] footprint, string prefix, float visualVariant, float visualVariant2,
        float topY, string machinePart, Site site)
    {
        using var scope = roofMachineMarker.Auto();
        GameObject machineModule = BuildingMeshUtils.GetPartWithCommonFallback(prefix, machinePart, visualVariant);
        if (machineModule == null)
        {
            UnityLog.If(LocalConstants.UNITY_LOG_BUILDING, $"[CBMB] 屋上建機: {machinePart} パーツなし (prefix={prefix})。建機をスキップします。");
            return;
        }

        Vector2 centroid = Vector2.zero;
        foreach (Vector2 point in footprint) centroid += point;
        centroid /= footprint.Length;
        float angle = Mathf.Clamp01(visualVariant2) * Mathf.PI * 2f;
        Vector2 xzOffset = centroid + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 0.5f;

        // fitHeight=null avoids Y scaling; alignByOrigin=true places model origin (y=0)=contact point on the top surface.
        BuildingMeshUtils.AddStackedModule(machineModule, topY, null,
            site.Instances, site.Materials, site.Temporary, xzOffset, FrontRotation(footprint), alignByOrigin: true);
    }
}
