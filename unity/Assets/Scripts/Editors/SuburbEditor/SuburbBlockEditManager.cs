using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Scenario-mode editor for drawing a suburban residential block polygon and placing
/// perimeter entrance nodes (STATE_EDIT_SUBURB).
///
/// Placing phase: left-click appends polygon vertices; right-click closes the polygon into Editing.
/// Editing phase:
///   - In "polygon" tool mode: drag vertices, click edges to insert vertices, right-click vertices to delete.
///     Holding Shift + left-click places an entrance on the nearest polygon edge; Shift + right-click removes one.
///   - In "entrances" tool mode: left-click projects onto the nearest polygon edge to add an entrance node;
///     right-click removes the nearest entrance node.
/// Emits edit_suburb:update_shape with { polygon, entrances, finalized } on every edit, and renders
/// a depth-tested 3D preview of generated streets and house footprints received via edit_suburb:preview.
/// </summary>
public class SuburbBlockEditManager : PolygonAreaEditManager
{
    protected override string OverlayCanvasName => "SuburbBlockEditOverlayCanvas";
    protected override Color EdgeColor => new Color(0.18f, 0.82f, 0.65f);
    protected override Color VertexColor => new Color(0.35f, 0.92f, 0.78f);

    private static readonly Color EntranceColor = new Color(0.10f, 0.92f, 1.0f);
    private static readonly Color EntranceRingColor = new Color(0.05f, 0.25f, 0.35f);
    private static readonly Color PreviewRoadColor = new Color(0.24f, 0.44f, 0.66f, 0.72f);
    private static readonly Color PreviewRoadCenterColor = new Color(0.86f, 0.96f, 1.0f, 0.82f);
    private static readonly Color PreviewHouseRoofColor = new Color(1.0f, 0.89f, 0.56f, 0.74f);
    private static readonly Color PreviewHouseWallBright = new Color(0.92f, 0.72f, 0.38f, 0.62f);
    private static readonly Color PreviewHouseWallDark = new Color(0.72f, 0.54f, 0.26f, 0.62f);

    private const float MinEntranceSpacingMeters = 6.5f;
    private const float EntranceRemoveScreenRadius = 18f;
    private const float RoadSampleStepMeters = 4.0f;
    private const float RoadSurfaceLiftMeters = 0.35f;
    private const float FloorHeightMeters = 3.0f;

    private readonly List<Vector3> entrances = new List<Vector3>();
    private string activeTool = "polygon";
    private OverlayMeshRenderer previewRenderer;

    public void SetTool(string tool)
    {
        activeTool = string.Equals(tool, "entrances", System.StringComparison.OrdinalIgnoreCase)
            ? "entrances"
            : "polygon";
    }

    protected override void OnResetEditState()
    {
        entrances.Clear();
        activeTool = "polygon";
        ClearPreview();
    }

    /// <summary>
    /// Updates the 3D world-space preview of generated streets and house boxes (edit_suburb:preview).
    /// Passing null or empty geometry hides the preview mesh.
    /// </summary>
    public void SetPreview(SuburbPreviewPayload preview)
    {
        bool hasStreets = preview?.streets != null && preview.streets.Length > 0;
        bool hasHouses = preview?.houses != null && preview.houses.Length > 0;
        if (!IsEditingPhase || (!hasStreets && !hasHouses))
        {
            ClearPreview();
            return;
        }

        if (previewRenderer == null)
        {
            previewRenderer = OverlayMeshRenderer.Create("SuburbPreviewMesh", alwaysOnTop: false, parent: transform);
        }

        var triVerts = new List<Vector3>(2048);
        var triColors = new List<Color>(2048);

        float roadWidth = preview.road_width > 0.5f ? preview.road_width : 6.0f;
        if (hasStreets)
        {
            BuildStreetPreview(preview.streets, roadWidth, triVerts, triColors);
        }
        if (hasHouses)
        {
            BuildHousePreview(preview.houses, triVerts, triColors);
        }

        previewRenderer.BeginFrame();
        if (triVerts.Count >= 3)
        {
            previewRenderer.AddPreTriangulated(triVerts, triColors);
        }
        previewRenderer.EndFrame(gameCamera != null ? gameCamera : Camera.main);
    }

    public void ClearPreview()
    {
        if (previewRenderer != null)
        {
            previewRenderer.ClearMesh();
        }
    }

    public override void OnTerrainLeftClick(Vector3 worldPos)
    {
        if (!IsEditMode) return;

        bool shiftHeld = Keyboard.current != null
            && (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);
        if (phase == PolygonEditPhase.Editing && (activeTool == "entrances" || shiftHeld))
        {
            TryAddEntrance(worldPos);
            return;
        }

        base.OnTerrainLeftClick(worldPos);
    }

    public override void OnTerrainRightClick(Vector3 worldPos)
    {
        if (!IsEditMode) return;

        bool shiftHeld = Keyboard.current != null
            && (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);
        if (phase == PolygonEditPhase.Editing && (activeTool == "entrances" || shiftHeld))
        {
            TryRemoveNearestEntrance();
            return;
        }

        base.OnTerrainRightClick(worldPos);
    }

    protected override void EmitShape(List<List<float>> polygon, bool finalized)
    {
        ReprojectEntrancesOntoBoundary();
        if (!finalized || entrances.Count == 0)
        {
            ClearPreview();
        }
        var entranceCoords = new List<List<float>>(entrances.Count);
        foreach (var e in entrances)
        {
            entranceCoords.Add(new List<float> { e.x, e.z });
        }
        IpcClient.Instance?.EmitEditSuburbUpdateShape(polygon, entranceCoords, finalized);
    }

    protected override void DrawExtraOverlay(Camera cam)
    {
        for (int i = 0; i < entrances.Count; i++)
        {
            Vector3 pos = entrances[i];
            pos.y = Utils.GetGroundHeight(pos);
            Vector3 screen = cam.WorldToScreenPoint(pos);
            if (screen.z < 0f) continue;

            overlayRenderer.AddCircle(screen.x, screen.y, pointCircleRadius * 1.55f, EntranceRingColor);
            overlayRenderer.AddCircle(screen.x, screen.y, pointCircleRadius * 1.15f, EntranceColor);
        }
    }

    private static void BuildStreetPreview(
        float[][][] streets,
        float roadWidth,
        List<Vector3> triVerts,
        List<Color> triColors)
    {
        float halfRoad = roadWidth * 0.5f;
        float halfCenter = Mathf.Min(0.45f, halfRoad * 0.18f);
        var sampled = new List<Vector3>(32);

        foreach (float[][] line in streets)
        {
            if (line == null || line.Length < 2) continue;

            sampled.Clear();
            for (int i = 0; i < line.Length - 1; i++)
            {
                float[] p0 = line[i];
                float[] p1 = line[i + 1];
                if (p0 == null || p1 == null || p0.Length < 2 || p1.Length < 2) continue;

                Vector2 a = new Vector2(p0[0], p0[1]);
                Vector2 b = new Vector2(p1[0], p1[1]);
                float segLen = Vector2.Distance(a, b);
                if (segLen < 1e-4f) continue;

                int steps = Mathf.Max(1, Mathf.CeilToInt(segLen / RoadSampleStepMeters));
                int startStep = sampled.Count == 0 ? 0 : 1;
                for (int s = startStep; s <= steps; s++)
                {
                    float t = (float)s / steps;
                    Vector2 xz = Vector2.Lerp(a, b, t);
                    float y = Utils.GetGroundHeight(new Vector3(xz.x, 0f, xz.y)) + RoadSurfaceLiftMeters;
                    sampled.Add(new Vector3(xz.x, y, xz.y));
                }
            }

            if (sampled.Count < 2) continue;

            AppendRibbon(sampled, halfRoad, 0f, PreviewRoadColor, triVerts, triColors);
            AppendRibbon(sampled, halfCenter, 0.08f, PreviewRoadCenterColor, triVerts, triColors);
        }
    }

    private static void AppendRibbon(
        List<Vector3> pts,
        float halfWidth,
        float yOffset,
        Color color,
        List<Vector3> triVerts,
        List<Color> triColors)
    {
        int n = pts.Count;
        for (int i = 0; i < n - 1; i++)
        {
            Vector3 a = pts[i];
            Vector3 b = pts[i + 1];
            Vector2 d0 = ComputeTangent(pts, i);
            Vector2 d1 = ComputeTangent(pts, i + 1);
            Vector3 n0 = new Vector3(-d0.y, 0f, d0.x) * halfWidth;
            Vector3 n1 = new Vector3(-d1.y, 0f, d1.x) * halfWidth;

            Vector3 aL = new Vector3(a.x - n0.x, a.y + yOffset, a.z - n0.z);
            Vector3 aR = new Vector3(a.x + n0.x, a.y + yOffset, a.z + n0.z);
            Vector3 bL = new Vector3(b.x - n1.x, b.y + yOffset, b.z - n1.z);
            Vector3 bR = new Vector3(b.x + n1.x, b.y + yOffset, b.z + n1.z);

            AddQuad(aL, aR, bR, bL, color, triVerts, triColors);
        }
    }

    private static Vector2 ComputeTangent(List<Vector3> pts, int idx)
    {
        Vector3 prev = pts[Mathf.Max(0, idx - 1)];
        Vector3 next = pts[Mathf.Min(pts.Count - 1, idx + 1)];
        Vector2 dir = new Vector2(next.x - prev.x, next.z - prev.z);
        float len = dir.magnitude;
        return len > 1e-5f ? dir / len : Vector2.right;
    }

    private static void BuildHousePreview(
        SuburbPreviewHouse[] houses,
        List<Vector3> triVerts,
        List<Color> triColors)
    {
        Vector2 sunDir = new Vector2(0.6f, 0.8f).normalized;
        var ring = new List<Vector2>(8);

        foreach (SuburbPreviewHouse house in houses)
        {
            if (house?.polygon == null || house.polygon.Length < 3) continue;

            ring.Clear();
            float minGround = float.MaxValue;
            float maxGround = float.MinValue;
            float sumX = 0f;
            float sumZ = 0f;

            for (int i = 0; i < house.polygon.Length; i++)
            {
                float[] pt = house.polygon[i];
                if (pt == null || pt.Length < 2) continue;
                float x = pt[0];
                float z = pt[1];
                ring.Add(new Vector2(x, z));
                sumX += x;
                sumZ += z;
                float g = Utils.GetGroundHeight(new Vector3(x, 0f, z));
                if (g < minGround) minGround = g;
                if (g > maxGround) maxGround = g;
            }
            if (ring.Count < 3) continue;

            float centerG = Utils.GetGroundHeight(new Vector3(sumX / ring.Count, 0f, sumZ / ring.Count));
            if (centerG < minGround) minGround = centerG;
            if (centerG > maxGround) maxGround = centerG;

            if (PolygonUtils.SignedArea(ring) < 0f) ring.Reverse();

            int floors = Mathf.Clamp(house.floors, 1, 8);
            float baseY = minGround - 0.5f;
            float roofY = maxGround + floors * FloorHeightMeters;

            Vector2[] polyArr = ring.ToArray();
            List<int> roofIndices = BuildingMeshBuilder.TriangulateEarClip(polyArr);
            for (int i = 0; i + 2 < roofIndices.Count; i += 3)
            {
                Vector2 p0 = polyArr[roofIndices[i]];
                Vector2 p1 = polyArr[roofIndices[i + 1]];
                Vector2 p2 = polyArr[roofIndices[i + 2]];
                triVerts.Add(new Vector3(p0.x, roofY, p0.y));
                triVerts.Add(new Vector3(p1.x, roofY, p1.y));
                triVerts.Add(new Vector3(p2.x, roofY, p2.y));
                triColors.Add(PreviewHouseRoofColor);
                triColors.Add(PreviewHouseRoofColor);
                triColors.Add(PreviewHouseRoofColor);
            }

            for (int i = 0; i < polyArr.Length; i++)
            {
                Vector2 a = polyArr[i];
                Vector2 b = polyArr[(i + 1) % polyArr.Length];
                Vector2 edge = b - a;
                float len = edge.magnitude;
                Vector2 outward = len > 1e-5f ? new Vector2(edge.y / len, -edge.x / len) : Vector2.right;
                float shade = 0.5f + 0.5f * Vector2.Dot(outward, sunDir);
                Color wallColor = Color.Lerp(PreviewHouseWallDark, PreviewHouseWallBright, shade);

                Vector3 b0 = new Vector3(a.x, baseY, a.y);
                Vector3 b1 = new Vector3(b.x, baseY, b.y);
                Vector3 t1 = new Vector3(b.x, roofY, b.y);
                Vector3 t0 = new Vector3(a.x, roofY, a.y);
                AddQuad(b0, b1, t1, t0, wallColor, triVerts, triColors);
            }
        }
    }

    private static void AddQuad(
        Vector3 v0,
        Vector3 v1,
        Vector3 v2,
        Vector3 v3,
        Color color,
        List<Vector3> triVerts,
        List<Color> triColors)
    {
        triVerts.Add(v0); triVerts.Add(v1); triVerts.Add(v2);
        triVerts.Add(v0); triVerts.Add(v2); triVerts.Add(v3);
        for (int i = 0; i < 6; i++) triColors.Add(color);
    }

    private void TryAddEntrance(Vector3 worldPos)
    {
        if (vertices.Count < 3) return;
        Vector3 projected = ProjectOntoBoundary(worldPos);
        for (int i = 0; i < entrances.Count; i++)
        {
            float dx = entrances[i].x - projected.x;
            float dz = entrances[i].z - projected.z;
            if (Mathf.Sqrt(dx * dx + dz * dz) < MinEntranceSpacingMeters)
            {
                return;
            }
        }
        projected.y = Utils.GetGroundHeight(projected);
        entrances.Add(projected);
        EmitShapeUpdate();
    }

    private void TryRemoveNearestEntrance()
    {
        if (entrances.Count == 0) return;
        Camera cam = gameCamera != null ? gameCamera : Camera.main;
        if (cam == null) return;

        Vector2 mouseScreen = InputUtil.MousePosition;
        int bestIdx = -1;
        float bestDist = EntranceRemoveScreenRadius;
        for (int i = 0; i < entrances.Count; i++)
        {
            Vector3 screen = cam.WorldToScreenPoint(entrances[i]);
            if (screen.z < 0f) continue;
            float dist = Vector2.Distance(mouseScreen, new Vector2(screen.x, screen.y));
            if (dist < bestDist)
            {
                bestDist = dist;
                bestIdx = i;
            }
        }
        if (bestIdx >= 0)
        {
            entrances.RemoveAt(bestIdx);
            EmitShapeUpdate();
        }
    }

    private void ReprojectEntrancesOntoBoundary()
    {
        if (vertices.Count < 3 || entrances.Count == 0) return;
        for (int i = 0; i < entrances.Count; i++)
        {
            Vector3 p = ProjectOntoBoundary(entrances[i]);
            p.y = Utils.GetGroundHeight(p);
            entrances[i] = p;
        }
    }

    private Vector3 ProjectOntoBoundary(Vector3 point)
    {
        Vector2 p = new Vector2(point.x, point.z);
        Vector2 best = p;
        float bestDistSq = float.MaxValue;
        for (int i = 0; i < vertices.Count; i++)
        {
            Vector3 v1 = vertices[i];
            Vector3 v2 = vertices[(i + 1) % vertices.Count];
            Vector2 a = new Vector2(v1.x, v1.z);
            Vector2 b = new Vector2(v2.x, v2.z);
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            float t = lenSq > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq) : 0f;
            Vector2 proj = a + ab * t;
            float dSq = (p - proj).sqrMagnitude;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = proj;
            }
        }
        return new Vector3(best.x, Utils.GetGroundHeight(new Vector3(best.x, 0f, best.y)), best.y);
    }
}
