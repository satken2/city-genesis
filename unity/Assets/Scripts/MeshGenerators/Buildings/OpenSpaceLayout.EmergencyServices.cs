using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using UnityEngine;

public static partial class OpenSpaceLayout
{
    // 道路から建物の奥まで通る帯を使う。車庫の前面全幅を出動用に確保し、
    // 本棟の中央は玄関へ直進する歩道、その両脇だけを来訪者の駐車場にする。
    // 各棟は車両・庇も含めた底面中央が原点で、Blender -Y が正面。
    static void EmergencyServices(Plan plan, uint seed, IReadOnlyDictionary<string, Vector2> sizes)
    {
        if (sizes == null || !sizes.TryGetValue("site_main", out var main)) return;
        Frame f = FacilityFrame(plan, seed);
        Geometry site = LocalSite(plan, f);
        if (site == null || site.IsEmpty) return;
        var yard = new FacilityYard { Plan = plan, F = f, Sizes = sizes, Site = site, Field = site,
            Env = site.EnvelopeInternal, CarsFollowUse = true };
        double half = Vector2.Distance(plan.Polygon[0], plan.Polygon[1]) * .5;
        double front = Math.Min(12, yard.Env.MaxY * .32);
        const double gap = 1.25;
        sizes.TryGetValue("site_garage", out var garage);

        // 浅い区画では前庭を詰める。台形や凹地で帯が分かれる場合は接道辺の内側に残る最も広い帯を使う。
        bool Row(double depth, double width, out double left)
        {
            left = 0;
            if (depth + .4 > yard.Env.MaxY || width + .8 > 2 * half) return false;
            double best = 0;
            foreach (var (a, b) in yard.Stretches(0, depth + .4))
            {
                double lo = Math.Max(-half, a), hi = Math.Min(half, b);
                if (hi - lo <= best) continue;
                best = hi - lo;
                left = (lo + hi - width) * .5;
            }
            return best >= width + .8;
        }

        bool Place(double apron, bool withGarage)
        {
            double width = main.x + (withGarage ? gap + garage.x : 0);
            double setback = Math.Max(1, apron - 2);
            double depth = Math.Max(apron + main.y, withGarage ? setback + garage.y : 0);
            if (!Row(depth, width, out double left)) return false;
            double door = left + main.x * .5;
            yard.Add("site_main", door, apron + main.y * .5, 0, -1, true);
            var paved = Rect(left, 0, left + width, depth);
            yard.Prepare(Union(site, Rect(-half, -LotAisle, half, 0)));
            if (withGarage)
            {
                double center = left + width - garage.x * .5;
                yard.Add("site_garage", center, setback + garage.y * .5, 0, -1, true);
                // 車庫内のコンクリートを前面まで連続させ、来訪者の車路との境界だけに細い誘導線を引く。
                Emit(plan, f, Rect(center - garage.x * .5, 0, center + garage.x * .5, setback), "site_pad", .016f);
                foreach (int side in new[] { -1, 1 })
                {
                    double line = center + side * (garage.x * .5 - .24);
                    Emit(plan, f, Rect(line - .045, .25, line + .045, setback), "site_yellow", .026f);
                }
            }
            // 車庫奥を優先し、本棟裏にも収まらなければ付帯棟は省く。
            if (sizes.TryGetValue("site_annex", out var annex))
            {
                bool Attach(double x, double end)
                {
                    if (!yard.Free(x, end + (gap + annex.y) * .5, annex.x, gap + annex.y)) return false;
                    if (!yard.Put("site_annex", x, end + gap + annex.y * .5, 0, -1)) return false;
                    paved = Union(paved, Rect(x - annex.x * .5, end, x + annex.x * .5, end + gap + annex.y));
                    return true;
                }
                if (!withGarage || annex.x > garage.x || !Attach(left + width - garage.x * .5, setback + garage.y))
                    Attach(door, apron + main.y);
            }
            paved = EmitLotAsphalt(plan, f, site, paved);
            Emit(plan, f, Union(Rect(door - 1.45, 0, door + 1.45, apron),
                Rect(left, apron - 1.25, left + main.x, apron)), "site_paving", .04f);
            // 駐車枠の後方に必要な車路は、浅い前庭では道路と共用する。
            if (apron >= LotStallDepth + 1.35)
            {
                int draw = 0;
                foreach (int side in new[] { -1, 1 })
                {
                    for (double x = 2 + LotStallWidth * .5; x + LotStallWidth * .5 < main.x * .5; x += LotStallWidth)
                        LotStall(yard, seed, door + side * x, apron - 1.35 - LotStallDepth * .5, 0, 1, .8f, 200 + (draw += 4));
                    yard.Put("site_bollard", door + side * 1.28, apron - 1.06, 0, -1, false);
                    yard.Put("site_bollard", door + side * 1.28, apron - LotStallDepth - 1.35, 0, -1, false);
                }
                yard.Put("site_light", left + .85, apron - .68, 0, -1, false);
            }
            Geometry green = Minus(site, paved);
            if (!green.IsEmpty)
            {
                Emit(plan, f, And(green, paved.Buffer(.16, LotRound())), "site_curb", .1f, "site_curb");
                PlantEntranceLot(plan, f, sizes, green, seed);
            }
            return true;
        }

        foreach (bool withGarage in new[] { true, false })
        {
            if (withGarage && garage.x <= 0) continue;
            if (Place(front, withGarage) || Place(1.5, withGarage)) return;
        }

        // 極小・変形区画にも本棟を残す。道路方向を保ち、水平縮尺だけを内接する大きさに合わせる。
        var point = site.InteriorPoint;
        double scale = 0, upper = 1;
        yard.Prepare();
        for (int i = 0; i < 12; i++)
        {
            double trial = (scale + upper) * .5;
            if (yard.Free(point.X, point.Y, trial * main.x, trial * main.y)) scale = trial;
            else upper = trial;
        }
        yard.Add("site_main", point.X, point.Y, 0, -1, true);
        plan.Props[0].Scale = new Vector3((float)scale, 1, (float)scale);
        Emit(plan, f, site, "site_paving", .01f);
    }
}
