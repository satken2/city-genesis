using System;
using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>
/// Airliners at airport terminals: buildings whose agent_master has a runway_length. Once per epoch, sample each active
/// terminal. For a selected terminal, an airliner lands on the nearest runway, taxis to a stand on the apron between the
/// runway and the terminal, stays, then back-taxis to the landing end and takes off. Runways have no taxiways, so the
/// aircraft use the runway itself as small airports do. Aircraft join the cycle at a random point (or parked), so a city
/// shows aircraft as soon as it loads.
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
        public float stay;              // Time at the stand [s].
        public float s;                 // Distance travelled [m].
        public float parkedUntil = -1f; // TrafficClock.Time to leave the stand; negative until parked.
        public float lift;              // Model origin to its lowest point, so wheels touch the ground.
    }

    private static readonly Spec Airliner = new Spec { model = "ambient_airliner" };

    private const float AirportCallChance = .8f;        // Probability of an airliner visiting an active terminal, per terminal and epoch.
    private const float StartParkedChance = .5f;         // Probability that a visit starts parked at the stand.
    private const float MinStayHours = 1f, MaxStayHours = 3f;
    private const float MaxTerminalDistance = 2000f;     // Furthest runway centreline from a terminal's centre [m].
    private const float MinRunwayLength = 800f;
    private const float StandFromEdge = 45f;             // Runway edge to the stand [m], clear of the runway for a 60 m airliner.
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
        if (airportRefreshing || airportVersion == TerrainManager.ShoreDataVersion) return;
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
                RemoveVehicles(v => v.flight != null);
                rolledTerminals.Clear();
                airportEpoch = epoch;
            }
            var active = new HashSet<int>();
            foreach (var terminal in terminals) active.Add(terminal.agent_id);
            RemoveVehicles(v => v.flight != null && !active.Contains(v.flight.agentId));
            rolledTerminals.RemoveWhere(id => !active.Contains(id));

            foreach (var terminal in terminals)
            {
                if (!rolledTerminals.Add(terminal.agent_id) || Random.value >= AirportCallChance) continue;
                Flight flight = PlanFlight(terminal, runways);
                if (flight != null) LaunchFlight(flight);
            }
        }
        finally
        {
            airportRefreshing = false;
        }
    }

    private static Vector2 PointXZ(List<object> point)
    {
        float[] p = GeneratedModelUtils.ToFloatArray(point);
        return p == null || p.Length < 2 ? new Vector2(float.NaN, float.NaN) : new Vector2(p[0], p[p.Length - 1]);
    }

    private static float Ground(Vector2 p) => Utils.GetGroundHeight(new Vector3(p.x, 1000f, p.y));

    /// <summary>Visit of an airliner to the terminal along its nearest runway; null if no runway is near enough.</summary>
    private static Flight PlanFlight(BuildingSummary terminal, List<PathSummary> runways)
    {
        float[] c = terminal.centerPointArray;
        if (c == null || c.Length < 2) return null;
        var centre = new Vector2(c[0], c[1]);
        PathSummary runway = null;
        Vector2 a = default, b = default;
        float nearest = MaxTerminalDistance;
        foreach (var path in runways)
        {
            Vector2 p = PointXZ(path.start_point), q = PointXZ(path.end_point);
            if (float.IsNaN(p.x) || float.IsNaN(q.x) || Vector2.Distance(p, q) < MinRunwayLength) continue;
            Vector2 d = q - p;
            float t = Mathf.Clamp01(Vector2.Dot(centre - p, d) / d.sqrMagnitude);
            float distance = Vector2.Distance(centre, p + d * t);
            if (distance < nearest) { nearest = distance; runway = path; a = p; b = q; }
        }
        if (runway == null) return null;

        float length = Vector2.Distance(a, b);
        Vector2 u = (b - a) / length;
        Vector2 n = new Vector2(-u.y, u.x);
        if (Vector2.Dot(centre - a, n) < 0f) n = -n;
        float halfWidth = (MasterDataStore.Instance?.GetPathMaster(runway.path_variant)?.width ?? 60f) * .5f;
        Vector2 exit = a + u * Mathf.Clamp(Vector2.Dot(centre - a, u), 0f, length);
        Vector2 stand = exit + n * (halfWidth + StandFromEdge);
        if (Random.value < .5f) { (a, b) = (b, a); u = -u; }

        Vector2 touchdown = a + u * TouchdownFrom;
        Vector2 rollEnd = a + u * Mathf.Min(length - 100f, TouchdownFrom + RolloutLength);
        Vector2 liftOff = a + u * Mathf.Min(length - 100f, LiftOffFrom);
        Vector2 approach = touchdown - u * ApproachLength;
        Vector2 climb = liftOff + u * ClimbLength;
        float touchdownY = Ground(touchdown), liftOffY = Ground(liftOff);
        Vector3 At(Vector2 p) => new Vector3(p.x, Ground(p), p.y);
        var points = new[]
        {
            new Vector3(approach.x, touchdownY + ApproachLength * Mathf.Tan(GlideSlopeDeg * Mathf.Deg2Rad), approach.y),
            At(touchdown), At(rollEnd), At(exit), At(stand), At(exit), At(a), At(liftOff),
            new Vector3(climb.x, liftOffY + ClimbLength * Mathf.Tan(ClimbSlopeDeg * Mathf.Deg2Rad), climb.y),
        };
        var speeds = new[] { ApproachSpeed, TouchdownSpeed, TaxiSpeed * 1.5f, TaxiSpeed, MinFlightSpeed, TaxiSpeed, MinFlightSpeed, LiftOffSpeed, ClimbSpeed };
        var along = new float[points.Length];
        for (int i = 1; i < points.Length; i++) along[i] = along[i - 1] + Vector3.Distance(points[i - 1], points[i]);
        return new Flight
        {
            agentId = terminal.agent_id, points = points, speeds = speeds, along = along, parkIndex = 4,
            stay = Random.Range(MinStayHours, MaxStayHours) * 3600f,
        };
    }

    private void LaunchFlight(Flight flight)
    {
        PropRenderModel model = GetModel(Airliner.model);
        if (model == null) return;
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
        if (flight.s >= park && flight.parkedUntil < 0f) flight.parkedUntil = TrafficClock.Time + flight.stay;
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
        float horizontal = new Vector2(d.x, d.z).magnitude;
        if (horizontal < 1e-3f) return;
        float target = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        bool airborne = i == 0 || i >= flight.points.Length - 2;
        v.heading = snap || airborne ? target : Mathf.MoveTowardsAngle(v.heading, target, GroundTurnRate * dt);
        v.climb = d.y / horizontal;
    }
}
