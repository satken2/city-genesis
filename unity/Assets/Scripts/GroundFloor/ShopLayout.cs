using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shop looks read from Resources/Config/ground_floor.json. Shop coordinates in meters: x to the right seen from the street with 0 at the
/// center, y into the building with 0 at the front line (negative = on the pavement), z up. yaw is counterclockwise from above and 0 faces the street.
/// </summary>
public sealed class GroundFloorConfig
{
    /// <summary>City language to region. A language without an entry uses DefaultRegion.</summary>
    public Dictionary<string, string> regions = new();
    /// <summary>Looks by trade (agent variant) and region. A region without an entry uses DefaultRegion.</summary>
    public Dictionary<int, Dictionary<string, List<ShopLook>>> trades = new();
    /// <summary>Look of a trade without an entry.</summary>
    public ShopLook other;
    public ShopLook vacant;
    /// <summary>Halls of factories by trade (agent variant) and region. A trade without an entry uses worksOther.</summary>
    public Dictionary<int, Dictionary<string, WorksLook>> works = new();
    public WorksLook worksOther, worksVacant;
    /// <summary>Fixtures on the back wall of every hall in use.</summary>
    public List<ShopFixture> worksCommon = new();
    /// <summary>Rooms of offices by trade (agent variant) and region. A trade without an entry uses officeOther.</summary>
    public Dictionary<int, Dictionary<string, OfficeLook>> offices = new();
    public OfficeLook officeOther, officeVacant;
    /// <summary>Finishes of plates and letters with a building's name.</summary>
    public Dictionary<string, NameFinish> finishes = new();
    /// <summary>Names of the emblems in the order of their cells in Resources/Textures/ground-emblems.</summary>
    public List<string> emblems = new();

    public const string DefaultRegion = "*";

    public ShopLook Find(int variant, string language, int tenant)
    {
        var looks = Find(trades, variant, language);
        return looks != null ? looks[(int)((uint)tenant % (uint)looks.Count)] : other;
    }

    public WorksLook FindWorks(int variant, string language) => Find(works, variant, language) ?? worksOther;

    public OfficeLook FindOffice(int variant, string language) => Find(offices, variant, language) ?? officeOther;

    private T Find<T>(Dictionary<int, Dictionary<string, T>> table, int variant, string language) where T : class
    {
        if (!table.TryGetValue(variant, out var byRegion)) return null;
        string region = language != null && regions.TryGetValue(language, out string found) ? found : DefaultRegion;
        return byRegion.TryGetValue(region, out var entry) || byRegion.TryGetValue(DefaultRegion, out entry) ? entry : null;
    }
}

/// <summary>A shop front with the room behind it. Names are models under Models/Ground.</summary>
public sealed class ShopLook
{
    public string front, floor, wall, ceiling;
    /// <summary>Light of the room as RGB; 0-1.</summary>
    public float[] light = { 1f, 1f, 1f };
    /// <summary>Sign background and text colors (#RRGGBB) to choose from, and the emblem beside the name.</summary>
    public string[][] signs;
    public string emblem;
    public List<ShopFixture> items = new();
}

/// <summary>Background and ink (#RRGGBB) of a building's name.</summary>
public sealed class NameFinish
{
    public string back, ink;
    public bool serif;

    public Color Back => Parse(back);
    public Color Ink => Parse(ink);

    private static Color Parse(string value) => ColorUtility.TryParseHtmlString(value, out var color) ? color : Color.white;
}

/// <summary>A hall of a factory, seen through its gate and windows. Names are models under Models/Ground.</summary>
public sealed class WorksLook
{
    /// <summary>Surfaces of the floor, the lower and upper walls, and the beams to choose from.</summary>
    public string[][] paints;
    /// <summary>Light of the hall as RGB; 0-1.</summary>
    public float[] light = { 1f, .98f, .93f };
    /// <summary>Whether an overhead crane runs the length of the hall.</summary>
    public bool crane;
    /// <summary>Background and text colors (#RRGGBB) of the company's board to choose from.</summary>
    public string[][] signs;
    public List<ShopFixture> items = new();
}

/// <summary>The open office on the ground floor of an office building.</summary>
public sealed class OfficeLook
{
    /// <summary>Surfaces of the floor, the side walls, and the back wall to choose from.</summary>
    public string[][] paints;
    /// <summary>Light of the room as RGB; 0-1.</summary>
    public float[] light = { 1f, .98f, .94f };
    public List<ShopFixture> items = new();
}

/// <summary>
/// One line of a look. on:
///   at    count copies from (x, y) every dy. x is the side (-1 left, 0 center, 1 right) and dx the offset from it toward the center.
///   wall  along the side walls facing inward, every pitch between from and to. side: a, b, or both; which wall is a depends on the shop.
///   grid  rows across the room: as many columns at pitch as fit within margin, a row every dy between from and to.
///   row   outward from both sides of the aisle behind the gate, every pitch from its edge plus from, no farther than to from its middle. max per side.
///   aisle one copy at x from the middle of the aisle.
/// from/to/y below 0 inside the room (at, row, aisle: y with back) count from the back wall. Rooms shallower than mind go without. with are placed relative to each copy.
/// </summary>
public sealed class ShopFixture
{
    public string[] m;
    public string on = "at", side = "both";
    public float x, dx, y, dy, z, yaw, pitch = 1f, from, to, inset = .02f, margin;
    public float minw, maxw = 1000f, mind;
    public int count = 1, max = 100;
    public bool back, ceil;
    public List<ShopFixture> with;
}

/// <summary>One placed model in shop coordinates.</summary>
public readonly struct ShopItem
{
    public readonly string model;
    public readonly float x, y, z, yaw;

    public ShopItem(string model, float x, float y, float z, float yaw)
    {
        this.model = model;
        this.x = x;
        this.y = y;
        this.z = z;
        this.yaw = yaw;
    }

    public bool Outdoors => y < 0f;
}

/// <summary>Fits a look to the width and depth of a unit. The same shop always gets the same arrangement.</summary>
public static class ShopLayout
{
    /// <param name="aisle">Middle of the aisle from the center of the room, and half its width. Only halls have one.</param>
    public static List<ShopItem> Place(List<ShopFixture> fixtures, int seed, float width, float depth, float height, (float middle, float half) aisle = default)
    {
        var items = new List<ShopItem>();
        var random = new Sequence((uint)seed);
        int wall = random.Next(2) == 0 ? -1 : 1;
        foreach (var fixture in fixtures)
            if (width >= fixture.minw && width < fixture.maxw && depth >= fixture.mind) Place(fixture, items, ref random, wall, width, depth, height, aisle);
        return items;
    }

    private static void Place(ShopFixture f, List<ShopItem> items, ref Sequence random, int wall, float width, float depth, float height,
        (float middle, float half) aisle)
    {
        float half = width * .5f, z = f.ceil ? height : f.z;
        int index = random.Next(f.m.Length);
        float from = f.from, to = f.to < 0f ? depth + f.to : f.to;
        switch (f.on)
        {
            case "wall":
                for (float y = from + f.pitch * .5f; y < to - f.pitch * .5f + .05f; y += f.pitch)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        if (f.side == "a" && s != wall || f.side == "b" && s == wall) continue;
                        Add(f, items, ref random, ref index, s * (half - f.inset), y, z, -90f * s + f.yaw);
                    }
                break;
            case "grid":
                int columns = Math.Max(1, (int)((width - 2f * f.margin) / f.pitch + 1e-3f));
                float step = f.dx > 0f ? f.pitch : width / columns;
                for (float y = from; y <= to; y += Math.Max(.1f, f.dy))
                    for (int c = 0; c < columns; c++)
                        Add(f, items, ref random, ref index, (c - (columns - 1) * .5f) * step, y, z, f.yaw);
                break;
            case "row":
                float line = f.back ? depth - f.y : f.y;
                for (int s = -1; s <= 1; s += 2)
                {
                    if (f.side == "a" && s != wall || f.side == "b" && s == wall) continue;
                    float end = Math.Min(half - s * aisle.middle, f.to > 0f ? f.to : float.MaxValue), at = aisle.half + from + f.pitch * .5f;
                    for (int i = 0; i < f.max && at + f.pitch * .5f <= end + .01f; i++, at += f.pitch)
                        Add(f, items, ref random, ref index, aisle.middle + s * at, line, z, f.yaw);
                }
                break;
            case "aisle":
                Add(f, items, ref random, ref index, aisle.middle + f.x, f.back ? depth - f.y : f.y, z, f.yaw);
                break;
            default:
                float side = f.x * half - Math.Sign(f.x) * f.dx;
                for (int i = 0; i < f.count; i++)
                    Add(f, items, ref random, ref index, side, (f.back ? depth - f.y : f.y) + i * f.dy, z, f.yaw);
                break;
        }
    }

    private static void Add(ShopFixture f, List<ShopItem> items, ref Sequence random, ref int index, float x, float y, float z, float yaw)
    {
        items.Add(new ShopItem(f.m[index++ % f.m.Length], x, y, z, yaw));
        if (f.with == null) return;
        double angle = yaw * Math.PI / 180.0;
        float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle);
        foreach (var part in f.with)
            items.Add(new ShopItem(part.m[random.Next(part.m.Length)],
                x + part.x * cos - part.y * sin, y + part.x * sin + part.y * cos, z + part.z, yaw + part.yaw));
    }

    /// <summary>Small generator that gives the same sequence on every platform.</summary>
    internal struct Sequence
    {
        private uint state;

        public Sequence(uint seed) => state = (seed + 1u) * 2654435761u | 1u;

        public int Next(int count)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (int)(state % (uint)count);
        }
    }
}
