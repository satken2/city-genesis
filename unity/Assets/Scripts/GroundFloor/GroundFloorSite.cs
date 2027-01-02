using GeneratedModels;
using UnityEngine;

/// <summary>What the ground-floor front of a look is made of, told by the parts its folder has.</summary>
public enum GroundFrontKind { Shops, Works, Office, Apartment, House }

/// <summary>
/// The stretch of a building's ground-floor front that is drawn at street level, between the corner parts of the front edge (vertex 0 to 1).
/// Coordinates are local to the building. Seen from the street, right runs along the front and outward faces the viewer.
/// </summary>
public sealed class GroundFloorSite
{
    private const float EnterDistance = 30f, LeaveDistance = 40f;
    private const float CoarseReach = 100f;                       // From the center of a building, before its outline is looked at.
    private const float MinLength = 2f, MaxDepth = 6f, MinDepth = 1.5f, MaxHallDepth = 12f, HallBack = .3f;
    private const float EdgeGap = .005f;                          // Keeps faces that only touch the opening.
    private const float FloorGap = .04f;                          // Keeps the ground panel.
    private const float TopTrim = .5f;                            // Of the wall, left to the building: slabs and brackets of the next floor reach down this far.
    private const float MinSetback = .05f;                        // Walls set back less than this have no entrance: it did not fit the footprint.
    private const float Parallel = .999f;                         // Cosine above which the ridge counts as along or across the front.
    private const float RoofEdge = .3f, RoofMargin = .05f;        // Walls and the roof itself stay as they are.
    private const float RidgeRise = .5f;                          // Of a gable roof, in floor heights.

    public GroundFrontKind kind;
    public string shell, prefix;
    public Vector3 origin, right, outward;                        // origin is the left end at the wall line, on the ground.
    public float length, depth, apron, floorHeight, area;         // apron is the strip in front where the walls stand back from the footprint.
    public float shop, top;                                       // Line of the shop fronts behind the wall line (before it if negative), and the height of their opening.
    public float door;                                            // Middle of the whole front edge, where the entrance stands.
    public int floors;
    private float cutDepth, cutTop;                               // Extent of the building's wall that the parts of the look stand in for.
    private bool gable, across;                                   // Gable roof over the ground floor; across when its ridge runs away from the street.
    private float ridge, slope, rise, back;                       // back is the far side of the building.

    public bool HasEntrance => apron > MinSetback;

    /// <summary>Whether the look has a gate or entrance of its own, so that the building is drawn without one.</summary>
    public bool ReplacesEntrance => kind != GroundFrontKind.Shops;

    /// <summary>Folder of the ground-floor parts for the building's look, or null when that look has none or the building is not in use.</summary>
    private static string FindShell(BuildingSummary data, out string prefix)
    {
        prefix = null;
        if (data.status != Constants.STATUS_ACTIVE && data.status != Constants.STATUS_SCHEDULED_DEMOLITION) return null;
        prefix = BuildingMeshUtils.ResolveModelNaming(data).Prefix;
        // A pack's building has its own look under the same number.
        if (string.IsNullOrEmpty(prefix) || AssetPackStore.HasUnit(ModelWeights.BUILDING_ROOT + prefix)) return null;
        string folder = $"shell/{prefix}/{BuildingMeshUtils.ResolveModelId(prefix, data.visual_variant)}";
        return Has(folder, "band") || Has(folder, "wall") ? folder : null;
    }

    private static bool Has(string folder, string part)
        => ModelManager.Instance != null && ModelManager.Instance.HasModel($"{GroundModels.Root}{folder}/{part}");

    /// <summary>
    /// Whether the front is close enough to be built. Measured to the foot of the front, so that a camera looking down from its lowest height does not reach it.
    /// A name on the site of a factory or an office, such as on its gate, counts as the front (<see cref="GroundSiteParts"/>).
    /// </summary>
    public static bool InReach(BuildingSummary data, GameObject shownObject, Vector3 eye, bool shown)
    {
        float limit = shown ? LeaveDistance : EnterDistance, ground = shownObject.transform.position.y;
        var center = data.centerPointArray;
        if (center == null || center.Length < 2) return false;
        var point = new Vector2(eye.x - center[0], eye.z - center[1]);
        if (point.sqrMagnitude > CoarseReach * CoarseReach) return false;
        string shell = FindShell(data, out _);
        if (shell == null) return false;
        var footprint = BuildingMeshUtils.GetFootprint(data);
        if (footprint == null || footprint.Length < 3) return false;
        Vector2 a = footprint[0], edge = footprint[1] - a;
        float t = Mathf.Clamp01(Vector2.Dot(point - a, edge) / Mathf.Max(1e-4f, edge.sqrMagnitude));
        float height = eye.y - ground;
        if ((a + edge * t - point).sqrMagnitude + height * height <= limit * limit) return true;
        if (!Has(shell, "gate") && !Has(shell, "reception")) return false;
        foreach (var (place, _) in GroundSiteParts.Names(data.agent_id, shownObject))
            if (((Vector3)place.GetColumn(3) + shownObject.transform.position - eye).sqrMagnitude <= limit * limit) return true;
        return false;
    }

    public static GroundFloorSite Create(BuildingSummary data)
    {
        string shell = FindShell(data, out string prefix);
        if (shell == null) return null;
        var footprint = BuildingMeshUtils.GetFootprint(data);
        var body = ModularBuildingMeshBuilder.ResolveBodyOutline(data, footprint);
        if (body == null || body.Length < 3) return null;
        int suffix = ModularBodyBuilder.ResolveBuildingVariant(prefix, BuildingMeshUtils.ResolveModelId(prefix, data.visual_variant));
        var (start, end) = ModularBodyBuilder.MeasureFrontCorners(body, prefix, suffix);
        Vector2 edge = body[1] - body[0], direction = edge.normalized;
        var site = new GroundFloorSite
        {
            kind = Has(shell, "band") ? GroundFrontKind.Shops : Has(shell, "gate") ? GroundFrontKind.Works
                : Has(shell, "reception") ? GroundFrontKind.Office : Has(shell, "portal") ? GroundFrontKind.Apartment : GroundFrontKind.House,
            shell = shell, prefix = prefix, length = edge.magnitude - start - end, door = edge.magnitude * .5f - start,
            right = new Vector3(direction.x, 0f, direction.y), outward = new Vector3(direction.y, 0f, -direction.x),
            floors = Mathf.Max(1, data.floors ?? 1), floorHeight = BuildingMeshUtils.GetFloorHeight(data),
        };
        if (site.length < MinLength) return null;
        bool shops = site.kind == GroundFrontKind.Shops, works = site.kind == GroundFrontKind.Works, office = site.kind == GroundFrontKind.Office;
        var marks = GroundModels.Part(shell + (shops ? "/band" : "/wall")).markers;
        if (shops) (site.shop, site.top) = (-marks["shop"].at.z, marks["shop"].at.y);
        (site.cutDepth, site.cutTop) = (-marks["cut"].at.z, marks["cut"].at.y);
        site.origin = ToWorld(body[0]) + site.right * start;
        site.apron = Mathf.Max(0f, Vector3.Dot(ToWorld(footprint[0]) - site.origin, site.outward));
        for (int i = 0; i < body.Length; i++)
        {
            Vector2 p = body[i], q = body[(i + 1) % body.Length];
            site.area += (p.x * q.y - q.x * p.y) * .5f;
            site.depth = Mathf.Max(site.depth, Vector3.Dot(site.origin - ToWorld(p), site.outward));
        }
        site.area = Mathf.Abs(site.area);
        site.back = site.depth;
        site.depth = works || office ? Mathf.Clamp(site.depth - HallBack, MinDepth, MaxHallDepth) : Mathf.Clamp(site.depth * .5f - site.shop, MinDepth, MaxDepth);
        // On a lot that narrows toward the back, keep the back of the rooms inside the building.
        while (site.depth > MinDepth && !(site.Inside(body, 0f) && site.Inside(body, site.length))) site.depth = Mathf.Max(MinDepth, site.depth - .5f);
        if (shops) return site;

        // The gate or the entrance of the look needs the room the building made for its own.
        string way = works ? "/gate" : office ? "/reception" : site.kind == GroundFrontKind.Apartment ? "/portal" : null;
        if (way != null && (!site.HasEntrance || GroundModels.Part(shell + way).markers["gate"].size.x > site.length)) return null;
        if (works && site.floors == 1 && body.Length == 4 && ModularBuildingMeshBuilder.GetModelType(data) == Constants.MODEL_MODULAR_GABLE) site.FindRidge(body);
        return site;
    }

    private static Vector3 ToWorld(Vector2 p) => new(p.x, 0f, p.y);

    private bool Inside(Vector2[] body, float x)
    {
        Vector3 p = Point(Mathf.Clamp(x, .05f, length - .05f), shop + depth, 0f);
        return PolygonUtils.Contains(body, new Vector2(p.x, p.z));
    }

    /// <summary>The ridge as GableRoofBuilder lays it. A ridge askew to the front, or an outline that is not a rectangle, leaves the hall with a flat ceiling.</summary>
    private void FindRidge(Vector2[] body)
    {
        if (!BuildingMeshUtils.TryResolveMinAreaRect(body, out Vector2 center, out Vector2 along, out _, out _, out float halfWidth)) return;
        float cosine = Mathf.Abs(Vector3.Dot(ToWorld(along), right));
        gable = cosine > Parallel || cosine < Mathf.Sqrt(1f - Parallel * Parallel);
        across = cosine < .5f;
        Vector3 offset = ToWorld(center) - origin;
        ridge = across ? Vector3.Dot(offset, right) : -Vector3.Dot(offset, outward);
        rise = floorHeight * RidgeRise;
        slope = rise / halfWidth;
    }

    /// <summary>Whether the ground floor is open to a gable roof, whose ridge is at ridgeAt from the left end (acrossFront) or from the front.</summary>
    public bool OpenRoof(out bool acrossFront, out float ridgeAt)
    {
        (acrossFront, ridgeAt) = (across, ridge);
        return gable;
    }

    /// <summary>Height of the underside of the floor or roof above a place.</summary>
    public float Ceiling(float x, float y) => gable ? floorHeight + rise - slope * Mathf.Abs((across ? x : y) - ridge) : floorHeight;

    /// <summary>x from the left end, y into the building, z up.</summary>
    public Vector3 Point(float x, float y, float z) => origin + right * x - outward * y + Vector3.up * z;

    /// <summary>Remove the ground-floor front from the building's mesh, leaving the place for what is built here. Floors and roofs, which reach farther back, stay.</summary>
    public void Open(Mesh mesh)
    {
        float left = Vector3.Dot(origin, right), wall = Vector3.Dot(origin, outward);
        if (kind == GroundFrontKind.Shops)
        {
            BuildingMeshBuilder.OpenInteriorView(mesh, right,
                Rect.MinMaxRect(left + EdgeGap, FloorGap, left + length - EdgeGap, cutTop), outward, wall - cutDepth, true);
            return;
        }
        // Here only the wall goes; the building leaves out its entrance (ReplacesEntrance). Eaves above run on beyond the wall and stay.
        BuildingMeshBuilder.RemoveWall(mesh, right, Rect.MinMaxRect(left, FloorGap, left + length, cutTop), cutTop - TopTrim, outward, wall - cutDepth);
        if (gable) RaiseRoofProps(mesh);
    }

    /// <summary>Stacks and vents stand on the top of the walls, below the roof they come out of. Pull what would hang into the open hall up to the roof.</summary>
    private void RaiseRoofProps(Mesh mesh)
    {
        Vector3[] vertices = mesh.vertices;
        bool raised = false;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 offset = vertices[i] - origin;
            float x = Vector3.Dot(offset, right), y = -Vector3.Dot(offset, outward), roof = Ceiling(x, y);
            if (x < RoofEdge || x > length - RoofEdge || y < RoofEdge || y > back - RoofEdge || vertices[i].y < floorHeight - RoofEdge || vertices[i].y > roof - RoofMargin) continue;
            vertices[i].y = roof;
            raised = true;
        }
        if (raised) mesh.vertices = vertices;
    }
}
