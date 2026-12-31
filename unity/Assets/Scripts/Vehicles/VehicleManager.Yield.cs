using UnityEngine;

/// <summary>
/// How ordinary cars take others into account: which junction or narrow stretch each car is about to enter, and how far it moves aside for
/// oncoming traffic. <see cref="RoadYielding"/> decides who goes first. Away from the camera, and with the graphics setting off, cars only keep
/// their lane, follow the car ahead, and steer around parked vehicles.
/// </summary>
public partial class VehicleManager
{
    private const float WidestHalf = 1.3f;       // Half width of the widest vehicle; stretches where even two of these fit need no yielding.
    private const float PassingSpeed = 3f;       // Speed while squeezing past each other.
    private const float Verge = .5f;             // How far cars may leave a road without sidewalks to let each other pass.

    private readonly RoadYielding yielding = new();
    internal readonly RoadJunctions Junctions = new();

    private void PrepareYielding()
    {
        bool enabled = RoadYielding.TryEye(out var eye);
        foreach (var v in active)
        {
            v.asideTarget = 0; v.speedLimit = float.PositiveInfinity;
            if (!enabled || v.fading || v.ExitingRoad)
            {
                v.inside.Clear(); v.ahead.Clear(); v.passage.Clear();
                continue;
            }
            if (!v.InIntersection && v.distanceSinceJunction >= v.Length * .5f) v.inside.Clear();
            else if (v.inside.Place != 0) v.inside.Along = v.InIntersection ? v.connectorS : v.inside.Path.Length + v.distanceSinceJunction;
            ApproachJunction(v, eye);
            ApproachPassage(v.passage, v.pathId, v.forward, v.lane, v.Progress, v.speed, v.HalfWidth, v.Length, v == DrivenVehicle || v.passThrough > 0, eye);
            v.passage.Urgent = v.stuckSeconds >= RoadYielding.UrgentSeconds;
            MeetOncoming(v, eye);
        }
        yielding.Build(active, TransitVehicleManager.Instance?.Buses);
    }

    private void ApproachJunction(Vehicle v, Vector3 eye)
    {
        var claim = v.ahead;
        float distance = v.DistanceToEnd;
        var path = v == DrivenVehicle || v.arrivalDistance >= 0 || distance > RoadYielding.LookAhead ? null : pathManager.GetPathData(v.pathId);
        if (path == null) { claim.Clear(); return; }
        int node = v.AheadNodeId(path.start_node_id, path.end_node_id);
        var junction = Junctions.At(pathManager, node, path, v.road.points[v.forward ? v.road.points.Length - 1 : 0], eye);
        if (junction == null) { claim.Clear(); return; }
        if (!StillValid(v.next)) v.next = ChooseNext(v, path, node);
        if (v.next == null) { claim.Clear(); return; }
        int nextPath = v.next.road.data.path_id;
        if (v.next.connector == null)
        {
            v.SampleLane(v.forward ? v.TotalLength : 0, out var p0, out var t0);
            probe.CopySize(v);
            probe.lane = v.next.lane;
            probe.SetPath(nextPath, v.next.road.line, v.next.forward);
            SetLane(probe, v.next.road, false);
            probe.SampleLane(probe.s, out var p1, out var t1);
            v.next.connector = Connect(p0, t0, p1, t1, node);
        }
        claim.Approach(node, v.next.connector);
        claim.Entry = (v.pathId, v.forward, v.lane);
        claim.Along = -distance;
        claim.Entrance = distance - v.Length * .5f - RoadJunctions.StopLine(junction, node, path, v.TotalLength);
        claim.Speed = v.speed; claim.HalfWidth = v.HalfWidth; claim.Length = v.Length;
        claim.RightOfWay = junction.HasMain && junction.Main.IsMain(v.pathId) && junction.Main.IsMain(nextPath);
        claim.Urgent = v.stuckSeconds >= RoadYielding.UrgentSeconds;
        claim.ExitBlocked = queue.ExitBlocked(nextPath, v.next.forward, v.next.lane, v.queue);
        if (v.passThrough > 0) claim.Granted = true;
    }

    private readonly Vehicle probe = new();   // Stand-in for measuring where a car would enter its next road.

    /// <summary>The way being entered stays known to others until the car's tail has left the junction.</summary>
    private static void EnterJunction(Vehicle v, int node)
    {
        (v.inside, v.ahead) = (v.ahead, v.inside);
        v.ahead.Clear();
        var claim = v.inside;
        claim.Approach(node, v.connector);
        claim.Entry = (v.entryPath, v.entryForward, v.entryLane);
        claim.Entrance = -v.Length;
        claim.Along = 0;
        claim.Speed = v.speed; claim.HalfWidth = v.HalfWidth; claim.Length = v.Length;
        claim.Granted = true;
    }

    /// <summary>
    /// Register on the next stretch where parked vehicles leave too little width for two wide vehicles. The side without parked vehicles has the
    /// right of way. goesFirst is for vehicles that never wait there: buses, which keep their timetable, and the car driven by the player.
    /// </summary>
    internal void ApproachPassage(YieldClaim claim, int path, bool forward, int lane, float progress, float speed, float halfWidth, float length, bool goesFirst, Vector3 eye)
    {
        var obstacles = ParkedVehicleManager.Obstacles(path);
        if (obstacles == null || !roads.TryGetValue(path, out var road) || !WatchesOncoming(road, eye)
            || !obstacles.TryAhead(progress - length * .5f, road.line.Length, forward, VergeOf(road), out int row, out int side, out float enter, out float room)
            || enter - progress > RoadYielding.LookAhead || room >= 4 * WidestHalf + RoadYielding.Separation) { claim.Clear(); return; }
        claim.Approach(-(((long)path << 8) | (uint)row) - 1, null);
        claim.Entry = (path, forward, lane);
        claim.Forward = forward; claim.Room = room;
        claim.Entrance = enter - progress - length * .5f;
        claim.Speed = speed; claim.HalfWidth = halfWidth; claim.Length = length;
        claim.RightOfWay = side != OutwardSide(forward);
        // Waiting right behind a junction would block it, so a car coming out of one goes on.
        if ((goesFirst || enter < length) && claim.Entrance <= RoadMotionControl.StoppingDistance(speed) + 3f) claim.Granted = true;
    }

    /// <summary>
    /// Where the lanes do not leave enough room for the next oncoming vehicle, move toward the edge before meeting it. Both sides share the
    /// shift as far as each has room, and slow down if it stays tight.
    /// </summary>
    private void MeetOncoming(Vehicle v, Vector3 eye)
    {
        if (v == DrivenVehicle || !roads.TryGetValue(v.pathId, out var road) || !WatchesOncoming(road, eye)) return;
        float total = v.TotalLength, progress = v.Progress;
        if (!queue.TryOncoming(v.pathId, !v.forward, total - progress, v.Length, out var other, out float gap)) return;
        float closing = v.speed + other.Speed;
        if (gap > Mathf.Max(20f, closing * 2.5f)) return;
        float meet = progress + Mathf.Max(0, gap) * (closing > .1f ? v.speed / closing : .5f);
        float at = Mathf.Clamp(v.forward ? meet : total - meet, 0, total);
        int side = OutwardSide(v.forward);
        float edge = road.lanes.Curb + VergeOf(road);
        float Outward(float lateral, float halfWidth, int toward)
            => v.obstacles == null ? lateral : v.obstacles.Avoid(at, lateral * toward, halfWidth) * toward;
        float mine = Outward(Mathf.Abs(v.laneOffset), v.HalfWidth, side), theirs = Outward(other.Outward, other.HalfWidth, -side);
        float shortage = v.HalfWidth + other.HalfWidth + RoadYielding.Separation - mine - theirs;
        if (shortage <= 0) return;
        float room = Mathf.Max(0, Outward(edge - v.HalfWidth, v.HalfWidth, side) - mine);
        float otherRoom = other.OwnCourse ? 0 : Mathf.Max(0, Outward(edge - other.HalfWidth, other.HalfWidth, -side) - theirs);
        v.asideTarget = Mathf.Min(room, Mathf.Max(shortage * .5f, shortage - otherRoom));
        if (room + otherRoom < shortage + RoadYielding.Separation) v.speedLimit = RoadMotionControl.ApproachSpeed(PassingSpeed, gap * .5f - RoadMotionControl.CarLength);
    }

    private static float VergeOf(Road road) => road.halfWidth - road.lanes.Curb < .01f ? Verge : 0;

    /// <summary>Side of the path geometry (+1 right) that traffic in a direction keeps to.</summary>
    private static int OutwardSide(bool forward) => (CityInfoStore.TrafficHand == Constants.TRAFFIC_HAND_LEFT ? -1 : 1) * (forward ? 1 : -1);

    private static bool WatchesOncoming(Road road, Vector3 eye)
    {
        if (!road.lanes.MeetsOncoming) return false;
        if (Time.unscaledTime >= road.nearExpires)
        {
            road.line.Sample(road.line.Project(eye), true, out var nearest, out _);
            road.near = RoadYielding.Near(nearest, eye, road.near);
            road.nearExpires = Time.unscaledTime + .5f;
        }
        return road.near;
    }
}
