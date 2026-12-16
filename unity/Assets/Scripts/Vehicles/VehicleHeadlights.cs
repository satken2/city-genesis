using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 走行車の配置と同時に左右一対の前照灯を登録する。駐車用のモデルや共有材質には触れない。
/// 停止・退場時には末尾の一台を空きに移し、描画時には点灯中の行列をそのまま渡す。
/// </summary>
internal sealed class VehicleHeadlights : System.IDisposable
{
    private sealed class Pair
    {
        public Matrix4x4 local;
        public int index = -1;
    }

    private readonly RoadLightBatch batch = new(RoadLightBatch.Kind.Headlights);
    private readonly Dictionary<GameObject, Pair> pairs = new();
    private readonly List<Pair> moving = new();
    private readonly List<Matrix4x4> poses = new();

    // 通常モデルは最初の子。接写では後部の補助灯にも同じ材質を使い、遠景では灯具を省略する。
    private static Matrix4x4 Locate(Transform root)
    {
        if (root.childCount == 0) return default;
        foreach (var filter in root.GetChild(0).GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null || !filter.TryGetComponent<Renderer>(out var renderer)) continue;
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < mesh.subMeshCount && i < materials.Length; i++)
            {
                if (materials[i] == null || materials[i].name != "PROP_Headlight") continue;
                var local = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                Bounds lens = Utils.TransformBounds(mesh.GetSubMesh(i).bounds, local);
                if (lens.max.z <= 0 || lens.extents.x <= 0) continue;
                // 両灯を含む外接箱からレンズの中心寄りに置き、車体を伸縮したバスでも前端に合わせる。
                var center = new Vector3(lens.center.x, lens.center.y, lens.max.z);
                return Matrix4x4.TRS(center, Quaternion.identity, new Vector3(lens.extents.x * .80f, 1f, 1f));
            }
        }
        return default;
    }

    public void Place(GameObject car, bool driving)
    {
        if (!driving || car.transform.localScale.x <= .01f) { Stop(car); return; }
        if (!pairs.TryGetValue(car, out var pair))
        {
            pair = new Pair { local = Locate(car.transform) };
            pairs.Add(car, pair);
        }
        if (pair.local.m00 <= 0f) return;
        if (pair.index < 0)
        {
            pair.index = poses.Count;
            moving.Add(pair);
            poses.Add(default);
        }
        poses[pair.index] = car.transform.localToWorldMatrix * pair.local;
    }

    public void Stop(GameObject car)
    {
        if (!pairs.TryGetValue(car, out var pair) || pair.index < 0) return;
        int i = pair.index, last = moving.Count - 1;
        moving[i] = moving[last];
        moving[i].index = i;
        poses[i] = poses[last];
        moving.RemoveAt(last);
        poses.RemoveAt(last);
        pair.index = -1;
    }

    public void Draw()
    {
        if (poses.Count > 0 && NightLights.Level > 0f) batch.Draw(Camera.main, poses);
    }

    public void Clear()
    {
        poses.Clear();
        moving.Clear();
        pairs.Clear();
    }

    public void Dispose()
    {
        Clear();
        batch.Dispose();
    }
}
