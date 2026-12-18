using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.OverlayNG;
using UnityEngine;

public static partial class OpenSpaceLayout
{
    public static Plan CreateStadium(Vector2[] site, Vector2[] footprint, float visualVariant2, float visualVariant3,
        IReadOnlyDictionary<string, Vector2> sizes)
    {
        var plan = new Plan { Polygon = site };
        if (site == null || site.Length < 3 || footprint == null || footprint.Length != 4) return plan;
        uint seed = (uint)Mathf.RoundToInt(Mathf.Clamp01(visualVariant2) * 1000000f);
        Park(plan, seed, Mathf.Lerp(.1f, .38f, visualVariant3), sizes, stadium: footprint);
        foreach (var prop in plan.Props) prop.NoCollider = true;
        return plan;
    }

    // 屋根の水平投影に沿う周回広場。四隅は矩形の占有範囲の中でも園路と木に使える。
    static Geometry StadiumYard(Plan plan, Geometry site, Frame f, Vector2[] footprint,
        List<Geometry> paving, List<Coordinate> entrances)
    {
        var along = (footprint[1] - footprint[0]) * .5f;
        var across = (footprint[2] - footprint[1]) * .5f;
        var points = new Vector2[48]; // 本体の屋根外周と同じ分割数・曲線を使う。
        for (int i = 0; i < points.Length; i++)
        {
            float angle = i * (2 * Mathf.PI / points.Length);
            float x = Mathf.Cos(angle), y = Mathf.Sin(angle);
            points[i] = along * (x * (1 + .27f * y * y)) + across * (y * (1 + .27f * x * x));
        }
        // 地上の入口から軒先までを舗装し、軒下には園路の小物を置かない。
        Geometry roof = LocalSite(new Plan { Polygon = points }, f);
        if (roof == null) return null;
        var apron = roof.Buffer(-1, Round());
        Emit(plan, f, And(site, Minus(apron, roof.Buffer(-29, Round()))), "site_paving", .014f);
        paving.Add(roof.Buffer(7, Round()));
        for (int i = 0; i < 4; i++)
        {
            Vector2 door = (footprint[i] + footprint[(i + 1) % 4]) * .5f;
            Coordinate at = f.Local(door);
            Vector2 dir = door.normalized;
            double ds = Vector2.Dot(dir, f.U), dt = Vector2.Dot(dir, f.V);
            if (FacingEdge(plan.Polygon, door, dir, out float reach) < 0) continue;
            paving.Add(Strip(at.X - 2*ds, at.Y - 2*dt, ds, dt, reach + 2, i == 0 ? 16 : 10));
            entrances.Add(new Coordinate(at.X + ds * 5, at.Y + dt * 5));
        }
        return Largest(Minus(site, apron));
    }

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
