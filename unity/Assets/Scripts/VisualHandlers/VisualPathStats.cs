using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>道路本体と交差点の各入口で、同じパスの値を同じ色にする。</summary>
public class VisualPathStats : MonoBehaviour
{
    private static readonly string PedestrianKey = Constants.VEHICLE_PEDESTRIAN.ToString();
    private PathSummary path;
    private PathManager paths;
    private (int id, Vector4 edge)[] entrances;
    internal bool IsIntersection => entrances != null;

    public void InitFrom(PathSummary data) => path = data;

    // 道路の片側拡幅や曲線にも合わせるため、実際に路面を切った線分を交差点のローカル座標で保持する。
    internal void InitIntersection(PathManager manager, Dictionary<int, PathEndSection> sections)
    {
        paths = manager;
        entrances = new (int, Vector4)[sections.Count];
        Vector2 origin = IntersectionPolygonUtil.XZ(transform.position);
        int index = 0;
        foreach (var pair in sections)
        {
            var section = pair.Value;
            Vector2 half = section.Left * (section.Width * .5f);
            Vector2 start = section.Center - origin - half;
            entrances[index++] = (pair.Key, new Vector4(start.x, start.y, 2f * half.x, 2f * half.y));
        }
    }

    internal static Color? ColorFor(PathSummary data, int mode)
    {
        if (data == null) return null;
        bool rail = TrackIntersectionMeshGenerator.IsTrackType(data.path_type);
        if (!rail && !InfraNetworkUtil.IsRoadType(data.path_type)) return null;

        switch (mode)
        {
            // 道路と線路の利用率は各経路の容量を基準に計算済み。選択した種別だけを強調する。
            case VisualModePath.UTILIZATION when !rail:
            case VisualModePath.RAIL_UTILIZATION when rail:
                return HeatMapColors.FromGoodness(1f - data.utilization);
            case VisualModePath.SPEED:
                return HeatMapColors.FromGoodness(data.base_speed / 100f);
            case VisualModePath.PEDESTRIAN when !rail:
                float walkers = data.path_traffic != null && data.path_traffic.TryGetValue(PedestrianKey, out float n) ? n : 0f;
                return HeatMapColors.FromGoodness(1f - walkers / 100f);
            case VisualModePath.DURABILITY:
                return HeatMapColors.FromGoodness(data.durability);
            case VisualModePath.ACCIDENT_RISK when data.path_type is Constants.PATH_STREET or Constants.PATH_MOTORWAY:
                return AccidentRiskOverlay.TryGetRisk(data.path_id, out float risk)
                    ? HeatMapColors.FromGoodness(1f - risk)
                    : (Color?)null;
            case VisualModePath.ZONE_COLOR when data.zone_id > 0 && ZoneManager.Instance != null:
                return ZoneManager.Instance.GetZoneColor(data.zone_id);
            default:
                return null;
        }
    }

    // SetVectorArray は値をコピーする。交差点ごとの作業配列は残さない。
    private static readonly Vector4[] edges = new Vector4[PathManager.MAX_INTERSECTION_CONNECTED_PATHS];
    private static readonly Vector4[] colors = new Vector4[PathManager.MAX_INTERSECTION_CONNECTED_PATHS];

    internal bool SetColors(MaterialPropertyBlock block, int mode)
    {
        if (!IsIntersection)
        {
            Color? color = ColorFor(path, mode);
            if (!color.HasValue) return false;
            block.SetColor("_BaseColor", color.Value);
            return true;
        }

        int count = 0;
        foreach (var (id, edge) in entrances)
        {
            var data = paths.GetPathData(id);
            if (data == null || data.status != Constants.STATUS_ACTIVE || ObjectVisibilityFilter.IsHidden(InputObjectType.PATH, id)) continue;
            Color? color = ColorFor(data, mode);
            if (!color.HasValue) continue;
            edges[count] = edge;
            // SetVectorArray には SetColor の色空間変換がない。
            colors[count] = QualitySettings.activeColorSpace == ColorSpace.Linear ? color.Value.linear : color.Value;
            count++;
        }
        if (count == 0) return false;
        block.SetFloat("_EntranceCount", count);
        block.SetVectorArray("_EntranceEdges", edges);
        block.SetVectorArray("_EntranceColors", colors);
        return true;
    }
}
