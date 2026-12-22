using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;
using UnityEngine;

/// <summary>行き止まりの仕上げ。道路の内側に描く部品と、線・中央分離帯・歩道が場所を空ける距離を合わせる。</summary>
internal readonly struct RoadEnd
{
    public readonly bool Feather;
    public readonly double WalkTrim;
    public readonly float MedianInset;
    readonly float inset, limit;
    public bool Exists => limit > 0;
    public float LineInset(bool lane) => Mathf.Min(limit, inset + (lane ? 2f : .45f));

    RoadEnd(float length, float inset, bool feather = false, double walkTrim = 0)
    {
        this.inset = inset;
        limit = length * .4f;
        Feather = feather;
        WalkTrim = walkTrim;
        MedianInset = Mathf.Min(limit, inset + 2.5f);
    }

    public static RoadEnd Create(GameObject parent, SplineComputer spline, PathSummary path, bool start, bool grounded,
        float width, float sidewalk, int lanes, float median, RoadAccessPlan access)
    {
        if (!RoadMarkingRules.IsRoad(path) || path.status != Constants.STATUS_ACTIVE || path.path_id <= 0
            || PathDrawContext.RebuildPreview || path.start_node_id == path.end_node_id || LrtRoadParts.IsEmbedded(path.path_variant))
            return default;
        int node = start ? path.start_node_id : path.end_node_id;
        if (node <= 0 || RoadMarkingRules.ConnectedPaths == null
            || TrackPath.InfrastructureConnectionProvider?.Invoke(node) == true) return default;
        // 坑口・折れ線の区切り・交差点の切り口を、道路自体の端と取り違えない。
        var anchor = start ? path.GetStartPointList() : path.GetEndPointList();
        // 整数の引数は制御点番号になるため、始終端をスプライン全体の割合で指定する。
        var sample = spline.Evaluate(start ? 0d : 1d);
        if (anchor == null || anchor.Count < 3
            || Vector2.Distance(IntersectionPolygonUtil.XZ(sample.position), new Vector2(anchor[0], anchor[2])) > .05f
            || RoadMarkingRules.IsApproachEndpoint?.Invoke(path, start, sample.position) == true) return default;
        foreach (var other in RoadMarkingRules.ConnectedPaths(node))
            if (other.path_id != path.path_id && other.status == Constants.STATUS_ACTIVE
                && !InfraNetworkUtil.IsInfraPathType(other.path_type)
                && other.path_type is not (Constants.PATH_CONVEYOR or Constants.PATH_TRANSPORT or Constants.PATH_FERRY)) return default;

        float length = spline.CalculateLength();
        if (length < .1f) return default;
        bool visible = !PathDrawContext.HasDetailRange || (start ? PathDrawContext.DetailFrom <= .0001 : PathDrawContext.DetailTo >= .9999);
        bool tunnel = !grounded && PathTunnelParts.IsTunnel(path, sample.position);
        bool deck = !grounded && sample.position.y - Utils.GetGroundHeight(sample.position) > TunnelSectionUtil.GROUND_SNAP_EPSILON;
        bool motorway = path.path_type == Constants.PATH_MOTORWAY;
        if (!tunnel && !deck && !motorway && median <= 0 && lanes <= 2)
        {
            if (sidewalk <= 0) return new RoadEnd(length, 1.45f, feather: true);
            float depth = Mathf.Min(sidewalk, length * .26f);
            float radius = Mathf.Min(1.35f, (width * .5f - sidewalk) * .38f, length * .4f - depth);
            float trim = depth + radius;
            bool Blocked(List<Vector2> ranges) => ranges.Exists(r => (start ? r.x : length - r.y) < trim);
            if (radius < .25f || Blocked(access.Left) || Blocked(access.Right)) return new RoadEnd(length, .8f);
            if (visible) WrapWalk(parent, spline, path, start, width, sidewalk, radius, depth, length);
            return new RoadEnd(length, trim, walkTrim: trim / length);
        }
        if (visible && length >= 2f)
        {
            float wall = tunnel ? TunnelSectionUtil.GetClearanceHeight(path.path_variant) : 0;
            bool solid = tunnel || deck || motorway;
            float span = tunnel || deck ? width : width - 2 * sidewalk;
            Barrier(parent, sample, start, span, solid, wall);
        }
        return new RoadEnd(length, .9f);
    }

    // 内側の縁石だけを四分円で回し、外側は既存の道路幅と端の直線に合わせる。
    // 左歩道から端を横断して右歩道へつなぐと、同じ歩道部品の +X 側が常に車道を向く。
    static void WrapWalk(GameObject parent, SplineComputer spline, PathSummary path, bool start,
        float width, float walk, float radius, float depth, float length)
    {
        var points = new List<Vector3>();
        var spans = new List<Vector3>();
        // 始終端の勾配と曲率に合わせ、外縁と縁石を別々にスプライン上で測る。
        Vector3 Point(float x, float distance)
        {
            double along = Mathf.Clamp01(distance / length);
            var sample = spline.Evaluate(start ? along : 1 - along);
            Vector3 right = Vector3.Cross(Vector3.up, sample.forward).normalized * (start ? -1 : 1);
            Vector3 position = sample.position + right * x + Vector3.up * RoadPartHeights.SIDEWALK_ABOVE_SPLINE;
            return parent.transform.InverseTransformPoint(position);
        }
        float half = width * .5f;
        float trim = radius + depth;
        for (int side = -1; side <= 1; side += 2)
        for (int i = 0; i <= 12; i++)
        {
            float t = (side < 0 ? i : 12 - i) / 12f;
            float angle = t * Mathf.PI * .5f;
            Vector3 curb = Point(side * (half - walk - radius * (1 - Mathf.Cos(angle))), trim - radius * Mathf.Sin(angle));
            Vector3 edge = Point(side * (half - (walk + radius) * Mathf.Max(0, 2 * t - 1)), trim * Mathf.Max(0, 1 - 2 * t));
            points.Add((edge + curb) * .5f);
            spans.Add(curb - edge);
        }
        var connector = new SidewalkConnectorSpec(points, null, PathParts.Folder(path), path.path_type)
            { CrossSections = spans };
        RoadPath.CreateSidewalkConnectorObject(parent.transform, connector, start ? 0 : 1);
    }

    static void Barrier(GameObject parent, SplineSample sample, bool start, float span, bool solid, float wall)
    {
        if (span < 1) return;
        Vector3 forward = Vector3.ProjectOnPlane(sample.forward, Vector3.up).normalized * (start ? -1 : 1);
        var rotation = Quaternion.LookRotation(forward);
        Vector3 origin = sample.position + Vector3.up * RoadPartHeights.BODY_ABOVE_SPLINE;
        Vector3 At(float x, float y, float depth) => origin + rotation * new Vector3(x, y, -depth);
        var concrete = RoadPath.GetOrCreateRoadMaterialByName("PATH_CONCRETE");
        var pale = RoadPath.MarkingColor("RoadEndWhite", new Color(.94f, .92f, .82f));
        var amber = RoadPath.MarkingColor("RoadEndAmber", new Color(1f, .43f, .055f));
        var mesh = new PathStructureMesh(parent, "RoadEndBarrier", new[] { concrete, pale, amber });
        if (wall > 0)
            mesh.Box(At(0, wall * .5f, .18f), new Vector3(span, wall, .35f), rotation);
        else if (solid)
        {
            mesh.Box(At(0, .12f, .32f), new Vector3(span, .38f, .62f), rotation);
            mesh.Box(At(0, .57f, .27f), new Vector3(span, .62f, .38f), rotation);
        }
        int count = Mathf.Max(1, Mathf.RoundToInt(span / 2.6f));
        float step = span / count;
        for (int i = 0; i < count; i++)
        {
            float x = (i + .5f) * step - span * .5f;
            float w = step * .46f;
            if (!solid)
            {
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    float post = x + sign * w * .74f;
                    mesh.Box(At(post, .42f, .32f), new Vector3(.12f, .92f, .12f), rotation);
                    mesh.Box(At(post, .07f, .34f), new Vector3(.28f, .18f, .58f), rotation);
                }
            }
            mesh.Box(At(x, .68f, .5f), new Vector3(w * 2, .27f, solid ? .10f : .26f), rotation, 1);
            float front = solid ? .554f : .634f;
            for (float a = x - w + .05f; a < x + w - .34f; a += .44f)
                mesh.Quad(At(a,.55f,front), At(a+.14f,.81f,front), At(a+.34f,.81f,front), At(a+.2f,.55f,front), 2);
            if (wall <= 0)
            {
                mesh.Box(At(x, .91f, .46f), new Vector3(.1f, .27f, .08f), rotation, 1);
                mesh.Box(At(x, 1, .51f), new Vector3(.13f, .1f, .04f), rotation, 2);
            }
        }
        mesh.Finish();
    }
}
