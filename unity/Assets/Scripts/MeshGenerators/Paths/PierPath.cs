using UnityEngine;
using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;

/// <summary>
/// Ferry pier (model_type="pier") mesh generator.
///
/// Ferries berth on the pier centerline, so the berth stays open water and the quay lies on one side only.
/// Every part is authored at actual size around an origin on the centerline at the path height, which is the water surface
/// (PathManager.LevelFerryPath). The quay for the right side of the laying direction (start to end) and its deck height are
/// model geometry: no width stretching, pivot correction or height constant here. Laying the pier the other way puts the quay
/// on the other side. Author parts inside the path's width, which is the site and picking width.
///
/// body is the quay's uniform cross-section, tiled along the whole path; its landward part is buried in the terrain.
/// The other parts stand on the deck where it is clear of the ground, laid out from the shore toward the water:
/// gate, office and parking in that order as far as they fit, shelter (the boarding point) midway along the rest,
/// bollard every BollardSpacing, and light every LightSpacing where no facility stands.
/// Without a body model, fall back to the path-width white strip like other paths.
/// </summary>
public class PierPath : IPathMeshGenerator
{
    private const float BollardSpacing = 12f;
    private const float LightSpacing = 24f;
    private const float FacilityGap = 2f;       // Clear deck between facilities, and between a lamp post and a facility (m).
    private const float ShoreProbeStep = 2f;    // Interval of terrain probes that find where the deck leaves the ground (m).
    private static readonly string[] ShoreFacilities = { "gate", "office", "parking" };

    public PathMeshResult Generate(PathSummary pathData, List<Vector3> points, SidewalkSetback startSidewalkSetback = default, SidewalkSetback endSidewalkSetback = default)
    {
        if (points == null || points.Count < 2)
        {
            Debug.LogWarning($"[PierPath] ポイント不足 ({points?.Count ?? 0}件)。生成スキップ。");
            return new PathMeshResult(null, false);
        }

        RoadPath.GetPathMasterParams(pathData, out float width, out _, out _, out _, out _, out _, out _,
            out _, out _, out _, out _);

        GameObject container = new GameObject($"Pier_{pathData.path_id}");
        SplineComputer spline = RoadPath.BuildSpline(container, points, pathData.curved);
        PathDrawContext.SetAdaptiveTileLength(PathDrawContext.ComputeAdaptiveTileLength(spline, RoadPath.MAX_EXTRUDE_TILE_LENGTH));

        GameObject body = RoadPath.CreateSplineMesh(container, spline, $"{PathParts.Folder(pathData)}/body", width, 0f,
            RoadPartHeights.BODY_ABOVE_SPLINE, false, $"Models/Paths/p{pathData.path_type}/body",
            stretchToWidth: false, compensatePivot: false);
        if (body == null) RoadPath.CreateFallbackRoadBody(container, spline, width);
        // Under construction the points cover only the quay built so far; the layout needs the whole quay.
        else if (pathData.status != Constants.STATUS_CONSTRUCTING) PlaceFacilities(container, pathData, points);

        Mesh colliderMesh = RoadPath.BuildColliderMeshFromSpline(spline, width);
        if (colliderMesh != null) colliderMesh.name = $"PierCollider_{pathData.path_id}";
        return new PathMeshResult(colliderMesh, true, container);
    }

    private static void PlaceFacilities(GameObject container, PathSummary pathData, List<Vector3> points)
    {
        Bounds? deck = PillarClearance.GetPrefabBounds(Resolve(pathData, "body"));
        if (!deck.HasValue) return;

        var along = new float[points.Count];
        for (int i = 1; i < points.Count; i++)
            along[i] = along[i - 1] + Vector2.Distance(new Vector2(points[i - 1].x, points[i - 1].z), new Vector2(points[i].x, points[i].z));
        float length = along[points.Count - 1];
        if (length < 0.01f) return;

        // The land end is the higher ground. Distances below run from the water end (probes) or from the shore toward the water (layout).
        bool landAtStart = Utils.GetGroundHeight(points[0]) > Utils.GetGroundHeight(points[points.Count - 1]);
        float FromWaterEnd(float distance) => landAtStart ? length - distance : distance;

        // Deck clear of the ground: walk landward until the terrain reaches the deck top anywhere across the quay.
        float deckTop = points[0].y + RoadPartHeights.BODY_ABOVE_SPLINE + deck.Value.max.y;
        float clear = length;
        for (float distance = 0f; distance <= length; distance += ShoreProbeStep)
        {
            Sample(points, along, FromWaterEnd(distance), out Vector3 position, out Vector3 forward);
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            if (Utils.GetGroundHeight(position + right * deck.Value.min.x) < deckTop
                && Utils.GetGroundHeight(position + right * deck.Value.center.x) < deckTop
                && Utils.GetGroundHeight(position + right * deck.Value.max.x) < deckTop) continue;
            clear = Mathf.Max(0f, distance - ShoreProbeStep);
            break;
        }

        var facilities = new GameObject("PierFacilities");
        facilities.transform.SetParent(container.transform, false);
        var occupied = new List<Vector2>();

        // Stand a part with its origin `origin` meters seaward of the shore. Parts keep the path direction, so the quay stays on their right.
        void Put(GameObject prefab, float origin)
        {
            Sample(points, along, FromWaterEnd(clear - origin), out Vector3 position, out Vector3 forward);
            var part = Object.Instantiate(prefab, position + Vector3.up * RoadPartHeights.BODY_ABOVE_SPLINE, Quaternion.LookRotation(forward), facilities.transform);
            foreach (var renderer in part.GetComponentsInChildren<MeshRenderer>())
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) materials[i] = RoadPath.GetOrCreateRoadMaterial(materials[i]);
                renderer.sharedMaterials = materials;
            }
        }

        // Stand a facility over [from, from + its length] seaward of the shore; false when the clear deck is too short for it.
        bool Occupy(string name, float from, bool centered)
        {
            GameObject prefab = Resolve(pathData, name);
            Bounds? bounds = PillarClearance.GetPrefabBounds(prefab);
            if (!bounds.HasValue) return false;
            float size = bounds.Value.size.z;
            if (centered) from = (from + clear - size) * 0.5f;
            if (from < FacilityGap || from + size + FacilityGap > clear) return false;
            // The model's forward is the path's, which points landward when the land is at the path's end.
            Put(prefab, landAtStart ? from - bounds.Value.min.z : from + bounds.Value.max.z);
            occupied.Add(new Vector2(from, from + size));
            return true;
        }

        float cursor = FacilityGap;
        foreach (string name in ShoreFacilities)
        {
            if (!Occupy(name, cursor, false)) break;
            cursor = occupied[occupied.Count - 1].y + FacilityGap;
        }
        Occupy("shelter", cursor, true);

        GameObject bollard = Resolve(pathData, "bollard");
        if (bollard != null)
            for (float origin = BollardSpacing * 0.5f; origin < clear; origin += BollardSpacing) Put(bollard, origin);

        GameObject light = Resolve(pathData, "light");
        if (light != null)
            for (float origin = LightSpacing * 0.5f; origin < clear; origin += LightSpacing)
                if (!occupied.Exists(range => origin > range.x - FacilityGap && origin < range.y + FacilityGap)) Put(light, origin);
    }

    private static GameObject Resolve(PathSummary pathData, string part) =>
        PathDrawContext.ResolvePrefab($"{PathParts.Folder(pathData)}/{part}", $"Models/Paths/p{pathData.path_type}/{part}", out _);

    /// <summary>Position and horizontal direction at a distance along the points' plan length.</summary>
    private static void Sample(List<Vector3> points, float[] along, float distance, out Vector3 position, out Vector3 forward)
    {
        int segment = 0;
        while (segment < points.Count - 2 && along[segment + 1] < distance) segment++;
        Vector3 a = points[segment], b = points[segment + 1];
        float span = along[segment + 1] - along[segment];
        position = Vector3.Lerp(a, b, span > 0f ? Mathf.Clamp01((distance - along[segment]) / span) : 0f);
        forward = new Vector3(b.x - a.x, 0f, b.z - a.z).normalized;
        if (forward.sqrMagnitude < 0.5f) forward = Vector3.forward;
    }
}
