using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>開通済みの道路を横断する軌道と、各進入口に置く一対の設備。座標はワールド基準。</summary>
public sealed class LevelCrossingLayout
{
    public readonly List<(Vector3 warning, Vector3 gate, Quaternion rotation, float reach, Vector3? opposite)> Placements = new();
    public LevelCrossingBuilder Equipment { get; internal set; }
    public float CrossingLength { get; private set; }
    internal double WalkClearAt = double.NegativeInfinity;
    public readonly HashSet<int> Approaches = new();
    private readonly Dictionary<int,(int path, bool forward, int lanes)> exits = new();
    private readonly List<RailConnectorSpec> tracks = new();
    private readonly List<PathEndSection> mouths = new();
    private readonly Vector3 origin;

    private LevelCrossingLayout(Vector3 node) => origin = node;

    public static LevelCrossingLayout Build(int nodeId, Vector3 node, List<PathSummary> paths,
        Dictionary<int, PathEndSection> sections, List<RailConnectorSpec> rails)
    {
        if (rails == null || !rails.Exists(r => r.ActiveDedicatedTrack)) return null;
        var roads = paths.FindAll(p => p.status == Constants.STATUS_ACTIVE && p.start_node_id != p.end_node_id
            && (p.path_type == Constants.PATH_STREET || p.path_type == Constants.PATH_WALKWAY) && sections.ContainsKey(p.path_id));
        if (roads.Count < 2) return null;

        var layout = new LevelCrossingLayout(node);
        var approaches = layout.Approaches;
        foreach (var rail in rails)
        {
            if (!rail.ActiveDedicatedTrack) continue;
            // 同じノードの行き止まりや、線路の片側だけにある道路の組には踏切を作らない。
            for (int i = 0; i < roads.Count; i++)
            for (int j = i + 1; j < roads.Count; j++)
            {
                var a = sections[roads[i].path_id].Center - IntersectionPolygonUtil.XZ(node);
                var b = sections[roads[j].path_id].Center - IntersectionPolygonUtil.XZ(node);
                if (!Crosses(a, b, rail.Points)) continue;
                layout.CrossingLength = Mathf.Max(layout.CrossingLength, Vector2.Distance(a, b));
                rail.LevelCrossing = true;
                approaches.Add(roads[i].path_id);
                approaches.Add(roads[j].path_id);
            }
            if (rail.LevelCrossing) layout.tracks.Add(rail);
        }
        if (layout.tracks.Count == 0) return null;
        foreach (var road in roads)
        {
            PathEndSection section = sections[road.path_id];
            layout.mouths.Add(section);
            if (!approaches.Contains(road.path_id)) continue;
            float best = 0;
            foreach (var other in roads)
            {
                if (other.path_type != Constants.PATH_STREET || !approaches.Contains(other.path_id)) continue;
                bool forward = other.start_node_id == nodeId;
                if (!VehicleManager.DirectionAllowsEntry(other.travel_direction, forward)) continue;
                float dot = Vector2.Dot(section.Direction, sections[other.path_id].Direction);
                if (dot >= best) continue;
                best = dot;
                RoadPath.GetPathMasterParams(other, out float width, out float sidewalk, out float edge, out _, out int lanes,
                    out _, out float divider, out _, out _, out _, out _);
                var layoutLanes = new RoadLaneLayout(width, sidewalk, edge, divider, lanes, other.travel_direction);
                layout.exits[road.path_id] = (other.path_id, forward, layoutLanes.Count);
            }
            if (road.path_type == Constants.PATH_STREET &&
                !VehicleManager.DirectionAllowsEntry(road.travel_direction, road.end_node_id == nodeId)) continue;
            layout.Place(road, section);
        }
        return layout;
    }

    public bool Connects(int a, int b)
    {
        foreach (var rail in tracks)
            if ((rail.StartPathId == a && rail.EndPathId == b) || (rail.StartPathId == b && rail.EndPathId == a)) return true;
        return false;
    }

    internal bool ExitFull(RoadQueue queue, int path, int lane, RoadQueue.Body self) =>
        exits.TryGetValue(path, out var exit) && queue.ExitFull(exit.path, exit.forward, Mathf.Min(lane,exit.lanes-1), self);

    private static bool Crosses(Vector2 a, Vector2 b, List<Vector3> line)
    {
        for (int i = 1; i < line.Count; i++)
            if (PolylineUtils.IntersectRaySegment(a, b - a, IntersectionPolygonUtil.XZ(line[i - 1]),
                IntersectionPolygonUtil.XZ(line[i]), out float t, out _) && t < 1f) return true;
        return false;
    }

    private void Place(PathSummary road, PathEndSection section)
    {
        // 切断面の向きはノードから外向き。進入車から見た左はその逆向きの左側になる。
        Vector2 side = section.Left * (CityInfoStore.TrafficHand == Constants.TRAFFIC_HAND_LEFT ? -1f : 1f);
        float walk = RoadIntersectionMeshGenerator.ResolveSidewalkWidth(road);
        float inset = walk - Mathf.Min(.38f, walk * .5f);
        float lateral = section.Width * .5f + (walk > 0f ? inset - walk : .62f);
        Vector3 facing = new Vector3(section.Direction.x, 0, section.Direction.y);
        Vector3 edge = section.Position + new Vector3(side.x, 0, side.y) * lateral;
        float height = walk > 0f ? RoadEquipmentGenerator.SurfaceHeight(road, "sidewalk", .5f - inset / walk) : 0f;
        Vector3 Base(float distance, bool opposite = false)
        {
            Vector3 p = (opposite ? 2f * section.Position - edge : edge) + facing * distance;
            p.y = walk > 0f ? section.Position.y + distance * section.Tangent.y /
                Mathf.Max(.001f, IntersectionPolygonUtil.XZ(section.Tangent).magnitude) + height : Utils.GetGroundHeight(p);
            return p;
        }
        // 街路設備が始まる切断面から3mまでに収め、斜交でも一番近い線路の外に置く。
        Vector3 gate = Base(.55f);
        Vector3 warning = Base(1.67f);
        if (NearestRail(gate, out _, out _) < 1.95f || NearestRail(warning, out _, out _) < 2.25f) return;
        // 歩道を含めて両端まで遮る。長い桿は左右から下ろし、中央に先端同士の隙間だけ残す。
        bool pair = 2 * lateral > 8f;
        float reach = pair ? lateral - .04f : lateral + section.Width * .5f;
        Placements.Add((warning, gate, Quaternion.LookRotation(facing), reach, pair ? Base(.55f, true) : null));
    }

    private float NearestRail(Vector3 world, out float railBase, out bool between)
    {
        Vector3 p = world - origin;
        float best = float.PositiveInfinity, second = float.PositiveInfinity;
        Vector3 near = default, next = default;
        foreach (var track in tracks)
        {
            float distance = float.PositiveInfinity;
            Vector3 closest = default;
            for (int i = 1; i < track.Points.Count; i++)
            {
                Vector3 hit = PolylineUtils.ClosestPointOnSegmentXZ(p, track.Points[i - 1], track.Points[i]);
                float sq = Utils.XZDistanceSquared(p, hit);
                if (sq >= distance) continue;
                distance = sq;
                closest = hit;
            }
            if (distance >= second) continue;
            if (distance < best)
            {
                second = best;
                next = near;
                best = distance;
                near = closest;
            }
            else
            {
                second = distance;
                next = closest;
            }
        }
        // 複線の内側は二つのレール面を結ぶ。各軌道から独立に勾配を付けると中央が窪む。
        between = second < float.PositiveInfinity &&
            Vector2.Dot(IntersectionPolygonUtil.XZ(near - p), IntersectionPolygonUtil.XZ(next - p)) < 0f;
        float d = Mathf.Sqrt(best);
        railBase = origin.y + (between ? Mathf.Lerp(near.y, next.y, d / (d + Mathf.Sqrt(second))) : near.y);
        return d;
    }

    /// <summary>道路と通行者が同じ勾配で敷板へ上がる。敷板の下の舗装だけは溝を塞がない高さに引く。</summary>
    public float SurfaceY(Vector3 point, bool pavement)
    {
        float distance = NearestRail(point, out float railBase, out bool between);
        const float halfDeck = 1.36f;
        const float ramp = 3.5f;
        float approach = between ? 0f : Mathf.Max(0f, distance - halfDeck);
        if (approach >= ramp) return point.y;
        float toCut = ramp;
        foreach (var mouth in mouths)
        {
            Vector2 delta = IntersectionPolygonUtil.XZ(point) - mouth.Center;
            float outside = Mathf.Max(0, Mathf.Abs(Vector2.Dot(mouth.Left, delta)) - mouth.Width * .5f);
            float along = Vector2.Dot(mouth.Direction, delta);
            toCut = Mathf.Min(toCut, Mathf.Sqrt(outside * outside + along * along));
        }
        float t = Mathf.Min(1f - approach / ramp, toCut / Mathf.Max(.001f, toCut + approach));
        float surface = railBase + LrtRoadParts.DEDICATED_RAIL_TOP - .01f;
        if (pavement)
            surface -= Mathf.Lerp(.119f, .015f, Mathf.InverseLerp(.84f, halfDeck, distance));
        return Mathf.SmoothStep(point.y, surface, t);
    }
}
