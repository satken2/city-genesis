using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using static UnityEngine.Mathf;

/// <summary>同じ株の候補から画質と距離に応じた葉だけを作る。地形に依存しないので全域で共有できる。</summary>
internal sealed class GroundGrassMesh
{
    internal const int Size = 4;
    internal const int Levels = 5;
    internal readonly Mesh[] meshes = new Mesh[Levels];
    internal readonly float shadowDistance, distance;
    readonly float reach;
    readonly bool fine, low, lush, dry;
    readonly Color dark, green, straw;
    readonly List<Vector3> vertices = new(), normals = new();
    readonly List<Color32> colors = new();
    readonly List<Vector2> roots = new();
    readonly List<int> indices = new();

    // 同じ区画のすべての段階で乱数の消費順を固定する。葉を省いたときも次の株の位置が変わらない。
    uint state;
    float Next()
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0xffffff) / 16777216f;
    }

    internal GroundGrassMesh(int cover, GraphicsQuality quality)
    {
        fine = quality == GraphicsQuality.High;
        low = quality == GraphicsQuality.Low;
        (reach, shadowDistance, distance) = fine ? (1.16f, 25f, 65f) : low ? (.62f, 9f, 46f) : (.90f, 16f, 57f);
        lush = cover == Constants.GROUND_COVER_LUSH;
        dry = cover == Constants.GROUND_COVER_SEMI_ARID;
        (dark, green, straw) = Palette(cover);
    }

    static Color Linear(int rgb) => ((Color)new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255)).linear;

    static (Color dark, Color green, Color straw) Palette(int cover) => cover switch
    {
        Constants.GROUND_COVER_LUSH => (Linear(0x284c2b), Linear(0x60863d), Linear(0xb1a440)),
        Constants.GROUND_COVER_SEMI_ARID => (Linear(0x644a2e), Linear(0xb67e29), Linear(0xe7bd56)),
        _ => (Linear(0x435729), Linear(0x859835), Linear(0xd1b66a))
    };

    static float StrawMix(bool dry) => dry ? .96f : .55f;

    // 株ごとの黄みは一様乱数の3乗で重み付けするため、遠景ではその期待値 1/4 を使う。
    // 半乾燥地は株の間に土が多く露出する。
    internal static Vector4 DistantTint(GroundCoverProfile ground)
    {
        if (!ground.HasGrass) return Vector4.zero;
        bool dry = ground.groundCover == Constants.GROUND_COVER_SEMI_ARID;
        var (dark, green, straw) = Palette(ground.groundCover);
        var color = Color.Lerp(Color.Lerp(dark, green, .5f), straw, .25f * StrawMix(dry));
        color.a = dry ? .25f : 1f;
        return color;
    }

    internal int Level(float meters, float projection)
    {
        float d = meters * projection / reach;
        return d < 4.7f ? 0 : d < 8f ? 1 : d < 13f ? 2 : d < 21f ? 3 : 4;
    }

    static readonly float[] tallKeep = { 1, .74f, .405f, .16f, .054f };
    static readonly float[] tallFine = { 1, .91f, .62f, .34f, .10f };
    static readonly float[] underKeep = { 1, .40f, .129f, .042f, .012f };
    static readonly float[] underFine = { 1, .43f, .22f, .078f, .02f };
    static readonly float[] tallWidth = { 1, 1.31f, 2.22f, 3.89f, 6.2f };
    static readonly float[] underWidth = { 1, 1.7f, 3.14f, 4.55f, 6.9f };

    // 先に粗い段階を用意し、高精細な段階を準備している間も近景に穴を開けない。
    internal IEnumerator Build()
    {
        for (int level = Levels - 1; level >= 0; level--)
        {
            state = 0x95618eu;
            for (int layer = 0; layer < 2; layer++)
            {
                bool small = layer == 1;
                int density = small ? (dry ? 22 : 132) : (lush ? 76 : dry ? 36 : 64);
                int count = density * Size * Size;
                float keep = small ? (fine ? underFine : underKeep)[level] : (fine ? tallFine : tallKeep)[level];
                float width = fine ? Min(small ? 3.5f : 4.5f, 1f / Pow(keep, small ? .53f : .92f))
                    : (small ? underWidth : tallWidth)[level];
                // 低画質は距離段階が早く進む。中景で残した葉が太い三角形に見えない幅に抑える。
                if (low) width = Min(3.35f, width * 1.16f);
                for (int i = 0; i < count; i++)
                {
                    Clump(level, small, keep, width);
                    if (i % 128 == 127) yield return RenderWorkScheduler.Continue;
                }
            }
            var mesh = new Mesh { name = $"Grass {level}", indexFormat = vertices.Count >= 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, roots);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0);
            mesh.UploadMeshData(true);
            meshes[level] = mesh;
            vertices.Clear(); normals.Clear(); roots.Clear(); colors.Clear(); indices.Clear();
            yield return RenderWorkScheduler.Continue;
        }
        vertices.TrimExcess(); normals.TrimExcess(); roots.TrimExcess(); colors.TrimExcess(); indices.TrimExcess();
    }

    void Clump(int level, bool small, float keep, float widthScale)
    {
        var center = new Vector3(Next() - .5f, 0, Next() - .5f) * Size;
        float height = (small ? .123f : lush ? .247f : dry ? .48f : .43f) * Lerp(.72f, 1.24f, Next());
        bool broad = Next() < (lush ? .55f : small ? .18f : .0f);
        bool seeds = Next() < (dry ? .24f : .095f) && !lush && !small;
        var color = Color.Lerp(Color.Lerp(dark, green, Next()), straw, Pow(Next(), 3) * StrawMix(dry));
        float radius = small ? .055f : lush ? .127f : .071f;
        int blades = small ? 6 : lush ? 18 : 14;
        for (int j = 0; j < blades; j++)
        {
            float angle = Next() * 2 * PI, r = Next(), w = Next(), tint = Next();
            bool ear = seeds && j < 2;
            float probability = ear ? Min(1, keep * 2.15f) : keep;
            if (Next() > probability * (low ? .60f : 1)) continue;
            var axis = new Vector3(Cos(angle), 0, Sin(angle));
            var root = center + axis * (radius * r);
            var fan = axis * (r * (ear ? .3f : small || lush ? 1.27f : .69f));
            float h = height * (ear ? 1.45f : 1.16f - r * r * .39f);
            float width = (broad ? .0106f : .0065f) * Lerp(.55f, 1.27f, w) * (ear ? .5f : widthScale);
            int points = level == 0 || (fine && !small && level == 1) ? 7 : level == 4 || (small && level >= 2) ? 3 : 5;
            Blade(root, axis, fan, h, width, color * Lerp(.60f, 1.25f, tint), broad, ear && (fine || level < 3), points);
        }
    }

    void Blade(Vector3 root, Vector3 axis, Vector3 fan, float height, float width, Color color, bool broad, bool ear, int points)
    {
        int start = vertices.Count;
        Vector3 up = Vector3.up, side = new Vector3(-axis.z, 0, axis.x);
        Vector3 span = side * width, drift = Vector3.right * (lush ? .07f : .22f);
        Vector3 tip = root + (up * (1 - .35f * Min(1, fan.sqrMagnitude)) + fan + drift) * height;
        Vector3 mid = root + (up * .58f + fan * .24f + drift * .33f) * height;
        Vector3 n = up + fan * .89f + axis * .28f;
        Color light = color * new Color(1.32f, 1.15f, .89f);
        // UV はその葉の根元。全頂点を同じ高さ・生え際の重みで変形し、路肩で先端だけを浮かせない。
        void Add(Vector3 position, Vector3 normal, Color c, float transmission)
        {
            vertices.Add(position); normals.Add(normal.normalized);
            roots.Add(new Vector2(root.x, root.z));
            c.a = transmission; colors.Add(c);
        }
        Add(root - span, up + fan, color * .21f, .18f);
        Add(root + span, up + fan, color * .21f, .18f);
        if (points >= 5)
        {
            Vector3 curl = span * (broad ? 1.4f : .68f);
            Add(mid - curl, n - axis * .23f, color * .86f, .69f);
            Add(mid + curl, n + axis * .23f, color, .76f);
        }
        if (points == 7)
        {
            Vector3 shoulder = root + (up * .78f + fan * .59f + drift * .68f) * height;
            Vector3 crest = span * (broad ? 1.06f : .4f);
            Add(shoulder - crest, n - axis * .28f, color * .96f, .88f);
            Add(shoulder + crest, n + axis * .20f, light, .96f);
        }
        Add(tip, up + fan * .35f, light, 1);
        for (int i = start; i < start + points - 2; i++) Triangle(i);
        if (!ear) return;
        Vector3 stem = (tip - mid).normalized;
        Color seed = new Color(.64f, .43f, .14f);
        for (int i = 0; i < 2; i++)
        {
            int k = vertices.Count;
            Vector3 t = (i == 0 ? side : axis) * .004f;
            Add(tip - stem * .025f, up, seed * .54f, 1);
            Add(tip - t, n, seed, 1);
            Add(tip + t, n, seed, 1);
            Add(tip + stem * .06f, up, seed * 1.2f, 1);
            Triangle(k); Triangle(k + 1);
        }
    }

    void Triangle(int i)
    {
        indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
    }
}
