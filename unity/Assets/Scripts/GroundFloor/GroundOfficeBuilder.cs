using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Builds the ground floor of an office building: its walls with clear windows, the entrance, and behind them one open office, with a reception inside the
/// doors and desks to both sides of it. The furniture is that of the largest tenant's trade, and a vacant floor is empty and dark. The building's name goes
/// on the entrance and the boards of the site, and the tenants on a directory. What is in the room is decided by <see cref="ShopLayout"/>.
/// </summary>
public sealed class GroundOfficeBuilder : GroundFrontBuilder
{
    private const float EntranceEdge = .04f;                      // The wall reaches this far behind the sides of the entrance.
    private const float WallStart = .16f, SideGap = .2f;          // Rooms start behind the outer walls.
    private const float CeilingHeight = 3f, CeilingGap = .15f;
    private const float AisleHalf = 1.2f;                         // Kept clear of desks behind the doors.
    private const float PosterWidth = .7f, PosterHeight = 1.5f;

    private readonly WorksPlan plan;
    private readonly int seed;

    public GroundOfficeBuilder(GroundFloorSite site, BuildingSummary building, IReadOnlyList<Tenant> tenants, string language, GroundAssembly view, GameObject shown)
        : base(site, building, language, view, shown)
    {
        plan = new WorksPlan(tenants, site.floors, site.area);
        seed = plan.first?.id ?? building.agent_id;
    }

    protected override IEnumerator Place()
    {
        var tenant = plan.first;
        bool lit = tenant != null && tenant.status == Constants.STATUS_ACTIVE && building.has_power;
        var look = tenant != null ? config.FindOffice(tenant.variant, language) : config.officeVacant;
        GroundPart wall = Shell("wall"), entrance = Shell("reception");
        Vector3 gate = entrance.markers["gate"].size;
        float middle = site.door, half = gate.x * .5f;
        Fill(wall, 0f, site.length, 0f, 0f, new GroundCut(site.origin, site.right, middle - half + EntranceEdge, middle + half - EntranceEdge, gate.y));
        street.Add(entrance, At(middle, 0f, 0f));
        yield return RenderWorkScheduler.Continue;

        var room = Room(lit ? new Color(look.light[0], look.light[1], look.light[2]) : Color.black);
        float height = Mathf.Min(CeilingHeight, site.floorHeight - CeilingGap);
        Enclose(room, look, height);
        float center = site.length * .5f;
        foreach (var item in ShopLayout.Place(look.items, seed, site.length - SideGap * 2f, site.depth, height, (middle - center, AisleHalf)))
            room.Add(GroundModels.Part("item/" + item.model, language), At(center + item.x, item.y, item.z, item.yaw));
        yield return RenderWorkScheduler.Continue;

        EntranceNames(entrance);
        if (tenant == null) Poster(site.Point(middle - half - PosterWidth, -.01f, 0f), PosterWidth, PosterHeight);
        Directory(plan, middle, half);
        SiteNames();
    }

    private void Enclose(GroundMesh room, OfficeLook look, float height)
    {
        float x0 = SideGap, x1 = site.length - SideGap, y0 = WallStart, y1 = site.depth;
        string[] paint = look.paints[(int)((uint)seed % (uint)look.paints.Length)];
        GroundSurface side = GroundModels.Surface(paint[1]);
        Vector3 up = Vector3.up * height, inward = site.outward * -(y1 - y0);
        room.Face(site.Point(x0, 0f, FloorLift), site.right * (x1 - x0), site.outward * -y1, GroundModels.Surface(paint[0]));
        room.Face(site.Point(x0, y1, 0f), site.right * (x1 - x0), up, GroundModels.Surface(paint[2]));
        room.Face(site.Point(x0, y0, 0f), inward, up, side);
        room.Face(site.Point(x1, y1, 0f), -inward, up, side);
        room.Face(site.Point(x0, y1, height), site.right * (x1 - x0), -inward, GroundModels.Surface("ceil_w"));
    }
}
