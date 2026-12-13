using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using UnityEngine;

public static partial class OpenSpaceLayout
{
    // 玄関と駐車列は同じ平面で決める。人と車が横切る部分は歩行者の舗装を見せ、駐車枠を置かない。
    // s は接道辺に沿う方向、t は敷地の奥。両者の原点は接道辺の中央。
    public static Plan CreateEntranceLot(Vector2[] lot, Vector2[] footprint, Vector2[] facade, float doorWidth,
        float visualVariant2, IReadOnlyDictionary<string, Vector2> sizes, bool office)
    {
        var plan = new Plan { Polygon = lot };
        if (lot == null || lot.Length < 3 || footprint == null || footprint.Length < 3 || sizes == null) return plan;
        uint seed = (uint)Mathf.RoundToInt(Mathf.Clamp01(visualVariant2) * 1000000f);
        Frame f = FacilityFrame(plan, seed);
        Geometry site = LocalSite(plan, f), body = LocalSite(new Plan { Polygon = footprint }, f);
        if (site == null || body == null) return plan;
        bool hasYard = site.Area - body.Area >= .05;
        if (!hasYard && !office) return plan;

        float width = Mathf.Clamp(doorWidth * .6f, office ? 2.4f : 1.8f, 4f);
        Geometry walk = Nts.CreatePolygon();
        if (doorWidth > 0 && SiteEntryLayout.TryResolve(lot, lot, facade, footprint, width, out var entry)
            && (entry.Front - entry.Gate).sqrMagnitude > .001f)
        {
            Vector2 outward = (entry.Gate - entry.Front).normalized;
            entry.Gate += outward * width;
            Geometry corridor = LocalSite(new Plan { Polygon = entry.Corridor() }, f);
            if (corridor != null)
            {
                // 玄関前だけ扉の幅まで広げる。敷地の斜めの縁まで両端を届かせる。
                var door = f.Local(entry.Front);
                var dir = f.Local(f.O + outward);
                var porch = ParkBox(door.X, door.Y, dir.X, dir.Y, doorWidth, 2.4);
                walk = Minus(And(site, Union(corridor, porch)).Buffer(0), body);
            }
        }

        Geometry walls = body.Buffer(.35, Mitre());
        Geometry parking = Nts.CreatePolygon();
        if (hasYard)
        {
            double half = Vector2.Distance(lot[0], lot[1]) * .5;
            // 道路から直接出入りする枠では道路を車路に含める。
            var yard = new FacilityYard { Plan = plan, F = f, Sizes = sizes, Site = site, CarsFollowUse = true,
                Field = Minus(site, walk) };
            yard.Prepare(Union(site, Rect(-half, -LotAisle, half, 0)));
            yard.Take(walls);
            parking = ParkingRow(yard, seed, walls.EnvelopeInternal, half);
            if (!parking.IsEmpty)
            {
                parking = Minus(And(site, parking).Buffer(0), walk);
                Emit(plan, f, parking, "site_asphalt", .01f);
            }
        }

        // オフィスの正面は玄関脇の店先や庇の下にも舗装を続ける。浅い前庭では駐車列の手前までに収める。
        if (office && facade != null && facade.Length >= 3)
        {
            Vector2 edge = facade[1] - facade[0];
            Vector2 normal = new Vector2(edge.y, -edge.x).normalized;
            float setback = Mathf.Max(0, Vector2.Dot(footprint[0] - facade[0], normal));
            Vector2 front = (facade[0] + facade[1]) * .5f;
            float depth = setback + 1.8f;
            var center = f.Local(front + normal * (depth * .5f));
            var dir = f.Local(f.O + normal);
            var strip = ParkBox(center.X, center.Y, dir.X, dir.Y, edge.magnitude, depth);
            var wall = LocalSite(new Plan { Polygon = facade }, f);
            if (wall != null)
            {
                Geometry paving = Minus(And(site, strip).Buffer(0), wall);
                walk = Union(walk, Minus(paving, parking));
            }
        }
        if (!walk.IsEmpty) Emit(plan, f, walk, "site_paving", .035f);
        if (!hasYard) return plan;

        Geometry paths = Union(parking, walk);
        Geometry green = Minus(site, Union(paths, walls));
        if (green.IsEmpty) return plan;
        if (!paths.IsEmpty)
            Emit(plan, f, And(green, paths.Buffer(.14, Mitre())), "site_curb", .105f, "site_curb");
        PlantEntranceLot(plan, f, sizes, green, seed);
        return plan;
    }

    // 駐車列が使う車路の全幅を接道辺から連続して確保できる所だけに引く。
    // 背面・側面・正面の順に試し、ひとまとまりの駐車場ができたら残りを庭にする。
    static Geometry ParkingRow(FacilityYard y, uint seed, Envelope walls, double half)
    {
        const double drive = 3.6;
        double w = LotStallWidth, d = LotStallDepth, aisle = LotAisle;
        double left = -half + .25, right = half - .25;
        double rear = walls.MaxY + .1, front = walls.MinY;
        int draw = 500;
        bool Stall(double s, double t, double fs, double ft) =>
            LotStall(y, seed, s, t, fs, ft, .75f, draw += 4);
        bool Free(double x0, double z0, double x1, double z1) =>
            y.Free((x0 + x1) * .5, (z0 + z1) * .5, x1 - x0, z1 - z0);

        if (y.Site.EnvelopeInternal.MaxY >= rear + aisle + d)
        {
            foreach (int side in new[] { 1, -1 })
            {
                double edge = side > 0 ? walls.MaxX + .1 : walls.MinX - .1;
                double lane = edge + side * drive * .5;
                if (Math.Abs(lane) + drive * .5 > half || !Free(lane - drive * .5, 0, lane + drive * .5, rear + aisle)) continue;
                int count = 0;
                double end = edge;
                while (count < MaxAxis)
                {
                    double next = end - side * w;
                    if (!Free(Math.Min(end, next), rear, Math.Max(end, next), rear + aisle)
                        || !Stall((end + next) * .5, rear + aisle + d * .5, 0, 1)) break;
                    count++;
                    end = next;
                }
                if (count > 0)
                    return Union(Rect(lane - drive * .5, 0, lane + drive * .5, rear + aisle),
                        Rect(Math.Min(edge, end), rear, Math.Max(edge, end), rear + aisle + d));
            }
        }

        foreach (int side in new[] { 1, -1 })
        {
            double edge = side > 0 ? walls.MaxX + .1 : walls.MinX - .1;
            double outer = edge + side * (aisle + d);
            if (Math.Abs(outer) > half || Math.Abs(edge) > half) continue;
            int count = 0;
            while (count < MaxAxis && Stall(outer - side * d * .5, (count + .5) * w, side, 0)) count++;
            if (count > 0) return Rect(Math.Min(edge, outer), 0, Math.Max(edge, outer), count * w);
        }

        // 前庭が浅ければ道路から直接出入りする。奥行きがあれば道路沿いに植え込みを残し、車路を一端で道路に接続する。
        bool inner = front >= d + aisle + 1.2 && right - left >= drive + w;
        double start = inner ? front - d - aisle - .6 : 0;
        if (inner && !Free(left, 0, right, start + aisle))
        {
            inner = false;
            start = 0;
        }
        double baseT = inner ? start + aisle : 0;
        Geometry paved = Nts.CreatePolygon();
        int slots = Math.Min(MaxAxis, (int)((right - left) / w));
        double x0 = -slots * w * .5;
        double lo = right, hi = left;
        for (int i = 0; i < slots; i++)
        {
            double s = x0 + (i + .5) * w;
            if (!Stall(s, baseT + d * .5, 0, 1)) continue;
            lo = Math.Min(lo, s - w * .5);
            hi = Math.Max(hi, s + w * .5);
            if (!inner) paved = Union(paved, Rect(s - w * .5, 0, s + w * .5, d));
        }
        if (!inner || hi <= lo) return paved;
        return Union(Rect(left, 0, left + drive, baseT), Rect(left, start, Math.Max(hi, left + drive), baseT + d));
    }

    static void PlantEntranceLot(Plan plan, Frame f, IReadOnlyDictionary<string, Vector2> sizes, Geometry green, uint seed)
    {
        // 植え込みは中心点だけでなく樹冠を含む外接矩形が緑地に収まるものに限る。
        var garden = new FacilityYard { Plan = plan, F = f, Field = green, Sizes = sizes };
        garden.Prepare();
        foreach (var patch in Polygons(green))
        {
            if (patch.Area < 1) continue;
            var ring = Oriented(patch.ExteriorRing.Coordinates, false);
            // 先に木を間隔を空けて植え、狭い帯や木の間を低木で埋める。
            void Plant(string series, double pitch, int draw)
            {
                foreach (var p in Walk(ring, pitch * .5, pitch))
                {
                    if (plan.Props.Count >= MaxFacilityProps) return;
                    draw += 2;
                    if (Rand(seed, draw) > .72f) continue;
                    string part = LotPick(garden, series, seed, draw + 1);
                    if (part == null) return;
                    double inset = sizes[part].y * .5 + .21;
                    garden.Put(part, p.s - p.dt * inset, p.t + p.ds * inset, -p.dt, p.ds, false);
                }
            }
            if (patch.Area > 16) Plant("site_tree", 8.5, 2000);
            Plant("site_shrub", 2.6, 3000);
        }
    }
}
