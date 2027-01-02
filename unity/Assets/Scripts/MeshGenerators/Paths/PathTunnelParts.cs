using System;
using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;
using UnityEngine;

/// <summary>Resolve underground road/track walls/ceilings and outdoor-equipment/platform-shelter exclusion intervals from shared tunnel tests.</summary>
public static class PathTunnelParts
{
    public const string WallPart = "wall_underground";
    public const string CeilingPart = "ceiling_underground";
    public const float DefaultWallWidth = 0.3f;
    private static readonly Dictionary<int, GameObject> DefaultWalls = new();
    private static readonly Dictionary<bool, GameObject> DefaultCeilings = new();
    private static readonly Dictionary<Material, Material> LiningMaterials = new();
    private static readonly int DepthOffset = Shader.PropertyToID("_PathDepthOffset");

    // Default wall/ceiling materials resolve by name (from asset packs if present); rebuild on city switches.
    static PathTunnelParts() => AssetPackStore.CityChanging += ForgetDefaultParts;

    private static void ForgetDefaultParts()
    {
        foreach (var wall in DefaultWalls.Values) if (wall != null) UnityEngine.Object.Destroy(wall);
        DefaultWalls.Clear();
        foreach (var ceiling in DefaultCeilings.Values) if (ceiling != null) UnityEngine.Object.Destroy(ceiling);
        DefaultCeilings.Clear();
        foreach (var material in LiningMaterials.Values) UnityEngine.Object.Destroy(material);
        LiningMaterials.Clear();
    }

    // 浅いトンネルで地表より手前に描かれないよう、天井と側壁だけ地形と同じ深度補正にする。
    // 坑門や地上の構造物も同じ材質を使うため、共有元は変更しない。
    internal static Material LiningMaterial(Material source)
    {
        if (source == null || !source.HasProperty(DepthOffset)) return source;
        if (LiningMaterials.TryGetValue(source, out var lining)) return lining;
        lining = new Material(source) { name = source.name + " (Tunnel)" };
        lining.SetFloat(DepthOffset, 1f);
        LiningMaterials.Add(source, lining);
        return lining;
    }

    public static bool IsTunnel(PathSummary path, Vector3 position)
        => TunnelSectionUtil.IsTunnelPoint(position, TunnelSectionUtil.GetClearanceHeight(path.path_variant));

    /// <summary>Clip using the same depth/terrain-conformity rules as portals; map boundaries to spline arc-length fractions.</summary>
    public static List<TrackCorridorInfo.PercentRange> Ranges(SplineComputer spline, PathSummary path)
    {
        var result = new List<TrackCorridorInfo.PercentRange>();
        float length = spline.CalculateLength();
        if (length <= 0f) return result;
        int count = Mathf.Max(2, Mathf.CeilToInt(length / TunnelSectionUtil.SAMPLE_INTERVAL) + 1);
        var points = new List<Vector3>(count);
        for (int i = 0; i < count; i++) points.Add(spline.EvaluatePosition((double)i / (count - 1)));
        var line = new VehiclePolyline(points);
        foreach (var run in TunnelSectionUtil.CollectTunnelRuns(points,
            TunnelSectionUtil.GetClearanceHeight(path.path_variant), PathManager.GetPathFollowTerrain(path)))
        {
            double from = spline.Travel(0, line.Project(run[0]) / line.Length * length, Spline.Direction.Forward);
            double to = spline.Travel(0, line.Project(run[run.Count - 1]) / line.Length * length, Spline.Direction.Forward);
            if (to > from) result.Add(new TrackCorridorInfo.PercentRange { From = from, To = to });
        }
        return result;
    }

    public static IEnumerable<TrackCorridorInfo.PercentRange> Outside(double from, double to,
        List<TrackCorridorInfo.PercentRange> tunnels)
    {
        double cursor = from;
        foreach (var tunnel in tunnels)
        {
            if (tunnel.To <= cursor) continue;
            if (tunnel.From >= to) break;
            if (tunnel.From > cursor) yield return new TrackCorridorInfo.PercentRange { From = cursor, To = tunnel.From };
            cursor = Math.Max(cursor, tunnel.To);
            if (cursor >= to) yield break;
        }
        if (cursor < to) yield return new TrackCorridorInfo.PercentRange { From = cursor, To = to };
    }

    public static IEnumerable<TrackCorridorInfo.PercentRange> Inside(double from, double to, List<TrackCorridorInfo.PercentRange> tunnels)
    {
        foreach (var tunnel in tunnels)
            if (tunnel.To > from && tunnel.From < to)
                yield return new TrackCorridorInfo.PercentRange { From = Math.Max(from, tunnel.From), To = Math.Min(to, tunnel.To) };
    }

    /// <summary>
    /// Place at outer edges independently of aboveground walls. Use caller ranges for platform/adjacent-track openings.
    /// Dedicated models are right-side parts with origin at bottom (X-mirror left); heights are unscaled, so author to master height clearance.
    /// </summary>
    public static void GenerateWall(GameObject parent, SplineComputer spline, PathSummary path, float halfWidth,
        float wallWidth, bool left, List<TrackCorridorInfo.PercentRange> tunnels,
        IEnumerable<TrackCorridorInfo.PercentRange> allowed = null)
    {
        wallWidth = wallWidth > 0f ? wallWidth : DefaultWallWidth;
        float offset = (halfWidth + wallWidth * .5f) * (left ? -1f : 1f);
        allowed ??= new[] { new TrackCorridorInfo.PercentRange { From = 0, To = 1 } };
        foreach (var range in allowed)
            foreach (var tunnel in tunnels)
            {
                double from = Math.Max(range.From, tunnel.From), to = Math.Min(range.To, tunnel.To);
                if (to <= from) continue;
                RoadPath.CreateSplineMesh(parent, spline, $"{PathParts.Folder(path)}/{WallPart}",
                    wallWidth, offset, RoadPartHeights.WALL_ABOVE_SPLINE, left,
                    $"Models/Paths/p{path.path_type}/{WallPart}", clipFrom: from, clipTo: to);
            }
    }

    /// <summary>Add ceiling at clearance height. Dedicated models are one-sided at origin height, facing downward.</summary>
    public static void GenerateCeiling(GameObject parent, SplineComputer spline, PathSummary path,
        float leftExtent, float rightExtent, List<TrackCorridorInfo.PercentRange> tunnels)
    {
        float height = TunnelSectionUtil.GetClearanceHeight(path.path_variant);
        float lateral = (rightExtent - leftExtent) * .5f;
        var previous = PathDrawContext.PartCreated;
        var warp = PathDrawContext.Warp;
        PathDrawContext.PartCreated = (part, source, mesh, from, to) =>
            TunnelDepthMarkers.Create(part, source, height + mesh.bounds.max.y, lateral, warp, from, to);
        try
        {
            foreach (var tunnel in tunnels)
                RoadPath.CreateSplineMesh(parent, spline, $"{PathParts.Folder(path)}/{CeilingPart}",
                    leftExtent + rightExtent, lateral, height,
                    fallbackPrefabName: $"Models/Paths/p{path.path_type}/{CeilingPart}", clipFrom: tunnel.From, clipTo: tunnel.To);
        }
        finally { PathDrawContext.PartCreated = previous; }
    }

    public static GameObject ResolveDefaultPart(string name)
    {
        if (name != null && name.EndsWith("/" + CeilingPart, StringComparison.Ordinal))
        {
            // Underground view sees tunnels from above through the ceiling, so it faces only downward there (backface culling).
            // Normal view adds the upper face: where a hillside dips below the ceiling, the exposed tunnel reads as a concrete box.
            bool upperFace = !UndergroundView.IsActive;
            if (DefaultCeilings.TryGetValue(upperFace, out var cached) && cached != null) return cached;
            var mesh = new Mesh { name = upperFace ? "DefaultTunnelCeilingTwoSided" : "DefaultTunnelCeiling" };
            var corners = new[] { new Vector3(-.5f,0,-.5f), new Vector3(-.5f,0,.5f), new Vector3(.5f,0,.5f), new Vector3(.5f,0,-.5f) };
            var uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
            if (upperFace)
            {
                mesh.vertices = new[] { corners[0], corners[1], corners[2], corners[3], corners[0], corners[1], corners[2], corners[3] };
                mesh.triangles = new[] { 0,2,1,0,3,2, 4,5,6,4,6,7 };
                mesh.uv = new[] { uv[0], uv[1], uv[2], uv[3], uv[0], uv[1], uv[2], uv[3] };
            }
            else
            {
                mesh.vertices = corners;
                mesh.triangles = new[] { 0,2,1,0,3,2 };
                mesh.uv = uv;
            }
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var ceiling = new GameObject(mesh.name);
            ceiling.hideFlags = HideFlags.HideAndDontSave;
            ceiling.SetActive(false);
            ceiling.AddComponent<MeshFilter>().sharedMesh = mesh;
            ceiling.AddComponent<MeshRenderer>().sharedMaterial = RoadPath.GetOrCreateRoadMaterialByName("PATH_CONCRETE");
            ceiling.AddComponent<IntersectionMeshOwner>().OwnedMesh = mesh;
            DefaultCeilings[upperFace] = ceiling;
            return ceiling;
        }
        return ResolveDefaultWall(name);
    }

    /// <summary>
    /// Preserve tunnel sides without dedicated models. Extend up to ceiling clearance.
    /// Shared source meshes are not destroyed with paths; pass through normal spline/LOD pipelines.
    /// </summary>
    public static GameObject ResolveDefaultWall(string name)
    {
        const string prefix = PathParts.ROOT;
        name = PathParts.StandardName(name) ?? name;
        if (name == null || !name.StartsWith(prefix, StringComparison.Ordinal)
            || !name.EndsWith("/" + WallPart, StringComparison.Ordinal)) return null;
        int slash = name.LastIndexOf('/');
        if (!int.TryParse(name.Substring(prefix.Length, slash - prefix.Length), out int variant)) return null;
        if (DefaultWalls.TryGetValue(variant, out var cached) && cached != null) return cached;

        float height = Mathf.Max(.1f, TunnelSectionUtil.GetClearanceHeight(variant) - RoadPartHeights.WALL_ABOVE_SPLINE);
        var source = GameObject.CreatePrimitive(PrimitiveType.Cube);
        source.name = "DefaultTunnelWall";
        source.hideFlags = HideFlags.HideAndDontSave;
        source.SetActive(false);
        var collider = source.GetComponent<Collider>();
        collider.enabled = false;
        UnityEngine.Object.Destroy(collider);
        var mesh = UnityEngine.Object.Instantiate(source.GetComponent<MeshFilter>().sharedMesh);
        mesh.name = "DefaultTunnelWall";
        var vertices = mesh.vertices;
        for (int i = 0; i < vertices.Length; i++) vertices[i].y = (vertices[i].y + .5f) * height;
        mesh.vertices = vertices;
        mesh.RecalculateBounds();
        source.GetComponent<MeshFilter>().sharedMesh = mesh;
        source.AddComponent<IntersectionMeshOwner>().OwnedMesh = mesh;
        source.GetComponent<MeshRenderer>().sharedMaterial = RoadPath.GetOrCreateRoadMaterialByName("PATH_CONCRETE");
        DefaultWalls[variant] = source;
        return source;
    }
}
