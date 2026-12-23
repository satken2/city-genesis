using Dreamteck.Splines;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Entrance building at the rear of a ropeway station, the end no cable leaves from. It stays within the station's own length and
/// width, so it takes no extra land: the station shell, the cable, and the bullwheel (RopewayGeometry) stop in front of it.
///
/// Parts (appearance folder → variant folder). All lie centered on the station end, with +Z facing out of the station:
///   station_hall ......... upper part; origin at cable height like station_shell, HALL_DEPTH deep.
///   station_hall_base .... walls from the underside of the deck (its origin) to the ground; stretched in height only.
///   station_entrance ..... door, canopy, and step; origin on the ground.
/// </summary>
public static class RopewayStation
{
    public const float HALL_DEPTH = 6f;

    // Straight run needed at the end so that the hall, the bullwheel, and boarding space fit (both ends of a station alone).
    private const float MIN_RUN = 20f;

    // The base goes this far into the ground, hiding its hem on uneven terrain.
    private const float BASE_BURIED = 0.15f;

    // Distance from the station end to the doors, where the entrance meets the ground.
    private const float DOOR_INSET = 0.8f;

    /// <summary>Spline range left to the shell and the cable, and the ends that have a hall (no pier there: the hall carries the deck).</summary>
    public struct Halls
    {
        public double From, To;
        public bool Start, End;
    }

    /// <summary>Length the entrance building takes from this end of the station; zero without one.</summary>
    public static float HallDepth(PathSummary path, bool start)
    {
        if (!RopewayNetwork.Station(path) || EndRun(path, start) < MIN_RUN || CableAt(path, start)) return 0f;
        return HALL_DEPTH;
    }

    /// <summary>Draw the entrance buildings of the ends lying on this spline. Bent stations are drawn one straight segment at a time.</summary>
    public static Halls Generate(GameObject container, SplineComputer spline, PathSummary path, bool hasStart, bool hasEnd)
    {
        var halls = new Halls { From = 0, To = 1 };
        float length = spline.CalculateLength();
        if (length <= HALL_DEPTH) return halls;
        halls.Start = hasStart && HallDepth(path, true) > 0f && Place(container, spline, path, true);
        halls.End = hasEnd && HallDepth(path, false) > 0f && Place(container, spline, path, false);
        if (halls.Start) halls.From = HALL_DEPTH / length;
        if (halls.End) halls.To = 1 - HALL_DEPTH / length;
        return halls;
    }

    private static bool Place(GameObject container, SplineComputer spline, PathSummary path, bool start)
    {
        string folder = PathParts.Folder(path);
        GameObject hall = Part(folder, "station_hall");
        if (hall == null) return false;
        // A station wholly behind this detail range still reserves the hall's length.
        if (PathDrawContext.HasDetailRange && (start ? PathDrawContext.DetailFrom > .0001 : PathDrawContext.DetailTo < .9999)) return true;

        var sample = spline.Evaluate(start ? 0d : 1d);
        Vector3 outward = Vector3.ProjectOnPlane(sample.forward, Vector3.up).normalized * (start ? -1f : 1f);
        Quaternion rotation = Quaternion.LookRotation(outward, Vector3.up);
        Vector3 end = sample.position;
        Put(container, hall, end + Vector3.up * RoadPartHeights.BODY_ABOVE_SPLINE, rotation, 1f);

        Vector3 side = Vector3.Cross(Vector3.up, outward) * (path.width * .5f);
        float deck = end.y - RopewayGeometry.DeckDepth, ground = deck;
        for (int i = 0; i < 4; i++)
        {
            Vector3 corner = end - outward * (i < 2 ? 0f : HALL_DEPTH) + (i % 2 == 0 ? side : -side);
            ground = Mathf.Min(ground, Utils.GetGroundHeight(corner));
        }
        GameObject foundation = Part(folder, "station_hall_base");
        float authored = foundation != null ? foundation.GetComponent<MeshFilter>()?.sharedMesh.bounds.size.y ?? 0f : 0f;
        if (authored > 0f)
            Put(container, foundation, new Vector3(end.x, deck, end.z), rotation, (deck - ground + BASE_BURIED) / authored);

        GameObject entrance = Part(folder, "station_entrance");
        if (entrance != null)
            Put(container, entrance, new Vector3(end.x, Mathf.Min(deck, Utils.GetGroundHeight(end - outward * DOOR_INSET)), end.z), rotation, 1f);
        return true;
    }

    private static GameObject Part(string folder, string part)
        => ModelManager.Instance != null ? ModelManager.Instance.GetModel($"{folder}/{part}", true) : null;

    private static void Put(GameObject container, GameObject prefab, Vector3 position, Quaternion rotation, float height)
    {
        GameObject go = Object.Instantiate(prefab, container.transform);
        go.name = prefab.name;
        go.transform.position = position;
        go.transform.rotation = rotation;
        go.transform.localScale = Vector3.Scale(prefab.transform.localScale, new Vector3(1f, height, 1f));
        RoadPath.ApplyRoadMaterials(go);
    }

    /// <summary>Horizontal length from this end to the next anchor.</summary>
    private static float EndRun(PathSummary path, bool start)
    {
        if (!TryEnd(path, start, out Vector2 from) || !TryEnd(path, !start, out Vector2 to)) return 0f;
        var waypoints = path.GetWaypointList();
        if (waypoints != null && waypoints.Count > 0)
        {
            Vector3 next = waypoints[start ? 0 : waypoints.Count - 1].GetAbsolutePosition();
            to = new Vector2(next.x, next.z);
        }
        return Vector2.Distance(from, to);
    }

    /// <summary>
    /// Whether another ropeway path meets this end. A station being laid has no nodes yet, so look for a path ending at the same place.
    /// </summary>
    private static bool CableAt(PathSummary path, bool start)
    {
        int node = start ? path.start_node_id : path.end_node_id;
        if (node > 0)
        {
            var connected = RoadMarkingRules.ConnectedPaths?.Invoke(node);
            return connected != null && connected.Exists(other => other.path_id != path.path_id && RoadPath.IsRopewayVariant(other.path_variant));
        }
        var paths = Object.FindAnyObjectByType<PathManager>();
        if (paths == null || !TryEnd(path, start, out Vector2 end)) return false;
        foreach (var segment in paths.QueryNearbySegments(new Vector3(end.x, 0f, end.y), 1f))
        {
            var other = segment.path;
            if (other == null || !RoadPath.IsRopewayVariant(other.path_variant)) continue;
            if (TryEnd(other, true, out Vector2 a) && Vector2.Distance(a, end) < .5f
                || TryEnd(other, false, out Vector2 b) && Vector2.Distance(b, end) < .5f) return true;
        }
        return false;
    }

    private static bool TryEnd(PathSummary path, bool start, out Vector2 point)
    {
        var list = start ? path.GetStartPointList() : path.GetEndPointList();
        point = list != null && list.Count >= 2 ? new Vector2(list[0], list[list.Count - 1]) : default;
        return list != null && list.Count >= 2;
    }
}
