using System;
using System.Collections.Generic;
using GeneratedModels;
using NetTopologySuite.Geometries;
using UnityEngine;

/// <summary>
/// 着工で整地した敷地の形。コアが地形へ書く規則の写しで、描く側が平らな地盤の上に物を置くために使う。
/// 対象は、陸地の区画に建つ、マスターの keep_terrain が立っていない建物。区画の縁のうち flush_edge_index の辺を除く辺から
/// 幅 site_strip_width の帯で元の地形へすり付け、その内側が平らな地盤になる。帯の幅と帯を取らない辺は、
/// コアが建物を作るときに決めて区画に残した値を読む。
/// </summary>
public static class SiteGrading
{
    // 一方の形がもう一方に収まっているとみなす余裕(m)。コアと別々に求めた形の誤差を吸収する。
    const double CoverTolerance = 0.05;

    /// <summary>区画の帯の幅(m)。建物を作るまでは -1。</summary>
    public static float StripWidth(ParcelSummary parcel) => parcel?.site_strip_width ?? 0f;

    /// <summary>この建物の敷地を、コアが着工で整地するか。</summary>
    public static bool Grades(BuildingSummary data, ParcelSummary parcel)
    {
        var master = Master(data);
        return master != null && master.keep_terrain != true && parcel != null && parcel.parcel_type == Constants.PARCEL_LAND;
    }

    /// <summary>
    /// 外構を置ける平らな地盤(建物の中心を原点とするXZ)。lot は同じ座標の区画の形で、戻り値は lot の頂点0→1の辺に沿う辺から始まる。
    /// 帯の内側に、そこへ収まっていない底面を足した形。敷地いっぱいの形(SHAPE_FULL)の建物は底面を足さず、帯の内側だけ。
    /// 縁まで高低差のない辺では外構を区画端まで延ばす。帯を取ると内側が残らない区画は区画全体。整地しない敷地は null。
    /// </summary>
    public static Vector2[] Flat(BuildingSummary data, ParcelSummary parcel, Vector2[] lot, Vector3 center)
        => FlatGround(data, parcel, lot, center, includeLevelEdges: true);

    static Vector2[] FlatGround(BuildingSummary data, ParcelSummary parcel, Vector2[] lot, Vector3 center, bool includeLevelEdges)
    {
        if (lot == null || lot.Length < 3 || !Grades(data, parcel)) return null;
        float width = StripWidth(parcel);
        if (width <= 0f) return lot;
        try
        {
            var factory = GeometryFactory.Default;
            float[][] outline = parcel.GetPolygonArray();
            HashSet<int> flush = FlushEdges(parcel, outline, includeLevelEdges ? center.y : null, out int count);
            var bank = new List<LineString>();
            for (int i = 0; i < count; i++)
            {
                if (flush.Contains(i)) continue;
                float[] a = outline[i], b = outline[(i + 1) % count];
                bank.Add(factory.CreateLineString(new[]
                {
                    new Coordinate(a[0] - center.x, a[1] - center.z), new Coordinate(b[0] - center.x, b[1] - center.z),
                }));
            }
            if (bank.Count == 0) return lot;
            Polygon inner = Largest(ToPolygon(factory, lot).Difference(factory.CreateMultiLineString(bank.ToArray()).Buffer(width)));
            if (inner == null) return lot;

            Polygon flat = inner;
            if (Master(data).building_shape != Constants.SHAPE_FULL && data.polygonArray != null && data.polygonArray.Length >= 3)
            {
                Polygon body = ToPolygon(factory, BuildingMeshUtils.GetFootprint(data));
                // 底面と帯の内側の一方がもう一方を覆うときは、和を取らずに覆う側の形をそのまま使う(縁の重なりで細かい頂点が増えない)。
                if (!inner.Buffer(CoverTolerance).Covers(body))
                    flat = body.Buffer(CoverTolerance).Covers(inner) ? body : Largest(inner.Union(body)) ?? inner;
            }

            Coordinate[] points = flat.ExteriorRing.Coordinates;
            var result = new Vector2[points.Length - 1];
            for (int i = 0; i < result.Length; i++) result[i] = new Vector2((float)points[i].X, (float)points[i].Y);
            // 帯を差し引いた形は縁に重複点や一直線上の点を持ち、正面の辺も切れ端に分かれる。頂点0→1の辺を正面とみなす配置のため、底面・区画と同じ整理をする。
            result = BuildingMeshUtils.SanitizeRingPolygon(result) ?? result;
            if (PolygonUtils.SignedArea(result) * PolygonUtils.SignedArea(lot) < 0f) Array.Reverse(result);
            return StartAlong(result, lot[0], lot[1]);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            return lot;
        }
    }

    /// <summary>
    /// lot(建物の中心を原点とするXZの区画の形)の辺ごとに、帯を取る辺かどうか。
    /// lot は区画の頂点を間引いた形でもよく、辺の中点が帯を取らない辺に乗っているかで決める。
    /// </summary>
    public static bool[] Banked(ParcelSummary parcel, Vector2[] lot, Vector3 center)
    {
        float[][] outline = parcel.GetPolygonArray();
        HashSet<int> flush = FlushEdges(parcel, outline, center.y, out int count);
        var banked = new bool[lot.Length];
        for (int i = 0; i < lot.Length; i++)
        {
            Vector2 middle = (lot[i] + lot[(i + 1) % lot.Length]) * 0.5f + new Vector2(center.x, center.z);
            banked[i] = true;
            foreach (int index in flush)
            {
                float[] a = outline[index], b = outline[(index + 1) % count];
                if (PolylineUtils.DistanceToSegment(middle, new Vector2(a[0], a[1]), new Vector2(b[0], b[1])) > CoverTolerance) continue;
                banked[i] = false;
                break;
            }
        }
        return banked;
    }

    /// <summary>区画の形 outline(閉じる点を除いた頂点の数が count)の辺のうち、帯を取らない辺の番号。</summary>
    static HashSet<int> FlushEdges(ParcelSummary parcel, float[][] outline, float? groundHeight, out int count)
    {
        count = outline.Length;
        if (count > 1 && outline[0][0] == outline[count - 1][0] && outline[0][1] == outline[count - 1][1]) count--;
        var flush = new HashSet<int>();
        if (parcel.flush_edge_index != null)
            foreach (float index in GeneratedModelUtils.ToFloatList(parcel.flush_edge_index)) flush.Add(Mathf.RoundToInt(index) % count);
        if (!groundHeight.HasValue) return flush;
        // 整地帯は高低差を吸収するための予約幅。着工後も地盤と同じ高さの辺は、
        // 接道の有無や建設順によらず、外構と擁壁の両方で平場に含める。
        for (int i = 0; i < count; i++)
        {
            if (flush.Contains(i)) continue;
            var a = outline[i];
            var b = outline[(i + 1) % count];
            if (LevelEdge(new Vector2(a[0], a[1]), new Vector2(b[0], b[1]), groundHeight.Value))
                flush.Add(i);
        }
        return flush;
    }

    static bool LevelEdge(Vector2 a, Vector2 b, float height)
    {
        // 整地の格子間隔で辺の途中も調べ、両端だけが同じ高さの斜面を除く。
        int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b)));
        for (int i = 0; i <= steps; i++)
        {
            Vector2 p = Vector2.Lerp(a, b, (float)i / steps);
            if (Mathf.Abs(Utils.GetGroundHeight(new Vector3(p.x, 1000f, p.y)) - height)
                > ModularBodyBuilder.GROUND_PANEL_TOLERANCE) return false;
        }
        return true;
    }

    /// <summary>ring を、線分 from→to と同じ向きでその線にいちばん近い辺から始まるように回す。</summary>
    public static Vector2[] StartAlong(Vector2[] ring, Vector2 from, Vector2 to)
    {
        Vector2 front = (to - from).normalized, normal = new Vector2(-front.y, front.x);
        int count = ring.Length, first = 0;
        float best = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            Vector2 a = ring[i], b = ring[(i + 1) % count];
            if (Vector2.Dot(b - a, front) <= 0f) continue;
            float off = Mathf.Abs(Vector2.Dot(a - from, normal)) + Mathf.Abs(Vector2.Dot(b - from, normal));
            if (off < best) { best = off; first = i; }
        }
        var rotated = new Vector2[count];
        for (int i = 0; i < count; i++) rotated[i] = ring[(first + i) % count];
        return rotated;
    }

    /// <summary>
    /// 敷地いっぱいの形で大きさの決まった既成建物を、平らな地盤へ収める縮尺(x が奥行き、z が間口。既成のモデルの向き)。
    /// 底面のうち平らな地盤から外れた幅を、間口・奥行きごとに両側から同じだけ縮める。当てはまらない建物は 1。
    /// </summary>
    public static Vector3 PrebuiltScale(BuildingSummary data, Vector2[] footprint)
    {
        var master = Master(data);
        if (footprint == null || footprint.Length != 4 || master == null || master.resizable != false
            || master.building_shape != Constants.SHAPE_FULL) return Vector3.one;
        Vector2[] lot = BuildingMeshUtils.ResolveParcelContext(data, out ParcelSummary parcel, out Vector3 center);
        if (StripWidth(parcel) <= 0f) return Vector3.one;
        // 既成建物の本体と出入口の寸法は、描画時の地形の細かさに関係なく、保存された整地範囲から決める。
        Vector2[] flat = FlatGround(data, parcel, lot, center, includeLevelEdges: false);
        if (flat == null) return Vector3.one;

        Vector2 along = footprint[1] - footprint[0], across = footprint[2] - footprint[1];
        float width = along.magnitude, depth = across.magnitude;
        if (width < 1e-3f || depth < 1e-3f) return Vector3.one;
        float lowAlong = width, highAlong = 0f, lowAcross = depth, highAcross = 0f;
        foreach (Vector2 point in flat)
        {
            float u = Mathf.Clamp(Vector2.Dot(point - footprint[0], along) / width, 0f, width);
            float v = Mathf.Clamp(Vector2.Dot(point - footprint[1], across) / depth, 0f, depth);
            lowAlong = Mathf.Min(lowAlong, u); highAlong = Mathf.Max(highAlong, u);
            lowAcross = Mathf.Min(lowAcross, v); highAcross = Mathf.Max(highAcross, v);
        }
        float fitWidth = width - 2f * Mathf.Max(lowAlong, width - highAlong);
        float fitDepth = depth - 2f * Mathf.Max(lowAcross, depth - highAcross);
        if (fitWidth <= 0f || fitDepth <= 0f) return Vector3.one;
        return new Vector3(fitDepth / depth, 1f, fitWidth / width);
    }

    static MasterDataStore.AgentMasterItem Master(BuildingSummary data) =>
        MasterDataStore.Instance != null && MasterDataStore.Instance.IsInitialized ? MasterDataStore.Instance.GetAgentMaster(data.variant) : null;

    static Polygon ToPolygon(GeometryFactory factory, Vector2[] ring)
    {
        var coordinates = new Coordinate[ring.Length + 1];
        for (int i = 0; i <= ring.Length; i++) coordinates[i] = new Coordinate(ring[i % ring.Length].x, ring[i % ring.Length].y);
        return factory.CreatePolygon(coordinates);
    }

    static Polygon Largest(Geometry geometry)
    {
        Polygon largest = null;
        for (int i = 0; i < geometry.NumGeometries; i++)
            if (geometry.GetGeometryN(i) is Polygon part && !part.IsEmpty && (largest == null || part.Area > largest.Area)) largest = part;
        return largest;
    }
}
