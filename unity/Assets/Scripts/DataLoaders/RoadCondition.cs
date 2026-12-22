using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>形状の版が変わらない修繕・劣化を、退避中の道路や結合した遠景にも反映する。</summary>
internal static class RoadCondition
{
    const int Width = 1024;
    static readonly int Damage = Shader.PropertyToID("_RoadDamage");
    static readonly Dictionary<int, int> slots = new();
    static readonly List<Vector3> coordinates = new();
    static byte[] values = new byte[Width];
    static Texture2D texture;
    static bool dirty;

    public static int Slot(PathSummary path)
    {
        if (!RoadMarkingRules.IsRoad(path) || path.status != Constants.STATUS_ACTIVE || path.path_id <= 0
            || PathDrawContext.RebuildPreview) return 0;
        return SlotForId(path.path_id, path);
    }

    // 超遠景は都市一覧より先に生成されることがあり、後から届く耐久度を同じ画素に書き込む。
    public static int SlotForId(int id, PathSummary fallback = null)
    {
        if (slots.TryGetValue(id, out int slot)) return slot;
        slot = slots.Count + 1;
        slots.Add(id, slot);
        if (slot >= values.Length) System.Array.Resize(ref values, values.Length * 2);
        dirty = true;
        if (CityDataCache.Instance != null && CityDataCache.Instance.TryGetPath(id, out var latest))
            Refresh(latest);
        else if (fallback != null) Refresh(fallback);
        return slot;
    }

    public static void Refresh(PathSummary path)
    {
        if (!slots.TryGetValue(path.path_id, out int slot)) return;
        byte damage = path.status == Constants.STATUS_ACTIVE
            ? (byte)Mathf.RoundToInt(255 * Mathf.Clamp01(1 - path.durability)) : (byte)0;
        if (values[slot] == damage) return;
        values[slot] = damage;
        dirty = true;
    }

    // 敷地と同じ材質を使うので建物用の UV4 を避ける。UV5.x は画素番号、yz は土になじませる始終端。
    public static void Stamp(Mesh mesh, int slot, bool start = false, bool end = false)
    {
        if (slot == 0 || mesh == null) return;
        var value = new Vector3(slot, start ? 1 : 0, end ? 1 : 0);
        coordinates.Clear();
        int count = mesh.vertexCount;
        for (int i = 0; i < count; i++) coordinates.Add(value);
        mesh.SetUVs(5, coordinates);
    }

    public static void Upload()
    {
        if (!dirty) return;
        if (texture == null || texture.height != values.Length / Width)
        {
            if (texture != null) Object.Destroy(texture);
            texture = new Texture2D(Width, values.Length / Width, TextureFormat.R8, false, true)
                { name = "Road damage", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            Shader.SetGlobalTexture(Damage, texture);
        }
        texture.SetPixelData(values, 0);
        texture.Apply(false, false);
        dirty = false;
    }

    public static void Clear()
    {
        slots.Clear();
        values = new byte[Width];
        dirty = false;
        if (texture != null) Object.Destroy(texture);
        texture = null;
        Shader.SetGlobalTexture(Damage, Texture2D.blackTexture);
    }
}
