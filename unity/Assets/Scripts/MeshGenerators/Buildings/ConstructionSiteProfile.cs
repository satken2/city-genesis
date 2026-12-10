// Assets/Scripts/MeshGenerators/Buildings/ConstructionSiteProfile.cs
using UnityEngine;

/// <summary>
/// How a construction site is built, decided from what the completed building is (model_type) and its floor count.
/// Every kind starts with earthworks (<see cref="LocalConstants.CONSTRUCTION_GROUNDWORK_SHARE"/> of the progress).
/// </summary>
public enum SiteKind
{
    /// <summary>The completed building is the ground itself (fields, pits, open spaces): earthworks to the end.</summary>
    Earthwork,

    /// <summary>Units or wings standing over a site (plants, mashups, ports, depots): stood one by one in the plan's order, under tower cranes.</summary>
    Facility,

    /// <summary>One prebuilt model: the building's own under-construction model, or earthworks to the end without one.</summary>
    Prebuilt,

    /// <summary>One building: scaffolding up the whole body as it rises, then the finished body on bare ground.</summary>
    Building,

    /// <summary>One tall building: scaffolding only around the floors under work, climbing above the finished floors.</summary>
    Tower,
}

/// <summary>
/// What stands on a construction site at a given progress. One building is described by three heights in floors, bottom to top:
/// the finished body (0 to <see cref="FinishedFloors"/>), scaffolding (up to <see cref="ScaffoldTop"/>), and the bare steel frame
/// (<see cref="FrameLevels"/> more). The kinds differ only in how progress moves those heights.
/// Shared by the detailed mesh and the distant box so both stand to the same height.
/// </summary>
public readonly struct ConstructionSiteStage
{
    public readonly SiteKind Kind;
    /// <summary>Earthworks only: nothing stands yet.</summary>
    public readonly bool Groundwork;
    public readonly int FinishedFloors;
    public readonly int ScaffoldTop;
    public readonly int FrameLevels;
    /// <summary>Share (0-1) of the plan's units or wings standing: a facility under construction, huts under demolition.</summary>
    public readonly float StandingShare;
    /// <summary>Whether tower cranes stand (their number follows the area; see ConstructingBuildingMeshBuilder).</summary>
    public readonly bool Cranes;

    public bool HasScaffold => ScaffoldTop > FinishedFloors;

    private ConstructionSiteStage(SiteKind kind, bool groundwork, int finishedFloors, int scaffoldTop, int frameLevels, float standingShare, bool cranes)
    {
        Kind = kind;
        Groundwork = groundwork;
        FinishedFloors = finishedFloors;
        ScaffoldTop = scaffoldTop;
        FrameLevels = frameLevels;
        StandingShare = standingShare;
        Cranes = cranes;
    }

    public static SiteKind KindOf(int modelType, int floors)
    {
        if (modelType == Constants.MODEL_MODULAR_GROUND || modelType == Constants.MODEL_OPEN_PIT || modelType == Constants.MODEL_QUARRY
            || modelType == Constants.MODEL_FARM || BuildingMeshBuilder.IsOpenSpaceModel(modelType))
        {
            return SiteKind.Earthwork;
        }
        if (modelType == Constants.MODEL_MASHUP || modelType == Constants.MODEL_PORT || modelType == Constants.MODEL_RAIL_YARD
            || OpenSpaceLayout.IsFacilityModel(modelType))
        {
            return SiteKind.Facility;
        }
        if (modelType == Constants.MODEL_PREBUILT) return SiteKind.Prebuilt;
        return floors >= LocalConstants.CONSTRUCTION_TOWER_MIN_FLOORS ? SiteKind.Tower : SiteKind.Building;
    }

    /// <summary>Stage of a site under construction at progress01 (0-1).</summary>
    public static ConstructionSiteStage Construction(int modelType, int floors, float progress01)
    {
        SiteKind kind = KindOf(modelType, floors);
        float groundwork = LocalConstants.CONSTRUCTION_GROUNDWORK_SHARE;
        if (kind == SiteKind.Earthwork || progress01 < groundwork)
        {
            return new ConstructionSiteStage(kind, true, 0, 0, 0, 0f, false);
        }
        // Progress through the work after the earthworks (0-1).
        float rising = (progress01 - groundwork) / (1f - groundwork);
        if (kind == SiteKind.Building)
        {
            float finishing = 1f - LocalConstants.CONSTRUCTION_FINISHING_SHARE;
            if (progress01 >= finishing) return new ConstructionSiteStage(kind, false, floors, floors, 0, 0f, false);
            // The frame leads the scaffolding by one floor and stops at the roof, where the scaffolding catches up with it.
            // At least one level, so a site past the earthworks shows it.
            int lead = Mathf.Clamp(Mathf.CeilToInt((progress01 - groundwork) / (finishing - groundwork) * (floors + 1)), 1, floors + 1);
            int scaffoldTop = lead - 1;
            return new ConstructionSiteStage(kind, false, 0, scaffoldTop, Mathf.Min(lead, floors) - scaffoldTop, 0f,
                floors >= LocalConstants.CONSTRUCTION_CRANE_MIN_FLOORS);
        }
        if (kind == SiteKind.Tower)
        {
            // The leading floor runs past the roof until the scaffolding's lower end reaches it, which completes the building.
            int scaffold = LocalConstants.CONSTRUCTION_TOWER_SCAFFOLD_FLOORS, frame = LocalConstants.CONSTRUCTION_TOWER_FRAME_FLOORS;
            int lead = Mathf.Clamp(Mathf.CeilToInt(rising * (floors + scaffold + frame)), 1, floors + scaffold + frame);
            int scaffoldTop = Mathf.Clamp(lead - frame, 0, floors);
            int finished = Mathf.Clamp(lead - frame - scaffold, 0, floors);
            // The cranes leave with the last of the scaffolding.
            return new ConstructionSiteStage(kind, false, finished, scaffoldTop, Mathf.Min(lead, floors) - scaffoldTop, 0f, finished < floors);
        }
        return new ConstructionSiteStage(kind, false, 0, 0, 0, rising, kind == SiteKind.Facility);
    }

    /// <summary>
    /// Stage of a site under demolition with builtFloors floors still standing (scaffolding around all of them), and standingShare
    /// of its units not yet taken down.
    /// </summary>
    public static ConstructionSiteStage Demolition(int builtFloors, float standingShare)
    {
        return new ConstructionSiteStage(SiteKind.Building, false, 0, builtFloors, 0, standingShare, false);
    }

    /// <summary>Number of a plan's units or wings standing at a share (0-1): the first ones in the plan's order.</summary>
    public static int StandingCount(float share, int total) => Mathf.CeilToInt(Mathf.Clamp01(share) * total);
}

/// <summary>
/// Lightweight profile collecting state differences for construction-site meshes (<see cref="ConstructingBuildingMeshBuilder"/>).
///
/// Construction (STATUS_CONSTRUCTING) and demolition (STATUS_DEMOLISHING) share the dirt, scaffolding rings, and top;
/// only parts, machinery, what stands on the top, and how progress moves the scaffolding differ.
/// Keep only these differences here so both states share the builder (without code duplication).
///
/// Part names resolve through <see cref="BuildingMeshUtils.GetPartWithCommonFallback"/>, like other construction parts,
/// in a{variant}→b{bd_type}→common order; missing parts are skipped (optional design).
/// </summary>
public class ConstructionSiteProfile
{
    /// <summary>Scaffolding wall part name (one part shared by all edges).</summary>
    public readonly string ScaffoldWallPart;
    /// <summary>Scaffolding corner part name (one part shared by all vertices). Walls only if absent.</summary>
    public readonly string ScaffoldCornerPart;
    /// <summary>Wall part name of the one actual-size ring placed on the stacked levels. Null omits the ring.</summary>
    public readonly string ScaffoldTopWallPart;
    /// <summary>Corner part name of the top ring. Walls only if absent.</summary>
    public readonly string ScaffoldTopCornerPart;
    /// <summary>Top part name for closing constructed floors (material reference only; resolved from the standard parts alone).</summary>
    public readonly string CeilPart;

    /// <summary>Column part name of the structural frame erected on the top (actual size, origin at its foot). Null omits the frame.</summary>
    public readonly string FrameColumnPart;
    /// <summary>Beam part name of the frame (X is the span, origin at mid-span on the floor; stretched in X between columns).</summary>
    public readonly string FrameBeamPart;

    /// <summary>Series name of standard parts scattered over the site's vacant land beside a standing structure ({series}1, 2, … / {series}-single1, 2, …).</summary>
    public readonly string GroundPartSeries;
    /// <summary>Series name of the earthwork machines scattered over a site where nothing stands yet. Null for demolition.</summary>
    public readonly string GroundworkPartSeries;
    /// <summary>Wall part name of the hoarding enclosing a site from the earthworks to completion (tiled like fence walls). Null for demolition.</summary>
    public readonly string HoardingWallPart;
    /// <summary>Pile driver standing on the footprint during the earthworks (actual size at most, origin on the ground). Null for demolition.</summary>
    public readonly string PileDriverPart;

    /// <summary>
    /// Crane on a building's top (construction): the mast stands with its origin at its foot, and the slewing part rests on it with its
    /// origin at the connection. Modeled at the size for a tower and scaled down for lower buildings. Null for demolition.
    /// </summary>
    public readonly string BuildingCraneMastPart;
    public readonly string BuildingCraneTopPart;

    /// <summary>
    /// Tower crane on a facility's site (construction): base and repeated middle stack at actual size from the ground, and the top
    /// rests on them. Null for demolition.
    /// </summary>
    public readonly string SiteCraneBasePart;
    public readonly string SiteCraneMidPart;
    public readonly string SiteCraneTopPart;

    /// <summary>A prebuilt building's own under-construction model (one complete model at actual size). Null for demolition.</summary>
    public readonly string PrebuiltSitePart;

    /// <summary>Machinery placed on the site top at actual size (demolition excavator). Null for construction.</summary>
    public readonly string RoofMachinePart;

    /// <summary>If true, scaffolding loses floors with progress (demolition proceeds from the top); false follows <see cref="ConstructionSiteStage.Construction"/>.</summary>
    public readonly bool ShrinksWithProgress;

    /// <summary>
    /// If true, the top standing floor is being broken: the site top is that floor's slab, one floor below the scaffolding top
    /// (the ground on the last floor), covered with its debris. If false, the top is the last built floor's ceiling.
    /// </summary>
    public readonly bool BreaksTopFloor;

    private ConstructionSiteProfile(
        string scaffoldWallPart, string scaffoldCornerPart,
        string scaffoldTopWallPart, string scaffoldTopCornerPart, string ceilPart,
        string frameColumnPart, string frameBeamPart, string groundPartSeries, string groundworkPartSeries,
        string hoardingWallPart, string pileDriverPart,
        string buildingCraneMastPart, string buildingCraneTopPart,
        string siteCraneBasePart, string siteCraneMidPart, string siteCraneTopPart,
        string prebuiltSitePart, string roofMachinePart, bool shrinksWithProgress, bool breaksTopFloor)
    {
        ScaffoldWallPart = scaffoldWallPart;
        ScaffoldCornerPart = scaffoldCornerPart;
        ScaffoldTopWallPart = scaffoldTopWallPart;
        ScaffoldTopCornerPart = scaffoldTopCornerPart;
        CeilPart = ceilPart;
        FrameColumnPart = frameColumnPart;
        FrameBeamPart = frameBeamPart;
        GroundPartSeries = groundPartSeries;
        GroundworkPartSeries = groundworkPartSeries;
        HoardingWallPart = hoardingWallPart;
        PileDriverPart = pileDriverPart;
        BuildingCraneMastPart = buildingCraneMastPart;
        BuildingCraneTopPart = buildingCraneTopPart;
        SiteCraneBasePart = siteCraneBasePart;
        SiteCraneMidPart = siteCraneMidPart;
        SiteCraneTopPart = siteCraneTopPart;
        PrebuiltSitePart = prebuiltSitePart;
        RoofMachinePart = roofMachinePart;
        ShrinksWithProgress = shrinksWithProgress;
        BreaksTopFloor = breaksTopFloor;
    }

    /// <summary>Construction (STATUS_CONSTRUCTING): what <see cref="ConstructionSiteStage.Construction"/> stands on the site.</summary>
    public static readonly ConstructionSiteProfile Construction = new ConstructionSiteProfile(
        scaffoldWallPart: "scaffold-wall",
        scaffoldCornerPart: "scaffold-corner",
        scaffoldTopWallPart: "scaffold-top-wall",
        scaffoldTopCornerPart: "scaffold-top-corner",
        ceilPart: "ceil",
        frameColumnPart: "frame-column",
        frameBeamPart: "frame-beam",
        groundPartSeries: "scatter",
        groundworkPartSeries: "earth-scatter",
        hoardingWallPart: "hoarding-wall",
        pileDriverPart: "pile-driver",
        buildingCraneMastPart: "city-crane-mast",
        buildingCraneTopPart: "city-crane-top",
        siteCraneBasePart: "crane-base",
        siteCraneMidPart: "crane-mid",
        siteCraneTopPart: "crane-top",
        prebuiltSitePart: "construction-prebuilt",
        roofMachinePart: null,
        shrinksWithProgress: false,
        breaksTopFloor: false);

    /// <summary>Demolition (STATUS_DEMOLISHING): dedicated scaffolding with sound barriers around the floor being broken + its debris + excavator (top-down demolition).</summary>
    public static readonly ConstructionSiteProfile Demolition = new ConstructionSiteProfile(
        scaffoldWallPart: "demo-scaffold-wall",
        scaffoldCornerPart: "demo-scaffold-corner",
        scaffoldTopWallPart: null,
        scaffoldTopCornerPart: null,
        ceilPart: "demo-ceil",
        frameColumnPart: null,
        frameBeamPart: null,
        groundPartSeries: "demo-scatter",
        groundworkPartSeries: null,
        hoardingWallPart: null,
        pileDriverPart: null,
        buildingCraneMastPart: null,
        buildingCraneTopPart: null,
        siteCraneBasePart: null,
        siteCraneMidPart: null,
        siteCraneTopPart: null,
        prebuiltSitePart: null,
        roofMachinePart: "excavator",
        shrinksWithProgress: true,
        breaksTopFloor: true);
}
