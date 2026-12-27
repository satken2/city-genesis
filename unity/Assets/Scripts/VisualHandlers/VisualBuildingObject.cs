using UnityEngine;

/// <summary>詳細表示の統計と遠景の建物サマリーから、同じ基準で色分けする。</summary>
public class VisualBuildingObject : MonoBehaviour
{
    private VisualBuildingStats stats;

    internal Material GetOverlayMaterial(int mode)
    {
        if (stats == null) stats = GetComponent<VisualBuildingStats>();
        if (stats == null) return null;
        return MaterialFor(mode, stats.rent, stats.durability, stats.zone_id, stats.spaceTypes);
    }

    internal static Material MaterialFor(int mode, float rent, float durability, int zoneId, int spaceTypes)
    {
        int space = VisualModeBuilding.SpaceBit(mode);
        if (space != 0 && (spaceTypes & space) == 0) return VisualModeObject.BuildingFadeMaterial;
        Color? color = mode switch
        {
            VisualModeBuilding.RENT => HeatMapColors.FromGoodness(1f - rent / 10000f),
            VisualModeBuilding.DURABILITY => HeatMapColors.FromGoodness(durability),
            VisualModeBuilding.ZONE_COLOR when zoneId > 0 && ZoneManager.Instance != null => ZoneManager.Instance.GetZoneColor(zoneId),
            _ when space != 0 => LocalConstants.SPACE_TYPE_COLOR_MAP[space],
            _ => null
        };
        return color.HasValue ? VisualModeHandler.Instance?.BuildingHeatMaterial(color.Value) : null;
    }
}
