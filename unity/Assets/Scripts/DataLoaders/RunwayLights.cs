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
    private readonly Dictionary<RoadLightBatch.Kind, List<Matrix4x4>> local = new();
    private readonly Dictionary<RoadLightBatch.Kind, List<Matrix4x4>> poses = new();
    private readonly List<Matrix4x4> flashes = new(2);
    private readonly Plane[] planes = new Plane[6];
    private Bounds localBounds;
    private bool hasBounds;
    private Matrix4x4 posedWith;

    /// <summary>親の座標で登録する。進入灯は配光に使うレンズの向きも保つ。</summary>
    internal void Add(RoadLightBatch.Kind kind, Matrix4x4 pose)
    {
        if (!local.TryGetValue(kind, out var list)) local.Add(kind, list = new List<Matrix4x4>());
        Vector3 position = pose.GetColumn(3);
        if (hasBounds) localBounds.Encapsulate(position);
        else localBounds = new Bounds(position, Vector3.zero);
        hasBounds = true;
        list.Add(pose);
        posedWith = default;
    }

    // 毎秒2巡。外側から1灯ずつ進み、次の巡回まで消灯する。低いフレームレートでも巡回時間は保つ。
    private static int FlashIndex(float time) => RunwayApproach.Stations - 1 - Mathf.FloorToInt(time % .5f / .014f);

    private void LateUpdate()
    {
        if (NightLights.Level <= 0f || local.Count == 0 || !InstancedPartMember.RoadShown(this)) return;
        var camera = Camera.main;
        if (camera == null) return;
        Matrix4x4 matrix = transform.localToWorldMatrix;
        GeometryUtility.CalculateFrustumPlanes(camera, planes);
        if (!GeometryUtility.TestPlanesAABB(planes, Utils.TransformBounds(localBounds, matrix))) return;
        // 原点の移動などで親が動いたときだけ配置を作り直す。
        if (matrix != posedWith)
        {
            posedWith = matrix;
            foreach (var (kind, lamps) in local)
            {
                if (!poses.TryGetValue(kind, out var list)) poses.Add(kind, list = new List<Matrix4x4>(lamps.Count));
                list.Clear();
                foreach (var lamp in lamps) list.Add(matrix * lamp);
            }
        }
        foreach (var (kind, list) in poses)
        {
            if (!batches.TryGetValue(kind, out var batch)) batches.Add(kind, batch = new RoadLightBatch(kind));
            if (kind == RoadLightBatch.Kind.RunwayFlash)
            {
                if (!GraphicsConfig.BuildingAnimations) continue;
                int index = FlashIndex(TrafficClock.Time);
                if (index < 0) continue;
                flashes.Clear();
                for (int i = index; i < list.Count; i += RunwayApproach.Stations) flashes.Add(list[i]);
                batch.Draw(camera, flashes);
            }
            else batch.Draw(camera, list);
        }
    }
}
