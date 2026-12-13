using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 部屋は都市ごとに位置と方角が変わるため、焼いた影を部屋ローカルの受け面にまとめて重ねる。
/// 床と机の上の物は深度で隠れ、展示ケースのガラスや操作の光沢は影の後に描かれる。
/// </summary>
internal sealed class MayorOfficeShadows : IDisposable
{
    private readonly Mesh mesh;
    private readonly Material material;
    private static readonly int Weights = Shader.PropertyToID("_Weights");
    private float menu, board, daylight;

    public MayorOfficeShadows(Transform parent)
    {
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var triangles = new List<int>();

        // 受け面の寸法は家具の外形に、画素範囲は影画像の各区画の余白を除いた部分に合わせる。
        void Surface(float y, Rect bounds, Rect tile, Rect? part = null)
        {
            Rect area = part ?? bounds;
            int start = vertices.Count;
            void Corner(float x, float z)
            {
                vertices.Add(new Vector3(x, y, z));
                var pixel = Rect.NormalizedToPoint(tile, Rect.PointToNormalized(bounds, new Vector2(x, z)));
                uv.Add(new Vector2(pixel.x / 1024f, pixel.y / 2048f));
            }
            Corner(area.xMin, area.yMin);
            Corner(area.xMin, area.yMax);
            Corner(area.xMax, area.yMax);
            Corner(area.xMax, area.yMin);
            triangles.AddRange(new[] { start, start+1, start+2, start, start+2, start+3 });
        }

        var floor = Rect.MinMaxRect(-3.8f, -3.1f, 3.8f, 3.1f);
        var floorTile = new Rect(4, 4, 1016, 696);
        var desk = Rect.MinMaxRect(-.595f, .015f, 1.695f, 1.085f);
        var deskTile = new Rect(4, 708, 568, 312);
        Surface(0, floor, floorTile);
        Surface(.007f, floor, floorTile, Rect.MinMaxRect(-2.23f, -.86f, 2.23f, 2.39f));
        Surface(.76f, desk, deskTile);
        Surface(.768f, desk, deskTile, Rect.MinMaxRect(.108f, .442f, .986f, .984f));
        Surface(.76f, Rect.MinMaxRect(-1.665f, .015f, -.595f, 1.425f), new Rect(580, 708, 216, 312));
        Surface(.816f, Rect.MinMaxRect(-1.465f, .275f, -.795f, 1.165f), new Rect(804, 708, 216, 312));

        mesh = new Mesh { name = "MayorOfficeShadowSurfaces" };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(triangles, 0);
        material = new Material(Resources.Load<Shader>("Shaders/MayorOfficeShadows"))
        {
            mainTexture = Resources.Load<Texture2D>("Textures/MayorOfficeShadows")
        };
        var go = new GameObject(mesh.name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    // 家具の入れ替え中にもカーテンを開けられるので、二つの演出の進み具合は別に保持する。
    public void SetLayout(float menuOpacity, float boardOpacity)
    {
        menu = menuOpacity;
        board = boardOpacity;
        Apply();
    }

    public void SetDaylight(float amount)
    {
        daylight = amount;
        Apply();
    }

    private void Apply() => material.SetVector(Weights,
        new Vector4(menu, (1f - menu) * (1f - daylight), (1f - menu) * daylight, board));

    public void Dispose()
    {
        UnityEngine.Object.Destroy(material);
        UnityEngine.Object.Destroy(mesh);
    }
}
