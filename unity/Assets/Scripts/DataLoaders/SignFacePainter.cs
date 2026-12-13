using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Paints sign faces into textures that replace the models' fixed face images over the same 0–1 UV frame (2:1, text upright).
/// Text uses UiFontProvider's OS fonts with glyphs placed one by one and no shaping, which suits the generated names
/// (Latin, Cyrillic, CJK, Hangul). A text with a glyph the font lacks paints nothing, so the sign keeps its fixed image.
/// Faces are painted at about twice the size they usually show and mipmapped, which keeps edges smooth without multisampling.
/// </summary>
public static class SignFacePainter
{
    public const int Width = 1024, Height = 512;
    private const int FontSize = 64;
    private const FontStyle Style = FontStyle.Bold;

    private static readonly Color GuideBlue = new Color32(0, 85, 184, 255);
    private static readonly Color GuideGreen = new Color32(0, 122, 72, 255);
    private static readonly (Color back, Color text)[] Palette =
    {
        (new Color32(255, 255, 255, 255), new Color32(27, 54, 93, 255)),
        (new Color32(200, 16, 46, 255), new Color32(255, 255, 255, 255)),
        (new Color32(255, 209, 0, 255), new Color32(30, 30, 30, 255)),
        (new Color32(27, 54, 93, 255), new Color32(255, 255, 255, 255)),
        (new Color32(0, 132, 61, 255), new Color32(255, 255, 255, 255)),
        (new Color32(232, 119, 34, 255), new Color32(255, 255, 255, 255)),
    };
    public static int PaletteCount => Palette.Length;

    private sealed class Builder
    {
        public readonly List<Vector3> vertices = new();
        public readonly List<Color> colors = new();
        public readonly List<Vector2> uvs = new();
        public readonly List<int> indices = new();

        public void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color, Vector2 ua = default, Vector2 ub = default, Vector2 uc = default, Vector2 ud = default)
        {
            int start = vertices.Count;
            Color linear = Linear(color);
            foreach (var (p, uv) in new[] { (a, ua), (b, ub), (c, uc), (d, ud) })
            {
                vertices.Add(p);
                colors.Add(linear);
                uvs.Add(uv);
            }
            indices.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
        }

        public void Rect(float x0, float y0, float x1, float y1, Color color)
            => Quad(new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1), color);

        public void Triangle(Vector2 a, Vector2 b, Vector2 c, Color color) => Quad(a, b, c, c, color);
    }

    private static Material material;
    private static Mesh mesh;

    /// <summary>A new texture owned by the caller, or null when the content cannot be painted.</summary>
    public static RenderTexture Paint(SignBoards.Content content)
    {
        var font = UiFontProvider.GetFont(FontSize);
        if (font == null) return null;
        // Request every glyph before reading any: a request can rebuild the font texture and move earlier glyphs.
        font.RequestCharactersInTexture(string.Concat(content.arms) + content.name + content.distance + "m", FontSize, Style);
        var shapes = new Builder();
        var text = new Builder();
        bool painted = content.kind == SignBoards.Kind.Billboard
            ? Billboard(content, font, shapes, text)
            : Guide(content, font, shapes, text);
        if (!painted) return null;

        var target = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
        {
            name = "SignFace", useMipMap = true, autoGenerateMips = false,
            wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4,
        };
        target.Create();
        var previous = RenderTexture.active;
        RenderTexture.active = target;
        GL.PushMatrix();
        GL.LoadPixelMatrix(0, Width, 0, Height);
        GL.Clear(false, true, Color.clear);
        Draw(shapes, Texture2D.whiteTexture, Vector4.zero);
        // Font textures hold only alpha; adding white to the sample makes the vertex color the text color, as uGUI does.
        Draw(text, font.material.mainTexture, new Vector4(1f, 1f, 1f, 0f));
        GL.PopMatrix();
        RenderTexture.active = previous;
        target.GenerateMips();
        return target;
    }

    /// <summary>Junction diagram like a Japanese guide sign: the approach from below, arrows for the existing arms, a district at each arrow's end.</summary>
    private static bool Guide(SignBoards.Content content, Font font, Builder shapes, Builder text)
    {
        var white = Color.white;
        shapes.Rect(0, 0, Width, Height, content.kind == SignBoards.Kind.GuideGreen ? GuideGreen : GuideBlue);
        Frame(shapes, 16f, 10f, white);
        var junction = new Vector2(Width * 0.5f, 250f);
        const float half = 22f;
        shapes.Rect(junction.x - half, 60f, junction.x + half, junction.y + half, white);
        if (content.arms[0] != null) Arrow(shapes, junction, Vector2.left, 172f, half, white);
        if (content.arms[1] != null) Arrow(shapes, junction, Vector2.up, 80f, half, white);
        if (content.arms[2] != null) Arrow(shapes, junction, Vector2.right, 172f, half, white);
        return Text(text, font, content.arms[0], new Vector2(153f, junction.y), 226f, 64f, white)
            && Text(text, font, content.arms[1], new Vector2(junction.x, 445f), 600f, 76f, white)
            && Text(text, font, content.arms[2], new Vector2(Width - 153f, junction.y), 226f, 64f, white)
            && Text(text, font, content.distance + "m", new Vector2(880f, 100f), 200f, 44f, white);
    }

    private static bool Billboard(SignBoards.Content content, Font font, Builder shapes, Builder text)
    {
        var (back, color) = Palette[content.palette];
        shapes.Rect(0, 0, Width, Height, back);
        return Text(text, font, content.name, new Vector2(Width * 0.5f, Height * 0.5f), Width - 120f, 150f, color);
    }

    private static void Frame(Builder builder, float inset, float thickness, Color color)
    {
        float x0 = inset, y0 = inset, x1 = Width - inset, y1 = Height - inset;
        builder.Rect(x0, y0, x1, y0 + thickness, color);
        builder.Rect(x0, y1 - thickness, x1, y1, color);
        builder.Rect(x0, y0, x0 + thickness, y1, color);
        builder.Rect(x1 - thickness, y0, x1, y1, color);
    }

    private static void Arrow(Builder builder, Vector2 from, Vector2 direction, float shaft, float half, Color color)
    {
        var side = new Vector2(-direction.y, direction.x);
        var end = from + direction * shaft;
        builder.Quad(from - side * half, end - side * half, end + side * half, from + side * half, color);
        builder.Triangle(end - side * half * 2.4f, end + direction * half * 2.9f, end + side * half * 2.4f, color);
    }

    /// <summary>Lay out one line centered on center, height px tall, shrunk to fit maxWidth. False when the font lacks a glyph.</summary>
    private static bool Text(Builder builder, Font font, string value, Vector2 center, float maxWidth, float height, Color color)
    {
        if (string.IsNullOrEmpty(value)) return true;
        var glyphs = new CharacterInfo[value.Length];
        float width = 0f, top = float.MinValue, bottom = float.MaxValue;
        for (int i = 0; i < value.Length; i++)
        {
            if (!font.GetCharacterInfo(value[i], out glyphs[i], FontSize, Style)) return false;
            width += glyphs[i].advance;
            if (glyphs[i].maxY <= glyphs[i].minY) continue;
            top = Mathf.Max(top, glyphs[i].maxY);
            bottom = Mathf.Min(bottom, glyphs[i].minY);
        }
        if (width <= 0f || top <= bottom) return true;
        float scale = Mathf.Min(height / FontSize, maxWidth / width);
        float x = center.x - width * scale * 0.5f;
        float baseline = center.y - (top + bottom) * 0.5f * scale;
        foreach (var glyph in glyphs)
        {
            float left = x + glyph.minX * scale, right = x + glyph.maxX * scale;
            float lower = baseline + glyph.minY * scale, upper = baseline + glyph.maxY * scale;
            builder.Quad(new Vector2(left, lower), new Vector2(right, lower), new Vector2(right, upper), new Vector2(left, upper), color,
                glyph.uvBottomLeft, glyph.uvBottomRight, glyph.uvTopRight, glyph.uvTopLeft);
            x += glyph.advance * scale;
        }
        return true;
    }

    private static void Draw(Builder builder, Texture texture, Vector4 sampleAdd)
    {
        if (builder.indices.Count == 0) return;
        if (material == null) material = new Material(Shader.Find("UI/Default")) { name = "SignFacePainter" };
        if (mesh == null) { mesh = new Mesh { name = "SignFacePainter" }; mesh.MarkDynamic(); }
        mesh.Clear();
        mesh.SetVertices(builder.vertices);
        mesh.SetColors(builder.colors);
        mesh.SetUVs(0, builder.uvs);
        mesh.SetTriangles(builder.indices, 0);
        material.mainTexture = texture;
        material.SetVector("_TextureSampleAdd", sampleAdd);
        material.SetPass(0);
        Graphics.DrawMeshNow(mesh, Matrix4x4.identity);
    }

    /// <summary>UI/Default takes vertex colors as they are, so convert to the project's linear space.</summary>
    private static Color Linear(Color color) => QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color;
}
