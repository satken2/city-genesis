using System.Collections.Generic;
using UnityEngine;
using InputKey = UnityEngine.InputSystem.Key;

/// <summary>
/// Manual driving for a car boarded through <see cref="VehicleRide"/>.
/// Keeps lane alignment and intersection geometry while letting the player control throttle/brake/reverse (W/S)
/// and choose the next branch at junctions (A/D). Ending manual mode hands the car straight back to NPC traffic.
/// </summary>
public partial class VehicleManager
{
    public Vehicle DrivenVehicle { get; private set; }
    public int RequestedDrivePath { get; set; } = -1;

    private float manualVelocity;
    private int manualBranchPath = -1;
    private float nextManualBranchRefresh;
    private readonly List<DriveBranch> manualBranches = new();

    private const float ManualAccel = 14f;
    private const float ManualBrakeDecel = 28f;
    private const float ManualCoastDecel = 10f;
    private const float ManualReverseAccel = 8f;
    private const float ManualMaxReverse = 8f;
    private const float ManualMinMaxForward = 14f;

    public readonly struct DriveBranch
    {
        public readonly int Path;
        public readonly float Angle;
        public DriveBranch(int path, float angle) { Path = path; Angle = angle; }
    }

    public string ManualDriveCaption
    {
        get
        {
            if (DrivenVehicle == null) return "";
            string next = manualBranches.Count > 0 ? FormatBranchArrows(manualBranches, RequestedDrivePath) : "";
            return string.IsNullOrEmpty(next)
                ? "Manual | W/S: drive/rev | R-drag: look | Esc: leave"
                : $"Manual | W/S: drive/rev | A/D: {next} | R-drag: look | Esc: leave";
        }
    }

    /// <summary>Take manual control of an already-running vehicle.</summary>
    public bool BeginManualDrive(Vehicle v)
    {
        if (!IsActive(v)) return false;
        if (FollowedVehicle == v) StopFollow();
        v.arrivalPending = false;
        v.ReleaseArrival();
        v.next = null;
        DrivenVehicle = v;
        manualVelocity = v.speed;
        RequestedDrivePath = -1;
        manualBranchPath = -1;
        nextManualBranchRefresh = 0f;
        RefreshManualBranches();
        return true;
    }

    /// <summary>Return the manually driven car to normal NPC traffic without removing it.</summary>
    public void EndManualDrive()
    {
        var v = DrivenVehicle;
        DrivenVehicle = null;
        RequestedDrivePath = -1;
        manualBranchPath = -1;
        manualBranches.Clear();
        if (v != null && IsActive(v))
        {
            v.speed = Mathf.Max(.1f, manualVelocity);
            v.connectorSpeed = v.speed;
            SetMotion(v);
        }
        manualVelocity = 0f;
    }

    /// <summary>Process W/S throttle-reverse and A/D branch selection once per frame.</summary>
    public void UpdateManualInput(float dt)
    {
        var v = DrivenVehicle;
        if (v == null) return;

        bool focused = Application.isFocused;
        bool forwardKey = focused && InputUtil.KeyPressed(InputKey.W);
        bool reverseKey = focused && InputUtil.KeyPressed(InputKey.S);

        float free = TryGetMotion(v.pathId, out var timing) ? timing.FreeSpeed : v.motionFreeSpeed;
        float maxForward = Mathf.Max(ManualMinMaxForward, free * 1.4f);

        if (dt > 0f)
        {
            if (forwardKey && !reverseKey)
            {
                float rate = manualVelocity < 0f ? ManualBrakeDecel : ManualAccel;
                manualVelocity = Mathf.MoveTowards(manualVelocity, maxForward, rate * dt);
            }
            else if (reverseKey && !forwardKey)
            {
                float rate = manualVelocity > 0f ? ManualBrakeDecel : ManualReverseAccel;
                manualVelocity = Mathf.MoveTowards(manualVelocity, -ManualMaxReverse, rate * dt);
            }
            else
            {
                manualVelocity = Mathf.MoveTowards(manualVelocity, 0f, ManualCoastDecel * dt);
            }
        }

        if (v.InIntersection)
        {
            manualBranches.Clear();
            return;
        }

        if (manualBranchPath != v.pathId || Time.unscaledTime >= nextManualBranchRefresh)
        {
            RefreshManualBranches();
        }

        if (focused && manualBranches.Count > 1)
        {
            int selected = manualBranches.FindIndex(branch => branch.Path == RequestedDrivePath);
            if (selected < 0) selected = 0;
            if (InputUtil.KeyWasPressedThisFrame(InputKey.A) || InputUtil.KeyWasPressedThisFrame(InputKey.LeftArrow))
            {
                selected = (selected - 1 + manualBranches.Count) % manualBranches.Count;
                RequestedDrivePath = manualBranches[selected].Path;
            }
            else if (InputUtil.KeyWasPressedThisFrame(InputKey.D) || InputUtil.KeyWasPressedThisFrame(InputKey.RightArrow))
            {
                selected = (selected + 1) % manualBranches.Count;
                RequestedDrivePath = manualBranches[selected].Path;
            }
        }
    }

    private void RefreshManualBranches()
    {
        manualBranches.Clear();
        var v = DrivenVehicle;
        if (v == null || v.InIntersection) return;
        manualBranchPath = v.pathId;
        nextManualBranchRefresh = Time.unscaledTime + .2f;
        var data = pathManager.GetPathData(v.pathId);
        if (data == null) return;
        CollectCandidates(v, v.AheadNodeId(data.start_node_id, data.end_node_id));
        for (int i = 0; i < candidates.Count; i++)
            manualBranches.Add(new DriveBranch(candidates[i].road.data.path_id, CandidateAngle(v, i)));
        manualBranches.Sort((a, b) => { int c = a.Angle.CompareTo(b.Angle); return c != 0 ? c : a.Path.CompareTo(b.Path); });
        if (manualBranches.Count > 0)
            RequestedDrivePath = candidates[ChooseDriveCandidate(v)].road.data.path_id;
        else
            RequestedDrivePath = -1;
    }

    public static string FormatBranchArrows(List<DriveBranch> branches, int selectedPath)
    {
        string text = "";
        for (int i = 0; i < branches.Count; i++)
        {
            var b = branches[i];
            string arrow = Mathf.Abs(b.Angle) > 150f ? "↓" : b.Angle < -25f ? "←" : b.Angle > 25f ? "→" : "↑";
            if (i > 0) text += " ";
            text += b.Path == selectedPath ? "[" + arrow + "]" : arrow;
        }
        return text;
    }

    private float CollectCandidates(Vehicle v, int node)
    {
        candidates.Clear();
        float total = 0;
        RoadMarkingTurns allowed = RoadMarkingTurns.None;
        Vector2 incoming = Vector2.zero;
        // Let manually driven cars pick any connected road at a junction regardless of the lane's turn arrow paint.
        if (v != DrivenVehicle && v.TotalLength >= 25f && roads.TryGetValue(v.pathId, out var current) && RoadMarkingRules.HasPaint(current.data))
        {
            var available = RoadMarkingRules.Available(current.data, node);
            allowed = RoadMarkingRules.ForLane(available, v.lane, current.lanes.Count, CityInfoStore.TrafficHand);
            incoming = -RoadMarkingRules.Outward(current.data, node);
        }
        foreach (var data in pathManager.GetPathsConnectedToNode(node))
        {
            if (data.path_id == v.pathId || !Drivable(data) || !roads.TryGetValue(data.path_id, out var road)) continue;
            bool forward = data.start_node_id == node;
            if (!forward && data.end_node_id != node) continue;
            if (!DirectionAllowsEntry(data.travel_direction, forward)) continue;
            if (allowed != RoadMarkingTurns.None && (RoadMarkingRules.Turn(incoming, RoadMarkingRules.Outward(data, node)) & allowed) == 0) continue;
            float weight = Traffic(data, v.vehicleType);
            candidates.Add((road, forward, weight)); total += weight;
        }
        return total;
    }

    private float CandidateAngle(Vehicle v, int index)
    {
        v.road.Sample(v.forward ? v.TotalLength : 0, v.forward, out _, out var incoming);
        var candidate = candidates[index];
        candidate.road.line.Sample(candidate.forward ? 0 : candidate.road.line.Length, candidate.forward, out _, out var outgoing);
        incoming.y = outgoing.y = 0;
        return Vector3.SignedAngle(incoming, outgoing, Vector3.up);
    }

    private int ChooseDriveCandidate(Vehicle v)
    {
        int chosen = 0;
        float best = float.PositiveInfinity;
        for (int i = 0; i < candidates.Count; i++)
        {
            if (candidates[i].road.data.path_id == RequestedDrivePath) return i;
            float angle = Mathf.Abs(CandidateAngle(v, i));
            if (angle < best || (Mathf.Approximately(angle, best) && candidates[i].road.data.path_id < candidates[chosen].road.data.path_id))
            { best = angle; chosen = i; }
        }
        return chosen;
    }
}
