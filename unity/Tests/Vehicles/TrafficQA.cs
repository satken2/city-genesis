using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

/// <summary>How ordinary cars share the road, on small networks injected into the real managers.</summary>
public static partial class VehicleQA
{
    const float Step = 1f / 30f;

    sealed class TrafficFixture : IDisposable
    {
        public readonly Component Paths, Manager;
        public readonly IDictionary Roads, Motion;
        public readonly IList Active;
        readonly List<GameObject> objects = new List<GameObject>();
        readonly Type roadType;
        readonly int street, active;
        readonly Transform view;
        Component parked;

        public TrafficFixture()
        {
            var master = Add("TrafficMaster", "MasterDataStore");
            game.GetType("MasterDataStore").GetField("<Instance>k__BackingField", Flags).SetValue(null, master);
            ((IDictionary)Get(master, "pathMasterById"))[0] = New("PathMasterItem");
            StandardCityValues(master);
            Paths = Add("TrafficPaths", "PathManager");
            Manager = Add("TrafficVehicles", "VehicleManager");
            Set(Manager, "pathManager", Paths);
            Set(Manager, "renderRadius", 2000f);
            var city = Add("TrafficCity", "CityDataCache");
            game.GetType("CityDataCache").GetField("<Instance>k__BackingField", Flags).SetValue(null, city);
            Motion = (IDictionary)Get(city, "motion");
            Roads = (IDictionary)Get(Manager, "roads");
            Active = (IList)Get(Manager, "active");
            roadType = Manager.GetType().GetNestedType("Road", BindingFlags.NonPublic);
            street = (int)game.GetType("Constants").GetField("PATH_STREET").GetRawConstantValue();
            active = (int)game.GetType("Constants").GetField("STATUS_ACTIVE").GetRawConstantValue();
            var camera = new GameObject("TrafficCamera") { tag = "MainCamera" };
            camera.AddComponent<Camera>();
            view = camera.transform;
            objects.Add(camera);
            Look(new Vector3(0, 40, 0));
        }

        Component Add(string name, string type)
        {
            var go = new GameObject(name);
            objects.Add(go);
            return go.AddComponent(game.GetType(type));
        }

        public void Own(GameObject body) => objects.Add(body);
        public void Look(Vector3 eye) => view.position = eye;

        /// <summary>Vehicles standing along a road as (side, from, to, distance from the centreline to the side facing traffic).</summary>
        public void Park(int path, params (int side, float from, float to, float inner)[] standing)
        {
            var type = game.GetType("ParkedVehicleManager");
            if (parked == null)
            {
                parked = Add("TrafficParking", "ParkedVehicleManager");
                type.GetField("instance", Flags).SetValue(null, parked);
            }
            var item = game.GetType("CurbsideObstacles+Standing");
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(item));
            foreach (var s in standing) list.Add(Activator.CreateInstance(item, s.side, s.from, s.to, s.inner));
            var lanes = Get(Roads[path], "lanes");
            var road = Activator.CreateInstance(type.GetNestedType("Road", BindingFlags.NonPublic));
            Set(road, "obstacles", New("CurbsideObstacles", list, Property(lanes, "Curb"), 0f));
            ((IDictionary)Get(parked, "roads"))[path] = road;
        }

        /// <summary>Four straight arms meeting at node 1: 1 from the west, 2 to the east, 3 from the south, 4 to the north.</summary>
        public void Crossroads(float mainWidth = 12f, float minorWidth = 12f)
        {
            Vector3 centre = Vector3.zero;
            AddRoad(1, 11, 1, new Vector3(-120, 0, 0), centre, mainWidth); AddRoad(2, 1, 12, centre, new Vector3(120, 0, 0), mainWidth);
            float walk = minorWidth < 8 ? 0 : 2;
            AddRoad(3, 13, 1, new Vector3(0, 0, -120), centre, minorWidth, walk); AddRoad(4, 1, 14, centre, new Vector3(0, 0, 120), minorWidth, walk);
        }

        /// <summary>Send a car onto a given road at the end of its current one.</summary>
        public object Plan(object car, int path, bool forward = true)
        {
            var next = Activator.CreateInstance(Manager.GetType().GetNestedType("NextRoad", BindingFlags.NonPublic));
            Set(next, "road", Roads[path]); Set(next, "forward", forward);
            Set(car, "next", next);
            return car;
        }

        /// <summary>A street from node a to node b whose drawn line ends trim metres before each node.</summary>
        public object AddRoad(int id, int a, int b, Vector3 pa, Vector3 pb, float width = 12f, float sidewalk = 2f, float side = .5f,
            int lanes = 2, int direction = 0, float trim = 8f, float free = 11f, float delay = 1.2f, float traffic = 100f)
        {
            var data = New("GeneratedModels.PathSummary");
            Set(data, "path_id", id); Set(data, "start_node_id", a); Set(data, "end_node_id", b);
            Set(data, "width", width); Set(data, "travel_direction", direction);
            Set(data, "status", active); Set(data, "path_type", street);
            Set(data, "start_point", new List<object> { pa.x, pa.y, pa.z }); Set(data, "end_point", new List<object> { pb.x, pb.y, pb.z });
            Set(data, "path_traffic", new Dictionary<string, float> { { "10", traffic }, { "11", traffic }, { "13", traffic } });
            Call(Paths, "SavePathToCache", data);
            Vector3 along = (pb - pa).normalized * trim;
            var line = Line(pa + along, pb - along);
            float length = Property(line, "Length");
            var road = Activator.CreateInstance(roadType);
            Set(road, "data", data); Set(road, "line", line); Set(road, "halfWidth", width * .5f); Set(road, "insideLength", length);
            Set(road, "lanes", New("RoadLaneLayout", width, sidewalk, side, 0f, lanes, direction));
            Set(road, "intervals", new List<Vector2> { new Vector2(0, length) });
            Roads[id] = road;
            var timing = New("RoadMotionData");
            Set(timing, "path_id", id); Set(timing, "length_m", length);
            Set(timing, "free_seconds", length / free); Set(timing, "total_seconds", length / free * delay);
            Motion[id] = timing;
            return road;
        }

        public object AddCar(int path, bool forward, float s, float speed = 11f, int type = 10, float halfWidth = .9f, int lane = 0)
        {
            var road = Roads[path];
            var body = new GameObject("TrafficCar" + Active.Count);
            objects.Add(body);
            var v = New("Vehicle");
            Set(v, "vehicleType", type); Set(v, "speed", speed); Set(v, "age", 100f); Set(v, "go", body); Set(v, "halfWidth", halfWidth);
            v.GetType().GetField("length", Flags)?.SetValue(v, type == 11 ? 6f : 4.5f);
            Call(v, "SetPath", path, Get(road, "line"), forward, s);
            Set(v, "lane", lane);
            Call(Manager, "SetLane", v, road, false);
            Call(Manager, "SetMotion", v, 0f);
            Call(Manager, "Place", v, null);
            Active.Add(v);
            return v;
        }

        public void Move() => Call(Manager, "MoveVehicles", Step, Vector3.zero);

        /// <summary>Square blocks of two-lane streets, spacing metres apart, centred on the origin.</summary>
        public void Grid(int nodes, float spacing)
        {
            int Node(int x, int z) => 1 + z * nodes + x;
            Vector3 At(int x, int z) => new Vector3((x - (nodes - 1) * .5f) * spacing, 0, (z - (nodes - 1) * .5f) * spacing);
            int id = 1;
            for (int z = 0; z < nodes; z++) for (int x = 0; x < nodes; x++)
            {
                if (x + 1 < nodes) AddRoad(id++, Node(x, z), Node(x + 1, z), At(x, z), At(x + 1, z));
                if (z + 1 < nodes) AddRoad(id++, Node(x, z), Node(x, z + 1), At(x, z), At(x, z + 1));
            }
        }

        public void Fill(int count)
        {
            var ids = Roads.Keys.Cast<int>().OrderBy(id => id).ToList();
            for (int i = 0; i < count; i++)
            {
                int path = ids[UnityEngine.Random.Range(0, ids.Count)];
                float length = Property(Get(Roads[path], "line"), "Length");
                bool heavy = i % 10 == 0;
                AddCar(path, UnityEngine.Random.value < .5f, UnityEngine.Random.value * length, 8f, heavy ? 11 : 10, heavy ? 1.2f : .9f);
            }
        }

        public void Dispose()
        {
            Active.Clear();
            game.GetType("CityDataCache").GetField("<Instance>k__BackingField", Flags).SetValue(null, null);
            foreach (string manager in new[] { "VehicleManager", "TransitVehicleManager" })
                game.GetType(manager).GetField("<Instance>k__BackingField", Flags).SetValue(null, null);
            if (parked != null) game.GetType("ParkedVehicleManager").GetField("instance", Flags).SetValue(null, null);
            foreach (var go in objects) if (go != null) UnityEngine.Object.DestroyImmediate(go);
        }
    }

    static Transform Body(object car) => ((GameObject)Get(car, "go")).transform;

    /// <summary>Whether the footprints of two bodies intersect on the ground plane.</summary>
    static bool Collide(object a, object b, float length = 4.5f)
    {
        Transform p = Body(a), q = Body(b);
        Vector3 delta = q.position - p.position; delta.y = 0;
        if (delta.sqrMagnitude > length * length * 1.3f) return false;
        float pw = (float)Get(a, "halfWidth"), qw = (float)Get(b, "halfWidth"), half = length * .5f;
        foreach (var axis in new[] { p.right, p.forward, q.right, q.forward })
        {
            float reach = (Mathf.Abs(Vector3.Dot(axis, p.right)) * pw + Mathf.Abs(Vector3.Dot(axis, p.forward)) * half)
                + (Mathf.Abs(Vector3.Dot(axis, q.right)) * qw + Mathf.Abs(Vector3.Dot(axis, q.forward)) * half);
            if (Mathf.Abs(Vector3.Dot(delta, axis)) >= reach) return false;
        }
        return true;
    }

    sealed class Trip { public object car; public float slowest = float.PositiveInfinity, widest; public int path; }

    /// <summary>Move until every car has left its first road by clear metres, or seconds have passed. Returns the time taken and whether bodies ever met.</summary>
    static float Watch(TrafficFixture fixture, float seconds, out bool met, List<Trip> trips, float clear = 20f, Action<float> each = null)
    {
        met = false;
        foreach (var car in fixture.Active) trips.Add(new Trip { car = car, path = (int)Get(car, "pathId") });
        for (int i = 0; i < seconds * 30; i++)
        {
            fixture.Move();
            foreach (var trip in trips) trip.slowest = Mathf.Min(trip.slowest, (float)Get(trip.car, "speed"));
            for (int a = 0; a < trips.Count; a++) for (int b = 0; b < a; b++) met |= Collide(trips[a].car, trips[b].car);
            each?.Invoke(i * Step);
            if (trips.TrueForAll(trip => (int)Get(trip.car, "pathId") != trip.path && Property(trip.car, "Progress") > clear)) return i * Step;
        }
        return seconds;
    }

    static float Lateral(object car) => Body(car).position.x;

    static void TrafficParked()
    {
        using var fixture = new TrafficFixture();
        // Curb at 4 m; a 1.8 m wide car keeps its center 1.53 m left of the centerline.
        fixture.AddRoad(1, 1, 2, new Vector3(0, 0, -100), new Vector3(0, 0, 100), trim: 0);
        fixture.Park(1, (-1, 80, 85, 2.2f), (-1, 88, 93, 2.0f), (-1, 150, 155, 2.2f));
        var car = fixture.AddCar(1, true, 5);
        var oncoming = fixture.AddCar(1, false, 195);
        float lane = Lateral(car), other = Lateral(oncoming), previous = lane, turn = 0;
        Near(lane, -1.525f, .001f, "Car does not keep its lane on an open road");
        var track = new List<(float s, float x)>();
        float At(float s) => track.OrderBy(p => Mathf.Abs(p.s - s)).First().x;
        for (int i = 0; i < 20 * 30; i++)
        {
            fixture.Move();
            if (!fixture.Active.Contains(car) || (int)Get(car, "pathId") != 1 || Property(car, "InIntersection") > 0) break;
            float s = (float)Get(car, "s"), x = Lateral(car);
            turn = Mathf.Max(turn, Mathf.Abs(x - previous) / Mathf.Max(.01f, (float)Get(car, "speed") * Step)); previous = x;
            track.Add((s, x));
            if (s > 77.5f && s < 95.5f) Check(-x + .9f <= 2.0f - .29f, $"Car meets the parked row at {s}: {x}");
            Check(!Collide(car, oncoming), "Car avoiding parked vehicles meets oncoming traffic");
            if ((bool)oncoming.GetType().GetProperty("InIntersection").GetValue(oncoming) == false && Property(oncoming, "Progress") < 190)
                Check(Lateral(oncoming) > 1.52f, "Parked vehicles across the road move oncoming traffic");
        }
        Near(At(60), lane, .001f, "Car moves out long before the parked row");
        Near(At(86), -.8f, .001f, "Car does not pass the row with the set clearance, or returns between two parked vehicles");
        Near(At(120), lane, .001f, "Car does not return to its lane after the row");
        Near(At(152), -1f, .001f, "Car ignores the second row");
        Check(turn < .16f, "Car swerves around parked vehicles: " + turn);
        // People walking along the edge of a road without sidewalks go around the same vehicles; those on the other side do not.
        var parkedRow = Get(car, "obstacles");
        foreach (int side in new[] { -1, 1 })
        {
            var walker = New("Pedestrian");
            Call(walker, "SetPath", 1, Get(fixture.Roads[1], "line"), true, 0f);
            Set(walker, "lateral", side * 3.5f); Set(walker, "obstacles", parkedRow);
            foreach (var (s, x) in new[] { (60f, 3.5f), (86f, side < 0 ? 1.4f : 3.5f), (120f, 3.5f) })
            {
                Set(walker, "s", s);
                object[] pose = { null, null };
                Call(walker, "Sample", pose);
                Near(((Vector3)pose[0]).x, side * x, .001f, "Walker beside parked vehicles at " + s);
            }
        }
        accessTimings.Add($"parked row: lateral {lane:F2} -> {At(86):F2} -> {At(120):F2} m, steepest {turn:F3}");
    }

    static void TrafficDelay()
    {
        // The core's delay lowers the running speed instead of adding a stop.
        foreach (var (delay, expected) in new[] { (1f, 11f), (1.5f, 11f / 1.5f), (6f, 15f / 3.6f) })
        {
            using var fixture = new TrafficFixture();
            fixture.AddRoad(1, 11, 1, new Vector3(-240, 0, 0), Vector3.zero, delay: delay); fixture.AddRoad(2, 1, 12, Vector3.zero, new Vector3(240, 0, 0), delay: delay);
            fixture.AddRoad(3, 13, 1, new Vector3(0, 0, -240), Vector3.zero, delay: delay); fixture.AddRoad(4, 1, 14, Vector3.zero, new Vector3(0, 0, 240), delay: delay);
            var car = fixture.Plan(fixture.AddCar(1, true, 0, expected), 2);
            var trips = new List<Trip>();
            float time = Watch(fixture, 120, out _, trips, 100);
            Check(trips[0].slowest > expected * .97f, $"Lone car slows down to {trips[0].slowest} with delay {delay}");
            Near(time, (232 + 16 + 100) / expected, 2f, "Travel time with delay " + delay);
        }
        using var late = new TrafficFixture();
        late.AddRoad(1, 1, 2, new Vector3(-400, 0, 0), new Vector3(400, 0, 0), delay: 1.5f);
        var held = late.AddCar(1, true, 0, 0f);
        Set(held, "motionRemaining", (float)Get(held, "motionRemaining") - 20f);
        for (int i = 0; i < 20 * 30; i++) late.Move();
        Check((float)Get(held, "speed") > 9f, "Car that lost time does not catch up: " + Get(held, "speed"));
    }

    static void TrafficJunction()
    {
        // One car alone never slows down.
        using (var fixture = new TrafficFixture())
        {
            fixture.Crossroads();
            fixture.Plan(fixture.AddCar(1, true, 40, 9f), 2);
            var trips = new List<Trip>(); Watch(fixture, 40, out _, trips);
            Check(trips[0].slowest > 8.9f, "Lone car slows down at a junction: " + trips[0].slowest);
        }
        // First come, first served where the ways cross.
        foreach (float later in new[] { 0f, 1f, 3f, 6f })
            using (var fixture = new TrafficFixture())
            {
                fixture.Crossroads();
                fixture.Plan(fixture.AddCar(1, true, 40, 9f), 2); fixture.Plan(fixture.AddCar(3, true, 40 - later, 9f), 4);
                var trips = new List<Trip>(); float time = Watch(fixture, 40, out bool met, trips);
                Check(!met, "Crossing cars collide, " + later);
                Check(trips[0].slowest > 8.9f, "Car with precedence slows down: " + trips[0].slowest);
                Check(later > 5 || trips[1].slowest < 8f, "Later car does not yield");
                Check(time < 18, "Junction is not cleared: " + time);
                accessTimings.Add($"crossing, {later} m behind: later car slowest {trips[1].slowest * 3.6f:F0} km/h, both clear after {time:F1} s");
            }
        // Ways that do not cross are independent: opposite directions going straight.
        using (var fixture = new TrafficFixture())
        {
            fixture.Crossroads();
            fixture.Plan(fixture.AddCar(1, true, 40, 9f), 2); fixture.Plan(fixture.AddCar(2, false, 64, 9f), 1, false);
            var trips = new List<Trip>(); Watch(fixture, 40, out bool met, trips);
            Check(!met && trips[0].slowest > 8.9f && trips[1].slowest > 8.9f, "Opposite straight traffic yields");
        }
        // The main road goes first even when the side road car is there earlier.
        using (var fixture = new TrafficFixture())
        {
            fixture.Crossroads(24f, 4f);
            fixture.Plan(fixture.AddCar(1, true, 40, 9f), 2); fixture.Plan(fixture.AddCar(3, true, 46, 9f), 4);
            var trips = new List<Trip>(); Watch(fixture, 40, out bool met, trips);
            Check(!met && trips[0].slowest > 8.9f && trips[1].slowest < 8f, $"Main road does not go first: {trips[0].slowest}, {trips[1].slowest}");
        }
        // An endless stream on the main road does not hold the side road forever.
        using (var fixture = new TrafficFixture())
        {
            fixture.Crossroads(24f, 4f);
            object side = null; float entered = -1;
            for (int i = -14 * 30; i < 40 * 30 && entered < 0; i++)
            {
                if (i % 50 == 0) fixture.Plan(fixture.AddCar(1, true, 0, 9f), 2);
                if (i == 0) side = fixture.Plan(fixture.AddCar(3, true, 80, 9f), 4);
                fixture.Move();
                if (side != null && (int)Get(side, "pathId") != 3) entered = i * Step;
            }
            Check(entered > 3 && entered < 18, "Side road car waits too long or not at all: " + entered);
            accessTimings.Add($"side road car enters a stream of one car per 1.7 s after {entered:F1} s");
        }
        // Away from the camera, and with the setting off, nobody yields.
        var setting = game.GetType("GraphicsConfig").GetField("CarYielding");
        foreach (bool off in new[] { false, true })
            using (var fixture = new TrafficFixture())
            {
                fixture.Crossroads();
                if (off) setting.SetValue(null, false); else fixture.Look(new Vector3(0, 400, 0));
                try
                {
                    fixture.Plan(fixture.AddCar(1, true, 40, 9f), 2); fixture.Plan(fixture.AddCar(3, true, 40, 9f), 4);
                    var trips = new List<Trip>(); Watch(fixture, 40, out _, trips);
                    Check(trips[0].slowest > 8.9f && trips[1].slowest > 8.9f, "Cars yield with the setting off or far away: " + off);
                }
                finally { setting.SetValue(null, true); }
            }
    }

    static void TrafficNarrow()
    {
        // 5 m wide with a row on one side: no room for two, so the car on the parked side waits before the row.
        using (var fixture = new TrafficFixture())
        {
            fixture.AddRoad(1, 1, 2, new Vector3(0, 0, -100), new Vector3(0, 0, 100), 5f, 0f, .5f, trim: 0);
            fixture.AddRoad(2, 2, 3, new Vector3(0, 0, 100), new Vector3(0, 0, 200), 5f, 0f, .5f, trim: 0);
            fixture.AddRoad(3, 0, 1, new Vector3(0, 0, -200), new Vector3(0, 0, -100), 5f, 0f, .5f, trim: 0);
            fixture.Park(1, (-1, 90, 95, .7f), (-1, 98, 103, .7f), (-1, 105, 110, .7f));
            var near = fixture.AddCar(1, true, 20, 9f); var far = fixture.AddCar(1, false, 170, 9f);
            var trips = new List<Trip>(); float time = Watch(fixture, 60, out bool met, trips);
            Check(!met, "Cars collide beside parked vehicles");
            Check(trips[0].slowest < 3f && trips[1].slowest > 8f, $"Right of way beside parked vehicles: {trips[0].slowest}, {trips[1].slowest}");
            Check(time < 40, "Narrow stretch is not cleared: " + time);
            accessTimings.Add($"narrow stretch: parked side slowest {trips[0].slowest * 3.6f:F0} km/h, both clear after {time:F1} s");
        }
        // Several cars from both sides keep alternating without a collision or a standstill.
        using (var fixture = new TrafficFixture())
        {
            fixture.AddRoad(1, 1, 2, new Vector3(0, 0, -100), new Vector3(0, 0, 100), 5f, 0f, .5f, trim: 0);
            fixture.AddRoad(2, 2, 3, new Vector3(0, 0, 100), new Vector3(0, 0, 200), 5f, 0f, .5f, trim: 0);
            fixture.AddRoad(3, 0, 1, new Vector3(0, 0, -200), new Vector3(0, 0, -100), 5f, 0f, .5f, trim: 0);
            fixture.Park(1, (-1, 90, 95, .7f), (-1, 98, 103, .7f), (-1, 105, 110, .7f));
            for (int i = 0; i < 3; i++) { fixture.AddCar(1, true, 5 + i * 14, 8f); fixture.AddCar(1, false, 195 - i * 14, 8f); }
            var trips = new List<Trip>(); float time = Watch(fixture, 90, out bool met, trips, 5f);
            Check(!met, "Groups of cars collide beside parked vehicles");
            Check(time < 60, "Groups do not get past each other: " + time);
            accessTimings.Add($"narrow stretch, 3 against 3: clear after {time:F1} s");
        }
        // 3 m wide: both slow down and leave the road by at most half a metre.
        using (var fixture = new TrafficFixture())
        {
            fixture.AddRoad(1, 1, 2, new Vector3(0, 0, -100), new Vector3(0, 0, 100), 3f, 0f, 0f, 1, trim: 0);
            fixture.AddRoad(2, 2, 3, new Vector3(0, 0, 100), new Vector3(0, 0, 200), 3f, 0f, 0f, 1, trim: 0);
            fixture.AddRoad(3, 0, 1, new Vector3(0, 0, -200), new Vector3(0, 0, -100), 3f, 0f, 0f, 1, trim: 0);
            var a = fixture.AddCar(1, true, 20, 8f); var b = fixture.AddCar(1, false, 180, 8f);
            float widest = 0, closest = 10;
            var trips = new List<Trip>();
            float time = Watch(fixture, 60, out bool met, trips, 20f, _ =>
            {
                widest = Mathf.Max(widest, Mathf.Abs(Lateral(a)) + .9f, Mathf.Abs(Lateral(b)) + .9f);
                if (Mathf.Abs(Body(a).position.z - Body(b).position.z) < 4) closest = Mathf.Min(closest, Lateral(b) - Lateral(a) - 1.8f);
            });
            Check(!met, $"Cars collide on a 3 m road, gap {closest}");
            Check(widest > 1.55f && widest < 2.05f, "Cars leave the 3 m road by " + (widest - 1.5f));
            Check(trips[0].slowest > 2f && trips[0].slowest < 6f, "Cars do not slow down to pass: " + trips[0].slowest);
            Check(time < 40, "3 m road is not cleared: " + time);
            accessTimings.Add($"3 m road: outer side {widest:F2} m from the centre, gap {closest:F2} m, slowest {trips[0].slowest * 3.6f:F0} km/h");
        }
    }

    /// <summary>A bus running from road 1 through the junction to road 2 at 9 m/s, moved like TransitVehicleManager.UpdateBuses does.</summary>
    sealed class BusFixture
    {
        public readonly object Bus;
        readonly TrafficFixture traffic;
        readonly object route, geometry, motion, queue = New("RoadQueue"), yielding = New("RoadYielding");
        readonly IList buses;
        const double Cycle = 1000;
        double time;

        public BusFixture(TrafficFixture traffic)
        {
            this.traffic = traffic;
            geometry = New("TransitRouteGeometry", traffic.Paths); Set(geometry, "busHalfWidth", 1.25f);
            var stepType = game.GetType("GeneratedModels.TransitMotionStep");
            var steps = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(stepType));
            route = New("TransitRouteGeometry+Route"); Set(route, "VehicleType", 12); Set(route, "ConsistLength", 11f);
            for (int id = 1; id <= 2; id++)
            {
                var road = traffic.Roads[id]; var trimmed = Get(road, "line"); var points = (Vector3[])Get(trimmed, "points");
                Vector3 along = (points[1] - points[0]).normalized * 8;
                var g = Activator.CreateInstance(geometry.GetType().GetNestedType("Geometry", BindingFlags.NonPublic));
                var full = Line(points[0] - along, points[1] + along);
                Set(g, "data", Get(road, "data")); Set(g, "full", full); Set(g, "trimmed", trimmed); Set(g, "lanes", Get(road, "lanes"));
                Set(g, "trimStart", 8f); Set(g, "trimEnd", Property(full, "Length") - 8); Set(g, "offset", 1.525f);
                ((IDictionary)Get(geometry, "geometry"))[id] = g;
                var step = Activator.CreateInstance(stepType);
                Set(step, "path_id", id); Set(step, "from_fraction", 0f); Set(step, "to_fraction", 1f); Set(step, "length_m", 120f);
                Set(step, "start_speed_mps", 9f); Set(step, "end_speed_mps", 9f); Set(step, "duration_seconds", 120 / 9.0); Set(step, "free_duration_seconds", 120 / 9.0);
                steps.Add(step);
                var run = New("TransitRouteGeometry+Run");
                Set(run, "path", id); Set(run, "start", (id - 1) * 120.0); Set(run, "end", id * 120.0); Set(run, "from", 0f); Set(run, "to", 1f);
                ((IList)Get(route, "runs")).Add(run);
            }
            var journeyType = game.GetType("GeneratedModels.TransitJourney");
            var journeys = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(journeyType));
            var journey = Activator.CreateInstance(journeyType); Set(journey, "steps", steps); journeys.Add(journey);
            motion = New("TransitMotionClock", journeys); Set(route, "motion", motion);
            Bus = New("BusMotion"); Set(Get(Bus, "Body"), "Length", 11f);
            buses = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(game.GetType("BusMotion"))); buses.Add(Bus);
            traffic.Manager.GetType().GetField("<Instance>k__BackingField", Flags).SetValue(null, traffic.Manager);
            var transit = new GameObject("TrafficTransit").AddComponent(game.GetType("TransitVehicleManager"));
            ((IList)Get(transit, "Buses")).Add(Bus); traffic.Own(transit.gameObject);
            transit.GetType().GetField("<Instance>k__BackingField", Flags).SetValue(null, transit);
            Locate();
        }

        double Now => time - (double)Get(Bus, "Delay");
        void Locate() => Check((bool)Call(geometry, "LocateBus", route, Now, Cycle, Bus), "Bus is off its route");
        public float Distance => (float)(Now * 9);
        public float Speed => (float)Get(Get(Bus, "Body"), "Speed");

        public void Move()
        {
            object eye = game.GetType("RoadYielding").GetMethod("TryEye").Invoke(null, new object[] { null }) is true ? (object)new Vector3(0, 40, 0) : null;
            Call(queue, "Build", traffic.Active, buses, null);
            Call(Bus, "Approach", geometry, route, traffic.Paths, eye);
            Call(yielding, "Build", traffic.Active, buses);
            Call(Bus, "Advance", motion, Now, Cycle, Step, queue, yielding);
            time += Step; Locate();
        }

        /// <summary>Rectangle test against a car, with the bus on its straight line along x.</summary>
        public bool Meets(object car)
        {
            var body = Body(car); float x = Distance - 120;
            float halfX = Mathf.Abs(body.forward.x) * 2.25f + Mathf.Abs(body.right.x) * .9f, halfZ = Mathf.Abs(body.forward.z) * 2.25f + Mathf.Abs(body.right.z) * .9f;
            return Mathf.Abs(body.position.x - x) < 5.5f + halfX && Mathf.Abs(body.position.z - 1.525f) < 1.25f + halfZ;
        }
    }

    static void TrafficBus()
    {
        // Alone a bus keeps its timetable; a crossing car and a bus never meet, whichever comes first.
        using (var fixture = new TrafficFixture())
        {
            fixture.Crossroads();
            var bus = new BusFixture(fixture);
            for (int i = 0; i < 20 * 30; i++) { bus.Move(); Check(bus.Speed > 8.9f, "Lone bus slows down at " + bus.Distance); }
        }
        foreach (float start in new[] { 5f, 25f, 40f, 55f, 70f })
            using (var fixture = new TrafficFixture())
            {
                fixture.Crossroads();
                var bus = new BusFixture(fixture);
                var car = fixture.Plan(fixture.AddCar(3, true, start, 9f), 4);
                float busSlowest = 9, carSlowest = 9;
                for (int i = 0; i < 24 * 30 && bus.Distance < 200; i++)
                {
                    bus.Move(); fixture.Move();
                    busSlowest = Mathf.Min(busSlowest, bus.Speed); if ((int)Get(car, "pathId") == 3) carSlowest = Mathf.Min(carSlowest, (float)Get(car, "speed"));
                    Check(!bus.Meets(car), $"Bus and car collide, car from {start}: bus {bus.Distance}, car {Body(car).position}");
                }
                Check(bus.Distance > 150 && (int)Get(car, "pathId") != 3, "Bus or car stays at the junction: " + bus.Distance);
                accessTimings.Add($"bus and crossing car from {start} m: bus slowest {busSlowest * 3.6f:F0} km/h, car slowest {carSlowest * 3.6f:F0} km/h");
            }
    }

    static void TrafficForce()
    {
        using var fixture = new TrafficFixture();
        fixture.AddRoad(1, 1, 2, new Vector3(0, 0, -100), new Vector3(0, 0, 100), trim: 0);
        fixture.AddRoad(2, 2, 3, new Vector3(0, 0, 100), new Vector3(0, 0, 200), trim: 0);
        var wall = fixture.AddCar(1, true, 100, 0f); var behind = fixture.AddCar(1, true, 60, 9f); var third = fixture.AddCar(1, true, 45, 9f);
        fixture.Manager.GetType().GetProperty("DrivenVehicle").SetValue(fixture.Manager, wall);
        float stopped = -1, passed = -1;
        for (int i = 0; i < 40 * 30; i++)
        {
            fixture.Move();
            float s = (float)Get(behind, "s");
            if (stopped < 0 && (float)Get(behind, "speed") < .3f) { stopped = i * Step; Near(100 - s, 6.5f, .3f, "Car does not stop behind the standing one"); }
            if (passed < 0 && ((int)Get(behind, "pathId") != 1 || s > 106)) passed = i * Step;
        }
        Check(stopped > 0 && passed - stopped > 9.5f && passed - stopped < 16, $"Stuck car moves on after {passed - stopped} s");
        Check(fixture.Active.Contains(third) && ((int)Get(third, "pathId") != 1 || (float)Get(third, "s") > 106), "Third car stays stuck");
        Check(!(bool)Get(behind, "fading") && !(bool)Get(third, "fading"), "Stuck car disappears instead of driving on");
        fixture.Manager.GetType().GetProperty("DrivenVehicle").SetValue(fixture.Manager, null);
        accessTimings.Add($"stuck car drives on {passed - stopped:F1} s after stopping");
    }

    /// <summary>Drive a filled grid and report the cost of a movement step with what the traffic looks like.</summary>
    static void Traffic()
    {
        TrafficParked(); TrafficDelay(); TrafficJunction(); TrafficNarrow(); TrafficBus(); TrafficForce();
        accessTimings.Add(TrafficLoad("300 cars", 300, ParkEverywhere));
    }

    static void ParkEverywhere(TrafficFixture fixture)
    {
        foreach (int path in fixture.Roads.Keys)
            fixture.Park(path, path % 2 == 0 ? new[] { (-1, 8f, 12.5f, 2.2f), (-1, 14f, 18.5f, 2.2f), (-1, 30f, 34.5f, 2.2f) } : new[] { (-1, 20f, 24.5f, 2.2f) });
    }

    static string TrafficLoad(string label, int cars, Action<TrafficFixture> prepare = null)
    {
        UnityEngine.Random.InitState(7);
        using var fixture = new TrafficFixture();
        fixture.Grid(7, 60f);
        prepare?.Invoke(fixture);
        fixture.Fill(cars);
        for (int i = 0; i < 20 * 30; i++) fixture.Move();
        var costs = new List<double>();
        var clock = new System.Diagnostics.Stopwatch();
        double speed = 0, still = 0, overlapped = 0; int samples = 0, forced = 0;
        var force = New("Vehicle").GetType().GetField("passThrough");
        var forcing = new HashSet<object>();
        for (int i = 0; i < 40 * 30; i++)
        {
            clock.Restart(); fixture.Move(); clock.Stop();
            costs.Add(clock.Elapsed.TotalMilliseconds);
            if (force != null) foreach (var v in fixture.Active)
                if ((float)force.GetValue(v) > 0) { if (forcing.Add(v)) forced++; } else forcing.Remove(v);
            if (i % 15 != 0) continue;
            foreach (var a in fixture.Active)
            {
                samples++;
                float v = (float)Get(a, "speed"); speed += v; if (v < .3f) still++;
                foreach (var b in fixture.Active) if (!ReferenceEquals(a, b) && Collide(a, b)) { overlapped++; break; }
            }
        }
        costs.Sort();
        return $"{label}: cars {fixture.Active.Count}/{cars}, step mean {costs.Average():F3} ms, 95% {costs[costs.Count * 95 / 100]:F3} ms, max {costs[costs.Count - 1]:F2} ms, "
            + $"speed {speed / samples * 3.6:F1} km/h, standing {still / samples:P1}, overlapping {overlapped / samples:P1}, forced through {forced}";
    }
}
