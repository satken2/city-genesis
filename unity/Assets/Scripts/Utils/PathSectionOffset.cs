using System.Collections.Generic;
using UnityEngine;
using GeneratedModels;

/// <summary>
/// Sideways shift of a road's cross-section (PathSummary.section_offset; meters, positive to the right of start → end).
/// The path line, its anchors, controls, and nodes stay where they are; only the drawn roadway moves, so a road widened
/// on one side keeps its connections. Every sampled line used for the roadway passes through Apply, so the body,
/// markings, equipment, junction sections, vehicles, and stops all follow one shifted line.
/// The shift rule is RoadRenderer.OffsetPolylineLateral, mirrored by the core's occupancy (geo_path_section);
/// changing one side alone makes the drawing disagree with the core's footprint.
/// </summary>
public static class PathSectionOffset
{
    public static float Of(PathSummary path) => path?.section_offset ?? 0f;

    /// <summary>Points of the path line shifted onto the roadway's center line. Returns the input when the path is not shifted.</summary>
    public static List<Vector3> Apply(PathSummary path, List<Vector3> points)
    {
        float offset = Of(path);
        if (offset == 0f || points == null || points.Count < 2) return points;
        return RoadRenderer.OffsetPolylineLateral(points, offset);
    }

    /// <summary>A line point shifted onto the roadway's center line, given the path's travel direction (start → end) there.</summary>
    public static Vector2 ShiftPoint(PathSummary path, Vector2 point, Vector2 forward)
    {
        float offset = Of(path);
        return offset == 0f ? point : point + new Vector2(forward.y, -forward.x) * offset;
    }

    /// <summary>
    /// Half-width of the widest side measured from the path line. Checks that compare against the unshifted line
    /// (crossings stay on the line where nodes connect) use this, matching the core's collision check.
    /// </summary>
    public static float WidestHalfWidth(PathSummary path) => (path?.width ?? 0f) * 0.5f + Mathf.Abs(Of(path));
}
