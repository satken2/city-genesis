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
    internal static SuburbBlockEditManager Instance { get; private set; }

    private void OnEnable() => Instance = this;
    private void OnDisable()
    {
        if (Instance == this) Instance = null;
    }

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
    private const float RoadSurfaceLiftMeters = 0.35f;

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

        var vertices = new List<Vector3>();
        var indices = new List<int>();
        if (hasStreets)
        {
            float half = (preview.road_width > 0.5f ? preview.road_width : 6f) * 0.5f;
            float stripe = Mathf.Min(0.45f, half * 0.18f);
            var line = new List<Vector3>();
            foreach (var street in preview.streets)
            {
                if (street == null) continue;
                line.Clear();
                for (int i = 1; i < street.Length; i++)
                {
                    var a = street[i - 1];
                    var b = street[i];
                    if (a == null || a.Length < 2 || b == null || b.Length < 2) continue;
                    RoadRenderer.AppendGroundLine(line, new Vector2(a[0], a[1]), new Vector2(b[0], b[1]), RoadSurfaceLiftMeters);
                }
                if (line.Count < 2) continue;
                RoadRenderer.AppendStrip(line, -half, half, 0f, vertices, indices);
                AddTriangles(PreviewRoadColor);
                RoadRenderer.AppendStrip(line, -stripe, stripe, 0.08f, vertices, indices);
                AddTriangles(PreviewRoadCenterColor);
            }
        }
        if (hasHouses)
        {
            foreach (var house in preview.houses)
            {
                if (house?.polygon == null || house.polygon.Length < 3) continue;
                var ring = new Vector2[house.polygon.Length];
                float low = float.MaxValue, high = float.MinValue;
                for (int i = 0; i < ring.Length; i++)
                {
                    float[] p = house.polygon[i];
                    ring[i] = new Vector2(p[0], p[1]);
                    float y = Utils.GetGroundHeight(new Vector3(p[0], 0f, p[1]));
                    low = Mathf.Min(low, y);
                    high = Mathf.Max(high, y);
                }
                float height = BuildingMeshBuilder.GetFarBoxHeight(house.variant, Constants.VALUE_NONE, house.floors, Constants.STATUS_ACTIVE);
                BuildingMeshBuilder.AppendExtrudedFootprint(ring, high - low + height, Vector3.up * low, vertices, indices);
                AddTriangles(PreviewHouseRoofColor, shadeWalls: true);
            }
        }

        void AddTriangles(Color color, bool shadeWalls = false)
        {
            for (int i = 0; i < indices.Count; i += 3)
            {
                Vector3 a = vertices[indices[i]], b = vertices[indices[i + 1]], c = vertices[indices[i + 2]];
                Color tint = color;
                if (shadeWalls && (a.y != b.y || a.y != c.y))
                {
                    var normal = Vector3.Cross(b - a, c - a).normalized;
                    float shade = 0.5f + 0.5f * (0.6f * normal.x + 0.8f * normal.z);
                    tint = Color.Lerp(PreviewHouseWallDark, PreviewHouseWallBright, shade);
                }
                triVerts.Add(a); triVerts.Add(b); triVerts.Add(c);
                triColors.Add(tint); triColors.Add(tint); triColors.Add(tint);
            }
            vertices.Clear();
            indices.Clear();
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
