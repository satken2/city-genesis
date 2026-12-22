using System;
using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>
/// エポックごとに稼働中のターミナルで発着を抽選する。離着陸する滑走路と地上の経路は
/// エプロンの接続路と共通にし、近くに別の滑走路があっても敷地を横切らない。
/// </summary>
public sealed partial class AmbientVehicleManager
{
    /// <summary>Ground and air legs of one airliner's visit. Points are saved coordinates with absolute heights.</summary>
    private sealed class Flight
    {
        public int agentId;
        public Vector3[] points;
        public float[] speeds;          // Speed at each point [m/s], interpolated by distance between points.
        public float[] along;           // Cumulative 3D distances.
        public int parkIndex;           // Point of the stand.
        public int pushbackEnd;
        public float stay;              // Time at the stand [s].
        public float s;                 // Distance travelled [m].
        public float parkedUntil = -1f; // TrafficClock.Time to leave the stand; negative until parked.
        public float lift;              // Model origin to its lowest point, so wheels touch the ground.
        public Vector3 velocity;
        public float thrust;
    }

    private static readonly Spec Airliner = new Spec { model = "ambient_airliner" };

    private const float AirportCallChance = .8f;        // Probability of an airliner visiting an active terminal, per terminal and epoch.
    private const float StartParkedChance = .5f;         // Probability that a visit starts parked at the stand.
    private const float MinStayHours = 1f, MaxStayHours = 3f;
    private const float MinRunwayLength = 800f;
    private const float TouchdownFrom = 300f;            // Runway end to the touchdown point [m].
    private const float RolloutLength = 1200f;           // Touchdown to taxi speed [m].
    private const float LiftOffFrom = 1500f;             // Runway end to lift-off [m].
    private const float ApproachLength = 6000f, ClimbLength = 6000f;
    private const float GlideSlopeDeg = 3f, ClimbSlopeDeg = 7f;
    private const float ApproachSpeed = 75f, TouchdownSpeed = 70f, TaxiSpeed = 8f, LiftOffSpeed = 75f, ClimbSpeed = 95f;
    private const float MinFlightSpeed = 2f;
    private const float GroundTurnRate = 40f;            // Heading change while taxiing [deg/s].

    private readonly HashSet<int> rolledTerminals = new HashSet<int>();
    private int? airportEpoch;
    private int airportVersion;
    private int airportSession;
    private bool airportRefreshing;

    private bool HasAirportCallState => airportEpoch.HasValue || rolledTerminals.Count > 0;

    private void ResetAirportCalls()
    {
        rolledTerminals.Clear();
        airportEpoch = null;
        airportSession++;
        airportVersion = TerrainManager.ShoreDataVersion;
    }

    /// <summary>Reload terminals on the same signal as port calls: data refetches after epochs, edits and city loading.</summary>
    private void UpdateAirportCalls()
    {
        if (airportRefreshing || airportVersion == TerrainManager.ShoreDataVersion || CityDataCache.Instance?.IsSettled != true) return;
        StartCoroutine(RefreshAirportCalls());
    }

    private IEnumerator RefreshAirportCalls()
    {
        airportRefreshing = true;
        int session = airportSession;
        airportVersion = TerrainManager.ShoreDataVersion;
        try
        {
            var variants = new List<int>();
            var masters = MasterDataStore.Instance?.GetAgentMasterDictionary();
            if (masters != null)
                foreach (var entry in masters)
                    if ((entry.Value?.runway_length ?? 0f) > 0f) variants.Add(entry.Key);
            if (variants.Count == 0) yield break;

            int? epoch = null;
            yield return ApiClient.Get<CityEnvelope>("/city/", response => epoch = response?.city?.epoch, _ => { });
            bool failed = epoch == null;
            var terminals = new List<BuildingSummary>();
            foreach (int variant in variants)
            {
                if (failed) break;
                BuildingsListResponse page = null;
                string filter = Uri.EscapeDataString($"[variant][eq]{variant}");
                yield return ApiClient.GetBulk<BuildingsListResponse>($"/buildings/?filter={filter}&limit={PortFetchLimit}",
                    value => page = value, _ => { }, timingLabel: "AmbientVehicleManager airports");
                if (page?.buildings == null) { failed = true; break; }
                foreach (BuildingSummary building in page.buildings)
                    if (building != null && building.status == Constants.STATUS_ACTIVE) terminals.Add(building);
            }
            var runways = new List<PathSummary>();
            if (!failed && terminals.Count > 0)
            {
                PagedPathListResponse page = null;
                string filter = Uri.EscapeDataString($"[path_type][eq]{Constants.PATH_RUNWAY}");
                yield return ApiClient.GetBulk<PagedPathListResponse>($"/paths/?filter={filter}&limit={PortFetchLimit}",
                    value => page = value, _ => { }, timingLabel: "AmbientVehicleManager runways");
                if (page?.paths == null) failed = true;
                else foreach (PathSummary path in page.paths)
                    if (path != null && path.status == Constants.STATUS_ACTIVE) runways.Add(path);
            }
            if (failed || session != airportSession) yield break;

            if (airportEpoch != epoch)
            {
                RemoveVehicles(v => v.flight != null && v != ridden);
                rolledTerminals.Clear();
                if (ridden?.flight != null) rolledTerminals.Add(ridden.flight.agentId);
                airportEpoch = epoch;
            }
            var active = new HashSet<int>();
            foreach (var terminal in terminals) active.Add(terminal.agent_id);
            RemoveVehicles(v => v.flight != null && !active.Contains(v.flight.agentId));
            rolledTerminals.RemoveWhere(id => !active.Contains(id));

            var connections = new Dictionary<int, (PathSummary path, RunwayLayout.Gate gate, float length)>();
            foreach (var path in runways)
            {
                if (!RunwayLayout.TryFrame(path, out var a, out var b)) continue;
                float length = Vector2.Distance(a, b);
                foreach (var gate in RunwayAccess.Gates(path))
                    if (!connections.TryGetValue(gate.Agent, out var other) || length > other.length)
                        connections[gate.Agent] = (path, gate, length);
            }
            foreach (var terminal in terminals)
            {
                if (!connections.TryGetValue(terminal.agent_id, out var connection)) continue;
                if (!rolledTerminals.Add(terminal.agent_id) || Random.value >= AirportCallChance) continue;
                var model = GetModel(Airliner.model);
                if (model == null || !CityDataCache.Instance.TryGetParcel(terminal.parcel_id, out var parcel)) continue;
                Flight flight = PlanFlight(connection.path, connection.gate, Random.value < .5f, terminal, parcel, model.bounds);
                if (flight != null) LaunchFlight(flight, model);
            }
        }
        finally
        {
            airportRefreshing = false;
        }
    }

    private static Flight PlanFlight(PathSummary path, RunwayLayout.Gate gate, bool reverse,
        BuildingSummary terminal, ParcelSummary parcel, Bounds aircraft)
    {
        if (!RunwayLayout.TryFrame(path, out Vector2 a, out Vector2 b) || terminal.centerPointArray is not { Length: >= 2 } c
            || terminal.polygonArray is not { Length: >= 3 }) return null;
        float length = Vector2.Distance(a, b);
        if (length < MinRunwayLength) return null;
        var site = new RunwayLayout(path.path_variant, path.width, length);
        Vector2 u = (b - a).normalized, right = new Vector2(u.y, -u.x);
        Vector2 Local(Vector2 p) => reverse ? site.Mirror(p) : p;
        Vector2 centre = new(c[0], c[1]);
        var worldCenter = new Vector3(centre.x, 1000f, centre.y);
        worldCenter.y = Utils.GetGroundHeight(worldCenter);
        var lot = BuildingMeshUtils.LocalParcel(parcel, worldCenter);
        if (lot == null) return null;
        var apron = SiteGrading.Flat(terminal, parcel, lot, worldCenter) ?? lot;
        Vector2 edge = site.Boundary(gate);
        var footprint = OpenSpaceLayout.AirportFootprint(BuildingMeshUtils.GetFootprint(terminal), apron, lot);
        var walls = ModularBuildingMeshBuilder.ResolveWalls(terminal, footprint,
            BuildingMeshUtils.ResolveModelNaming(terminal).Prefix, BuildingMeshBuilder.GetModelType(terminal));
        var route = OpenSpaceLayout.ParkingRoute(footprint, walls, apron,
            a - centre + u * edge.x + right * edge.y, aircraft);
        if (route == null) return null;
        Vector2 OnApron(int index)
        {
            Vector2 d = centre - a + route[index];
            return Local(new Vector2(Vector2.Dot(d, u), Vector2.Dot(d, right)));
        }
        Vector2 OnRunway(float s) => new(s, site.Runway);
        Vector3 At(Vector2 local)
        {
            Vector2 p = a + u * Local(local).x + right * local.y;
            var world = new Vector3(p.x, 1000f, p.y);
            world.y = Utils.GetGroundHeight(world);
            return world;
        }
        var points = new List<Vector3>();
        var speeds = new List<float>();
        void Add(Vector2 p, float speed)
        {
            var world = At(p);
            if (points.Count > 0 && (points[^1] - world).sqrMagnitude < .0001f) return;
            points.Add(world);
            speeds.Add(speed);
        }
        Vector3 heading = new Vector3(u.x, 0, u.y) * (reverse ? -1 : 1);
        var touchdown = OnRunway(TouchdownFrom);
        points.Add(At(touchdown) - heading * ApproachLength + Vector3.up * (ApproachLength * Mathf.Tan(GlideSlopeDeg * Mathf.Deg2Rad)));
        speeds.Add(ApproachSpeed);
        Add(touchdown, TouchdownSpeed);
        Vector2 junction = Local(site.Junction(gate));
        if (site.Parallel)
        {
            // 斜めの出口を抜けてそのまま前進できる便だけが使う。それ以外は終端で曲がって戻る。
            bool useExit = site.Exit.Count > 0 && junction.x >= site.Exit[^1].x;
            float leave = useExit ? site.Exit[0].x : length - site.Turn;
            Add(OnRunway(Mathf.Min(TouchdownFrom + RolloutLength, leave)), TaxiSpeed * 1.5f);
            if (useExit)
            {
                foreach (var p in site.Exit) Add(p, TaxiSpeed);
            }
            else
            {
                foreach (var p in site.Spine)
                {
                    Vector2 q = site.Mirror(p);
                    if (q.x < junction.x) break;
                    Add(q, TaxiSpeed);
                }
            }
        }
        else
        {
            Add(OnRunway(Mathf.Min(length - 100f, TouchdownFrom + RolloutLength)), TaxiSpeed * 1.5f);
        }
        Add(junction, TaxiSpeed);
        for (int i = route.Length - 1; i >= 0; i--)
            Add(OnApron(i), i == 0 ? MinFlightSpeed : TaxiSpeed);
        int parked = points.Count - 1;
        for (int i = 1; i < route.Length; i++) Add(OnApron(i), TaxiSpeed);
        Add(junction, TaxiSpeed);
        int pushbackEnd = points.Count - 1;
        for (int i = site.Spine.Count - 1; i >= 0; i--)
            if (site.Spine[i].x < junction.x) Add(site.Spine[i], TaxiSpeed);
        Add(OnRunway(site.Turn), MinFlightSpeed);
        Add(OnRunway(Mathf.Min(length - 100f, LiftOffFrom)), LiftOffSpeed);
        points.Add(points[^1] + heading * ClimbLength + Vector3.up * (ClimbLength * Mathf.Tan(ClimbSlopeDeg * Mathf.Deg2Rad)));
        speeds.Add(ClimbSpeed);
        var along = new float[points.Count];
        for (int i = 1; i < points.Count; i++) along[i] = along[i - 1] + Vector3.Distance(points[i - 1], points[i]);
        return new Flight
        {
            agentId = gate.Agent, points = points.ToArray(), speeds = speeds.ToArray(), along = along, parkIndex = parked, pushbackEnd = pushbackEnd,
            stay = Random.Range(MinStayHours, MaxStayHours) * 3600f,
        };
    }

    private void LaunchFlight(Flight flight, PropRenderModel model)
    {
        flight.lift = Mathf.Max(0f, -model.bounds.min.y);
        if (Random.value < StartParkedChance)
        {
            flight.s = flight.along[flight.parkIndex];
            flight.parkedUntil = TrafficClock.Time + Random.Range(0f, flight.stay);
        }
        else
        {
            flight.s = Random.Range(0f, flight.along[flight.along.Length - 1]);
            if (flight.s > flight.along[flight.parkIndex]) flight.parkedUntil = 0f;
        }
        var v = new Vehicle { spec = Airliner, model = model, flight = flight,
                              routeLength = float.PositiveInfinity, expiresAt = float.PositiveInfinity };
        PlaceFlight(v, 0f, true);
        vehicles.Add(v);
    }

    /// <summary>Move along the legs, waiting at the stand for the stay; the visit ends after the climb-out.</summary>
    private static void MoveFlight(Vehicle v, float dt)
    {
        Flight flight = v.flight;
        float park = flight.along[flight.parkIndex];
        if (flight.s >= park && flight.parkedUntil < 0f)
        {
            flight.parkedUntil = TrafficClock.Time + flight.stay;
            VehicleAmbience.Remove(VehicleAmbience.Kind.Jet, flight.agentId);
        }
        if (flight.s >= park && TrafficClock.Time < flight.parkedUntil) return;
        float limit = flight.parkedUntil < 0f ? park : flight.along[flight.along.Length - 1];
        v.speed = FlightSpeed(flight, flight.s);
        flight.s = Mathf.Min(limit, flight.s + v.speed * dt);
        if (flight.s >= flight.along[flight.along.Length - 1]) { v.dead = true; return; }
        PlaceFlight(v, dt, false);
    }

    private static int FlightLeg(Flight flight, float s)
    {
        int i = Array.BinarySearch(flight.along, s);
        if (i < 0) i = ~i - 1;
        return Mathf.Clamp(i, 0, flight.points.Length - 2);
    }

    private static float FlightSpeed(Flight flight, float s)
    {
        int i = FlightLeg(flight, s);
        float span = flight.along[i + 1] - flight.along[i];
        float t = span > 1e-4f ? Mathf.Clamp01((s - flight.along[i]) / span) : 1f;
        return Mathf.Max(MinFlightSpeed, Mathf.Lerp(flight.speeds[i], flight.speeds[i + 1], t));
    }

    /// <summary>Position and attitude at the current distance. On the ground the heading turns at GroundTurnRate.</summary>
    private static void PlaceFlight(Vehicle v, float dt, bool snap)
    {
        Flight flight = v.flight;
        int i = FlightLeg(flight, flight.s);
        Vector3 from = flight.points[i], to = flight.points[i + 1];
        float span = flight.along[i + 1] - flight.along[i];
        float t = span > 1e-4f ? Mathf.Clamp01((flight.s - flight.along[i]) / span) : 1f;
        v.position = Vector3.Lerp(from, to, t) + Vector3.up * flight.lift;
        Vector3 d = to - from;
        // 離陸滑走では加速に先立って推力を上げ、着陸後は実際の減速に合わせて絞る。
        flight.thrust = Mathf.InverseLerp(TaxiSpeed, LiftOffSpeed, Mathf.Max(v.speed, flight.speeds[i + 1]));
        flight.velocity = d.normalized * v.speed;
        // 停止点は二分探索で復路の先頭になる。駐機中とプッシュバック中は進行方向と機首が逆。
        if (i >= flight.parkIndex && i < flight.pushbackEnd) d = -d;
        float horizontal = new Vector2(d.x, d.z).magnitude;
        if (horizontal < 1e-3f) return;
        float target = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        bool airborne = i == 0 || i >= flight.points.Length - 2;
        v.heading = snap || airborne || i == flight.parkIndex ? target : Mathf.MoveTowardsAngle(v.heading, target, GroundTurnRate * dt);
        v.climb = d.y / horizontal;
    }
}
