using System;
using GeneratedModels;
using NetTopologySuite.Geometries;
using UnityEngine;

/// <summary>
/// 着工で整地した敷地の形。コアが地形へ書く規則の写しで、描く側が平らな地盤の上に物を置くために使う。
/// 対象は、陸地の区画に建つ、マスターの keep_terrain が立っていない建物。区画の縁のうち道路側の辺を除く辺から
/// 幅 <see cref="StripWidth"/> の帯で元の地形へすり付け、その内側が平らな地盤になる。帯の幅の決め方はコアと同じ定数を使う。
/// </summary>
public static class SiteGrading
{
    /// <summary>面積 area の敷地の帯の幅(m)。</summary>
    public static float StripWidth(float area) =>
        Mathf.Max(Constants.SITE_GRADING_MIN_STRIP, Constants.SITE_GRADING_STRIP_RATIO * Mathf.Sqrt(Mathf.Max(area, 0f)));

    /// <summary>この建物の敷地を、コアが着工で整地するか。</summary>
    public static bool Grades(BuildingSummary data, ParcelSummary parcel)
    {
        var master = MasterDataStore.Instance != null && MasterDataStore.Instance.IsInitialized
            ? MasterDataStore.Instance.GetAgentMaster(data.variant) : null;
        return master != null && master.keep_terrain != true && parcel != null && parcel.parcel_type == Constants.PARCEL_LAND;
    }

    /// <summary>
    /// 敷地 site(頂点0→1の辺が道路側)の帯の内側。戻り値も道路側の辺から始まる。帯を取ると内側が残らない敷地、
    /// 形を求められなかった敷地は site をそのまま返す。
    /// </summary>
    public static Vector2[] Inner(Vector2[] site)
    {
        if (site == null || site.Length < 3) return site;
        try
        {
            var factory = GeometryFactory.Default;
            var ring = new Coordinate[site.Length + 1];
            var bank = new Coordinate[site.Length];
            for (int i = 0; i <= site.Length; i++) ring[i] = new Coordinate(site[i % site.Length].x, site[i % site.Length].y);
            for (int i = 0; i < site.Length; i++) bank[i] = ring[i + 1];
            Polygon polygon = factory.CreatePolygon(ring);
            Geometry cut = polygon.Difference(factory.CreateLineString(bank).Buffer(StripWidth((float)polygon.Area)));
            Polygon inner = null;
            for (int i = 0; i < cut.NumGeometries; i++)
                if (cut.GetGeometryN(i) is Polygon part && !part.IsEmpty && (inner == null || part.Area > inner.Area)) inner = part;
            if (inner == null) return site;

            Coordinate[] points = inner.ExteriorRing.Coordinates;
            int count = points.Length - 1;
            var result = new Vector2[count];
            for (int i = 0; i < count; i++) result[i] = new Vector2((float)points[i].X, (float)points[i].Y);
            if (PolygonUtils.SignedArea(result) * PolygonUtils.SignedArea(site) < 0f) Array.Reverse(result);

            // 道路側の辺(site の頂点0→1の線に載る辺)から始まるように回す。
            Vector2 front = (site[1] - site[0]).normalized, normal = new Vector2(-front.y, front.x);
            int first = 0;
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                Vector2 a = result[i], b = result[(i + 1) % count];
                if (Vector2.Dot(b - a, front) <= 0f) continue;
                float off = Mathf.Abs(Vector2.Dot(a - site[0], normal)) + Mathf.Abs(Vector2.Dot(b - site[0], normal));
                if (off < best) { best = off; first = i; }
            }
            var rotated = new Vector2[count];
            for (int i = 0; i < count; i++) rotated[i] = result[(first + i) % count];
            return rotated;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            return site;
        }
    }

    /// <summary>
    /// 底面が区画いっぱいで大きさの決まった既成建物を、帯の内側へ収める縮尺(x が奥行き、z が間口。既成のモデルの向き)。
    /// 当てはまらない建物は 1。
    /// </summary>
    public static Vector3 PrebuiltScale(BuildingSummary data, ParcelSummary parcel, Vector2[] footprint)
    {
        var master = MasterDataStore.Instance != null && MasterDataStore.Instance.IsInitialized
            ? MasterDataStore.Instance.GetAgentMaster(data.variant) : null;
        if (footprint == null || footprint.Length != 4 || master == null || master.resizable != false
            || master.building_shape != Constants.SHAPE_FULL || !Grades(data, parcel)) return Vector3.one;
        float width = (footprint[1] - footprint[0]).magnitude, depth = (footprint[2] - footprint[1]).magnitude;
        float strip = StripWidth(width * depth);
        if (width <= 2f * strip || depth <= 2f * strip) return Vector3.one;
        return new Vector3((depth - 2f * strip) / depth, 1f, (width - 2f * strip) / width);
    }
}
