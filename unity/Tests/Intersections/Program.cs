using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using GeneratedModels;
using NetTopologySuite.Geometries;

internal static class Program
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Main()
    {
        foreach (int type in new[] { Constants.PATH_CONVEYOR, Constants.PATH_ELECTRICITY, Constants.PATH_TRANSPORT })
        {
            var cables = new List<PathSummary> {
                new PathSummary { path_type = type, path_variant = 601 },
                new PathSummary { path_type = type, path_variant = 602 },
            };
            Check(NodeMeshFactory.GenerateNodeMesh(-1, Vector3.zero, cables) == null,
                "路面を持たないパスの接続に路面が生成されました。");
            cables.Add(new PathSummary { path_type = Constants.PATH_STREET });
            Check(NodeMeshFactory.GenerateNodeMesh(1, Vector3.zero, cables) == null,
                "路面を持たないパスが道路の交差点形状に含まれました。");
        }
        foreach (double angle in new[] { 0, 4.99, 5, 5.01, -5.01, 90, 180 })
        {
            var next = new Vector3((float)(100 * Math.Cos(angle * Math.PI / 180)), 400,
                (float)(100 * Math.Sin(angle * Math.PI / 180)));
            double actual = RoadPlanManager.RopewayBendAngle(new Vector3(-100, 200, 0), Vector3.zero, next);
            Check(Math.Abs(actual - Math.Abs(angle)) < .0001, "ロープウェイの水平折れ角が不正です。");
            Check((actual <= 5.001) == (Math.Abs(angle) <= 5), "5度境界の許否が不正です。");
        }
        int layouts = 0, constrained = 0;
        var factory = new GeometryFactory();
        int mixedWidths = CheckMixedWidthCorners(factory);
        int shortPolylines = ShortPolylineJunctionQA.Run();
        foreach (float length in new[] { 4f, 20f, 100f })
        foreach (float width in new[] { 2f, 8f, 24f })
        foreach (float angle in new[] { 15f, 45f, 90f, 150f, 179f, 180f })
        foreach (int count in new[] { 2, 3, 4 })
        {
            var paths = new List<PathSummary>();
            var points = new Dictionary<int, List<Vector3>>();
            for (int i = 0; i < count; i++)
            {
                float a = (i == 0 ? 0 : i == 1 ? angle : i == 2 ? 240 : 300) * MathF.PI / 180;
                paths.Add(new PathSummary { path_id = i + 1, start_node_id = 1, end_node_id = 100 + i, width = i == 0 ? width : 8 });
                points[i + 1] = new List<Vector3> { Vector3.zero, new Vector3(MathF.Cos(a) * length, 3, MathF.Sin(a) * length) };
            }
            var result = IntersectionPolygonUtil.ComputeIntersectionPolygon(1, Vector2.zero, paths, factory, null, p => points[p.path_id]);
            if (result.RequiresMoreSpace)
            {
                Check(length < 100, $"十分な長さがある配置を拒否しました。 width={width} angle={angle} count={count}");
                Check(result.Sections.Count == 0 && result.ConnectionPoints.Count == 0, "空間不足時に切断情報が残っています。");
                constrained++;
                continue;
            }
            Check(result.Geometry.IsValid && result.Geometry.Area > 0, "無効な交差点です。");
            foreach (var section in result.Sections.Values)
            {
                Check(section.Distance <= length * .951f, "両端の切断区間が重なります。");
                foreach (float side in new[] { -1f, 0f, 1f })
                {
                    var p = section.Center + section.Left * section.Width * .5f * side;
                    Check(result.Geometry.Boundary.Distance(factory.CreatePoint(new Coordinate(p.x, p.y))) < .001f, "入口断面が境界から欠落しました。");
                }
            }
            paths.Reverse();
            var reversed = IntersectionPolygonUtil.ComputeIntersectionPolygon(1, Vector2.zero, paths, factory, null, p => points[p.path_id]);
            Check(result.Geometry.EqualsTopologically(reversed.Geometry), "入力順で輪郭が変化しました。");
            layouts++;
        }
        var curve = new List<Vector3> { new Vector3(0, 0, 0), new Vector3(10, 5, 0), new Vector3(15, 8, 8), new Vector3(20, 12, 20) };
        float total = IntersectionPolygonUtil.Length(curve);
        var start = IntersectionPolygonUtil.AtDistance(curve, 3);
        var end = IntersectionPolygonUtil.AtDistance(curve, total - 4);
        var trimmed = IntersectionPolygonUtil.Trim(curve, start.Position, end.Position);
        Check(Vector3.Distance(trimmed[0], start.Position) < .0001f && Vector3.Distance(trimmed[trimmed.Count - 1], end.Position) < .0001f, "切断位置が一致しません。");
        Check(trimmed.Contains(curve[1]) && trimmed.Contains(curve[2]), "切断によって内部の曲線が移動しました。");
        Check(MathF.Abs(IntersectionPolygonUtil.Length(trimmed) - (total - 7)) < .001f, "切断後の経路長が一致しません。");
        var controlled = new PathSummary { path_id=1, start_node_id=1, end_node_id=2, curved=true,
            start_point=new List<object>{0f,0f,0f}, end_point=new List<object>{30f,0f,0f},
            start_control=new List<object>{0f,0f,10f}, end_control=new List<object>{30f,0f,10f} };
        Check(RoadIntersectionMeshGenerator.TryGetPathDirectionFromNode(1,controlled,out var origin,out var reference)
            && Vector2.Dot((reference-origin).normalized,Vector2.up) > .999f, "始点制御点が接線に反映されません。");
        Check(RoadIntersectionMeshGenerator.TryGetPathDirectionFromNode(2,controlled,out origin,out reference)
            && Vector2.Dot((reference-origin).normalized,Vector2.up) > .999f, "終点制御点が接線に反映されません。");
        controlled = Newtonsoft.Json.JsonConvert.DeserializeObject<PathSummary>(Newtonsoft.Json.JsonConvert.SerializeObject(controlled));
        var sampled = IntersectionPolygonUtil.SamplePlan(controlled);
        Check(sampled.Exists(p=>p.z>5f), "保存された制御点が曲線に反映されません。");
        controlled.curved=false;
        Check(RoadIntersectionMeshGenerator.TryGetPathDirectionFromNode(1,controlled,out origin,out reference)
            && Vector2.Dot((reference-origin).normalized,Vector2.right) > .999f, "折れ線が無効な制御点を参照しています。");
        int merges = CheckMotorwayMerges();
        int junctions = CheckTrackJunctions();
        string surfaces = CheckSlopedSurfaces(factory);
        int stationGrades = StationGradeQA.Run();
        int roadJoins = RoadContinuousJoinQA.Run();
        int oneSideWidened = CheckOneSideWidenedJunctions(factory);
        Console.WriteLine($"PASS: {layouts} layouts, {constrained} constrained layouts, {mixedWidths} mixed-width corners, {shortPolylines} short polyline checks, original curve preservation, input-order invariance, {merges} motorway merge checks, {junctions} track junction checks, sloped surfaces [{surfaces}], {stationGrades} station grade checks, {roadJoins} continuous road join checks, {oneSideWidened} one-side widened checks.");
    }

    private static int CheckMixedWidthCorners(GeometryFactory factory)
    {
        int checkedCorners = 0;
        foreach (int count in new[] { 3, 4 })
        foreach (float rotation in new[] { 0f, 37f })
        foreach (bool reverse in new[] { false, true })
        {
            var origin = rotation == 0f ? Vector2.zero : new Vector2(7000f, -3000f);
            var paths = new List<PathSummary>();
            var points = new Dictionary<int, List<Vector3>>();
            for (int i = 0; i < count; i++)
            {
                float radians = (rotation + 90f * i) * MathF.PI / 180f;
                var direction = new Vector3(MathF.Cos(radians), 0f, MathF.Sin(radians));
                var plan = new List<Vector3> { new Vector3(origin.x, 0f, origin.y), new Vector3(origin.x, 0f, origin.y) + direction * 100f };
                if (reverse) plan.Reverse();
                paths.Add(new PathSummary { path_id = i + 1, start_node_id = reverse ? 100 + i : 1,
                    end_node_id = reverse ? 1 : 100 + i, width = i % 2 == 0 ? 24f : 3f });
                points[i + 1] = plan;
            }
            var result = IntersectionPolygonUtil.ComputeIntersectionPolygon(1, origin, paths, factory, null, p => points[p.path_id]);
            Check(!result.RequiresMoreSpace, "異幅の直交交差点を生成できません。");
            foreach (var corner in result.Corners)
            {
                var a = result.Sections[corner.FromPath];
                var b = result.Sections[corner.ToPath];
                if (Vector2.Dot(a.Direction, b.Direction) < -.9f) continue;
                var wide = a.Width > b.Width ? a : b;
                bool fromWide = a == wide;
                int endpoint = fromWide ? 0 : corner.Points.Count - 1;
                int neighbor = fromWide ? 1 : endpoint - 1;
                Vector2 straight = corner.Points[neighbor] - corner.Points[endpoint];
                Check(MathF.Abs(Vector2.Dot(straight, wide.Left)) < .002f && straight.magnitude > 5f,
                    "太い道路の外縁が角より手前で細い道路側へ引き込まれています。");
                Vector2 previous = -a.Direction;
                float turn = 0f;
                foreach (var direction in corner.Directions)
                {
                    float delta = MathF.Atan2(previous.x * direction.y - previous.y * direction.x, Vector2.Dot(previous, direction));
                    Check(delta <= .002f, "交差点の角が逆向きに曲がり、くびれています。");
                    turn += delta;
                    previous = direction;
                }
                Check(MathF.Abs(turn + MathF.PI * .5f) < .002f, "直交交差点の角の接線が一致しません。");
                checkedCorners++;
            }
        }
        return checkedCorners;
    }

    /// <summary>
    /// Build and inspect the road surface of an intersection with a gradient using the same triangulation, heights, and normals as the main assembly.
    /// Measure the angle between adjacent triangles, the difference between vertex normals and face orientation, the differences in main-line gradient and normals at the mouth, and the vertex count.
    /// </summary>
    private static string CheckSlopedSurfaces(GeometryFactory factory)
    {
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var generator = typeof(RoadIntersectionMeshGenerator);
        var triangulate = generator.GetMethod("TriangulateSurface", flags);
        var surfacePoint = generator.GetMethod("SectionSurfacePoint", flags);
        var surfaceNormal = generator.GetMethod("SurfaceNormal", flags);
        var isLevel = generator.GetMethod("IsLevel", flags);
        float Grade(float degrees, float slope) => slope * MathF.Cos(degrees * MathF.PI / 180);
        var far = new Vector2(7000f, -3000f);
        var cases = new (string name, float[] degrees, float[] grades, float[] widths, Vector2 origin)[]
        {
            ("steep-y", new[] { 0f, 120f, 240f }, new[] { .2f, -.1f, 0f }, new[] { 16f, 8f, 8f }, Vector2.zero),
            ("plane8-y", new[] { 30f, 150f, 270f }, new[] { Grade(30, .08f), Grade(150, .08f), Grade(270, .08f) }, new[] { 12f, 12f, 8f }, Vector2.zero),
            ("plane8-y-far", new[] { 30f, 150f, 270f }, new[] { Grade(30, .08f), Grade(150, .08f), Grade(270, .08f) }, new[] { 12f, 12f, 8f }, far),
            ("plane6-cross", new[] { 0f, 90f, 180f, 270f }, new[] { .06f, 0f, -.06f, 0f }, new[] { 12f, 12f, 12f, 12f }, Vector2.zero),
            ("crest-y", new[] { 0f, 110f, 230f }, new[] { -.05f, -.05f, -.05f }, new[] { 12f, 8f, 8f }, Vector2.zero),
            ("flat-cross", new[] { 0f, 90f, 180f, 270f }, new[] { 0f, 0f, 0f, 0f }, new[] { 12f, 12f, 12f, 12f }, Vector2.zero),
            ("wide-cross", new[] { 10f, 100f, 190f, 280f }, new[] { Grade(10, .05f), Grade(100, .05f), Grade(190, .05f), Grade(280, .05f) }, new[] { 30f, 30f, 30f, 30f }, Vector2.zero),
        };
        var report = new List<string>();
        foreach (var c in cases)
        {
            var paths = new List<PathSummary>();
            var points = new Dictionary<int, List<Vector3>>();
            for (int i = 0; i < c.degrees.Length; i++)
            {
                paths.Add(new PathSummary { path_id = i + 1, start_node_id = 1, end_node_id = 100 + i, width = c.widths[i] });
                points[i + 1] = Ray(c.degrees[i], 80f, c.grades[i]).Select(p => p + new Vector3(c.origin.x, 0f, c.origin.y)).ToList();
            }
            var result = IntersectionPolygonUtil.ComputeIntersectionPolygon(1, c.origin, paths, factory, null, p => points[p.path_id]);
            Check(!result.RequiresMoreSpace, $"{c.name}: 交差点を組み立てられません。");
            var plan = new List<Vector2>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool refine = !(bool)isLevel.Invoke(null, new object[] { result.Sections });
            var triangles = (List<int>)triangulate.Invoke(null, new object[] { result.Geometry, plan, refine });
            watch.Stop();
            var vertices = plan.Select(p => (Vector3)surfacePoint.Invoke(null, new object[] { new Vector3(p.x, 0f, p.y), result.Sections, 0f, null })).ToList();
            Vector3 NormalAt(int v) => (Vector3)surfaceNormal.Invoke(null, new object[] { vertices[v], result.Sections, null });
            var faces = new List<Vector3>();
            var edges = new Dictionary<(int, int), List<int>>();
            for (int t = 0; t < triangles.Count; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], d = triangles[t + 2];
                Vector3 cross = Vector3.Cross(vertices[b] - vertices[a], vertices[d] - vertices[a]);
                faces.Add((cross.y < 0f ? -cross : cross).normalized);
                foreach (var (u, w) in new[] { (a, b), (b, d), (d, a) })
                {
                    var key = (Math.Min(u, w), Math.Max(u, w));
                    if (!edges.TryGetValue(key, out var list)) edges[key] = list = new List<int>();
                    list.Add(t / 3);
                }
            }
            Check(edges.Values.All(list => list.Count <= 2), $"{c.name}: 路面の三角形が重なっています。");
            float fold = 0f, shade = 0f, mouthNormal = 0f, mouthGrade = 0f;
            foreach (var list in edges.Values)
                if (list.Count == 2) fold = MathF.Max(fold, Vector3.Angle(faces[list[0]], faces[list[1]]));
            for (int t = 0; t < triangles.Count; t++)
                shade = MathF.Max(shade, Vector3.Angle(NormalAt(triangles[t]), faces[t / 3]));
            foreach (var section in result.Sections.Values)
            {
                for (int v = 0; v < vertices.Count; v++)
                {
                    Vector2 delta = plan[v] - section.Center;
                    if (MathF.Abs(Vector2.Dot(delta, section.Direction)) > 1e-3f || MathF.Abs(Vector2.Dot(delta, section.Left)) > section.Width * .5f + 1e-3f) continue;
                    mouthNormal = MathF.Max(mouthNormal, Vector3.Angle(NormalAt(v), section.Normal));
                }
                Vector2 inner = section.Center - section.Direction * .5f;
                float innerY = ((Vector3)surfacePoint.Invoke(null, new object[] { new Vector3(inner.x, 0f, inner.y), result.Sections, 0f, null })).y;
                float grade = section.Tangent.y / new Vector2(section.Tangent.x, section.Tangent.z).magnitude;
                mouthGrade = MathF.Max(mouthGrade, MathF.Abs((section.Position.y - innerY) / .5f - grade));
            }
            int ring = ((Polygon)result.Geometry).ExteriorRing.NumPoints - 1;
            Check(refine == (c.grades.Any(g => g != 0f)), $"{c.name}: 内部頂点を置くかの判定が路面の勾配と合いません。");
            Check(refine || vertices.Count == ring, $"{c.name}: 平面の交差点に内部頂点が置かれました。");
            float budget = ring * 2 + (float)result.Geometry.Area / (LocalConstants.INTERSECTION_SURFACE_VERTEX_SPACING * LocalConstants.INTERSECTION_SURFACE_VERTEX_SPACING) * 2f;
            Check(fold < 8f, $"{c.name}: 隣り合う三角形が {fold}° 折れています。");
            Check(shade < 8f, $"{c.name}: 頂点法線が三角形の向きから {shade}° 外れています。");
            Check(mouthNormal < .5f, $"{c.name}: 口の法線が本線の断面法線から {mouthNormal}° 外れています。");
            Check(mouthGrade < .01f, $"{c.name}: 口の内側の勾配が本線の縦断勾配から {mouthGrade} 外れています。");
            Check(vertices.Count <= budget, $"{c.name}: 頂点数 {vertices.Count} が面積に対して多すぎます(上限 {budget:0})。");
            report.Add($"{c.name}: vertices={vertices.Count} fold={fold:0.0}° shade={shade:0.0}° {watch.Elapsed.TotalMilliseconds:0.0}ms");
        }
        return string.Join("; ", report);
    }

    private static readonly Dictionary<int, PathMasterItem> masters = new()
    {
        [101] = new PathMasterItem { width = 14f, lanes = 4, sidewalk_width = 0f, side_width = .5f, center_width = 1f, wall_width = .2f },
        [102] = new PathMasterItem { width = 5.5f, lanes = 1, sidewalk_width = 0f, side_width = .5f, wall_width = .2f, ramp = true },
        [221] = new PathMasterItem { width = 12f, lanes = 2, sidewalk_width = 2.5f, side_width = .5f },
    };

    private static PathSummary Arm(int id, int variant, int start, int end, int type = Constants.PATH_MOTORWAY, int status = Constants.STATUS_ACTIVE)
        => new PathSummary { path_id = id, path_variant = variant, path_type = type, status = status, start_node_id = start, end_node_id = end, width = masters[variant].width };

    /// <summary>A straight line extending outward from a node at 1 m intervals, with the specified bearing (degrees; 0=+X) and longitudinal gradient.</summary>
    private static List<Vector3> Ray(float degrees, float length, float grade, float lateral = 0f)
    {
        var direction = new Vector3(MathF.Cos(degrees * MathF.PI / 180), 0, MathF.Sin(degrees * MathF.PI / 180));
        var side = new Vector3(-direction.z, 0, direction.x);
        var points = new List<Vector3>();
        for (float s = 0; s <= length + 1e-3f; s += 1f) points.Add(direction * s + side * lateral + Vector3.up * (10 + grade * s));
        return points;
    }

    /// <summary>A straight line from the start point to the end point at 1 m intervals.</summary>
    private static List<Vector3> Straight(Vector3 from, Vector3 to)
    {
        int count = Math.Max(1, (int)MathF.Ceiling(Vector3.Distance(from, to)));
        var points = new List<Vector3>();
        for (int i = 0; i <= count; i++) points.Add(Vector3.Lerp(from, to, (float)i / count));
        return points;
    }

    /// <summary>
    /// Verify the equation for the S-curve at a junction between tracks with different track positions (TrackEndTransition, N document §4.7), and
    /// which component handles joining adjacent tracks for an unfinished track (temporary counterpart) (N document §8.5). Check only the parts that do not use master data: pair selection at nodes, connections without a deck, and
    /// mesh checks are performed by Unity's PlatformQA.
    /// </summary>
    private static int CheckTrackJunctions()
    {
        int checks = 0;
        // 421 (±2.5 m) → 472 (±5.5 m). One S-curve covers 20.81 m on each side; both are at ±4.0 m at the node and face the same direction.
        const float own = 20.81f;
        var bundled = new TrackEndTransition.EndShift { Delta = new[] { -3f, 3f }, Own = own, Span = 2 * own };
        var island = new TrackEndTransition.EndShift { Delta = new[] { 3f, -3f }, Own = own, Span = 2 * own };
        float Bundled(float d) => 2.5f + bundled.Shift(1, d);
        float Island(float d) => 5.5f + island.Shift(1, d);
        Check(MathF.Abs(Bundled(0f) - 4f) < 1e-4f && MathF.Abs(Island(0f) - 4f) < 1e-4f, "S字の両側がノードで±4.0mにそろいません。");
        Check(MathF.Abs(Bundled(own) - 2.5f) < 1e-4f && MathF.Abs(Island(own) - 5.5f) < 1e-4f, "S字が受け持ちの外へはみ出します。");
        float slopeIn = (Bundled(0f) - Bundled(.01f)) / .01f, slopeOut = (Island(.01f) - Island(0f)) / .01f;
        Check(MathF.Abs(slopeIn - slopeOut) < .01f, $"ノードで軌道の向きが折れます: {slopeIn} / {slopeOut}");
        Check(MathF.Abs(bundled.Delta[1] * bundled.WeightSlope(0f) + slopeIn) < .01f, "S字の傾きの式が数値微分と一致しません。");
        float radius = float.MaxValue;
        for (float d = .5f; d < own - .5f; d += .25f)
        {
            float second = (Bundled(d - .5f) - 2f * Bundled(d) + Bundled(d + .5f)) / .25f;
            if (MathF.Abs(second) > 1e-6f) radius = MathF.Min(radius, 1f / MathF.Abs(second));
        }
        Check(radius > 99f, $"S字の曲率半径が最小曲線半径を下回ります: {radius}");
        var profile = new TrackLateralProfile(new[] { -2.5f, 2.5f }, null, bundled);
        Check(MathF.Abs(profile.Lateral(0, 64f, 0f) + 4f) < 1e-4f && MathF.Abs(profile.OuterShift(64f, 0f) - 1.5f) < 1e-4f, "横位置の形が終点のS字を読みません。");
        Check(MathF.Abs(profile.Lateral(1, 10f, 54f) - 2.5f) < 1e-4f && !profile.IsUniform, "S字の外の横位置が元の位置ではありません。");
        checks += 7;

        // For a pair consisting of a completed track and a temporary counterpart (planned, under construction, or preview), the temporary counterpart draws the fill between them, and they do not share catenary poles.
        var own0 = Straight(new Vector3(-50, 0, 0), new Vector3(50, 0, 0));
        var parallel = Straight(new Vector3(-50, 0, 6f), new Vector3(50, 0, 6f));
        int mid = own0.Count / 2;
        TrackCorridorInfo Corridor(bool neighborProvisional, bool ownProvisional) => TrackAdjacency.ComputeWithShifts(9, own0, 5f, .4f, 0f, 0f,
            new List<TrackNeighborInfo> { new() { PathId = 5, Points = parallel, Width = 5f, Provisional = neighborProvisional } }, 0f, null, ownProvisional);
        float Fill(TrackCorridorInfo c) => !float.IsNaN(c.LeftFillTo[mid]) ? c.LeftFillTo[mid] : c.RightFillTo[mid];
        var done = Corridor(false, false);
        var completedSide = Corridor(true, false);
        var provisionalSide = Corridor(false, true);
        Check(new[] { done, completedSide, provisionalSide }.All(c => c != null && (c.LeftCovered[mid] || c.RightCovered[mid])), "完成した線路と仮の相手の間の壁が残ります。");
        Check(float.IsNaN(Fill(done)) && float.IsNaN(Fill(completedSide)) && !float.IsNaN(Fill(provisionalSide)), "道床の隙間の充填の担当が完成側と仮の側で入れ替わっています。");
        Check(done.SuppressPoleSet[mid] && !completedSide.SuppressPoleSet[mid] && !provisionalSide.SuppressPoleSet[mid], "完成した線路と仮の相手が架線柱を共有しています。");
        Check(MathF.Abs(MathF.Max(completedSide.LeftExtent[mid], completedSide.RightExtent[mid]) - 2.5f) < 1e-3f, "共有しない架線柱が相手の幅まで張り出します。");
        checks += 4;

        // Island-platform connection: the completed side extends to the outer edge of its standalone deck (5.5 m), and the temporary side spans the rest to join the island.
        var partner = Straight(new Vector3(-50, 0, 9f), new Vector3(50, 0, 9f));
        TrackCorridorInfo IslandCorridor(bool partnerProvisional, bool ownProvisional) => TrackAdjacency.ComputeWithShifts(9, own0, 5f, 0f, 3f, 0f,
            new List<TrackNeighborInfo> { new() { PathId = 1, Points = partner, Width = 5f, PlatformRight = 3f, PlatformEdge = 1.5f, Provisional = partnerProvisional } }, 0f, null, ownProvisional);
        var completedStation = IslandCorridor(true, false);
        var provisionalStation = IslandCorridor(false, true);
        var bothDone = IslandCorridor(false, false);
        Check(completedStation != null && MathF.Abs(completedStation.LeftDeckFar[mid] - 5.5f) < 1e-3f && !completedStation.LeftDeckJoined[mid], "完成側のデッキが単独の外縁から変わりました。");
        Check(provisionalStation != null && MathF.Abs(provisionalStation.LeftDeckFar[mid] - 3.5f) < 1e-3f && provisionalStation.LeftDeckJoined[mid], "仮の側のデッキが完成側の外縁まで届きません。");
        Check(bothDone != null && float.IsNaN(bothDone.LeftDeckFar[mid]), "完成どうしの島のデッキを path_id の大きい側が張りました。");
        Check(completedStation.LeftPlatformWallOmit[mid] && provisionalStation.LeftPlatformWallOmit[mid], "島式の結合で外縁の柵が残ります。");
        checks += 4;
        return checks;
    }

    private static int CheckMotorwayMerges()
    {
        int checks = 0;
        const float sink = LocalConstants.ROAD_MERGE_SINK;

        // Parallel run: a ramp with a 1 m gap joins on the right side of the main line; the main line paves the gap, and the ramp moves to the main line's height.
        var main = Ray(0, 200, .03f);
        var parallel = Ray(0, 120, 0f, -(7f + 1f + 2.75f));
        for (int i = 0; i < parallel.Count; i++) parallel[i] += new Vector3(40f, .03f * (parallel[i].x + 40f) + .3f, 0f);
        var mainCorridor = RoadAdjacency.Compute(main, 14f, .2f, false, new List<RoadNeighborInfo> { new() { PathId = 2, Points = parallel, Width = 5.5f } });
        Check(mainCorridor != null, "並走するランプが結合されません。");
        bool rightSide = mainCorridor.RightMerged[80];
        Check(rightSide != mainCorridor.LeftMerged[80] && !mainCorridor.RightMerged[10] && !mainCorridor.LeftMerged[10], "結合区間が並走区間と一致しません。");
        float fill = rightSide ? mainCorridor.RightFillTo[80] : mainCorridor.LeftFillTo[80];
        Check(MathF.Abs(fill - 8f) < .01f, "隙間の舗装がランプの路面の縁まで届きません。");
        var walls = mainCorridor.GetWallPercentIntervals(!rightSide, 1f);
        Check(walls.Count == 2 && walls[0].To * 200 < 42 && walls[1].From * 200 > 158, "ランプ側の壁が並走区間で省かれません。");
        Check(mainCorridor.GetWallPercentIntervals(rightSide, 1f).Count == 1, "反対側の壁が欠けました。");
        var rampCorridor = RoadAdjacency.Compute(parallel, 5.5f, .2f, true, new List<RoadNeighborInfo> { new() { PathId = 1, Points = main, Width = 14f } });
        Check(rampCorridor != null && !float.IsNaN(rampCorridor.TargetY[60]) && MathF.Abs(rampCorridor.TargetY[60] - main[100].y) < .01f, "ランプの寄せ先が本線の路面の高さになりません。");
        var lifted = RoadAdjacency.ApplyRampHeights(parallel, rampCorridor);
        Check(MathF.Abs(lifted[60].y - (main[100].y - sink)) < .001f, "結合区間のランプが本線より少し下の高さになりません。");
        checks += 6;

        // Roads that are merely adjacent with a wide gap or a large height difference do not join. Sections with overlapping road surfaces join even if their heights differ.
        var far = Ray(0, 120, 0f, -(7f + 3f + 2.75f));
        Check(RoadAdjacency.Compute(main, 14f, .2f, false, new List<RoadNeighborInfo> { new() { PathId = 2, Points = far, Width = 5.5f } }) == null, "離れた並走が結合されました。");
        var low = Ray(0, 120, 0f, -(7f + 1f + 2.75f));
        for (int i = 0; i < low.Count; i++) low[i] += Vector3.down * 2f;
        Check(RoadAdjacency.Compute(main, 14f, .2f, false, new List<RoadNeighborInfo> { new() { PathId = 2, Points = low, Width = 5.5f } }) == null, "高さの異なる隣接路が結合されました。");
        var overlapping = Ray(0, 120, 0f, -(7f - 1f + 2.75f));
        for (int i = 0; i < overlapping.Count; i++) overlapping[i] += Vector3.down * 2f;
        Check(RoadAdjacency.Compute(overlapping, 5.5f, .2f, true, new List<RoadNeighborInfo> { new() { PathId = 1, Points = main, Width = 14f } }) != null, "路面の重なるランプが結合されません。");
        checks += 3;

        // Ramp descending from the main line at a shallow angle: move sections overlapping the main-line surface onto the main line, and return the outside sections to their original longitudinal profile within the gradient limit.
        var mainArm = Ray(0, 200, 0f);
        var ramp = Ray(20, 150, -.06f);
        var diverge = RoadAdjacency.Compute(ramp, 5.5f, .2f, true, new List<RoadNeighborInfo> { new() { PathId = 1, Points = mainArm, Width = 14f } });
        Check(diverge != null && !float.IsNaN(diverge.TargetY[5]) && float.IsNaN(diverge.TargetY[60]), "取り付け部の結合区間が不正です。");
        var shaped = RoadAdjacency.ApplyRampHeights(ramp, diverge);
        Check(MathF.Abs(shaped[5].y - (10 - sink)) < .001f, "本線と重なるランプの路面が本線の高さへ寄りません。");
        Check(MathF.Abs(shaped[shaped.Count - 1].y - ramp[ramp.Count - 1].y) < .001f, "ランプの遠い端の高さが変わりました。");
        float steepest = 0;
        for (int i = 1; i < shaped.Count; i++)
            if (float.IsNaN(diverge.TargetY[i - 1]))
                steepest = MathF.Max(steepest, MathF.Abs((shaped[i].y - ramp[i].y) - (shaped[i - 1].y - ramp[i - 1].y)));
        Check(steepest <= LocalConstants.ROAD_MERGE_MAX_ADDED_GRADE + .005f, "元の縦断へ戻す区間の勾配が急すぎます。");
        checks += 4;

        // Node: a straight main line and a shallow-angle ramp do not create a deck; cut the ramp where it is fully inside the main-line surface.
        foreach (float angle in new[] { 10f, 20f })
        foreach (bool reversed in new[] { false, true })
        {
            var points = new Dictionary<int, List<Vector3>> { [1] = Ray(180, 150, 0f), [2] = Ray(0, 150, 0f), [3] = Ray(angle, 150, 0f), [4] = Ray(-angle, 150, 0f) };
            var paths = new List<PathSummary> { Arm(1, 101, 10, 1), Arm(2, 101, 1, 11), Arm(3, 102, reversed ? 12 : 1, reversed ? 1 : 12), Arm(4, 102, 1, 13) };
            List<Vector3> Resolve(PathSummary p) { var list = new List<Vector3>(points[p.path_id]); if (p.end_node_id == 1) list.Reverse(); return list; }
            var layout = MotorwayMergeLayout.Create(1, paths, Resolve, p => 100f, v => masters[v]);
            Check(layout != null && !layout.NeedsSlab && layout.MainA == 1 && layout.MainB == 2, "一直線の本線とランプで板が作られました。");
            float expected = (7f - 2.75f) / MathF.Sin(angle * MathF.PI / 180);
            foreach (int rampId in new[] { 3, 4 })
            {
                float cut = IntersectionPolygonUtil.XZ(layout.ConnectionPoints[rampId]).magnitude;
                Check(MathF.Abs(cut - expected) < .05f, $"ランプの切断位置が本線の縁と一致しません: {cut} / {expected}");
            }
            Check(layout.ConnectionPoints[1] == points[1][0] && layout.ConnectionPoints[2] == points[2][0], "本線がノードで切られました。");
            checks += 4;
        }

        {
            var points = new Dictionary<int, List<Vector3>> { [1] = Ray(180, 150, 0f), [2] = Ray(0, 150, 0f), [3] = Ray(45, 150, 0f) };
            var paths = new List<PathSummary> { Arm(1, 101, 10, 1), Arm(2, 101, 1, 11), Arm(3, 102, 1, 12) };
            List<Vector3> Resolve(PathSummary p) { var list = new List<Vector3>(points[p.path_id]); if (p.end_node_id == 1) list.Reverse(); return list; }
            var steep = MotorwayMergeLayout.Create(1, paths, Resolve, p => 100f, v => masters[v]);
            var steepSections = new Dictionary<int, PathEndSection> { [1] = IntersectionPolygonUtil.AtDistance(Resolve(paths[0]), 12f), [2] = IntersectionPolygonUtil.AtDistance(Resolve(paths[1]), 12f) };
            Check(steep != null && steep.NeedsSlab && steep.CreateSurface(steepSections) != null, "角度の大きいランプを本線へ取り込みました。");
            paths[2] = Arm(3, 102, 1, 12, status: Constants.STATUS_CONSTRUCTING);
            points[3] = Ray(20, 150, 0f);
            Check(MotorwayMergeLayout.Create(1, paths, Resolve, p => 100f, v => masters[v]).NeedsSlab, "工事中のランプを本線へ取り込みました。");
            points[2] = Ray(10, 150, 0f);
            paths[2] = Arm(3, 102, 1, 12);
            Check(MotorwayMergeLayout.Create(1, paths, Resolve, p => 100f, v => masters[v]).NeedsSlab, "折れた本線を板なしでつなぎました。");
            var streets = new List<PathSummary> { Arm(1, 221, 10, 1, Constants.PATH_STREET), Arm(2, 221, 1, 11, Constants.PATH_STREET), Arm(3, 221, 1, 12, Constants.PATH_STREET) };
            Check(MotorwayMergeLayout.Create(1, streets, Resolve, p => 100f, v => masters[v]) == null, "一般道路に本線の扱いを適用しました。");
            Check(MotorwayMergeLayout.Create(-1, paths, Resolve, p => 100f, v => masters[v]) == null, "折れ線の仮ノードに本線の扱いを適用しました。");
            checks += 5;
        }

        // Even at an intersection that creates a deck, the main line retains its longitudinal profile above it; it does not become level or kink at the mouth.
        {
            var sloped = new Dictionary<int, List<Vector3>> { [1] = Ray(180, 150, -.05f), [2] = Ray(0, 150, .05f), [3] = Ray(60, 150, 0f) };
            var surface = new MainLineSurface(1, sloped[1], 2, sloped[2], 14f);
            var sections = new Dictionary<int, PathEndSection>();
            foreach (var pair in sloped)
            {
                var section = IntersectionPolygonUtil.AtDistance(pair.Value, 12f);
                section.Width = pair.Key == 3 ? 5.5f : 14f;
                sections[pair.Key] = section;
            }
            var method = typeof(RoadIntersectionMeshGenerator).GetMethod("SectionSurfacePoint", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            float SurfaceAt(Vector3 p, MainLineSurface main) => ((Vector3)method.Invoke(null, new object[] { p, sections, 0f, main })).y;
            float worst = 0;
            for (float x = -11.5f; x <= 11.5f; x += .5f)
                worst = MathF.Max(worst, MathF.Abs(SurfaceAt(new Vector3(x, 0, 2f), surface) - (10 + .05f * x)));
            Check(worst < .001f, $"本線の上の高さが本線の縦断から外れます: {worst}");
            float plain = 0;
            for (float x = -11.5f; x <= 11.5f; x += .5f)
                plain = MathF.Max(plain, MathF.Abs(SurfaceAt(new Vector3(x, 0, 2f), null) - (10 + .05f * x)));
            Check(plain > .01f, $"本線を使わない補間でも本線の縦断と一致しています(検査条件の誤り): {plain}");
            checks += 2;
        }
        return checks;
    }

    private static int CheckOneSideWidenedJunctions(GeometryFactory factory)
    {
        int checks = 0;

        // 4-way junction: west arm widened on one side (width 26m, endpoint shifted +9m in Z) while node stays at (0,0).
        {
            var paths = new List<PathSummary> {
                new PathSummary { path_id = 1, start_node_id = 10, end_node_id = 1, width = 26f, path_type = Constants.PATH_STREET, path_variant = 223 },
                new PathSummary { path_id = 2, start_node_id = 1, end_node_id = 11, width = 10f, path_type = Constants.PATH_STREET, path_variant = 221 },
                new PathSummary { path_id = 3, start_node_id = 1, end_node_id = 12, width = 10f, path_type = Constants.PATH_STREET, path_variant = 221 },
                new PathSummary { path_id = 4, start_node_id = 1, end_node_id = 13, width = 10f, path_type = Constants.PATH_STREET, path_variant = 221 },
            };
            var points = new Dictionary<int, List<Vector3>> {
                [1] = new List<Vector3> { new Vector3(-100f, 0f, 9f), new Vector3(0f, 0f, 9f) },
                [2] = new List<Vector3> { Vector3.zero, new Vector3(100f, 0f, 0f) },
                [3] = new List<Vector3> { Vector3.zero, new Vector3(0f, 0f, 100f) },
                [4] = new List<Vector3> { Vector3.zero, new Vector3(0f, 0f, -100f) },
            };
            var result = IntersectionPolygonUtil.ComputeIntersectionPolygon(1, Vector2.zero, paths, factory, null, p => points[p.path_id]);
            Check(!result.RequiresMoreSpace && result.Geometry.IsValid && result.Geometry.Area > 0, "片側拡幅した十字路の交差点ポリゴンが無効です。");
            Check(result.Sections[3].Center.y > 22f, $"北側の切断断面が片側拡幅道路の北縁(22m)の内側にめり込んでいます: {result.Sections[3].Center.y}");
            foreach (var section in result.Sections.Values)
                foreach (float side in new[] { -1f, 0f, 1f })
                {
                    var p = section.Center + section.Left * section.Width * 0.5f * side;
                    Check(result.Geometry.Boundary.Distance(factory.CreatePoint(new Coordinate(p.x, p.y))) < 0.001f, "片側拡幅十字路の入口断面が境界から欠落しました。");
                }
            checks += 2;
        }

        // 2-way opposing roads with a lateral step (widened arm meeting unshifted arm at the same node): builds an S-transition slab.
        {
            var paths = new List<PathSummary> {
                new PathSummary { path_id = 1, start_node_id = 10, end_node_id = 1, width = 26f, path_type = Constants.PATH_STREET, path_variant = 223 },
                new PathSummary { path_id = 2, start_node_id = 1, end_node_id = 11, width = 10f, path_type = Constants.PATH_STREET, path_variant = 221 },
            };
            var points = new Dictionary<int, List<Vector3>> {
                [1] = new List<Vector3> { new Vector3(-100f, 0f, 9f), new Vector3(0f, 0f, 9f) },
                [2] = new List<Vector3> { Vector3.zero, new Vector3(100f, 0f, 0f) },
            };
            Check(RoadIntersectionMeshGenerator.TryContinuousRoadJoin(1, paths, p => points[p.path_id], out _) == null,
                "中心がずれた2本を板なしの直進接続と誤判定しました。");
            var result = IntersectionPolygonUtil.ComputeIntersectionPolygon(1, Vector2.zero, paths, factory, null, p => points[p.path_id]);
            Check(!result.RequiresMoreSpace && result.Geometry.IsValid && result.Geometry.Area > 0, "中心がずれた対向接続の交差点ポリゴンが無効です。");
            checks += 2;
        }

        // 2-way aligned extension from a one-side widened road (both endpoints at z=+9 while node stays at (0,0)): seamless continuous join.
        {
            var paths = new List<PathSummary> {
                new PathSummary { path_id = 1, start_node_id = 10, end_node_id = 1, width = 26f, path_type = Constants.PATH_STREET, path_variant = 223 },
                new PathSummary { path_id = 2, start_node_id = 1, end_node_id = 11, width = 26f, path_type = Constants.PATH_STREET, path_variant = 223 },
            };
            var points = new Dictionary<int, List<Vector3>> {
                [1] = new List<Vector3> { new Vector3(-100f, 0f, 9f), new Vector3(0f, 0f, 9f) },
                [2] = new List<Vector3> { new Vector3(0f, 0f, 9f), new Vector3(100f, 0f, 9f) },
            };
            var join = RoadIntersectionMeshGenerator.TryContinuousRoadJoin(1, paths, p => points[p.path_id], out var conn);
            Check(join != null && Vector3.Distance(conn[1], new Vector3(0f, 0f, 9f)) < 0.001f,
                "片側拡幅端から同幅で延長した道路がシームレス接続になりませんでした。");
            checks += 1;
        }

        return checks;
    }
}
