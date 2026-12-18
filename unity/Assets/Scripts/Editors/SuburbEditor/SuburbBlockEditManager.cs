using System.Collections.Generic;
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
/// Emits edit_suburb:update_shape with { polygon, entrances, finalized } on every edit.
/// </summary>
public class SuburbBlockEditManager : PolygonAreaEditManager
{
    protected override string OverlayCanvasName => "SuburbBlockEditOverlayCanvas";
    protected override Color EdgeColor => new Color(0.18f, 0.82f, 0.65f);
    protected override Color VertexColor => new Color(0.35f, 0.92f, 0.78f);

    private static readonly Color EntranceColor = new Color(0.10f, 0.92f, 1.0f);
    private static readonly Color EntranceRingColor = new Color(0.05f, 0.25f, 0.35f);
    private const float MinEntranceSpacingMeters = 6.5f;
    private const float EntranceRemoveScreenRadius = 18f;

    private readonly List<Vector3> entrances = new List<Vector3>();
    private string activeTool = "polygon";

    public void SetTool(string tool)
    {
        activeTool = string.Equals(tool, "entrances", System.StringComparison.OrdinalIgnoreCase)
            ? "entrances"
            : "polygon";
    }

    public override void FinishEditMode()
    {
        entrances.Clear();
        activeTool = "polygon";
        base.FinishEditMode();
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
