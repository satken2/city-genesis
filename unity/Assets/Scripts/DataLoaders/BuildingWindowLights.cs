using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// 窓の位置は建物メッシュに、エポックで変わる入居率は全棟共通のテクスチャに持つ。
/// 結合済みの遠景と退避中のメッシュも同じ画素を参照するので、入居率だけの変化で作り直さない。
/// </summary>
internal static class BuildingWindowLights
{
    private const int Width = 1024;
    private static readonly int RatesId = Shader.PropertyToID("_BuildingWindowRates");
    private static readonly Dictionary<int, int> slots = new();
    private static byte[] rates = new byte[Width];
    private static Texture2D texture;
    private static bool dirty;

    // 頂点を組み立てるときだけ使う作業領域。共有メッシュやコライダーの形状は変更しない。
    private static readonly List<Vector3> vertices = new();
    private static readonly List<int> indices = new();
    private static readonly List<Vector4> windows = new();

    public static void Clear()
    {
        slots.Clear();
        if (rates.Length > Width) rates = new byte[Width];
        dirty = false;
        if (texture != null) Object.Destroy(texture);
        texture = null;
        Shader.SetGlobalTexture(RatesId, Texture2D.blackTexture);
    }

    private static int Slot(int id, BuildingSummary fallback = null)
    {
        if (slots.TryGetValue(id, out int slot)) return slot;
        slot = slots.Count + 1;
        slots.Add(id, slot);
        if (slot >= rates.Length) System.Array.Resize(ref rates, rates.Length * 2);
        rates[slot] = 0;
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
        byte rate = (byte)Mathf.RoundToInt(255f * BuildingMotion.OperationRate(building));
        if (rates[slot] == rate) return;
        rates[slot] = rate;
        dirty = true;
    }

    public static void Upload()
    {
        if (!dirty) return;
        if (texture == null || texture.height != rates.Length / Width)
        {
            if (texture != null) Object.Destroy(texture);
            texture = new Texture2D(Width, rates.Length / Width, TextureFormat.R8, false, true)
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

    public static void Prepare(BuildingMeshResult result, BuildingSummary building, bool far)
    {
        Mesh mesh = result?.Mesh;
        if (mesh == null || mesh.vertexCount == 0 || building.status != Constants.STATUS_ACTIVE) return;
        int pattern = Pattern(building.bd_type);
        bool glass = false;
        if (result.Materials != null)
            foreach (var material in result.Materials)
                if (NightLights.IsWindow(material)) { glass = true; break; }
        if (!glass && (!far || pattern == 4)) return;

        int slot = Slot(building.agent_id, building);
        float floorHeight = BuildingMeshUtils.GetFloorHeight(building);
        mesh.GetVertices(vertices);
        windows.Clear();
        for (int i = 0; i < vertices.Count; i++) windows.Add(default);
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            if (glass && (sub >= result.Materials.Length || !NightLights.IsWindow(result.Materials[sub]))) continue;
            mesh.GetTriangles(indices, sub);
            for (int i = 0; i < indices.Count; i += 3)
                SetFace(vertices, windows, indices[i], indices[i+1], indices[i+2], slot, pattern, floorHeight, !glass);
        }
        mesh.SetUVs(4, windows);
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
