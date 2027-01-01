using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using UnityEngine;

public static partial class OpenSpaceLayout
{
    public enum EntranceSite { None, Apartment, Office, Shopfront, Mall, Hotel, Airport }

    // Shopfront の店は、看板の部品と前庭の奥行きがあれば敷地の全体を駐車場にする(FitsFrontParking)。
    public static EntranceSite EntranceKind(int? type, int variant) => type switch
    {
        _ when variant == AirportTerminal => EntranceSite.Airport,
        Constants.BUILDING_APARTMENT => EntranceSite.Apartment,
        Constants.BUILDING_OFFICE => EntranceSite.Office,
        Constants.BUILDING_RETAIL => variant switch
        {
            2003 or 2009 => EntranceSite.Shopfront,
            2008 => EntranceSite.Mall,
            2017 => EntranceSite.Hotel,
            _ => EntranceSite.None
        },
        _ => EntranceSite.None
    };

    // 玄関と駐車列は同じ平面で決める。人と車が横切る部分は歩行者の舗装を見せ、駐車枠を置かない。
    // s は接道辺に沿う方向、t は敷地の奥。両者の原点は接道辺の中央。
    public static Plan CreateEntranceLot(Vector2[] lot, Vector2[] footprint, Vector2[] facade, float doorWidth,
        float visualVariant2, IReadOnlyDictionary<string, Vector2> sizes, EntranceSite kind)
        => EntranceLot(lot, footprint, facade, doorWidth, visualVariant2, sizes, kind, null);

    internal static Plan EntranceLot(Vector2[] lot, Vector2[] footprint, Vector2[] facade, float doorWidth,
        float visualVariant2, IReadOnlyDictionary<string, Vector2> sizes, EntranceSite kind, (Vector2 a, Vector2 b)? runway, Vector2[] parcel = null)
    {
        var plan = new Plan { Polygon = lot };
        if (lot == null || lot.Length < 3 || footprint == null || footprint.Length < 3 || sizes == null) return plan;
        uint seed = (uint)Mathf.RoundToInt(Mathf.Clamp01(visualVariant2) * 1000000f);
        if (kind == EntranceSite.Airport)
            return Airport(plan, footprint, facade, doorWidth, seed, sizes, runway, parcel);
        Frame f = FacilityFrame(plan, seed);
        Geometry site = LocalSite(plan, f), body = LocalSite(new Plan { Polygon = footprint }, f);
        if (site == null || body == null) return plan;
        bool hasYard = site.Area - body.Area >= .05;
        bool frontage = kind != EntranceSite.Apartment;
        if (!hasYard && !frontage) return plan;
        // 小規模商店は扉が壁の一部で、独立した玄関を持たない外観でも店先へ通路を通す。
        if (frontage && (facade == null || facade.Length < 3)) facade = footprint;
        var wall = frontage && facade != footprint ? LocalSite(new Plan { Polygon = facade }, f) ?? body : body;
        double half = f.Half;
        float width = Mathf.Clamp(doorWidth * .6f, frontage ? 2.4f : 1.8f, 4f);
        Geometry walk = Nts.CreatePolygon();
        Geometry drive = Nts.CreatePolygon();
        if ((doorWidth > 0 || frontage) && SiteEntryLayout.TryResolve(lot, lot, facade, footprint, width, out var entry)
            && (entry.Front - entry.Gate).sqrMagnitude > .001f)
        {
            Vector2 outward = (entry.Gate - entry.Front).normalized;
            if (kind == EntranceSite.Hotel && doorWidth > 0)
                drive = HotelDrive(site, f, facade, entry.Gate, outward, doorWidth, half);
            // 車寄せでは庇の先端から扉まで車路を横切る部分も歩道と同じ石張りにする。
            if (!drive.IsEmpty) entry.Front = (facade[0] + facade[1]) * .5f;
            entry.Gate += outward * width;
            Geometry corridor = LocalSite(new Plan { Polygon = entry.Corridor() }, f);
            if (corridor != null)
            {
                // 玄関前だけ扉の幅まで広げる。敷地の斜めの縁まで両端を届かせる。
                var door = f.Local(entry.Front);
                var dir = f.Local(f.O + outward);
                var porch = ParkBox(door.X, door.Y, dir.X, dir.Y, Math.Max(width, doorWidth), 2.4);
                walk = Minus(And(site, Union(corridor, porch)).Buffer(0), drive.IsEmpty ? body : wall);
            }
        }

        bool mall = kind == EntranceSite.Mall;
        Geometry walls = body.Buffer(.35, Mitre());
        if (mall)
        {
            // 辺1の屋根付き園芸売場を歩道に含めて車と植栽を避ける。
            var garden = And(site, FrontStrip(f, facade[1], facade[2], 4.1f)).Buffer(0);
            walk = Union(walk, Minus(garden, body));
            walls = Union(walls, garden);
        }
        Geometry parking = drive;
        if (hasYard)
        {
            // 道路から直接出入りする枠では道路を車路に含める。
            var yard = new FacilityYard { Plan = plan, F = f, Sizes = sizes, Site = site, CarsFollowUse = true,
                Field = Minus(site, drive.IsEmpty ? walk : Union(walk, drive)) };
            yard.Prepare(Union(site, f.RoadBand(LotAisle)));
            yard.Take(walls);
            if (mall) parking = MallParking(yard, seed, half, walls.EnvelopeInternal, f.Local(facade[1]).X > f.Local(facade[0]).X);
            if (!mall || parking.IsEmpty)
            {
                var row = ParkingRow(yard, seed, walls.EnvelopeInternal, half, mall, !drive.IsEmpty);
                parking = drive.IsEmpty ? row : Union(drive, row);
            }
            if (!parking.IsEmpty)
                parking = EmitLotAsphalt(plan, f, site, And(site, parking).Buffer(0), walk);
        }

        // 玄関脇の店先や庇の下にも舗装を続ける。浅い前庭では駐車列の手前までに収める。
        if (frontage && facade.Length >= 3)
        {
            Vector2 edge = facade[1] - facade[0];
            Vector2 normal = new Vector2(edge.y, -edge.x).normalized;
            float setback = Mathf.Max(0, Vector2.Dot(footprint[0] - facade[0], normal));
            var strip = FrontStrip(f, facade[0], facade[1], setback + (mall ? 2.4f : 1.8f));
            Geometry paving = Minus(And(site, strip).Buffer(0), wall);
            // 店舗は柱の奥にガラス面がある。壁の基準線で切るとショーウィンドウの足元に芝が残る。
            if (kind == EntranceSite.Shopfront)
                paving = Union(paving, And(wall, FrontStrip(f, facade[1], facade[0], 1.2f)).Buffer(0));
            walk = Union(walk, Minus(paving, parking));
        }
        if (!walk.IsEmpty) Emit(plan, f, walk, "site_paving", .035f);
        if (!hasYard) return plan;

        Geometry paths = Union(parking, walk);
        Geometry green = Minus(site, Union(paths, walls));
        if (green.IsEmpty) return plan;
        if (!paths.IsEmpty)
            Emit(plan, f, And(green, paths.Buffer(.14, LotRound())), "site_curb", .105f, "site_curb");
        PlantEntranceLot(plan, f, sizes, green, seed);
        return plan;
    }

    static Geometry FrontStrip(Frame f, Vector2 a, Vector2 b, float depth)
    {
        Vector2 edge = b - a;
        Vector2 normal = new Vector2(edge.y, -edge.x).normalized;
        var center = f.Local((a + b + normal * depth) * .5f);
        var dir = f.Local(f.O + normal);
        return ParkBox(center.X, center.Y, dir.X, dir.Y, edge.magnitude, depth);
    }

    // 車寄せの柱より建物側を通り、歩道の左右で道路に出る。両方の出入口が敷地に入るときだけ設ける。
    static Geometry HotelDrive(Geometry site, Frame f, Vector2[] facade, Vector2 gate, Vector2 outward, float doorWidth, double half)
    {
        const double lane = 3.2, curb = .85;
        Vector2 front = (facade[0] + facade[1]) * .5f;
        var origin = f.Local(front);
        var dir = f.Local(f.O + outward);
        double depth = Vector2.Dot(gate - front, outward);
        double side = doorWidth * .5 + lane * .5;
        if (depth < curb + lane || dir.Y > -.99) return Nts.CreatePolygon();
        Geometry StripAt(double s, double t, double w, double d) =>
            ParkBox(origin.X + s * dir.Y + t * dir.X, origin.Y - s * dir.X + t * dir.Y, dir.X, dir.Y, w, d);
        var drive = StripAt(0, curb + lane * .5, 2 * side + lane, lane);
        foreach (int sign in new[] { -1, 1 })
        {
            double baseReach = (-origin.Y + sign * side * dir.X) / dir.Y;
            double frontT = f.FrontAt(origin.X + sign * side * dir.Y + baseReach * dir.X);
            double reach = (frontT - origin.Y + sign * side * dir.X) / dir.Y;
            double gateX = origin.X + sign * side * dir.Y + reach * dir.X;
            if (reach < curb + lane || Math.Abs(gateX) + lane * .51 > half) return Nts.CreatePolygon();
            drive = Union(drive, StripAt(sign * side, (reach + curb + .4) * .5, lane, reach - curb + .4));
        }
        var inside = And(drive, site).Buffer(0);
        return inside.Area >= drive.Area - lane * .9 ? inside : Nts.CreatePolygon();
    }

    // モールは正面の両端を出入口にして、奥行きに応じた駐車列を歩道の両側に並べる。
    static Geometry MallParking(FacilityYard y, uint seed, double half, Envelope walls, bool gardenRight)
    {
        double roadBase = Math.Min(0, y.F.FrontMin);
        double frontBase = Math.Max(0, y.F.FrontMax);
        double d = LotStallDepth, pitch = d + LotAisle, w = LotStallWidth;
        double front = walls.MinY + .35 - 2.4, edge = half - 1.4;
        if (front - frontBase < d || edge < LotAisle + 2 * w) return Nts.CreatePolygon();
        bool inner = front - frontBase >= pitch;
        double end = inner ? front : frontBase + d;
        if (!y.Free(0, (frontBase + end) * .5, 2 * edge, end - frontBase)) return Nts.CreatePolygon();
        // 背面の屋上スロープへ回る車路は、手前の駐車列を割り付ける前に両端の出入口の片方に含める。
        double x = gardenRight ? walls.MaxX : walls.MinX;
        double outside = x + (gardenRight ? LotAisle : -LotAisle);
        double rear = walls.MaxY;
        bool ramp = Math.Abs(outside) <= half && y.Free((x + outside) * .5, (roadBase + rear + LotAisle) * .5, LotAisle, rear + LotAisle - roadBase)
            && y.Free((walls.MinX + walls.MaxX) * .5, rear + LotAisle * .5, walls.Width, LotAisle);
        double left = ramp && !gardenRight ? outside : -edge;
        double right = ramp && gardenRight ? outside : edge;
        double lo = left + (inner || ramp && !gardenRight ? LotAisle : 0);
        double hi = right - (inner || ramp && gardenRight ? LotAisle : 0);
        int slots = Math.Min(MaxAxis, (int)((hi - lo) / w));
        int draw = 500, count = 0;
        double start = frontBase;
        for (double line = end; line >= frontBase + (inner ? pitch : d) - .001 && count < MaxFacilityProps; line -= pitch)
        {
            for (int i = 0; i < slots; i++)
            {
                double s = (lo + hi) * .5 + (i + .5 - slots * .5) * w;
                if (LotStall(y, seed, s, line - d * .5, 0, 1, .68f, draw += 4)) count++;
            }
            start = Math.Max(frontBase, line - pitch);
        }
        if (count == 0) return Nts.CreatePolygon();
        var parking = Rect(left, start, right, front);
        if (start > roadBase)
        {
            parking = Union(parking, Rect(left, roadBase, left + LotAisle, start));
            parking = Union(parking, Rect(right - LotAisle, roadBase, right, start));
        }
        if (ramp)
        {
            parking = Union(parking, Rect(Math.Min(x, outside), roadBase, Math.Max(x, outside), rear + LotAisle));
            parking = Union(parking, Rect(walls.MinX, rear - .35, walls.MaxX, rear + LotAisle));
        }
        return parking;
    }

    // 駐車列が使う車路の全幅を接道辺から連続して確保できる所だけに引く。
    // 背面・側面・正面の順に試し、ひとまとまりの駐車場ができたら残りを庭にする。
    static Geometry ParkingRow(FacilityYard y, uint seed, Envelope walls, double half, bool mall, bool dropOff)
    {
        const double drive = 3.6;
        double w = LotStallWidth, d = LotStallDepth, aisle = LotAisle;
        double left = -half + .25, right = half - .25;
        double rear = walls.MaxY + .1, front = walls.MinY;
        double roadBase = Math.Min(0, y.F.FrontMin), frontBase = Math.Max(0, y.F.FrontMax);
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
                if (Math.Abs(lane) + drive * .5 > half || !Free(lane - drive * .5, roadBase, lane + drive * .5, rear + aisle)) continue;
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
                    return Union(Rect(lane - drive * .5, roadBase, lane + drive * .5, rear + aisle),
                        Rect(Math.Min(edge, end), rear, Math.Max(edge, end), rear + aisle + d));
            }
        }

        foreach (int side in new[] { 1, -1 })
        {
            double edge = side > 0 ? walls.MaxX + .1 : walls.MinX - .1;
            double outer = edge + side * (aisle + d);
            if (Math.Abs(outer) > half || Math.Abs(edge) > half) continue;
            int count = 0;
            while (count < MaxAxis && Stall(outer - side * d * .5, frontBase + (count + .5) * w, side, 0)) count++;
            if (count > 0) return Rect(Math.Min(edge, outer), roadBase, Math.Max(edge, outer), frontBase + count * w);
        }

        // モールの前面には売場の通路が必要なので、専用の割り付けが入らなかった隙間には駐車させない。
        if (mall) return Nts.CreatePolygon();
        // 前庭が浅ければ道路から直接出入りする。奥行きがあれば道路沿いに植え込みを残し、車路を一端で道路に接続する。
        bool inner = front - frontBase >= d + aisle + 1.2 && right - left >= drive + w;
        double start = inner ? front - d - aisle - .6 : frontBase;
        if (inner && !Free(left, roadBase, right, start + aisle))
        {
            inner = false;
            start = frontBase;
        }
        double baseT = inner ? start + aisle : 0;
        Geometry paved = Nts.CreatePolygon();
        int slots = Math.Min(MaxAxis, (int)((right - left) / w));
        // 車寄せの左右に端数を残さないよう、出入口の外側は敷地の端から数える。
        if (dropOff) slots -= slots % 2;
        double x0 = dropOff ? left : -slots * w * .5;
        double lo = right, hi = left;
        for (int i = 0; i < slots; i++)
        {
            double s = x0 + (i + .5) * w;
            if (dropOff && i >= slots / 2) s = right - (slots - i - .5) * w;
            // 道路から直接出入りするとき、カーブ接道では各枠の位置の道路境界から奥へ置く。
            double slotT = inner ? baseT
                : Math.Max(y.F.FrontAt(s), Math.Max(y.F.FrontAt(s - w * .5), y.F.FrontAt(s + w * .5)));
            if (!Stall(s, slotT + d * .5, 0, 1)) continue;
            lo = Math.Min(lo, s - w * .5);
            hi = Math.Max(hi, s + w * .5);
            if (!inner) paved = Union(paved, Rect(s - w * .5, roadBase, s + w * .5, slotT + d));
        }
        if (!inner || hi <= lo) return paved;
        return Union(Rect(left, roadBase, left + drive, baseT), Rect(left, start, Math.Max(hi, left + drive), baseT + d));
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
