// Assets/Scripts/MeshGenerators/Buildings/ConstructionSiteProfile.cs

/// <summary>
/// Lightweight profile collecting state differences for construction-site meshes (<see cref="ConstructingBuildingMeshBuilder"/>).
///
/// Construction (STATUS_CONSTRUCTING) and demolition (STATUS_DEMOLISHING) share dirt mound, scaffolding rings, top, and machinery
/// composition/stacking logic; only parts, machinery types, what stands on the top, and whether scaffolding grows or shrinks
/// with progress differ.
/// Keep only these differences here so both states share the builder (without code duplication).
///
/// Part names resolve through <see cref="BuildingMeshUtils.GetPartWithCommonFallback"/>, like other construction parts,
/// in a{variant}→b{bd_type}→common order; missing parts are skipped (optional design).
/// </summary>
public enum SiteMachineKind
{
    /// <summary>Tower crane. Stack crane-base / crane-mid / crane-top vertically for builtFloors+α levels.</summary>
    StackedCrane,

    /// <summary>Machinery on the site top (e.g. demolition excavator). Place one actual-size machine there.</summary>
    RoofVehicle,
}

/// <summary>Construction-site part/machinery profile with two presets: <see cref="Construction"/> / <see cref="Demolition"/>.</summary>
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

    /// <summary>Series name of standard parts scattered over the site's vacant land ({series}1, 2, … / {series}-single1, 2, …).</summary>
    public readonly string GroundPartSeries;

    /// <summary>Machinery type (vertical crane or rooftop machinery).</summary>
    public readonly SiteMachineKind MachineKind;

    // --- StackedCrane parts ---
    /// <summary>Crane bottom part name (Y-only floor-height scaling).</summary>
    public readonly string CraneBasePart;
    /// <summary>Crane repeated middle part name (Y-only floor-height scaling).</summary>
    public readonly string CraneMidPart;
    /// <summary>Crane top part name (actual size).</summary>
    public readonly string CraneTopPart;

    // --- RoofVehicle parts ---
    /// <summary>Rooftop machinery part name (one actual-size instance).</summary>
    public readonly string RoofMachinePart;

    /// <summary>Minimum logical floor count for machinery. Omit machinery below this. RoofVehicle uses 0 (always placed).</summary>
    public readonly int MachineMinFloors;

    /// <summary>If true, scaffolding loses floors with progress (demolition proceeds from the top); false stacks upward with progress.</summary>
    public readonly bool ShrinksWithProgress;

    /// <summary>
    /// If true, the top standing floor is being broken: the site top is that floor's slab, one floor below the scaffolding top
    /// (the ground on the last floor), covered with its debris. If false, the top is the last built floor's ceiling.
    /// </summary>
    public readonly bool BreaksTopFloor;

    private ConstructionSiteProfile(
        string scaffoldWallPart, string scaffoldCornerPart,
        string scaffoldTopWallPart, string scaffoldTopCornerPart, string ceilPart,
        string frameColumnPart, string frameBeamPart, string groundPartSeries,
        SiteMachineKind machineKind,
        string craneBasePart, string craneMidPart, string craneTopPart,
        string roofMachinePart, int machineMinFloors, bool shrinksWithProgress, bool breaksTopFloor)
    {
        ScaffoldWallPart = scaffoldWallPart;
        ScaffoldCornerPart = scaffoldCornerPart;
        ScaffoldTopWallPart = scaffoldTopWallPart;
        ScaffoldTopCornerPart = scaffoldTopCornerPart;
        CeilPart = ceilPart;
        FrameColumnPart = frameColumnPart;
        FrameBeamPart = frameBeamPart;
        GroundPartSeries = groundPartSeries;
        MachineKind = machineKind;
        CraneBasePart = craneBasePart;
        CraneMidPart = craneMidPart;
        CraneTopPart = craneTopPart;
        RoofMachinePart = roofMachinePart;
        MachineMinFloors = machineMinFloors;
        ShrinksWithProgress = shrinksWithProgress;
        BreaksTopFloor = breaksTopFloor;
    }

    /// <summary>Construction (STATUS_CONSTRUCTING): sheeted scaffolding with an open top lift + structural frame on the top + tower crane.</summary>
    public static readonly ConstructionSiteProfile Construction = new ConstructionSiteProfile(
        scaffoldWallPart: "scaffold-wall",
        scaffoldCornerPart: "scaffold-corner",
        scaffoldTopWallPart: "scaffold-top-wall",
        scaffoldTopCornerPart: "scaffold-top-corner",
        ceilPart: "ceil",
        frameColumnPart: "frame-column",
        frameBeamPart: "frame-beam",
        groundPartSeries: "scatter",
        machineKind: SiteMachineKind.StackedCrane,
        craneBasePart: "crane-base",
        craneMidPart: "crane-mid",
        craneTopPart: "crane-top",
        roofMachinePart: null,
        machineMinFloors: LocalConstants.CONSTRUCTION_CRANE_MIN_FLOORS,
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
        machineKind: SiteMachineKind.RoofVehicle,
        craneBasePart: null,
        craneMidPart: null,
        craneTopPart: null,
        roofMachinePart: "excavator",
        machineMinFloors: 0,
        shrinksWithProgress: true,
        breaksTopFloor: true);
}
