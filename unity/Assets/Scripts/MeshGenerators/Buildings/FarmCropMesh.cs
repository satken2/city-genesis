using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using static UnityEngine.Mathf;

/// <summary>畝を整数列ずつ繰り返す。株の根元を草と同じ UV に持ち、葉や穂の全体を同じ点で接地する。</summary>
internal sealed class FarmCropMesh
{
    internal enum Kind { Wheat, GreenWheat, Vegetable }
    internal const float Size = 4.8f;
    internal const int Levels = 5;
    internal readonly Mesh[] meshes = new Mesh[Levels];
    readonly List<Vector3> vertices = new(), normals = new();
    readonly List<Color32> colors = new();
    readonly List<Vector2> roots = new();
    readonly List<int> triangles = new();
    Vector3 root;
    int level;
    uint state;

    float Next()
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0xffffff) / 16777216f;
    }

    static Color Linear(int rgb) => ((Color)new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255)).linear;
    static Vector3 Axis(float a) => new(Cos(a), 0, Sin(a));
    static Vector3 Side(Vector3 axis) => new(-axis.z, 0, axis.x);
    static readonly Vector3 up = Vector3.up;
    static readonly float[] retain = { 1, .74f, .39f, .17f, .073f };
    static readonly float[] width = { 1, 1.28f, 2.05f, 3.4f, 5.6f };
    static readonly int[] leafMask = { 0b1111, 0b1111, 0b0111, 0b0101, 0b0001 };

    internal IEnumerator Build(Kind kind)
    {
        bool vegetables = kind == Kind.Vegetable;
        int rows = vegetables ? 4 : 8;
        int count = vegetables ? 9 : 384;
        for (level = Levels - 1; level >= 0; level--)
        {
            for (int row = 0; row < rows; row++)
            for (int i = 0; i < count; i++)
            {
                // 株ごとに種を固定し、遠くで穂や葉を省いても残る株がずれないようにする。
                state = unchecked(0x97a8d1u + (uint)(row * count + i) * 0x9e3779b9u);
                float offset = (Next() + Next() - 1) * (vegetables ? .052f : .48f);
                root = new Vector3((row + .5f + offset) / rows - .5f, 0, (i + Next()) / count - .5f) * Size;
                if (vegetables)
                {
                    root.z = ((i + .5f + (Next() - .5f) * .17f) / count - .5f) * Size;
                    Rosette();
                }
                else if (Next() <= retain[level]) Wheat(kind == Kind.GreenWheat);
                if (i % 96 == 95 || vegetables && i == count - 1) yield return RenderWorkScheduler.Continue;
            }
            var mesh = new Mesh { name = $"Farm {kind} {level}", indexFormat = vertices.Count > 65534 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, roots);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.UploadMeshData(true);
            meshes[level] = mesh;
            vertices.Clear(); normals.Clear(); roots.Clear(); colors.Clear(); triangles.Clear();
            yield return RenderWorkScheduler.Continue;
        }
        vertices.TrimExcess(); normals.TrimExcess(); roots.TrimExcess(); colors.TrimExcess(); triangles.TrimExcess();
    }

    void Add(Vector3 delta, Vector3 normal, Color color, float light)
    {
        vertices.Add(root + delta);
        normals.Add(normal.normalized);
        roots.Add(new Vector2(root.x, root.z));
        color.a = light;
        colors.Add(color);
    }

    // 草と同じ両面描画。帯の表裏で光り方が変わらないよう、法線は曲面に合わせて与える。
    void Strip(int start)
    {
        for (int i = start; i < vertices.Count - 2; i++)
        {
            triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);
        }
    }

    void Wheat(bool green)
    {
        float angle = Next() * PI * 2, h = Lerp(.79f, 1.11f, Next());
        Vector3 axis = Axis(angle), side = Side(axis);
        Vector3 lean = (axis * Next() * .19f + Vector3.right * .075f) * h;
        float w = width[level];
        Color blade = green ? Color.Lerp(Linear(0x386325), Linear(0x9ebf3a), Next())
            : Color.Lerp(Linear(0x927124), Linear(0xe3b750), Next());
        Color seed = green ? Color.Lerp(Linear(0x77912e), Linear(0xbdd24f), Next())
            : Color.Lerp(Linear(0xaa7528), Linear(0xefd082), Next());
        Vector3 shoulder = (.81f * h) * up + lean;
        Vector3 tip = shoulder + up * (.15f * h) + lean * .40f;
        Vector3 stem = side * (.0046f * w);
        Vector3 n = up + axis * .63f;
        int start = vertices.Count;
        Add(-stem, n, blade * .16f, .16f);
        Add(stem, n, blade * .24f, .16f);
        if (level <= 1)
        {
            Vector3 mid = .38f * h * up + lean * .21f;
            Add(mid - stem, n, blade * .54f, .5f);
            Add(mid + stem, n, blade * .68f, .5f);
        }
        Add(shoulder - stem * .58f, n, blade, .85f);
        Add(shoulder + stem * .58f, n, blade, .85f);
        Strip(start);

        int leaves = level < 2 ? 4 : level < 4 ? 2 : 1;
        for (int j = 0; j < leaves; j++)
        {
            float t = .17f + (j * .147f) + .075f * Next();
            float s = t / .81f;
            float offset = level <= 1 ? (t < .38f ? t * .21f / .38f : Lerp(.21f, 1, (t - .38f) / .43f)) : s;
            Vector3 origin = up * (h * t) + lean * offset;
            Vector3 outwards = Axis(angle + j * 2.4f);
            Vector3 edge = Side(outwards) * (.013f * w);
            Vector3 bend = outwards * Lerp(.12f, .23f, Next());
            Vector3 mid = origin + bend * .43f + up * (.21f * h);
            Vector3 end = origin + bend + up * (h * Lerp(.07f, .31f, Next()));
            Color tint = blade * Lerp(.56f, 1f, t);
            start = vertices.Count;
            Add(origin - edge * .33f, n, tint * .44f, .35f);
            Add(origin + edge * .33f, n, tint * .58f, .43f);
            Add(mid - edge, up - outwards * .54f, tint * .81f, .68f);
            Add(mid + edge, up + outwards * .30f, tint, .83f);
            Add(end, up + outwards, tint * 1.18f, 1);
            Strip(start);
        }

        // 穂は交差した細い紡錘形。接写では左右交互の小穂から芒が上を向く。
        for (int k = 0; k < (level < 3 ? 2 : 1); k++)
        {
            Vector3 span = (k == 0 ? side : axis) * (.0145f * w);
            Vector3 mid = Vector3.Lerp(shoulder, tip, .46f);
            start = vertices.Count;
            Add(shoulder - span * .37f, n, seed * .58f, .78f);
            Add(shoulder + span * .37f, n, seed * .67f, .78f);
            Add(mid - span, up - axis * .37f, seed, 1);
            Add(mid + span, up + axis * .37f, seed * .88f, 1);
            Add(tip, up, seed * 1.35f, 1);
            Strip(start);
        }
        if (level != 0) return;
        for (int k = 0; k < 7; k++)
        {
            Vector3 p = Vector3.Lerp(shoulder, tip, k * .134f);
            Vector3 fan = (k % 2 == 0 ? side : -side);
            start = vertices.Count;
            Add(p, n, seed * .66f, .82f);
            Add(p + fan * .021f + up * .024f, up + fan, seed, 1);
            Add(p + fan * .012f + up * .036f, up, seed * 1.23f, 1);
            Add(p + fan * .033f + up * .083f + lean * .14f, n, seed * 1.34f, 1);
            Strip(start);
        }
    }

    void Rosette()
    {
        float angle = Next() * 2 * PI, scale = Lerp(.80f, 1.10f, Next());
        Color outer = Color.Lerp(Linear(0x255736), Linear(0x51833b), Next());
        Color heart = Color.Lerp(Linear(0x669940), Linear(0xb2c763), Next());
        int segments = level == 0 ? 8 : level == 1 ? 5 : level == 2 ? 3 : 2;
        for (int j = 0; j < 22; j++)
        {
            float inner = j / 21f;
            Vector3 axis = Axis(angle + j * 2.4f + Next() * .26f);
            float radius = scale * Lerp(.395f, .087f, inner) * Lerp(.88f, 1.10f, Next());
            float h = scale * Lerp(.52f, .96f, inner) * Lerp(.90f, 1.08f, Next());
            float tint = Lerp(.76f, 1.12f, Next());
            if ((leafMask[level] & (1 << (j % 4))) == 0) continue;
            Color leaf = Color.Lerp(outer, heart, inner * inner) * tint;
            Vector3 side = Side(axis);
            // 外葉は畝の上で開き、内側の葉は中心を包む。中央の折り目を軸に縁だけを波打たせる。
            int start = vertices.Count;
            for (int k = 0; k <= segments; k++)
            {
                float t = (float)k / segments, arch = Sin(t * PI);
                float spread = radius * (t + (.24f + .45f * inner) * arch);
                float y = h * (t + .22f * arch) - .15f * (1 - inner) * t * t;
                float half = scale * (.152f - .092f * inner) * (.04f + Pow(Max(0, arch), .67f));
                Vector3 p = axis * spread + up * y;
                Vector3 normal = up + axis * (1.3f * t - .76f - inner);
                float curl = half * (.37f + .16f * Sin(k * 2.8f + j));
                Color c = leaf * Lerp(.19f, 1.18f, t);
                Add(p - side * half + up * curl, normal + side * .65f, c * .93f, t);
                if (level <= 2) Add(p, normal, c * 1.26f, t);
                Add(p + side * half + up * (curl * .82f), normal - side * .65f, c, t);
            }
            if (level > 2) Strip(start);
            else for (int k = start; k < vertices.Count - 3; k++)
            {
                if ((k - start) % 3 == 2) continue;
                triangles.Add(k); triangles.Add(k + 1); triangles.Add(k + 3);
                triangles.Add(k + 3); triangles.Add(k + 1); triangles.Add(k + 4);
            }
        }
    }
}
