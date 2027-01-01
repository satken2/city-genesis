using System;
using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>
/// Builds the shops of one building's ground floor: piers, band, awnings or arches and the entrance of the building's own look,
/// and for each unit a shop front, the room behind it and a sign.
/// Which shop stands where is decided by <see cref="TenantPlan"/>, and what is in it by <see cref="ShopLayout"/>.
/// </summary>
public sealed class GroundFloorBuilder
{
    private const float FrontWidth = 4f, FrontHeight = 2.86f;     // Modeled size of every shop front.
    private const float HeadHeight = 2.26f;                       // Doors keep their height; only what is above this stretches.
    private const float FrontDepth = .24f;                        // Thickness of a front with its frame.
    private const float PierTrim = .04f;                          // Base of a pier beyond its shaft, both sides together.
    private const float MinEntrance = 2.4f, EntranceShare = .4f;  // The entrance narrows on a short front, to leave room for a shop.
    private const float WallStart = .17f;                         // Rooms start behind the shop front.
    private const float FloorLift = .01f;                         // Above the ground panel of the building.
    private const float CeilingAbove = .05f;
    private const float SignMargin = .45f, MaxSignWidth = 4.6f, SignThickness = .1f, SignFrame = .025f;
    private const float SignPixels = 220f;                        // Per meter.
    private const float PanelWidth = .95f, PanelHeight = .79f, PanelThickness = .24f, PanelGap = .25f;
    private const float BladeSize = .42f, BladeThickness = .07f, BladeGap = .05f, BladeBelow = .05f;     // Small sign of each shop, just under the band.
    private const int MaxPanels = 10, PanelPixels = 224;
    private const string DefaultPoster = "en";
    private static readonly Color LobbyLight = new(1f, .96f, .88f);

    private static GroundFloorConfig config;

    private readonly GroundFloorSite site;
    private readonly BuildingSummary building;
    private readonly IReadOnlyList<Tenant> tenants;
    private readonly string language;
    private readonly GroundAssembly view;
    private readonly Quaternion facing;
    private readonly GroundMesh street;
    private readonly float line;                                  // Where the piers stand: the wall line, or the shop fronts when those come forward.

    public GroundFloorBuilder(GroundFloorSite site, BuildingSummary building, IReadOnlyList<Tenant> tenants, string language, GroundAssembly view)
    {
        this.site = site;
        this.building = building;
        this.tenants = tenants;
        this.language = language;
        this.view = view;
        facing = Quaternion.LookRotation(site.outward, Vector3.up);
        line = Mathf.Min(0f, site.shop);
        street = new GroundMesh(Outdoors);
        config ??= JsonConvert.DeserializeObject<GroundFloorConfig>(Resources.Load<TextAsset>("Config/ground_floor").text);
    }

    /// <summary>The look shares materials with the building, drawn as on the building itself.</summary>
    private Material Outdoors(Material source)
    {
        var material = BuildingManager.CloseMaterial(BuildingColorSlots.Paint(BuildingMeshBuilder.SharedMaterial(source), building));
        return building.has_power ? GroundModels.Street(material) : GroundModels.Indoor(material, Color.black);
    }

    private GroundPart Shell(string name) => GroundModels.Part($"{site.shell}/{name}");

    public IEnumerator Build()
    {
        GroundPart band = Shell("band"), pier = Shell("pier"), portal = Shell("portal");
        var bays = new List<GroundPart>();
        for (GroundPart bay; (bay = Shell("bay" + (bays.Count + 1))) != null;) bays.Add(bay);
        float post = pier.bounds.size.x - PierTrim, proud = pier.bounds.max.z - line, reach = -pier.bounds.min.z;
        float entrance = portal != null && site.floors > 1
            ? Mathf.Min(portal.bounds.size.x + post, Mathf.Max(MinEntrance, site.length * EntranceShare)) : 0f;
        var plan = TenantPlan.Create(tenants, NeedsFootTraffic, site.length, entrance, site.floors, site.area * site.floors);

        Fill(band, 0f, site.length, 0f, 0f);
        if (site.apron > SignThickness)
            street.Face(site.Point(0f, -site.apron, FloorLift), site.right * site.length, site.outward * -site.apron, GroundModels.Surface("concrete"));

        var edges = new List<float>();
        void Edge(float x) { if (!edges.Exists(e => Mathf.Abs(e - x) < .01f)) edges.Add(x); }
        foreach (var unit in plan.units) { Edge(unit.x); Edge(unit.x + unit.width); }
        if (plan.doorWidth > 0f) { Edge(plan.doorX); Edge(plan.doorX + plan.doorWidth); }
        // Piers that do not reach the shop fronts leave a passage behind them, walled off at both ends and beside the entrance.
        bool passage = site.shop > reach;
        float deeper = (site.shop + FrontDepth) / reach;
        foreach (float edge in edges)
        {
            float x = Mathf.Clamp(edge, post * .5f, site.length - post * .5f);
            bool wall = passage && (x != edge || (plan.doorWidth > 0f && (Mathf.Abs(edge - plan.doorX) < .01f || Mathf.Abs(edge - plan.doorX - plan.doorWidth) < .01f)));
            street.Add(pier, At(x, line, 0f), wall ? v => new Vector3(v.x, v.y, v.z < 0f ? v.z * deeper : v.z) : null);
            if (passage && !wall) street.Add(pier, At(x, site.shop, 0f));
        }
        // The pier stands wholly inside the front at both ends and astride the boundary elsewhere.
        float Left(float x) => x + (x < .01f ? post : post * .5f);
        float Right(float x) => x - (x > site.length - .01f ? post : post * .5f);

        var rooms = new List<GroundMesh>();
        if (plan.doorWidth > 0f)
        {
            float left = Left(plan.doorX), right = Right(plan.doorX + plan.doorWidth);
            Fill(portal, left, right, line, 0f);
            var lobby = new GroundMesh(material => GroundModels.Indoor(material, building.has_power ? LobbyLight : Color.black));
            var hall = GroundModels.Part("front/lobby");
            var opening = portal.markers["opening"].size;
            lobby.Add(hall, At((left + right) * .5f, line, 0f), Fit(hall, opening.x * (right - left) / portal.bounds.size.x, opening.y));
            rooms.Add(lobby);
        }
        for (int i = 0; i < plan.units.Count; i++)
        {
            var unit = plan.units[i];
            rooms.Add(Shop(unit, Left(unit.x), Right(unit.x + unit.width), band, bays.Count > 0 ? bays[i % bays.Count] : null, proud));
            yield return RenderWorkScheduler.Continue;
        }
        FloorSigns(plan);

        var join = BackgroundWork.Run(() =>
        {
            street.Join();
            foreach (var room in rooms) room.Join();
        });
        yield return Utils.WaitTask(join);
        if (join.IsFaulted) throw join.Exception;
        // Sunlight is already kept out of the rooms by the building, so only what stands on the street casts shadows.
        street.Create("Street", view, true);
        foreach (var room in rooms)
        {
            yield return RenderWorkScheduler.Continue;
            room.Create("Shop", view, false);
        }
    }

    private static bool NeedsFootTraffic(int variant)
    {
        var bonus = MasterDataStore.Instance.GetAgentMaster(variant)?.max_traffic_sales_bonus;
        if (bonus == null) return false;
        foreach (float value in bonus.Values) if (value > 0f) return true;
        return false;
    }

    /// <summary>A part at a place in front coordinates. yaw is counterclockwise from above, 0 facing the street.</summary>
    private Matrix4x4 At(float x, float y, float z, float yaw = 0f)
        => Matrix4x4.TRS(site.Point(x, y, z), facing * Quaternion.Euler(0f, -yaw, 0f), Vector3.one);

    /// <summary>Repeat a part from left to right, stretched a little to fill the width.</summary>
    private void Fill(GroundPart part, float left, float right, float y, float z)
    {
        int count = Mathf.Max(1, Mathf.RoundToInt((right - left) / part.bounds.size.x));
        float width = (right - left) / count;
        for (int i = 0; i < count; i++)
            street.Add(part, Matrix4x4.TRS(site.Point(left + width * (i + .5f), y, z), facing, new Vector3(width / part.bounds.size.x, 1f, 1f)));
    }

    /// <summary>One unit. Returns the room with what is in it; the front and what stands outside go with the street.</summary>
    private GroundMesh Shop(FrontUnit unit, float left, float right, GroundPart band, GroundPart bay, float proud)
    {
        var tenant = unit.tenant;
        var look = tenant != null ? config.Find(tenant.variant, language, tenant.id) : config.vacant;
        bool lit = building.has_power && (tenant == null || tenant.status == Constants.STATUS_ACTIVE);
        var light = lit ? new Color(look.light[0], look.light[1], look.light[2]) : Color.black;
        var room = new GroundMesh(material => GroundModels.Indoor(material, light));
        float width = right - left, center = (left + right) * .5f, height = site.top + CeilingAbove, depth = site.depth, side = depth - WallStart;
        Vector3 up = Vector3.up, outward = site.outward;
        var wall = GroundModels.Surface(look.wall);
        room.Face(Inside(left, 0f, FloorLift), site.right * width, outward * -depth, GroundModels.Surface(look.floor));
        room.Face(Inside(left, depth, height), site.right * width, outward * side, GroundModels.Surface(look.ceiling));
        room.Face(Inside(left, depth, 0f), site.right * width, up * height, wall);
        room.Face(Inside(left, WallStart, 0f), outward * -side, up * height, wall);
        room.Face(Inside(right, depth, 0f), outward * side, up * height, wall);

        var front = GroundModels.Part("front/" + look.front, language);
        street.Add(front, At(center, site.shop, 0f), Fit(front, width, site.top));
        // A front with an awning of its own takes none from the building.
        var awning = GroundModels.Part($"front/{look.front}_awning", language);
        if (awning != null) Fill(awning, left, right, site.shop, site.top - FrontHeight);
        if (bay != null && (awning == null || !bay.markers.ContainsKey("awning"))) Fill(bay, left, right, line, 0f);
        foreach (var item in ShopLayout.Place(look, tenant?.id ?? 0, width, depth, height))
            (item.Outdoors ? street : room).Add(GroundModels.Part("item/" + item.model, language), At(center + item.x, site.shop + item.y, item.z, item.yaw));
        if (tenant == null) Poster(left, width);
        else if (look.signs.Length > 0)
        {
            Sign(tenant, look, band, center, Mathf.Min(unit.width - SignMargin, MaxSignWidth), lit);
            Blade(tenant, look, right + (unit.x + unit.width - right) * .5f, proud, lit);
        }
        return room;
    }

    /// <summary>A point of the room in front coordinates. y starts from the shop front.</summary>
    private Vector3 Inside(float x, float y, float z) => site.Point(x, site.shop + y, z);

    /// <summary>Stretch a front to the unit. The door keeps its width, given by the marker, unless the unit is narrower.</summary>
    private static Func<Vector3, Vector3> Fit(GroundPart front, float width, float height)
    {
        // The modeled right-hand side, seen from the street, is -X.
        var door = front.markers["door"];
        float doorWidth = door.size.x, from = -door.at.x - doorWidth * .5f, sides = FrontWidth - doorWidth;
        float side = sides > .001f ? Mathf.Max(0f, width - doorWidth) / sides : 1f, middle = Mathf.Min(1f, width / doorWidth);
        float start = -width * .5f + (from + FrontWidth * .5f) * side, end = start + doorWidth * middle;
        float above = (height - HeadHeight) / (FrontHeight - HeadHeight);
        return v =>
        {
            float x = -v.x;
            x = x < from ? -width * .5f + (x + FrontWidth * .5f) * side : x <= from + doorWidth ? start + (x - from) * middle : end + (x - from - doorWidth) * side;
            return new Vector3(-x, v.y <= HeadHeight ? v.y : HeadHeight + (v.y - HeadHeight) * above, v.z);
        };
    }

    private void Sign(Tenant tenant, ShopLook look, GroundPart band, float center, float width, bool lit)
    {
        var (at, size) = band.markers["sign"];
        var (back, ink) = Colors(look, tenant.id);
        var image = SignFacePainter.PaintShop(tenant.name, back, ink, config.emblems.IndexOf(look.emblem),
            Mathf.RoundToInt(width * SignPixels), Mathf.RoundToInt(size.y * SignPixels));
        float bottom = at.y - size.y * .5f;
        street.Box(site.Point(center, -at.z - SignThickness * .5f, at.y), site.right * (width * .5f), Vector3.up * (size.y * .5f),
            site.outward * (SignThickness * .5f), GroundModels.Surface("black"));
        street.Picture(site.Point(center - width * .5f + SignFrame, -at.z - SignThickness - .0015f, bottom + SignFrame),
            site.right * (width - SignFrame * 2f), Vector3.up * (size.y - SignFrame * 2f), Painted(image, lit));
    }

    private static (Color back, Color ink) Colors(ShopLook look, int tenant)
    {
        var pair = look.signs[(int)((uint)tenant % (uint)look.signs.Length)];
        ColorUtility.TryParseHtmlString(pair[0], out var back);
        ColorUtility.TryParseHtmlString(pair[1], out var ink);
        return (back, ink);
    }

    /// <summary>A projecting sign at the right end listing the most prominent shop of each upper floor.</summary>
    private void FloorSigns(TenantPlan plan)
    {
        int count = Mathf.Min(MaxPanels, plan.upstairs.Count, (int)(((site.floors - 1) * site.floorHeight - 1f) / PanelHeight));
        if (count <= 0) return;
        var panels = new List<(int, string, Color, Color)>();
        foreach (var (floor, tenant) in plan.upstairs.GetRange(0, count))
        {
            var (back, ink) = Colors(config.Find(tenant.variant, language, tenant.id), tenant.id);
            panels.Add((floor, tenant.name, back, ink));
        }
        var image = SignFacePainter.PaintFloors(panels, PanelPixels, Mathf.RoundToInt(PanelPixels * PanelHeight / PanelWidth));
        float height = count * PanelHeight, bottom = site.floorHeight + .5f;
        float gap = PanelGap - line;
        Projecting(site.length - .35f, bottom, height, PanelWidth, PanelThickness, gap, Painted(image, building.has_power));
        for (float z = .5f; z < height; z += 1.6f) Bracket(site.length - .35f, bottom + z, .03f, gap);
    }

    /// <summary>The shop's emblem on the pier beside it, for those who come along the pavement. proud is how far the pier stands out from the wall line.</summary>
    private void Blade(Tenant tenant, ShopLook look, float x, float proud, bool lit)
    {
        var (back, ink) = Colors(look, tenant.id);
        int pixels = Mathf.RoundToInt(BladeSize * SignPixels);
        var image = SignFacePainter.PaintShop(null, back, ink, config.emblems.IndexOf(look.emblem), pixels, pixels);
        float bottom = site.top - BladeBelow - BladeSize, gap = proud + BladeGap;
        Projecting(x, bottom, BladeSize, BladeSize, BladeThickness, gap, Painted(image, lit));
        Bracket(x, bottom + BladeSize * .2f, .012f, gap);
        Bracket(x, bottom + BladeSize * .8f, .012f, gap);
    }

    /// <summary>A board standing out from the wall with the same picture on both sides.</summary>
    private void Projecting(float x, float bottom, float height, float width, float thickness, float gap, Material picture)
    {
        const float frame = .02f;
        float half = thickness * .5f;
        street.Box(site.Point(x, -gap - width * .5f, bottom + height * .5f), site.right * half, Vector3.up * (height * .5f),
            site.outward * (width * .5f), GroundModels.Surface("black"));
        Vector3 across = site.outward * (width - frame * 2f), tall = Vector3.up * (height - frame * 2f);
        street.Picture(site.Point(x - half - .0015f, -gap - frame, bottom + frame), across, tall, picture);
        street.Picture(site.Point(x + half + .0015f, -gap - width + frame, bottom + frame), -across, tall, picture);
    }

    private void Bracket(float x, float z, float half, float gap)
        => street.Box(site.Point(x, -gap * .5f, z), site.right * half, Vector3.up * half, site.outward * (gap * .5f), GroundModels.Surface("grey"));

    /// <summary>A notice on the glass of a vacant unit, in the city's language.</summary>
    private void Poster(float left, float width)
    {
        var image = Resources.Load<Texture2D>("Textures/Vacancy/" + language);
        if (image == null) image = Resources.Load<Texture2D>("Textures/Vacancy/" + DefaultPoster);
        float w = Mathf.Min(.9f, width * .3f), h = w * image.height / image.width;
        street.Picture(Inside(left + .12f, .085f, 1.5f - h * .5f), site.right * w, Vector3.up * h, Painted(image, false));
    }

    private Material Painted(Texture image, bool lit)
    {
        var source = GroundModels.SignBase;
        var material = new Material(source);
        material.SetTexture("_BaseMap", image);
        material.SetTexture("_EmissionMap", image);
        if (!lit) material.SetColor("_EmissionColor", Color.black);
        view.Own(material);
        if (image is RenderTexture) view.Own(image);
        return material;
    }
}
