using GeneratedModels;
using UnityEngine;

/// <summary>
/// 次の注文量と消費後の在庫は参照せず、直近の獲得実績を一人一日あたりに換算する。
/// 以下の段階は室内の描き分けだけに使い、家電などの累積所有数を表さない。
/// </summary>
internal readonly struct HouseholdRoomFurnishing
{
    public readonly bool Power;
    public readonly string Plant;
    public readonly string Television;
    public readonly int Food;
    public readonly bool Snacks;
    public readonly int Drinks;
    public readonly int Shirts;
    public readonly int Coats;

    public HouseholdRoomFurnishing(AgentData household, int days)
    {
        int people = Mathf.Max(1, household.members?.Count ?? 0);
        float Daily(int product)
        {
            var amounts = household.received_amount;
            if (amounts == null || !amounts.TryGetValue(product.ToString(), out float total) || !(total > 0f)) return 0;
            return total / (people * Mathf.Max(1, days));
        }

        Power = Daily(Constants.PRODUCT_ELECTRICITY) > 0;
        float water = Daily(Constants.PRODUCT_WATER_SUPPLY);
        Plant = water <= 0 ? "dry" : water <= 10f ? "wilted" : "green";
        float appliances = Daily(Constants.PRODUCT_HOME_APPLIANCES_RETAIL);
        Television = appliances <= 0 ? null : appliances < .003f ? "tv_small" : "tv_large";
        float food = Daily(Constants.PRODUCT_FOOD_RETAIL);
        Food = food <= 0f ? 0 : food < .6f ? 1 : food < 1.2f ? 2 : 3;
        Snacks = Daily(Constants.PRODUCT_PROCESSED_FOOD) > 0;
        float drinks = Daily(Constants.PRODUCT_ALCOHOL_RETAIL);
        Drinks = drinks <= 0 ? 0 : drinks < .15f ? 1 : 2;

        // 普段着は左から、高級衣料は右から増やす。片方の増減で他方の場所は動かさない。
        int Garments(float amount, int limit) => amount > 0 ? Mathf.Clamp(Mathf.RoundToInt(amount * 20), 1, limit) : 0;
        Shirts = Garments(Daily(Constants.PRODUCT_CLOTHING_RETAIL), 6);
        Coats = Garments(Daily(Constants.PRODUCT_LUXURY_CLOTHING), 2);
    }
}
