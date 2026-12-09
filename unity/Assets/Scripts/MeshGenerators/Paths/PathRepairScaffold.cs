using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Scaffolding of an elevated path under repair (<see cref="RepairScaffoldMesh"/>), built with the piers so roads and tracks share
/// it: a tower around each pier post that stands, and a deck hung under the girder between piers, wider than the girder so its
/// edges and rails show from above.
/// </summary>
public static class PathRepairScaffold
{
    private const float PierDeckStep = 4f;        // Height between the decks of a pier's tower (m).
    private const float PierFootSink = 0.5f;      // Standards start below the pier's ground height so none floats on a slope (m).
    private const float HangingSampleStep = 15f;  // Spacing of the hung deck's cross sections along the path (m).
    private const float MinGirderDepth = 1.5f;    // Depth the deck hangs below the path line when the variant has no pier cap (m).

    /// <summary>
    /// Whether the path draws repair scaffolding with its piers: active, under repair, and a girder standing on piers.
    /// Variants with base_height stand their own models (towers) as "piers" and are left as they are.
    /// </summary>
    public static bool Applies(PathSummary path, float baseHeight)
        => path.status == Constants.STATUS_ACTIVE && path.under_maintenance == 1 && baseHeight <= 0f;

    /// <summary>
    /// Tower around one pier post: a standard at each corner of the post's plan pushed out by the scaffolding's reach, from the
    /// ground to the post's top, and a deck every <see cref="PierDeckStep"/>.
    /// </summary>
    public static void AddPier(RepairScaffoldMesh scaffold, Vector3 postTop, Quaternion rotation, Bounds postBounds, Vector3 postScale, float height)
    {
        float halfX = postBounds.extents.x * Mathf.Abs(postScale.x) + RepairScaffoldMesh.Reach;
        float halfZ = postBounds.extents.z * Mathf.Abs(postScale.z) + RepairScaffoldMesh.Reach;
        var center = new Vector3(postBounds.center.x * postScale.x, 0f, postBounds.center.z * postScale.z);
        var outline = new Vector2[4];
        for (int i = 0; i < 4; i++)
        {
            Vector3 corner = rotation * (center + new Vector3(i == 0 || i == 3 ? -halfX : halfX, 0f, i < 2 ? -halfZ : halfZ));
            outline[i] = new Vector2(corner.x, corner.z);
        }
        var deckYs = new List<float>();
        for (float y = PierDeckStep; y < height - 1f; y += PierDeckStep) deckYs.Add(y);
        scaffold.AddRing(outline, new Vector3(postTop.x, postTop.y - height, postTop.z), -PierFootSink, height, deckYs, false,
            float.PositiveInfinity);
    }

    /// <summary>
    /// Decks hung under the girder between neighboring pier positions where the path stands clear of the ground at both.
    /// capThickness is how far the pier cap's bottom lies below the path line; the deck hangs there.
    /// </summary>
    public static void AddHangingDecks(RepairScaffoldMesh scaffold, SplineComputer spline, PathSummary path, List<double> pierPercents, float capThickness)
    {
        RoadPath.GetPathMasterParams(path, out float width, out _, out _, out _, out _, out float wallWidth, out _, out _, out _, out _, out _);
        float half = width * 0.5f + wallWidth + RepairScaffoldMesh.Reach;
        float drop = Mathf.Max(capThickness, MinGirderDepth);
        float length = spline.CalculateLength();
        var left = new List<Vector3>();
        var right = new List<Vector3>();
        for (int i = 0; i + 1 < pierPercents.Count; i++)
        {
            double from = RoadPath.ClampSplinePercent(pierPercents[i]), to = RoadPath.ClampSplinePercent(pierPercents[i + 1]);
            if (to - from < 1e-6 || !IsClear(spline, from, drop) || !IsClear(spline, to, drop)) continue;
            int steps = Mathf.Max(1, Mathf.CeilToInt((float)(to - from) * length / HangingSampleStep));
            left.Clear();
            right.Clear();
            for (int s = 0; s <= steps; s++)
            {
                SplineSample sample = spline.Evaluate(RoadPath.ClampSplinePercent(from + (to - from) * s / steps));
                Vector3 forward = sample.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
                Vector3 side = Vector3.Cross(Vector3.up, forward.normalized);
                Vector3 center = sample.position + Vector3.down * drop;
                left.Add(center - side * half);
                right.Add(center + side * half);
            }
            scaffold.AddHangingDeck(left, right);
        }
    }

    private static bool IsClear(SplineComputer spline, double percent, float drop)
    {
        Vector3 position = spline.EvaluatePosition(percent);
        return position.y - drop - Utils.GetGroundHeight(position) > 0.1f;
    }

    /// <summary>Attach the scaffolding to the path's container as one renderer owning its mesh.</summary>
    public static void Attach(GameObject container, RepairScaffoldMesh scaffold)
    {
        if (scaffold.IsEmpty || !RepairScaffoldMesh.TryGetMaterials(out Material pipe, out Material deck)) return;
        Mesh mesh = scaffold.Build();
        var go = new GameObject("RepairScaffold");
        go.transform.SetParent(container.transform, true);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = new[] { RoadPath.GetOrCreateRoadMaterial(pipe), RoadPath.GetOrCreateRoadMaterial(deck) };
        go.AddComponent<IntersectionMeshOwner>().OwnedMesh = mesh;
    }
}
