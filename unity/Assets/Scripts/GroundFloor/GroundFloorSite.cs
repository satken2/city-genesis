using GeneratedModels;
using UnityEngine;

/// <summary>
/// The stretch of a building's ground-floor front where its shops are built, between the corner parts of the front edge (vertex 0 to 1).
/// Coordinates are local to the building. Seen from the street, right runs along the front and outward faces the viewer.
/// </summary>
public sealed class GroundFloorSite
{
    private const float EnterDistance = 30f, LeaveDistance = 40f;
    private const float CoarseReach = 100f;                       // From the center of a building, before its outline is looked at.
    private const float MinLength = 2f, MaxDepth = 6f, MinDepth = 1.5f;
    private const float EdgeGap = .005f;                          // Keeps faces that only touch the opening.
    private const float FloorGap = .04f;                          // Keeps the ground panel.

    public string shell, prefix;
    public Vector3 origin, right, outward;                        // origin is the left end at the wall line, on the ground.
    public float length, depth, apron, floorHeight, area;         // apron is the strip in front where the walls stand back from the footprint.
    public float shop, top;                                       // Line of the shop fronts behind the wall line (before it if negative), and the height of their opening.
    public int floors;
    private float cutDepth, cutTop;                               // Extent of the building's wall that the parts of the look stand in for.

    /// <summary>Folder of the ground-floor parts for the building's look, or null when that look has none or the building is not in use.</summary>
    private static string FindShell(BuildingSummary data, out string prefix)
    {
        prefix = null;
        if (data.status != Constants.STATUS_ACTIVE && data.status != Constants.STATUS_SCHEDULED_DEMOLITION) return null;
        prefix = BuildingMeshUtils.ResolveModelNaming(data).Prefix;
        // A pack's building has its own look under the same number.
        if (string.IsNullOrEmpty(prefix) || AssetPackStore.HasUnit(ModelWeights.BUILDING_ROOT + prefix)) return null;
        string folder = $"shell/{prefix}/{BuildingMeshUtils.ResolveModelId(prefix, data.visual_variant)}";
        return ModelManager.Instance != null && ModelManager.Instance.HasModel(GroundModels.Root + folder + "/band") ? folder : null;
    }

    /// <summary>
    /// Whether the front is close enough to be built. Measured to the foot of the front, so that a camera looking down from its lowest height does not reach it.
    /// </summary>
    public static bool InReach(BuildingSummary data, Vector3 eye, float ground, bool shown)
    {
        float limit = shown ? LeaveDistance : EnterDistance;
        var center = data.centerPointArray;
        if (center == null || center.Length < 2) return false;
        var point = new Vector2(eye.x - center[0], eye.z - center[1]);
        if (point.sqrMagnitude > CoarseReach * CoarseReach || FindShell(data, out _) == null) return false;
        var footprint = BuildingMeshUtils.GetFootprint(data);
        if (footprint == null || footprint.Length < 3) return false;
        Vector2 a = footprint[0], edge = footprint[1] - a;
        float t = Mathf.Clamp01(Vector2.Dot(point - a, edge) / Mathf.Max(1e-4f, edge.sqrMagnitude));
        float height = eye.y - ground;
        return (a + edge * t - point).sqrMagnitude + height * height <= limit * limit;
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
            shell = shell, prefix = prefix, length = edge.magnitude - start - end,
            right = new Vector3(direction.x, 0f, direction.y), outward = new Vector3(direction.y, 0f, -direction.x),
            floors = Mathf.Max(1, data.floors ?? 1), floorHeight = BuildingMeshUtils.GetFloorHeight(data),
        };
        if (site.length < MinLength) return null;
        var marks = GroundModels.Part(shell + "/band").markers;
        (site.shop, site.top) = (-marks["shop"].at.z, marks["shop"].at.y);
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
        site.depth = Mathf.Clamp(site.depth * .5f - site.shop, MinDepth, MaxDepth);
        // On a lot that narrows toward the back, keep the back of the shops inside the building.
        while (site.depth > MinDepth && !(site.Inside(body, 0f) && site.Inside(body, site.length))) site.depth = Mathf.Max(MinDepth, site.depth - .5f);
        return site;
    }

    private static Vector3 ToWorld(Vector2 p) => new(p.x, 0f, p.y);

    private bool Inside(Vector2[] body, float x)
    {
        Vector3 p = Point(Mathf.Clamp(x, .05f, length - .05f), shop + depth, 0f);
        return PolygonUtils.Contains(body, new Vector2(p.x, p.z));
    }

    /// <summary>x from the left end, y into the building, z up.</summary>
    public Vector3 Point(float x, float y, float z) => origin + right * x - outward * y + Vector3.up * z;

    /// <summary>Remove the ground-floor front from the building's mesh, leaving the place for the shops. Floors and roofs, which reach farther back, stay.</summary>
    public void Open(Mesh mesh)
    {
        float left = Vector3.Dot(origin, right);
        BuildingMeshBuilder.OpenInteriorView(mesh, right,
            Rect.MinMaxRect(left + EdgeGap, FloorGap, left + length - EdgeGap, cutTop), outward, Vector3.Dot(origin, outward) - cutDepth, true);
    }
}
