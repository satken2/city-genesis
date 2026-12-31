using UnityEngine;

public static class HeatMapColors
{
    // UI の indicatorScale.ts と同じく、良好度を 25% ごとに区切って色相を変える。
    private static readonly Color Red = new Color32(0xff, 0x44, 0x44, 255);
    private static readonly Color Orange = new Color32(0xff, 0x86, 0x1b, 255);
    private static readonly Color[] Standard = {
        Red, Orange, new Color32(0xff, 0xde, 0x32, 255), new Color32(0xa4, 0xea, 0x24, 255), Color.green
    };
    private static readonly Color[] RedBlue = {
        Red, Orange, new Color32(0xff, 0xf2, 0xc2, 255), new Color32(0x50, 0xd9, 0xff, 255), new Color32(0x32, 0x96, 0xff, 255)
    };

    internal static Color FromGoodness(float goodness)
    {
        var stops = GraphicsConfig.RedBlueIndicators ? RedBlue : Standard;
        if (float.IsNaN(goodness) || goodness <= 0f) return stops[0];
        if (goodness >= 1f) return stops[stops.Length - 1];
        float position = goodness * (stops.Length - 1);
        int index = (int)position;
        return Color.Lerp(stops[index], stops[index + 1], position - index);
    }
}

/// <summary>
/// Category-specific visual-mode constants.
/// VisualModeHandler stores modes separately per object type,
/// so duplicate values are acceptable.
/// </summary>
public static class VisualModePath
{
    public const int UTILIZATION = 100;   // 利用率 0〜1
    public const int SPEED = 101;         // 通過速度 0〜100 km/h。カーブや勾配を含み、交差点の減速・停車を除く。
    public const int PEDESTRIAN = 102;    // 歩行者交通量 0〜100
    public const int DURABILITY = 103;    // 耐久度 0〜1
    public const int ZONE_COLOR = 104;    // District colors for roads, using backend zone.color.
    public const int RAIL_UTILIZATION = 105; // 線路の利用率 0〜1
    public const int ACCIDENT_RISK = 106; // 事故リスク 0〜1（GET /paths/accident-risk の単位延長あたり正規化リスク）

    public static bool IsColorMode(int mode) => mode is UTILIZATION or RAIL_UTILIZATION or SPEED or PEDESTRIAN or DURABILITY or ZONE_COLOR or ACCIDENT_RISK;
}

public static class VisualModeParcel
{
    public const int LAND_PRICE = 200;      // Land price per square meter: white -> green.
    public const int FILTER_HOUSE = 201;    // Detached houses.
    public const int FILTER_APARTMENT = 202;// Apartments.
    public const int FILTER_COMMERCIAL = 203;// Commercial.
    public const int FILTER_OFFICE = 204;   // Offices.
    public const int FILTER_FACTORY = 205;  // Factories.
    public const int FILTER_OTHER = 206;    // Other.
    public const int FILTER_FARM = 207;     // Farmland.
    public const int FILTER_MINE = 208;     // Mines.
    public const int FILTER_PORT = 209;     // Ports.
    public const int ZONE_COLOR = 210;      // District colors for parcels.
    public const int NOISE = 211;           // Noise 0..1: pale yellow -> dark orange.
    public const int AIR_POLLUTION = 212;   // Air pollution 0..1: pale green-gray -> dark purple.
    public const int CRIME = 213;           // Poor public safety 0..1: pale red -> dark red.
    public const int SUNSHINE = 214;        // Poor sunshine (fraction of time in shadow) 0..1: pale yellow -> dark blue-gray.
    public const int NATURE = 215;          // Nature nearby (forests and parks) 0..1: pale green -> dark green. Higher is better, unlike the other scores.
    public const int AREA_IMAGE = 216;      // How much people like or dislike having the surroundings nearby, -1..1: red -> not filled -> good end of HeatMapColors.
}

public static class VisualModeBuilding
{
    public const int POPULATION = 300;   // Population 0..100: white -> green.
    public const int RENT = 301;         // 家賃 0〜10000
    public const int DURABILITY = 302;   // 耐久度 0〜1
    public const int SPACE_OTHER = 303;     // Other space.
    public const int SPACE_RESIDENCE = 304; // Residential space.
    public const int SPACE_RETAIL = 305;    // Retail space.
    public const int SPACE_FACTORY = 306;   // Factory space.
    public const int SPACE_OFFICE = 307;    // Office space.
    public const int SPACE_LODGING = 308;   // 宿泊
    public const int ZONE_COLOR = 309;      // District colors for buildings.

    // 宿泊は 64。フロアのビット値は表示順やモードの連番とは一致しない。
    public static int SpaceBit(int mode) => mode switch
    {
        SPACE_RESIDENCE => Constants.SPACE_RESIDENCE,
        SPACE_RETAIL => Constants.SPACE_RETAIL,
        SPACE_FACTORY => Constants.SPACE_FACTORY,
        SPACE_OFFICE => Constants.SPACE_OFFICE,
        SPACE_LODGING => Constants.SPACE_LODGING,
        SPACE_OTHER => Constants.SPACE_OTHER,
        _ => 0
    };

    public static bool IsColorMode(int mode) => mode is RENT or DURABILITY or ZONE_COLOR || SpaceBit(mode) != 0;
    internal static bool FadeForRoads(int mode) => mode == VisualMode.MODE_NORMAL && VisualModeHandler.Instance?.RoadColorsActive == true;
}

public static class VisualModeTerrain
{
    public const int TRANSPARENT = 400;  // Transparent display.
    public const int ELEVATION = 401;    // Elevation colors.
}

