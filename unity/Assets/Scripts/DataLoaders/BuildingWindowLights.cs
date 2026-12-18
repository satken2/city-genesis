using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// 窓の位置は建物メッシュに、エポックで変わる入居率・通電状態・前面道路の人通りは全棟共通のテクスチャに持つ。
/// 結合済みの遠景と退避中のメッシュも同じ画素を参照するので、これらの変化だけで作り直さない。
/// </summary>
internal static class BuildingWindowLights
{
    private const int Width = 1024;
    private const int Stride = 4; // R は窓の点灯率、G は入居率に依存しない施設照明の通電状態、B は壁を足元から照らす強さ。
    private const int RowBytes = Width * Stride;
    private const int SportsPark = 3008;
    private const float GroundLight = 0.25f;
    // 前面道路の歩行者の1日の通過数で、壁を足元から照らし始める値と最大になる値。住宅地の通りは照らし始めに届かない。
    private const float StreetGlowFrom = 150f;
    private const float StreetGlowFull = 900f;
    private static readonly int RatesId = Shader.PropertyToID("_BuildingWindowRates");
    private static readonly Dictionary<int, int> slots = new();
    private static byte[] rates = new byte[RowBytes];
    private static Texture2D texture;
    private static bool dirty, streetsDirty;

    // 頂点を組み立てるときだけ使う作業領域。共有メッシュやコライダーの形状は変更しない。
    private static readonly List<Vector3> vertices = new();
    private static readonly List<int> indices = new();
    private static readonly List<Vector4> windows = new();

    public static void Clear()
    {
        slots.Clear();
        if (rates.Length > RowBytes) rates = new byte[RowBytes];
        dirty = streetsDirty = false;
        if (texture != null) Object.Destroy(texture);
        texture = null;
        Shader.SetGlobalTexture(RatesId, Texture2D.blackTexture);
    }

    private static int Slot(int id, BuildingSummary fallback = null)
    {
        if (slots.TryGetValue(id, out int slot)) return slot;
        slot = slots.Count + 1;
        slots.Add(id, slot);
        if (slot * Stride >= rates.Length) System.Array.Resize(ref rates, rates.Length * 2);
        System.Array.Clear(rates, slot * Stride, Stride);
        dirty = true;
        // 超遠景は一覧の同期より先に生成される場合がある。後着のレコードも Refresh に届く。
        if (CityDataCache.Instance != null && CityDataCache.Instance.TryGetBuilding(id, out var latest))
            Refresh(latest);
        else if (fallback != null) Refresh(fallback);
        return slot;
    }

    // 共有建物は全用途の入居面積率、単独施設は直近の稼働率。未稼働・履歴なしは消灯する。
    public static void Refresh(BuildingSummary building)
    {
        if (!slots.TryGetValue(building.agent_id, out int slot)) return;
        int index = slot * Stride;
        byte power = building.has_power ? byte.MaxValue : (byte)0;
        byte rate = (byte)Mathf.RoundToInt(power * BuildingMotion.OperationRate(building));
        byte street = StreetGlow(building);
        if (rates[index] == rate && rates[index + 1] == power && rates[index + 2] == street) return;
        rates[index] = rate;
        rates[index + 1] = power;
        rates[index + 2] = street;
        dirty = true;
    }

    /// <summary>道路の交通量か区画の前面道路が変わった。照らす強さは次の Upload でまとめて計算し直す。</summary>
    public static void StreetsChanged() => streetsDirty = true;

    // 路面に落ちた街灯や店先の明かりの照り返しで、建物の受電とは関係しない。
    private static byte StreetGlow(BuildingSummary building)
    {
        var cache = CityDataCache.Instance;
        if (cache == null || !cache.TryGetParcel(building.parcel_id, out var parcel)
            || !cache.TryGetPath(parcel.front_path_id, out var street)) return 0;
        return (byte)Mathf.RoundToInt(byte.MaxValue * Mathf.InverseLerp(StreetGlowFrom, StreetGlowFull, PedestrianManager.Traffic(street)));
    }

    public static void Upload()
    {
        if (streetsDirty)
        {
            streetsDirty = false;
            var cache = CityDataCache.Instance;
            if (cache != null)
                foreach (var pair in slots)
                {
                    if (!cache.TryGetBuilding(pair.Key, out var building)) continue;
                    int index = pair.Value * Stride + 2;
                    byte street = StreetGlow(building);
                    if (rates[index] == street) continue;
                    rates[index] = street;
                    dirty = true;
                }
        }
        if (!dirty) return;
        if (texture == null || texture.height != rates.Length / RowBytes)
        {
            if (texture != null) Object.Destroy(texture);
            texture = new Texture2D(Width, rates.Length / RowBytes, TextureFormat.RGBA32, false, true)
                { name = "Window occupancy", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            Shader.SetGlobalTexture(RatesId, texture);
        }
        texture.SetPixelData(rates, 0);
        texture.Apply(false, false);
        dirty = false;
    }

    // DepthOffsetLit の窓パターン。負の値は窓枠を省略した遠景で、壁に開口部の模様も描く。
    private static int Pattern(int? type) => type switch
    {
        Constants.BUILDING_APARTMENT or Constants.BUILDING_HOUSE => 1,
        Constants.BUILDING_OFFICE => 2,
        Constants.BUILDING_RETAIL => 3,
        _ => 4,
    };

    // 屋上設備は設置基準の高さに含めない。風車や観覧車などの単層の設備も対象外。
    internal static float? BeaconRoofHeight(BuildingSummary building) =>
        building.status == Constants.STATUS_ACTIVE && building.floors is > 1
            ? building.floors.Value * BuildingMeshUtils.GetFloorHeight(building)
            : null;

    public static void Prepare(BuildingMeshResult result, BuildingSummary building, bool far)
    {
        Mesh mesh = result?.Mesh;
        if (mesh == null || mesh.vertexCount == 0 || building.status != Constants.STATUS_ACTIVE) return;
        int pattern = Pattern(building.bd_type);
        bool glass = false;
        if (result.Materials != null)
            foreach (var material in result.Materials)
                if (NightLights.IsWindow(material)) { glass = true; break; }
        bool stadium = building.variant == Constants.VARIANT_STADIUM;
        bool parkGround = far && building.variant == SportsPark;
        bool hasWindows = glass || (far && pattern != 4);
        bool surfaceLights = hasWindows || stadium || parkGround;
        float? roofHeight = BeaconRoofHeight(building);
        bool beacons = roofHeight >= CityInfoStore.ObstructionLightHeight;
        if (!surfaceLights && !beacons) return;
        mesh.GetVertices(vertices);
        if (beacons) AddRooftopBeacons(result, building, roofHeight.Value);
        if (!surfaceLights) return;

        float floorHeight = BuildingMeshUtils.GetFloorHeight(building);
        int slot = Slot(building.agent_id, building);
        windows.Clear();
        for (int i = 0; i < vertices.Count; i++) windows.Add(default);
        // ガラス以外の壁は窓パターン 0 とし、窓を灯さず足元からの照り返しだけを受ける。
        // 境界で頂点を共有する窓ガラスの値が残るよう、窓は2周目に書く。
        for (int pass = 0; pass < 2; pass++)
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                var material = result.Materials != null && sub < result.Materials.Length ? result.Materials[sub] : null;
                bool window = hasWindows && (!glass || NightLights.IsWindow(material));
                if (window != (pass == 1)) continue;
                if (hasWindows)
                {
                    mesh.GetTriangles(indices, sub);
                    for (int i = 0; i < indices.Count; i += 3)
                        SetFace(vertices, windows, indices[i], indices[i+1], indices[i+2], slot,
                            window ? pattern : 0, floorHeight, !window || !glass);
                }
                if (window) continue;
                if (stadium) LightStadium(result, sub, material?.name, slot);
                if (parkGround && material?.name == "BD_GRASS") LightSurface(mesh, sub, slot, GroundLight);
            }
        mesh.SetUVs(4, windows);
    }

    /// <summary>
    /// 部品モデルの子の Empty `lamp_*` を敷地の街灯の光源として置く。部品の原点の高さを地面とみなし、真下へ光を落とす。
    /// place は部品の頂点に掛ける配置で、表示中の建物を組み立てるとき(<see cref="InstancedPartRenderer.Sink"/> がある間)だけ集める。
    /// </summary>
    internal static void CollectLamps(GameObject prefab, Matrix4x4 place)
    {
        var sink = InstancedPartRenderer.Sink;
        if (sink == null || prefab == null) return;
        Transform frame = prefab.transform;
        foreach (Transform node in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (!node.name.StartsWith("lamp_", System.StringComparison.Ordinal) || node.GetComponent<MeshFilter>() != null) continue;
            Vector3 local = frame.InverseTransformPoint(node.position);
            Vector3 foot = place.MultiplyPoint3x4(new Vector3(local.x, 0f, local.z));
            float height = place.MultiplyPoint3x4(local).y - foot.y;
            if (height <= .1f) continue;
            sink.Add(new InstancedPartRenderer.Instance
            {
                lamp = RoadLightBatch.Kind.SiteLamp,
                local = RoadLightBatch.LampPose(RoadLightBatch.Kind.SiteLamp, foot, height),
            });
        }
    }

    // 実際に組み上がった屋上を四方の斜めから見て最も外側の頂点を選ぶ。
    // 屋上設備で高さが増しても、凹形の建物や上層の後退部分でも、灯りを空中に置かない。
    private static void AddRooftopBeacons(BuildingMeshResult result, BuildingSummary building, float roofHeight)
    {
        var outline = building.polygonArray;
        Vector2 axis = Vector2.right;
        if (outline is { Length: >= 2 })
        {
            var edge = new Vector2(outline[1][0] - outline[0][0], outline[1][1] - outline[0][1]);
            if (edge.sqrMagnitude > .01f) axis = edge.normalized;
        }
        Vector2 side = new(-axis.y, axis.x);
        System.Span<Vector3> corners = stackalloc Vector3[4];
        System.Span<float> scores = stackalloc float[4];
        scores.Fill(float.NegativeInfinity);
        foreach (var p in vertices)
        {
            if (p.y < roofHeight - .05f) continue;
            var point = new Vector2(p.x, p.z);
            float u = Vector2.Dot(point, axis), v = Vector2.Dot(point, side);
            for (int i = 0; i < 4; i++)
            {
                float score = ((i & 1) == 0 ? u : -u) + ((i & 2) == 0 ? v : -v);
                if (score < scores[i] || (score == scores[i] && p.y <= corners[i].y)) continue;
                scores[i] = score;
                corners[i] = p;
            }
        }
        for (int i = 0; i < 4; i++)
        {
            if (float.IsNegativeInfinity(scores[i])) continue;
            bool close = false;
            for (int j = 0; j < i; j++)
                if ((corners[i] - corners[j]).sqrMagnitude < 16f) close = true;
            if (close) continue;
            result.Scatter ??= new();
            result.Scatter.Add(new InstancedPartRenderer.Instance
            {
                lamp = RoadLightBatch.Kind.Rooftop,
                local = Matrix4x4.Translate(corners[i] + Vector3.up * .2f),
            });
        }
    }

    // 面照明は UV4.z の負の値で強さを、w で通電状態の参照先を持つ。芝や白線の材質は共有できる。
    public static void LightSportsGround(Mesh mesh, BuildingSummary building)
    {
        int slot = Slot(building.agent_id, building);
        windows.Clear();
        var light = new Vector4(0, 0, -GroundLight, slot);
        for (int i = 0; i < mesh.vertexCount; i++) windows.Add(light);
        mesh.SetUVs(4, windows);
    }

    private static void LightSurface(Mesh mesh, int sub, int slot, float strength, float radius = float.PositiveInfinity)
    {
        mesh.GetTriangles(indices, sub);
        var light = new Vector4(0, 0, -strength, slot);
        foreach (int i in indices)
        {
            Vector3 p = vertices[i];
            if (p.x * p.x + p.z * p.z < radius * radius) windows[i] = light;
        }
    }

    // 投光器の光は場内だけに届く。中心からの距離で分けると建物の回転に依存しない。
    private static void LightStadium(BuildingMeshResult result, int sub, string material, int slot)
    {
        const float innerRadius = 110f; // 芝の四隅 (94m, 54m) と屋根内縁まで。
        Mesh mesh = result.Mesh;
        switch (material)
        {
            case "BD_GRASS":
            case "MAT_SPORT_TURF":
            case "BD_WHITE_WALL":
                LightSurface(mesh, sub, slot, 1.75f, innerRadius);
                break;
            case "BD_RED":
            case "MAT_TRACK_RED":
            case "BD_GREY":
                LightSurface(mesh, sub, slot, .72f);
                break;
            case "BD_CONCRETE":
                LightSurface(mesh, sub, slot, .45f, innerRadius);
                break;
            case "BD_DARK_METAL":
                // 屋根の開口部を囲む帯の各四角形から上辺を一度だけ取り、内側に投光器を並べる。
                mesh.GetTriangles(indices, sub);
                for (int i = 0; i < indices.Count; i += 3)
                {
                    Vector3 a = vertices[indices[i]], b = vertices[indices[i + 1]], c = vertices[indices[i + 2]];
                    if (a.y < c.y) (a, c) = (c, a);
                    if (b.y < c.y) (b, c) = (c, b);
                    if (Mathf.Abs(a.y - b.y) > .01f || c.y >= a.y - .01f || c.y < mesh.bounds.max.y * .8f) continue;
                    if (a.x * a.x + a.z * a.z > innerRadius * innerRadius) continue;
                    int count = Mathf.Max(1, Mathf.RoundToInt(Vector3.Distance(a, b) / 4f));
                    result.Scatter ??= new();
                    for (int j = 0; j < count; j++)
                    {
                        Vector3 pos = Vector3.Lerp(a, b, (j + .5f) / count);
                        pos.y = (a.y + c.y) * .5f;
                        pos -= new Vector3(pos.x, 0, pos.z).normalized * .45f;
                        result.Scatter.Add(new InstancedPartRenderer.Instance {
                            lamp = RoadLightBatch.Kind.Stadium, local = Matrix4x4.Translate(pos)
                        });
                    }
                }
                break;
        }
    }

    // 超遠景はセル内の建物を初めから一枚にまとめる。屋根・底面には窓を付けない。
    public static void AppendOverview(int id, int? type, int status, Vector3 center, float floorHeight,
        List<Vector3> points, List<int> triangles, int firstTriangle, List<Vector4> data)
    {
        while (data.Count < points.Count) data.Add(default);
        if (status != Constants.STATUS_ACTIVE) return;
        int pattern = Pattern(type);
        if (pattern == 4) return;
        int slot = Slot(id);
        for (int i = firstTriangle; i < triangles.Count; i += 3)
            SetFace(points, data, triangles[i], triangles[i+1], triangles[i+2], slot, pattern, floorHeight, true, center);
    }

    private static void SetFace(List<Vector3> points, List<Vector4> data, int a, int b, int c,
        int slot, int pattern, float floorHeight, bool wall, Vector3 origin = default)
    {
        Vector3 p = points[a] - origin, q = points[b] - origin, r = points[c] - origin;
        Vector3 normal = Vector3.Cross(q - p, r - p).normalized;
        if (Mathf.Abs(normal.y) > 0.3f || normal == Vector3.zero) return;
        Vector3 along = new Vector3(normal.z, 0f, -normal.x);
        float u = Vector3.Dot(along, p), v = Vector3.Dot(along, q), w = Vector3.Dot(along, r);
        float left = Mathf.Min(u, Mathf.Min(v, w)), right = Mathf.Max(u, Mathf.Max(v, w));
        float bottom = Mathf.Min(p.y, Mathf.Min(q.y, r.y)), top = Mathf.Max(p.y, Mathf.Max(q.y, r.y));
        // 単窓は対角線で分かれた両三角形を同じ室内として扱う。連続窓と遠景は面内を区切る。
        bool grid = wall || top - bottom > floorHeight * 1.15f;
        bool strip = grid || right - left > 6.5f;
        float floor = Mathf.Floor((bottom + top) * 0.5f / floorHeight);
        // バルコニーの腰壁には窓と同じガラスを使う外観がある。床付近だけを覆う板は発光させない。
        if (!strip && top < (floor + 0.49f) * floorHeight) return;
        // 住宅の連続ガラスにも住戸の間隔を残す。
        bool drawFrames = grid || (strip && pattern == 1);
        float side = Mathf.Round(normal.x * 13f + normal.z * 7f) * 144f;
        Vector4 Window(float x, float y) => new Vector4(
            (strip ? x : (left + right) * 0.5f) + side,
            grid ? y / floorHeight : floor + Mathf.Lerp(0.05f, 0.95f, Mathf.InverseLerp(bottom, top, y)),
            slot, drawFrames ? -pattern : pattern);
        data[a] = Window(u, p.y);
        data[b] = Window(v, q.y);
        data[c] = Window(w, r.y);
    }
}
