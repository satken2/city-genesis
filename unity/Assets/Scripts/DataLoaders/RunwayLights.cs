using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 滑走路の灯火の光点。滑走路のパスのオブジェクト(詳細・遠景のどちらも)に付き、夜の間だけ <see cref="RoadLightBatch"/> で描く。
/// 沿道設備の灯り(InstancedPartRenderer)と違って距離で隠さない。滑走路は遠景で全体を眺めることが多く、
/// 夜は灯火の並びで滑走路の形が分かるようにするため。滑走路は数本しかないので、滑走路ごとに描いても描画の回数は増えない。
/// </summary>
public sealed class RunwayLights : MonoBehaviour
{
    private static readonly Dictionary<RoadLightBatch.Kind, RoadLightBatch> batches = new();
    private readonly Dictionary<RoadLightBatch.Kind, List<Vector3>> local = new();
    private readonly Dictionary<RoadLightBatch.Kind, List<Matrix4x4>> poses = new();
    private readonly Plane[] planes = new Plane[6];
    private Bounds localBounds;
    private bool hasBounds;
    private Matrix4x4 posedWith;

    /// <summary>parent の座標の灯の位置を登録する。同じ親に何度呼んでも追記になる。</summary>
    internal static void Attach(GameObject parent, List<(RoadLightBatch.Kind kind, Vector3 position)> lights)
    {
        if (parent == null || lights == null || lights.Count == 0) return;
        if (!parent.TryGetComponent(out RunwayLights owner)) owner = parent.AddComponent<RunwayLights>();
        foreach (var (kind, position) in lights)
        {
            if (!owner.local.TryGetValue(kind, out var list)) owner.local.Add(kind, list = new List<Vector3>());
            if (owner.hasBounds) owner.localBounds.Encapsulate(position);
            else owner.localBounds = new Bounds(position, Vector3.zero);
            owner.hasBounds = true;
            list.Add(position);
        }
        owner.posedWith = default;
    }

    private void LateUpdate()
    {
        if (NightLights.Level <= 0f || local.Count == 0) return;
        var camera = Camera.main;
        if (camera == null) return;
        Matrix4x4 matrix = transform.localToWorldMatrix;
        GeometryUtility.CalculateFrustumPlanes(camera, planes);
        if (!GeometryUtility.TestPlanesAABB(planes, Utils.TransformBounds(localBounds, matrix))) return;
        // 原点の移動などで親が動いたときだけ配置を作り直す。
        if (matrix != posedWith)
        {
            posedWith = matrix;
            foreach (var (kind, positions) in local)
            {
                if (!poses.TryGetValue(kind, out var list)) poses.Add(kind, list = new List<Matrix4x4>(positions.Count));
                list.Clear();
                foreach (var position in positions) list.Add(Matrix4x4.Translate(matrix.MultiplyPoint3x4(position)));
            }
        }
        foreach (var (kind, list) in poses)
        {
            if (!batches.TryGetValue(kind, out var batch)) batches.Add(kind, batch = new RoadLightBatch(kind));
            batch.Draw(camera, list);
        }
    }
}
