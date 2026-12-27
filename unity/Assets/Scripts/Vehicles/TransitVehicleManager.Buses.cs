using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>バス1台分の運行時計の遅れと、一般車へ渡す車線上の占有位置。</summary>
internal sealed class BusMotion
{
    public readonly RoadQueue.Body Body = new() { IsBus = true };
    public RoadQueue.Lane Lane;
    public RoadQueue.Lane? Adjacent;
    public int Node;
    public float Remaining;
    public double Delay;
    public bool Waiting;
    private float limitedSpeed = -1;

    public bool Occupies(int path, bool forward, int lane, float s, float margin)
    {
        bool Near(RoadQueue.Lane a) => a.Path == path && a.Forward == forward && a.Index == lane &&
            Mathf.Abs(a.Progress - s) < Mathf.Max(margin, Body.Length * .5f + RoadMotionControl.CarLength);
        return Near(Lane) || (Adjacent.HasValue && Near(Adjacent.Value));
    }

    public void Advance(TransitMotionClock motion, double time, double cycle, float dt, RoadQueue queue)
    {
        if (dt <= 0) return;
        double phase = TransitMotionClock.Mod(time,cycle);
        int index = motion.AtTime(motion.Schedule(phase,cycle),out double before,out bool dwelling);
        if (index < 0) return;
        var step = motion.Steps[index];
        // コアの混雑込みの所要時間を通常の速度とする。取り戻せるのは停車時間を除く余裕分だけ。
        double catchup = 0;
        if (phase >= motion.Duration)
            catchup = Math.Min(dt,Math.Max(0,cycle - phase - dt));
        else if (!dwelling && step.free_duration_seconds > 0)
        {
            double spare = Math.Clamp(step.duration_seconds / step.free_duration_seconds - 1,0,.25);
            catchup = Math.Min(dt * spare,Math.Max(0,motion.Times[index] + step.duration_seconds - phase - dt));
        }
        double elapsed = dt + Math.Min(catchup,Delay);
        double Travel(double delta)
        {
            double end = phase + delta;
            motion.AtTime(motion.Schedule(end,cycle),out double distance,out _);
            return Math.Max(0,distance - before + Math.Floor(end/cycle) * motion.Length);
        }
        double desired = Travel(elapsed);
        float gap = Body.Gap;
        var gate = TransitVehicleManager.Crossing(Node,Lane.Path);
        Body.Waiting = gate != null && gate.MustWait(queue,Lane.Path,Lane.Index,Remaining,Body);
        if (Body.Waiting) gap = Mathf.Min(gap,Remaining - Body.Length*.5f
            - LevelCrossingCycle.StopOffset + RoadMotionControl.StopMargin);
        Waiting = false;
        if (desired > .0000001)
        {
            float speed = (float)(desired / dt);
            float allowed = RoadMotionControl.FollowingSpeed(speed,limitedSpeed < 0 ? speed : limitedSpeed,gap,dt);
            if (allowed + .00001f < speed)
            {
                limitedSpeed = allowed;
                Waiting = allowed < .01f;
                // 経路の時刻を止めるので、次フレームの位置・乗降判定も同じだけ遅れる。
                double low = 0, high = elapsed;
                for (int i = 0; i < 18; i++)
                {
                    double mid = (low + high) * .5;
                    if (Travel(mid) <= allowed * dt) low = mid;
                    else high = mid;
                }
                elapsed = low;
            }
            else limitedSpeed = -1;
        }
        Delay = Math.Max(0, Delay + dt - elapsed);
    }
}

public sealed partial class TransitVehicleManager
{
    internal readonly List<BusMotion> Buses = new();
    private readonly RoadQueue busQueue = new();
    private readonly List<(Line line, BusMotion bus, double time, double cycle)> localBuses = new();

    private double TrainTime(Line line, int train, double headway)
    {
        double offset = line.data.line_agent_id == DrivenLineId && train == drivenTrain ? driveOffset : 0;
        return clock + headway * train + offset - (line.buses?[train]?.Delay ?? 0);
    }

    private void UpdateBuses()
    {
        Buses.Clear();
        localBuses.Clear();
        foreach (var line in lines)
        {
            if (line.type != Constants.VEHICLE_BUS) continue;
            int count = Trains(line), stride = Stride(line,count);
            line.buses ??= new BusMotion[count];
            double headway = Headway(line,count), cycle = headway * count;
            for (int i = 0; i < count; i++)
            {
                if (i % stride != 0 && (line.data.line_agent_id != DrivenLineId || i != drivenTrain)) continue;
                if (IsManualDriving(line.data.line_agent_id, i)) continue;
                double previous = TrainTime(line,i,headway) - driveDelta;
                var state = line.buses[i] ??= new BusMotion();
                state.Body.Length = (float)line.ConsistLength;
                if (!routeGeometry.LocateBus(line,previous,cycle,state)) continue;
                localBuses.Add((line,state,previous + state.Delay,cycle));
                Buses.Add(state);
            }
        }
        if (Buses.Count == 0) return;
        // 全台の位置を揃えてから車間を決め、路線の列挙順によって進める距離が変わるのを防ぐ。
        for (float t = 0; t < driveDelta;)
        {
            float dt = Mathf.Min(1f/30f,driveDelta-t);
            busQueue.Build(VehicleManager.Instance?.ActiveCars,Buses);
            foreach (var (line,bus,time,cycle) in localBuses)
            {
                bus.Advance(line.motion,time + t - bus.Delay,cycle,dt,busQueue);
                routeGeometry.LocateBus(line,time + t + dt - bus.Delay,cycle,bus);
            }
            t += dt;
        }
    }
}
