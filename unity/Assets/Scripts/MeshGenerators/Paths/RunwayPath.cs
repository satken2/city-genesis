using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;

/// <summary>
/// 滑走路(model_type="runway")の描画。
///
/// 敷地の幅は整地と選択に使う。路肩込みの本体と誘導路は RunwayGround で近景と遠景を揃える。
/// 標識と灯火は敷地内の離着陸軸に沿わせる。幅45mの外は路肩。
/// 滑走路・誘導路・進入灯の光点は稼働中だけ <see cref="RunwayLights"/> でまとめて描く。
/// 滑走路は全体が見える遠景で眺めることが多いので、遠景でも標識と灯火を重ねる(<see cref="GenerateFar"/>)。
/// 滑走路は直線(curve_allowed=false)なので、標識と灯火は中心線の折れ線に沿って置く。
/// </summary>
public class RunwayPath : IPathMeshGenerator
{
    internal const float PavedWidth = 45f;
    private const float LineWidth = 0.9f;
    private const float ThresholdSetback = 6f;       // 滑走路の端から末端標識まで(m)
    private const float ThresholdLength = 28f;
    private const float ThresholdStripe = 1.65f;     // 末端標識の縞の幅と縞の間隔(m)
    private const float AimingPointFrom = 300f;      // 滑走路の端から目標点標識まで(m)
    private const float AimingLength = 45f;
    private const float AimingInner = 9f;            // 中心線から目標点標識の内側の縁まで(m)
    private const float AimingWidth = 9f;
    private const float CentreDash = 30f;
    private const float CentreGap = 20f;
    private const float NumberFrom = 48f;
    private const float NumberLength = 28f;
    private const float CentreFrom = NumberFrom + NumberLength + 15f;
    private const float MarkingSegment = 10f;        // 標識の四角形を区切る最大の長さ。縦断勾配に沿わせる(m)
    private const float SampleSpacing = 2f;
    private const float FarPaintLift = 0.3f;         // 遠景の標識を路面の板から浮かせる高さ。遠景の深度の粗さで板に埋もれないようにする(m)

    private const float EdgeLightSpacing = 60f;
    private const float CentreLightSpacing = 15f;
    private const float TouchdownSpacing = 30f;
    private const float EdgeLightOutside = 1f;       // 舗装の縁から縁灯まで(m)
    private const float BarLightSpacing = 3f;        // 末端灯・終端灯の横の列の間隔(m)
    private const float BarLightFromEnd = 3f;        // 滑走路の端から末端灯(外側・緑)と終端灯(内側・赤)まで(m)
    private const float LightHeight = 0.4f;          // 路面からの灯の高さ(m)

    public PathMeshResult Generate(PathSummary pathData, List<Vector3> points, SidewalkSetback startSidewalkSetback = default, SidewalkSetback endSidewalkSetback = default)
    {
        if (points == null || points.Count < 2)
        {
            Debug.LogWarning($"[RunwayPath] ポイント不足 ({points?.Count ?? 0}件)。生成スキップ。");
            return new PathMeshResult(null, false);
        }

        RoadPath.GetPathMasterParams(pathData, out float width, out _, out _, out _, out _, out _, out _,
            out _, out _, out _, out _);

        GameObject container = new GameObject($"Runway_{pathData.path_id}");
        SplineComputer spline = RoadPath.BuildSpline(container, points, false);
        PathDrawContext.SetAdaptiveTileLength(PathDrawContext.ComputeAdaptiveTileLength(spline, RoadPath.MAX_EXTRUDE_TILE_LENGTH));

        var centre = SampleCentreline(spline);
        float[] along = Along(centre);
        var lights = CreateLights(container, pathData);
        AddGround(container, spline, pathData, centre, lights);
        AddDressing(container, pathData, centre, along, width, RoadPartHeights.LINE_ABOVE_SPLINE, lights);

        Mesh colliderMesh = RoadPath.BuildColliderMeshFromSpline(spline, width);
        if (colliderMesh != null) colliderMesh.name = $"RunwayCollider_{pathData.path_id}";
        return new PathMeshResult(colliderMesh, true, container);
    }

    private static RunwayLights CreateLights(GameObject parent, PathSummary path) =>
        path.status == Constants.STATUS_ACTIVE ? parent.AddComponent<RunwayLights>() : null;

    internal static void AddGround(GameObject container, SplineComputer spline, PathSummary path, List<Vector3> centre,
        RunwayLights lights = null)
    {
        string variant = $"{PathParts.Folder(path)}/body", type = $"Models/Paths/p{path.path_type}/body";
        GameObject body = null;
        if (ModelManager.Instance?.GetModel(variant, true) != null || ModelManager.Instance?.GetModel(type, true) != null)
            body = RoadPath.CreateSplineMesh(container, spline, variant, Constants.RUNWAY_BODY_WIDTH_M,
                RunwayLayout.Axis(path.path_variant), RoadPartHeights.BODY_ABOVE_SPLINE, false, type);
        var ground = RunwayGround.Build(path, centre, false, out var materials, body == null, lights);
        if (ground != null) AddMesh(container, "RunwayBody", ground, materials, true);
    }

    /// <summary>遠景の舗装も標識も同じ敷地中心線を使い、誘導路と滑走路の灯火を一緒に登録する。</summary>
    public static Mesh GenerateFar(GameObject parent, List<Vector3> points, PathSummary path, out Material[] materials)
    {
        var lights = CreateLights(parent, path);
        var ground = RunwayGround.Build(path, points, true, out materials, lights: lights);
        if (ground == null) return null;
        RoadPath.GetPathMasterParams(path, out float width, out _, out _, out _, out _, out _, out _,
            out _, out _, out _, out _);
        var centre = new List<Vector3>(points);
        AddDressing(parent, path, centre, Along(centre), width, FarPaintLift, lights);
        return ground;
    }

    // 工事中は中心線が建設済みの部分だけなので、末端標識と灯火は完成した滑走路にだけ付ける。
    private static void AddDressing(GameObject parent, PathSummary path, List<Vector3> centre, float[] along, float width,
        float lift, RunwayLights lights)
    {
        if (path.status == Constants.STATUS_CONSTRUCTING) return;
        Vector3 right = Vector3.Cross(Vector3.up, centre[^1] - centre[0]).normalized;
        Vector3 offset = right * RunwayLayout.Axis(path.path_variant);
        for (int i = 0; i < centre.Count; i++) centre[i] += offset;
        float paved = Mathf.Min(width, PavedWidth);
        Material paint = RoadPath.GetOrCreateRoadMaterialByName("BuildingMaterial");
        if (paint != null) paint = BuildingManager.GetSharedDepthOffsetMaterials(new[] { paint })[0];
        AddMesh(parent, "RunwayMarkings", Markings(centre, along, paved, lift), new[] { paint }, false);
        AddRubber(parent, centre, along, lift);
        if (lights == null) return;
        AddLights(lights, centre, along, paved, lift);
        RunwayApproach.Attach(parent, path, centre, lights);
    }

    private static List<Vector3> SampleCentreline(SplineComputer spline)
    {
        float length = spline.CalculateLength();
        int count = Mathf.Max(2, Mathf.CeilToInt(length / SampleSpacing) + 1);
        var centre = new List<Vector3>(count);
        for (int i = 0; i < count; i++) centre.Add(spline.Evaluate((double)i / (count - 1)).position);
        return centre;
    }

    private static float[] Along(List<Vector3> centre)
    {
        var along = new float[centre.Count];
        for (int i = 1; i < centre.Count; i++) along[i] = along[i - 1] + Vector3.Distance(centre[i - 1], centre[i]);
        return along;
    }

    /// <summary>始点の端からの距離 s の中心線上の点と右向き。s は滑走路の外へ出てもよく、その先は端の向きのまま延ばす。</summary>
    private static void Sample(List<Vector3> centre, float[] along, float s, out Vector3 position, out Vector3 right)
    {
        int last = centre.Count - 1;
        int index = System.Array.BinarySearch(along, s);
        int i = Mathf.Clamp(index >= 0 ? index : ~index, 1, last);
        Vector3 forward = centre[i] - centre[i - 1];
        forward.y = 0f;
        forward.Normalize();
        right = Vector3.Cross(Vector3.up, forward);
        if (s <= 0f) position = centre[0] + forward * s;
        else if (s >= along[last]) position = centre[last] + forward * (s - along[last]);
        else
        {
            float span = Mathf.Max(along[i] - along[i - 1], 1e-4f);
            position = Vector3.Lerp(centre[i - 1], centre[i], (s - along[i - 1]) / span);
        }
    }

    /// <summary>塗装の四角形(始点の端からの距離の始め・終わり、中心線からの横の距離の始め・終わり)。</summary>
    private static Mesh Markings(List<Vector3> centre, float[] along, float paved, float lift)
    {
        float length = along[along.Length - 1];
        float half = paved * 0.5f;
        var quads = new List<(float, float, float, float)>
        {
            (0f, length, -half, -half + LineWidth),
            (0f, length, half - LineWidth, half),
        };
        int stripes = Mathf.FloorToInt((half - LineWidth) / (2f * ThresholdStripe));
        bool aiming = length >= 2f * (AimingPointFrom + AimingLength);
        foreach (bool fromStart in new[] { true, false })
        {
            void Add(float near, float far, float l0, float l1) =>
                quads.Add(fromStart ? (near, far, l0, l1) : (length - far, length - near, l0, l1));
            float t0 = ThresholdSetback, t1 = ThresholdSetback + ThresholdLength;
            for (int k = 0; k < stripes; k++)
            {
                float inner = ThresholdStripe + k * 2f * ThresholdStripe;
                Add(t0, t1, inner, inner + ThresholdStripe);
                Add(t0, t1, -inner - ThresholdStripe, -inner);
            }
            if (aiming)
            {
                Add(AimingPointFrom, AimingPointFrom + AimingLength, AimingInner, AimingInner + AimingWidth);
                Add(AimingPointFrom, AimingPointFrom + AimingLength, -AimingInner - AimingWidth, -AimingInner);
            }
            // 150mごとの接地帯。300mの位置は目標点標識が兼ね、中央付近は両方向の列を離す。
            for (int group = 1; group <= 6; group++)
            {
                float s = group * 150f;
                if (s + 23f > length * .5f - 270f) break;
                if (s == AimingPointFrom) continue;
                int bars = 3 - (group - 1) / 2;
                for (int k = 0; k < bars; k++)
                {
                    float inner = AimingInner + k * 3f;
                    Add(s, s + 23f, inner, inner + 1.5f);
                    Add(s, s + 23f, -inner - 1.5f, -inner);
                }
            }
        }
        for (float s = CentreFrom; s + CentreDash <= length - CentreFrom; s += CentreDash + CentreGap)
            quads.Add((s, s + CentreDash, -LineWidth * 0.5f, LineWidth * 0.5f));
        return Quads(centre, along, quads, lift, length);
    }

    /// <summary>
    /// 中心線灯と接地帯灯は標示のすぐ上に埋め込む。接地帯と緑の末端灯は進入機に、赤の終端灯は滑走路内に向ける。
    /// </summary>
    private static void AddLights(RunwayLights lights, List<Vector3> centre, float[] along, float paved, float lift)
    {
        float length = along[along.Length - 1];
        float half = paved * 0.5f;
        float inset = lift + .04f;
        void OnRunway(RoadLightBatch.Kind kind, float s, float lateral, float height, Quaternion facing)
        {
            Sample(centre, along, s, out Vector3 position, out Vector3 right);
            lights.Add(kind, Matrix4x4.TRS(position + right * lateral + Vector3.up * height, facing, Vector3.one));
        }

        int edges = Mathf.Max(1, Mathf.RoundToInt(length / EdgeLightSpacing));
        for (int k = 0; k <= edges; k++)
        {
            float s = length * k / edges;
            OnRunway(RoadLightBatch.Kind.RunwayEdge, s, -half - EdgeLightOutside, LightHeight, Quaternion.identity);
            OnRunway(RoadLightBatch.Kind.RunwayEdge, s, half + EdgeLightOutside, LightHeight, Quaternion.identity);
        }
        Vector3 forward = Vector3.ProjectOnPlane(centre[^1] - centre[0], Vector3.up);
        if (forward == Vector3.zero) return;
        int intervals = Mathf.RoundToInt(length / CentreLightSpacing);
        int bar = Mathf.FloorToInt(half / BarLightSpacing);
        foreach (bool fromStart in new[] { true, false })
        {
            float End(float distance) => fromStart ? distance : length - distance;
            Quaternion outward = Quaternion.LookRotation(fromStart ? -forward : forward);
            Quaternion inward = Quaternion.LookRotation(fromStart ? forward : -forward);
            for (int k = -bar; k <= bar; k++)
            {
                OnRunway(RoadLightBatch.Kind.RunwayThreshold, End(-BarLightFromEnd), k * BarLightSpacing, LightHeight, outward);
                OnRunway(RoadLightBatch.Kind.RunwayEnd, End(BarLightFromEnd), k * BarLightSpacing, LightHeight, inward);
            }
            // 中心線の同じ位置に逆向きのレンズを置く。進行先の終端までの距離で白、赤白交互、赤と変わる。
            float warning = Mathf.Min(900f, length * .5f);
            for (int k = 1; k < intervals; k++)
            {
                float remaining = length * k / intervals;
                bool red = remaining <= warning / 3f || (remaining <= warning && k % 2 == 0);
                OnRunway(red ? RoadLightBatch.Kind.RunwayEnd : RoadLightBatch.Kind.RunwayCenter,
                    End(remaining), 0f, inset, inward);
            }

            // 両端から並べる3灯の横列。短い滑走路でも中央で反対側の列と重ねない。
            float limit = Mathf.Min(900f, (length - TouchdownSpacing) * .5f);
            for (float d = TouchdownSpacing; d <= limit; d += TouchdownSpacing)
            {
                for (int i = 0; i < 3; i++)
                {
                    float x = AimingInner + i * 1.5f;
                    OnRunway(RoadLightBatch.Kind.RunwayTouchdown, End(d), -x, inset, outward);
                    OnRunway(RoadLightBatch.Kind.RunwayTouchdown, End(d), x, inset, outward);
                }
            }
        }
    }

    private static Mesh Quads(List<Vector3> centre, float[] along, List<(float, float, float, float)> quads, float lift, float length)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        Vector3 up = Vector3.up * lift;
        if (length >= CentreFrom * 2)
        {
            foreach (int direction in new[] { 1, -1 })
            {
                string number = RunwayLettering.Number((centre[^1] - centre[0]) * direction);
                Vector3 Point(float x, float y)
                {
                    float s = NumberFrom + NumberLength * y;
                    Sample(centre, along, direction > 0 ? s : length - s, out Vector3 p, out Vector3 right);
                    return p + right * ((x - .5f) * 20f * direction) + up;
                }
                RunwayLettering.Write(number, Point, (a, b, c, d) =>
                {
                    int i = vertices.Count;
                    vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                    triangles.AddRange(new[] { i, i+1, i+2, i, i+2, i+3 });
                });
            }
        }
        foreach (var (s0, s1, l0, l1) in quads)
        {
            float from = Mathf.Max(0f, s0), to = Mathf.Min(length, s1);
            if (to - from < 0.01f) continue;
            int pieces = Mathf.Max(1, Mathf.CeilToInt((to - from) / MarkingSegment));
            int first = vertices.Count;
            for (int p = 0; p <= pieces; p++)
            {
                Sample(centre, along, Mathf.Lerp(from, to, (float)p / pieces), out Vector3 position, out Vector3 right);
                vertices.Add(position + right * l0 + up);
                vertices.Add(position + right * l1 + up);
            }
            for (int p = 0; p < pieces; p++)
            {
                int a = first + p * 2;
                triangles.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
            }
        }
        if (vertices.Count == 0) return null;
        var mesh = new Mesh { indexFormat = vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Material rubber;

    // タイヤ跡は路面の陰影を残して重ねる。短い滑走路でも両端の帯が重ならないようにする。
    private static void AddRubber(GameObject parent, List<Vector3> centre, float[] along, float lift)
    {
        float span = Mathf.Min(900f, along[^1] * .5f);
        if (span < CentreFrom) return;
        if (rubber == null)
        {
            var shader = Resources.Load<Shader>("Shaders/RunwayRubber");
            if (shader == null) return;
            rubber = new Material(shader) { name = "RunwayRubber" };
        }
        int steps = Mathf.CeilToInt(span / MarkingSegment);
        var vertices = new Vector3[4 * (steps + 1)];
        var uv = new Vector3[vertices.Length];
        var triangles = new int[12 * steps];
        int i = 0, t = 0;
        foreach (int direction in new[] { 1, -1 })
        {
            for (int j = 0; j <= steps; j++)
            {
                float y = (float)j / steps;
                float s = direction > 0 ? y * span : along[^1] - y * span;
                Sample(centre, along, s, out Vector3 p, out Vector3 right);
                p += Vector3.up * (lift - .005f);
                Vector3 side = right * (15f * direction);
                vertices[i] = p - side;
                vertices[i + 1] = p + side;
                uv[i] = new Vector3(-15, y, direction);
                uv[i + 1] = new Vector3(15, y, direction);
                if (j < steps)
                {
                    triangles[t++] = i; triangles[t++] = i+2; triangles[t++] = i+1;
                    triangles[t++] = i+1; triangles[t++] = i+2; triangles[t++] = i+3;
                }
                i += 2;
            }
        }
        var mesh = new Mesh { vertices = vertices, triangles = triangles };
        mesh.SetUVs(0, uv);
        AddMesh(parent, "RunwayRubber", mesh, new[] { rubber }, false);
    }

    private static void AddMesh(GameObject parent, string name, Mesh mesh, Material[] materials, bool castShadows)
    {
        if (mesh == null) return;
        mesh.name = name;
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<IntersectionMeshOwner>().OwnedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
    }
}
