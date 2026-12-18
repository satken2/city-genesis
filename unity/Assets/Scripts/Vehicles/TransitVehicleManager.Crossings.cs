using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>踏切の各通過を運行時計に重ねる。時刻から復元できるので、カメラ移動直後も途中の開度になる。</summary>
public sealed class LevelCrossingCycle
{
    public const float StopOffset = 1.65f;
    public const double Swing = 5;
    public readonly LevelCrossingLayout Layout;
    public bool Blocked { get; private set; }
    public float Closed { get; private set; }
    public int Lamp { get; private set; } = -1;
    private double earliest, lastClear, nextWarning;

    public LevelCrossingCycle(LevelCrossingLayout layout) => Layout = layout;

    internal bool MustWait(RoadQueue queue, int path, int lane, float remaining, RoadQueue.Body body)
    {
        // 先端が既に桿を越えた車は後退や急停止をさせず、そのまま渡り切らせる。
        return remaining >= body.Length * .5f + .28f && (Blocked || Layout.ExitFull(queue,path,lane,body));
    }

    public void Begin()
    {
        earliest = double.PositiveInfinity;
        lastClear = double.NegativeInfinity;
        nextWarning = double.PositiveInfinity;
    }

    public void Include(double now, double period, double arrival, double clearance, double lead)
    {
        // 周回の継ぎ目でも前周の最後尾と次周の予告を両方含める。時間は現在を0とする相対秒。
        double start = -TransitMotionClock.Mod(now - (arrival - lead), period);
        double end = start + lead + clearance - arrival;
        nextWarning = Math.Min(nextWarning, start + period);
        if (end >= 0)
        {
            earliest = Math.Min(earliest, start);
            lastClear = Math.Max(lastClear, end - period);
        }
        else lastClear = Math.Max(lastClear, end);
    }

    public void Apply(double now)
    {
        Blocked = earliest <= 0 || lastClear + Swing > 0;
        // 先行列車が抜けてから開き切るまでに次の予告が始まるなら、二つの通過を一続きの遮断とする。
        bool continuous = Math.Min(earliest, nextWarning) - lastClear <= Swing;
        double elapsed = continuous ? Swing : earliest <= 0 ? -earliest - 5 : lastClear + Swing;
        elapsed = Math.Min(elapsed, now - Layout.WalkClearAt);
        Closed = Blocked ? Mathf.SmoothStep(0, 1, Mathf.Clamp01((float)(elapsed / Swing))) : 0;
        Lamp = Blocked ? (int)(now * 2 % 2) : -1;
        if (Layout.Equipment != null) Layout.Equipment.Animate(Closed, Lamp);
    }
}

public sealed partial class TransitVehicleManager
{
    private readonly Dictionary<int,List<(Line line,int index)>> railRuns = new();
    private readonly Dictionary<int,LevelCrossingCycle> crossings = new();
    private readonly Dictionary<int,List<(LevelCrossingCycle gate,double arrival,double clearance,double lead)>> visits = new();
    private readonly List<double> crossingPhases = new();

    internal static LevelCrossingCycle Crossing(int node, int path)
    {
        if (Instance != null && Instance.crossings.TryGetValue(node, out var cycle)
            && cycle.Layout.Approaches.Contains(path)) return cycle;
        return null;
    }

    private void IndexRailRuns(Line line)
    {
        if (line.type == Constants.VEHICLE_BUS) return;
        for (int i = 0; i+1 < line.runs.Count; i++)
        {
            var run = line.runs[i];
            if (run.Wrapped || run.path == line.runs[i+1].path) continue;
            if (!railRuns.TryGetValue(run.path, out var list)) railRuns.Add(run.path, list = new());
            list.Add((line,i));
        }
    }

    private void ClearCrossings()
    {
        foreach (var gate in crossings.Values)
            if (gate.Blocked && gate.Layout.Equipment != null) gate.Layout.Equipment.Animate(0,-1);
        crossings.Clear();
        visits.Clear();
    }

    private void RefreshCrossings()
    {
        ClearCrossings();
        foreach (int path in routeGeometry.NearbyPaths)
        {
            if (!railRuns.TryGetValue(path, out var runs)) continue;
            foreach (var (line,index) in runs)
            {
                var run = line.runs[index];
                var next = line.runs[index+1];
                if (!routeGeometry.TryRailEnd(run,true,out int node,out double before)
                    || !routeGeometry.TryRailEnd(next,false,out int other,out double after) || node != other) continue;
                var layout = paths.GetLevelCrossing(node);
                if (layout == null || !layout.Connects(path,next.path)) continue;
                if (!crossings.TryGetValue(node,out var gate)) crossings.Add(node,gate = new(layout));
                int id = line.data.line_agent_id;
                if (!visits.TryGetValue(id,out var list)) visits.Add(id,list = new());
                int trains = Trains(line);
                double period = trains * Headway(line,trains);
                double half = line.ConsistLength * .5;
                // 先頭が敷板に入る時刻と最後尾が抜ける時刻。途中駅の停車も運行時計のまま含める。
                double enter = line.motion.TimeAtDistance(run.end - before - half, period);
                double leave = line.motion.TimeAtDistance(run.end + after + half, period);
                double lead = Math.Max(20, (layout.CrossingLength + 2 * LevelCrossingCycle.StopOffset)
                    / PedestrianManager.SlowWalkSpeed + LevelCrossingCycle.Swing + 2);
                list.Add((gate,enter,leave,lead));
            }
        }
    }

    private void UpdateCrossings()
    {
        foreach (var gate in crossings.Values) gate.Begin();
        foreach (var pair in visits)
        {
            if (!TryGetTrainPhases(pair.Key,crossingPhases,out double period)) continue;
            foreach (var pass in pair.Value)
                foreach (double phase in crossingPhases)
                    pass.gate.Include(phase,period,pass.arrival,pass.clearance,pass.lead);
        }
        foreach (var gate in crossings.Values) gate.Apply(clock);
    }
}
