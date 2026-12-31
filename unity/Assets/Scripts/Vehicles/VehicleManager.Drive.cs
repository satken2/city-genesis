using System.Collections.Generic;
using UnityEngine;
using InputKey = UnityEngine.InputSystem.Key;

/// <summary>
/// The car boarded through <see cref="VehicleRide"/>, and its manual driving: W/S control throttle/brake/reverse, and the turn signal (A/D) picks the
/// branches. Without a signal it goes straight on. Lanes and junction geometry stay those of normal traffic.
/// Outside manual mode the ridden car drives as normal traffic.
/// </summary>
public partial class VehicleManager
{
    public Vehicle RiddenVehicle { get; private set; }
    /// <summary>The ridden car while the player drives it.</summary>
    public Vehicle DrivenVehicle { get; private set; }
    /// <summary>Turn signal of the driven car: -1 left, 0 off, 1 right. It stays on until a turn to that side has been made.</summary>
    public int Signal { get; private set; }

    private bool signalUsed;    // The signalled turn is being made, so the signal no longer counts for the junction after it.
    private float manualVelocity;
    private int manualBranchPath = -1;
    private float nextManualBranchRefresh;
    private int nextBranch = -1;   // Road the caption marks as the one to be taken.
    private readonly List<DriveBranch> manualBranches = new();

    private const float ManualAccel = 14f;
    private const float ManualBrakeDecel = 28f;
    private const float ManualCoastDecel = 10f;
    private const float ManualReverseAccel = 8f;
    private const float ManualMaxReverse = 8f;
    private const float ManualMinMaxForward = 14f;
    private const float TurnAngle = 25f;      // A road leaving at more than this many degrees counts as a turn.
    private const float OrdinaryTurn = 80f;   // Just under a right angle, so that of 45 and 135 degrees the gentler turn is taken.

    public readonly struct DriveBranch
    {
        public readonly int Path;
        public readonly float Angle;
        public DriveBranch(int path, float angle) { Path = path; Angle = angle; }
    }

    public void BeginRide(Vehicle v) => RiddenVehicle = v;

    /// <summary>Hand the car back to normal traffic without removing it.</summary>
    public void EndRide()
    {
        EndManualDrive();
        RiddenVehicle = null;
    }

    /// <summary>Take manual control of the ridden car. It leaves its trip and cancels a scheduled arrival.</summary>
    public bool BeginManualDrive()
    {
        var v = RiddenVehicle;
        if (!IsActive(v)) return false;
        if (FollowedVehicle == v) StopFollow();
        v.arrivalPending = false;
        v.ReleaseArrival();
        v.next = null;
        DrivenVehicle = v;
        manualVelocity = v.speed;
        RefreshManualBranches();
        return true;
    }

    /// <summary>Return the manually driven car to normal NPC traffic without removing it.</summary>
    public void EndManualDrive()
    {
        var v = DrivenVehicle;
        float speed = manualVelocity;
        ForgetManualDrive();
        if (v == null || !IsActive(v)) return;
        v.speed = Mathf.Max(.1f, speed);
        v.connectorSpeed = v.speed;
        SetMotion(v);
    }

    private void ForgetManualDrive()
    {
        DrivenVehicle = null;
        Signal = 0; signalUsed = false;
        manualVelocity = 0f;
        manualBranches.Clear();
        manualBranchPath = nextBranch = -1;
    }

    public void SetSignal(int side)
    {
        if (DrivenVehicle == null) return;
        Signal = side; signalUsed = false;
        RefreshManualBranches();
    }

    /// <summary>Process W/S throttle-reverse once per frame.</summary>
    public void UpdateManualInput(float dt)
    {
        var v = DrivenVehicle;
        if (v == null) return;
        if (v.InIntersection || manualBranchPath != v.pathId || Time.unscaledTime >= nextManualBranchRefresh) RefreshManualBranches();
        if (dt <= 0f) return;

        bool focused = Application.isFocused;
        bool forwardKey = focused && InputUtil.KeyPressed(InputKey.W);
        bool reverseKey = focused && InputUtil.KeyPressed(InputKey.S);

        float free = TryGetMotion(v.pathId, out var timing) ? timing.FreeSpeed : v.motionFreeSpeed;
        float maxForward = Mathf.Max(ManualMinMaxForward, free * 1.4f);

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

    // ------------------------------------------------------------------
    // Branches.
    // ------------------------------------------------------------------

    public string ManualDriveCaption => DrivenVehicle == null ? "" : FormatCaption(manualBranches, nextBranch);

    /// <summary>Manual controls of a vehicle that follows the turn signal, with an arrow per road at the next junction and the one to be taken in brackets.</summary>
    public static string FormatCaption(List<DriveBranch> branches, int selectedPath)
    {
        string arrows = "";
        foreach (var b in branches)
        {
            string arrow = Mathf.Abs(b.Angle) > 150f ? "↓" : b.Angle < -TurnAngle ? "←" : b.Angle > TurnAngle ? "→" : "↑";
            arrows += b.Path == selectedPath ? " [" + arrow + "]" : " " + arrow;
        }
        return "Manual | W/S: drive/rev | A/D: turn" + arrows + " | R-drag: look | Esc: leave";
    }

    /// <summary>
    /// Branch to take: among those leaving to the signalled side, the one closest to an ordinary turn; otherwise the straightest.
    /// A branch leaves to a side when it lies on that side of the straightest one, which also covers ramps and turnouts parting at a narrow angle.
    /// The straightest one itself counts only when it clearly turns, as at a T junction. Without a choice of roads a bend is not a turn.
    /// </summary>
    public static int PickBranch(List<DriveBranch> branches, int signal, out bool turns)
    {
        turns = false;
        int straight = 0;
        for (int i = 1; i < branches.Count; i++)
            if (Mathf.Abs(branches[i].Angle) < Mathf.Abs(branches[straight].Angle)) straight = i;
        if (signal == 0 || branches.Count < 2) return straight;
        int chosen = straight;
        float best = float.PositiveInfinity;
        for (int i = 0; i < branches.Count; i++)
        {
            float side = branches[i].Angle * signal;
            if (side <= (i == straight ? TurnAngle : branches[straight].Angle * signal)) continue;
            float error = Mathf.Abs(side - OrdinaryTurn);
            if (error >= best) continue;
            best = error; chosen = i; turns = true;
        }
        return chosen;
    }

    /// <summary>Order branches from left to right, with a fixed order for equal angles.</summary>
    public static int CompareBranches(DriveBranch a, DriveBranch b)
    {
        int c = a.Angle.CompareTo(b.Angle);
        return c != 0 ? c : a.Path.CompareTo(b.Path);
    }

    /// <summary>Refresh what the caption shows. Roads change only by scans and edits, so rereading them now and then is enough.</summary>
    private void RefreshManualBranches()
    {
        var v = DrivenVehicle;
        manualBranches.Clear();
        nextBranch = -1;
        manualBranchPath = v.pathId;
        nextManualBranchRefresh = Time.unscaledTime + .2f;
        var data = v.InIntersection ? null : pathManager.GetPathData(v.pathId);
        if (data == null) return;
        CollectCandidates(v, v.AheadNodeId(data.start_node_id, data.end_node_id));
        if (candidates.Count > 0) nextBranch = candidates[ChooseDriveCandidate(v, out _)].road.data.path_id;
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

    /// <summary>Index into candidates of the road the player's signal leads to. turns is whether that uses up the signal.</summary>
    private int ChooseDriveCandidate(Vehicle v, out bool turns)
    {
        manualBranches.Clear();
        for (int i = 0; i < candidates.Count; i++)
            manualBranches.Add(new DriveBranch(candidates[i].road.data.path_id, CandidateAngle(v, i)));
        manualBranches.Sort(CompareBranches);
        int path = manualBranches[PickBranch(manualBranches, signalUsed ? 0 : Signal, out turns)].Path;
        return candidates.FindIndex(candidate => candidate.road.data.path_id == path);
    }
}
