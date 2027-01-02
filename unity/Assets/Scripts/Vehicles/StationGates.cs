using System.Collections.Generic;
using System.Text;
using GeneratedModels;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Entering stations on foot. The inside of a station is not modelled, so its exits and platforms are gates: where the walker steps into one, the signs
/// (station window of the UI) list the other gates of the station, and choosing one carries them there. Each platform (<see cref="StationPlatforms"/>)
/// has one gate, at the place where the station passage crosses it. Platforms without a station house have none. Exits are numbered in the order of
/// the ends of the passage, which is not city data.
///
/// An inverted pyramid marks each gate: the exits from the street, and the gate of the platform stood on.
/// </summary>
[DefaultExecutionOrder(110)]
public sealed class StationGates : MonoBehaviour
{
    public const string WindowType = "station_signs";

    private const float ScanInterval = .5f, ShowRadius = 200f;
    private const float EnterRadius = 1.5f, LeaveRadius = 3f, EnterHeight = 2f;
    private const float SameDeck = 1f;                // The deck stood on may have been drawn again with its ends a little moved.
    private const float MarkerHeight = 1f, MarkerHalfWidth = .4f, MarkerAltitude = 2f;
    private const float MarkerBob = .08f, MarkerBobSeconds = 2.4f, MarkerTurnSpeed = 60f;
    private static readonly Color MarkerColor = new(1f, .76f, .1f);

    private sealed class Gate
    {
        public string id;                             // Unique in the city while its station stays the same.
        public StationPlatforms.Platform platform;    // Null for exits.
        public int number;
        public Vector3 position;
        public float yaw;                             // Direction faced on arrival.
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

        var platforms = StationPlatforms.Of(paths, house);
        for (int i = 0; i < platforms.Count; i++)
        {
            var platform = platforms[i];
            // Face the longer part of the platform.
            var deck = platform.decks[0];
            bool backward = Vector3.Distance(deck.middle[0], platform.position) > Vector3.Distance(deck.middle[^1], platform.position);
            station.gates.Insert(i, new Gate { id = $"{houseId}:platform:{platform.number}", platform = platform, number = platform.number,
                position = platform.position, yaw = Quaternion.LookRotation(backward ? -platform.along : platform.along, Vector3.up).eulerAngles.y });
        }
        return station;
    }

    // ------------------------------------------------------------------
    // Markers.
    // ------------------------------------------------------------------

    private void Mark(PlatformDecks.Deck platform)
    {
        marked.Clear();
        foreach (var station in stations)
        {
            var own = platform == null ? null : station.gates.Find(gate => gate.platform != null && gate.platform.decks.Exists(deck => deck == platform
                || (deck.path == platform.path && Vector3.Distance(deck.middle[0], platform.middle[0]) < SameDeck)));
            if (own != null) marked.Add(own);
            else
                foreach (var gate in station.gates) if (gate.platform == null) marked.Add(gate);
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
            var listed = new HashSet<(int line, int stop)>();
            if (gate.platform != null)
                foreach (var service in gate.platform.services)
                {
                    var (line, stop) = (service.line.line_agent_id, service.bound);
                    if (!listed.Add((line, stop))) continue;
                    services.Add(new Dictionary<string, object> { ["line_id"] = line, ["stop_id"] = stop });
                    content.Append(',').Append(line).Append('>').Append(stop);
                }
            gates.Add(new Dictionary<string, object>
            {
                ["id"] = gate.id,
                ["kind"] = gate.platform != null ? "platform" : "exit",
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
