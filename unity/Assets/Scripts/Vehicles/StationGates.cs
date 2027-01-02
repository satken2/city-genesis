using System.Collections.Generic;
using System.Text;
using GeneratedModels;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Entering stations on foot. The inside of a station is not modelled, so its exits and platforms are gates: where the walker steps into one, the signs
/// (station window of the UI) list the other gates of the station, and choosing one carries them there. A platform is one gate however many
/// tracks border it, at the place where the station passage crosses it. Platforms without a station house have no gate.
///
/// Platforms are numbered in the order the passage crosses them, and exits in the order of its ends. Neither is city data.
/// An inverted pyramid marks each gate: the exits from the street, and the gate of the platform stood on.
/// </summary>
[DefaultExecutionOrder(110)]
public sealed class StationGates : MonoBehaviour
{
    public const string WindowType = "station_signs";

    private const float ScanInterval = .5f, ShowRadius = 200f;
    private const float EnterRadius = 1.5f, LeaveRadius = 3f, EnterHeight = 2f;
    private const float TrackReach = 2.5f;            // From the center of a train to the walkable part of the platform it stands at.
    private const float ContinueGap = 1.5f;           // Between the ends of decks that form one platform.
    private const float SameCrossing = 1f;            // Decks crossed this close to each other are the same platform.
    private const float MarkerHeight = 1f, MarkerHalfWidth = .4f, MarkerAltitude = 2f;
    private const float MarkerBob = .08f, MarkerBobSeconds = 2.4f, MarkerTurnSpeed = 60f;
    private static readonly Color MarkerColor = new(1f, .76f, .1f);

    private sealed class Gate
    {
        public string id;                             // Unique in the city while its station stays the same.
        public bool platform;
        public int number;
        public Vector3 position;
        public float yaw;                             // Direction faced on arrival.
        public float along;                           // Distance along the passage, ordering platforms.
        public readonly List<PlatformDecks.Deck> decks = new();
        public readonly List<(int line, int stop)> services = new();
    }

    private sealed class Station
    {
        public PathSummary house;
        public readonly List<Gate> gates = new();
    }

    public static StationGates Instance { get; private set; }

    private readonly List<Station> stations = new();
    private readonly List<GameObject> markers = new();
    private readonly List<Gate> marked = new();
    private PathManager paths;
    private Mesh mesh;
    private Material material;
    private float nextScan;
    private string here;                              // Gate whose signs are shown.
    private string sent;                              // Content of the last station:state.
    private Vector3? arrived;                         // Gate the walker came out of. It opens again only after they have left it.

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance == null) new GameObject("StationGates").AddComponent<StationGates>();
    }

    private void Awake() => Instance = this;

    private void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
        if (material != null) Destroy(material);
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (!CameraController.TryGetWalker(out Vector3 feet, out var platform))
        {
            if (stations.Count > 0) { stations.Clear(); Mark(null); }
            Withdraw();
            arrived = null;
            nextScan = 0f;
            return;
        }
        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + ScanInterval;
            Scan(feet, platform);
            Mark(platform);
            SendState(false);
        }
        Turn();
        Meet(feet);
    }

    // ------------------------------------------------------------------
    // Stations around the walker.
    // ------------------------------------------------------------------

    private void Scan(Vector3 feet, PlatformDecks.Deck platform)
    {
        stations.Clear();
        if (paths == null) paths = FindAnyObjectByType<PathManager>();
        if (paths == null) return;
        var houses = new HashSet<int>();
        foreach (var entrance in StationEntrance.Shown)
            if (Utils.XZDistanceSquared(entrance.transform.position, feet) <= ShowRadius * ShowRadius) houses.Add(entrance.Path);
        if (platform != null && paths.GetPathData(platform.path)?.house_path_id is int own) houses.Add(own);
        foreach (int id in houses)
        {
            var station = Build(id);
            if (station != null) stations.Add(station);
        }
    }

    private Station Build(int houseId)
    {
        var house = paths.GetPathData(houseId);
        if (house == null || house.status != Constants.STATUS_ACTIVE) return null;
        var station = new Station { house = house };
        for (int end = 0; end < 2; end++)
            foreach (var entrance in StationEntrance.Shown)
            {
                if (entrance.Path != houseId || entrance.AtEnd != (end == 1)) continue;
                station.gates.Add(new Gate { id = $"{houseId}:exit:{end + 1}", number = end + 1, position = entrance.transform.position,
                    yaw = entrance.transform.eulerAngles.y });
                break;
            }
        if (station.gates.Count == 0) return null;

        var members = new List<PlatformDecks.Deck>();
        foreach (var deck in PlatformDecks.All())
            if (paths.GetPathData(deck.path)?.house_path_id == houseId) members.Add(deck);
        var platforms = new List<Gate>();
        var passage = StationHousePath.PathAnchorPoints2D(house);
        foreach (var deck in members)
        {
            if (!Cross(passage, deck, out float along, out Vector3 point, out Vector3 direction)) continue;
            var same = platforms.Find(other => Vector3.Distance(other.position, point) < SameCrossing);
            if (same != null) { same.decks.Add(deck); continue; }
            var gate = new Gate { platform = true, position = point, along = along };
            gate.decks.Add(deck);
            // Face the longer part of the platform.
            bool backward = Vector3.Distance(deck.middle[0], point) > Vector3.Distance(deck.middle[^1], point);
            gate.yaw = Quaternion.LookRotation(backward ? -direction : direction, Vector3.up).eulerAngles.y;
            platforms.Add(gate);
        }
        platforms.Sort((a, b) => a.along.CompareTo(b.along));
        for (int i = 0; i < platforms.Count; i++)
        {
            platforms[i].number = i + 1;
            platforms[i].id = $"{houseId}:platform:{i + 1}";
            Continue(platforms[i], members);
        }
        CollectServices(houseId, platforms);
        station.gates.InsertRange(0, platforms);
        return station;
    }

    /// <summary>Where the passage crosses the middle of a platform. A passage may end on a platform before its middle, so both ends reach on.</summary>
    private static bool Cross(List<Vector2> passage, PlatformDecks.Deck deck, out float along, out Vector3 point, out Vector3 direction)
    {
        along = 0f;
        point = direction = default;
        float walked = 0f;
        for (int i = 1; i < passage.Count; i++)
        {
            Vector2 a = passage[i - 1], b = passage[i], step = (b - a).normalized;
            float length = Vector2.Distance(a, b);
            if (length < 1e-4f) continue;
            for (int k = 1; k < deck.middle.Length; k++)
            {
                float reach = deck.half[k] + 1f;
                Vector2 from = i == 1 ? a - step * reach : a, to = i == passage.Count - 1 ? b + step * reach : b;
                if (!RoadShapeGeometry.SegmentsIntersectXZ(new Vector3(from.x, 0f, from.y), new Vector3(to.x, 0f, to.y),
                        deck.middle[k - 1], deck.middle[k], out _, out float t)) continue;
                point = Vector3.Lerp(deck.middle[k - 1], deck.middle[k], t);
                direction = Vector3.ProjectOnPlane(deck.middle[k] - deck.middle[k - 1], Vector3.up).normalized;
                along = walked + Vector2.Dot(new Vector2(point.x, point.z) - a, step);
                return true;
            }
            walked += length;
        }
        return false;
    }

    /// <summary>Add the decks that carry on from a platform's ends: one platform can be split between several paths and drawn sections.</summary>
    private static void Continue(Gate gate, List<PlatformDecks.Deck> members)
    {
        static bool Near(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < ContinueGap;
        for (int i = 0; i < gate.decks.Count; i++)
        {
            Vector3 start = gate.decks[i].middle[0], end = gate.decks[i].middle[^1];
            foreach (var deck in members)
                if (!gate.decks.Contains(deck) && (Near(deck.middle[0], start) || Near(deck.middle[0], end) || Near(deck.middle[^1], start) || Near(deck.middle[^1], end)))
                    gate.decks.Add(deck);
        }
    }

    /// <summary>
    /// The trains at each platform by line and destination: the terminal, or the next stop on lines that never reverse. A train belongs to the platforms
    /// beside the place where it stops, known once the geometry of its line is loaded.
    /// </summary>
    private void CollectServices(int houseId, List<Gate> platforms)
    {
        var transit = TransitVehicleManager.Instance;
        var store = TransitDataStore.Instance;
        if (transit == null || store == null || platforms.Count == 0) return;
        foreach (var line in store.Lines)
        {
            if (line?.journeys == null || !transit.TryGetLine(line.line_agent_id, out var motion, out int cars, out _)) continue;
            Vector3[] positions = null, directions = null;
            foreach (var arrival in motion.Arrivals)
            {
                if (paths.GetPathData(motion.Steps[arrival.Step].path_id)?.house_path_id != houseId) continue;
                positions ??= new Vector3[cars];
                directions ??= new Vector3[cars];
                if (!transit.TrySampleStop(line.line_agent_id, arrival.Step, positions, directions)) continue;
                int journey = motion.JourneyIndices[arrival.Step];
                int stop = TransitVehicleManager.Terminal(line.journeys, journey, true) ?? line.journeys[(journey + 1) % line.journeys.Count].to_stop_id;
                foreach (var gate in platforms)
                    if (!gate.services.Contains((line.line_agent_id, stop)) && IsBeside(gate, positions[cars / 2])) gate.services.Add((line.line_agent_id, stop));
            }
        }
    }

    private static bool IsBeside(Gate gate, Vector3 train)
    {
        foreach (var deck in gate.decks)
        {
            Vector3 edge = deck.Nearest(train, out _, out _, out _);
            if (Utils.XZDistanceSquared(edge, train) <= TrackReach * TrackReach && Mathf.Abs(edge.y - train.y) <= TrackReach) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------
    // Markers.
    // ------------------------------------------------------------------

    private void Mark(PlatformDecks.Deck platform)
    {
        marked.Clear();
        foreach (var station in stations)
        {
            var own = platform == null ? null : station.gates.Find(gate => gate.decks.Exists(deck => deck == platform || (deck.path == platform.path
                && Vector3.Distance(deck.middle[0], platform.middle[0]) < SameCrossing)));
            if (own != null) marked.Add(own);
            else
                foreach (var gate in station.gates) if (!gate.platform) marked.Add(gate);
        }
        while (markers.Count < marked.Count) markers.Add(CreateMarker());
        for (int i = 0; i < markers.Count; i++) markers[i].SetActive(i < marked.Count);
    }

    private GameObject CreateMarker()
    {
        if (mesh == null)
        {
            mesh = InvertedPyramid.Create("StationMarker", MarkerHeight, MarkerHalfWidth);
            material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = MarkerColor };
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", MarkerColor);
        }
        var marker = new GameObject("StationMarker");
        marker.transform.SetParent(transform, false);
        marker.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = marker.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return marker;
    }

    private void Turn()
    {
        float bob = Mathf.Sin(Time.unscaledTime * 2f * Mathf.PI / MarkerBobSeconds) * MarkerBob;
        var rotation = Quaternion.Euler(0f, Time.unscaledTime * MarkerTurnSpeed % 360f, 0f);
        for (int i = 0; i < marked.Count; i++)
            markers[i].transform.SetPositionAndRotation(marked[i].position + Vector3.up * (MarkerAltitude + bob), rotation);
    }

    // ------------------------------------------------------------------
    // The signs.
    // ------------------------------------------------------------------

    private void Meet(Vector3 feet)
    {
        if (arrived.HasValue && !IsWithin(arrived.Value, feet, LeaveRadius)) arrived = null;
        if (here != null)
        {
            if (!TryFind(here, out _, out Gate gate) || !IsWithin(gate.position, feet, LeaveRadius)) Withdraw();
            return;
        }
        if (arrived.HasValue) return;
        foreach (var gate in marked)
        {
            if (!IsWithin(gate.position, feet, EnterRadius)) continue;
            here = gate.id;
            sent = null;
            IpcClient.Instance?.EmitOpenStationSigns();
            SendState(false);
            return;
        }
    }

    private static bool IsWithin(Vector3 gate, Vector3 feet, float radius)
        => Utils.XZDistanceSquared(gate, feet) <= radius * radius && Mathf.Abs(gate.y - feet.y) <= EnterHeight;

    private bool TryFind(string id, out Station station, out Gate gate)
    {
        gate = null;
        station = null;
        foreach (var candidate in stations)
        {
            gate = candidate.gates.Find(other => other.id == id);
            if (gate == null) continue;
            station = candidate;
            return true;
        }
        return false;
    }

    private void Withdraw()
    {
        if (here == null) return;
        here = null;
        IpcClient.Instance?.EmitStationLeft();
    }

    /// <summary>Reply to signs that have just opened. The walker may have left before they did.</summary>
    public void SendState()
    {
        if (here == null) IpcClient.Instance?.EmitStationLeft();
        else SendState(true);
    }

    private void SendState(bool force)
    {
        if (here == null || !TryFind(here, out Station station, out _)) return;
        var gates = new List<Dictionary<string, object>>();
        var content = new StringBuilder(here).Append('|').Append(station.house.name);
        foreach (var gate in station.gates)
        {
            if (gate.id == here) continue;
            var services = new List<Dictionary<string, object>>();
            content.Append('|').Append(gate.id);
            foreach (var (line, stop) in gate.services)
            {
                services.Add(new Dictionary<string, object> { ["line_id"] = line, ["stop_id"] = stop });
                content.Append(',').Append(line).Append('>').Append(stop);
            }
            gates.Add(new Dictionary<string, object>
            {
                ["id"] = gate.id,
                ["kind"] = gate.platform ? "platform" : "exit",
                ["number"] = gate.number,
                ["services"] = services,
            });
        }
        string next = content.ToString();
        if (!force && next == sent) return;
        sent = next;
        IpcClient.Instance?.EmitStationState(new Dictionary<string, object> { ["name"] = station.house.name, ["gates"] = gates });
    }

    /// <summary>The player chose a gate on the signs.</summary>
    public void Go(string id)
    {
        if (here == null || !TryFind(here, out Station station, out _)) return;
        var gate = station.gates.Find(other => other.id == id);
        if (gate == null || CameraController.Instance == null) return;
        CameraController.Instance.WalkTo(gate.position, gate.yaw);
        arrived = gate.position;
        nextScan = 0f;
        Withdraw();
        WindowUtil.BringToForeground();
    }

    /// <summary>The signs were closed. Give the keys back to the walker.</summary>
    public void Closed()
    {
        if (CameraController.TryGetWalker(out _, out _)) WindowUtil.BringToForeground();
    }
}
