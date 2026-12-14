using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.OverlayNG;
using UnityEngine;

public static partial class OpenSpaceLayout
{
    /// <summary>棟の外形は頂点0→1が玄関側。棟を移動しても、校庭と通路はその外形を避けて作り直す。</summary>
    public static Plan CreateCampus(Vector2[] site, IReadOnlyList<Vector2[]> wings, bool elementary,
        float visualVariant2, float visualVariant3, IReadOnlyDictionary<string, Vector2> sizes)
    {
        var plan = new Plan { Polygon = site };
        if (site == null || site.Length < 3) return plan;
        uint seed = (uint)Mathf.RoundToInt(Mathf.Clamp01(visualVariant2) * 1000000f);
        Park(plan, seed, Mathf.Lerp(.1f, .38f, visualVariant3), sizes, wings, elementary);
        // マッシュアップ建物は敷地全体を選択できるので、木やベンチごとの当たり判定は要らない。
        foreach (var prop in plan.Props) prop.NoCollider = true;
        return plan;
    }

    static Geometry CampusYard(Geometry site, Frame f, IReadOnlyList<Vector2[]> wings,
        List<Geometry> paving, List<Coordinate> entrances)
    {
        var buildings = new List<Geometry>();
        foreach (var wing in wings)
        {
            var outline = LocalSite(new Plan { Polygon = wing }, f);
            if (outline == null) continue;
            buildings.Add(outline);
            Coordinate a = f.Local(wing[0]), b = f.Local(wing[1]);
            double width = a.Distance(b);
            double s = (a.X + b.X) * .5, t = (a.Y + b.Y) * .5;
            double ns = (b.Y - a.Y) / width, nt = (a.X - b.X) / width;
            // 玄関の前は踊り場として広げ、接道辺に近い棟からは道路へ直接出られるようにする。
            double front = nt < -.9 && t > 0 ? t / -nt : double.MaxValue;
            double reach = front < 9 ? Math.Max(3, front + .1) : 3;
            paving.Add(Strip(s - ns * .1, t - nt * .1, ns, nt, reach + .1, Math.Min(9, width * .45)));
            entrances.Add(new Coordinate(s + ns * 2, t + nt * 2));
        }
        return buildings.Count == 0 ? site : Largest(Minus(site, OverlayNGRobust.Union(buildings)));
    }

    // 競技場をいくつも詰めず、空きに入る最大の一面を運動公園と同じ規則で置く。
    static readonly Lazy<CourtKind[]> SchoolFields = new Lazy<CourtKind[]>(() => Fields(true));
    static readonly Lazy<CourtKind[]> UniversityFields = new Lazy<CourtKind[]>(() => Fields(false));

    static CourtKind[] Fields(bool elementary)
    {
        var fields = new List<CourtKind>();
        if (!elementary) fields.Add(Track(practice: true));
        foreach (var (length, width) in new[] { (84, 48), (72, 40), (60, 34), (48, 28), (36, 21), (26, 15) })
            fields.Add(PracticeField(length, width, elementary));
        return fields.ToArray();
    }

    /// <summary>土の校庭には直接白線を引く。大学の練習場は芝の周囲にトラックの舗装を敷く。</summary>
    static CourtKind PracticeField(double length, double width, bool dirt)
    {
        double radius = width * .5 - 1.5, straight = (length - width) * .5;
        int lanes = width >= 28 ? 4 : 2;
        var axis = Nts.CreateLineString(new[] { new Coordinate(-straight, 0), new Coordinate(straight, 0) });
        Geometry Oval(double r) => axis.Buffer(r, Smooth());
        var outline = Rect(-length * .5 + 3, -width * .5 + 3, length * .5 - 3, width * .5 - 3).Buffer(3, Round());
        string surface = dirt ? "site_diamond" : "site_pitch";
        return new CourtKind { Surface = surface, Outline = outline, Turns = 2,
            Doors = new[] { (0, -1), (0, 1), (-1, 0), (1, 0) }, Draw = pen =>
        {
            pen.Fill(outline, surface);
            double inner = radius - lanes;
            if (!dirt && pen.Sizes.ContainsKey("site_track"))
                pen.Fill(Minus(Oval(radius), Oval(inner)), "site_track", .019f);
            var lines = new List<Geometry> { LineY(straight, -radius, -inner) };
            for (int i = 0; i <= lanes; i++) lines.Add(Stroke(Oval(inner + i)));
            if (inner >= 6) lines.AddRange(PracticePitch(pen, straight + inner * .5, inner * .72, 0));
            pen.Lines(lines);
        } };
    }

    static List<Geometry> PracticePitch(CourtPen pen, double x, double y, double center)
    {
        return Pitch(pen, x, y, y * .48, y * .6, y * .36, center);
    }
}
