using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Builds the ground floor of a factory: its walls with clear windows, the gate and the hall behind them with the machines of the largest tenant's trade.
/// The gate stands open while that tenant operates, and shut when it is closed or the building is vacant.
/// The tenant's name goes over the gate, the building's name beside it and on the boards of the site, and the other tenants on a directory.
/// What is in the hall is decided by <see cref="ShopLayout"/>.
/// </summary>
public sealed class GroundWorksBuilder : GroundFrontBuilder
{
    private const float GateEdge = .04f;                          // The wall reaches this far behind the sides of the gate.
    private const float WallStart = .16f;                         // Rooms start behind the outer wall.
    private const float SideGap = .2f, Dado = 1.2f, CeilingGap = .12f;
    private const float MinAisle = 1.1f, MaxAisle = 2f, LineHalf = .05f;
    private const float BayPitch = 4.5f, WideBayPitch = 6f, PurlinPitch = 1.3f, ChordGap = .3f, MinWeb = .25f, WebPitch = 2f;
    private const float PostHalf = .1f, ChordHalf = .045f, WebHalf = .025f, GirderHalf = .13f;
    private const float LampHang = .5f, MaxLampHeight = 3.75f, LampReach = 24f;
    private static readonly float[] LampRows = { 2.2f, 5.4f, 8.8f };
    private const float CraneHeight = 3.24f, CraneHalf = 4.38f;   // Top and half the distance of the beams it runs on.
    private const float BoardThickness = .04f, StandGap = .9f, StandOut = .8f, StandRadius = .6f;
    private const float DirectoryWidth = 1.1f, DirectoryHeight = 1.35f, DirectoryFoot = .55f, DirectoryFace = .023f;
    private const int DirectoryLines = 4, MaxDirectoryLines = 8;
    private const float SmallStandWidth = .9f, SmallStandHeight = .3f;

    private readonly WorksPlan plan;
    private readonly int seed;

    public GroundWorksBuilder(GroundFloorSite site, BuildingSummary building, IReadOnlyList<Tenant> tenants, string language, GroundAssembly view, GameObject shown)
        : base(site, building, language, view, shown)
    {
        plan = new WorksPlan(tenants, site.floors, site.area);
        seed = plan.first?.id ?? building.agent_id;
    }

    protected override IEnumerator Place()
    {
        var tenant = plan.first;
        bool open = tenant != null && tenant.status == Constants.STATUS_ACTIVE, lit = open && building.has_power;
        var look = tenant != null ? config.FindWorks(tenant.variant, language) : config.worksVacant;
        GroundPart wall = Shell("wall"), gate = Shell("gate");
        var marks = gate.markers;
        float middle = site.door, half = marks["gate"].size.x * .5f, reach = marks["reach"].size.x * .5f;
        float way = middle - marks["opening"].at.x, wayHalf = marks["opening"].size.x * .5f;

        Fill(wall, 0f, site.length, 0f, 0f,
            open ? new GroundCut(site.origin, site.right, middle - half + GateEdge, middle + half - GateEdge, marks["gate"].size.y) : null);
        var shut = open ? null : Shell("closed");
        street.Add(open ? gate : shut, At(middle, 0f, 0f));
        yield return RenderWorkScheduler.Continue;

        var hall = Room(lit ? new Color(look.light[0], look.light[1], look.light[2]) : Color.black);
        var aisle = (middle: way, half: Mathf.Clamp(wayHalf, MinAisle, MaxAisle));
        Hall(hall, look, aisle, open ? (middle - half, middle + half) : (0f, 0f));
        yield return RenderWorkScheduler.Continue;
        if (tenant != null)
        {
            Furnish(hall, look.items, aisle);
            Furnish(hall, config.worksCommon, aisle);
            if (look.crane && site.length > CraneHalf * 2f + 1f) Crane(hall, aisle.middle);
            CompanyBoard(tenant, look, middle, marks["sign"], lit);
        }
        else
        {
            var at = shut.markers["notice"].at;
            Poster(site.Point(middle - at.x, -at.z, 0f), .7f, at.y);
        }
        BuildingName(wall, marks, middle, reach);
        if (plan.directory.Count > 1) Directory(middle, reach);
        SiteNames();
    }

    private Vector3 P(float x, float y, float z) => site.Point(x, y, z);

    private void Furnish(GroundMesh hall, List<ShopFixture> fixtures, (float middle, float half) aisle)
    {
        float center = site.length * .5f;
        foreach (var item in ShopLayout.Place(fixtures, seed, site.length - SideGap * 2f, site.depth, site.floorHeight, (aisle.middle - center, aisle.half)))
            hall.Add(GroundModels.Part("item/" + item.model, language), At(center + item.x, item.y, item.z, item.yaw));
    }

    // ---------------------------------------------------------------- The hall

    private float Ceiling(float x, float y) => site.Ceiling(x, y) - CeilingGap;

    private void Hall(GroundMesh hall, WorksLook look, (float middle, float half) aisle, (float from, float to) gate)
    {
        float x0 = SideGap, x1 = site.length - SideGap, y0 = WallStart, y1 = site.depth;
        string[] paint = look.paints[(int)((uint)seed % (uint)look.paints.Length)];
        GroundSurface lower = GroundModels.Surface(paint[1]), upper = GroundModels.Surface(paint[2]), deck = GroundModels.Surface("deck"), beam = GroundModels.Surface(paint[3]);
        hall.Face(P(x0, 0f, FloorLift), site.right * (x1 - x0), site.outward * -y1, GroundModels.Surface(paint[0]));
        foreach (int s in new[] { -1, 1 })
            hall.Face(P(aisle.middle + s * aisle.half - LineHalf, y0, FloorLift * 2f), site.right * (LineHalf * 2f), site.outward * -(y1 - y0), GroundModels.Surface("line_y"));

        // Split walls and ceiling where the ridge of an open roof passes.
        bool open = site.OpenRoof(out bool across, out float ridge);
        var xs = new List<float> { x0, x1 };
        var ys = new List<float> { y0, y1 };
        if (open && across && ridge > x0 && ridge < x1) xs.Insert(1, ridge);
        if (open && !across && ridge > y0 && ridge < y1) ys.Insert(1, ridge);
        for (int i = 1; i < xs.Count; i++) Wall(hall, xs[i - 1], y1, xs[i], y1, lower, upper);
        for (int i = 1; i < ys.Count; i++)
        {
            Wall(hall, x0, ys[i - 1], x0, ys[i], lower, upper);
            Wall(hall, x1, ys[i], x1, ys[i - 1], lower, upper);
        }
        for (int i = 1; i < xs.Count; i++)
            for (int j = 1; j < ys.Count; j++)
            {
                float a = xs[i - 1], b = xs[i], near = ys[j - 1], far = ys[j];
                Vector3 corner = P(a, far, Ceiling(a, far));
                hall.Face(corner, P(b, far, Ceiling(b, far)) - corner, P(a, near, Ceiling(a, near)) - corner, deck);
            }

        // An odd number of bays keeps the posts clear of the middle. They stand back from the gate itself.
        float length = x1 - x0;
        if (open && across)
        {
            int frames = Mathf.Max(2, Mathf.RoundToInt((y1 - y0) / BayPitch) + 1);
            for (int i = 0; i < frames; i++)
            {
                float y = Mathf.Lerp(y0 + PostHalf, y1 - PostHalf, i / (frames - 1f));
                foreach (float x in new[] { x0 + PostHalf, x1 - PostHalf }) Post(hall, x, y, beam);
                Truss(hall, x0, y, x1, y, beam);
            }
        }
        else
        {
            int bays = Mathf.Max(1, Mathf.RoundToInt(length / (site.floors > 1 || !open ? WideBayPitch : BayPitch)) / 2 * 2 + 1);
            for (int i = 0; i <= bays; i++)
            {
                float x = Mathf.Lerp(x0 + PostHalf, x1 - PostHalf, (float)i / bays);
                if (x < gate.from - PostHalf || x > gate.to + PostHalf) Post(hall, x, y0 + PostHalf, beam);
                Post(hall, x, y1 - PostHalf, beam);
                if (open) Truss(hall, x, y0, x, y1, beam);
                else hall.Box(P(x, (y0 + y1) * .5f, Ceiling(x, y1) - GirderHalf), site.right * GirderHalf, Vector3.up * GirderHalf, site.outward * ((y1 - y0) * .5f), beam);
            }
        }
        if (open && across)
            for (float x = x0 + PurlinPitch * .5f; x < x1; x += PurlinPitch) hall.Bar(P(x, y0, Ceiling(x, y0) - .05f), P(x, y1, Ceiling(x, y1) - .05f), .035f, beam);
        else
            for (float y = y0 + PurlinPitch * .5f; y < y1; y += PurlinPitch) hall.Bar(P(x0, y, Ceiling(x0, y) - .05f), P(x1, y, Ceiling(x1, y) - .05f), .035f, beam);
        foreach (var (z, half, pipe) in new[] { (2.95f, .022f, "grey"), (3.1f, .035f, "wall_b"), (3.25f, .028f, "red") })
            hall.Bar(P(x0, y1 - .1f, z), P(x1, y1 - .1f, z), half, GroundModels.Surface(pipe));

        var lamp = GroundModels.Part("item/lamp_bay");
        int lamps = Mathf.Max(1, Mathf.RoundToInt(length / BayPitch));
        for (int i = 0; i < lamps; i++)
        {
            float x = x0 + length * (i + .5f) / lamps;
            if (Mathf.Abs(x - aisle.middle) > LampReach) continue;
            foreach (float y in LampRows)
            {
                if (y > y1 - .6f) break;
                float above = Ceiling(x, y), z = Mathf.Min(above - LampHang, MaxLampHeight);
                hall.Add(lamp, At(x, y, z));
                hall.Bar(P(x, y, z), P(x, y, above), .006f, GroundModels.Surface("grey"));
            }
        }
    }

    /// <summary>An inner wall from a to b, seen with b to the right. Painted in two colors, up to the ceiling.</summary>
    private void Wall(GroundMesh hall, float ax, float ay, float bx, float by, GroundSurface lower, GroundSurface upper)
    {
        Vector3 along = P(bx, by, 0f) - P(ax, ay, 0f);
        float width = along.magnitude;
        hall.Face(P(ax, ay, 0f), along, Vector3.up * Dado, lower);
        float left = Ceiling(ax, ay), right = Ceiling(bx, by);
        Vector2 At(float x, float z) => upper.origin + upper.right * x + upper.up * z;
        hall.Quad(P(ax, ay, Dado), P(bx, by, Dado), P(bx, by, right), P(ax, ay, left), At(0f, Dado), At(width, Dado), At(width, right), At(0f, left),
            hall.Resolve(upper.material));
    }

    private void Post(GroundMesh hall, float x, float y, GroundSurface beam)
    {
        float height = Ceiling(x, y) * .5f;
        hall.Box(P(x, y, height), site.right * PostHalf, Vector3.up * height, site.outward * PostHalf, beam);
    }

    /// <summary>A steel truss under the roof. Where the roof is low over its foot it has no web.</summary>
    private void Truss(GroundMesh hall, float ax, float ay, float bx, float by, GroundSurface beam)
    {
        float foot = site.floorHeight - ChordGap, span = Mathf.Abs(bx - ax) + Mathf.Abs(by - ay);
        hall.Bar(P(ax, ay, foot), P(bx, by, foot), ChordHalf, beam);
        int panels = Mathf.Max(2, Mathf.RoundToInt(span / WebPitch));
        Vector3 low = default, high = default;
        for (int i = 0; i <= panels; i++)
        {
            float t = (float)i / panels, x = Mathf.Lerp(ax, bx, t), y = Mathf.Lerp(ay, by, t);
            Vector3 down = P(x, y, foot), up = P(x, y, Ceiling(x, y) - ChordHalf);
            if (i > 0)
            {
                hall.Bar(high, up, ChordHalf, beam);
                if (up.y - foot > MinWeb || high.y - foot > MinWeb)
                {
                    if (up.y - foot > MinWeb) hall.Bar(down, up, WebHalf, beam);
                    hall.Bar(high.y > up.y ? high : low, high.y > up.y ? down : up, WebHalf, beam);
                }
            }
            (low, high) = (down, up);
        }
    }

    private void Crane(GroundMesh hall, float middle)
    {
        float y0 = WallStart + .25f, y1 = site.depth - .2f;
        middle = Mathf.Clamp(middle, CraneHalf + .4f, site.length - CraneHalf - .4f);
        hall.Add(GroundModels.Part("item/crane"), At(middle, Mathf.Min(3.3f, site.depth * .5f), CraneHeight));
        var steel = GroundModels.Surface("beam_y");
        foreach (int s in new[] { -1, 1 })
        {
            float x = middle + s * CraneHalf;
            hall.Box(P(x, (y0 + y1) * .5f, CraneHeight - .015f), site.right * .08f, Vector3.up * .015f, site.outward * ((y1 - y0) * .5f), steel);
            hall.Box(P(x, (y0 + y1) * .5f, CraneHeight - .285f), site.right * .08f, Vector3.up * .015f, site.outward * ((y1 - y0) * .5f), steel);
            hall.Box(P(x, (y0 + y1) * .5f, CraneHeight - .15f), site.right * .012f, Vector3.up * .12f, site.outward * ((y1 - y0) * .5f), steel);
            foreach (float y in new[] { y0 + .1f, (y0 + y1) * .5f, y1 - .1f }) hall.Bar(P(x, y, CraneHeight), P(x, y, Ceiling(x, y)), .03f, GroundModels.Surface("beam"));
        }
    }

    // ---------------------------------------------------------------- Names

    private void CompanyBoard(Tenant tenant, WorksLook look, float middle, (Vector3 at, Vector3 size) mark, bool lit)
    {
        var pair = look.signs[(int)((uint)tenant.id % (uint)look.signs.Length)];
        ColorUtility.TryParseHtmlString(pair[0], out var back);
        ColorUtility.TryParseHtmlString(pair[1], out var ink);
        float width = mark.size.x, height = mark.size.y;
        var image = SignFacePainter.PaintShop(tenant.name, back, ink, config.emblems.IndexOf("dot"), Mathf.RoundToInt(width * BoardPixels), Mathf.RoundToInt(height * BoardPixels));
        Board(P(middle - mark.at.x, -mark.at.z, mark.at.y), site.outward, width, height, BoardThickness, GroundModels.Surface("grey"), Painted(image, lit));
    }

    /// <summary>On the gate where it leaves room, else on the nearest clear stretch of wall, else on a stand beside the gate.</summary>
    private void BuildingName(GroundPart wall, Dictionary<string, (Vector3 at, Vector3 size)> gate, float middle, float reach)
    {
        const string finish = "steel";
        if (gate.TryGetValue("plate", out var spot))
        {
            NamePlate(P(middle - spot.at.x, -spot.at.z, spot.at.y), site.outward, spot.size.x, Mathf.Min(spot.size.y, spot.size.x / 3f), finish);
            return;
        }
        if (wall.markers.TryGetValue("plate", out spot))
        {
            int count = Mathf.Max(1, Mathf.RoundToInt(site.length / wall.bounds.size.x));
            float unit = site.length / count, scale = unit / wall.bounds.size.x, width = spot.size.x * Mathf.Min(1f, scale), best = float.MaxValue;
            for (int i = 0; i <= count; i++)
            {
                float x = unit * (i + .5f) + (wall.bounds.center.x - spot.at.x) * scale, away = Mathf.Abs(x - middle) - width * .5f;
                if (x < width * .5f || x > site.length - width * .5f || away < reach) continue;
                // At the same distance the right side comes first.
                if (away - (x > middle ? .01f : 0f) < Mathf.Abs(best - middle) - width * .5f) best = x;
            }
            if (best < float.MaxValue)
            {
                NamePlate(P(best, -spot.at.z, spot.at.y), site.outward, width, Mathf.Min(spot.size.y, width / 3f), finish);
                return;
            }
        }
        foreach (int s in new[] { 1, -1 })
        {
            float x = middle + s * (reach + StandGap);
            if (!CanStand(x)) continue;
            street.Add(GroundModels.Part("item/plate_stand"), At(x, -StandOut, 0f));
            NamePlate(P(x, -StandOut - DirectoryFace + .018f, DirectoryFoot + SmallStandHeight * .5f), site.outward, SmallStandWidth, SmallStandHeight, finish);
            return;
        }
    }

    private bool CanStand(float x) => x > StandRadius && x < site.length - StandRadius && IsFree(x, -StandOut, StandRadius);

    private void Directory(float middle, float reach)
    {
        foreach (int s in new[] { -1, 1 })
        {
            float x = middle + s * (reach + StandGap);
            if (!CanStand(x)) continue;
            int lines = Mathf.Clamp(plan.directory.Count, DirectoryLines, MaxDirectoryLines);
            var image = SignFacePainter.PaintDirectory(building.name, plan.directory, lines,
                Mathf.RoundToInt(DirectoryWidth * BoardPixels * 1.6f), Mathf.RoundToInt(DirectoryHeight * BoardPixels * 1.6f));
            street.Add(GroundModels.Part("item/board_stand"), At(x, -StandOut, 0f));
            if (image != null)
                street.Picture(P(x - DirectoryWidth * .5f, -StandOut - DirectoryFace, DirectoryFoot), site.right * DirectoryWidth, Vector3.up * DirectoryHeight, Painted(image, false));
            return;
        }
    }

    /// <summary>The name on the gate posts and the standing sign of the site, over the blank plates their models have.</summary>
    private void SiteNames()
    {
        foreach (var (place, board) in SiteBoards)
        {
            void Write(float x, float y, float z, float width, float height, int side, string finish)
                => NamePlate(place.MultiplyPoint3x4(new Vector3(x, y, z * side)), place.MultiplyVector(Vector3.forward * side).normalized, width, height, finish);
            if (board == GroundSiteParts.Board.Gate)
            {
                Write(-2.65f, 1.525f, .03f, .4f, .2f, 1, "steel");
                Write(2.65f, 1.525f, .03f, .4f, .2f, 1, "steel");
            }
            else
                foreach (int side in new[] { -1, 1 }) Write(0f, .9f, .155f, 2.2f, .7f, side, "site");
        }
    }
}
