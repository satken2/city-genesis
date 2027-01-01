using System;
using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Towers use actual width; main cables follow span-dependent parabolas that rest on the deck at the low point
/// of each main span and at the free ends, as the cables of a real suspension bridge come down to the roadway.
/// Towers stand at every anchor between two suspension spans (waypoints, and nodes joined to another suspension bridge),
/// and at the free ends of a chain at SIDE_SPAN_RATIO of the end span. A free end has an anchorage that receives the cable.
/// A joint tower is shared: only the bridge with the smallest path ID at the node draws it, and every bridge there sizes it
/// from the longest adjacent main span so their cables meet the same tower top.
/// Below the deck each tower column continues as a leg of the same section down to its own concrete footing, which
/// stands on the ground (the seabed over water) and rises above the ground or the water surface. The footings are
/// per leg, beside the deck, so that the truss and a lower deck pass between them at any deck height.
/// Towers, cables and anchorages are drawn once per path along the whole deck polyline (Generate), and Far LOD keeps
/// the towers (GenerateFar); the truss is a continuous part drawn per road spline (GenerateTruss).
/// </summary>
public static class SuspensionBridgeGenerator
{
    private const float SIDE_SPAN_RATIO = 0.2f;        // End-to-tower distance as a share of the end span.
    private const float TOWER_HEIGHT_PER_SPAN = 0.12f; // Tower height above the deck per metre of the adjacent main span (12m two-lane reference).
    private const float MIN_TOWER_HEIGHT = 8f;         // Keeps the lower cross beam (7/12 of the tower height) above truck height.
    private const float LEG_OFFSET = 1.2f;             // Column centre beyond the deck edge. This and the sizes below are per width scale and match the tower model.
    private const float LEG_WIDTH = 2.0f;              // Column section across the bridge.
    private const float LEG_DEPTH = 3.0f;              // Column section along the bridge.
    private const float FOOTING_WIDTH = 2.4f;          // Footing across the bridge; its inner face lies on the deck edge.
    private const float FOOTING_DEPTH = 5.0f;          // Footing along the bridge.
    private const float FOOTING_RISE = 1.5f;           // Footing top above the ground or the water surface.
    private const float ANCHORAGE_SHARE = 0.25f;       // Anchorage length as a share of the side span (deck end to tower).
    private const float ANCHORAGE_RISE = 0.25f;        // Height above the deck relative to the model's proportions: the cable enters at deck level, so the block stays low.
    private const float CABLE_RADIUS = 0.25f;
    private const float DECK_CABLE_RISE = CABLE_RADIUS; // Cable axis height above the deck where the cable rests on it.

    /// <summary>Other suspension bridges joined at the path's start (true) or end node. Provided by PathManager.</summary>
    public static Func<PathSummary, bool, List<PathSummary>> JointProvider;

    /// <summary>Whether the path is drawn as a suspension bridge (its part folder resolves a tower model).</summary>
    public static bool Handles(PathSummary path)
        => path != null && ModelManager.Instance != null
            && ModelManager.Instance.GetModel($"{PathParts.Folder(path)}/tower", true) != null;

    public static void GenerateTruss(GameObject parent, SplineComputer spline, PathSummary path, float width)
    {
        string truss = $"{PathParts.Folder(path)}/truss";
        if (PathDrawContext.ResolvePrefab(truss, null, out _) != null)
            RoadPath.CreateSplineMesh(parent, spline, truss, width, 0, RoadPartHeights.BODY_ABOVE_SPLINE,
                stretchToWidth: false, maxTileLength: 0, roadSurface: false, sectionLod: false);
    }

    /// <summary>
    /// Far LOD: towers only. The tiled far model cannot hold towers at span-dependent positions and heights,
    /// while cables and anchorages are too thin or low to read at that distance. Does nothing for paths without a tower model.
    /// </summary>
    public static void GenerateFar(GameObject parent, List<Vector3> points, PathSummary path)
    {
        if (!Handles(path)) return;
        RoadPath.GetPathMasterParams(path, out float width, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _);
        Generate(parent, points, path, width, towersOnly: true);
    }

    /// <summary>points: the drawn deck centerline (trimmed ends and the remaining waypoints).</summary>
    public static void Generate(GameObject parent, List<Vector3> points, PathSummary path, float width, bool towersOnly = false)
    {
        var prefab = PathDrawContext.ResolvePrefab($"{PathParts.Folder(path)}/tower", null, out _);
        if (prefab == null || points == null || points.Count < 2) return;
        var deck = new Deck(points);
        if (deck.Length < 8f) return;
        var filter = prefab.GetComponentInChildren<MeshFilter>();
        var renderer = prefab.GetComponentInChildren<MeshRenderer>();
        if (filter == null || renderer == null) return;

        var startJoints = Joints(path, true);
        var endJoints = Joints(path, false);
        var anchors = PlanAnchors(path);
        float[] stations = TowerStations(anchors, startJoints.Count > 0, endJoints.Count > 0);
        if (stations == null) return;
        int last = stations.Length - 1;
        float[] heights = TowerHeights(stations,
            startJoints.Count > 0 ? NeighborSpan(path, true, startJoints) : 0f,
            endJoints.Count > 0 ? NeighborSpan(path, false, endJoints) : 0f);

        // Use a 12m two-lane bridge as reference; preserve tower proportions/roadside margins on wider bridges.
        float widthScale = Mathf.Max(1f, width / 12f);
        for (int k = 0; k <= last; k++) heights[k] *= widthScale;
        // Stations are measured on the anchor plan; locate them on the (possibly trimmed) deck by plan position,
        // so waypoint towers stand at the corners.
        var distances = new float[stations.Length];
        for (int k = 0; k <= last; k++)
            distances[k] = k == 0 && startJoints.Count > 0 ? 0f
                : k == last && endJoints.Count > 0 ? deck.Length
                : deck.Project(PlanPoint(anchors, stations[k]));

        float lateral = width*.5f + LEG_OFFSET * widthScale;
        float towerEdge = Mathf.Abs(prefab.transform.InverseTransformPoint(filter.transform.TransformPoint(filter.sharedMesh.bounds.max)).x);
        Color? paint = RoadPath.PaintColorOf(path);
        // Cables and the tower legs below the deck share the tower's painted steel.
        var steel = System.Array.Find(renderer.sharedMaterials, m => m != null && m.name.StartsWith(RoadPath.PAINT_MATERIAL));
        var batch = new PathStructureMesh(parent, "SuspensionCables", new[] { RoadPath.GetOrCreatePartMaterial(steel ?? renderer.sharedMaterial, paint) });
        var footings = new PathStructureMesh(parent, "SuspensionFootings", new[] { RoadPath.GetOrCreateRoadMaterialByName("PATH_CONCRETE") });
        Vector3 DeckPoint(float d, Vector3 right, float x) => deck.Point(d) + right*x + Vector3.up*RoadPartHeights.BODY_ABOVE_SPLINE;
        // Joined paths are one bridge, whose towers all flash together.
        int bridgeId = path.path_id;
        foreach (var joined in Chain(path)) bridgeId = Mathf.Min(bridgeId, joined.path_id);
        for (int k = 0; k <= last; k++)
        {
            if (k == 0 && startJoints.Count > 0 && !OwnsJoint(path, startJoints)) continue;
            if (k == last && endJoints.Count > 0 && !OwnsJoint(path, endJoints)) continue;
            Vector3 right = deck.Right(distances[k]);
            var tower = UnityEngine.Object.Instantiate(prefab,parent.transform);
            tower.name = "SuspensionTower";
            tower.transform.position = DeckPoint(distances[k], right, 0);
            Quaternion facing = Quaternion.LookRotation(Vector3.Cross(right, Vector3.up));
            Vector3 along = facing * Vector3.forward;
            tower.transform.rotation = facing;
            tower.transform.localScale = new Vector3(1,heights[k]/12f,1);
            float summit = tower.transform.position.y + heights[k];
            foreach (var r in tower.GetComponentsInChildren<MeshRenderer>())
            {
                summit = Mathf.Max(summit, r.bounds.max.y);
                var mats = r.sharedMaterials;
                for (int i=0;i<mats.Length;i++) mats[i]=RoadPath.GetOrCreatePartMaterial(mats[i], paint);
                r.sharedMaterials=mats;
            }
            // 閃光灯は柱頭の上と、路面から塔頂までの中間の高さに置く。中間の灯りは柱に隠れないよう外側の面から離す。
            // 接続部の共用主塔は主塔を描いた側だけが点灯する。
            var flashes = new List<InstancedPartRenderer.Instance>(4);
            for (int side=-1;side<=1;side+=2)
            {
                Vector3 top=DeckPoint(distances[k], right, side*lateral);
                Vector3 lamp = new Vector3(top.x, summit + .2f, top.z);
                flashes.Add(RoadLightBatch.ObstructionFlash(tower.transform.InverseTransformPoint(lamp), bridgeId));
                Vector3 middleLamp = DeckPoint(distances[k], right, side*(towerEdge + .2f)) + Vector3.up*(heights[k]*.5f);
                flashes.Add(RoadLightBatch.ObstructionFlash(tower.transform.InverseTransformPoint(middleLamp), bridgeId));
                // The footing spans the terrain under its whole footprint: buried below the lowest corner
                // (15cm, as the anchorage is) and rising from the highest ground or water surface.
                float low=float.MaxValue, high=float.MinValue;
                for (int corner=0;corner<5;corner++)
                {
                    Vector3 p = corner==4 ? top : top + right*((corner%2*2-1)*FOOTING_WIDTH*.5f*widthScale) + along*((corner/2*2-1)*FOOTING_DEPTH*.5f*widthScale);
                    low=Mathf.Min(low,Utils.GetGroundHeight(p));
                    high=Mathf.Max(high,Utils.GetPathSurfaceHeight(p));
                }
                float footingBottom=low-.15f, footingTop=high+FOOTING_RISE*widthScale;
                footings.Box(new Vector3(top.x,(footingBottom+footingTop)*.5f,top.z),
                    new Vector3(FOOTING_WIDTH*widthScale,footingTop-footingBottom,FOOTING_DEPTH*widthScale), facing);
                if (top.y > footingTop)
                    batch.Box(new Vector3(top.x,(footingTop+top.y)*.5f,top.z),
                        new Vector3(LEG_WIDTH*widthScale,top.y-footingTop,LEG_DEPTH*widthScale), facing);
            }
            InstancedPartMember.Add(tower, flashes, road: true);
        }
        footings.Finish();
        if (towersOnly)
        {
            batch.Finish();
            return;
        }

        // Cable spans: [from, to] in deck distance, with rise above the deck as a function of the span parameter u.
        var spans = new List<(float from, float to, Func<float, float> rise)>();
        if (startJoints.Count == 0)
        {
            float inset = Anchorage(parent, deck, path, true, distances[0]);
            float h = heights[0];
            spans.Add((inset, distances[0], u => Mathf.Lerp(DECK_CABLE_RISE, h, u) - h*.12f*4*u*(1-u)));
        }
        for (int k = 0; k < last; k++)
        {
            // The sag whose parabola has its low point on the deck, also between towers of different heights.
            float a = heights[k], b = heights[k + 1];
            float root = (Mathf.Sqrt(a - DECK_CABLE_RISE) + Mathf.Sqrt(b - DECK_CABLE_RISE)) * .5f, sag = root * root;
            spans.Add((distances[k], distances[k + 1], u => Mathf.Lerp(a, b, u) - sag*4*u*(1-u)));
        }
        if (endJoints.Count == 0)
        {
            float inset = Anchorage(parent, deck, path, false, deck.Length - distances[last]);
            float h = heights[last];
            spans.Add((distances[last], deck.Length - inset, u => Mathf.Lerp(h, DECK_CABLE_RISE, u) - h*.12f*4*u*(1-u)));
        }
        for (int side=-1;side<=1;side+=2)
        {
            foreach (var span in spans)
            {
                // A cable is straight in plan between its two saddles, which face the bisector at corners.
                Vector3 rightFrom = deck.Right(span.from), rightTo = deck.Right(span.to);
                int count=Mathf.Clamp(Mathf.CeilToInt((span.to-span.from)/3f),4,256);
                Vector3 previous=default;
                for(int i=0;i<=count;i++)
                {
                    float u=(float)i/count;
                    float rise=span.rise(u);
                    Vector3 deckPoint=DeckPoint(Mathf.Lerp(span.from,span.to,u), Vector3.Lerp(rightFrom,rightTo,u), side*lateral);
                    Vector3 cable=deckPoint+Vector3.up*rise;
                    if(i>0) batch.Bar(previous,cable,CABLE_RADIUS, sides: 12);
                    if(i>0 && i<count && rise>1f) batch.Bar(deckPoint,cable,.035f);
                    previous=cable;
                }
            }
        }
        batch.Finish();
    }

    /// <summary>
    /// Anchorage at a free end (model `p{variant}/anchorage`), scaled so its length is ANCHORAGE_SHARE of the side span.
    /// Model: origin on the deck centerline at the road surface of the end, +Z toward the bridge, X at actual size.
    /// Above the origin, Y takes ANCHORAGE_RISE of the Z scale; vertices below the origin stretch to the ground like piers.
    /// The cable enters the bridge-side face (max Z) at deck level, at the tower's cable offset.
    /// Returns the distance of that face inward from the end (0 without an anchorage model).
    /// </summary>
    private static float Anchorage(GameObject parent, Deck deck, PathSummary path, bool start, float sideSpan)
    {
        var prefab = PathDrawContext.ResolvePrefab($"{PathParts.Folder(path)}/anchorage", null, out _);
        var filter = prefab != null ? prefab.GetComponentInChildren<MeshFilter>() : null;
        var renderer = prefab != null ? prefab.GetComponentInChildren<MeshRenderer>() : null;
        Mesh source = filter != null ? filter.sharedMesh : null;
        if (source == null || renderer == null || sideSpan < .01f) return 0f;
        var bounds = source.bounds;
        if (bounds.max.z < .01f || bounds.min.y >= 0f) return 0f;
        float scale = ANCHORAGE_SHARE * sideSpan / bounds.max.z;
        var vertices = source.vertices;
        var world = new Vector3[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 v = vertices[i];
            float d = start ? v.z * scale : deck.Length - v.z * scale;
            Vector3 top = deck.Point(d) + deck.Right(d) * (start ? v.x : -v.x) + Vector3.up * RoadPartHeights.BODY_ABOVE_SPLINE;
            if (v.y >= 0f)
            {
                world[i] = top + Vector3.up * (v.y * scale * ANCHORAGE_RISE);
                continue;
            }
            // Bury 15cm so the bottom does not float on terrain error (as platform foundations do).
            float ground = Mathf.Min(top.y, Utils.GetGroundHeight(top) - .15f);
            world[i] = new Vector3(top.x, Mathf.Lerp(top.y, ground, v.y / bounds.min.y), top.z);
        }
        var batch = new PathStructureMesh(parent, "SuspensionAnchorage",
            System.Array.ConvertAll(renderer.sharedMaterials, m => RoadPath.GetOrCreatePartMaterial(m, RoadPath.PaintColorOf(path))));
        batch.Append(source, world);
        batch.Finish();
        return bounds.max.z * scale;
    }

    /// <summary>Drawn deck centerline: straight spans between its points, measured by 3D length.</summary>
    private sealed class Deck
    {
        private readonly List<Vector3> points = new List<Vector3>();
        private readonly List<float> cumulative = new List<float>();

        public Deck(List<Vector3> source)
        {
            foreach (var point in source)
            {
                if (points.Count > 0 && Vector3.Distance(points[points.Count - 1], point) < .01f) continue;
                cumulative.Add(points.Count == 0 ? 0f : cumulative[cumulative.Count - 1] + Vector3.Distance(points[points.Count - 1], point));
                points.Add(point);
            }
        }

        public float Length => cumulative[cumulative.Count - 1];

        private int Span(float d)
        {
            for (int i = 0; i < points.Count - 2; i++)
                if (d <= cumulative[i + 1]) return i;
            return Mathf.Max(0, points.Count - 2);
        }

        public Vector3 Point(float d)
        {
            if (points.Count < 2) return points[0];
            int i = Span(d);
            return Vector3.Lerp(points[i], points[i + 1], (d - cumulative[i]) / (cumulative[i + 1] - cumulative[i]));
        }

        private Vector3 SpanRight(int i)
            => Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(points[i + 1] - points[i], Vector3.up)).normalized;

        /// <summary>Horizontal right of the deck. At a corner, the bisector shared by both spans (towers there stand square to it).</summary>
        public Vector3 Right(float d)
        {
            if (points.Count < 2) return Vector3.right;
            for (int i = 1; i < points.Count - 1; i++)
                if (Mathf.Abs(d - cumulative[i]) < .01f) return (SpanRight(i - 1) + SpanRight(i)).normalized;
            return SpanRight(Span(d));
        }

        /// <summary>Deck distance of the point nearest to a plan (XZ) position.</summary>
        public float Project(Vector2 plan)
        {
            float best = float.MaxValue, result = 0f;
            for (int i = 0; i < points.Count - 1; i++)
            {
                Vector2 a = new Vector2(points[i].x, points[i].z), b = new Vector2(points[i + 1].x, points[i + 1].z);
                float distance = PolylineUtils.DistanceToSegmentSq(plan, a, b);
                if (distance >= best) continue;
                best = distance;
                result = Mathf.Lerp(cumulative[i], cumulative[i + 1], PolylineUtils.ProjectOnSegment(plan, a, b));
            }
            return result;
        }
    }

    private static List<PathSummary> Joints(PathSummary path, bool start)
        => JointProvider?.Invoke(path, start) ?? new List<PathSummary>();

    /// <summary>The suspension bridges joined end to end with this path, directly or through others, including itself.</summary>
    internal static List<PathSummary> Chain(PathSummary path)
    {
        var chain = new List<PathSummary> { path };
        for (int i = 0; i < chain.Count; i++)
            foreach (bool start in new[] { true, false })
                foreach (var other in Joints(chain[i], start))
                    if (!chain.Exists(known => known.path_id == other.path_id)) chain.Add(other);
        return chain;
    }

    private static bool OwnsJoint(PathSummary path, List<PathSummary> joints)
    {
        foreach (var other in joints)
            if (other.path_id < path.path_id) return false;
        return true;
    }

    /// <summary>Plan (XZ) positions of the path's start, waypoints and end.</summary>
    private static List<Vector2> PlanAnchors(PathSummary path)
    {
        var anchors = new List<Vector2>();
        void Add(float[] p)
        {
            if (p != null && p.Length >= 2) anchors.Add(new Vector2(p[0], p[p.Length - 1]));
        }
        Add(path.GetStartPointList()?.ToArray());
        var waypoints = path.GetWaypointList();
        if (waypoints != null) foreach (var wp in waypoints) Add(wp?.position);
        Add(path.GetEndPointList()?.ToArray());
        return anchors;
    }

    /// <summary>Plan position at a plan distance from the start along the anchors.</summary>
    private static Vector2 PlanPoint(List<Vector2> anchors, float station)
    {
        for (int i = 1; i < anchors.Count; i++)
        {
            float span = Vector2.Distance(anchors[i - 1], anchors[i]);
            if (station <= span || i == anchors.Count - 1) return Vector2.Lerp(anchors[i - 1], anchors[i], span < 1e-4f ? 0f : station / span);
            station -= span;
        }
        return anchors[0];
    }

    /// <summary>
    /// Tower positions as plan (XZ) distances from the path start along its anchors. A joined end has its tower at the end;
    /// a free end at SIDE_SPAN_RATIO of the end span. Null if the anchors are degenerate.
    /// </summary>
    private static float[] TowerStations(List<Vector2> anchors, bool startJoint, bool endJoint)
    {
        if (anchors.Count < 2) return null;
        var cumulative = new float[anchors.Count];
        for (int i = 1; i < anchors.Count; i++) cumulative[i] = cumulative[i - 1] + Vector2.Distance(anchors[i - 1], anchors[i]);
        float planLength = cumulative[anchors.Count - 1];
        if (planLength < 1e-3f) return null;

        var stations = new float[anchors.Count];
        stations[0] = startJoint ? 0f : cumulative[1] * SIDE_SPAN_RATIO;
        for (int i = 1; i < anchors.Count - 1; i++) stations[i] = cumulative[i];
        int last = anchors.Count - 1;
        stations[last] = endJoint ? planLength : planLength - (planLength - cumulative[last - 1]) * SIDE_SPAN_RATIO;
        return stations;
    }

    /// <summary>Tower heights (before width scaling) from the longest adjacent main span, including neighbor spans at joints.</summary>
    private static float[] TowerHeights(float[] stations, float startNeighborSpan, float endNeighborSpan)
    {
        int last = stations.Length - 1;
        var heights = new float[stations.Length];
        for (int k = 0; k <= last; k++)
        {
            float span = Mathf.Max(k > 0 ? stations[k] - stations[k - 1] : 0f, k < last ? stations[k + 1] - stations[k] : 0f);
            if (k == 0) span = Mathf.Max(span, startNeighborSpan);
            if (k == last) span = Mathf.Max(span, endNeighborSpan);
            heights[k] = Mathf.Max(MIN_TOWER_HEIGHT, span * TOWER_HEIGHT_PER_SPAN);
        }
        return heights;
    }

    /// <summary>Longest main span of the joined bridges next to the shared tower at this path's start/end node.</summary>
    private static float NeighborSpan(PathSummary path, bool start, List<PathSummary> joints)
    {
        int node = start ? path.start_node_id : path.end_node_id;
        float longest = 0f;
        foreach (var other in joints)
        {
            bool otherStart = other.start_node_id == node;
            float[] s = TowerStations(PlanAnchors(other), otherStart || Joints(other, true).Count > 0, !otherStart || Joints(other, false).Count > 0);
            if (s == null) continue;
            longest = Mathf.Max(longest, otherStart ? s[1] - s[0] : s[s.Length - 1] - s[s.Length - 2]);
        }
        return longest;
    }
}
