using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;
using static UnityEngine.Object;

/// <summary>
/// 空港の入口にある既製の看板と、本体屋根の上に立つ切り文字を切り替える。
/// 両方の描画先を建物と一緒に登録して、表示モードやフェードを本体と揃える。
/// </summary>
internal sealed class AirportSign
{
    private readonly Vector2 available;
    private readonly Vector3 origin;
    private readonly float roofLevel;
    private readonly List<(Vector3 left, Vector3 right)> eaves;
    private readonly MeshFilter board, letters;
    private readonly Mesh original;
    private readonly Material front, side;
    private readonly int powerSlot;
    private static readonly List<Vector3> positions = new();

    internal static AirportSign Detach(MeshRenderer building, BuildingMeshResult result, BuildingSummary data,
        List<int> panel, List<Vector2> uvs, Material plate)
    {
        int steel = System.Array.FindIndex(result.Materials, m => m != null && m.name == "BD_DARK_METAL");
        if (panel.Count != 6 || steel < 0) return null;
        var mesh = result.Mesh;
        mesh.GetVertices(positions);
        // アトラスの左下、右下、左上から玄関の向きと位置を復元する。ローカルの -Z が道路側。
        Vector3 origin = default, right = default, up = default;
        foreach (int i in panel)
        {
            Vector2 p = Vector2.Scale(uvs[i], new Vector2(2, 16));
            bool left = Mathf.Repeat(p.x, 1) < .5f, low = Mathf.Repeat(p.y, 1) < .5f;
            if (left && low) origin = positions[i];
            else if (left) up = positions[i];
            else if (low) right = positions[i];
        }
        up -= origin;
        right -= origin;
        if (Mathf.Abs(right.magnitude - 6) > .02f || Mathf.Abs(up.magnitude - 1.5f) > .02f) return null;
        var rotation = Quaternion.LookRotation(Vector3.Cross(right, up), up);
        var inverse = Quaternion.Inverse(rotation);
        var middle = origin + right * .5f;

        // 玄関の銘板から7.99m奥が外壁。最上段の窓から正面の間口と文字高を求める。
        int glass = System.Array.FindIndex(result.Materials, m => m != null && m.name == "MAT_GLASS_CURTAIN");
        if (glass < 0) return null;
        float leftEdge = 0, rightEdge = 0, bottom = 0, top = 0;
        int[] panes = mesh.GetTriangles(glass);
        Vector3 Corner(int i) => inverse * (positions[panes[i]] - middle) + Vector3.up * 4.95f;
        for (int i = 0; i < panes.Length; i += 3)
        {
            // 大屋根の天窓も端は壁と接する。3頂点が壁の平面に収まる窓だけを測る。
            Vector3 a = Corner(i), b = Corner(i+1), c = Corner(i+2);
            if (Mathf.Abs(a.z - 7.99f) > .02f || Mathf.Abs(b.z - 7.99f) > .02f || Mathf.Abs(c.z - 7.99f) > .02f) continue;
            Vector3 min = Vector3.Min(a, Vector3.Min(b, c)), max = Vector3.Max(a, Vector3.Max(b, c));
            if (max.y - min.y < 4 || max.y < top - .01f) continue;
            if (max.y > top + .01f) { leftEdge = min.x; rightEdge = max.x; }
            leftEdge = Mathf.Min(leftEdge, min.x);
            rightEdge = Mathf.Max(rightEdge, max.x);
            top = max.y;
            bottom = min.y;
        }
        if (top < 5) return null;
        var size = new Vector2(Mathf.Min(24, (rightEdge - leftEdge) * .8f), Mathf.Min(1.875f, (top - bottom) * .30f));
        // 波形も折板も、屋根材の上面は壁際から軒先まで張られる。軒先の辺を残しておき、
        // 文字幅が確定してから各脚の根元を補間する。低い車寄せや奥の天窓は含めない。
        var roof = new List<(Vector3, Vector3)>();
        for (int sub = 0; sub < result.Materials.Length; sub++)
        {
            if (result.Materials[sub]?.name is not ("MAT_CONTAINER_WHITE" or "MAT_ZINC_ROOF")) continue;
            var indices = mesh.GetTriangles(sub);
            Vector3 Point(int i) => inverse * (positions[indices[i]] - middle);
            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector3 a = Point(i), b = Point(i+1), c = Point(i+2);
                if (a.z > c.z) (a,c) = (c,a);
                if (b.z > c.z) (b,c) = (c,b);
                if (c.z < 7.5f || c.z > 8.01f || a.z > 7.49f || b.z > 7.49f || Mathf.Min(a.z,b.z) < 4) continue;
                if (Mathf.Min(a.y,b.y) + 4.95f < top - .55f || Mathf.Abs(a.x-b.x) < .1f) continue;
                if (a.x > b.x) (a,b) = (b,a);
                if (a.x < size.x*.5f && b.x > -size.x*.5f) roof.Add((a,b));
            }
        }
        if (roof.Count == 0) return null;

        // a1101 の箱の奥行きは48cm、背後の脚2本は84cmまで。庇の波形の見切りも同じ金属なので、
        // 看板外周または脚の角に全頂点がある面だけを外す。異なる構造のモデルには平面のまま名前を描く。
        bool PartOfBoard(int vertex)
        {
            Vector3 p = inverse * (positions[vertex] - middle);
            float x = Mathf.Abs(p.x);
            return (Mathf.Abs(x - 3) < .01f && p.z >= -.01f && p.z <= .49f && p.y >= -.01f && p.y <= 1.51f)
                || (Mathf.Abs(x - 1.9f) < .09f && p.z >= .15f && p.z <= .85f && p.y >= .32f && p.y <= 1.1f);
        }
        int[] triangles = mesh.GetTriangles(steel);
        var casing = new List<int>();
        int keep = 0;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            int a = triangles[i], b = triangles[i+1], c = triangles[i+2];
            if (PartOfBoard(a) && PartOfBoard(b) && PartOfBoard(c))
            {
                casing.Add(a); casing.Add(b); casing.Add(c);
            }
            else
            {
                triangles[keep++] = a; triangles[keep++] = b; triangles[keep++] = c;
            }
        }
        if (casing.Count != (10 + 2 * 12) * 3) return null;
        mesh.SetTriangles(triangles, 0, keep, steel, false);
        int slot = BuildingWindowLights.FacilitySlot(data);
        var original = Board(panel, casing, uvs, slot);
        return new AirportSign(building, original, plate, building.sharedMaterials[steel], slot, size, roof,
            top + .9f - 4.95f, middle, rotation);
    }

    private static Mesh Board(List<int> panel, List<int> casing, List<Vector2> uvs, int slot)
    {
        var mesh = new Mesh { name = "Airport board", subMeshCount = 2 };
        var vertices = new List<Vector3>();
        var coords = new List<Vector2>();
        var lights = new List<Vector4>();
        var face = new int[panel.Count];
        var box = new int[casing.Count];
        void Copy(List<int> source, int[] target, Vector4 light)
        {
            for (int i = 0; i < source.Count; i++)
            {
                target[i] = vertices.Count;
                vertices.Add(positions[source[i]]);
                coords.Add(uvs[source[i]]);
                lights.Add(light);
            }
        }
        Copy(panel, face, new Vector4(0, 0, -1.15f, slot));
        Copy(casing, box, default);
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, coords);
        mesh.SetUVs(4, lights);
        mesh.SetTriangles(face, 0);
        mesh.SetTriangles(box, 1);
        mesh.RecalculateNormals();
        mesh.UploadMeshData(true);
        return mesh;
    }

    private AirportSign(MeshRenderer building, Mesh original, Material plate, Material steel, int slot,
        Vector2 size, List<(Vector3, Vector3)> roof, float level, Vector3 position, Quaternion rotation)
    {
        MeshFilter Child(string name, Material a, Material b)
        {
            var child = new GameObject(name) { layer = building.gameObject.layer };
            child.transform.SetParent(building.transform, false);
            var filter = child.AddComponent<MeshFilter>();
            child.AddComponent<MeshRenderer>().sharedMaterials = new[] { a, b };
            return filter;
        }
        this.original = original;
        powerSlot = slot;
        available = size;
        origin = position;
        eaves = roof;
        roofLevel = level;
        board = Child("Airport board", plate, steel);
        board.sharedMesh = original;
        front = new Material(plate) { mainTexture = Texture2D.whiteTexture, color = Color.white };
        side = new Material(front) { color = new Color(.24f, .28f, .34f) };
        side.SetFloat("_Metallic", .65f);
        letters = Child("Airport letters", front, side);
        letters.transform.localRotation = rotation;
    }

    internal void Show(AirportLetters shape)
    {
        var size = shape.Size * Mathf.Min(available.x / shape.Size.x, available.y / shape.Size.y);
        float half = size.x * .5f;
        float peak = float.NegativeInfinity, lip = float.PositiveInfinity;
        foreach (var (a,b) in eaves)
        {
            if (a.x > half || b.x < -half) continue;
            var left = Vector3.Lerp(a,b,Mathf.InverseLerp(a.x,b.x,-half));
            var right = Vector3.Lerp(a,b,Mathf.InverseLerp(a.x,b.x,half));
            peak = Mathf.Max(peak, Mathf.Max(left.y,right.y));
            lip = Mathf.Min(lip, Mathf.Min(left.z,right.z));
        }
        if (float.IsInfinity(peak)) return;
        // 入口の中心がちょうど屋根の谷に当たる場合も、奥の陸屋根より上に文字を出す。
        var center = new Vector3(0, Mathf.Max(roofLevel, peak) + .28f + size.y*.5f, lip + .14f);
        int count = Mathf.Max(2, Mathf.CeilToInt(size.x / 2.4f));
        var feet = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            float x = Mathf.Lerp(-half, half, (i+.5f)/count);
            var foot = new Vector3(x, float.NegativeInfinity, 0);
            foreach (var (a,b) in eaves)
            {
                if (x < a.x-.001f || x > b.x+.001f) continue;
                var p = Vector3.Lerp(a,b,Mathf.InverseLerp(a.x,b.x,x));
                if (p.y > foot.y) foot = p;
            }
            if (float.IsInfinity(foot.y)) return;
            feet[i] = foot - center + new Vector3(0, -.09f, .26f);
        }
        letters.transform.localPosition = origin + letters.transform.localRotation * center;
        letters.sharedMesh = shape.CreateMesh(powerSlot, size, feet);
        board.sharedMesh = null;
    }

    internal void Restore()
    {
        if (board != null) board.sharedMesh = original;
        if (letters == null || letters.sharedMesh == null) return;
        Destroy(letters.sharedMesh);
        letters.sharedMesh = null;
    }

    internal void Dispose()
    {
        Destroy(original);
        Destroy(front);
        Destroy(side);
    }
}
