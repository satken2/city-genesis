using System;
using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>
/// Builds the ground floor of one building as seen from the street. What the front consists of depends on the parts of the look
/// (<see cref="GroundFrontKind"/>); this class holds what every kind shares: placing parts along the front, painted boards, and joining the meshes.
/// </summary>
public abstract class GroundFrontBuilder
{
    private const float FrontWidth = 4f, FrontHeight = 2.86f;     // Modeled size of every shop front and hall.
    private const float HeadHeight = 2.26f;                       // Doors keep their height; only what is above this stretches.
    protected const float FloorLift = .01f;                       // Above the ground panel of the building.
    protected const float BoardPixels = 220f;                     // Per meter.
    private const float PictureLift = .0015f;
    private const string DefaultPoster = "en";
    private const int LetterLayers = 4;
    private const float LetterDepth = .008f;
    protected const float StandGap = .9f, StandOut = .8f, DirectoryFoot = .55f, DirectoryFace = .023f;
    private const float StandRadius = .6f, DirectoryWidth = 1.1f, DirectoryHeight = 1.35f;
    private const int DirectoryLines = 4, MaxDirectoryLines = 8;
    protected static readonly Color LobbyLight = new(1f, .96f, .88f);

    protected static GroundFloorConfig config;

    protected readonly GroundFloorSite site;
    protected readonly BuildingSummary building;
    protected readonly string language;
    protected readonly GroundAssembly view;
    protected readonly Quaternion facing;
    protected readonly GroundMesh street;
    protected readonly List<GroundMesh> rooms = new();
    private readonly GameObject shown;

    protected GroundFrontBuilder(GroundFloorSite site, BuildingSummary building, string language, GroundAssembly view, GameObject shown)
    {
        this.site = site;
        this.building = building;
        this.language = language;
        this.view = view;
        this.shown = shown;
        facing = Quaternion.LookRotation(site.outward, Vector3.up);
        street = new GroundMesh(Outdoors);
        config ??= JsonConvert.DeserializeObject<GroundFloorConfig>(Resources.Load<TextAsset>("Config/ground_floor").text);
    }

    /// <param name="shown">The building's object, whose site tells where things can stand.</param>
    public static GroundFrontBuilder Create(GroundFloorSite site, BuildingSummary building, IReadOnlyList<Tenant> tenants, string language,
        GroundAssembly view, GameObject shown) => site.kind switch
    {
        GroundFrontKind.Shops => new GroundFloorBuilder(site, building, tenants, language, view, shown),
        GroundFrontKind.Works => new GroundWorksBuilder(site, building, tenants, language, view, shown),
        GroundFrontKind.Office => new GroundOfficeBuilder(site, building, tenants, language, view, shown),
        _ => new GroundHomeBuilder(site, building, language, view, shown),
    };

    public IEnumerator Build()
    {
        yield return Place();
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
            room.Create("Room", view, false);
        }
    }

    /// <summary>Fill street and rooms.</summary>
    protected abstract IEnumerator Place();

    /// <summary>The look shares materials with the building, drawn as on the building itself.</summary>
    private Material Outdoors(Material source)
    {
        var material = BuildingManager.CloseMaterial(BuildingColorSlots.Paint(BuildingMeshBuilder.SharedMaterial(source), building));
        return building.has_power ? GroundModels.Street(material) : GroundModels.Indoor(material, Color.black);
    }

    protected GroundPart Shell(string name) => GroundModels.Part($"{site.shell}/{name}");

    /// <summary>A mesh for the inside, whose faces glow with their own color times light.</summary>
    protected GroundMesh Room(Color light)
    {
        var room = new GroundMesh(material => GroundModels.Indoor(material, light));
        rooms.Add(room);
        return room;
    }

    /// <summary>A part at a place in front coordinates. yaw is counterclockwise from above, 0 facing the street.</summary>
    protected Matrix4x4 At(float x, float y, float z, float yaw = 0f)
        => Matrix4x4.TRS(site.Point(x, y, z), facing * Quaternion.Euler(0f, -yaw, 0f), Vector3.one);

    /// <summary>Repeat a part from left to right, stretched a little to fill the width, as the building does with its walls. Returns the scale of a part.</summary>
    protected float Fill(GroundPart part, float left, float right, float y, float z, GroundCut? cut = null)
    {
        int count = Mathf.Max(1, Mathf.RoundToInt((right - left) / part.bounds.size.x));
        float width = (right - left) / count, scale = width / part.bounds.size.x;
        for (int i = 0; i < count; i++)
            street.Add(part, Matrix4x4.TRS(site.Point(left + width * (i + .5f) + part.bounds.center.x * scale, y, z), facing, new Vector3(scale, 1f, 1f)), null, cut);
        return scale;
    }

    /// <summary>Stretch a front or hall to an opening. The door keeps its width, given by the marker, unless the opening is narrower.</summary>
    protected static Func<Vector3, Vector3> Fit(GroundPart front, float width, float height)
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

    /// <summary>Whether a thing of the given radius can stand in front of the building without meeting what the site already has.</summary>
    protected bool IsFree(float x, float y, float radius) => GroundSiteParts.IsFree(shown, site.Point(x, y, 0f), radius);

    private protected IReadOnlyList<(Matrix4x4 place, GroundSiteParts.Board board)> SiteBoards => GroundSiteParts.Names(building.agent_id, shown);

    /// <summary>A picture on a board whose back touches the plane at the center and faces along forward.</summary>
    protected void Board(Vector3 center, Vector3 forward, float width, float height, float thickness, GroundSurface body, Material picture)
    {
        Vector3 right = Vector3.Cross(forward, Vector3.up).normalized * (width * .5f), up = Vector3.up * (height * .5f);
        street.Box(center + forward * (thickness * .5f), right, up, forward * (thickness * .5f), body);
        if (picture != null) street.Picture(center - right - up + forward * (thickness + PictureLift), right * 2f, up * 2f, picture);
    }

    /// <summary>A notice in the city's language that the place is vacant.</summary>
    protected void Poster(Vector3 lowerLeft, float maxWidth, float center)
    {
        var image = Resources.Load<Texture2D>("Textures/Vacancy/" + language);
        if (image == null) image = Resources.Load<Texture2D>("Textures/Vacancy/" + DefaultPoster);
        float w = Mathf.Min(.9f, maxWidth), h = w * image.height / image.width;
        street.Picture(lowerLeft + Vector3.up * (center - h * .5f), site.right * w, Vector3.up * h, Painted(image, false));
    }

    protected Material Painted(Texture image, bool lit, bool cutOut = false)
    {
        if (image == null) return null;
        var material = new Material(cutOut ? GroundModels.LetterBase : GroundModels.SignBase);
        material.SetTexture("_BaseMap", image);
        material.SetTexture("_EmissionMap", image);
        if (!lit) material.SetColor("_EmissionColor", Color.black);
        view.Own(material);
        if (image is RenderTexture) view.Own(image);
        return material;
    }

    /// <summary>The building's name on a plate of one of the finishes, fixed to the plane at center.</summary>
    protected void NamePlate(Vector3 center, Vector3 forward, float width, float height, string finish)
    {
        if (string.IsNullOrWhiteSpace(building.name)) return;
        var look = config.finishes[finish];
        var image = SignFacePainter.PaintName(building.name, look.Back, look.Ink, look.serif, Mathf.RoundToInt(width * BoardPixels * 1.6f), Mathf.RoundToInt(height * BoardPixels * 1.6f));
        Board(center, forward, width, height, .02f, GroundModels.Surface("grey"), Painted(image, false));
    }

    /// <summary>The building's name where the entrance has room for it: plates and letters in the finish named by the marker.</summary>
    protected void EntranceNames(GroundPart entrance)
    {
        foreach (var (mark, (at, size)) in entrance.markers)
        {
            int split = mark.IndexOf('_');
            if (split < 0) continue;
            Vector3 place = site.Point(site.door - at.x, -at.z, at.y);
            string finish = mark[(split + 1)..];
            if (mark.StartsWith("plate_", StringComparison.Ordinal)) NamePlate(place, site.outward, size.x, size.y, finish);
            else if (mark.StartsWith("letters_", StringComparison.Ordinal)) Letters(place, size.x, size.y, finish);
        }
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

    protected bool CanStand(float x) => x > StandRadius && x < site.length - StandRadius && IsFree(x, -StandOut, StandRadius);

    /// <summary>The companies in the building and their floors, on a board beside the entrance. A single company needs none.</summary>
    protected void Directory(WorksPlan plan, float middle, float reach)
    {
        if (plan.directory.Count < 2) return;
        foreach (int s in new[] { -1, 1 })
        {
            float x = middle + s * (reach + StandGap);
            if (!CanStand(x)) continue;
            int lines = Mathf.Clamp(plan.directory.Count, DirectoryLines, MaxDirectoryLines);
            var image = SignFacePainter.PaintDirectory(building.name, plan.directory, lines,
                Mathf.RoundToInt(DirectoryWidth * BoardPixels * 1.6f), Mathf.RoundToInt(DirectoryHeight * BoardPixels * 1.6f));
            street.Add(GroundModels.Part("item/board_stand"), At(x, -StandOut, 0f));
            if (image != null)
                street.Picture(site.Point(x - DirectoryWidth * .5f, -StandOut - DirectoryFace, DirectoryFoot), site.right * DirectoryWidth, Vector3.up * DirectoryHeight, Painted(image, false));
            return;
        }
    }

    /// <summary>The name on the gate posts and the standing sign of the site, over the blank plates their models have.</summary>
    protected void SiteNames()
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
