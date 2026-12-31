using UnityEngine;

/// <summary>
/// Render detail for one object (one building or path).
/// Determined by camera appearance independently of per-cell data tiers (<see cref="LodTier"/>).
/// Data tiers determine which terrain data is held and whether geometry follows terrain; render LOD determines drawing detail.
/// Mixing them would generate close-up meshes even for buildings in Near cells up to 1,100m away.
/// </summary>
public enum DrawLod
{
    /// <summary>Do not render. Used for props beyond a camera distance; not used for paths/buildings, which retain skyline and bands at distance.</summary>
    Hidden = 0,
    /// <summary>Far: stretch one distant model to the building outline or repeat along the path. Use a box/plane if unavailable.</summary>
    Far = 1,
    /// <summary>Normal: assemble using unsuffixed parts. This is the production baseline and must establish the streetscape.</summary>
    Normal = 2,
    /// <summary>Close: assemble with `{part name}_close` where available; otherwise use Normal parts.</summary>
    Close = 3,
}

/// <summary>画面占有率と実距離のしきい値は、それぞれ昇格と降格に差を設ける。</summary>
public static class DrawLodConfig
{
    public const float CLOSE_ENTER_RATIO = 0.25f;
    public const float CLOSE_EXIT_RATIO = 0.18f;
    public static float NormalEnterDistance => 450f * GraphicsConfig.FarDistanceScale;
    public static float NormalExitDistance => 550f * GraphicsConfig.FarDistanceScale;
    public const float BUILDING_NORMAL_ENTER_RATIO = 0.045f; // 建物を通常にする画面占有率。戸建てでは約360mに当たる。
    public const float BUILDING_NORMAL_EXIT_RATIO = 0.03f;

    /// <summary>
    /// Actual camera distance (m) beyond which props become Hidden. Use actual distance rather than projected ratio
    /// to exclude entire distant forests within the resident range (up to beyond ±2km) without adding low-poly models.
    /// Use actual distance for orthographic views too (hide more as the top-down camera rises). Separate entry/exit thresholds prevent flicker.
    /// </summary>
    public static float PropHiddenEnterDistance => 1500f * GraphicsConfig.PropDistanceScale;
    public static float PropHiddenExitDistance => 1350f * GraphicsConfig.PropDistanceScale;

    /// <summary>Tolerance when comparing clipping ranges in compatibility calls.</summary>
    public const float PATH_DETAIL_RANGE_REBUILD_TOLERANCE = 0.1f;

    /// <summary>Render LOD reevaluation interval (frames). Avoid scanning every object each frame.</summary>
    public const int REEVALUATE_INTERVAL_FRAMES = 12;
    /// <summary>Reevaluate only after the camera moves at least this distance (m).</summary>
    public const float REEVALUATE_CAMERA_MOVE_DISTANCE = 4f;

    /// <summary>Number of buildings rendered Close: the nearest to the camera among those meeting the close-up condition.</summary>
    public const int MAX_CLOSE_BUILDINGS = 5;
    /// <summary>Number of paths rendered Close: the nearest to the camera among those meeting the close-up condition.</summary>
    public const int MAX_CLOSE_PATHS = 5;
}

/// <summary>
/// Render LOD evaluator. The caller obtains camera information once and passes it in
/// (avoids resolving Camera.main thousands of times per evaluation pass).
/// </summary>
public static class DrawLodEvaluator
{
    /// <summary>Tangent of half the camera's vertical FOV. Used in the projected ratio denominator.</summary>
    public static float GetTanHalfFov(Camera cam)
    {
        if (cam == null) return Mathf.Tan(30f * Mathf.Deg2Rad);
        if (cam.orthographic)
        {
            // Orthographic size is distance-independent, so treat orthographic size as half-height at unit distance.
            return Mathf.Max(0.01f, cam.orthographicSize);
        }
        return Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
    }

    /// <summary>Calculate projected ratio from bounding sphere radius and distance.</summary>
    public static float ProjectedRatio(float radius, float distance, float tanHalfFov)
    {
        float d = Mathf.Max(1f, distance);
        return radius / (d * tanHalfFov);
    }

    // 静止を待つのは昇格時だけ。視点の微調整で表示中の接写を作り直さない。
    internal static bool CanUseClose(DrawLod current) =>
        GraphicsConfig.CloseModels && GraphicsConfig.DetailModels && (current == DrawLod.Close || LodCamera.Settled);

    /// <summary>
    /// 接写は画面での大きさだけで選ぶ。正射影でも通常モデルの範囲には実距離を使う。
    /// 高速移動時の制限は新規生成に適用し、表示済みの都市の一括差し替えは行わない。
    /// </summary>
    public static DrawLod EvaluateBySize(float radius, float distance, float tanHalfFov, DrawLod current, bool allowClose, bool orthographic = false)
    {
        if (LodCamera.Fast) return DrawLod.Far;
        if (allowClose && CanUseClose(current))
        {
            float ratio = ProjectedRatio(radius, orthographic ? 1f : distance, tanHalfFov);
            if (ratio >= (current == DrawLod.Close ? DrawLodConfig.CLOSE_EXIT_RATIO : DrawLodConfig.CLOSE_ENTER_RATIO))
                return DrawLod.Close;
        }

        float range = current >= DrawLod.Normal ? DrawLodConfig.NormalExitDistance : DrawLodConfig.NormalEnterDistance;
        return distance <= range ? DrawLod.Normal : DrawLod.Far;
    }

    /// <summary>
    /// 建物は通常モデルの距離の内側でも、画面に小さく映るうちは遠景にする。
    /// 低い建物が密集する住宅地で、見分けのつかない細部を大量に組み立てないため。
    /// </summary>
    public static DrawLod EvaluateBuilding(float radius, float distance, float tanHalfFov, DrawLod current, bool allowClose, bool orthographic)
    {
        DrawLod lod = EvaluateBySize(radius, distance, tanHalfFov, current, allowClose, orthographic);
        if (lod != DrawLod.Normal) return lod;
        float ratio = ProjectedRatio(radius, orthographic ? 1f : distance, tanHalfFov) * GraphicsConfig.FarDistanceScale;
        return ratio >= (current >= DrawLod.Normal ? DrawLodConfig.BUILDING_NORMAL_EXIT_RATIO : DrawLodConfig.BUILDING_NORMAL_ENTER_RATIO)
            ? DrawLod.Normal : DrawLod.Far;
    }

    // 長さにかかわらず、道路の断面が画面に占める幅で接写を判定する。
    public static DrawLod EvaluatePath(float width, float distance, DrawLod current, bool allowClose) =>
        EvaluateBySize(width * .5f, distance, LodCamera.Projection, current, allowClose, LodCamera.Orthographic);

    /// <summary>
    /// 詳細モデルを無効にしたとき、見た目に使うLODの上限を遠景にする。選択判定を持つ物体では描画形状の選択にだけ使う。
    /// </summary>
    public static DrawLod LimitDetail(DrawLod lod) => GraphicsConfig.DetailModels || lod <= DrawLod.Far ? lod : DrawLod.Far;

    /// <summary>
    /// Whether to hide a prop based on distance. If current is Hidden, keep it hidden until below the exit distance (the nearer threshold).
    /// Evaluate before per-object projected LOD (<see cref="EvaluateBySize"/>); if true, skip projected LOD evaluation.
    /// </summary>
    public static bool PropHiddenByDistance(float distance, DrawLod current)
    {
        return current == DrawLod.Hidden
            ? distance >= DrawLodConfig.PropHiddenExitDistance
            : distance >= DrawLodConfig.PropHiddenEnterDistance;
    }

    /// <summary>
    /// Whether fewer than limit other candidates in ranking (ascending by distance, then ID) are nearer than this object.
    /// The object's own entry is skipped, so objects not yet ranked are compared the same way.
    /// </summary>
    public static bool IsAmongNearest(System.Collections.Generic.List<(float distance, int id)> ranking, int id, float distance, int limit)
    {
        int nearer = 0;
        foreach (var (otherDistance, otherId) in ranking)
        {
            if (otherDistance > distance || (otherDistance == distance && otherId > id)) break;
            if (otherId != id && ++nearer >= limit) return false;
        }
        return true;
    }

    /// <summary>Nearest 3D camera distance to an XZ point sequence. Find the nearest point on each segment.</summary>
    public static float MinDistanceToPolyline(System.Collections.Generic.IList<Vector3> points, Vector3 camPos)
    {
        if (points == null || points.Count == 0) return float.MaxValue;
        if (points.Count == 1) return Vector3.Distance(points[0], camPos);
        float best = float.MaxValue;
        for (int i = 0; i < points.Count - 1; i++)
        {
            Vector3 a = points[i];
            Vector3 b = points[i + 1];
            float d = Vector3.Distance(PolylineUtils.ClosestPointOnSegment(camPos, a, b), camPos);
            if (d < best) best = d;
        }
        return best;
    }
}

/// <summary>
/// Store the generated object's render LOD and, for paths, the section rendered in detail.
/// Used to regenerate only differences during reevaluation. Like <see cref="ObjectIdInfo"/>,
/// read this component instead of parsing GameObject names.
/// </summary>
public class DrawLodInfo : MonoBehaviour
{
    public DrawLod drawLod = DrawLod.Normal;
    /// <summary>Detailed path section (spline fraction). 0–1 for full length. Unused by buildings.</summary>
    public float detailFrom = 0f;
    public float detailTo = 1f;
    /// <summary>選択用のオブジェクトを保ったまま、遠景相当の形状で描いたか。</summary>
    public bool farShape;

    public bool HasPartialDetailRange => detailFrom > 0.0001f || detailTo < 0.9999f;

    public static DrawLod GetDrawLod(GameObject go, DrawLod fallback)
    {
        if (go == null) return fallback;
        var info = go.GetComponent<DrawLodInfo>();
        return info != null ? info.drawLod : fallback;
    }

    public static DrawLodInfo Ensure(GameObject go)
    {
        var info = go.GetComponent<DrawLodInfo>();
        if (info == null) info = go.AddComponent<DrawLodInfo>();
        return info;
    }
}
