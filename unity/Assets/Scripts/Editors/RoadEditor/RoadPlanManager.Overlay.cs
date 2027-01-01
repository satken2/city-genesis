using System.Collections.Generic;
using UnityEngine;
using GeneratedModels;

public partial class RoadPlanManager
{
    // Background overlay (existing path edges/nodes). Rebuild on camera movement, node updates, or underground display changes.
    private OverlayMeshRenderer backgroundRenderer;
    private GameObject backgroundMeshObj;
    private PathConnectionView connections;
    private bool hoverSnapped;

    private void ClearConnectionView()
    {
        connections?.Dispose();
        connections = null;
        bgDirty = true;
    }
    private Vector3 lastBgCameraPos = Vector3.zero;
    private Quaternion lastBgCameraRotation;
    private Matrix4x4 lastBgProjection;
    private int lastBgPixelHeight;
    private bool bgDirty = true;
    private const float BG_REBUILD_THRESHOLD_SQ = 25f;

    /// <summary>
    /// PathManager.NodeDataVersion at the last background overlay rebuild.
    /// Nodes also arrive asynchronously after entering edit mode, so detect counter changes
    /// and rebuild the background (existing nodes) even without camera movement.
    /// </summary>
    private int lastBgNodeDataVersion = -1;
    private bool lastBgUndergroundView;

    // 道路の線と交差点には PathConnectionView の地上距離を使う。以下は従来の近距離ガイド用。
    private const float DISTANCE_START_FADE = 280f;
    private const float DISTANCE_INVISIBLE = 480f;

    internal float ExistingNodeHalfSize => existingNodeHalfSize;

    // Roadside parcels the planned paths would receive on completion (ApplyLotOutlines). null = none.
    private List<Vector3[]> lotOutlines;
    private static readonly Color LotOutlineColor = new Color(0.2f, 0.6f, 1f, 1f); // Same as parcel creation previews (ParcelPlanRenderer)
    private const float LotOutlineThickness = 1f;
    private const float LotOutlineLift = 0.1f; // Height above the ground (m), as in ParcelPlanRenderer
    // Dark green in linear space for cursor, start-point, and snap markers so they stay legible on sunlit terrain.
    private static readonly Color PlacingMarkerColor = new Color(0.01f, 0.22f, 0.03f, 1f);

    private void UpdateOverlay()
    {
        if (overlayRenderer == null) return;

        Camera cam = gameCamera != null ? gameCamera : Camera.main;
        if (cam == null) return;

        UpdateBackgroundOverlay(cam);
        UpdateAirspaceOverlay(cam);

        overlayRenderer.BeginFrame();
        DrawLotOutlines(cam);

        // Grid points specify an area; do not draw polyline edges, controls, or local interference estimates.
        if (IsGridBuild)
        {
            DrawGridOverlay(cam);
            overlayRenderer.EndFrame(cam);
            return;
        }

        // The shape between the points is undecided, so show only the points and the pointer.
        if (IsAutoPlacing)
        {
            DrawPlacingMarker(cam);
            DrawPoints(cam);
            overlayRenderer.EndFrame(cam);
            return;
        }

        DrawPlacedEdges(cam);

        if (phase == RoadEditorPhase.Placing)
        {
            if (points.Count > 0)
            {
                DrawPreviewLine(cam);
            }
            DrawPlacingMarker(cam);
        }

        DrawPoints(cam);
        DrawControlHandles(cam);
        DrawParallelSnapGuide();

        if (hoveredEdgeIndex >= 0)
        {
            DrawHoverHighlight(cam);
        }

        if (isRightAngleSnapActive)
        {
            DrawRightAngleSnapGuide(cam);
        }

        if (isStraightLineSnapActive)
        {
            DrawStraightLineSnapGuide(cam);
        }

        DrawTunnelSections(cam);
        DrawMaxSpanWarnings(cam);
        DrawAlignmentWarnings(cam);
        DrawElevationIntersections(cam);
        DrawBuildingInterference(cam);

        overlayRenderer.EndFrame(cam);
    }

    /// <summary>
    /// Overlays tunnel sections of the edited underground path (depth &gt; clearance height) in orange.
    /// Tunnel sections have no mesh after construction and are hidden by terrain, so
    /// visualize where tunnels will be during editing with this _ZTest=Always overlay.
    /// Terrain is not excavated before construction, so depth against current terrain matches backend classification.
    /// </summary>
    private void DrawTunnelSections(Camera cam)
    {
        if (overlayRenderer == null || points.Count < 2) return;
        if (!IsHeightEditable()) return;

        // Negative relative heights indicate an underground path. Also visualize effective non-following paths
        // (follow_terrain=0), which may enter hills and form tunnels even at relative height 0.
        bool followTerrain = EffectiveFollowTerrain();
        bool underground = false;
        if (followTerrain)
        {
            foreach (var pt in points)
            {
                if (pt.position.y - Utils.GetPathSurfaceHeight(pt.position) < -TunnelSectionUtil.UNDERGROUND_REL_Y_EPS)
                {
                    underground = true;
                    break;
                }
            }
            if (!underground) return;
        }

        float clearance = GetPathHeightFromMaster(PathSubtype);
        var tunnelRuns = TunnelSectionUtil.CollectTunnelRuns(GetRenderPoints(), clearance, followTerrain);
        if (tunnelRuns.Count == 0) return;

        Vector3 camPos = cam.transform.position;
        Vector3 camFwd = cam.transform.forward;
        Color tunnelColor = new Color(1f, 0.55f, 0.1f, 0.85f);

        foreach (var run in tunnelRuns)
        {
            for (int i = 0; i < run.Count - 1; i++)
            {
                Vector3 a = run[i];
                Vector3 b = run[i + 1];
                if (Vector3.Dot(a - camPos, camFwd) < 0f && Vector3.Dot(b - camPos, camFwd) < 0f)
                    continue;
                overlayRenderer.AddSolidLine(a, b, tunnelColor, dashedLineThickness * 1.5f);
            }
        }
    }

    /// <summary>Draws the roadside parcel outlines received through ApplyLotOutlines.</summary>
    private void DrawLotOutlines(Camera cam)
    {
        if (lotOutlines == null) return;
        Vector3 camPos = cam.transform.position;
        Vector3 camFwd = cam.transform.forward;
        foreach (var outline in lotOutlines)
        {
            for (int i = 0; i < outline.Length; i++)
            {
                Vector3 a = outline[i];
                Vector3 b = outline[(i + 1) % outline.Length];
                if (Vector3.Dot(a - camPos, camFwd) < 0f && Vector3.Dot(b - camPos, camFwd) < 0f) continue;
                overlayRenderer.AddSolidLine(a, b, LotOutlineColor, LotOutlineThickness);
            }
        }
    }

    /// <summary>
    /// Updates the background overlay (existing path edges/nodes).
    /// Rebuilds the mesh when the camera moves beyond the threshold, nodes update, or underground display changes.
    /// Otherwise reuses the existing mesh.
    /// </summary>
    private void UpdateBackgroundOverlay(Camera cam)
    {
        if (backgroundRenderer == null) return;

        var store = MasterDataStore.Instance;
        int type = store != null && store.GetPathMasterDictionary().TryGetValue(PathSubtype, out var master)
            ? master.type : Constants.PATH_DEFAULT;
        Color? color = PathConnectionView.NetworkColor(type);
        bool active = color.HasValue && pathManager != null && CityDataCache.Instance != null;
        if (connections != null && (!active || !connections.Matches(this))) ClearConnectionView();
        Vector3 camPos = cam.transform.position;
        // 毎フレームの視錐台判定と、近くの全ノードを調べ直すタイミングを分ける。
        bool cameraChanged = (camPos - lastBgCameraPos).sqrMagnitude >= BG_REBUILD_THRESHOLD_SQ
            || Quaternion.Angle(lastBgCameraRotation, cam.transform.rotation) >= 2f
            || cam.nonJitteredProjectionMatrix != lastBgProjection || cam.pixelHeight != lastBgPixelHeight;
        if (active)
        {
            connections ??= new PathConnectionView(this, backgroundRenderer, overlayRenderer, color.Value, type);
            bgDirty |= connections.Refresh(cam, cameraChanged, earthworkPreview?.Overlay);
        }
        // Also rebuild on actual node cache changes (asynchronous arrivals/deletions).
        bool nodeDataChanged = pathManager != null && pathManager.NodeDataVersion != lastBgNodeDataVersion;
        bool undergroundChanged = lastBgUndergroundView != UndergroundView.IsActive;
        if (!bgDirty && !nodeDataChanged && !undergroundChanged && !cameraChanged) return;

        bgDirty = false;
        lastBgCameraPos = camPos;
        lastBgCameraRotation = cam.transform.rotation;
        lastBgProjection = cam.nonJitteredProjectionMatrix;
        lastBgPixelHeight = cam.pixelHeight;
        lastBgNodeDataVersion = pathManager != null ? pathManager.NodeDataVersion : -1;
        lastBgUndergroundView = UndergroundView.IsActive;

        backgroundRenderer.BeginFrame();
        if (connections == null) DrawExistingEdges(cam);
        if (connections?.UsesRoadRange != true) DrawExistingNodes(cam);
        connections?.DrawTerminals(cam, backgroundRenderer);
        backgroundRenderer.EndFrame(cam);
    }



    /// <summary>
    /// Draws existing path edges (thin white lines).
    /// Pass world coordinates directly to OverlayMeshRenderer.
    /// Called only inside UpdateBackgroundOverlay's backgroundRenderer.BeginFrame/EndFrame,
    /// so always target backgroundRenderer. Output to overlayRenderer would be cleared
    /// by BeginFrame at the start of each UpdateOverlay and disappear in the same frame.
    /// </summary>
    private void DrawExistingEdges(Camera cam)
    {
        if (pathManager == null) return;

        Vector3 camPos = cam.transform.position;
        Vector3 camFwd = cam.transform.forward;
        var segments = TerrainInputHandler.GetVisiblePathSnapSegments(pathManager.QueryNearbySegments(camPos, DISTANCE_INVISIBLE));
        if (segments == null) return;

        Color lineColor = Color.white;

        foreach (var seg in segments)
        {
            Vector3 mid = (seg.a + seg.b) * 0.5f;
            float dist = Vector3.Distance(camPos, mid);
            float alpha = CalculateAlphaByDistance(dist);
            if (alpha <= 0.01f) continue;

            Vector3 sA = seg.a;
            Vector3 sB = seg.b;
            sA.y = Utils.GetPathSurfaceHeight(sA) + 0.05f;
            sB.y = Utils.GetPathSurfaceHeight(sB) + 0.05f;

            // Cull behind the near plane.
            if (Vector3.Dot(sA - camPos, camFwd) < 0f && Vector3.Dot(sB - camPos, camFwd) < 0f)
                continue;

            Color c = lineColor;
            c.a *= alpha;

            // Fade unsnappable paths (infrastructure during road construction, roads or other infrastructure networks during infrastructure construction)
            // to light gray to indicate they are not connection targets (same convention as faded nodes).
            if (seg.path != null && !InfraNetworkUtil.IsPathSnappable(seg.path.path_variant, PathSubtype))
            {
                c = new Color(0.5f, 0.5f, 0.5f, alpha * 0.3f);
            }

            backgroundRenderer.AddSolidLine(sA, sB, c, solidLineThickness);
        }
    }

    /// <summary>
    /// 接続候補を表示中は、施設端子と重ならない吸着先だけを四角で示す。
    /// </summary>
    private void DrawExistingNodes(Camera cam)
    {
        if (pathManager == null) return;

        Vector3 camPos = cam.transform.position;
        Vector3 camFwd = cam.transform.forward;
        var nodes = pathManager.QueryNearbyNodes(camPos, DISTANCE_INVISIBLE);
        if (nodes == null) return;

        foreach (var node in nodes)
        {
            bool snappable = InfraNetworkUtil.IsNodeSnappable(node, PathSubtype, pathManager);
            if (connections != null && (!snappable || !connections.ShowNode(node))) continue;
            if (!TerrainInputHandler.IsNodeSnapVisible(node, pathManager)) continue;
            Vector3 worldPos = connections != null ? pathManager.GetNodeSnapPosition(node) : node.GetAbsolutePosition();
            float dist = Vector3.Distance(camPos, worldPos);
            float alpha = CalculateAlphaByDistance(dist);
            if (alpha <= 0.01f) continue;

            // Cull behind the near plane.
            if (Vector3.Dot(worldPos - camPos, camFwd) < 0f) continue;

            worldPos.y += 0.1f;

            if (connections != null)
            {
                Color c = connections.Color;
                c.a = alpha;
                Color edge = PathConnectionView.Border;
                edge.a *= alpha;
                backgroundRenderer.AddSquare(worldPos, existingNodeHalfSize + 1.5f, edge);
                backgroundRenderer.AddSquare(worldPos, existingNodeHalfSize, c);
            }
            else if (!snappable)
            {
                // Fade unsnappable nodes to light gray to indicate they are not connection targets.
                Color c = new Color(0.5f, 0.5f, 0.5f, alpha * 0.3f);
                backgroundRenderer.AddSquare(worldPos, existingNodeHalfSize * 0.8f, c);
            }
            else
            {
                // Draw ordinary snappable nodes at standard size in white.
                Color c = Color.white;
                c.a = alpha;
                backgroundRenderer.AddSquare(worldPos, existingNodeHalfSize, c);
            }
        }
    }

    /// <summary>
    /// 接続候補の色と重なるのを避け、敷設中は白で示す。
    /// </summary>
    private void DrawPlacedEdges(Camera cam)
    {
        if (points.Count < 2) return;

        Color edgeColor = connections != null ? Color.white : new Color(0.3f, 0.6f, 1f);
        Vector3 camPos = cam.transform.position;
        Vector3 camFwd = cam.transform.forward;

        for (int i = 0; i < points.Count - 1; i++)
        {
            Vector3 p1 = points[i].position;
            Vector3 p2 = points[i + 1].position;

            if (Vector3.Dot(p1 - camPos, camFwd) < 0f && Vector3.Dot(p2 - camPos, camFwd) < 0f)
                continue;

            if (phase == RoadEditorPhase.Editing)
            {
                overlayRenderer.AddSolidLine(p1, p2, edgeColor, dashedLineThickness);
            }
            else
            {
                overlayRenderer.AddDashedLine(p1, p2, edgeColor, dashedLineThickness);
            }
        }
    }

    /// <summary>
    /// Draws a preview line from the last point to the mouse during Placing.
    /// Passes world coordinates directly to OverlayMeshRenderer.
    /// </summary>
    private void DrawPreviewLine(Camera cam)
    {
        Vector3 lastPos = points[points.Count - 1].position;
        Vector3 hoverPos = GetHoverPoint().position;
        Color previewColor = connections != null ? Color.white : new Color(0.3f, 0.6f, 1f, 0.5f);
        if (connections != null)
            overlayRenderer.AddDashedLine(lastPos, hoverPos, PathConnectionView.Border, dashedLineThickness + 2f);
        overlayRenderer.AddDashedLine(lastPos, hoverPos, previewColor, dashedLineThickness);
    }

    /// <summary>
    /// Draws a placement marker following the mouse during Placing.
    /// Shows grid-snapped hoverWorldPosition as a green circle
    /// to indicate where the next node will be placed.
    /// Projects the marker onto the terrain surface.
    /// </summary>
    private void DrawPlacingMarker(Camera cam)
    {
        Vector3 markerPos = hoverWorldPosition;
        bool snapped = connections != null && hoverSnapped;
        markerPos.y = Utils.GetPathSurfaceHeight(markerPos) + (snapped ? hoverSnapRelHeight : 0f);

        if (Vector3.Dot(markerPos - cam.transform.position, cam.transform.forward) < 0f)
            return;

        if (snapped) DrawSnapRing(cam, markerPos);
        else overlayRenderer.AddCircle(markerPos, pointCircleRadius * 1.2f, PlacingMarkerColor);
    }

    // 白い輪の中央は空けて、施設の端子やノードの形を残す。
    private void DrawSnapRing(Camera cam, Vector3 center)
    {
        float depth = Vector3.Dot(center - cam.transform.position, cam.transform.forward);
        if (depth <= cam.nearClipPlane) return;
        float halfHeight = cam.orthographic ? cam.orthographicSize : depth * Mathf.Tan(cam.fieldOfView * Mathf.Deg2Rad * .5f);
        float radius = 2f * halfHeight * 14f / Mathf.Max(1, cam.pixelHeight);
        Vector3 right = cam.transform.right * radius, up = cam.transform.up * radius;
        for (int pass = 0; pass < 2; pass++)
        {
            Vector3 previous = center + right;
            for (int i = 1; i <= 32; i++)
            {
                float angle = i * Mathf.PI / 16;
                Vector3 next = center + right * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                overlayRenderer.AddSolidLine(previous, next, pass == 0 ? PathConnectionView.Border : Color.white, pass == 0 ? 5f : 2.5f);
                previous = next;
            }
        }
    }

    /// <summary>
    /// Colors placement points by role:
    /// Start=green, End=red, Waypoint=blue.
    /// Projects markers onto terrain even when elevation is set.
    /// </summary>
    private void DrawPoints(Camera cam)
    {
        Vector3 camPos = cam.transform.position;
        Vector3 camFwd = cam.transform.forward;

        for (int i = 0; i < points.Count; i++)
        {
            Vector3 groundPos = points[i].position;
            groundPos.y = Utils.GetPathSurfaceHeight(groundPos);

            if (Vector3.Dot(groundPos - camPos, camFwd) < 0f) continue;

            Color c;
            switch (points[i].role)
            {
                case PathPointRole.Start:
                    c = PlacingMarkerColor;
                    break;
                case PathPointRole.End:
                    c = new Color(0.95f, 0.55f, 0.66f);
                    break;
                default:
                    c = new Color(0.54f, 0.71f, 0.98f);
                    break;
            }

            if (i == selectedPointIndex)
            {
                // Draw an outer white ring to emphasize the selected node.
                Color ringColor = new Color(1f, 1f, 1f, 0.9f);
                overlayRenderer.AddCircle(groundPos, pointCircleRadius * 1.5f, ringColor);
                c = new Color(0.2f, 1f, 0.4f);
            }

            overlayRenderer.AddCircle(groundPos, pointCircleRadius, c);
            if (connections != null && isDragging && dragTarget == DragTarget.Point && dragPointIndex == i
                && anchorDragAxis == AnchorDragAxis.XZ && lastSnapWasElevated)
                DrawSnapRing(cam, points[i].position);
        }
    }

    /// <summary>
    /// Draws square control handles, connected to anchors with dashed lines.
    /// Visible only in Editing.
    /// Each point has up to 2 handles (control_in / control_out).
    /// Projects both anchors and controls onto terrain height.
    /// </summary>
    private void DrawControlHandles(Camera cam)
    {
        if (!CanEditControls) return;

        Color outColor = new Color(0.976f, 0.886f, 0.686f); // Outgoing control (yellow)
        Color inColor = new Color(0.878f, 0.686f, 0.976f);  // Incoming control (purple)
        Vector3 camPos = cam.transform.position;
        Vector3 camFwd = cam.transform.forward;

        for (int i = 0; i < points.Count; i++)
        {
            Vector3 anchorGround = points[i].position;
            anchorGround.y = Utils.GetPathSurfaceHeight(anchorGround);

            // Outgoing control (control_out)
            if (points[i].control_out.HasValue)
            {
                Vector3 coGround = points[i].control_out.Value;
                coGround.y = Utils.GetPathSurfaceHeight(coGround);

                if (Vector3.Dot(anchorGround - camPos, camFwd) >= 0f || Vector3.Dot(coGround - camPos, camFwd) >= 0f)
                {
                    overlayRenderer.AddDashedLine(anchorGround, coGround, outColor, 1.5f);
                    overlayRenderer.AddSquare(coGround, controlHandleHalfSize, outColor);
                }
            }

            // Incoming control (control_in)
            if (points[i].control_in.HasValue)
            {
                Vector3 ciGround = points[i].control_in.Value;
                ciGround.y = Utils.GetPathSurfaceHeight(ciGround);

                if (Vector3.Dot(anchorGround - camPos, camFwd) >= 0f || Vector3.Dot(ciGround - camPos, camFwd) >= 0f)
                {
                    overlayRenderer.AddDashedLine(anchorGround, ciGround, inColor, 1.5f);
                    overlayRenderer.AddSquare(ciGround, controlHandleHalfSize, inColor);
                }
            }
        }
    }

    /// <summary>
    /// Highlights the hovered edge with a thick yellow line.
    /// Projects the highlight onto terrain height.
    /// </summary>
    private void DrawHoverHighlight(Camera cam)
    {
        if (hoveredEdgeIndex < 0 || hoveredEdgeIndex >= points.Count - 1) return;

        Vector3 p1Ground = points[hoveredEdgeIndex].position;
        p1Ground.y = Utils.GetPathSurfaceHeight(p1Ground);
        Vector3 p2Ground = points[hoveredEdgeIndex + 1].position;
        p2Ground.y = Utils.GetPathSurfaceHeight(p2Ground);

        if (Vector3.Dot(p1Ground - cam.transform.position, cam.transform.forward) < 0f
            && Vector3.Dot(p2Ground - cam.transform.position, cam.transform.forward) < 0f)
            return;

        Color highlightColor = new Color(1f, 1f, 0.3f, 0.8f);
        overlayRenderer.AddSolidLine(p1Ground, p2Ground, highlightColor, dashedLineThickness * 2.5f);
    }

    /// <summary>
    /// Converts pixel size to world size at the specified world position.
    /// </summary>
    private float GetWorldPixelScale(Camera cam, Vector3 worldPos, float pixelSize)
    {
        float distance = Vector3.Distance(cam.transform.position, worldPos);
        float tanHalfFov = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float worldPerPixel = distance * tanHalfFov / (Screen.height * 0.5f);
        return pixelSize * worldPerPixel;
    }

    /// <summary>
    /// Draws right-angle snap guides.
    /// <summary>
    /// Draws straight-extension snap guides.
    /// Shows the extension through the two reference points as a faint orange dashed line,
    /// with a green circle at the snap position.
    /// </summary>
    private void DrawStraightLineSnapGuide(Camera cam)
    {
        if (!isStraightLineSnapActive) return;

        Color guideLineColor = new Color(1f, 0.7f, 0.3f, 0.5f);
        Color markerColor = new Color(PlacingMarkerColor.r, PlacingMarkerColor.g, PlacingMarkerColor.b, 0.85f);

        // Two extension reference points (projected onto terrain height)
        Vector3 anchor = straightLineSnapAnchor;
        anchor.y = Utils.GetPathSurfaceHeight(anchor);
        Vector3 ext = straightLineSnapExtension;
        ext.y = Utils.GetPathSurfaceHeight(ext);

        // Draw the extension sufficiently long.
        Vector3 dir = new Vector3(anchor.x - ext.x, 0f, anchor.z - ext.z);
        if (dir.sqrMagnitude < 1e-6f) return;
        dir.Normalize();

        // Extend the reference segment 50m on each side.
        Vector3 guideStart = anchor - dir * 50f;
        guideStart.y = Utils.GetPathSurfaceHeight(guideStart);
        Vector3 guideEnd = anchor + dir * 50f;
        guideEnd.y = Utils.GetPathSurfaceHeight(guideEnd);

        if (Vector3.Dot(guideStart - cam.transform.position, cam.transform.forward) >= 0f
            || Vector3.Dot(guideEnd - cam.transform.position, cam.transform.forward) >= 0f)
        {
            overlayRenderer.AddDashedLine(guideStart, guideEnd, guideLineColor, 1.5f);
        }

        // Marker at the snap position
        Vector3 snappedPos = straightLineSnapSnappedPos;
        snappedPos.y = Utils.GetPathSurfaceHeight(snappedPos);
        if (Vector3.Dot(snappedPos - cam.transform.position, cam.transform.forward) >= 0f)
        {
            overlayRenderer.AddCircle(snappedPos, pointCircleRadius * 1.2f, markerColor);
        }
    }

    /// <summary>
    /// Highlights the target existing path segment with a thick yellow line,
    /// marks the predicted snap position with a green circle,
    /// and draws a dashed line from the original mouse position to the snapped position.
    /// </summary>
    private void DrawRightAngleSnapGuide(Camera cam)
    {
        if (!isRightAngleSnapActive) return;

        Color targetLineColor = new Color(1f, 0.92f, 0.016f, 0.9f); // Yellow
        Color guideLineColor = new Color(PlacingMarkerColor.r, PlacingMarkerColor.g, PlacingMarkerColor.b, 0.7f); // Green dashed line
        Color markerColor = new Color(PlacingMarkerColor.r, PlacingMarkerColor.g, PlacingMarkerColor.b, 0.85f);   // Green marker

        Vector3 origin = rightAngleSnapOrigin;
        origin.y = Utils.GetPathSurfaceHeight(origin);

        // Draw a small cross at the snap reference (convert pixel length to world space).
        if (Vector3.Dot(origin - cam.transform.position, cam.transform.forward) >= 0f)
        {
            float crossLen = GetWorldPixelScale(cam, origin, 12f);
            Vector3 right = Vector3.Cross(cam.transform.forward, Vector3.up).normalized;
            if (right.sqrMagnitude < 0.0001f) right = Vector3.Cross(cam.transform.forward, Vector3.right).normalized;
            Vector3 up = Vector3.Cross(right, cam.transform.forward).normalized;
            overlayRenderer.AddSolidLine(origin - right * crossLen, origin + right * crossLen, targetLineColor, 2f);
            overlayRenderer.AddSolidLine(origin - up * crossLen, origin + up * crossLen, targetLineColor, 2f);
        }

        // Draw a dashed line from the original mouse position to the snapped position.
        Vector3 targetPos = rightAngleSnapTarget;
        targetPos.y = Utils.GetPathSurfaceHeight(targetPos);
        Vector3 snappedPos = rightAngleSnapSnappedPos;
        snappedPos.y = Utils.GetPathSurfaceHeight(snappedPos);

        if (Vector3.Dot(targetPos - cam.transform.position, cam.transform.forward) >= 0f
            || Vector3.Dot(snappedPos - cam.transform.position, cam.transform.forward) >= 0f)
        {
            overlayRenderer.AddDashedLine(targetPos, snappedPos, guideLineColor, 1.5f);
        }

        // Show a green circle at the predicted snapped position.
        if (Vector3.Dot(snappedPos - cam.transform.position, cam.transform.forward) >= 0f)
        {
            overlayRenderer.AddCircle(snappedPos, pointCircleRadius * 1.2f, markerColor);
        }
    }
}
