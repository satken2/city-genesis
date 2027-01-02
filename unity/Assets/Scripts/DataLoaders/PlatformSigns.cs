using System;
using System.Collections.Generic;
using GeneratedModels;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// What the boards of stations say, around the camera: the station's name and its neighbors, the lines at the platform, the next departures, and
/// posters with a firm of the city; and the marks on the floor where the doors of its trains stop. The boards themselves belong to the platform furniture
/// (<see cref="PlatformFurnishing"/>) and the station buildings (<see cref="StationFaces"/>), which have plain faces of their own. They stay visible where there is nothing to say, at a distance, and while
/// GraphicsConfig.SignText is off.
///
/// Everything comes from data held for drawing. Departures follow the clock the trains are drawn with, so a train arrives when the board says so.
/// Names are in the language of the city, like those in the streets.
/// </summary>
public sealed partial class PlatformSigns : MonoBehaviour
{
    private const float ScanInterval = .5f;
    private const float Range = 60f, RangeKept = 75f;      // Distance from the camera to a platform that gets and keeps its signs.
    private const float MarkRange = 35f;
    private const float FaceGap = .002f, FloorGap = .006f;
    private const int PixelsPerMeter = 440;
    private const float PosterStrip = .16f;                // Share of the poster pictures left plain for a name (build_platform_textures.py).
    private const float MarkInner = 1.02f, MarkLength = 1.5f, MarkWidth = .9f;   // From the platform edge: past the coping and the tactile paving.
    private const float EdgeToStand = .3f;                 // PlatformDecks keeps people this far from the edge.
    private const float DoorSpacing = 5f;                  // As the passengers at the doors (PedestrianManager.Transit).
    private const int BoardRows = 2, GuideRows = 3, MaxMarks = 12;
    // Pictures in MAT_PLATFORM_KIT, as in platform_layout.py: left, top, width and height of 2048.
    private static readonly Rect[] PosterPictures = { new(1028, 0, 332, 470), new(1366, 0, 332, 470), new(1704, 0, 332, 470) };
    private const float KitSize = 2048f;
    private static readonly Color PlainLine = new Color32(84, 96, 118, 255);

    private sealed class Phrases { public string bound, minutes, now; }

    /// <summary>Signs of one deck. They outlive the deck while its path is drawn again the same way.</summary>
    private sealed class View
    {
        public GroundAssembly faces, board, marks;
        public long content;
        public string departures, doors;
        public bool seen;

        public void Release()
        {
            foreach (var part in new[] { faces, board, marks })
                if (part != null) Destroy(part.gameObject);
        }
    }

    private static Dictionary<string, Phrases> phrases;
    private readonly Dictionary<(int path, Vector3 start, Vector3 end), View> views = new();
    private readonly Dictionary<int, List<StationPlatforms.Platform>> stations = new();
    private readonly List<(float distance, PlatformDecks.Deck deck)> near = new();
    private readonly List<double> phases = new();
    private PathManager paths;
    private float nextScan;
    private int session = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (FindAnyObjectByType<PlatformSigns>() == null) new GameObject("PlatformSigns").AddComponent<PlatformSigns>();
    }

    private void OnDestroy() => Clear();

    private void Update()
    {
        int current = TransitDataStore.Ensure().Session;
        if (session != current) { Clear(); session = current; }
        if (Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + ScanInterval;
        bool running = GraphicsConfig.SignText && GraphicsConfig.CloseModels && GraphicsConfig.DetailModels && CityDataCache.Instance != null
            && GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted();
        Scan(running ? Camera.main : null);
    }

    private void Clear()
    {
        foreach (var view in views.Values) view.Release();
        views.Clear();
        foreach (var view in houses.Values) view.Release();
        houses.Clear();
    }

    private void Scan(Camera camera)
    {
        foreach (var view in views.Values) view.seen = false;
        foreach (var view in houses.Values) view.seen = false;
        stations.Clear();
        near.Clear();
        if (paths == null) paths = FindAnyObjectByType<PathManager>();
        if (camera != null && paths != null)
        {
            Vector3 eye = camera.transform.position;
            foreach (var deck in PlatformDecks.All())
            {
                if (deck.signs.Count == 0) continue;
                float distance = Vector3.Distance(deck.Nearest(eye, out _, out _, out _), eye);
                if (distance <= (views.ContainsKey(KeyOf(deck)) ? RangeKept : Range)) near.Add((distance, deck));
            }
            near.Sort((a, b) => a.distance.CompareTo(b.distance));
            bool painted = false;
            foreach (var (distance, deck) in near) Show(deck, distance, ref painted);
            foreach (var faces in StationFaces.Shown)
                if (Vector3.Distance(faces.transform.position, eye) <= (houses.ContainsKey(faces) ? RangeKept : Range)) Show(faces, ref painted);
        }
        Discard(views);
        Discard(houses);

        static void Discard<T>(Dictionary<T, View> shown)
        {
            var gone = new List<T>();
            foreach (var (key, view) in shown)
            {
                if (view.seen) continue;
                view.Release();
                gone.Add(key);
            }
            foreach (var key in gone) shown.Remove(key);
        }
    }

    private static (int, Vector3, Vector3) KeyOf(PlatformDecks.Deck deck)
    {
        static Vector3 Round(Vector3 p) => new(Mathf.Round(p.x), Mathf.Round(p.y), Mathf.Round(p.z));
        return (deck.path, Round(deck.middle[0]), Round(deck.middle[^1]));
    }

    /// <summary>Bring one deck up to date. Only one deck per scan gets its boards painted, so arriving at a large station does not stall a frame.</summary>
    private void Show(PlatformDecks.Deck deck, float distance, ref bool painted)
    {
        var key = KeyOf(deck);
        if (!views.TryGetValue(key, out var view))
        {
            if (painted) return;
            views[key] = view = new View();
        }
        view.seen = true;
        var platform = PlatformOf(deck, out string station);
        long content = ContentOf(deck, platform, station);
        if (view.faces == null || view.faces.Lost || view.content != content)
        {
            if (painted) return;
            painted = true;
            if (view.faces != null) Destroy(view.faces.gameObject);
            view.content = content;
            view.faces = PaintFaces(deck, platform, station);
        }
        Departures(view, deck, platform);
        Doors(view, deck, distance <= MarkRange ? platform : null);
    }

    private StationPlatforms.Platform PlatformOf(PlatformDecks.Deck deck, out string station)
    {
        station = null;
        if (paths.GetPathData(deck.path)?.house_path_id is int id && paths.GetPathData(id) is PathSummary house && house.status == Constants.STATUS_ACTIVE)
        {
            station = house.name;
            var found = PlatformsOf(house).Find(platform => platform.decks.Contains(deck));
            if (found != null) return found;
        }
        return StationPlatforms.Alone(deck);
    }

    private List<StationPlatforms.Platform> PlatformsOf(PathSummary house)
    {
        if (!stations.TryGetValue(house.path_id, out var platforms)) stations[house.path_id] = platforms = StationPlatforms.Of(paths, house);
        return platforms;
    }

    private static long ContentOf(PlatformDecks.Deck deck, StationPlatforms.Platform platform, string station)
    {
        unchecked
        {
            long hash = 17;
            void Mix(int value) => hash = hash * 1099511628211L + value;
            Mix(station?.GetHashCode() ?? 0);
            Mix(CityInfoStore.Language?.GetHashCode() ?? 0);
            Mix(platform.number);
            foreach (var service in platform.services)
            {
                Mix(service.line.line_agent_id);
                Mix(service.line.name?.GetHashCode() ?? 0);
                Mix(service.line.line_color?.GetHashCode() ?? 0);
                foreach (int? stop in new int?[] { service.bound, service.behind, service.ahead }) Mix(stop is int node ? StationPlatforms.StopName(node)?.GetHashCode() ?? 1 : 0);
            }
            foreach (var sign in deck.signs) Mix(sign.center.GetHashCode());
            return hash;
        }
    }

    // ------------------------------------------------------------------
    // Boards.
    // ------------------------------------------------------------------

    private GroundAssembly PaintFaces(PlatformDecks.Deck deck, StationPlatforms.Platform platform, string station)
    {
        var view = GroundAssembly.Create(transform, "PlatformSigns");
        var images = new Dictionary<string, Material>();
        foreach (var sign in deck.signs)
        {
            foreach (var side in Sides(sign))
            {
                var material = Image(sign, side);
                if (material != null) AddQuad(view, side, material);
            }
        }
        view.gameObject.SetActive(true);
        return view;

        Material Image(PlatformDecks.Sign sign, Side side)
        {
            int width = Mathf.RoundToInt(side.width * PixelsPerMeter), height = Mathf.RoundToInt(side.height * PixelsPerMeter);
            switch (sign.face)
            {
                case "name":
                    if (string.IsNullOrEmpty(station)) return null;
                    var service = platform.services.Count > 0 ? platform.services[0] : null;
                    string ahead = service?.ahead is int next ? StationPlatforms.StopName(next) : null, behind = service != null ? StationPlatforms.StopName(service.behind) : null;
                    bool rightward = service != null && Vector3.Dot(service.travel, side.right) > 0f;
                    return Once(rightward ? "name>" : "name<", () => SignFacePainter.PaintStation(station, rightward ? behind : ahead, rightward ? ahead : behind,
                        service?.line.name, ColorOf(service), platform.number, width, height));
                case "guide":
                    var rows = Rows(platform);
                    return rows.Count == 0 && platform.number == 0 ? null : Once("guide", () => SignFacePainter.PaintPlatformGuide(platform.number, rows, width, height));
                case "board":
                    return null;                       // Changes all the time (Departures).
                case "plate":
                    return string.IsNullOrEmpty(station) ? null : Once("plate", () => SignFacePainter.PaintPost(station, width, height));
                default:
                    return Poster(sign, deck.path, width, height) is var (key, paint) ? Once(key, paint) : null;
            }
        }

        Material Once(string key, Func<RenderTexture> paint)
        {
            if (!images.TryGetValue(key, out var material)) images[key] = material = Painted(view, paint(), false);
            return material;
        }
    }

    /// <summary>A poster of a firm near the station, as what identifies its picture and how to paint it. Null for other boards, and where there is no firm.</summary>
    private static (string key, Func<RenderTexture> paint)? Poster(PlatformDecks.Sign sign, int seed, int width, int height)
    {
        if (!sign.face.StartsWith("poster", StringComparison.Ordinal) || !int.TryParse(sign.face.Substring("poster".Length), out int picture)
            || picture >= PosterPictures.Length) return null;
        var firm = SignBoards.Firm(new Vector2(sign.center.x, sign.center.z), seed * 31 + picture);
        var kit = RoadPath.GetOrCreateRoadMaterialByName("MAT_PLATFORM_KIT");
        if (firm == null || kit == null) return null;
        Rect at = PosterPictures[picture];
        var uv = new Rect(at.x / KitSize, 1f - at.yMax / KitSize, at.width / KitSize, at.height / KitSize);
        return ($"{picture}|{firm.name}", () => SignFacePainter.PaintPoster(kit.GetTexture("_BaseMap"), uv, firm.name, PosterStrip, width, height));
    }

    private static List<(Color, string, string)> Rows(StationPlatforms.Platform platform)
    {
        var rows = new List<(Color, string, string)>();
        var listed = new HashSet<(int, int)>();
        foreach (var service in platform.services)
            if (rows.Count < GuideRows && listed.Add((service.line.line_agent_id, service.bound)))
                rows.Add((ColorOf(service), service.line.name, Bound(service)));
        return rows;
    }

    private static string Bound(StationPlatforms.Service service)
        => StationPlatforms.StopName(service.bound) is { Length: > 0 } name ? string.Format(Say().bound, name) : null;

    private static Color ColorOf(StationPlatforms.Service service) => ColorOf(service?.line);

    private static Color ColorOf(TransitLineSummary line)
        => TransitLivery.Parse(line?.line_color) is Color32 color ? new Color32(color.r, color.g, color.b, 255) : PlainLine;

    private static Phrases Say()
    {
        phrases ??= JsonConvert.DeserializeObject<Dictionary<string, Phrases>>(Resources.Load<TextAsset>("Config/station_signs").text);
        return CityInfoStore.Language != null && phrases.TryGetValue(CityInfoStore.Language, out var own) ? own : phrases["en"];
    }

    // ------------------------------------------------------------------
    // Departures.
    // ------------------------------------------------------------------

    private void Departures(View view, PlatformDecks.Deck deck, StationPlatforms.Platform platform)
    {
        var trains = new List<(StationPlatforms.Service, int)>();
        foreach (var service in platform.services) trains.Add((service, 0));
        Departures(view, deck.signs, trains, BoardRows);
    }

    /// <param name="trains">Each with the number of its platform, or 0 to leave it out.</param>
    private void Departures(View view, List<PlatformDecks.Sign> signs, List<(StationPlatforms.Service service, int number)> trains, int lines)
    {
        var transit = TransitVehicleManager.Instance;
        if (transit == null || !signs.Exists(IsBoard)) return;
        var next = new List<(double wait, StationPlatforms.Service service, int number)>();
        foreach (var (service, number) in trains)
        {
            if (!transit.TryGetLine(service.line.line_agent_id, out var motion, out _, out _)
                || !transit.TryGetTrainPhases(service.line.line_agent_id, phases, out double cycle)) continue;
            motion.Service(service.arrival, phases, cycle, transit.Clock, out double arriving, out _, out _, out bool dwelling);
            next.Add((dwelling ? 0 : arriving - transit.Clock, service, number));
        }
        next.Sort((a, b) => a.wait.CompareTo(b.wait));
        var rows = new List<(Color, string, string, string, int)>();
        string departures = "";
        for (int i = 0; i < Mathf.Min(lines, next.Count); i++)
        {
            var (wait, service, number) = next[i];
            int minutes = (int)Math.Ceiling(wait / 60);
            string time = minutes <= 0 ? Say().now : string.Format(Say().minutes, minutes);
            rows.Add((ColorOf(service), service.line.name, StationPlatforms.StopName(service.bound), time, number));
            departures += $"{service.line.line_agent_id}|{service.line.name}|{service.bound}|{time}|{number}|";
        }
        if (view.board != null && !view.board.Lost && view.departures == departures) return;
        view.departures = departures;
        if (view.board != null) Destroy(view.board.gameObject);
        view.board = null;
        if (rows.Count == 0) return;
        view.board = GroundAssembly.Create(transform, "PlatformDepartures");
        Material material = null;
        foreach (var sign in signs)
        {
            if (!IsBoard(sign)) continue;
            foreach (var side in Sides(sign))
            {
                material ??= Painted(view.board, SignFacePainter.PaintDepartures(rows, lines, Mathf.RoundToInt(side.width * PixelsPerMeter), Mathf.RoundToInt(side.height * PixelsPerMeter)), false, 2f);
                if (material != null) AddQuad(view.board, side, material);
            }
        }
        view.board.gameObject.SetActive(true);

        static bool IsBoard(PlatformDecks.Sign sign) => sign.face.StartsWith("board", StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------
    // Marks at the doors.
    // ------------------------------------------------------------------

    /// <summary>Mark the doors of the longest train calling at each edge. Null for platform takes the marks away.</summary>
    private void Doors(View view, PlatformDecks.Deck deck, StationPlatforms.Platform platform)
    {
        // An island has a track on either side.
        var longest = new SortedDictionary<int, StationPlatforms.Service>();
        if (platform != null)
            foreach (var service in platform.services)
            {
                Vector3 train = service.cars[service.cars.Length / 2], stand = deck.Nearest(train, out _, out _, out Vector3 along);
                int edge = Vector3.Dot(Vector3.Cross(Vector3.up, along), stand - train) < 0f ? -1 : 1;
                if (!longest.TryGetValue(edge, out var other) || service.cars.Length > other.cars.Length) longest[edge] = service;
            }
        Vector3 eye = Camera.main != null ? Camera.main.transform.position : default;
        var doors = new List<(Vector3 door, string label, Color color)>();
        string content = "";
        foreach (var service in longest.Values)
        {
            if (!TransitVehicleManager.Instance.TryGetLine(service.line.line_agent_id, out _, out _, out float length)) continue;
            content += $"{service.line.line_agent_id}|{service.line.line_color}|{service.arrival.Step}|";
            int perCar = Mathf.Max(1, Mathf.RoundToInt(length / DoorSpacing));
            for (int car = 0; car < service.cars.Length; car++)
                for (int i = 0; i < perCar; i++)
                {
                    Vector3 door = service.cars[car] + service.directions[car] * ((.5f - (i + .5f) / perCar) * length);
                    if (Utils.XZDistanceSquared(door, eye) <= MarkRange * MarkRange) doors.Add((door, $"{car + 1}-{i + 1}", ColorOf(service)));
                }
        }
        doors.Sort((a, b) => Utils.XZDistanceSquared(a.door, eye).CompareTo(Utils.XZDistanceSquared(b.door, eye)));
        if (doors.Count > MaxMarks) doors.RemoveRange(MaxMarks, doors.Count - MaxMarks);
        doors.Sort((a, b) => a.door.x != b.door.x ? a.door.x.CompareTo(b.door.x) : a.door.z.CompareTo(b.door.z));
        foreach (var (door, label, _) in doors) content += $"{label}@{door.x:F0},{door.z:F0};";
        if (view.doors == content && (view.marks == null || !view.marks.Lost)) return;
        view.doors = content;
        if (view.marks != null) Destroy(view.marks.gameObject);
        view.marks = null;
        if (doors.Count == 0) return;
        view.marks = GroundAssembly.Create(transform, "PlatformDoors");
        foreach (var (door, label, color) in doors)
        {
            Vector3 stand = deck.Nearest(door, out _, out float beyond, out Vector3 along);
            Vector3 inward = Vector3.ProjectOnPlane(stand - door, Vector3.up);
            if (beyond > .5f || inward.sqrMagnitude < 1e-4f) continue;
            // Square to the platform, whichever way the nearest point leans.
            Vector3 across = Vector3.Cross(Vector3.up, along);
            inward = across * Mathf.Sign(Vector3.Dot(across, inward));
            Vector3 center = stand + inward * (MarkInner - EdgeToStand + MarkLength * .5f);
            if (Vector3.Distance(deck.Nearest(center, out _, out _, out _), center) > MarkLength * .5f) continue;
            center.y = stand.y + FloorGap;
            var image = SignFacePainter.PaintBoarding(label, color, 168, 280);
            var material = Painted(view.marks, image, true);
            if (material == null) return;
            // Read by someone facing the track.
            AddQuad(view.marks, new Side { center = center, normal = Vector3.up, right = Vector3.Cross(Vector3.up, -inward), up = -inward, width = MarkWidth, height = MarkLength }, material);
        }
        view.marks.gameObject.SetActive(true);
    }

    // ------------------------------------------------------------------
    // Faces.
    // ------------------------------------------------------------------

    private struct Side
    {
        public Vector3 center, normal, right, up;          // right is to the right of someone reading it.
        public float width, height;
    }

    private static IEnumerable<Side> Sides(PlatformDecks.Sign sign)
    {
        Vector3 axis = sign.rotation * (sign.sideways ? Vector3.right : Vector3.forward);
        float thickness = sign.sideways ? sign.size.x : sign.size.z;
        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 normal = axis * s;
            yield return new Side
            {
                center = sign.center + normal * (thickness * .5f + FaceGap), normal = normal, right = Vector3.Cross(Vector3.up, -normal), up = Vector3.up,
                width = sign.sideways ? sign.size.z : sign.size.x, height = sign.size.y,
            };
        }
    }

    private static Material Painted(GroundAssembly view, RenderTexture image, bool cutOut, float glow = 1f)
    {
        if (image == null) return null;
        var material = new Material(cutOut ? GroundModels.LetterBase : GroundModels.SignBase);
        material.SetTexture("_BaseMap", image);
        material.SetTexture("_EmissionMap", image);
        // Floor paint reflects light and has none of its own.
        material.SetColor("_EmissionColor", cutOut ? Color.black : material.GetColor("_EmissionColor") * glow);
        view.Own(material);
        view.Own(image);
        return material;
    }

    private static void AddQuad(GroundAssembly view, Side side, Material material)
    {
        Vector3 x = side.right * (side.width * .5f), y = side.up * (side.height * .5f);
        var mesh = new Mesh { name = "PlatformSign" };
        mesh.SetVertices(new[] { -x - y, -x + y, x + y, x - y });
        mesh.SetNormals(new[] { side.normal, side.normal, side.normal, side.normal });
        mesh.SetUVs(0, new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) });
        mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
        mesh.RecalculateBounds();
        view.Own(mesh);
        var face = new GameObject("Face");
        face.transform.SetParent(view.transform, false);
        face.transform.position = side.center;
        face.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = face.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }
}
