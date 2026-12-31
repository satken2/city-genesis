using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>One road user's request to pass a place that conflicting users cannot pass together: a junction, or a stretch narrowed by parked vehicles.</summary>
internal sealed class YieldClaim
{
    public long Place;               // 0 while no place is near.
    public (int, bool, int) Entry;   // Lane it comes from. Users of one lane follow each other instead of yielding.
    public VehiclePolyline Path;     // Way through a junction; null on a narrow stretch.
    public float Along;              // Distance of the body center along Path, negative before it.
    public bool Forward;             // Direction on a narrow stretch, whose width left for traffic is Room.
    public float Room;
    public float Entrance;           // Distance from the front bumper to where it would wait; negative once past.
    public float Speed, HalfWidth, Length;
    public bool RightOfWay;
    public bool Urgent;              // Has waited so long that it goes before everyone still outside.
    public bool ExitBlocked;         // Cannot enter for now whoever yields, so nobody waits for it.
    public bool Granted;
    private long arrival;
    private static long arrivals;
    // Where Path meets the ways of others, by their Path: first and last point of the shared stretch on each. Both ways are fixed, so each pair is measured once.
    private readonly List<(VehiclePolyline other, int myFirst, int myLast, int theirFirst, int theirLast)> crossings = new();

    /// <summary>Aim at a place. Moving to another one, or taking another way through it, asks anew.</summary>
    public void Approach(long place, VehiclePolyline path)
    {
        if (Place == place && Path == path) return;
        if (Place != place) arrival = ++arrivals;
        Place = place; Path = path; Granted = false; ExitBlocked = false;
        crossings.Clear();
    }

    public void Clear() { Place = 0; Path = null; Granted = false; crossings.Clear(); }

    /// <summary>The main road goes first; otherwise first come, first served. The order is total, so users outside never wait for each other in a circle.</summary>
    public bool Precedes(YieldClaim other)
        => Urgent != other.Urgent ? Urgent : RightOfWay != other.RightOfWay ? RightOfWay : arrival < other.arrival;

    /// <summary>
    /// Whether entering now would bring both to the same spot at the same time. Where ways cross, one may pass just behind the other without
    /// stopping. A user that is still waiting itself is expected to need the spot from its earliest arrival on.
    /// </summary>
    public bool Conflicts(YieldClaim other)
    {
        if (Path == null || other.Path == null) return Forward != other.Forward && 2 * (HalfWidth + other.HalfWidth) + RoadYielding.Separation > Room;
        var (_, myFirst, myLast, theirFirst, theirLast) = Crossing(other);
        if (myLast < 0) return false;
        const float Margin = .5f;   // Seconds between one leaving the spot and the other reaching it.
        float leaves = other.Granted ? other.Reaches(theirLast, 1) : float.PositiveInfinity;
        return leaves > 0 && Reaches(myFirst, -1) < leaves + Margin && other.Reaches(theirFirst, -1) < Reaches(myLast, 1) + Margin;
    }

    private (VehiclePolyline other, int myFirst, int myLast, int theirFirst, int theirLast) Crossing(YieldClaim other)
    {
        foreach (var known in crossings) if (known.other == other.Path) return known;
        const int Stride = 2;
        float apart = HalfWidth + other.HalfWidth + RoadYielding.Separation;
        var mine = Path.points; var theirs = other.Path.points;
        var found = (other: other.Path, myFirst: int.MaxValue, myLast: -1, theirFirst: int.MaxValue, theirLast: -1);
        for (int i = 0; i < theirs.Length; i += Stride)
            for (int j = 0; j < mine.Length; j += Stride)
            {
                if (Utils.XZDistanceSquared(theirs[i], mine[j]) >= apart * apart) continue;
                found.myFirst = Mathf.Min(found.myFirst, j); found.myLast = Mathf.Max(found.myLast, j);
                found.theirFirst = Mathf.Min(found.theirFirst, i); found.theirLast = Mathf.Max(found.theirLast, i);
            }
        crossings.Add(found);
        return found;
    }

    /// <summary>Seconds until the front (end -1) or the tail (end 1) is at a point of Path; 0 once past.</summary>
    private float Reaches(int point, int end)
        => RoadMotionControl.TravelTime((float)point / (Path.points.Length - 1) * Path.Length + end * Length * .5f - Along, Speed);
}

/// <summary>
/// Decides who passes first where road users would run into each other. Works per place, not per pair of vehicles: users near a place register
/// on it and only those are compared. Users that do not conflict pass without slowing down.
/// </summary>
internal sealed class RoadYielding
{
    public const float Separation = .3f;     // Smallest gap between passing bodies.
    public const float UrgentSeconds = 6f, ForceSeconds = 10f;   // Standing this long gives priority; this long ends all waiting.
    public const float LookAhead = 45f;      // Distance at which vehicles register.
    private const float NearDistance = 200f, FarDistance = 230f;   // Camera distance within which places are watched, and beyond which they are dropped again.
    private const float Horizon = 3.5f;      // Users arriving later than this (seconds) are not waited for.

    private readonly Dictionary<long, List<YieldClaim>> places = new();
    private readonly Stack<List<YieldClaim>> pool = new();

    /// <summary>Camera position to measure distances from; false while vehicles do not yield at all.</summary>
    public static bool TryEye(out Vector3 eye)
    {
        eye = default;
        if (!GraphicsConfig.CarYielding || Camera.main == null) return false;
        eye = Camera.main.transform.position;
        return true;
    }

    public static bool Near(Vector3 position, Vector3 eye, bool wasNear)
        => (position - eye).sqrMagnitude < (wasNear ? FarDistance * FarDistance : NearDistance * NearDistance);

    public void Build(List<Vehicle> cars, List<BusMotion> buses)
    {
        foreach (var list in places.Values) { list.Clear(); pool.Push(list); }
        places.Clear();
        if (cars != null) foreach (var v in cars) { Add(v.inside); Add(v.ahead); Add(v.passage); }
        if (buses != null) foreach (var bus in buses) { Add(bus.Inside); Add(bus.Ahead); Add(bus.Passage); }
    }

    private void Add(YieldClaim claim)
    {
        if (claim.Place == 0) return;
        if (!places.TryGetValue(claim.Place, out var list)) places.Add(claim.Place, list = pool.Count > 0 ? pool.Pop() : new());
        list.Add(claim);
    }

    /// <summary>Whether claim must wait outside. Once let in, a user is never stopped again, so it cannot come to a halt halfway.</summary>
    public bool MustWait(YieldClaim claim)
    {
        if (claim.Place == 0 || claim.Granted) return false;
        // Undecided until just before braking must begin. A front already well past the line cannot wait there anymore.
        if (claim.Entrance > RoadMotionControl.StoppingDistance(claim.Speed) + 3f) return false;
        if (claim.Entrance >= -1f)
        {
            if (claim.ExitBlocked) return true;
            if (places.TryGetValue(claim.Place, out var list))
                foreach (var other in list)
                {
                    if (other == claim) continue;
                    if (other.Entry == claim.Entry)
                    {
                        if (!other.Granted && other.Entrance < claim.Entrance) return true;
                        continue;
                    }
                    if (!other.Granted && (other.ExitBlocked || other.Entrance > Horizon * Mathf.Max(1f, other.Speed) || !other.Precedes(claim))) continue;
                    if (claim.Conflicts(other)) return true;
                }
        }
        claim.Granted = true;
        return false;
    }
}

/// <summary>Junctions near the camera where streets meet, with the rules read from their roads.</summary>
internal sealed class RoadJunctions
{
    internal sealed class Junction
    {
        public bool Shared;          // Whether at least three roads meet, outside motorway merges.
        public bool HasMain;
        public RoadJunctionPriority.MinorJunctionMain Main;
        public Vector3 Position;
        public bool Near;
        public float Expires;
        public readonly Dictionary<int, float> StopLines = new();   // Path -> distance from its end to where vehicles wait.
    }

    private const float Lifetime = 3f;   // Roads change only by the player's edits, so rereading them occasionally is enough. Spread by node over later frames.
    private readonly Dictionary<int, Junction> junctions = new();
    public void Clear() => junctions.Clear();

    /// <summary>The junction at the end of path, or null where vehicles do not yield. end is the path's drawn end there.</summary>
    public Junction At(PathManager paths, int node, PathSummary path, Vector3 end, Vector3 eye)
    {
        if (!junctions.TryGetValue(node, out var junction) || Time.unscaledTime >= junction.Expires)
        {
            bool wasNear = junction != null && junction.Near;
            junction = new Junction { Position = junction?.Position ?? end, Near = wasNear, Expires = Time.unscaledTime + Lifetime + (node & 15) * .1f };
            junctions[node] = junction;
            var roads = paths.GetPathsConnectedToNode(node);
            roads.RemoveAll(p => p.status != Constants.STATUS_ACTIVE || !RoadMarkingRules.IsRoad(p));
            junction.Shared = roads.Count >= 3 && paths.GetMotorwayMerge(node) == null;
            if (junction.Shared) junction.HasMain = RoadJunctionPriority.TryResolve(node, roads, p => RoadMarkingRules.Outward(p, node), out junction.Main);
        }
        if (!junction.Shared) return null;
        junction.Near = RoadYielding.Near(junction.Position, eye, junction.Near);
        return junction.Near ? junction : null;
    }

    /// <summary>Distance from the path's end to where front bumpers wait: just before the painted stop line, or where one would be.</summary>
    public static float StopLine(Junction junction, int node, PathSummary path, float length)
    {
        if (junction.StopLines.TryGetValue(path.path_id, out float distance)) return distance;
        RoadPath.GetPathMasterParams(path, out _, out float sidewalk, out _, out _, out _, out _, out _, out _, out _, out _, out _);
        bool crosswalk = length >= 16f && RoadMarkingRules.Available(path, node) != RoadMarkingTurns.None && RoadMarkingRules.HasCrosswalk(path, node, sidewalk);
        return junction.StopLines[path.path_id] = (crosswalk ? RoadMarkingRules.CrosswalkStopLine : RoadMarkingRules.StopLine) + .3f;
    }
}
