using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// 窓や外壁、敷地の柵の位置は各メッシュに、形状の版を進めずに変わる棟ごとの値(入居率・通電・傷み・治安)は全棟共通のテクスチャに持つ。
/// 結合済みの遠景と退避中のメッシュも同じ画素を参照するので、これらの変化だけで作り直さない。
/// 値と UV4 の並びは Assets/Shaders/BuildingWear.hlsl の冒頭に定める。
/// </summary>
internal static class BuildingWindowLights
{
    private const int Width = 1024;
    private const int Stride = 4; // R 窓の点灯率、G 入居率に依存しない施設照明の通電状態、B 外壁の傷み、A 落書きの多さ。
    private const int RowBytes = Width * Stride;
    private const int SportsPark = 3008;
    private const float GroundLight = 0.25f;
    private const float FenceCode = -0.2f, WallCode = 0f, RoofCode = 0.2f, GroundCode = 0.4f, ShutterCode = 6f; // UV4.w の用途の番号。
    private const float RoofMinHeight = 2f;   // これより低い上向きの面は敷地の地面とみなし、傷みを描かない(m)。
    private const float NewDurability = 0.8f, WornDurability = 0.3f; // 傷みが見え始める耐久度と、最も傷んで見える耐久度。
    private static readonly int StatesId = Shader.PropertyToID("_BuildingStates");
    private static readonly int GraffitiId = Shader.PropertyToID("_GraffitiAtlas");
    private static readonly Dictionary<int, int> slots = new();
    private static byte[] rates = new byte[RowBytes];
    private static Texture2D texture;
    private static bool dirty;

    // 頂点を組み立てるときだけ使う作業領域。共有メッシュやコライダーの形状は変更しない。
    private static readonly List<Vector3> vertices = new();
    private static readonly List<int> indices = new();
    private static readonly List<Vector4> sourceUV = new();
    private static Vector4[] windows = System.Array.Empty<Vector4>();

    // 通常は空のUVから始まる。棟ごとに頂点数ぶんの追加や再確保をせず、今回の範囲だけ初期化する。
    private static void ResetWindows(int count)
    {
        if (windows.Length < count) windows = new Vector4[Mathf.NextPowerOfTwo(count)];
        else System.Array.Clear(windows, 0, count);
    }

    public static void Clear()
    {
        slots.Clear();
        if (rates.Length > RowBytes) rates = new byte[RowBytes];
        dirty = false;
        if (texture != null) Object.Destroy(texture);
        texture = null;
        Shader.SetGlobalTexture(StatesId, Texture2D.blackTexture);
    }

    internal static int FacilitySlot(BuildingSummary building) =>
        building.status == Constants.STATUS_ACTIVE ? Slot(building.agent_id, building) : 0;

    internal static int SurfaceSlot(BuildingSummary building) =>
        building.status is Constants.STATUS_ACTIVE or Constants.STATUS_SCHEDULED_DEMOLITION || ClosedBuildingLook.IsClosed(building)
            ? Slot(building.agent_id, building) : 0;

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
        Set(index, (byte)Mathf.RoundToInt(power * BuildingMotion.OperationRate(building)));
        Set(index + 1, power);
        Set(index + 2, ToByte(Mathf.InverseLerp(NewDurability, WornDurability, building.durability ?? 1f)));
        Set(index + 3, ToByte(CityDataCache.Instance != null ? CityDataCache.Instance.ParcelBlight(building.parcel_id) : 0f));
    }

    /// <summary>治安の値は建物の記録に含まれないので、取り直した後に全棟を更新する。</summary>
    public static void RefreshAll()
    {
        var cache = CityDataCache.Instance;
        if (cache == null) return;
        foreach (int id in slots.Keys)
            if (cache.TryGetBuilding(id, out var building)) Refresh(building);
    }

    private static byte ToByte(float value) => (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f);

    private static void Set(int index, byte value)
    {
        if (rates[index] == value) return;
        rates[index] = value;
        dirty = true;
    }

    public static void Upload()
    {
        if (!dirty) return;
        if (texture == null || texture.height != rates.Length / RowBytes)
        {
            if (texture != null) Object.Destroy(texture);
            texture = new Texture2D(Width, rates.Length / RowBytes, TextureFormat.RGBA32, false, true)
                { name = "Building states", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            Shader.SetGlobalTexture(StatesId, texture);
            Shader.SetGlobalTexture(GraffitiId, Resources.Load<Texture2D>("Textures/graffiti-atlas"));
        }
        texture.SetPixelData(rates, 0);
        texture.Apply(false, false);
        dirty = false;
    }

    // DepthOffsetLit の窓パターン。負の値は窓枠を省略した遠景で、壁に開口部の模様も描く。
    private const int Resort = 5;
    private static int Pattern(int? type, int variant) => (variant, type) switch
    {
        (OpenSpaceLayout.BeachResort or OpenSpaceLayout.ResortHotel, _) => Resort,
        (_, Constants.BUILDING_APARTMENT or Constants.BUILDING_HOUSE) => 1,
        (_, Constants.BUILDING_OFFICE) => 2,
        (_, Constants.BUILDING_RETAIL) => 3,
        _ => 4,
    };

    // 屋上設備は設置基準の高さに含めない。風車や観覧車などの単層の設備も対象外。
    internal static float? BeaconRoofHeight(BuildingSummary building) =>
        building.status == Constants.STATUS_ACTIVE && building.floors is > 1
            ? building.floors.Value * BuildingMeshUtils.GetFloorHeight(building)
            : null;

    // ナセル後部の固定灯。洋上機の塔は保守デッキと陸上機の台座の分だけ高く、羽根が止まっていても点滅する。
    internal static InstancedPartRenderer.Instance TurbineFlash(int buildingId, int variant, Quaternion rotation, Vector3 center)
    {
        float lift = variant == PreBuiltBuildingMeshBuilder.OffshoreWind ? 5.471f : 0f;
        return RoadLightBatch.ObstructionFlash(center + rotation * new Vector3(1.9f, 49.82f + lift, 0f), buildingId);
    }

    public static Mesh Prepare(BuildingMeshResult result, BuildingSummary building, bool far)
    {
        Mesh mesh = result?.Mesh;
        if (mesh == null || mesh.vertexCount == 0) return null;
        if (PreBuiltBuildingMeshBuilder.IsStandingTurbine(building.variant, building.status) && building.polygonArray is { Length: >= 3 })
        {
            Quaternion rotation = BuildingRoadAccess.PrebuiltRotation(BuildingMeshUtils.GetFootprint(building));
            result.Scatter ??= new();
            result.Scatter.Add(TurbineFlash(building.agent_id, building.variant, rotation, Vector3.zero));
        }
        int slot = (result.ExteriorJobs as BuildingExteriorRenderer.Jobs)?.SurfaceSlot ?? SurfaceSlot(building);
        if (slot == 0) return null;
        bool active = building.status == Constants.STATUS_ACTIVE, closed = ClosedBuildingLook.IsClosed(building);
        int pattern = Pattern(building.bd_type, building.variant);
        bool glass = false;
        if (result.Materials != null)
            foreach (var material in result.Materials)
                if (NightLights.IsWindow(material)) { glass = true; break; }
        MasterDataStore.AgentMasterItem master = null;
        MasterDataStore.Instance?.GetAgentMasterDictionary().TryGetValue(building.variant, out master);
        bool stadium = active && building.variant == Constants.VARIANT_STADIUM;
        bool parkGround = active && far && building.variant == SportsPark;
        // 棟が収まらない砂浜と、屋根や看板を並べるガソリンスタンドの遠景には、窓を省略した代わりになる壁がない。
        bool hasWindows = active && (glass || (far && pattern != 4
            && building.variant != OpenSpaceLayout.BeachResort
            && master?.model_type != Constants.MODEL_GAS_STATION));
        float? roofHeight = BeaconRoofHeight(building);
        mesh.GetVertices(vertices);
        if (active) WorksLights.Add(result, building);
        if (roofHeight >= CityInfoStore.ObstructionLightHeight) AddRooftopBeacons(result, building, roofHeight.Value);

        float floorHeight = BuildingMeshUtils.GetFloorHeight(building);
        // カフェと屋上ラウンジの大窓は一室分。ホテルの遠景だけが複数の客室を一枚のガラスで表す。
        bool splitStrips = pattern != Resort || (far && building.variant == OpenSpaceLayout.ResortHotel);
        // 閉めた店や工場は1階のガラスにシャッターを下ろす。住宅は窓のまま残す。
        float shutterTop = closed && glass && pattern != 1 ? floorHeight : 0f;
        // 地形に沿う敷地では、高い所の地面を屋根と見分けられない。
        bool roofs = master?.keep_terrain != true;
        var fire = !far && glass && FireEffectManager.IsBlazing(building.agent_id) ? new WindowFireMesh() : null;
        // 本体と結合する柵には、地形に沿わせる前の高さで既に座標が入っている。
        ResetWindows(vertices.Count);
        if (mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord4))
        {
            mesh.GetUVs(4, sourceUV);
            sourceUV.CopyTo(windows);
        }
        for (int pass = 0; pass < 2; pass++)
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            var material = result.Materials != null && sub < result.Materials.Length ? result.Materials[sub] : null;
            if (pass == 0)
            {
                // 空港の室内照明はカーテンウォールに限る。屋根の飾りガラスや作業車の窓には室内がない。
                bool airport = building.variant == OpenSpaceLayout.AirportTerminal && material?.name != "MAT_GLASS_CURTAIN";
                bool window = hasWindows && !airport && (!glass || NightLights.IsWindow(material));
                if (airport && active && material?.name == "BD_LABEL_ATLAS") LightSurface(mesh, sub, slot, 1.15f);
                if (stadium) LightStadium(result, sub, material?.name, slot);
                if (parkGround && material?.name == "BD_GRASS") LightSurface(mesh, sub, slot, GroundLight);
                if (!window) continue;
                mesh.GetTriangles(indices, sub);
                for (int i = 0; i < indices.Count; i += 3)
                    SetFace(vertices, windows, indices[i], indices[i+1], indices[i+2], slot, pattern, floorHeight, !glass, splitStrips, fire: fire);
                continue;
            }
            // 窓・照明・柵の値を持つ頂点を残し、残りの面に傷みと落書きの位置を書く。
            bool pane = NightLights.IsWindow(material);
            if (pane && shutterTop <= 0f) continue;
            mesh.GetTriangles(indices, sub);
            for (int i = 0; i < indices.Count; i += 3)
                SetSurface(indices[i], indices[i+1], indices[i+2], slot, roofs, pane ? shutterTop : 0f, pane);
        }
        mesh.SetUVs(4, windows, 0, mesh.vertexCount);
        return fire?.Build();
    }

    // 地面からの高さを基準に、低い柵では絵柄全体が収まるよう縦横を同じ比率で縮める。
    internal static void PrepareFence(Mesh mesh, int slot)
    {
        const float paintTop = 3.05f; // BuildingWear.hlsl の落書きの下端と高さの最大値の和 (m)。
        float scale = paintTop / Mathf.Clamp(mesh.bounds.max.y, .1f, paintTop);
        mesh.GetVertices(vertices);
        ResetWindows(mesh.vertexCount);
        for (int i = 0; i < vertices.Count; i++) vertices[i] *= scale;
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            mesh.GetTriangles(indices, sub);
            for (int i = 0; i < indices.Count; i += 3)
                SetSurface(indices[i], indices[i+1], indices[i+2], slot, false, fence: true);
        }
        mesh.SetUVs(4, windows, 0, mesh.vertexCount);
    }

    /// <summary>
    /// 面の種類と座標を未設定の頂点に書く。ガラスは shutterTop より下の縦の面だけをシャッターにする。
    /// </summary>
    private static void SetSurface(int a, int b, int c, int slot, bool roofs, float shutterTop = 0f, bool glass = false, bool fence = false)
    {
        if (windows[a].z != 0f && windows[b].z != 0f && windows[c].z != 0f) return;
        SetSurface(vertices[a], vertices[b], vertices[c], ref windows[a], ref windows[b], ref windows[c], slot, roofs, shutterTop, glass, fence);
    }

    private static void SetSurface(Vector3 p, Vector3 q, Vector3 r, ref Vector4 a, ref Vector4 b, ref Vector4 c, int slot,
        bool roofs, float shutterTop = 0f, bool glass = false, bool fence = false)
    {
        Vector3 normal = Vector3.Cross(q - p, r - p).normalized;
        bool wall = Mathf.Abs(normal.y) <= 0.3f;
        if (glass && (!wall || Mathf.Max(p.y, Mathf.Max(q.y, r.y)) > shutterTop + 0.3f)) return;
        Vector3 along = new Vector3(normal.z, 0f, -normal.x);
        float code = fence ? (wall ? FenceCode : GroundCode)
            : glass ? ShutterCode : wall || normal.y < 0f ? WallCode
            : roofs && Mathf.Max(p.y, Mathf.Max(q.y, r.y)) >= RoofMinHeight ? RoofCode : GroundCode;
        Vector4 Surface(Vector3 at) => wall ? new Vector4(Vector3.Dot(along, at), at.y, slot, code) : new Vector4(at.x, code == WallCode ? at.y : at.z, slot, code);
        if (a.z == 0f) a = Surface(p);
        if (b.z == 0f) b = Surface(q);
        if (c.z == 0f) c = Surface(r);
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
                local = RoadLightBatch.BlinkPose(corners[i] + Vector3.up * .2f, building.agent_id),
            });
        }
    }

    // 面照明は UV4.z の負の値で強さを、w で通電状態の参照先を持つ。芝や白線の材質は共有できる。
    public static void LightSportsGround(Mesh mesh, BuildingSummary building)
    {
        int slot = Slot(building.agent_id, building);
        ResetWindows(mesh.vertexCount);
        var light = new Vector4(0, 0, -GroundLight, slot);
        System.Array.Fill(windows, light, 0, mesh.vertexCount);
        mesh.SetUVs(4, windows, 0, mesh.vertexCount);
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

    // 超遠景はセル内の建物を初めから一枚にまとめる。
    public static void AppendOverview(int id, int? type, int variant, int status, Vector3 center, float floorHeight,
        List<Vector3> points, List<int> triangles, int firstTriangle, List<Vector4> data)
    {
        while (data.Count < points.Count) data.Add(default);
        if (status is not (Constants.STATUS_ACTIVE or Constants.STATUS_PAUSED or Constants.STATUS_SCHEDULED_DEMOLITION)) return;
        int pattern = Pattern(type, variant);
        int slot = Slot(id);
        for (int i = firstTriangle; i < triangles.Count; i += 3)
        {
            if (pattern != 4 && status == Constants.STATUS_ACTIVE)
                SetFace(points, data, triangles[i], triangles[i+1], triangles[i+2], slot, pattern, floorHeight, true, true, center);
            int a = triangles[i], b = triangles[i+1], c = triangles[i+2];
            Vector4 u = data[a], v = data[b], w = data[c];
            if (u.z != 0f && v.z != 0f && w.z != 0f) continue;
            SetSurface(points[a] - center, points[b] - center, points[c] - center, ref u, ref v, ref w, slot, true);
            data[a] = u;
            data[b] = v;
            data[c] = w;
        }
    }

    private static void SetFace(List<Vector3> points, IList<Vector4> data, int a, int b, int c,
        int slot, int pattern, float floorHeight, bool wall, bool splitStrips, Vector3 origin = default, WindowFireMesh fire = null)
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
        bool strip = grid || (splitStrips && right - left > 6.5f);
        float floor = Mathf.Floor((bottom + top) * 0.5f / floorHeight);
        // 浜では各棟の地盤が異なる。基準階からの高さでなくガラス自体の丈で手すりや瓶を除く。
        if (pattern == Resort && !wall)
        {
            if (top - bottom < .9f) return;
        }
        else if (!strip && top < (floor + 0.49f) * floorHeight) return;
        bool drawFrames = grid || (strip && pattern is 1 or Resort);
        float side = Mathf.Round(normal.x * 13f + normal.z * 7f) * 144f;
        Vector4 Window(float x, float y) => new Vector4(
            (strip ? x : (left + right) * 0.5f) + side,
            grid ? y / floorHeight : floor + Mathf.Lerp(0.05f, 0.95f, Mathf.InverseLerp(bottom, top, y)),
            slot, drawFrames ? -pattern : pattern);
        data[a] = Window(u, p.y);
        data[b] = Window(v, q.y);
        data[c] = Window(w, r.y);
        fire?.AddFace(p, q, r, normal, along, left, right, bottom, top, grid ? floorHeight : 0,
            drawFrames ? (pattern == 2 ? 2f : 3.2f) : 0, side);
    }
}
