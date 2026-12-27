using System.Collections.Generic;
using UnityEngine;

public partial class RoadPlanManager
{
    // Depth-tested renderer for the runway's translucent obstacle limitation surface and local terrain violation preview.
    // Separate from overlayRenderer (alwaysOnTop=true) so mountains and buildings visibly protrude through the sloped surface.
    private OverlayMeshRenderer airspaceRenderer;
    private bool hasAirspaceCache;
    private Vector3 cachedAirspaceStart;
    private Vector3 cachedAirspaceEnd;
    private bool cachedAirspaceLocalTerrain;
    private List<Vector3> cachedAirspaceProfileRef;

    private static readonly Color AirspaceLowColor = new Color(0.20f, 0.78f, 1.0f, 0.05f);
    private static readonly Color AirspaceHighColor = new Color(0.20f, 0.78f, 1.0f, 0.22f);
    private static readonly Color AirspaceEdgeColor = new Color(0.35f, 0.88f, 1.0f, 0.55f);
    private static readonly Color AirspaceMidColor = new Color(0.35f, 0.88f, 1.0f, 0.30f);
    private const int HorizontalSegments = 192;
    private const float AirspaceTolerance = 0.05f;
    private const float AirspaceEdgeWidth = 6f;
    private const float AirspaceMidWidth = 4f;
    private const float AirspaceLineLift = 0.25f;

    /// <summary>
    /// Terrain clearance checks use only the approach and transitional surfaces with the terrain strip width.
    /// The horizontal surface and wider building landing strip apply only to buildings.
    /// </summary>
    private static float RunwayAirspaceOffset(float along, float lateral, float length, float stripHalf)
    {
        float beyond = Mathf.Max(0f, Mathf.Max(-along, along - length));
        float approach = beyond * (Constants.RUNWAY_AIRSPACE_HEIGHT_M / Constants.RUNWAY_AIRSPACE_APPROACH_LENGTH_M);
        float half = stripHalf + beyond * Constants.RUNWAY_AIRSPACE_APPROACH_SPREAD;
        float transitional = Mathf.Max(0f, Mathf.Abs(lateral) - half)
            * (Constants.RUNWAY_AIRSPACE_HEIGHT_M / Constants.RUNWAY_AIRSPACE_SIDE_M);
        return approach + transitional;
    }

    private void UpdateAirspaceOverlay(Camera cam)
    {
        if (PathType != Constants.PATH_RUNWAY || IsGridBuild || !TryGetRunwayEndpoints(out Vector3 start, out Vector3 end))
        {
            ClearAirspaceOverlay();
            return;
        }

        float dx = end.x - start.x, dz = end.z - start.z;
        float length = Mathf.Sqrt(dx * dx + dz * dz);
        if (length < 1f)
        {
            ClearAirspaceOverlay();
            return;
        }

        // 進入表面は離着陸の軸から、造成済みとみなす範囲は敷地の中心から測る。
        float axisRight = RunwayLayout.Axis(PathSubtype);
        Vector3 shift = new Vector3(dz, 0f, -dx) * (axisRight / length);
        start += shift;
        end += shift;

        // Use local terrain red patches while placing/dragging or waiting for backend validation.
        // Once authoritative validation arrives, HighlightManager draws the backend's 10m-precision terrain cells instead.
        bool useLocalTerrain = phase == RoadEditorPhase.Placing || isDragging || authoritativeAlignments == null;
        var profiles = (!isDragging && phase == RoadEditorPhase.Editing) ? earthworkPreview?.PathProfiles : null;
        var profile = (profiles != null && profiles.Count > 0 && profiles[0].Count >= 2) ? profiles[0] : null;

        if (hasAirspaceCache
            && (cachedAirspaceStart - start).sqrMagnitude < 0.0001f
            && (cachedAirspaceEnd - end).sqrMagnitude < 0.0001f
            && cachedAirspaceLocalTerrain == useLocalTerrain
            && ReferenceEquals(cachedAirspaceProfileRef, profile))
        {
            return;
        }

        hasAirspaceCache = true;
        cachedAirspaceStart = start;
        cachedAirspaceEnd = end;
        cachedAirspaceLocalTerrain = useLocalTerrain;
        cachedAirspaceProfileRef = profile;

        if (airspaceRenderer == null)
        {
            airspaceRenderer = OverlayMeshRenderer.Create("RunwayAirspaceOverlay", alwaysOnTop: false);
            if (airspaceRenderer.Material != null)
                airspaceRenderer.Material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 8;
        }

        float ux = dx / length, uz = dz / length;
        float startY = profile != null ? profile[0].y : start.y;
        float endY = profile != null ? profile[profile.Count - 1].y : end.y;

        float Station(Vector3 p) => (p.x - start.x) * ux + (p.z - start.z) * uz;

        float EvalElev(float along)
        {
            float clamped = Mathf.Clamp(along, 0f, length);
            if (profile == null) return Mathf.Lerp(startY, endY, clamped / length);
            // 設計縦断の点の間隔は一定とは限らない。離着陸軸へ射影して中点の標高も同じ縦断から取る。
            int lo = 0, hi = profile.Count - 1;
            while (hi - lo > 1)
            {
                int midIndex = (lo + hi) / 2;
                if (Station(profile[midIndex]) <= clamped) lo = midIndex;
                else hi = midIndex;
            }
            float t = Mathf.InverseLerp(Station(profile[lo]), Station(profile[hi]), clamped);
            return Mathf.Lerp(profile[lo].y, profile[hi].y, t);
        }

        Vector3 World(float along, float lateral, float y) =>
            new Vector3(start.x + along * ux - lateral * uz, y, start.z + along * uz + lateral * ux);

        float height = Constants.RUNWAY_AIRSPACE_HEIGHT_M;
        float strip = Constants.RUNWAY_AIRSPACE_STRIP_HALF_M;
        float approach = Constants.RUNWAY_AIRSPACE_APPROACH_LENGTH_M;
        float sideSpan = Constants.RUNWAY_AIRSPACE_SIDE_M;
        float side = strip + sideSpan;
        float tip = strip + approach * Constants.RUNWAY_AIRSPACE_APPROACH_SPREAD;

        var surfaceVerts = new List<Vector3>(36 + HorizontalSegments * 3);
        var surfaceColors = new List<Color>(surfaceVerts.Capacity);

        void AddTri(Vector3 v0, Color c0, Vector3 v1, Color c1, Vector3 v2, Color c2)
        {
            surfaceVerts.Add(v0); surfaceColors.Add(c0);
            surfaceVerts.Add(v1); surfaceColors.Add(c1);
            surfaceVerts.Add(v2); surfaceColors.Add(c2);
        }

        void AddQuad(Vector3 v0, Color c0, Vector3 v1, Color c1, Vector3 v2, Color c2, Vector3 v3, Color c3)
        {
            AddTri(v0, c0, v1, c1, v2, c2);
            AddTri(v0, c0, v2, c2, v3, c3);
        }

        // Start approach trapezoid and adjacent transitional triangles (along <= 0)
        Vector3 s0L = World(0f, strip, startY);
        Vector3 s0R = World(0f, -strip, startY);
        Vector3 sL = World(0f, side, startY + height);
        Vector3 sR = World(0f, -side, startY + height);
        Vector3 sTipL = World(-approach, tip, startY + height);
        Vector3 sTipR = World(-approach, -tip, startY + height);
        AddQuad(s0R, AirspaceLowColor, s0L, AirspaceLowColor, sTipL, AirspaceHighColor, sTipR, AirspaceHighColor);
        AddTri(s0L, AirspaceLowColor, sL, AirspaceHighColor, sTipL, AirspaceHighColor);
        AddTri(s0R, AirspaceLowColor, sTipR, AirspaceHighColor, sR, AirspaceHighColor);

        // End approach trapezoid and adjacent transitional triangles (along >= length)
        Vector3 e0L = World(length, strip, endY);
        Vector3 e0R = World(length, -strip, endY);
        Vector3 eL = World(length, side, endY + height);
        Vector3 eR = World(length, -side, endY + height);
        Vector3 eTipL = World(length + approach, tip, endY + height);
        Vector3 eTipR = World(length + approach, -tip, endY + height);
        AddQuad(e0L, AirspaceLowColor, e0R, AirspaceLowColor, eTipR, AirspaceHighColor, eTipL, AirspaceHighColor);
        AddTri(e0L, AirspaceLowColor, eTipL, AirspaceHighColor, eL, AirspaceHighColor);
        AddTri(e0R, AirspaceLowColor, eR, AirspaceHighColor, eTipR, AirspaceHighColor);

        // Lateral transitional surfaces beside the landing strip (0 <= along <= length)
        AddQuad(s0L, AirspaceLowColor, e0L, AirspaceLowColor, eL, AirspaceHighColor, sL, AirspaceHighColor);
        AddQuad(s0R, AirspaceLowColor, sR, AirspaceHighColor, eR, AirspaceHighColor, e0R, AirspaceLowColor);

        // World-space border & slope lines so the 3D surface stays legible without per-frame camera rebuilds.
        var lineVerts = new List<Vector3>(168 + HorizontalSegments * 6);
        var lineColors = new List<Color>(lineVerts.Capacity);

        void AddRibbon(Vector3 a, Vector3 b, float width, Color color)
        {
            Vector3 dir = b - a;
            if (dir.sqrMagnitude < 0.0001f) return;
            dir.Normalize();
            Vector3 perp = Vector3.Cross(Vector3.up, dir);
            if (perp.sqrMagnitude < 0.0001f) perp = Vector3.Cross(Vector3.right, dir);
            perp = perp.normalized * (width * 0.5f);
            Vector3 lift = Vector3.up * AirspaceLineLift;
            Vector3 a0 = a - perp + lift, a1 = a + perp + lift;
            Vector3 b0 = b - perp + lift, b1 = b + perp + lift;
            lineVerts.Add(a0); lineColors.Add(color);
            lineVerts.Add(a1); lineColors.Add(color);
            lineVerts.Add(b1); lineColors.Add(color);
            lineVerts.Add(a0); lineColors.Add(color);
            lineVerts.Add(b1); lineColors.Add(color);
            lineVerts.Add(b0); lineColors.Add(color);
        }

        // Buildings obey the lowest overlapping surface; draw the horizontal disk lightly so the sloped surfaces beneath remain readable.
        float midpoint = length * 0.5f;
        Vector3 center = World(midpoint, 0f, EvalElev(midpoint) + Constants.RUNWAY_AIRSPACE_HORIZONTAL_HEIGHT_M);
        float radius = Constants.RUNWAY_AIRSPACE_HORIZONTAL_RADIUS_M;
        Vector3 previous = center + Vector3.right * radius;
        for (int i = 1; i <= HorizontalSegments; i++)
        {
            float angle = i * (2f * Mathf.PI / HorizontalSegments);
            Vector3 next = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
            AddTri(center, AirspaceLowColor, next, AirspaceLowColor, previous, AirspaceLowColor);
            AddRibbon(previous, next, AirspaceEdgeWidth, AirspaceEdgeColor);
            previous = next;
        }

        // Outer octagon at +RUNWAY_AIRSPACE_HEIGHT_M
        var outer = new[] { sTipL, sL, eL, eTipL, eTipR, eR, sR, sTipR };
        for (int i = 0; i < outer.Length; i++)
            AddRibbon(outer[i], outer[(i + 1) % outer.Length], AirspaceEdgeWidth, AirspaceEdgeColor);

        // Landing strip outline and approach / transitional ridge lines
        AddRibbon(s0L, e0L, AirspaceMidWidth, AirspaceMidColor);
        AddRibbon(s0R, e0R, AirspaceMidWidth, AirspaceMidColor);
        AddRibbon(s0L, s0R, AirspaceMidWidth, AirspaceMidColor);
        AddRibbon(e0L, e0R, AirspaceMidWidth, AirspaceMidColor);
        AddRibbon(s0L, sTipL, AirspaceMidWidth, AirspaceEdgeColor);
        AddRibbon(s0R, sTipR, AirspaceMidWidth, AirspaceEdgeColor);
        AddRibbon(s0L, sL, AirspaceMidWidth, AirspaceMidColor);
        AddRibbon(s0R, sR, AirspaceMidWidth, AirspaceMidColor);
        AddRibbon(e0L, eTipL, AirspaceMidWidth, AirspaceEdgeColor);
        AddRibbon(e0R, eTipR, AirspaceMidWidth, AirspaceEdgeColor);
        AddRibbon(e0L, eL, AirspaceMidWidth, AirspaceMidColor);
        AddRibbon(e0R, eR, AirspaceMidWidth, AirspaceMidColor);

        // Mid-elevation contour at +50% height
        float midH = height * 0.5f, midApp = approach * 0.5f, midSide = strip + sideSpan * 0.5f;
        float midTip = strip + midApp * Constants.RUNWAY_AIRSPACE_APPROACH_SPREAD;
        var mid = new[]
        {
            World(-midApp, midTip, startY + midH),
            World(0f, midSide, startY + midH),
            World(length, midSide, endY + midH),
            World(length + midApp, midTip, endY + midH),
            World(length + midApp, -midTip, endY + midH),
            World(length, -midSide, endY + midH),
            World(0f, -midSide, startY + midH),
            World(-midApp, -midTip, startY + midH),
        };
        for (int i = 0; i < mid.Length; i++)
            AddRibbon(mid[i], mid[(i + 1) % mid.Length], AirspaceMidWidth, AirspaceMidColor);

        List<Vector3> terrainVerts = null;
        if (useLocalTerrain)
        {
            terrainVerts = new List<Vector3>();
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            foreach (var v in outer)
            {
                if (v.x < minX) minX = v.x;
                if (v.x > maxX) maxX = v.x;
                if (v.z < minZ) minZ = v.z;
                if (v.z > maxZ) maxZ = v.z;
            }
            float cell = Constants.RUNWAY_AIRSPACE_TERRAIN_CELL_M;
            float halfWidth = pathManager != null ? pathManager.GetRoadWidth(PathSubtype) * 0.5f : 30f;
            int ix0 = Mathf.FloorToInt(minX / cell);
            int ix1 = Mathf.FloorToInt(maxX / cell);
            int iz0 = Mathf.FloorToInt(minZ / cell);
            int iz1 = Mathf.FloorToInt(maxZ / cell);
            for (int iz = iz0; iz <= iz1; iz++)
            {
                float cz = (iz + 0.5f) * cell;
                for (int ix = ix0; ix <= ix1; ix++)
                {
                    float cx = (ix + 0.5f) * cell;
                    float px = cx - start.x, pz = cz - start.z;
                    float along = px * ux + pz * uz;
                    float lateral = pz * ux - px * uz;
                    if (along >= 0f && along <= length && Mathf.Abs(lateral - axisRight) <= halfWidth) continue;
                    float offset = RunwayAirspaceOffset(along, lateral, length, Constants.RUNWAY_AIRSPACE_TERRAIN_STRIP_HALF_M);
                    if (offset >= height) continue;
                    if (!Utils.IsWithinCityMap(cx, cz)) continue;
                    float ceiling = EvalElev(along) + offset;
                    float ground = Utils.GetGroundHeight(new Vector3(cx, 0f, cz));
                    if (ground > ceiling + AirspaceTolerance)
                    {
                        OccupancyVolumeUtil.AddTerrainCell(terrainVerts, cx, cz, cell);
                    }
                }
            }
        }

        airspaceRenderer.BeginFrame();
        airspaceRenderer.AddPreTriangulated(surfaceVerts, surfaceColors);
        airspaceRenderer.AddPreTriangulated(lineVerts, lineColors);
        if (terrainVerts != null && terrainVerts.Count > 0)
            airspaceRenderer.AddPreTriangulated(terrainVerts, OccupancyVolumeUtil.AirspaceTerrainColor);
        airspaceRenderer.EndFrame(cam);
        airspaceRenderer.gameObject.SetActive(true);
    }

    private bool TryGetRunwayEndpoints(out Vector3 start, out Vector3 end)
    {
        start = default;
        end = default;
        if (phase == RoadEditorPhase.Placing)
        {
            if (points.Count < 1) return false;
            start = points[0].position + Vector3.up * points[0].embankmentHeight;
            var hover = GetHoverPoint();
            end = hover.position + Vector3.up * hover.embankmentHeight;
            return true;
        }
        if (phase == RoadEditorPhase.Editing && points.Count >= 2)
        {
            start = points[0].position + Vector3.up * points[0].embankmentHeight;
            var last = points[points.Count - 1];
            end = last.position + Vector3.up * last.embankmentHeight;
            return true;
        }
        return false;
    }

    private void InvalidateAirspaceCache()
    {
        hasAirspaceCache = false;
        cachedAirspaceProfileRef = null;
    }

    private void ClearAirspaceOverlay()
    {
        InvalidateAirspaceCache();
        if (airspaceRenderer != null)
        {
            airspaceRenderer.ClearMesh();
            airspaceRenderer.gameObject.SetActive(false);
        }
    }
}
