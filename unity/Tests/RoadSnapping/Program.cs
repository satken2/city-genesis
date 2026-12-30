using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using GeneratedModels;
using UnityEngine;

internal static class Program
{
    private static int checks;

    private static void Check(bool value, string message)
    {
        checks++;
        if (!value) throw new Exception(message);
    }

    private static void Near(Vector3 actual, Vector3 expected, string message)
    {
        Check((actual - expected).magnitude < 0.003f, message + $": {actual} != {expected}");
    }

    private static void Main()
    {
        CheckSegmentProjection();
        CheckRailProjection();
        CheckRailSnapTargets();
        CheckSnapHeightSeparation();
        CheckBranchElevation();
        CheckConnectionColors();
        // Verify that lateral spacing and height remain unchanged and both ends align after translation, rotation, or direction reversal.
        foreach (float degrees in new[] { 0f, 17f, 45f, 90f, 179f, 270f })
        foreach (int sign in new[] { -1, 1 })
        foreach (float offset in new[] { -40f, 20f })
        {
            float angle = degrees * MathF.PI / 180;
            Vector3 d = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * sign;
            Vector3 n = new Vector3(-d.z, 0, d.x);
            Vector3 a = new Vector3(1200, 3, -600), b = a + d * 100;
            Vector3 anchor = a + n * offset;
            Vector3 expected = anchor + d * 60;
            expected.y = 37;
            Vector3 raw = expected + n * 2;
            Check(RoadParallelSnapGeometry.TrySnap(raw, anchor, a, b, a, b, false, 5,
                out var result, out var aligned, out _), "parallel capture");
            Near(result, expected, "parallel preserves lateral offset and height");
            Check(!aligned, "alignment disabled");
            Check(!RoadParallelSnapGeometry.TrySnap(expected + n * 6, anchor, a, b, a, b, true, 5,
                out _, out _, out _), "outside line threshold");
            foreach (Vector3 endpoint in new[] { a, b })
            {
                Vector3 endExpected = endpoint + n * offset;
                endExpected.y = -12;
                raw = endExpected + d * 2 + n * 1;
                Check(RoadParallelSnapGeometry.TrySnap(raw, anchor, a, b, a, b, true, 5,
                    out result, out aligned, out var reference), "endpoint capture");
                Check(aligned, "endpoint alignment active");
                Near(result, endExpected, "aligned endpoint maintains parallel offset");
                Near(reference, endpoint, "uses actual endpoint");
                raw = endExpected + d * 2;
                Check(RoadParallelSnapGeometry.TrySnap(raw, null, a, b, a, b, true, 5,
                    out result, out aligned, out _), "first point alignment");
                Near(result, endExpected, "first point perpendicular projection");
                Check(!RoadParallelSnapGeometry.TrySnap(raw, null, a, b, a, b, false, 5,
                    out _, out _, out _), "first point free with alignment off");
            }
            Check(RoadParallelSnapGeometry.TrySnap(expected, anchor, a, b, a, b, true, 5,
                out result, out aligned, out _), "midpoint parallel");
            Check(!aligned, "midpoint not an endpoint");
            Near(result, expected, "no longitudinal movement away from ends");
            Check(!RoadParallelSnapGeometry.TrySnap(raw, anchor, a, a, a, a, true, 5,
                out _, out _, out _), "degenerate reference rejected");
        }
        var origin = Vector3.zero;
        var far = new Vector3(100, 0, 0);
        Check(MathF.Abs(RoadParallelSnapGeometry.SegmentDistance(new Vector3(103, 100, 4), origin, far) - 5) < 0.001f,
            "search distance uses segment endpoints and ignores terrain height");
        Check(!RoadParallelSnapGeometry.TrySnap(new Vector3(50, 0, 20), null, origin, far, origin, far, true, 5,
            out _, out _, out _), "first point away from both ends is free");
        Console.WriteLine($"Road snapping: {checks} checks passed.");
    }

    private static void CheckConnectionColors()
    {
        var color = typeof(InfraNetworkUtil).Assembly.GetType("PathConnectionView")
            .GetMethod("NetworkColor", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate<Func<int, Color?>>();
        var colors = new HashSet<Color>();
        foreach (int type in new[] { Constants.PATH_STREET, Constants.PATH_ELECTRICITY, Constants.PATH_WATER,
            Constants.PATH_PIPELINE, Constants.PATH_TRACK, Constants.PATH_MONORAIL, Constants.PATH_FERRY, Constants.PATH_CONVEYOR })
        {
            Check(color(type) is Color c && colors.Add(c), $"Missing or duplicate connection color for {type}");
        }
        Check(color(Constants.PATH_STREET) == color(Constants.PATH_MOTORWAY)
            && color(Constants.PATH_STREET) == color(Constants.PATH_WALKWAY), "Road tools share a connection color");
        var local = typeof(InfraNetworkUtil).GetMethod("IsRoadType", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate<Func<int, bool>>();
        foreach (int type in new[] { Constants.PATH_STREET, Constants.PATH_MOTORWAY, Constants.PATH_WALKWAY })
            Check(local(type), $"Limit road guides to the local area for {type}");
        foreach (int type in new[] { Constants.PATH_ELECTRICITY, Constants.PATH_WATER, Constants.PATH_PIPELINE,
            Constants.PATH_TRACK, Constants.PATH_MONORAIL, Constants.PATH_FERRY, Constants.PATH_CONVEYOR })
            Check(!local(type), $"Keep long-distance connections visible for {type}");
        Check(!color(Constants.PATH_RUNWAY).HasValue && !color(Constants.PATH_STATION_HOUSE).HasValue
            && !color(Constants.PATH_TRANSPORT).HasValue, "Non-connecting tools leave city colors alone");
    }

    private static void CheckRailProjection()
    {
        Vector3 a = new Vector3(0, 0, 0), b = new Vector3(70, 0, 0);
        Vector3 c = new Vector3(150, 0, 200), d = new Vector3(200, 0, 200);
        foreach (float offset in new[] { 0f, 10000f, 100000f })
        foreach (float t in new[] { 0f, .03123f, .371234f, .89123f, 1f })
        {
            Vector3 shift = new Vector3(offset, 0, -offset);
            Vector3 expected = shift + PolylineUtils.CubicBezierPoint(a, b, c, d, t);
            RailJunctionGeometry.ProjectCubic(a+shift, b+shift, c+shift, d+shift, expected, out Vector3 point, out Vector3 tangent);
            Check(Utils.XZDistance(point, expected) < .03f, "Rail projection stays within connection tolerance at large coordinates");
            float u = 1 - t;
            Vector3 direction = 3 * (u * u * (b - a) + 2 * u * t * (c - b) + t * t * (d - c));
            Check(Vector3.Dot(tangent, direction.normalized) > .999999f, "Rail tangent uses the cubic derivative");
        }
    }

    // For .NET verification, do not create Unity native objects; provide only the master data and reverse lookup read by candidate selection.
    // Use CachedPtr only for null comparisons; do not call Unity APIs on these instances.
    private static T ManagedFixture<T>() where T : UnityEngine.Object
    {
        var value = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(value, new IntPtr(1));
        return value;
    }

    private static void SetField(object target, string name, object value)
    {
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    }

    private static void CheckRailSnapTargets()
    {
        var store = ManagedFixture<MasterDataStore>();
        var instance = typeof(MasterDataStore).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        var previousStore = instance.GetValue(null);
        instance.SetValue(null, store);
        try
        {
            var masters = new Dictionary<int, PathMasterItem> {
                [411] = new PathMasterItem { type = Constants.PATH_TRACK, infra_products = new List<int> { 1 } },
                [421] = new PathMasterItem { type = Constants.PATH_TRACK },
                [511] = new PathMasterItem { type = Constants.PATH_MONORAIL, infra_products = new List<int> { 1 } },
                [1101] = new PathMasterItem { type = Constants.PATH_ELECTRICITY, infra_products = new List<int> { 1 } },
                [1201] = new PathMasterItem { type = Constants.PATH_WATER, infra_products = new List<int> { 2 } },
                [1301] = new PathMasterItem { type = Constants.PATH_PIPELINE, infra_products = new List<int> { 3 } },
                [221] = new PathMasterItem { type = Constants.PATH_STREET },
            };
            SetField(store, "pathMasterById", masters);
            SetField(store, "productMasterByKey", new Dictionary<string, MasterDataStore.ProductItem> {
                ["1"] = new MasterDataStore.ProductItem { type = Constants.GOODS_INFRASTRUCTURE },
                ["2"] = new MasterDataStore.ProductItem { type = Constants.GOODS_INFRASTRUCTURE },
                ["3"] = new MasterDataStore.ProductItem { type = Constants.GOODS_INFRASTRUCTURE },
            });
            var manager = ManagedFixture<PathManager>();
            var paths = new Dictionary<int, PathSummary>();
            var index = new Dictionary<int, HashSet<int>>();
            SetField(manager, "pathDataCache", paths);
            SetField(manager, "pathsByNodeIndex", index);
            foreach (var entry in masters)
            {
                paths[entry.Key] = new PathSummary { path_id = entry.Key, path_variant = entry.Key, path_type = entry.Value.type };
                index[entry.Key] = new HashSet<int> { entry.Key };
            }
            foreach (int drawing in new[] { 411, 421, 511 })
            foreach (var existing in masters)
            {
                bool expected = masters[drawing].type == existing.Value.type;
                Check(InfraNetworkUtil.IsPathSnappable(existing.Key, drawing) == expected,
                    $"rail path target: drawing {drawing}, existing {existing.Key}");
                var node = new NodeData { node_id = existing.Key, type = InfraNetworkUtil.GetRequiredNodeTypeForPath(existing.Key) };
                Check(InfraNetworkUtil.IsNodeSnappable(node, drawing, manager) == expected,
                    $"rail node target: drawing {drawing}, existing {existing.Key}");
            }
            index[1] = new HashSet<int> { 221, 411, 1101 };
            var crossing = new NodeData { node_id = 1, type = InfraNetworkUtil.GetRequiredNodeTypeForPath(411) };
            Check(InfraNetworkUtil.IsNodeSnappable(crossing, 411, manager), "railway crossing stays snappable");
            var terminal = new NodeData { node_id = 2, type = crossing.type };
            Check(InfraNetworkUtil.IsNodeSnappable(terminal, 411, manager), "isolated shared terminal accepts its first railway");
            index[2] = new HashSet<int> { 1101 };
            Check(!InfraNetworkUtil.IsNodeSnappable(terminal, 411, manager), "terminal connected only to a power line is not a rail target");
            Check(InfraNetworkUtil.IsNodeConnectable(terminal, 411), "railway retains infrastructure connectivity");
            Check(InfraNetworkUtil.IsPathSnappable(411, 1101), "power line can still supply an electrified railway");
            Check(!InfraNetworkUtil.IsPathSnappable(411, 1201), "water and electricity networks stay separate");
            foreach (int drawing in new[] { 1101, 1201, 1301 })
            foreach (int existing in new[] { 1101, 1201, 1301 })
            {
                var node = new NodeData { node_id = existing, type = InfraNetworkUtil.GetRequiredNodeTypeForPath(existing) };
                Check(InfraNetworkUtil.IsPathSnappable(existing, drawing) == (drawing == existing), "infrastructure path by product");
                Check(InfraNetworkUtil.IsNodeSnappable(node, drawing, manager) == (drawing == existing), "infrastructure terminal by product");
            }
            Check(InfraNetworkUtil.IsPathSnappable(411, 221), "road can still snap for a crossing");
            Check(InfraNetworkUtil.IsNodeSnappable(terminal, -1, manager), "generic node snapping remains unrestricted");
            Check(InfraNetworkUtil.IsPathSnappable(1101, -1), "generic path snapping remains unrestricted");
        }
        finally
        {
            instance.SetValue(null, previousStore);
        }
    }

    private static void CheckSnapHeightSeparation()
    {
        var store = ManagedFixture<MasterDataStore>();
        var instance = typeof(MasterDataStore).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        var previousStore = instance.GetValue(null);
        instance.SetValue(null, store);
        try
        {
            var masters = new Dictionary<int, PathMasterItem> {
                [221] = new PathMasterItem { type = Constants.PATH_STREET, follow_terrain = true, base_height = 0f },
                [1101] = new PathMasterItem { type = Constants.PATH_ELECTRICITY, follow_terrain = true, base_height = 20f },
            };
            SetField(store, "pathMasterById", masters);

            static List<object> Pt(float x, float y, float z) => new List<object> { x, y, z };
            static List<object> Grade(params (float x, float y, float z)[] pts)
            {
                var list = new List<object>(pts.Length);
                foreach (var p in pts) list.Add(new List<object> { p.x, p.y, p.z });
                return list;
            }

            // Grounded paved road carrying a -0.17m pavement-cut / +0.11m connection-grade profile.
            var street = new PathSummary {
                path_id = 1091, path_variant = 221, path_type = Constants.PATH_STREET, follow_terrain = Constants.VALUE_NONE,
                start_point = Pt(0f, 0f, 0f), end_point = Pt(100f, 0f, 0f),
                station_grade_profile = Grade((0f, 13.83f, 0f), (100f, 14.11f, 0f)),
            };
            foreach (float x in new[] { 0f, 50f, 100f })
            {
                Check(street.IsGroundedAtPoint(x, 0f), $"grounded street should be grounded at x={x}");
                Check(MathF.Abs(street.GetRelativeHeightAtPoint(x, 0f)) < 1e-6f,
                    $"grounded street must inherit relY=0 (not station_grade_profile offset) at x={x}");
            }
            Check(MathF.Abs(street.GetDesignElevationAtPoint(0f, 0f) - 13.83f) < 1e-4f, "design elevation reads start grade");
            Check(MathF.Abs(street.GetDesignElevationAtPoint(100f, 0f) - 14.11f) < 1e-4f, "design elevation reads end grade");

            // Ground-to-elevated ramp with a connection grade profile: grounded start stays relY=0, mid/end are non-grounded.
            var ramp = new PathSummary {
                path_id = 1092, path_variant = 221, path_type = Constants.PATH_STREET, follow_terrain = Constants.VALUE_NONE,
                start_point = Pt(0f, 0f, 0f), end_point = Pt(100f, 8f, 0f),
                station_grade_profile = Grade((0f, 13.83f, 0f), (100f, 22f, 0f)),
            };
            Check(ramp.IsGroundedAtPoint(0f, 0f), "ramp grounded start anchor stays grounded");
            Check(MathF.Abs(ramp.GetRelativeHeightAtPoint(0f, 0f)) < 1e-6f, "ramp grounded start anchor keeps relY=0");
            Check(!ramp.IsGroundedAtPoint(50f, 0f), "ramp midpoint is not grounded");
            Check(!ramp.IsGroundedAtPoint(100f, 0f), "ramp elevated end is not grounded");
            Check(MathF.Abs(ramp.GetDesignElevationAtPoint(100f, 0f) - 22f) < 1e-4f, "ramp elevated end design elevation");

            // Non-following bridge (follow_terrain=0) with relY=0 anchors is never treated as grounded.
            var bridge = new PathSummary {
                path_id = 1093, path_variant = 221, path_type = Constants.PATH_STREET, follow_terrain = 0,
                start_point = Pt(0f, 0f, 0f), end_point = Pt(100f, 0f, 0f),
                station_grade_profile = Grade((0f, 25f, 0f), (100f, 25f, 0f)),
            };
            Check(!bridge.IsGroundedAtPoint(0f, 0f) && !bridge.IsGroundedAtPoint(50f, 0f),
                "non-following bridge is never grounded");
            Check(MathF.Abs(bridge.GetDesignElevationAtPoint(50f, 0f) - 25f) < 1e-4f, "bridge design elevation reads grade");

            // Overhead power line keeps its variant base_height (20m) on grounded spans.
            var powerLine = new PathSummary {
                path_id = 1094, path_variant = 1101, path_type = Constants.PATH_ELECTRICITY, follow_terrain = Constants.VALUE_NONE,
                start_point = Pt(0f, 20f, 0f), end_point = Pt(100f, 20f, 0f),
                station_grade_profile = Grade((0f, 30f, 0f), (100f, 30f, 0f)),
            };
            Check(powerLine.IsGroundedAtPoint(50f, 0f), "power line at base_height is grounded");
            Check(MathF.Abs(powerLine.GetRelativeHeightAtPoint(50f, 0f) - 20f) < 1e-6f, "power line inherits base_height");
        }
        finally
        {
            instance.SetValue(null, previousStore);
        }
    }

    private static void CheckBranchElevation()
    {
        var road = new RoadShapeGeometry.ElevationSegment { a = Vector3.zero, b = new Vector3(72, 0, 0), follows = true };
        road.SetDesignGrade(new List<List<float>> {
            new() { 0, 18.09f, 0 }, new() { 60, 15.21f, 0 }, new() { 72, 15.63f, 0 },
        });
        foreach (float length in new[] { 30f, 290f })
        {
            var branch = new RoadShapeGeometry.ElevationSegment {
                a = new Vector3(60, 0, 0), b = new Vector3(60, 0, length), absYA = 15.36f, absYB = 15.36f,
            };
            Check(!RoadShapeGeometry.ElevationOverlaps(branch, 5, road, 5, true), "Branch meets the dip in the design grade");
            branch.absYA = branch.absYB = 16.04f;
            Check(RoadShapeGeometry.ElevationOverlaps(branch, 5, road, 5, true), "Branch above the dip overlaps the road clearance");
        }
    }

    private static void CheckSegmentProjection()
    {
        var a = new Vector3(0, 10, 0);
        var b = new Vector3(10, 20, 0);
        foreach (float y in new[] { -1000f, 0f, 1000f })
        {
            Near(PolylineUtils.ClosestPointOnSegmentXZ(new Vector3(4, y, 3), a, b),
                new Vector3(4, 14, 0), "XZ projection ignores cursor height and interpolates endpoint height");
        }
        Near(PolylineUtils.ClosestPointOnSegment(new Vector3(4, 10, 3), a, b),
            new Vector3(2, 12, 0), "3D projection includes height");
        Near(PolylineUtils.ClosestPointOnSegmentXZ(new Vector3(-2, 0, 3), a, b), a, "clamp before start");
        Near(PolylineUtils.ClosestPointOnSegmentXZ(new Vector3(12, 0, 3), a, b), b, "clamp after end");
        Near(PolylineUtils.ClosestPointOnSegmentXZ(new Vector3(4, 0, 3), b, a),
            new Vector3(4, 14, 0), "reversed segment");

        var vertical = new Vector3(0, 20, 0);
        Near(PolylineUtils.ClosestPointOnSegmentXZ(vertical, a, vertical), a, "vertical segment degenerates in XZ");
        Near(PolylineUtils.ClosestPointOnSegment(vertical, a, vertical), vertical, "vertical segment valid in 3D");
        Near(PolylineUtils.ClosestPointOnSegment(b, a, a), a, "zero length 3D remains finite");
        Near(PolylineUtils.ClosestPointOnSegmentXZ(b, a, a), a, "zero length XZ remains finite");

        Check(MathF.Abs(PolylineUtils.DistanceToSegmentSq(new Vector2(5, 3), Vector2.zero, new Vector2(10, 0)) - 9) < 1e-6f,
            "2D perpendicular squared distance");
        Check(MathF.Abs(PolylineUtils.DistanceToSegmentSq(new Vector2(13, 4), Vector2.zero, new Vector2(10, 0)) - 25) < 1e-6f,
            "2D distance clamps to endpoint");
        Check(MathF.Abs(PolylineUtils.DistanceToSegmentSq(new Vector2(3, 4), Vector2.zero, Vector2.zero) - 25) < 1e-6f,
            "zero length 2D remains finite");
        foreach (float length in new[] { 0.00005f, 0.0002f, 0.0005f })
        {
            var end = new Vector3(length, 0, 0);
            float expected = length < 0.0001f ? 0 : length;
            Check(MathF.Abs(PolylineUtils.ClosestPointOnSegmentXZ(end, Vector3.zero, end).x - expected) < 1e-8f,
                "XZ tiny segment threshold");
            Check(MathF.Abs(PolylineUtils.ClosestPointOnSegment(end, Vector3.zero, end).x - expected) < 1e-8f,
                "3D tiny segment threshold");
            Check(MathF.Abs(PolylineUtils.ClosestPointOnSegment(new Vector2(length, 0), Vector2.zero, new Vector2(length, 0)).x - expected) < 1e-8f,
                "2D tiny segment threshold");
        }
    }
}
