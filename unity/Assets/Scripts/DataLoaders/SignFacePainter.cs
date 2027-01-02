using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 看板の絵柄を生成する。道路・企業看板と店の看板は全面、玄関の銘板は元の意匠の文字部分だけを描き替える。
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

        public void Clear()
        {
            vertices.Clear();
            colors.Clear();
            uvs.Clear();
            indices.Clear();
        }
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

        return Render(Width, Height, shapes, Texture2D.whiteTexture, text, font);
    }

    // BD_LABEL_ATLAS の升目。元画像の余白を地色として引き延ばし、左の図記号・縁取り・上下の罫線は残す。
    internal const int PlateWidth = 512, PlateHeight = 128;
    internal const int AirportSlot = 20, StationSlot = 29, IconEnd = 134;

    internal static RenderTexture PaintPlate(Texture atlas, int slot, string value)
    {
        var font = UiFontProvider.GetFont(FontSize);
        if (font == null || string.IsNullOrWhiteSpace(value)) return null;
        font.RequestCharactersInTexture(value, FontSize, Style);
        int left = slot switch { AirportSlot or StationSlot or 25 or 26 or 27 => IconEnd, 14 => 112, _ => 22 };
        bool rules = slot is 4 or 5;
        int bottom = rules ? 26 : 17;
        var text = new Builder();
        var color = slot is 19 or 26 ? new Color32(240, 228, 200, 255) : new Color32(245, 245, 237, 255);
        if (!Text(text, font, value, new Vector2((PlateWidth + left - 22) * .5f, 64),
            PlateWidth - left - 42, rules ? 62 : 78, color) || text.indices.Count == 0) return null;
        return Render(PlateWidth, PlateHeight, PlateBackground(slot, left, bottom), atlas, text, font);
    }

    // Resources/Textures/ground-emblems: 4x4 white emblems on transparency, the last cell filled.
    private const int EmblemColumns = 4, SolidCell = EmblemColumns * EmblemColumns - 1;
    private static Texture2D emblems;

    /// <summary>
    /// A shop's sign: an emblem and the name on one line. A narrow sign gives up the emblem, and a name the font cannot write, or none, leaves the emblem
    /// alone in the middle.
    /// </summary>
    internal static RenderTexture PaintShop(string name, Color back, Color ink, int emblem, int width, int height)
    {
        var shapes = new Builder();
        var text = new Builder();
        Emblem(shapes, SolidCell, new Vector2(width * .5f, height * .5f), new Vector2(width, height) * .5f, back);
        var font = UiFontProvider.GetFont(FontSize);
        float natural = TextWidth(font, name);
        float icon = emblem >= 0 ? height * .75f : 0f, size = height * .58f;
        if (natural > 0f)
        {
            float fitted = (width * .9f - icon) / natural;
            if (fitted < height * .3f) { icon = 0f; fitted = width * .92f / natural; }
            size = Mathf.Min(size, fitted);
        }
        float left = (width - natural * size - icon) * .5f;
        if (icon > 0f) Emblem(shapes, emblem, new Vector2(natural > 0f ? left + icon * .38f : width * .5f, height * .5f), Vector2.one * (height * .3f), ink);
        if (natural > 0f) Text(text, font, name, new Vector2(left + icon + natural * size * .5f, height * .5f), natural * size + 1f, size, ink);
        return Render(width, height, shapes, Emblems, text, font);
    }

    /// <summary>A projecting sign with one panel per floor, the lowest floor at the bottom. A name the font cannot write leaves the floor number.</summary>
    internal static RenderTexture PaintFloors(IReadOnlyList<(int floor, string name, Color back, Color ink)> panels, int width, int panelHeight)
    {
        var shapes = new Builder();
        var text = new Builder();
        var font = UiFontProvider.GetFont(FontSize);
        int height = panelHeight * panels.Count;
        shapes.Rect(0, 0, width, height, new Color32(20, 20, 22, 255));
        // Request every glyph before laying out the first panel, as in Paint.
        var all = new System.Text.StringBuilder("0123456789F");
        foreach (var panel in panels) all.Append(panel.name);
        font?.RequestCharactersInTexture(all.ToString(), FontSize, Style);
        for (int i = 0; i < panels.Count; i++)
        {
            var (floor, name, back, ink) = panels[i];
            float bottom = i * panelHeight, margin = panelHeight * .02f;
            shapes.Rect(margin, bottom + margin, width - margin, bottom + panelHeight - margin, back);
            string label = floor + "F";
            float labelSize = panelHeight * .17f, labelWidth = TextWidth(font, label) * labelSize;
            Text(text, font, label, new Vector2(width * .07f + labelWidth * .5f, bottom + panelHeight * .84f), labelWidth + 1f, labelSize, ink);
            var lines = TwoLines(name);
            for (int k = 0; k < lines.Length; k++)
                Text(text, font, lines[k], new Vector2(width * .5f, bottom + panelHeight * (lines.Length == 1 ? .42f : k == 0 ? .56f : .25f)),
                    width * .9f, panelHeight * .26f, ink);
        }
        return Render(width, height, shapes, Texture2D.whiteTexture, text, font);
    }

    /// <summary>A building's name on one line, on a plate with a thin border.</summary>
    internal static RenderTexture PaintName(string name, Color back, Color ink, bool serif, int width, int height)
    {
        var shapes = new Builder();
        var text = new Builder();
        shapes.Rect(0, 0, width, height, back);
        Frame(shapes, height * .05f, Mathf.Max(1f, height * .012f), Color.Lerp(back, ink, .35f), width, height);
        var font = WriteName(text, name, serif, new Vector2(width, height) * .5f, width * .86f, height * .5f, ink);
        return font != null ? Render(width, height, shapes, Texture2D.whiteTexture, text, font) : null;
    }

    /// <summary>A building's name alone, transparent around the letters.</summary>
    internal static RenderTexture PaintLetters(string name, Color ink, bool serif, int width, int height)
    {
        var text = new Builder();
        var font = WriteName(text, name, serif, new Vector2(width, height) * .5f, width * .98f, height * .86f, ink);
        // The same color in the clear part keeps the edges of the letters from darkening.
        return font != null ? Render(width, height, new Builder(), Texture2D.whiteTexture, text, font, new Color(ink.r, ink.g, ink.b, 0f)) : null;
    }

    /// <summary>A board with the building's name at the top and the floor and name of each company below.</summary>
    internal static RenderTexture PaintDirectory(string name, IReadOnlyList<(int floor, string name)> rows, int lines, int width, int height)
    {
        Color head = new Color32(24, 44, 78, 255), paper = new Color32(244, 246, 246, 255), ink = new Color32(34, 36, 40, 255);
        var shapes = new Builder();
        var text = new Builder();
        var font = UiFontProvider.GetFont(FontSize);
        if (font == null) return null;
        // Request every glyph before laying out the first line, as in Paint.
        var all = new System.Text.StringBuilder("0123456789F").Append(name);
        foreach (var row in rows) all.Append(row.name);
        font.RequestCharactersInTexture(all.ToString(), FontSize, Style);
        float top = height * .8f, line = top / (lines + .3f);
        shapes.Rect(0, 0, width, height, new Color32(196, 198, 198, 255));
        shapes.Rect(0, top, width, height, head);
        Text(text, font, name, new Vector2(width * .5f, (top + height) * .5f), width * .86f, height * .11f, Color.white);
        for (int i = 0; i < lines; i++)
        {
            float low = top - line * (i + 1.15f), middle = low + line * .5f;
            shapes.Rect(width * .05f, low + line * .1f, width * .95f, low + line * .9f, paper);
            if (i >= rows.Count) continue;
            string floor = rows[i].floor + "F";
            Text(text, font, floor, new Vector2(width * .14f, middle), width * .13f, line * .42f, head);
            float size = Mathf.Min(line * .46f, width * .68f / Mathf.Max(.01f, TextWidth(font, rows[i].name)));
            Text(text, font, rows[i].name, new Vector2(width * .24f + TextWidth(font, rows[i].name) * size * .5f, middle), width * .68f, size, ink);
        }
        return Render(width, height, shapes, Texture2D.whiteTexture, text, font);
    }

    // Faces of platform boards (PlatformSigns). Every name may be null: what the city has no name for stays blank.
    private static readonly Color StationNavy = new Color32(20, 27, 44, 255), StationInk = new Color32(24, 30, 42, 255),
        StationPaper = new Color32(246, 246, 242, 255), PlateBlue = new Color32(22, 48, 96, 255), BoardAmber = new Color32(255, 176, 50, 255);

    /// <summary>The name of a station above a band in the line's color with the stations to either side. number is 0 for a platform without one.</summary>
    internal static RenderTexture PaintStation(string name, string left, string right, string line, Color color, int number, int width, int height)
    {
        var font = Glyphs(name + left + right + line + "0123456789");
        if (font == null) return null;
        var shapes = new Builder();
        var text = new Builder();
        float band = height * .33f, line0 = height * .035f;
        shapes.Rect(0, 0, width, height, StationPaper);
        shapes.Rect(0, 0, width, band, color);
        if (!Text(text, font, name, new Vector2(width * .5f, height * .67f), width * .72f, height * .40f, StationInk)) return null;
        for (int side = -1; side <= 1; side += 2)
        {
            string stop = side < 0 ? left : right;
            if (string.IsNullOrEmpty(stop)) continue;
            float size = height * .15f, room = width * .36f, wide = Mathf.Min(room, TextWidth(font, stop) * size), edge = width * (.5f + side * .455f);
            Text(text, font, stop, new Vector2(edge - side * (width * .03f + wide * .5f), band * .5f), room, size, Color.white);
            var tip = new Vector2(edge + side * size * .35f, band * .5f);
            foreach (float turn in new[] { -1f, 1f })
            {
                var tail = new Vector2(edge, band * .5f + turn * size * .38f);
                var across = Vector2.Perpendicular((tip - tail).normalized) * line0 * .5f;
                shapes.Quad(tail - across, tip - across, tip + across, tail + across, Color.white);
            }
        }
        if (!string.IsNullOrEmpty(line))
        {
            float size = height * .085f, wide = Mathf.Min(width * .2f, TextWidth(font, line) * size);
            Text(text, font, line, new Vector2(width * .035f + wide * .5f, height * .90f), width * .2f, size, new Color32(90, 96, 106, 255));
        }
        if (number > 0)
        {
            float half = height * .09f;
            var center = new Vector2(width * .965f - half, height * .86f);
            shapes.Rect(center.x - half, center.y - half, center.x + half, center.y + half, StationNavy);
            Text(text, font, number.ToString(), center, half * 1.6f, half * 1.35f, Color.white);
        }
        return Render(width, height, shapes, Texture2D.whiteTexture, text, font);
    }

    /// <summary>The number of a platform and the lines at it with where they head.</summary>
    internal static RenderTexture PaintPlatformGuide(int number, IReadOnlyList<(Color color, string line, string bound)> rows, int width, int height)
    {
        var all = new System.Text.StringBuilder("0123456789");
        foreach (var row in rows) all.Append(row.line).Append(row.bound);
        var font = Glyphs(all.ToString());
        if (font == null) return null;
        var shapes = new Builder();
        var text = new Builder();
        shapes.Rect(0, 0, width, height, StationNavy);
        float left = width * .03f;
        if (number > 0)
        {
            shapes.Rect(0, 0, height, height, StationPaper);
            Text(text, font, number.ToString(), Vector2.one * (height * .5f), height * .86f, height * .68f, StationNavy);
            left = height + width * .025f;
        }
        float pitch = (float)height / Mathf.Max(1, rows.Count), size = Mathf.Min(height * .36f, pitch * .62f), right = width * .975f;
        for (int i = 0; i < rows.Count; i++)
        {
            float middle = height - pitch * (i + .5f), chip = size * 1.05f;
            shapes.Rect(left, middle - chip * .5f, left + chip, middle + chip * .5f, rows[i].color);
            float from = left + chip + width * .02f, room = (right - from) * .48f;
            Left(text, font, rows[i].line, from, middle, room, size, Color.white);
            Right(text, font, rows[i].bound, right, middle, room, size, Color.white);
        }
        return Render(width, height, shapes, Texture2D.whiteTexture, text, font);
    }

    /// <summary>The next departures, lit on black, with room for the given number of lines. number is the platform, or 0 to leave it out.</summary>
    internal static RenderTexture PaintDepartures(IReadOnlyList<(Color color, string line, string bound, string time, int number)> rows, int lines, int width, int height)
    {
        var all = new System.Text.StringBuilder("0123456789");
        foreach (var row in rows) all.Append(row.line).Append(row.bound).Append(row.time);
        var font = Glyphs(all.ToString());
        if (font == null) return null;
        var shapes = new Builder();
        var text = new Builder();
        shapes.Rect(0, 0, width, height, new Color32(6, 7, 8, 255));
        float pitch = (float)height / lines, size = pitch * .66f;
        for (int i = 0; i < Mathf.Min(lines, rows.Count); i++)
        {
            float middle = height - pitch * (i + .5f);
            // Line colors are made for paint; lit ones have to be bright.
            Color.RGBToHSV(rows[i].color, out float hue, out float saturation, out _);
            Left(text, font, rows[i].line, width * .02f, middle, width * .30f, size, Color.HSVToRGB(hue, Mathf.Min(saturation, .75f), 1f));
            Left(text, font, rows[i].bound, width * .35f, middle, width * (rows[i].number > 0 ? .38f : .42f), size, BoardAmber);
            bool numbered = rows[i].number > 0;
            Right(text, font, rows[i].time, width * (numbered ? .88f : .98f), middle, width * (numbered ? .13f : .19f), size, BoardAmber);
            if (numbered) Right(text, font, rows[i].number.ToString(), width * .98f, middle, width * .07f, size, Color.white);
        }
        return Render(width, height, shapes, Texture2D.whiteTexture, text, font);
    }

    /// <summary>Over the gates: each platform with a line at it and where it heads, side by side.</summary>
    internal static RenderTexture PaintGates(IReadOnlyList<(int number, Color color, string line, string bound)> cells, int width, int height)
    {
        var all = new System.Text.StringBuilder("0123456789");
        foreach (var cell in cells) all.Append(cell.line).Append(cell.bound);
        var font = Glyphs(all.ToString());
        if (font == null) return null;
        var shapes = new Builder();
        var text = new Builder();
        shapes.Rect(0, 0, width, height, StationNavy);
        float pitch = (width - height * .2f) / Mathf.Max(2, cells.Count), half = height * .29f;
        for (int i = 0; i < cells.Count; i++)
        {
            float left = height * .2f + pitch * i, bar = left + half * 2f + height * .09f, from = bar + height * .14f, room = left + pitch - height * .12f - from;
            shapes.Rect(left, height * .5f - half, left + half * 2f, height * .5f + half, StationPaper);
            Text(text, font, cells[i].number.ToString(), new Vector2(left + half, height * .5f), half * 1.7f, half * 1.5f, StationNavy);
            shapes.Rect(bar, height * .23f, bar + height * .07f, height * .77f, cells[i].color);
            bool alone = string.IsNullOrEmpty(cells[i].bound);
            Left(text, font, cells[i].line, from, height * (alone ? .5f : .65f), room, height * .25f, Color.white);
            if (!alone) Left(text, font, cells[i].bound, from, height * .34f, room, height * .18f, Color.white);
        }
        return Render(width, height, shapes, Texture2D.whiteTexture, text, font);
    }

    /// <summary>The lines of a station, each with its color.</summary>
    internal static RenderTexture PaintRoutes(IReadOnlyList<(Color color, string line)> lines, int width, int height)
    {
        var all = new System.Text.StringBuilder();
        foreach (var line in lines) all.Append(line.line);
        var font = Glyphs(all.ToString());
        if (font == null) return null;
        var shapes = new Builder();
        var text = new Builder();
        shapes.Rect(0, 0, width, height, StationNavy);
        float size = height * .58f, x = height * .4f;
        foreach (var (color, line) in lines)
        {
            if (string.IsNullOrEmpty(line)) continue;
            float wide = TextWidth(font, line) * size;
            if (x + size * 1.3f + wide > width) break;
            shapes.Rect(x, height * .5f - size * .5f, x + size * .55f, height * .5f + size * .5f, color);
            Left(text, font, line, x + size * .85f, height * .5f, width, size, Color.white);
            x += size * 1.7f + wide;
        }
        return Render(width, height, shapes, Texture2D.whiteTexture, text, font);
    }

    /// <summary>A diagram of each line around a station: its stops in order, with the one at index here set off. Stops without a name keep their mark.</summary>
    internal static RenderTexture PaintLines(IReadOnlyList<(Color color, string line, IReadOnlyList<string> stops, int here)> lines, int width, int height)
    {
        var all = new System.Text.StringBuilder();
        foreach (var line in lines)
        {
            all.Append(line.line);
            foreach (string stop in line.stops) all.Append(stop);
        }
        var font = Glyphs(all.ToString());
        if (font == null) return null;
        var shapes = new Builder();
        var text = new Builder();
        shapes.Rect(0, 0, width, height, StationPaper);
        float pitch = (float)height / Mathf.Max(1, lines.Count), size = Mathf.Min(pitch * .30f, height * .15f), from = width * .20f, to = width * .97f;
        for (int i = 0; i < lines.Count; i++)
        {
            var (color, line, stops, here) = lines[i];
            float middle = height - pitch * (i + .40f), step = (to - from) / stops.Count, half = size * .16f;
            Left(text, font, line, width * .02f, middle, width * .15f, size * 1.1f, StationInk);
            shapes.Rect(from, middle - half, to, middle + half, color);
            for (int k = 0; k < stops.Count; k++)
            {
                float x = from + step * (k + .5f), ring = size * (k == here ? .52f : .40f);
                shapes.Rect(x - ring, middle - ring, x + ring, middle + ring, color);
                shapes.Rect(x - ring * .58f, middle - ring * .58f, x + ring * .58f, middle + ring * .58f, k == here ? StationNavy : StationPaper);
                if (!string.IsNullOrEmpty(stops[k])) Text(text, font, stops[k], new Vector2(x, middle - size * 1.15f), step * .92f, size * .82f, StationInk);
            }
        }
        return Render(width, height, shapes, Texture2D.whiteTexture, text, font);
    }

    /// <summary>The name of a station on a tall plate: one character above the other in scripts written so, otherwise turned on its side.</summary>
    internal static RenderTexture PaintPost(string name, int width, int height)
    {
        var font = Glyphs(name);
        if (font == null || string.IsNullOrWhiteSpace(name)) return null;
        var shapes = new Builder();
        var text = new Builder();
        shapes.Rect(0, 0, width, height, PlateBlue);
        Frame(shapes, width * .05f, width * .03f, Color.white, width, height);
        if (name[0] >= FirstIdeographic && name.Length <= 8)
        {
            float pitch = Mathf.Min(height * .9f / name.Length, width * 1.25f), size = Mathf.Min(width * .66f, pitch * .86f), top = (height + pitch * name.Length) * .5f;
            for (int i = 0; i < name.Length; i++)
                if (!Text(text, font, name[i].ToString(), new Vector2(width * .5f, top - pitch * (i + .5f)), width * .8f, size, Color.white)) return null;
        }
        else
        {
            if (!Text(text, font, name, new Vector2(height * .5f, width * .5f), height * .88f, width * .52f, Color.white)) return null;
            for (int i = 0; i < text.vertices.Count; i++) text.vertices[i] = new Vector3(text.vertices[i].y, height - text.vertices[i].x);
        }
        return Render(width, height, shapes, Texture2D.whiteTexture, text, font);
    }

    /// <summary>A picture out of a shared image with a name on the strip left for it at the bottom (strip is its share of the height).</summary>
    internal static RenderTexture PaintPoster(Texture image, Rect uv, string name, float strip, int width, int height)
    {
        var font = Glyphs(name);
        if (font == null || image == null) return null;
        var picture = new Builder();
        var text = new Builder();
        picture.Quad(Vector2.zero, new(width, 0), new(width, height), new(0, height), Color.white,
            uv.min, new(uv.xMax, uv.yMin), uv.max, new(uv.xMin, uv.yMax));
        return Text(text, font, name, new Vector2(width * .5f, height * strip * .5f), width * .86f, height * strip * .46f, StationInk)
            ? Render(width, height, picture, image, text, font) : null;
    }

    /// <summary>Paint on the floor where a door stops: two lines to queue between, an arrow to the track at the top, and the door's label. Clear around them.</summary>
    internal static RenderTexture PaintBoarding(string label, Color color, int width, int height)
    {
        var font = Glyphs(label);
        if (font == null) return null;
        var shapes = new Builder();
        var text = new Builder();
        Color paint = new Color32(236, 236, 228, 255);
        foreach (float x in new[] { .09f, .91f }) shapes.Rect(width * (x - .03f), height * .03f, width * (x + .03f), height * .97f, paint);
        shapes.Triangle(new(width * .33f, height * .83f), new(width * .67f, height * .83f), new(width * .5f, height * .95f), paint);
        shapes.Rect(width * .22f, height * .53f, width * .78f, height * .78f, color);
        return Text(text, font, label, new Vector2(width * .5f, height * .655f), width * .48f, height * .15f, Color.white)
            ? Render(width, height, shapes, Texture2D.whiteTexture, text, font, new Color(paint.r, paint.g, paint.b, 0f)) : null;
    }

    private const char FirstIdeographic = '\u2E80';

    /// <summary>The usual font with every letter of a face requested before any is laid out, as in Paint. Null without a font.</summary>
    private static Font Glyphs(string letters)
    {
        var font = UiFontProvider.GetFont(FontSize);
        if (font != null) font.RequestCharactersInTexture(letters ?? "", FontSize, Style);
        return font;
    }

    private static void Left(Builder text, Font font, string value, float x, float y, float room, float size, Color color)
    {
        if (string.IsNullOrEmpty(value)) return;
        Text(text, font, value, new Vector2(x + Mathf.Min(room, TextWidth(font, value) * size) * .5f, y), room, size, color);
    }

    private static void Right(Builder text, Font font, string value, float x, float y, float room, float size, Color color)
    {
        if (string.IsNullOrEmpty(value)) return;
        Text(text, font, value, new Vector2(x - Mathf.Min(room, TextWidth(font, value) * size) * .5f, y), room, size, color);
    }

    /// <summary>Lay out a name in a serif font of the OS when one has all its letters, otherwise in the usual font. Null when neither can write it.</summary>
    private static Font WriteName(Builder text, string name, bool serif, Vector2 center, float maxWidth, float height, Color ink)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (serif)
            foreach (var font in UiFontProvider.Serif(FontSize))
                if (Write(font)) return font;
        var usual = UiFontProvider.GetFont(FontSize);
        return usual != null && Write(usual) ? usual : null;

        bool Write(Font font)
        {
            font.RequestCharactersInTexture(name, FontSize, Style);
            text.Clear();
            return Text(text, font, name, center, maxWidth, height, ink) && text.indices.Count > 0;
        }
    }

    private static Texture2D Emblems => emblems != null ? emblems : emblems = Resources.Load<Texture2D>("Textures/ground-emblems");

    private static void Emblem(Builder shapes, int cell, Vector2 center, Vector2 half, Color color)
    {
        const float step = 1f / EmblemColumns;
        var uv = new Vector2(cell % EmblemColumns * step, 1f - (cell / EmblemColumns + 1) * step);
        // The filled cell is sampled at its center, away from its edges.
        float inset = cell == SolidCell ? step * .5f : 0f, span = step - inset * 2f;
        uv += Vector2.one * inset;
        shapes.Quad(center - half, center + new Vector2(half.x, -half.y), center + half, center + new Vector2(-half.x, half.y), color,
            uv, uv + new Vector2(span, 0f), uv + new Vector2(span, span), uv + new Vector2(0f, span));
    }

    /// <summary>Width of a line at a height of 1, or 0 when it cannot be written.</summary>
    private static float TextWidth(Font font, string value)
    {
        if (font == null || string.IsNullOrWhiteSpace(value)) return 0f;
        font.RequestCharactersInTexture(value, FontSize, Style);
        var scratch = new Builder();
        if (!Text(scratch, font, value, Vector2.zero, float.MaxValue, FontSize, Color.white) || scratch.vertices.Count == 0) return 0f;
        float width = 0f;
        foreach (char c in value)
            if (font.GetCharacterInfo(c, out var glyph, FontSize, Style)) width += glyph.advance;
        return width / FontSize;
    }

    /// <summary>Break a long name at the space nearest its middle, or at the middle in a script written without spaces.</summary>
    private static string[] TwoLines(string name)
    {
        if (name.Length <= 4) return new[] { name };
        int middle = name.Length / 2, at = -1;
        for (int i = 1; i < name.Length - 1; i++)
            if (name[i] == ' ' && (at < 0 || Mathf.Abs(i - middle) < Mathf.Abs(at - middle))) at = i;
        if (at > 0) return new[] { name.Substring(0, at), name.Substring(at + 1) };
        return name[middle] < FirstIdeographic ? new[] { name } : new[] { name.Substring(0, (name.Length + 1) / 2), name.Substring((name.Length + 1) / 2) };
    }

    private static Builder PlateBackground(int slot, int left, int bottom)
    {
        var back = new Builder();
        var uv = new Vector2(slot % 2 * .5f, 1f - (slot / 2 + 1) / 16f);
        back.Quad(Vector2.zero, new(PlateWidth, 0), new(PlateWidth, PlateHeight), new(0, PlateHeight),
            Color.white, uv, uv + new Vector2(.5f, 0), uv + new Vector2(.5f, 1f/16f), uv + new Vector2(0, 1f/16f));
        var fill = uv + new Vector2((PlateWidth - 24f) / 1024f, 64f / 2048f);
        back.Quad(new(left, bottom), new(PlateWidth - 20, bottom), new(PlateWidth - 20, PlateHeight - bottom),
            new(left, PlateHeight - bottom), Color.white, fill, fill, fill, fill);
        return back;
    }

    private static RenderTexture Render(int width, int height, Builder shapes, Texture background, Builder text, Font font, Color clear = default)
    {
        var target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
        {
            name = "SignFace", useMipMap = true, autoGenerateMips = false,
            wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4,
        };
        if (!target.Create()) { Object.Destroy(target); return null; }
        DrawFace(target, shapes, background, text, font, clear);
        return target;
    }

    private static void DrawFace(RenderTexture target, Builder shapes, Texture background, Builder text, Font font, Color clear = default)
    {
        var previous = RenderTexture.active;
        RenderTexture.active = target;
        GL.PushMatrix();
        try
        {
            GL.LoadPixelMatrix(0, target.width, 0, target.height);
            GL.Clear(false, true, clear);
            if (shapes.indices.Count > 0) Draw(shapes, background, Vector4.zero);
            if (text.indices.Count > 0) Draw(text, font.material.mainTexture, new Vector4(1f, 1f, 1f, 0f));
        }
        finally
        {
            GL.PopMatrix();
            RenderTexture.active = previous;
        }
        target.GenerateMips();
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

    private static void Frame(Builder builder, float inset, float thickness, Color color, float width = Width, float height = Height)
    {
        float x0 = inset, y0 = inset, x1 = width - inset, y1 = height - inset;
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
            // 未割当の文字や1文字ずつ描けないサロゲートに、OSが代替記号を返す場合もある。
            if (char.GetUnicodeCategory(value[i]) is System.Globalization.UnicodeCategory.OtherNotAssigned
                or System.Globalization.UnicodeCategory.Surrogate || !font.HasCharacter(value[i])
                || !font.GetCharacterInfo(value[i], out glyphs[i], FontSize, Style)) return false;
            width += glyphs[i].advance;
            // 欠字でも寸法がゼロの字形が返ることがある。一部だけ消えた名前は表示しない。
            if (glyphs[i].maxY <= glyphs[i].minY || glyphs[i].maxX <= glyphs[i].minX)
            {
                if (!char.IsWhiteSpace(value[i])) return false;
                continue;
            }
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
