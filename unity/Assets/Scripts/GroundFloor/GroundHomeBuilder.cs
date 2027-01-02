using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Builds the ground floor of a home as seen from the street: clear windows with curtains and a shallow room behind each, the entrance, and everyday things
/// in front. An apartment building gets an entrance hall behind its doors and its name beside, above or in front of them; a house keeps its own door,
/// whose glass shines at night, and gets a letter box at its gate. Everything is chosen by the building's ID, so a street looks the same whenever it is drawn.
/// </summary>
public sealed class GroundHomeBuilder : GroundFrontBuilder
{
    private const float GateEdge = .04f;                          // The wall reaches this far behind the sides of the entrance.
    private const float RoomDepth = 1.7f, RoomHead = 2.6f, RoomSide = .35f, MinWindow = .25f;
    private const float WallBehind = .07f, CurtainBehind = .11f, DrapeBehind = .07f, CurtainOver = .05f;
    private const float DrapeShare = .15f, HalfOpen = .42f;
    private const float LampDrop = .1f, LitShare = .45f;
    private const float StoneOut = 1.1f, StoneGap = 1.5f, StoneRadius = 1f, StoneWidth = 1.5f, StoneHeight = .42f, StoneMiddle = .52f, StoneFace = .174f;
    private const float AgainstWall = .45f, PotRadius = .25f, BikeRadius = .9f, BikePitch = .6f;
    private const float BoxFromEnd = .2f, BoxHeight = 1.1f;
    private const int LetterLayers = 4;
    private const float LetterDepth = .008f;
    private static readonly Color Lamplight = new(.9f, .74f, .54f);

    private readonly bool apartment;
    private ShopLayout.Sequence random;
    private GroundMesh lit, dark;

    public GroundHomeBuilder(GroundFloorSite site, BuildingSummary building, string language, GroundAssembly view, GameObject shown)
        : base(site, building, language, view, shown)
    {
        apartment = site.kind == GroundFrontKind.Apartment;
        random = new ShopLayout.Sequence((uint)building.agent_id);
    }

    protected override IEnumerator Place()
    {
        lit = Room(building.has_power ? Lamplight : Color.black);
        dark = Room(Color.black);
        GroundPart wall = Shell("wall"), portal = apartment ? Shell("portal") : null;
        float half = portal != null ? portal.markers["gate"].size.x * .5f - GateEdge : 0f;
        Fill(wall, 0f, site.length, 0f, 0f,
            portal != null ? new GroundCut(site.origin, site.right, site.door - half, site.door + half, portal.markers["gate"].size.y) : null);
        yield return RenderWorkScheduler.Continue;
        Windows(wall, half);
        yield return RenderWorkScheduler.Continue;
        if (portal != null) Entrance(portal);
        else House();
    }

    private bool Chance(float share) => random.Next(1000) < share * 1000f;

    private void Windows(GroundPart wall, float half)
    {
        int count = Mathf.Max(1, Mathf.RoundToInt(site.length / wall.bounds.size.x));
        float unit = site.length / count, scale = unit / wall.bounds.size.x;
        for (int i = 0; i < count; i++)
            for (int k = 1; wall.markers.TryGetValue("window" + k, out var window); k++)
            {
                float middle = unit * (i + .5f) + (wall.bounds.center.x - window.at.x) * scale, width = window.size.x * scale;
                float left = middle - width * .5f, right = middle + width * .5f;
                // Of a window the entrance covers partly, the part that stays in view gets the curtain.
                if (half > 0f && left < site.door && right > site.door - half) right = Mathf.Min(right, site.door - half);
                else if (half > 0f && right > site.door && left < site.door + half) left = Mathf.Max(left, site.door + half);
                if (right - left > MinWindow) Window(left, right, window.at.y - window.size.y * .5f, window.at.y + window.size.y * .5f, -window.at.z);
            }
    }

    /// <summary>A window with its glass at y: the room behind it, its lamp, and the curtains drawn in one of several ways.</summary>
    private void Window(float left, float right, float sill, float head, float y)
    {
        bool on = Chance(LitShare);
        var room = on ? lit : dark;
        float width = right - left, front = y + WallBehind, back = front + RoomDepth;
        // A bay stands before the wall, where a room wider than its window would show from the side.
        float side = y < 0f ? .02f : RoomSide, x0 = Mathf.Max(0f, left - side), x1 = Mathf.Min(site.length, right + side);
        var paint = GroundModels.Surface(random.Next(2) == 0 ? "offwhite" : "cream");
        Vector3 up = Vector3.up * RoomHead;
        room.Face(site.Point(x0, back, 0f), site.right * (x1 - x0), up, paint);
        room.Face(site.Point(x0, front, 0f), site.outward * -RoomDepth, up, paint);
        room.Face(site.Point(x1, back, 0f), site.outward * RoomDepth, up, paint);
        room.Face(site.Point(x0, front, FloorLift * 2f), site.right * (x1 - x0), site.outward * -RoomDepth, GroundModels.Surface("wood"));
        room.Face(site.Point(x0, back, RoomHead), site.right * (x1 - x0), site.outward * RoomDepth, GroundModels.Surface("white"));
        room.Add(GroundModels.Part("item/lamp_globe"), At((left + right) * .5f, front + RoomDepth * .6f, RoomHead + LampDrop));

        float cloth = front + CurtainBehind, low = Mathf.Max(.03f, sill - CurtainOver), tall = head + CurtainOver - low;
        int way = random.Next(10);
        if (way < 2) Hang(room, "blind", left, right, cloth, Chance(.4f) ? low + tall * .45f : low, head + CurtainOver);
        else
        {
            bool open = way < 5;
            string drape = "drape" + random.Next(4);
            Hang(room, "lace", open ? left + width * HalfOpen : left, right, cloth, low, low + tall);
            Hang(room, drape, left, left + width * DrapeShare, cloth + DrapeBehind, low, low + tall);
            Hang(room, drape, right - width * DrapeShare, right, cloth + DrapeBehind, low, low + tall);
            if (open && back - front > 1f && width > .8f) room.Add(GroundModels.Part("item/bookcase"), At(left + width * .2f, back, 0f));
        }
    }

    /// <summary>Stretch a cloth or blind of 1 m square to its place.</summary>
    private void Hang(GroundMesh room, string item, float left, float right, float y, float low, float high)
        => room.Add(GroundModels.Part("item/" + item), Matrix4x4.TRS(site.Point((left + right) * .5f, y, low), facing, new Vector3(right - left, high - low, 1f)));

    // ---------------------------------------------------------------- Apartment buildings

    private void Entrance(GroundPart portal)
    {
        street.Add(portal, At(site.door, 0f, 0f));
        var opening = portal.markers["opening"].size;
        float half = portal.markers["gate"].size.x * .5f;
        var lobby = Room(building.has_power ? LobbyLight : Color.black);
        foreach (string mark in portal.markers.Keys)
        {
            var (at, size) = portal.markers[mark];
            Vector3 place = site.Point(site.door - at.x, -at.z, at.y);
            int split = mark.IndexOf('_');
            string finish = split > 0 ? mark[(split + 1)..] : null;
            if (mark.StartsWith("hall", System.StringComparison.Ordinal))
            {
                var hall = GroundModels.Part("front/" + mark);
                lobby.Add(hall, At(site.door - at.x, -at.z, at.y), Fit(hall, opening.x, opening.y));
            }
            else if (mark.StartsWith("plate_", System.StringComparison.Ordinal)) NamePlate(place, site.outward, size.x, size.y, finish);
            else if (mark.StartsWith("letters_", System.StringComparison.Ordinal)) Letters(place, size.x, size.y, finish);
            else if (mark == "stone") NameStone(half);
        }
        if (portal.markers.ContainsKey("attended")) return;      // A caretaker keeps the front clear.
        // Bicycles along the wall, on the side with more room first.
        int parked = 2 + random.Next(4);
        foreach (int s in new[] { -1, 1 })
            for (float x = site.door + s * (half + 1.4f); parked > 0 && x > .7f && x < site.length - .7f; x += s * BikePitch)
                if (IsFree(x, -AgainstWall - .5f, BikePitch * .5f) && parked-- > 0)
                    street.Add(GroundModels.Part("item/bicycle" + random.Next(4)), At(x, -AgainstWall - .5f, 0f, 90f + random.Next(9) - 4f));
    }

    /// <summary>Letters standing off the wall, given depth by layers.</summary>
    private void Letters(Vector3 center, float width, float height, string finish)
    {
        var look = config.finishes[finish];
        var material = Painted(SignFacePainter.PaintLetters(building.name, look.Ink, look.serif, Mathf.RoundToInt(width * BoardPixels * 1.4f), Mathf.RoundToInt(height * BoardPixels * 1.4f)), building.has_power, true);
        if (material == null) return;
        Vector3 corner = center - site.right * (width * .5f) - Vector3.up * (height * .5f);
        for (int i = 1; i <= LetterLayers; i++) street.Picture(corner + site.outward * (LetterDepth * i), site.right * width, Vector3.up * height, material);
    }

    /// <summary>A stone with the name beside the way to the door, where the site leaves room for it.</summary>
    private void NameStone(float half)
    {
        if (string.IsNullOrWhiteSpace(building.name)) return;
        float out_ = site.apron + StoneOut;
        foreach (int s in new[] { 1, -1 })
        {
            float x = site.door + s * (half + StoneGap);
            if (x < StoneRadius || x > site.length - StoneRadius || !OnParcel(x, out_) || !IsFree(x, -out_, StoneRadius)) continue;
            street.Add(GroundModels.Part("item/namestone"), At(x, -out_, 0f));
            var look = config.finishes["stone"];
            var picture = Painted(SignFacePainter.PaintName(building.name, look.Back, look.Ink, look.serif, Mathf.RoundToInt(StoneWidth * BoardPixels), Mathf.RoundToInt(StoneHeight * BoardPixels)), false);
            if (picture != null)
                street.Picture(site.Point(x - StoneWidth * .5f, -out_ - StoneFace, StoneMiddle - StoneHeight * .5f), site.right * StoneWidth, Vector3.up * StoneHeight, picture);
            return;
        }
    }

    private bool OnParcel(float x, float outward)
    {
        var parcel = BuildingMeshUtils.ResolveParcelContext(building, out _, out _);
        if (parcel == null) return false;
        foreach (float side in new[] { -StoneRadius, StoneRadius })
        {
            Vector3 p = site.Point(x + side, -outward - .3f, 0f);
            if (!PolygonUtils.Contains(parcel, new Vector2(p.x, p.z))) return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- Houses

    private void House()
    {
        bool evening = Chance(.7f);
        float reach = 0f;
        if (site.HasEntrance)
        {
            var door = Shell("door");
            street.Add(door, At(site.door, 0f, 0f));
            if (Shell("glow") is GroundPart glow) (evening ? lit : dark).Add(glow, At(site.door, 0f, 0f));
            reach = Mathf.Max(-door.bounds.min.x, door.bounds.max.x);
            // Flower pots at the foot of the entrance.
            for (int i = random.Next(4); i > 0; i--)
            {
                float x = site.door + (i % 2 == 0 ? -1f : 1f) * (reach + .25f + .35f * (i / 2)), y = -AgainstWall * .7f;
                if (IsFree(x, y, PotRadius)) street.Add(GroundModels.Part("item/pot" + random.Next(3)), At(x, y, 0f, random.Next(360)));
            }
            LetterBox();
        }
        int side = random.Next(2) * 2 - 1;
        float bike = site.door + side * (reach + 1.9f), bin = side > 0 ? .6f : site.length - .6f;
        if (Chance(.6f) && bike > BikeRadius && bike < site.length - BikeRadius && IsFree(bike, -AgainstWall, BikeRadius))
            street.Add(GroundModels.Part("item/bicycle" + random.Next(4)), At(bike, -AgainstWall, 0f, random.Next(2) * 180f));
        if (Chance(.5f) && Mathf.Abs(bin - site.door) > reach + .6f && IsFree(bin, -AgainstWall, .5f))
            street.Add(GroundModels.Part(random.Next(2) == 0 ? "item/bin_green" : "item/bin_grey"), At(bin, -AgainstWall, 0f));
    }

    /// <summary>On the post at one end of the gate, facing the road.</summary>
    private void LetterBox()
    {
        var parcel = ModularBuildingMeshBuilder.SitePolygon(building, ModularBuildingMeshBuilder.GetModelType(building), out Vector3 center, out bool graded);
        var footprint = BuildingMeshUtils.GetFootprint(building);
        int suffix = ModularBodyBuilder.ResolveBuildingVariant(site.prefix, BuildingMeshUtils.ResolveModelId(site.prefix, building.visual_variant));
        if (parcel == null || !ModularBodyBuilder.TryGetGate(parcel, ModularBuildingMeshBuilder.ResolveBodyOutline(building, footprint), footprint, site.prefix, suffix,
            out Matrix4x4 gate, out Bounds bounds)) return;
        Vector3 at = gate.MultiplyPoint3x4(new Vector3(bounds.max.x - BoxFromEnd, BoxHeight, bounds.max.z));
        if (!graded) at.y += Utils.GetGroundHeight(new Vector3(center.x + at.x, 1000f, center.z + at.z)) - center.y;
        street.Add(GroundModels.Part("item/letterbox"), Matrix4x4.TRS(at, gate.rotation, Vector3.one));
    }
}
