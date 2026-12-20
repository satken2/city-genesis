using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;

/// <summary>
/// 滑走路(model_type="runway")の描画。
///
/// 路面はバリアントの body モデル、無ければパスの幅の板を body_material で描く。標識(縁の線・両端の末端標識と目標点標識・
/// 末端の間の中心線の破線)は平らな四角形で路面の上に塗る。寸法は幅45mの滑走路のもので、パスの幅のうち PavedWidth の外は路肩。
/// 灯火(縁・末端・進入灯)は稼働中の滑走路だけに付け、<see cref="RunwayLights"/> が光点で描く。
/// 滑走路は全体が見える遠景で眺めることが多いので、遠景でも路面の板(PathFarModel)に標識と灯火を重ねる(<see cref="GenerateFar"/>)。
/// 滑走路は直線(curve_allowed=false)なので、標識と灯火は中心線の折れ線に沿って置く。
/// </summary>
public class RunwayPath : IPathMeshGenerator
{
    private const float PavedWidth = 45f;
    private const float LineWidth = 0.9f;
    private const float ThresholdSetback = 6f;       // 滑走路の端から末端標識まで(m)
    private const float ThresholdLength = 30f;
    private const float ThresholdStripe = 1.8f;      // 末端標識の縞の幅と縞の間隔(m)
    private const float AimingPointFrom = 300f;      // 滑走路の端から目標点標識まで(m)
    private const float AimingLength = 45f;
    private const float AimingInner = 9f;            // 中心線から目標点標識の内側の縁まで(m)
    private const float AimingWidth = 9f;
    private const float CentreDash = 30f;
    private const float CentreGap = 20f;
    private const float CentreClearance = 12f;       // 末端標識から最初の中心線の破線まで(m)
    private const float MarkingSegment = 10f;        // 標識の四角形を区切る最大の長さ。縦断勾配に沿わせる(m)
    private const float SampleSpacing = 2f;
    private const float FarPaintLift = 0.3f;         // 遠景の標識を路面の板から浮かせる高さ。遠景の深度の粗さで板に埋もれないようにする(m)

    private const float EdgeLightSpacing = 60f;
    private const float EdgeLightOutside = 1f;       // 舗装の縁から縁灯まで(m)
    private const float BarLightSpacing = 3f;        // 末端灯・終端灯・進入灯の横の列の間隔(m)
    private const float BarLightFromEnd = 3f;        // 滑走路の端から末端灯(外側・緑)と終端灯(内側・赤)まで(m)
    private const float ApproachFrom = 60f, ApproachTo = 900f, ApproachSpacing = 30f;   // 進入灯の中心線の列(m)
    private const float ApproachCrossbarAt = 300f, ApproachCrossbarHalf = 15f;
    private const int ApproachBarrette = 5;          // 進入灯の各列の灯の数(1m間隔で横に並ぶ)
    private const float LightHeight = 0.4f;          // 路面からの灯の高さ(m)
    private const float ApproachLightHeight = 1f;    // 地面・水面からの進入灯の高さ(m)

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
        GameObject body = RoadPath.CreateSplineMesh(container, spline, $"{PathParts.Folder(pathData)}/body", width, 0f,
            RoadPartHeights.BODY_ABOVE_SPLINE, false, $"Models/Paths/p{pathData.path_type}/body");
        if (body == null)
        {
            Material concrete = RoadPath.ResolveBodyMaterial(pathData.path_variant, pathData.appearance, pathData.path_type);
            AddMesh(container, "RunwayBody", Strip(centre, along, width, RoadPartHeights.BODY_ABOVE_SPLINE), concrete, true);
        }
        AddDressing(container, pathData, centre, along, width, RoadPartHeights.LINE_ABOVE_SPLINE, false);

        Mesh colliderMesh = RoadPath.BuildColliderMeshFromSpline(spline, width);
        if (colliderMesh != null) colliderMesh.name = $"RunwayCollider_{pathData.path_id}";
        return new PathMeshResult(colliderMesh, true, container);
    }

    /// <summary>遠景の滑走路に標識と灯火を足す。路面は PathFarModel の板が描く。points は遠景の中心線。</summary>
    public static void GenerateFar(GameObject parent, List<Vector3> points, PathSummary path)
    {
        if (PathMeshFactory.GetModelType(path) != "runway" || points == null || points.Count < 2) return;
        RoadPath.GetPathMasterParams(path, out float width, out _, out _, out _, out _, out _, out _,
            out _, out _, out _, out _);
        var centre = new List<Vector3>(points);
        AddDressing(parent, path, centre, Along(centre), width, FarPaintLift, true);
    }

    // 工事中は中心線が建設済みの部分だけなので、末端標識と灯火は完成した滑走路にだけ付ける。
    private static void AddDressing(GameObject parent, PathSummary path, List<Vector3> centre, float[] along, float width, float lift, bool far)
    {
        if (path.status == Constants.STATUS_CONSTRUCTING) return;
        float paved = Mathf.Min(width, PavedWidth);
        Material paint = RoadPath.GetOrCreateRoadMaterialByName("BuildingMaterial");
        if (far && paint != null) paint = BuildingManager.GetSharedDepthOffsetMaterials(new[] { paint })[0];
        AddMesh(parent, "RunwayMarkings", Markings(centre, along, paved, lift), paint, false);
        if (path.status == Constants.STATUS_ACTIVE) RunwayLights.Attach(parent, Lights(centre, along, paved));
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
        int i = 1;
        while (i < last && along[i] < s) i++;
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

    private static Mesh Strip(List<Vector3> centre, float[] along, float width, float lift)
    {
        float length = along[along.Length - 1];
        var quads = new List<(float, float, float, float)> { (0f, length, -width * 0.5f, width * 0.5f) };
        return Quads(centre, along, quads, lift, length);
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
        int stripes = Mathf.Max(0, Mathf.FloorToInt((half - LineWidth - ThresholdStripe) / (2f * ThresholdStripe)));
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
        }
        float dashEnd = length - (ThresholdSetback + ThresholdLength + CentreClearance);
        for (float s = ThresholdSetback + ThresholdLength + CentreClearance; s + CentreDash <= dashEnd; s += CentreDash + CentreGap)
            quads.Add((s, s + CentreDash, -LineWidth * 0.5f, LineWidth * 0.5f));
        return Quads(centre, along, quads, lift, length);
    }

    /// <summary>
    /// 灯火の位置(親の座標)と種類。縁灯は両側に一定間隔、両端に末端灯(外側・緑)と終端灯(内側・赤)の横の列、
    /// 両端の延長線上に進入灯の列と横の棒を置く。滑走路はどちら向きにも使うので両端とも同じにする。
    /// 進入灯は滑走路の外なので、高さは整地していない地面(水の上は水面)から取る。
    /// </summary>
    private static List<(RoadLightBatch.Kind kind, Vector3 position)> Lights(List<Vector3> centre, float[] along, float paved)
    {
        float length = along[along.Length - 1];
        float half = paved * 0.5f;
        var lights = new List<(RoadLightBatch.Kind, Vector3)>();
        void OnRunway(RoadLightBatch.Kind kind, float s, float lateral)
        {
            Sample(centre, along, Mathf.Clamp(s, 0f, length), out Vector3 position, out Vector3 right);
            Sample(centre, along, s, out Vector3 extended, out _);
            lights.Add((kind, new Vector3(extended.x, position.y, extended.z) + right * lateral + Vector3.up * LightHeight));
        }
        void Approach(float s, float lateral)
        {
            Sample(centre, along, s, out Vector3 position, out Vector3 right);
            position += right * lateral;
            position.y = Utils.GetPathSurfaceHeight(new Vector3(position.x, 1000f, position.z)) + ApproachLightHeight;
            lights.Add((RoadLightBatch.Kind.RunwayApproach, position));
        }

        int edges = Mathf.Max(1, Mathf.RoundToInt(length / EdgeLightSpacing));
        for (int k = 0; k <= edges; k++)
        {
            float s = length * k / edges;
            OnRunway(RoadLightBatch.Kind.RunwayEdge, s, -half - EdgeLightOutside);
            OnRunway(RoadLightBatch.Kind.RunwayEdge, s, half + EdgeLightOutside);
        }
        int bar = Mathf.FloorToInt(half / BarLightSpacing);
        foreach (bool fromStart in new[] { true, false })
        {
            float End(float distance) => fromStart ? -distance : length + distance;
            for (int k = -bar; k <= bar; k++)
            {
                OnRunway(RoadLightBatch.Kind.RunwayThreshold, End(BarLightFromEnd), k * BarLightSpacing);
                OnRunway(RoadLightBatch.Kind.RunwayEnd, End(-BarLightFromEnd), k * BarLightSpacing);
            }
            for (float d = ApproachFrom; d <= ApproachTo; d += ApproachSpacing)
                for (int k = 0; k < ApproachBarrette; k++)
                    Approach(End(d), k - (ApproachBarrette - 1) * 0.5f);
            for (float lateral = -ApproachCrossbarHalf; lateral <= ApproachCrossbarHalf; lateral += BarLightSpacing * 0.5f)
                if (Mathf.Abs(lateral) > ApproachBarrette * 0.5f) Approach(End(ApproachCrossbarAt), lateral);
        }
        return lights;
    }

    private static Mesh Quads(List<Vector3> centre, float[] along, List<(float, float, float, float)> quads, float lift, float length)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        Vector3 up = Vector3.up * lift;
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

    private static void AddMesh(GameObject parent, string name, Mesh mesh, Material material, bool castShadows)
    {
        if (mesh == null) return;
        mesh.name = name;
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<IntersectionMeshOwner>().OwnedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
    }
}
