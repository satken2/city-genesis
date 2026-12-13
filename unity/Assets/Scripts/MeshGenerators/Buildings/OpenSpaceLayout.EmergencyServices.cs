using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Buffer;
using UnityEngine;

public static partial class OpenSpaceLayout
{
    // 玄関の向きと各階の輪郭は全描画距離・工事段階で共有する。座標は区画中心からの水平変位。
    internal sealed class EmergencyBody : Prop
    {
        public Vector2[] GroundFloor, Upper, Ridge;
        public Vector2 Entrance, TowerCenter;
        public Vector2[] Equipment;
        public Vector2 GardenCenter, GardenSize;
        public float EntranceWidth, CanopyDepth, FloorHeight, RoofClearance, Rise, TowerWidth;
        public int Floors, Variant;
        public bool Alternate;
        public bool Hospital => Variant != Constants.VARIANT_FIRE_STATION && Variant != Constants.VARIANT_POLICE_STATION;
    }

    // 車庫は車両を含む実寸で出動路ごと確保し、残った敷地から外壁を起こす。
    // 入口を取れる辺が無ければ前庭を浅くし、それでも厳しいときに車庫を省く。
    internal static Plan EmergencyServices(Vector2[] polygon, float variation, IReadOnlyDictionary<string, Vector2> sizes,
        int variant = 0, bool alternate = false, int floors = 1, float floorHeight = 4)
    {
        var plan = new Plan { Polygon = polygon };
        if (polygon == null || polygon.Length < 3 || sizes == null || !sizes.ContainsKey("site_main")) return plan;
        uint seed = (uint)Mathf.RoundToInt(Mathf.Clamp01(variation) * 1000000f);
        Frame f = FacilityFrame(plan, seed);
        Geometry site = LocalSite(plan, f);
        if (site == null || site.IsEmpty) return plan;
        var env = site.EnvelopeInternal;
        var yard = new FacilityYard { Plan = plan, F = f, Sizes = sizes, Site = site, Field = site, Env = env, CarsFollowUse = true };
        double half = Vector2.Distance(polygon[0], polygon[1]) * .5;
        double edge = Math.Min(5, Math.Min(env.Width, env.Height) * .065);
        double front = Math.Min(14, env.MaxY * .34);
        const double gap = 1.5;
        sizes.TryGetValue("site_garage", out var garage);
        sizes.TryGetValue("site_annex", out var annex);
        Geometry inside = site.Buffer(-edge, Mitre());
        bool mirrored = f.U.x * f.V.y - f.U.y * f.V.x < 0;
        Vector2[] Ring(Polygon part) => ToWorld(f, Oriented(part.ExteriorRing.Coordinates, mirrored));

        bool Place(double apron, bool withGarage)
        {
            apron = Math.Max(edge, apron);
            double setback = Math.Max(1, apron - 2);
            double center = 0, end = setback + garage.y, right = env.MaxX + 1;
            bool withAnnex = false;
            Geometry field = And(inside, Rect(env.MinX - 1, apron, right, env.MaxY + 1));
            if (withGarage)
            {
                if (garage.x <= 0 || end + edge > env.MaxY) return false;
                double best = 0;
                foreach (var (a, b) in yard.Stretches(0, end + .35))
                {
                    double lo = Math.Max(-half, a), hi = Math.Min(half, b);
                    if (hi - lo <= best) continue;
                    best = hi - lo;
                    center = hi - edge - garage.x * .5;
                }
                if (best < garage.x + gap + edge * 2 + 7) return false;
                withAnnex = annex.x > 0 && annex.x <= garage.x &&
                    site.Covers(Rect(center - annex.x * .5, end, center + annex.x * .5, end + gap + annex.y + .4));
                if (withAnnex) end += gap + annex.y;
                right = center - garage.x * .5 - gap;
                field = Minus(field, Rect(right, 0, env.MaxX + 1, end + gap));
            }
            // 大きな街区では背面から光庭を切り込み、薄い突起は廊下と部屋が取れる幅まで整理する。
            if (field.IsEmpty) return false;
            var ext = field.EnvelopeInternal;
            double usableRight = Math.Min(ext.MaxX, right);
            double frontage = usableRight - ext.MinX;
            if (frontage > 32 && ext.Height > 28)
            {
                // 車庫側の翼の幅も、区画端ではなく出動路との境から取る。
                double wing = Math.Min(19, frontage * .35);
                var court = Rect(ext.MinX + wing, ext.MinY + Math.Max(16, ext.Height * .57),
                    usableRight - wing, ext.MaxY + 1);
                var cut = Minus(field, court);
                if (cut is Polygon) field = cut;
            }
            // L字の短い辺に接道するときは、前庭を詰めて奥の棟までつながる部分を残す。
            bool compact = !withGarage && apron <= Math.Max(edge, 1.5);
            double radius = Math.Min(3, Math.Min(ext.Width, ext.Height) * .16);
            Polygon ground = compact ? Largest(field) : Largest(And(field, field.Buffer(-radius, Mitre()).Buffer(radius, Mitre())));
            if (ground == null || ground.Area < (withGarage ? 55 : 6)) return false;
            double built = ground.Area + (withGarage ? garage.x * garage.y : 0) + (withAnnex ? annex.x * annex.y : 0);
            if (!compact && built < inside.Area * .3) return false;

            // 接道辺から玄関まで直進できる区間を探す。奥で広がる区画の幅は本棟の輪郭にそのまま残す。
            double left = 0, width = 0;
            var outline = ground.ExteriorRing.Coordinates;
            var runs = yard.Stretches(0, apron);
            for (int i = 1; i < outline.Length; i++)
            {
                Coordinate a = outline[i-1], b = outline[i];
                if (Math.Abs(a.Y - apron) > .001 || Math.Abs(b.Y - apron) > .001) continue;
                foreach (var (lo, hi) in runs)
                {
                    double start = Math.Max(Math.Max(lo, -half), Math.Min(a.X, b.X));
                    double stop = Math.Min(Math.Min(hi, half), Math.Max(a.X, b.X));
                    if (stop - start <= width) continue;
                    left = start;
                    width = stop - start;
                }
            }
            if (width < (withGarage ? 7 : 3)) return false;
            double door = left + width * .5;
            var body = MakeBody(ground, left, left + width);
            body.Entrance = f.World(door, apron);
            body.EntranceWidth = (float)width;
            body.CanopyDepth = (float)Math.Min(2.7, apron * .58);
            plan.Props.Add(body);
            yard.Prepare(Union(site, Rect(-half, -LotAisle, half, 0)));
            Geometry paved = Union(ground, Rect(left, 0, left + width, apron));
            if (withGarage)
            {
                yard.Add("site_garage", center, setback + garage.y * .5, 0, -1, true);
                if (withAnnex) yard.Add("site_annex", center, end - annex.y * .5, 0, -1, true);
                paved = Union(paved, And(site, Rect(right, 0, center + garage.x * .5, end)));
                Emit(plan, f, Rect(center - garage.x * .5, 0, center + garage.x * .5, setback), "site_pad", .016f);
                foreach (int side in new[] { -1, 1 })
                {
                    double line = center + side * (garage.x * .5 - .24);
                    Emit(plan, f, Rect(line - .045, .25, line + .045, setback), "site_yellow", .026f);
                }
            }
            paved = EmitLotAsphalt(plan, f, site, paved);
            double walk = Math.Min(1.45, width * .32);
            double landing = Math.Min(apron, body.CanopyDepth + .35);
            Emit(plan, f, Union(Rect(door - walk, 0, door + walk, apron),
                Rect(left, apron - landing, left + width, apron)), "site_paving", .04f);
            if (apron >= LotStallDepth + landing)
            {
                int draw = 0;
                foreach (int side in new[] { -1, 1 })
                {
                    for (double x = 2 + LotStallWidth * .5; x + LotStallWidth * .5 < width * .5; x += LotStallWidth)
                        LotStall(yard, seed, door + side * x, apron - landing - LotStallDepth * .5, 0, 1, .8f, 200 + (draw += 4));
                    yard.Put("site_bollard", door + side * 1.28, apron - landing + .18, 0, -1, false);
                    yard.Put("site_bollard", door + side * 1.28, apron - LotStallDepth - landing, 0, -1, false);
                }
                if (width > 7) yard.Put("site_light", left + .85, apron - .68, 0, -1, false);
            }
            Geometry green = Minus(site, paved);
            if (!green.IsEmpty)
            {
                Emit(plan, f, And(green, paved.Buffer(.16, LotRound())), "site_curb", .1f, "site_curb");
                PlantEntranceLot(plan, f, sizes, green.Buffer(-.16, Mitre()), seed);
            }
            return true;
        }

        EmergencyBody MakeBody(Polygon ground, double left, double right)
        {
            var body = new EmergencyBody { Part = "site_main", Unit = true, Fitted = true, Forward = -f.V,
                Variant = variant, Alternate = alternate, Floors = Math.Max(1, floors), FloorHeight = floorHeight,
                GroundFloor = Ring(ground) };
            Polygon upper = ground;
            if (body.Floors > 1)
            {
                // 病棟は外来階から後退させる。角を丸める案と、正面に屋上庭園を抱く案を同じ基壇から作る。
                var ext = ground.EnvelopeInternal;
                double span = Math.Min(ext.Width, ext.Height);
                double inset = body.Hospital ? Math.Min(span * .1, 3.2) : Math.Min(span * .03, 1);
                var smaller = ground.Buffer(-inset, Mitre()) as Polygon;
                if (smaller != null && !smaller.IsEmpty && smaller.Area > ground.Area * .48) upper = smaller;
                ext = upper.EnvelopeInternal;
                double frontWidth = right - left - 2 * inset;
                if (body.Hospital && alternate && frontWidth >= 11 && ext.Height >= 9)
                {
                    double wing = Math.Min(frontWidth * .32, 16);
                    double x0 = left + inset + wing, x1 = right - inset - wing;
                    double back = ext.MinY + Math.Min(14, ext.Height * .35);
                    var garden = Rect(x0, ext.MinY - 1, x1, back);
                    if (Minus(upper, garden) is Polygon wings && wings.Area > upper.Area * .58 &&
                        ground.Covers(Rect(x0, ext.MinY, x1, back)))
                    {
                        upper = wings;
                        body.GardenCenter = f.World((x0 + x1) * .5, (ext.MinY + back) * .5);
                        body.GardenSize = new Vector2((float)(x1-x0), (float)(back-ext.MinY));
                    }
                }
                if ((body.Hospital && !alternate) || (variant == Constants.VARIANT_POLICE_STATION && alternate))
                {
                    double r = Math.Min(5, span * .18);
                    var corner = body.Hospital ? LotRound() : new BufferParameters
                        { JoinStyle = JoinStyle.Bevel };
                    for (; r > .6; r *= .6)
                    {
                        var core = upper.Buffer(-r, Mitre());
                        if (core.IsEmpty || !(core is Polygon)) continue;
                        var curve = Largest(And(upper, core.Buffer(r, corner)));
                        if (curve == null || curve.Area < upper.Area * .86) continue;
                        upper = curve;
                        break;
                    }
                }
            }
            body.Upper = upper == ground ? body.GroundFloor : Ring(upper);
            var point = upper.InteriorPoint;
            body.Position = f.World(point.X, point.Y);
            body.RoofClearance = (float)upper.Boundary.Distance(point);
            // 広い屋根の設備は、光庭や輪郭をまたがず架台ごと入る範囲に分散させる。
            if (upper.Area > 340 && (variant != Constants.VARIANT_FIRE_STATION || alternate))
            {
                var pads = new List<Vector2>();
                var bounds = upper.EnvelopeInternal;
                int nx = Math.Min(5, (int)Math.Ceiling(bounds.Width / 18));
                int ny = Math.Min(5, (int)Math.Ceiling(bounds.Height / 18));
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < ny; j++)
                    {
                        double x = bounds.MinX + (i + .5) * bounds.Width / nx;
                        double y = bounds.MinY + (j + .5) * bounds.Height / ny;
                        if (Math.Abs(x-point.X) < 9 && Math.Abs(y-point.Y) < 12) continue;
                        if (upper.Covers(Rect(x-3.6,y-2.8,x+3.6,y+2.8))) pads.Add(f.World(x,y));
                    }
                body.Equipment = pads.ToArray();
            }
            if (variant == Constants.VARIANT_FIRE_STATION && !alternate)
            {
                // 塔の軒まで境界内に収まる側を選ぶ。斜辺が迫る敷地では玄関に重ならない範囲で内側に寄せる。
                if (right - left >= 12)
                {
                    double w = Math.Min(4.7, (right - left) * .23);
                    double halfRoof = (w + .53) * .5;
                    double y = ground.EnvelopeInternal.MinY + w * .5 - .62;
                    for (double offset = w * .6; offset + halfRoof + 3 < (right - left) * .5; offset += 1)
                    {
                        foreach (int side in new[] { 1, -1 })
                        {
                            double x = (side > 0) != mirrored ? right - offset : left + offset;
                            if (!site.Covers(Rect(x - halfRoof, y - halfRoof, x + halfRoof, y + halfRoof))) continue;
                            body.TowerCenter = f.World(x, y);
                            body.TowerWidth = (float)w;
                            break;
                        }
                        if (body.TowerWidth > 0) break;
                    }
                }
                float run = Mathf.Min(5.5f, body.RoofClearance * .75f);
                var ridge = Largest(upper.Buffer(-run, Mitre()));
                if (ridge != null)
                {
                    body.Ridge = Ring(ridge);
                    body.Rise = run * .55f;
                }
            }
            return body;
        }

        if (Place(front, true) || Place(Math.Min(front, 2.6), true) ||
            Place(front, false) || Place(Math.Min(front, 1.5), false)) return plan;
        // 尖った角で接道する区画でも、区画内の輪郭を保つ。入口を取れない場合は周囲を舗装する。
        var fallback = Largest(inside) ?? Largest(site);
        if (fallback != null) plan.Props.Add(MakeBody(fallback, 0, 0));
        Emit(plan, f, site, "site_paving", .01f);
        return plan;
    }
}
