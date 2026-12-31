using System;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Watching and manual driving for trains, buses, trams, monorails, and ferries boarded through <see cref="VehicleRide"/>.
/// In manual mode, the boarded consist detaches from its timetable clock into a dynamic route over active connected paths,
/// letting W/S control throttle/brake/reverse and the turn signal (A/D) pick the next branch at junctions while reusing normal consist rendering.
/// Where a road ends, a bus turns around; trains, trams, and ferries stop at the end of their track or route and can only back out.
/// </summary>
public sealed partial class TransitVehicleManager
{
    public int DrivenLineId { get; private set; } = -1;
    public Vector3 DrivePosition { get; private set; }
    public Vector3 DriveDirection { get; private set; } = Vector3.forward;
    public float DriveCarLength { get; private set; }
    /// <summary>Leading body in the ridden train's travel direction. null on the boarding frame before rendering.</summary>
    public GameObject DriveBody { get; private set; }
    public bool DriveWaiting { get; private set; }
    private int drivenTrain;
    private double driveOffset;
    private float driveDelta;

    private ManualTransitState manual;

    private sealed class ManualTransitState
    {
        public int lineId;
        public int train;
        public bool reversed;
        public double distance;
        public float velocity;
        public float consistLength;
        public bool hasPreview;
        public int selectedBranchPath = -1;
        public int preferredPath = -1;      // Branch to take at the junction ahead unless a turn is signalled; -1 for the straightest.
        public float nextRefresh;
        public int signal;                  // Turn signal: -1 left, 0 off, 1 right.
        public bool turns;                  // Whether the previewed branch is the signalled turn.
        public double turnEnd = double.PositiveInfinity;   // Distance at which the tail has made the signalled turn; finite only while making it.
        public float? turnaround;           // Progress (0-1) of a bus turning around where the road ends.
        public readonly TransitRouteGeometry.Route route = new();
        public readonly List<VehicleManager.DriveBranch> branches = new();
        public readonly List<(int pathId, bool forward, float angle)> branchTargets = new();
    }

    public bool IsManualDriving(int lineId, int train) => manual != null && manual.lineId == lineId && manual.train == train;

    public string ManualDriveCaption
    {
        get
        {
            if (manual == null) return "";
            return VehicleManager.FormatCaption(manual.branches, manual.selectedBranchPath);
        }
    }

    public int ManualSignal => manual?.signal ?? 0;

    public void SetManualSignal(int side)
    {
        if (manual == null || !lineById.TryGetValue(manual.lineId, out var line)) return;
        manual.signal = side;
        manual.turnEnd = double.PositiveInfinity;
        if (CanSwitchPreview()) RefreshManualBranches(line, manual.preferredPath);
    }

    /// <summary>Watch an existing rendered train, including buses. Keep the clock unchanged so its position does not jump.</summary>
    public bool Watch(int lineId, int train)
    {
        var line = lines.Find(item => item.data.line_agent_id == lineId);
        if (line == null || routeGeometry == null) return false;
        int trains = Trains(line);
        if (train < 0 || train >= trains) return false;
        double headway = Headway(line, trains);
        if (!PoseDrive(line, line.motion.Schedule(TrainTime(line, train, headway), headway * trains))) return false;
        DrivenLineId = lineId; drivenTrain = train;
        driveOffset = 0;
        return true;
    }

    /// <summary>Detach the watched consist from its timetable into free network manual control.</summary>
    public bool BeginManualDrive(int lineId, int train)
    {
        if (paths == null || routeGeometry == null) return false;
        if (!lineById.TryGetValue(lineId, out var line)) return false;
        int trains = Trains(line);
        if (train < 0 || train >= trains) return false;
        double headway = Headway(line, trains), cycle = headway * trains;
        double runTime = line.motion.Schedule(TrainTime(line, train, headway), cycle);
        int step = line.motion.AtTime(runTime, out double dist, out _);
        if (step < 0 || line.runs.Count == 0) return false;

        int refIndex = FindRunIndex(line.runs, dist);
        var refRun = line.runs[refIndex];
        bool refForward = line.motion.Steps[step].to_fraction > line.motion.Steps[step].from_fraction;
        if (refRun.Forward != refForward && refIndex > 0 && Math.Abs(refRun.start - dist) < .001)
            refRun = line.runs[--refIndex];

        if (!routeGeometry.EnsurePath(refRun.path)) return false;
        float pathLen = routeGeometry.GetPathLength(refRun.path);
        if (pathLen <= .01f) return false;

        float frac = refRun.from + (float)((dist - refRun.start) / Math.Max(.001, refRun.end - refRun.start)) * (refRun.to - refRun.from);
        frac = Mathf.Clamp01(frac);
        bool forward = refRun.Forward;
        double centerDist = forward ? frac * pathLen : (1f - frac) * pathLen;

        var state = new ManualTransitState
        {
            lineId = lineId,
            train = train,
            reversed = line.motion.Reversed[step],
            distance = centerDist,
            velocity = 0f,
            consistLength = line.ConsistLength,
        };
        state.route.VehicleType = line.type;
        state.route.ConsistLength = line.ConsistLength;
        foreach (int stopPath in line.StopPaths) state.route.StopPaths.Add(stopPath);
        RegisterStopIfPlatform(state.route, refRun.path);
        state.route.runs.Add(MakeManualRun(refRun.path, forward, 0.0, pathLen));

        manual = state;
        DrivenLineId = lineId;
        drivenTrain = train;

        // Seed behind the consist from the line's previous runs (or connected tracks) so rear cars stay placed at start.
        int prevHint = refIndex > 0 && line.runs[refIndex - 1].path != refRun.path ? line.runs[refIndex - 1].path : -1;
        EnsureRearRuns(line, prevHint);

        // Seed the next branch ahead, preferring the line's scheduled next path when available.
        int nextHint = refIndex + 1 < line.runs.Count && line.runs[refIndex + 1].path != refRun.path ? line.runs[refIndex + 1].path : -1;
        RefreshManualBranches(line, nextHint);
        return true;
    }

    private void RefreshGeometryForTrain(Line line, int train, out Vector3? near)
    {
        near = null;
        if (paths == null || line == null) return;
        int count = Trains(line);
        if (train < 0 || train >= count) return;
        double headway = Headway(line, count), cycle = headway * count;
        int stepIndex = line.motion.AtTime(line.motion.Schedule(TrainTime(line, train, headway), cycle), out _, out _);
        if (stepIndex < 0 || stepIndex >= line.motion.Steps.Count) return;
        var step = line.motion.Steps[stepIndex];
        if (paths.TryGetPathPolyline(step.path_id, out var points, false) && points.Count > 1)
        {
            var path = new VehiclePolyline(points);
            path.Sample(path.Length * (step.from_fraction + step.to_fraction) * .5f, true, out var point, out _);
            near = point;
            RefreshGeometry(point);
        }
    }

    public void EndManualDrive()
    {
        if (manual == null) return;
        int lineId = manual.lineId;
        int train = manual.train;
        manual = null;
        if (DrivenLineId != lineId || drivenTrain != train || !lineById.TryGetValue(lineId, out var line)) return;
        // Returning from a far manual position needs route geometry reloaded around the timetable position, or DriveWaiting would stall.
        driveOffset = 0;
        RefreshGeometryForTrain(line, train, out var near);
        int count = Trains(line);
        if (train < 0 || train >= count) return;
        double headway = Headway(line, count);
        if (!PoseDrive(line, line.motion.Schedule(TrainTime(line, train, headway), headway * count)) && near.HasValue)
        {
            DrivePosition = near.Value;
            DriveWaiting = true;
            DriveBody = null;
        }
    }

    /// <summary>Advance manual throttle/reverse (W/S) for the active consist.</summary>
    public void UpdateManualInput(float dt)
    {
        if (manual == null || paths == null || routeGeometry == null) return;
        if (!lineById.TryGetValue(manual.lineId, out var line)) { manual = null; return; }

        // Paths ahead may load only after the consist has entered the current one, so look again until its nose reaches the junction.
        if (Time.unscaledTime >= manual.nextRefresh && (!manual.hasPreview || CanSwitchPreview())) RefreshManualBranches(line, manual.preferredPath);

        if (manual.turnaround.HasValue)
        {
            manual.turnaround += dt / BusTurnaroundSeconds;
            if (manual.turnaround >= 1f) FinishTurnaround(line);
            return;
        }

        bool focused = Application.isFocused;
        bool forwardKey = focused && InputUtil.KeyPressed(Key.W);
        bool reverseKey = focused && InputUtil.KeyPressed(Key.S);

        float maxForward = line.type == Constants.VEHICLE_BUS ? 18f : line.type == Constants.VEHICLE_FERRY ? 12f : 30f;
        float maxReverse = line.type == Constants.VEHICLE_FERRY ? 6f : 12f;
        float accel = line.type == Constants.VEHICLE_BUS ? 10f : 7f;
        float brake = 18f;
        float coast = 7f;

        if (dt > 0f)
        {
            if (forwardKey && !reverseKey)
            {
                float rate = manual.velocity < 0f ? brake : accel;
                manual.velocity = Mathf.MoveTowards(manual.velocity, maxForward, rate * dt);
            }
            else if (reverseKey && !forwardKey)
            {
                float rate = manual.velocity > 0f ? brake : accel;
                manual.velocity = Mathf.MoveTowards(manual.velocity, -maxReverse, rate * dt);
            }
            else
            {
                manual.velocity = Mathf.MoveTowards(manual.velocity, 0f, coast * dt);
            }

            if (Mathf.Abs(manual.velocity) > 1e-4f)
            {
                manual.distance += manual.velocity * dt;
                SyncManualRuns(line);
            }
        }
    }

    /// <summary>Whether the nose has not entered the previewed branch yet, so that another one can still be taken.</summary>
    private bool CanSwitchPreview()
    {
        if (manual == null || !manual.hasPreview || manual.route.runs.Count < 2) return false;
        var preview = manual.route.runs[manual.route.runs.Count - 1];
        double headDist = manual.distance + manual.consistLength * .5;
        return headDist < preview.start - .1;
    }

    private void SyncManualRuns(Line line)
    {
        double half = manual.consistLength * .5;

        // Forward progression: commit previewed branch once the nose enters it, then pick the next junction ahead.
        for (int guard = 0; guard < 8 && manual.hasPreview; guard++)
        {
            var preview = manual.route.runs[manual.route.runs.Count - 1];
            if (manual.distance + half < preview.start) break;
            manual.hasPreview = false;
            if (manual.turns) manual.turnEnd = preview.start + half;
            RefreshManualBranches(line, -1);
        }
        if (manual.distance >= manual.turnEnd) { manual.signal = 0; manual.turnEnd = double.PositiveInfinity; }

        // Backward progression: if backing out of the latest committed segment, turn it back into a switchable branch.
        for (int guard = 0; guard < 8; guard++)
        {
            int committedCount = manual.route.runs.Count - (manual.hasPreview ? 1 : 0);
            if (committedCount < 2) break;
            var lastCommitted = manual.route.runs[committedCount - 1];
            if (manual.distance + half >= lastCommitted.start - .5) break;
            int previousChoice = lastCommitted.path;
            if (manual.hasPreview)
            {
                manual.route.runs.RemoveAt(manual.route.runs.Count - 1);
                manual.hasPreview = false;
            }
            manual.route.runs.RemoveAt(manual.route.runs.Count - 1);
            manual.turnEnd = double.PositiveInfinity;
            RefreshManualBranches(line, previousChoice);
        }

        EnsureRearRuns(line, -1);

        // Trim old history far behind the tail to bound memory during long drives.
        while (manual.route.runs.Count > 24 && manual.distance - half > manual.route.runs[0].end + 60.0)
        {
            manual.route.runs.RemoveAt(0);
        }

        // Clamp safely at dead ends (ahead or behind) so the consist never leaves valid track.
        var first = manual.route.runs[0];
        var last = manual.route.runs[manual.route.runs.Count - 1];
        double minDist = first.start + half + .25;
        double maxDist = last.end - half - .25;
        if (minDist <= maxDist)
        {
            if (manual.distance < minDist) { manual.distance = minDist; if (manual.velocity < 0f) manual.velocity = 0f; }
            else if (manual.distance > maxDist)
            {
                manual.distance = maxDist;
                if (manual.velocity > 0f)
                {
                    manual.velocity = 0f;
                    if (CanTurnAround(line)) manual.turnaround = 0f;
                }
            }
        }
        else
        {
            manual.distance = (first.start + last.end) * .5;
            manual.velocity = 0f;
        }
    }

    /// <summary>
    /// Whether the bus stands where the road really ends and may drive back the same way. Checks the connected paths themselves,
    /// because the branch list also lacks roads that are merely not loaded yet.
    /// </summary>
    private bool CanTurnAround(Line line)
    {
        if (line.type != Constants.VEHICLE_BUS) return false;
        var runs = manual.route.runs;
        for (int i = FindRunIndex(runs, manual.distance); i < runs.Count; i++)
            if (!CanManualEnter(line, paths.GetPathData(runs[i].path), !runs[i].Forward)) return false;
        var last = runs[runs.Count - 1];
        var data = paths.GetPathData(last.path);
        int node = last.Forward ? data.end_node_id : data.start_node_id;
        return !paths.GetPathsConnectedToNode(node).Exists(p => p.path_id != last.path && CanManualEnter(line, p, p.start_node_id == node));
    }

    /// <summary>Continue on the same road in the opposite direction, mirroring the route at the bus's center so that it stays in place.</summary>
    private void FinishTurnaround(Line line)
    {
        manual.turnaround = null;
        var runs = manual.route.runs;
        int center = FindRunIndex(runs, manual.distance);
        var mirrored = new List<TransitRouteGeometry.Run>();
        for (int i = runs.Count - 1; i >= center; i--)
            mirrored.Add(MakeManualRun(runs[i].path, !runs[i].Forward, 2 * manual.distance - runs[i].end, 2 * manual.distance - runs[i].start));
        runs.Clear();
        runs.AddRange(mirrored);
        manual.hasPreview = false;
        manual.turnEnd = double.PositiveInfinity;
        RefreshManualBranches(line, -1);
        SyncManualRuns(line);
    }

    private void EnsureRearRuns(Line line, int preferredPath)
    {
        double half = manual.consistLength * .5;
        for (int guard = 0; guard < 6; guard++)
        {
            var first = manual.route.runs[0];
            if (manual.distance - half >= first.start + 15.0) break;
            if (!TryPrependRearRun(line, first, guard == 0 ? preferredPath : -1)) break;
        }
    }

    private bool TryPrependRearRun(Line line, TransitRouteGeometry.Run first, int preferredPath)
    {
        var data = paths.GetPathData(first.path);
        if (data == null) return false;
        int rearNode = first.Forward ? data.start_node_id : data.end_node_id;
        if (!paths.TryGetPathPolyline(first.path, out var firstPts, false) || firstPts.Count < 2) return false;
        var firstPoly = new VehiclePolyline(firstPts);
        firstPoly.Sample(first.Forward ? 0f : firstPoly.Length, !first.Forward, out _, out var backwardDir);
        backwardDir.y = 0f;

        int chosenPath = -1;
        bool chosenForward = true;
        float bestAngle = float.PositiveInfinity;
        foreach (var cand in paths.GetPathsConnectedToNode(rearNode))
        {
            if (cand.path_id == first.path) continue;
            // Entering first from rearNode means cand arrives at rearNode.
            bool candForward = cand.end_node_id == rearNode;
            if (!candForward && cand.start_node_id != rearNode) continue;
            if (!CanManualEnter(line, cand, candForward)) continue;
            if (!paths.TryGetPathPolyline(cand.path_id, out var candPts, false) || candPts.Count < 2) continue;
            var candPoly = new VehiclePolyline(candPts);
            candPoly.Sample(candForward ? candPoly.Length : 0f, !candForward, out _, out var outBack);
            outBack.y = 0f;
            float angle = Mathf.Abs(Vector3.SignedAngle(backwardDir, outBack, Vector3.up));
            if (line.type != Constants.VEHICLE_BUS && angle > 115f && cand.path_id != preferredPath) continue;
            if (cand.path_id == preferredPath) { chosenPath = cand.path_id; chosenForward = candForward; break; }
            if (angle < bestAngle) { bestAngle = angle; chosenPath = cand.path_id; chosenForward = candForward; }
        }
        if (chosenPath < 0 || !routeGeometry.EnsurePath(chosenPath)) return false;
        float len = routeGeometry.GetPathLength(chosenPath);
        if (len <= .01f) return false;
        RegisterStopIfPlatform(manual.route, chosenPath);
        manual.route.runs.Insert(0, MakeManualRun(chosenPath, chosenForward, first.start - len, first.start));
        return true;
    }

    private void RefreshManualBranches(Line line, int preferredPath)
    {
        if (manual == null || manual.route.runs.Count == 0) return;
        manual.preferredPath = preferredPath;
        manual.nextRefresh = Time.unscaledTime + .5f;
        manual.turns = false;
        if (manual.hasPreview)
        {
            manual.route.runs.RemoveAt(manual.route.runs.Count - 1);
            manual.hasPreview = false;
        }
        manual.branches.Clear();
        manual.branchTargets.Clear();
        manual.selectedBranchPath = -1;

        var current = manual.route.runs[manual.route.runs.Count - 1];
        var data = paths.GetPathData(current.path);
        if (data == null) return;
        int aheadNode = current.Forward ? data.end_node_id : data.start_node_id;
        if (!paths.TryGetPathPolyline(current.path, out var curPts, false) || curPts.Count < 2) return;
        var curPoly = new VehiclePolyline(curPts);
        curPoly.Sample(current.Forward ? curPoly.Length : 0f, current.Forward, out _, out var incoming);
        incoming.y = 0f;

        foreach (var cand in paths.GetPathsConnectedToNode(aheadNode))
        {
            if (cand.path_id == current.path) continue;
            bool candForward = cand.start_node_id == aheadNode;
            if (!candForward && cand.end_node_id != aheadNode) continue;
            if (!CanManualEnter(line, cand, candForward)) continue;
            if (!paths.TryGetPathPolyline(cand.path_id, out var candPts, false) || candPts.Count < 2) continue;
            var candPoly = new VehiclePolyline(candPts);
            candPoly.Sample(candForward ? 0f : candPoly.Length, candForward, out _, out var outgoing);
            outgoing.y = 0f;
            float angle = Vector3.SignedAngle(incoming, outgoing, Vector3.up);
            if (line.type != Constants.VEHICLE_BUS && Mathf.Abs(angle) > 115f && cand.path_id != preferredPath) continue;
            manual.branchTargets.Add((cand.path_id, candForward, angle));
        }

        manual.branchTargets.Sort((a, b) => VehicleManager.CompareBranches(new(a.pathId, a.angle), new(b.pathId, b.angle)));
        foreach (var t in manual.branchTargets)
            manual.branches.Add(new VehicleManager.DriveBranch(t.pathId, t.angle));

        if (manual.branchTargets.Count == 0) return;

        int chosen = VehicleManager.PickBranch(manual.branches, double.IsPositiveInfinity(manual.turnEnd) ? manual.signal : 0, out manual.turns);
        int preferred = manual.branchTargets.FindIndex(target => target.pathId == preferredPath);
        if (!manual.turns && preferred >= 0) chosen = preferred;
        manual.selectedBranchPath = manual.branchTargets[chosen].pathId;
        ReplacePreviewRun(chosen);
    }

    private void ReplacePreviewRun(int branchIndex)
    {
        if (manual == null || branchIndex < 0 || branchIndex >= manual.branchTargets.Count) return;
        if (manual.hasPreview)
        {
            manual.route.runs.RemoveAt(manual.route.runs.Count - 1);
            manual.hasPreview = false;
        }
        var target = manual.branchTargets[branchIndex];
        if (!routeGeometry.EnsurePath(target.pathId)) return;
        float len = routeGeometry.GetPathLength(target.pathId);
        if (len <= .01f) return;
        var prev = manual.route.runs[manual.route.runs.Count - 1];
        RegisterStopIfPlatform(manual.route, target.pathId);
        manual.route.runs.Add(MakeManualRun(target.pathId, target.forward, prev.end, prev.end + len));
        manual.hasPreview = true;
    }

    private bool CanManualEnter(Line line, PathSummary cand, bool forward)
    {
        if (cand == null || cand.status != Constants.STATUS_ACTIVE) return false;
        bool platform = (MasterDataStore.Instance?.GetPathMaster(cand.path_variant)?.platform_width ?? 0f) > 0f;
        bool dirOk = platform || VehicleManager.DirectionAllowsEntry(cand.travel_direction, forward);
        if (!dirOk) return false;
        return line.type switch
        {
            Constants.VEHICLE_BUS => cand.path_type == Constants.PATH_STREET || cand.path_type == Constants.PATH_MOTORWAY,
            Constants.VEHICLE_TRAM => LrtRoadParts.IsLrt(cand.path_variant) || cand.path_type == Constants.PATH_TRACK,
            Constants.VEHICLE_MONORAIL => cand.path_type == Constants.PATH_MONORAIL,
            Constants.VEHICLE_FERRY => cand.path_type == Constants.PATH_FERRY,
            _ => cand.path_type == Constants.PATH_TRACK,
        };
    }

    private void RegisterStopIfPlatform(TransitRouteGeometry.Route route, int pathId)
    {
        var data = paths.GetPathData(pathId);
        if (data != null && (MasterDataStore.Instance?.GetPathMaster(data.path_variant)?.platform_width ?? 0f) > 0f)
            route.StopPaths.Add(pathId);
    }

    private static TransitRouteGeometry.Run MakeManualRun(int pathId, bool forward, double start, double end) =>
        new TransitRouteGeometry.Run
        {
            path = pathId,
            start = start,
            end = end,
            from = forward ? 0f : 1f,
            to = forward ? 1f : 0f,
        };

    private static int FindRunIndex(List<TransitRouteGeometry.Run> runs, double distance)
    {
        int lo = 0, hi = runs.Count - 1;
        while (lo < hi) { int mid = (lo + hi + 1) / 2; if (runs[mid].start <= distance) lo = mid; else hi = mid - 1; }
        return lo;
    }

    private void CollectManualPaths(HashSet<int> target)
    {
        if (manual == null) return;
        foreach (var run in manual.route.runs) target.Add(run.path);
        foreach (var branch in manual.branchTargets) target.Add(branch.pathId);
    }

    private bool PlaceManualCars(Line line, float spacing, Vector3[] positions, Vector3[] directions, out bool reversed)
    {
        reversed = manual.reversed;
        if (manual.route.runs.Count == 0) return false;
        foreach (var run in manual.route.runs) routeGeometry.EnsurePath(run.path);
        int idx = FindRunIndex(manual.route.runs, manual.distance);
        bool fwd = manual.route.runs[idx].Forward;
        if (line.type != Constants.VEHICLE_BUS)
            return routeGeometry.SampleConsist(manual.route, manual.distance, fwd, spacing, positions, directions);
        for (int car = 0; car < positions.Length; car++)
        {
            double offset = ((positions.Length - 1) * .5 - car) * spacing;
            if (!routeGeometry.SampleBus(manual.route, manual.distance + offset, manual.distance, fwd, spacing, out positions[car], out directions[car]))
                return false;
            if (manual.turnaround.HasValue) SwingAround(manual.route.runs[idx].path, manual.turnaround.Value, ref positions[car], ref directions[car]);
        }
        return true;
    }

    /// <summary>Leading vehicle position/orientation at boarding time, subsequently updated each frame by DrawLine.</summary>
    private bool PoseDrive(Line line, double time)
    {
        int step = line.motion.AtTime(time, out double distance, out _);
        if (step < 0) return false;
        bool forward = line.motion.Steps[step].to_fraction > line.motion.Steps[step].from_fraction;
        float spacing = CarLength(line);
        double front = (line.positions.Length - 1) * .5 * spacing;
        Vector3 position, direction;
        bool sampled = line.type == Constants.VEHICLE_BUS
            ? routeGeometry.SampleBus(line, distance + front, distance, forward, spacing, out position, out direction)
            : routeGeometry.Sample(line, distance + front, distance, forward, out position, out direction);
        if (!sampled) return false;
        DrivePosition = position; DriveDirection = direction; DriveCarLength = spacing; DriveWaiting = false; DriveBody = null;
        return true;
    }

    public void StopDrive()
    {
        bool wasManual = manual != null;
        manual = null;
        DrivenLineId = -1; drivenTrain = 0; driveOffset = 0; DriveWaiting = false; DriveBody = null;
        if (wasManual) scanTimer = 0f;
    }
}
