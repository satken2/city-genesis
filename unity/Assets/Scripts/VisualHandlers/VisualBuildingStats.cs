using GeneratedModels;
using UnityEngine;

/// <summary>
/// 詳細表示の建物を色分けするための統計。
/// </summary>
public class VisualBuildingStats : MonoBehaviour
{
    public float rent;       // 0..10000
    public float durability; // 0..1
    // District ID used in district-color mode; 0 means unassigned.
    public int zone_id;

    /// <summary>
    /// 建物に含まれる用途のビットマスク。SPACE_* 定数はそのままビット値として使う。
    /// </summary>
    public int spaceTypes;

    public void InitFrom(BuildingSummary data)
    {
        rent = data.rent.HasValue ? data.rent.Value : 0f;
        durability = data.durability ?? 0f;
        spaceTypes = data.space_types;
        zone_id = data.zone_id;
    }
}
