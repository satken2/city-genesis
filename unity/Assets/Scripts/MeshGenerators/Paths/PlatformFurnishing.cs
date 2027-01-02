using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// One platform face: the deck between a track-side edge and either the platform's outer edge or another track's edge,
/// over one continuous run of the owning track's rendering points.
/// Near/Far are signed offsets from the path centerline (positive rightward), indexed from Start.
/// </summary>
public sealed class PlatformFace
{
    public List<Vector3> Points;
    public Vector3[] RightDir;
    public float[] CumulativeLength;
    public int Start, End;
    public float[] Near, Far;
    /// <summary>Whether the far edge also faces a track (an island), instead of being the platform's outer edge.</summary>
    public bool TwoTracks;
    /// <summary>The other path sharing this face (two tracks joined into one island), or null.</summary>
    public PathSummary Partner;
}

/// <summary>
/// Furnish platform faces: the equipment selected on the station path (a shelter and point furniture), and on passenger platforms the signs and clocks
/// every station has.
///
/// Equipment belongs to the face, not to a track, so a face has one set whatever tracks border it. The shelter roof
/// stretches to the face width and its posts stand on the face centerline; furniture stands on one row (the centerline
/// of an island, along the outer edge otherwise). A face shared by two paths takes each item if either path selects it,
/// so the result does not depend on which of the two draws the face. Vending machines come with the bins.
///
/// Under the ground a ceiling with its own posts and lamps takes the place of the shelter, whichever is selected.
///
/// Part conventions (resolved variant folder → type folder, like other track parts):
///   shelter{n}_roof ... origin on the face centerline at track-surface height, authored AUTHORED_FACE_WIDTH wide
///                       (X ±2m); stretched in X to the face width, so only members that tolerate stretching.
///   shelter{n}_post ... same origin, actual size; +X is the outer-edge side. Children mark its lamps (lamp_*) and where the station's name is
///                       put on either side of the posts along the platform (plate_*, as wide and tall as the name and a little thicker than the post).
///   underground_roof / underground_post ... the same for the ceiling of underground platforms.
///   platform_* ... origin at the foot. A bench faces -X. Children face_* are the boards whose faces are painted with city data
///                  (<see cref="PlatformSigns"/>), given as boxes.
///   platform_guide / platform_clock ... hang over the centerline, with their faces along the platform. platform_rod, 1 m tall, is stretched to hold
///                  them: from the shelter, or from the floor where there is none.
/// </summary>
public static class PlatformFurnishing
{
    private const float AUTHORED_FACE_WIDTH = 4f;
    // Narrower stretches of a face (tracks converging at a junction) stay bare.
    private const float MIN_FACE_WIDTH = 2f;
    // Shelter parts are authored as tiles of this length with posts a quarter tile from each end. Furniture stands midway
    // between posts, on the tiling the shelter gets over the same run.
    private const float SHELTER_TILE_LENGTH = 8f;
    private const float OUTER_ROW_INSET = 0.45f;
    private const float ISLAND_BENCH_OFFSET = 0.35f;
    // Bins and the pair of vending machines share the gap between two posts.
    private const float BIN_SHIFT = 1f, VENDING_SHIFT = -.75f;
    private const string FACE_PREFIX = "face_", LAMP_PREFIX = "lamp_", PLATE_PREFIX = "plate_";

    private enum Row { Furniture, TrackFacing, Hanging }

    /// <param name="deck">Receives the boards to be painted. Null for previews.</param>
    public static void Generate(GameObject container, SplineComputer spline, PathSummary path, PlatformFace face,
        string variantBase, string typeBase, float deckTop, PlatformDecks.Deck deck)
    {
        int shelter = Selected(path, face.Partner, p => p.shelter_type);
        bool bench = Selected(path, face.Partner, p => p.bench_type) != Constants.PATH_EQUIPMENT_NONE;
        bool bin = Selected(path, face.Partner, p => p.bin_type) != Constants.PATH_EQUIPMENT_NONE;
        bool advert = Selected(path, face.Partner, p => p.advert_type) != Constants.PATH_EQUIPMENT_NONE;
        bool signs = MasterDataStore.Instance?.GetPathMaster(path.path_variant)?.freight_platform == false;
        var tunnels = PathTunnelParts.Ranges(spline, path);
        if (shelter == Constants.PATH_EQUIPMENT_NONE && !bench && !bin && !advert && !signs && tunnels.Count == 0) return;

        float total = face.CumulativeLength[face.CumulativeLength.Length - 1];
        if (total <= 0f) return;
        // Parts are authored with +X toward the outer edge; a face whose far edge lies to the left is mirrored.
        bool mirror = face.Far[0] < face.Near[0];
        Matrix4x4 toContainer = container.transform.worldToLocalMatrix;

        foreach (Vector2 run in WideRuns(face))
        {
            var instances = PathDrawContext.BatchedDrawing ? new List<InstancedPartRenderer.Instance>() : null;
            var roofed = new List<(TrackCorridorInfo.PercentRange range, GroundPart roof)>();
            if (shelter != Constants.PATH_EQUIPMENT_NONE) Cover($"shelter{shelter}", PathTunnelParts.Outside(run.x / total, run.y / total, tunnels));
            Cover("underground", PathTunnelParts.Inside(run.x / total, run.y / total, tunnels));
            // Tiles from the start of the run to the first place, and between places.
            if (bench) Furniture("platform_bench", .5f, 2f, 0f, Row.TrackFacing);
            if (bin)
            {
                Furniture("platform_bin", 1.5f, 2f, BIN_SHIFT, Row.Furniture);
                Furniture("platform_vending", 1.5f, 4f, VENDING_SHIFT, Row.Furniture);
            }
            if (advert) Furniture("platform_advert", 2f, 2f, 0f, Row.Furniture);
            if (signs)
            {
                Furniture("platform_name", 1f, 4f, 0f, Row.Furniture);
                Furniture("platform_clock", 2.5f, 4f, 0f, Row.Hanging);
                Furniture("platform_guide", 3f, 4f, 0f, Row.Hanging);
            }
            if (instances != null) InstancedPartMember.Add(container, instances, road: true);

            void Cover(string name, IEnumerable<TrackCorridorInfo.PercentRange> ranges)
            {
                GroundPart roof = Part(name + "_roof", out _), post = Part(name + "_post", out _);
                foreach (var range in ranges)
                {
                    if (roof != null) roofed.Add((range, roof));
                    Place(name + "_roof", new PartWarp
                    {
                        Shift = percent => Center(face, (float)percent * total),
                        Scale = percent => Width(face, (float)percent * total) / AUTHORED_FACE_WIDTH,
                    }, range.From, range.To);
                    Place(name + "_post", new PartWarp { Shift = percent => Center(face, (float)percent * total) }, range.From, range.To);
                    if (post != null && instances != null) MarkPosts(post, range, instances);
                }
            }

            void Furniture(string name, float first, float period, float shift, Row row)
            {
                var part = Part(name, out string resource);
                if (part == null) return;
                float tile = (run.y - run.x) / Mathf.Max(1, Mathf.RoundToInt((run.y - run.x) / SHELTER_TILE_LENGTH));
                for (float place = run.x + tile * first; place < run.y - tile * .25f; place += tile * period)
                {
                    float along = place + shift, near = Edge(face, along, face.Near), far = Edge(face, along, face.Far);
                    float outward = Mathf.Sign(far - near), center = (near + far) * .5f;
                    if (row == Row.Hanging)
                    {
                        Put(part, resource, along, center, -outward, 0f, 1f);
                        Hang(part, along, center, outward);
                    }
                    else if (face.TwoTracks && row == Row.TrackFacing)
                    {
                        Put(part, resource, along, center - outward * ISLAND_BENCH_OFFSET, -outward, 0f, 1f);
                        Put(part, resource, along, center + outward * ISLAND_BENCH_OFFSET, outward, 0f, 1f);
                    }
                    else Put(part, resource, along, face.TwoTracks ? center : far - outward * OUTER_ROW_INSET, -outward, 0f, 1f);
                }
            }

            // A wide board hangs by two rods.
            void Hang(GroundPart part, float along, float center, float outward)
            {
                var rod = Part("platform_rod", out string resource);
                if (rod == null) return;
                float top = part.bounds.max.y, bottom = part.bounds.min.y, reach = part.bounds.size.x > 1f ? part.bounds.extents.x * .7f : 0f;
                GroundPart roof = roofed.Find(cover => along / total >= cover.range.From && along / total <= cover.range.To).roof;
                float stretch = Width(face, along) / AUTHORED_FACE_WIDTH;
                for (int side = reach > 0f ? -1 : 1; side <= 1; side += 2)
                {
                    float from = 0f, to = bottom;
                    if (roof != null && Underside(roof, side * reach / stretch, out float ceiling))
                    {
                        from = top;
                        to = ceiling + RoadPartHeights.PLATFORM_BASE_ABOVE_SPLINE - deckTop;
                    }
                    if (to > from) Put(rod, resource, along, center + outward * side * reach, -outward, from, to - from);
                }
            }

            // facing is the lateral direction (±1, positive rightward) the part's -X turns to.
            void Put(GroundPart part, string resource, float along, float lateral, float facing, float rise, float stretch)
            {
                Locate(face, along, out Vector3 point, out Vector3 right, out Vector3 forward);
                Vector3 position = point + right * lateral + Vector3.up * (deckTop + rise);
                Quaternion rotation = Quaternion.LookRotation(facing < 0f ? forward : -forward, Vector3.up);
                GameObject prefab = ModelManager.Instance.GetModel(resource, true);
                Vector3 scale = Vector3.Scale(prefab.transform.localScale, new Vector3(1f, stretch, 1f));
                if (deck != null)
                    foreach (var mark in part.markers)
                        if (mark.Key.StartsWith(FACE_PREFIX, System.StringComparison.Ordinal))
                            deck.signs.Add(new PlatformDecks.Sign(mark.Key.Substring(FACE_PREFIX.Length), position + rotation * mark.Value.at, rotation, mark.Value.size));
                if (instances != null)
                {
                    instances.Add(new InstancedPartRenderer.Instance { path = resource, local = toContainer * Matrix4x4.TRS(position, rotation, scale) });
                    return;
                }
                GameObject go = Object.Instantiate(prefab, position, rotation, container.transform);
                go.transform.localScale = scale;
                foreach (var collider in go.GetComponentsInChildren<Collider>()) Object.Destroy(collider);
                RoadPath.ApplyRoadMaterials(go);
            }
        }

        // Lamps and the station's name at every post, on the tiling of the shelter.
        void MarkPosts(GroundPart post, TrackCorridorInfo.PercentRange open, List<InstancedPartRenderer.Instance> instances)
        {
            float from = (float)open.From * total, length = (float)(open.To - open.From) * total;
            int tiles = Mathf.Max(1, Mathf.RoundToInt(length / SHELTER_TILE_LENGTH));
            foreach (var mark in post.markers)
            {
                bool lamp = mark.Key.StartsWith(LAMP_PREFIX, System.StringComparison.Ordinal);
                if (!lamp && !mark.Key.StartsWith(PLATE_PREFIX, System.StringComparison.Ordinal)) continue;
                float fraction = (mark.Value.at.z - post.bounds.min.z) / post.bounds.size.z;
                for (int i = 0; i < tiles; i++)
                {
                    float along = from + (i + fraction) * length / tiles;
                    Locate(face, along, out Vector3 point, out Vector3 right, out Vector3 forward);
                    Vector3 foot = point + right * (Center(face, along) + mark.Value.at.x * (mirror ? -1f : 1f));
                    float height = mark.Value.at.y + RoadPartHeights.PLATFORM_BASE_ABOVE_SPLINE;
                    if (!lamp)
                    {
                        deck?.signs.Add(new PlatformDecks.Sign("plate", foot + Vector3.up * height, Quaternion.LookRotation(forward, Vector3.up), mark.Value.size, false));
                        continue;
                    }
                    const RoadLightBatch.Kind kind = RoadLightBatch.Kind.DeckLight;
                    instances.Add(new InstancedPartRenderer.Instance
                    {
                        lamp = kind,
                        local = toContainer * Matrix4x4.Translate(foot + Vector3.up * deckTop) * RoadLightBatch.LampPose(kind, Vector3.zero, height - deckTop),
                    });
                }
            }
        }

        GroundPart Part(string name, out string resource)
        {
            resource = $"{variantBase}/{name}";
            var part = GroundModels.Model(resource);
            if (part != null) return part;
            resource = $"{typeBase}/{name}";
            return GroundModels.Model(resource);
        }

        void Place(string part, PartWarp warp, double from, double to)
        {
            PartWarp previous = PathDrawContext.Warp;
            PathDrawContext.Warp = warp;
            try
            {
                RoadPath.CreateSplineMesh(container, spline, $"{variantBase}/{part}", 0f, 0f, RoadPartHeights.PLATFORM_BASE_ABOVE_SPLINE,
                    mirror, $"{typeBase}/{part}", stretchToWidth: false, clipFrom: from, clipTo: to, compensatePivot: false, maxTileLength: 0f);
            }
            finally { PathDrawContext.Warp = previous; }
        }
    }

    /// <summary>Height of a roof's underside over x, halfway between its posts.</summary>
    private static bool Underside(GroundPart roof, float x, out float height)
    {
        height = float.PositiveInfinity;
        float z = roof.bounds.center.z + .01f;       // Off the joints between tiles cut every meter.
        foreach (int[] triangles in roof.triangles)
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = roof.vertices[triangles[i]], b = roof.vertices[triangles[i + 1]], c = roof.vertices[triangles[i + 2]];
                float area = (b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z);
                if (Mathf.Abs(area) < 1e-8f) continue;
                float u = ((x - a.x) * (c.z - a.z) - (c.x - a.x) * (z - a.z)) / area, v = ((b.x - a.x) * (z - a.z) - (x - a.x) * (b.z - a.z)) / area;
                if (u >= 0f && v >= 0f && u + v <= 1f) height = Mathf.Min(height, a.y + (b.y - a.y) * u + (c.y - a.y) * v);
            }
        return !float.IsPositiveInfinity(height);
    }

    private static int Selected(PathSummary path, PathSummary partner, System.Func<PathSummary, int> field)
        => Mathf.Max(field(path), partner != null ? field(partner) : Constants.PATH_EQUIPMENT_NONE);

    /// <summary>Stretches of the face at least MIN_FACE_WIDTH wide, as distances along the path (x=from, y=to).</summary>
    private static List<Vector2> WideRuns(PlatformFace face)
    {
        var runs = new List<Vector2>();
        int count = face.End - face.Start + 1;
        for (int i = 0; i < count;)
        {
            if (Mathf.Abs(face.Far[i] - face.Near[i]) < MIN_FACE_WIDTH) { i++; continue; }
            int from = i;
            while (i < count && Mathf.Abs(face.Far[i] - face.Near[i]) >= MIN_FACE_WIDTH) i++;
            if (i - 1 > from) runs.Add(new Vector2(face.CumulativeLength[face.Start + from], face.CumulativeLength[face.Start + i - 1]));
        }
        return runs;
    }

    private static float Center(PlatformFace face, float along) => (Edge(face, along, face.Near) + Edge(face, along, face.Far)) * .5f;

    private static float Width(PlatformFace face, float along) => Mathf.Abs(Edge(face, along, face.Far) - Edge(face, along, face.Near));

    /// <summary>Interpolate a per-point edge lateral at a distance along the path, clamped to the run.</summary>
    private static float Edge(PlatformFace face, float along, float[] edge)
    {
        int index = Segment(face, along, out float t);
        return Mathf.Lerp(edge[index - face.Start], edge[index + 1 - face.Start], t);
    }

    private static void Locate(PlatformFace face, float along, out Vector3 point, out Vector3 right, out Vector3 forward)
    {
        int index = Segment(face, along, out float t);
        point = Vector3.Lerp(face.Points[index], face.Points[index + 1], t);
        right = Vector3.Slerp(face.RightDir[index], face.RightDir[index + 1], t);
        forward = Vector3.Cross(right, Vector3.up);
    }

    /// <summary>Point index whose segment [index, index+1] holds the distance, and the fraction within it.</summary>
    private static int Segment(PlatformFace face, float along, out float t)
    {
        float[] length = face.CumulativeLength;
        int found = System.Array.BinarySearch(length, face.Start, face.End - face.Start + 1, along);
        int index = Mathf.Clamp(found >= 0 ? found : ~found - 1, face.Start, face.End - 1);
        float span = length[index + 1] - length[index];
        t = span > 0f ? Mathf.Clamp01((along - length[index]) / span) : 0f;
        return index;
    }
}
