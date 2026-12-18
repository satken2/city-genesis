using System.Collections.Generic;
using UnityEngine;

/// <summary>一般車と路線バスの共通の車列。進行方向に測った道路の切断面からの距離で並べる。</summary>
internal sealed class RoadQueue
{
    internal sealed class Body
    {
        public float Length = RoadMotionControl.CarLength;
        public float Gap;
        public bool Waiting;
        public bool IsBus;
        public void Reset() { Gap = float.PositiveInfinity; Waiting = false; }
    }

    internal readonly struct Lane
    {
        public readonly int Path, Index;
        public readonly bool Forward;
        public readonly float Progress;
        public Lane(int path, bool forward, int index, float progress)
        { Path = path; Forward = forward; Index = index; Progress = progress; }
    }

    private readonly Dictionary<(int,bool,int),List<(Body body,float s)>> groups = new();
    private readonly Stack<List<(Body body,float s)>> pool = new();
    private static readonly System.Comparison<(Body body,float s)> ByProgress = (a,b) => a.s.CompareTo(b.s);

    private void Add(Lane lane, Body body)
    {
        var key = (lane.Path,lane.Forward,lane.Index);
        if (!groups.TryGetValue(key,out var list))
            groups.Add(key,list = pool.Count > 0 ? pool.Pop() : new());
        list.Add((body,lane.Progress));
    }

    public void Build(List<Vehicle> cars, List<BusMotion> buses)
    {
        foreach (var list in groups.Values) { list.Clear(); pool.Push(list); }
        groups.Clear();
        if (cars != null) foreach (var v in cars)
        {
            v.queue.Reset();
            if (v.ExitingRoad || v.fading) continue;
            Add(new Lane(v.pathId,v.forward,v.lane,v.Progress),v.queue);
            if (v.InIntersection && v.entryPath >= 0)
                Add(new Lane(v.entryPath,v.entryForward,v.entryLane,v.entryLength + v.connectorS),v.queue);
        }
        if (buses != null) foreach (var bus in buses)
        {
            bus.Body.Reset();
            Add(bus.Lane,bus.Body);
            if (bus.Adjacent.HasValue) Add(bus.Adjacent.Value,bus.Body);
        }
        foreach (var list in groups.Values)
        {
            list.Sort(ByProgress);
            for (int i = list.Count-2; i >= 0; i--)
            {
                var (behind,s) = list[i];
                var (ahead,t) = list[i+1];
                if (behind == ahead) continue;
                float gap = Mathf.Max(0,t - s - (behind.Length + ahead.Length) * .5f);
                behind.Gap = Mathf.Min(behind.Gap,gap);
                // 停留所で乗降中のバスと後続の車列は、行き詰まりによる回収の対象から外す。
                if (gap <= RoadMotionControl.StopMargin + 1) behind.Waiting |= ahead.IsBus || ahead.Waiting;
            }
        }
    }

    // 踏切を出た車の後端まで、自車が道路に収まるだけの余地がなければ入口で待つ。
    public bool ExitFull(int path, bool forward, int lane, Body self)
    {
        if (!groups.TryGetValue((path,forward,lane),out var list)) return false;
        foreach (var (tail,s) in list)
            if (tail != self) return s - tail.Length * .5f < self.Length + RoadMotionControl.StopMargin;
        return false;
    }
}
