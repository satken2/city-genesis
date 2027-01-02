using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Platforms as passengers know them, put together from the drawn decks (<see cref="PlatformDecks"/>). A platform is one however many tracks border it
/// and however many paths and drawn sections it is split into. Those of a station are numbered in the order its passage crosses them, which is not
/// city data. Trains are known once the geometry of their line is loaded.
/// </summary>
public static class StationPlatforms
{
    private const float TrackReach = 2.5f;            // From the center of a train to the walkable part of the platform it stands at.
    private const float ContinueGap = 1.5f;           // Between the ends of decks that form one platform.
    private const float SameCrossing = 1f;            // Decks crossed this close to each other are the same platform.

    /// <summary>A line calling at a platform. Stops are node IDs. A line that turns back here has no next stop ahead.</summary>
    public sealed class Service
    {
        public TransitLineSummary line;
        public TransitMotionClock.StopArrival arrival;
        public int bound;                             // Where its trains head: the terminal, or the next stop on lines that never reverse.
        public int behind;
        public int? ahead;
        public Vector3 travel;                        // Direction of the arriving train.
        public Vector3[] cars, directions;            // Centers of the standing cars, the leading one first.
    }

    public sealed class Platform
    {
        public int number;                            // 0 without a station house.
        public Vector3 position;                      // Where the passage arrives.
        public Vector3 along;
        public float order;
        public readonly List<PlatformDecks.Deck> decks = new();
        public readonly List<Service> services = new();
    }

    /// <summary>The platforms of a station house, in order.</summary>
    public static List<Platform> Of(PathManager paths, PathSummary house)
    {
        var members = new List<PlatformDecks.Deck>();
        foreach (var deck in PlatformDecks.All())
            if (paths.GetPathData(deck.path)?.house_path_id == house.path_id) members.Add(deck);
        var platforms = new List<Platform>();
        var passage = StationHousePath.PathAnchorPoints2D(house);
        foreach (var deck in members)
        {
            if (!Cross(passage, deck, out float order, out Vector3 point, out Vector3 along)) continue;
            var same = platforms.Find(other => Vector3.Distance(other.position, point) < SameCrossing);
            if (same != null) { same.decks.Add(deck); continue; }
            var platform = new Platform { position = point, along = along, order = order };
            platform.decks.Add(deck);
            platforms.Add(platform);
        }
        platforms.Sort((a, b) => a.order.CompareTo(b.order));
        for (int i = 0; i < platforms.Count; i++)
        {
            platforms[i].number = i + 1;
            Continue(platforms[i], members);
        }
        CollectServices(platforms, path => paths.GetPathData(path)?.house_path_id == house.path_id);
        return platforms;
    }

    /// <summary>The platform of a deck outside any station.</summary>
    public static Platform Alone(PlatformDecks.Deck deck)
    {
        var platform = new Platform { position = deck.middle[0] };
        platform.decks.Add(deck);
        CollectServices(new List<Platform> { platform }, path => path == deck.path);
        return platform;
    }

    /// <summary>Name of a stop: the station its platform belongs to. Null for stops outside stations.</summary>
    public static string StopName(int node)
    {
        var store = TransitDataStore.Instance;
        var cache = CityDataCache.Instance;
        if (store == null || cache == null) return null;
        foreach (var line in store.Lines)
        {
            var stop = line?.stop_points?.Find(point => point.node_id == node);
            if (stop?.station_path_id == null) continue;
            return cache.TryGetPath(stop.station_path_id.Value, out var path) && path.house_path_id is int house && cache.TryGetPath(house, out var station)
                ? station.name : null;
        }
        return null;
    }

    /// <summary>Where the passage crosses the middle of a platform. A passage may end on a platform before its middle, so both ends reach on.</summary>
    private static bool Cross(List<Vector2> passage, PlatformDecks.Deck deck, out float order, out Vector3 point, out Vector3 along)
    {
        order = 0f;
        point = along = default;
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
                along = Vector3.ProjectOnPlane(deck.middle[k] - deck.middle[k - 1], Vector3.up).normalized;
                order = walked + Vector2.Dot(new Vector2(point.x, point.z) - a, step);
                return true;
            }
            walked += length;
        }
        return false;
    }

    /// <summary>Add the decks that carry on from a platform's ends.</summary>
    private static void Continue(Platform platform, List<PlatformDecks.Deck> members)
    {
        static bool Near(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < ContinueGap;
        for (int i = 0; i < platform.decks.Count; i++)
        {
            Vector3 start = platform.decks[i].middle[0], end = platform.decks[i].middle[^1];
            foreach (var deck in members)
                if (!platform.decks.Contains(deck)
                    && (Near(deck.middle[0], start) || Near(deck.middle[0], end) || Near(deck.middle[^1], start) || Near(deck.middle[^1], end)))
                    platform.decks.Add(deck);
        }
    }

    /// <summary>A train belongs to the platforms beside the place where it stops.</summary>
    private static void CollectServices(List<Platform> platforms, System.Predicate<int> isMember)
    {
        var transit = TransitVehicleManager.Instance;
        var store = TransitDataStore.Instance;
        if (transit == null || store == null || platforms.Count == 0) return;
        foreach (var line in store.Lines)
        {
            if (line?.journeys == null || !transit.TryGetLine(line.line_agent_id, out var motion, out int cars, out _)) continue;
            foreach (var arrival in motion.Arrivals)
            {
                if (!isMember(motion.Steps[arrival.Step].path_id)) continue;
                Vector3[] positions = new Vector3[cars], directions = new Vector3[cars];
                if (!transit.TrySampleStop(line.line_agent_id, arrival.Step, positions, directions)) continue;
                int journey = motion.JourneyIndices[arrival.Step];
                var next = line.journeys[(journey + 1) % line.journeys.Count];
                var service = new Service
                {
                    line = line, arrival = arrival, behind = line.journeys[journey].from_stop_id, ahead = next.turnback ? null : next.to_stop_id,
                    bound = TransitVehicleManager.Terminal(line.journeys, journey, true) ?? next.to_stop_id,
                    travel = directions[cars / 2], cars = positions, directions = directions,
                };
                foreach (var platform in platforms)
                    if (IsBeside(platform, positions[cars / 2])) platform.services.Add(service);
            }
        }
    }

    private static bool IsBeside(Platform platform, Vector3 train)
    {
        foreach (var deck in platform.decks)
        {
            Vector3 edge = deck.Nearest(train, out _, out _, out _);
            if (Utils.XZDistanceSquared(edge, train) <= TrackReach * TrackReach && Mathf.Abs(edge.y - train.y) <= TrackReach) return true;
        }
        return false;
    }
}
