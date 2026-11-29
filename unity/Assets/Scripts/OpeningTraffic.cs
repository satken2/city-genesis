using System;
using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>保存された道の中心線を使い、最終場面だけの交通を動かす。</summary>
internal sealed class OpeningTraffic
{
    private sealed class Street
    {
        public VehiclePolyline line;
        public int start, end;
        public float lane, sidewalk, pavement;
    }

    private sealed class Traveler
    {
        public Street street;
        public Transform model;
        public bool forward;
        public float s, speed, walked;
        public int variant;
    }

    private readonly List<Traveler> travelers = new();
    private readonly Dictionary<int, List<Street>> junctions = new();
    private readonly Transform[] train = new Transform[4];
    private VehiclePolyline railway;
    private float trainPosition, carLength;
    public Bounds Bounds { get; private set; }

    public IEnumerator Prepare(Transform parent, Camera camera, PathManager paths, PathSummary[] records,
        int[] trainRoute)
    {
        var focus = camera.transform.position;
        Bounds = new Bounds(focus, new Vector3(1200f, 600f, 1200f));
        var random = new System.Random(156);
        var streets = new List<Street>();
        var rails = new Dictionary<int, PathSummary>();
        foreach (var path in records)
        {
            yield return RenderWorkScheduler.Continue;
            if (path.path_type != Constants.PATH_STREET) { rails[path.path_id] = path; continue; }
            if (!paths.TryGetPathPolyline(path.path_id, out var points, false) || points.Count < 2) continue;
            var line = new VehiclePolyline(points);
            if (line.Length < 5) continue;
            line.Sample(line.Project(focus), true, out var closest, out _);
            if (Vector3.Distance(closest, focus) > 425f) continue;
            RoadPath.GetPathMasterParams(path, out float width, out float sidewalk, out float side, out _, out int lanes,
                out _, out float divider, out _, out _, out _, out _);
            var layout = new RoadLaneLayout(width, sidewalk, side, divider, lanes, path.travel_direction);
            PedestrianManager.ResolveBand(path.path_type, path.path_variant, width, sidewalk, .3f, 1f,
                out float inner, out float outer, out float surface, out _);
            var street = new Street { line = line, start = path.start_node_id, end = path.end_node_id,
                lane = layout.VehicleCenter(0, Constants.TRAFFIC_HAND_LEFT, path.path_type),
                sidewalk = (inner + outer) * .5f, pavement = surface };
            streets.Add(street);
            Connect(street.start, street);
            Connect(street.end, street);
        }

        foreach (var street in streets)
        {
            for (int kind = 0; kind < 2; kind++)
            {
                bool walking = kind == 1;
                float spacing = walking ? 9f : 23f;
                for (float s = (float)random.NextDouble() * spacing; s < street.line.Length; s += spacing)
                {
                    bool forward = random.Next(2) == 0;
                    street.line.Sample(s, forward, out var at, out _);
                    var viewport = camera.WorldToViewportPoint(at);
                    if (viewport.z < 0 || viewport.x < -.3f || viewport.x > 1.3f || Vector3.Distance(at, focus) > 350f) continue;
                    int seed = random.Next();
                    Transform body = null;
                    if (!walking)
                    {
                        int type = seed % 7 == 0 ? Constants.VEHICLE_COMMERCIAL : Constants.VEHICLE_STANDARD;
                        var car = VehicleModelResolver.CreateInstance(type, VehicleModelResolver.PickVariantId(type, seed), parent);
                        car.SetActive(true);
                        body = car.transform;
                    }
                    yield return RenderWorkScheduler.Continue;
                    travelers.Add(new Traveler { street = street, s = s, forward = forward, model = body,
                        speed = walking ? 1.2f + (float)random.NextDouble() * .4f : 6.5f,
                        variant = seed % 32, walked = s });
                }
            }
        }

        var track = new List<Vector3>();
        foreach (int signedId in trainRoute)
        {
            int id = Math.Abs(signedId);
            if (!rails.TryGetValue(id, out var path) || !paths.TryGetPathPolyline(id, out var points, false) || points.Count < 2) yield break;
            var ordered = new List<Vector3>(points);
            if (signedId < 0) ordered.Reverse();
            TrackPath.GetTrackMasterParams(path, out float width, out int lanes, out _, out _, out _, out _, out _, out _);
            float offset = -Mathf.Abs(TrackPath.GetTrackCenterOffset(width, lanes, 0, TrackPath.GetTrackCenterWidth(path)));
            for (int i = 0; i < ordered.Count; i++)
            {
                var right = Vector3.Cross(Vector3.up, PolylineUtils.SmoothedDirection(ordered, i)).normalized;
                var position = ordered[i] + right * offset + Vector3.up * (RoadPartHeights.TRACK_ABOVE_SPLINE + .2f);
                if (track.Count == 0 || Vector3.Distance(position, track[track.Count - 1]) > .02f) track.Add(position);
            }
        }
        railway = new VehiclePolyline(track);
        // 編成の先頭を画面左端のすぐ外に置く。画面比率が変わっても出発から登場まで間が空かない。
        for (float s = 0; s < railway.Length; s += 2f)
        {
            railway.Sample(s, true, out var point, out _);
            var screen = camera.WorldToViewportPoint(point);
            if (screen.z > 0 && screen.x >= -.04f) { trainPosition = s; break; }
        }
        int trainType = Constants.VEHICLE_PASSANGER_TRAIN;
        carLength = VehicleModelResolver.GetVehicleLength(trainType);
        for (int i = 0; i < train.Length; i++)
        {
            var car = VehicleModelResolver.CreateTransitCar(trainType, i == 0 || i == train.Length - 1 ? "0" : "middle", parent);
            VehicleModelResolver.FitTransitLength(car, carLength);
            train[i] = car.transform;
        }
        Move(0);
    }

    private void Connect(int node, Street street)
    {
        if (!junctions.TryGetValue(node, out var connected)) junctions.Add(node, connected = new List<Street>());
        connected.Add(street);
    }

    private void ContinueAtJunction(Traveler t)
    {
        var current = t.street;
        int node = t.forward ? current.end : current.start;
        current.line.Sample(t.s, t.forward, out _, out var heading);
        float extra = t.forward ? t.s - current.line.Length : -t.s;
        Street next = current;
        float best = -2f;
        foreach (var candidate in junctions[node])
        {
            if (candidate == current) continue;
            bool forward = candidate.start == node;
            candidate.line.Sample(forward ? 0 : candidate.line.Length, forward, out _, out var tangent);
            float score = Vector3.Dot(heading, tangent);
            if (score > best) { best = score; next = candidate; }
        }
        t.street = next;
        t.forward = next.start == node;
        t.s = t.forward ? extra : next.line.Length - extra;
    }

    public void Move(float dt)
    {
        // 生成で長くかかったフレームの経過分を足すと、列車が登場前に画面を横切ってしまう。
        dt = Mathf.Min(dt, .1f);
        foreach (var t in travelers)
        {
            float step = t.speed * dt;
            t.s += t.forward ? step : -step;
            t.walked += step;
            if (t.s < 0 || t.s > t.street.line.Length) ContinueAtJunction(t);
            if (t.model == null) continue;
            t.street.line.SampleOffsetPose(t.s, t.forward, t.street.lane, 4.5f, out var at, out var direction);
            t.model.SetPositionAndRotation(at + Vector3.up * RoadPartHeights.BODY_ABOVE_SPLINE, Quaternion.LookRotation(direction));
        }
        if (railway == null) return;
        trainPosition += dt * 24f;
        for (int i = 0; i < train.Length; i++)
        {
            var car = train[i];
            float distance = trainPosition - i * (carLength + .5f);
            bool present = distance >= 0 && distance <= railway.Length;
            if (car.gameObject.activeSelf != present) car.gameObject.SetActive(present);
            if (!present) continue;
            railway.SampleOffsetPose(distance, true, 0f, carLength, out var at, out var direction);
            car.SetPositionAndRotation(at, Quaternion.LookRotation(i == train.Length - 1 ? -direction : direction));
        }
    }

    public void DrawPedestrians(Action<Vector3, Vector3, int, float, bool, float> draw)
    {
        foreach (var t in travelers)
        {
            if (t.model != null) continue;
            t.street.line.SampleOffset(t.s, t.forward, t.street.sidewalk, out var at, out var heading);
            draw(at + Vector3.up * t.street.pavement, heading, t.variant, t.walked, true, 1f);
        }
    }
}
