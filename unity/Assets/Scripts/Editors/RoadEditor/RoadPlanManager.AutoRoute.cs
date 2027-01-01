using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>
/// Automatic construction (Constants.PATH_BUILD_METHOD_AUTO).
/// While placing, clicks only leave numbered points: no line, preview mesh, or local estimate, because the shape between them is not
/// decided yet. The UI sends the points to the core (POST /paths/auto-route), either from its button or when a right click reports
/// is_finalized, and returns the route through apply_route. From then on the session is in Editing and behaves as if the
/// shape had been drawn by hand. Applying again during Editing replaces the shape.
/// </summary>
public partial class RoadPlanManager
{
    private string routeRevision = Guid.NewGuid().ToString("N");

    /// <summary>
    /// Longitudinal smoothness of the path being laid (Constants.PATH_SMOOTHNESS_*), set by an applied route. The core designs the
    /// cut and fill of ground sections from it, so it must accompany every request about this shape.
    /// </summary>
    public int GradeSmoothness { get; private set; } = Constants.PATH_SMOOTHNESS_NONE;

    /// <summary>Whether clicks currently collect points for the automatic route.</summary>
    public bool IsAutoPlacing => BuildMethod == Constants.PATH_BUILD_METHOD_AUTO && phase == RoadEditorPhase.Placing;

    private sealed class AutoRoute
    {
        public AutoRouteAnchor[] anchors;
        public int follow_terrain;
        public int grade_smoothness;
    }

    /// <summary>Anchor and controls as [x, height above the anchor's surface, z], the same form as saved paths.</summary>
    private sealed class AutoRouteAnchor
    {
        public float[] position;
        public float[] control_in;
        public float[] control_out;
    }

    private void OnAutoLeftClick(Vector3 worldPos)
    {
        AddPathAnchor(worldPos, points.Count == 0 ? PathPointRole.Start : PathPointRole.Waypoint);
        CommitShapeChange();
        PlaySound(placePointSound);
    }

    /// <summary>Ends placement: the clicked position becomes the end only when just the start exists, as in manual construction.</summary>
    private void OnAutoRightClick(Vector3 worldPos)
    {
        if (points.Count == 0) return;
        if (points.Count == 1) AddPathAnchor(worldPos, PathPointRole.Waypoint);
        CommitShapeChange(finalized: true);
        PlaySound(finalizeShapeSound);
    }

    private static bool IsRouteVector(float[] v) =>
        v != null && v.Length == 3 && Array.TrueForAll(v, n => !float.IsNaN(n) && !float.IsInfinity(n));

    /// <summary>apply_route. The UI drops replies for points that have changed since the request.</summary>
    private void ApplyAutoRoute(string json)
    {
        if (BuildMethod != Constants.PATH_BUILD_METHOD_AUTO || isDragging || !IsCurveAllowed()) return;
        AutoRoute route;
        try { route = JsonConvert.DeserializeObject<AutoRoute>(json ?? "null"); }
        catch (JsonException) { return; }
        int count = route?.anchors?.Length ?? 0;
        if (count < 2) return;
        for (int i = 0; i < count; i++)
        {
            var anchor = route.anchors[i];
            if (anchor == null || !IsRouteVector(anchor.position) || (i > 0 && !IsRouteVector(anchor.control_in))
                || (i < count - 1 && !IsRouteVector(anchor.control_out))) return;
        }

        bool startSnapped = points.Count > 0 && points[0].snapped;
        bool endSnapped = points.Count > 0 && points[points.Count - 1].snapped;
        points.Clear();
        for (int i = 0; i < count; i++)
        {
            var anchor = route.anchors[i];
            Vector3 position = RestoreControl(anchor.position[0], anchor.position[1], anchor.position[2],
                new Vector3(anchor.position[0], 0f, anchor.position[2]));
            var point = new PathBuildPoint(position, i == 0 ? PathPointRole.Start : i == count - 1 ? PathPointRole.End : PathPointRole.Waypoint)
            {
                snapped = i == 0 ? startSnapped : i == count - 1 && endSnapped,
                // The route already keeps the grade and radius limits, so automatic tangents must not replace its controls until a neighbor moves.
                control_height_manual = true,
            };
            if (i > 0)
            {
                point.control_in = RestoreControl(anchor.control_in[0], anchor.control_in[1], anchor.control_in[2], position);
                point.control_in_manual = true;
            }
            if (i < count - 1)
            {
                point.control_out = RestoreControl(anchor.control_out[0], anchor.control_out[1], anchor.control_out[2], position);
                point.control_out_manual = true;
            }
            points.Add(point);
        }
        phase = RoadEditorPhase.Editing;
        Curved = true;
        PathFollowTerrainOverride = IsHeightEditable() ? route.follow_terrain : Constants.VALUE_NONE;
        GradeSmoothness = route.grade_smoothness;
        currentEmbankmentHeight = 0f;
        hoveredEdgeIndex = -1;
        SelectPoint(-1);
        CommitShapeChange();
        PlaySound(finalizeShapeSound);
    }
}
