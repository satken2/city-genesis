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
/// Furnish platform faces with the equipment selected on the station path: a shelter and point furniture.
///
/// Equipment belongs to the face, not to a track, so a face has one set whatever tracks border it. The shelter roof
/// stretches to the face width and its posts stand on the face centerline; furniture stands on one row (the centerline
/// of an island, along the outer edge otherwise). A face shared by two paths takes each item if either path selects it,
/// so the result does not depend on which of the two draws the face.
///
/// Part conventions (resolved variant folder → type folder, like other track parts):
///   shelter{n}_roof ... origin on the face centerline at track-surface height, authored AUTHORED_FACE_WIDTH wide
///                       (X ±2m); stretched in X to the face width, so only members that tolerate stretching.
///   shelter{n}_post ... same origin, actual size; +X is the outer-edge side.
///   platform_bench / platform_bin / platform_advert ... origin at the foot. A bench faces -X.
/// </summary>
public static class PlatformFurnishing
{
    private const float AUTHORED_FACE_WIDTH = 4f;
    // Narrower stretches of a face (tracks converging at a junction) stay bare.
    private const float MIN_FACE_WIDTH = 2f;
    // Shelter parts are authored as tiles of this length with posts a quarter tile from each end. Furniture stands midway
    // between posts, on the tiling the shelter gets over the same run: benches and bins mid-tile on alternate tiles,
    // advertising boards on every other tile boundary.
    private const float SHELTER_TILE_LENGTH = 8f;
    private const float OUTER_ROW_INSET = 0.45f;
    private const float ISLAND_BENCH_OFFSET = 0.35f;

    public static void Generate(GameObject container, SplineComputer spline, PathSummary path, PlatformFace face,
        string variantBase, string typeBase, float deckTop)
    {
        int shelter = Selected(path, face.Partner, p => p.shelter_type);
        bool bench = Selected(path, face.Partner, p => p.bench_type) != Constants.PATH_EQUIPMENT_NONE;
        bool bin = Selected(path, face.Partner, p => p.bin_type) != Constants.PATH_EQUIPMENT_NONE;
        bool advert = Selected(path, face.Partner, p => p.advert_type) != Constants.PATH_EQUIPMENT_NONE;
        if (shelter == Constants.PATH_EQUIPMENT_NONE && !bench && !bin && !advert) return;

        float total = face.CumulativeLength[face.CumulativeLength.Length - 1];
        if (total <= 0f) return;
        // Parts are authored with +X toward the outer edge; a face whose far edge lies to the left is mirrored.
        bool mirror = face.Far[0] < face.Near[0];

        // Shelters stay out of underground sections; furniture does not.
        var tunnels = shelter != Constants.PATH_EQUIPMENT_NONE ? PathTunnelParts.Ranges(spline, path) : null;
        foreach (Vector2 run in WideRuns(face))
        {
            if (shelter != Constants.PATH_EQUIPMENT_NONE)
            {
                foreach (var open in PathTunnelParts.Outside(run.x / total, run.y / total, tunnels))
                {
                    Place($"shelter{shelter}_roof", new PartWarp
                    {
                        Shift = percent => Center(face, (float)percent * total),
                        Scale = percent => Width(face, (float)percent * total) / AUTHORED_FACE_WIDTH,
                    }, open.From, open.To);
                    Place($"shelter{shelter}_post", new PartWarp { Shift = percent => Center(face, (float)percent * total) }, open.From, open.To);
                }
            }
            var instances = PathDrawContext.BatchedDrawing ? new List<InstancedPartRenderer.Instance>() : null;
            if (bench) Furniture("platform_bench", .5f, run, instances, facesTrack: true);
            if (bin) Furniture("platform_bin", 1.5f, run, instances, facesTrack: false);
            if (advert) Furniture("platform_advert", 2f, run, instances, facesTrack: false);
            if (instances != null) InstancedPartMember.Add(container, instances, road: true);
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

        // firstTile is the first position in tiles from the run start; positions repeat every two tiles.
        // An island's row is its centerline; benches stand back to back there, each facing its own track.
        void Furniture(string part, float firstTile, Vector2 run, List<InstancedPartRenderer.Instance> instances, bool facesTrack)
        {
            string resource = $"{variantBase}/{part}";
            GameObject prefab = ModelManager.Instance?.GetModel(resource, true);
            if (prefab == null)
            {
                resource = $"{typeBase}/{part}";
                prefab = ModelManager.Instance?.GetModel(resource, true);
            }
            if (prefab == null) return;
            float tile = (run.y - run.x) / Mathf.Max(1, Mathf.RoundToInt((run.y - run.x) / SHELTER_TILE_LENGTH));
            for (float along = run.x + tile * firstTile; along < run.y - tile * .25f; along += tile * 2f)
            {
                float near = Edge(face, along, face.Near), far = Edge(face, along, face.Far);
                float outward = Mathf.Sign(far - near);
                if (face.TwoTracks && facesTrack)
                {
                    float center = (near + far) * .5f;
                    Put(prefab, resource, along, center - outward * ISLAND_BENCH_OFFSET, -outward, instances);
                    Put(prefab, resource, along, center + outward * ISLAND_BENCH_OFFSET, outward, instances);
                }
                else
                    Put(prefab, resource, along, face.TwoTracks ? (near + far) * .5f : far - outward * OUTER_ROW_INSET, -outward, instances);
            }
        }

        // facing is the lateral direction (±1, positive rightward) the part's -X turns to.
        void Put(GameObject prefab, string resource, float along, float lateral, float facing, List<InstancedPartRenderer.Instance> instances)
        {
            Locate(face, along, out Vector3 point, out Vector3 right, out Vector3 forward);
            Vector3 position = point + right * lateral + Vector3.up * deckTop;
            Quaternion rotation = Quaternion.LookRotation(facing < 0f ? forward : -forward, Vector3.up);
            if (instances != null)
            {
                instances.Add(new InstancedPartRenderer.Instance
                {
                    path = resource,
                    local = container.transform.worldToLocalMatrix * Matrix4x4.TRS(position, rotation, prefab.transform.localScale),
                });
                return;
            }
            GameObject go = Object.Instantiate(prefab, position, rotation, container.transform);
            foreach (var collider in go.GetComponentsInChildren<Collider>()) Object.Destroy(collider);
            RoadPath.ApplyRoadMaterials(go);
        }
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
