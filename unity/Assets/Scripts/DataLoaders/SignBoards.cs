using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Close-range faces of placed signs, decided only from data already held for drawing (CityDataCache, the resident road graph
/// and ZoneManager), so signs never ask the core. Guide signs (faces PROP_SIGN_BLUE / PROP_SIGN_GREEN) name the districts
/// beyond the next crossing of named roads ahead; billboards (face PROP_BILLBOARD) show a firm near the sign.
/// A sign whose content cannot be decided keeps the model's fixed image, as does every sign while GraphicsConfig.SignText is off.
/// Faces are painted by SignFacePainter and shared by content.
/// </summary>
public static class SignBoards
{
    public enum Kind { None, GuideBlue, GuideGreen, Billboard }

    /// <summary>One placed sign at close range, in saved coordinates.</summary>
    public sealed class Sign
    {
        public readonly int id;
        public readonly Vector2 position;
        public readonly float rotation;

        public Sign(int id, Vector2 position, float rotation)
        {
            this.id = id;
            this.position = position;
            this.rotation = rotation;
        }
    }

    /// <summary>What a face shows. Faces with equal keys share one painted texture.</summary>
    public sealed class Content
    {
        public Kind kind;
        public string key;
        public int distance;                            // Guide: meters from the sign to the junction.
        public readonly string[] arms = new string[3];  // Guide: left, straight, right. Null is no arm; "" is an arm without a district.
        public string name;                             // Billboard: firm name.
        public int palette;                             // Billboard: SignFacePainter color pair.
    }

    private const float JunctionRange = 500f;
    private const float JunctionLateral = 20f;          // Sideways offset allowed between the sign and the junction: half of a wide road plus the sign's overhang.
    private const float DestinationStep = 100f;
    private const float DestinationRange = 3000f;
    private const float BillboardRange = 2000f;
    private const float RetrySeconds = 2f;              // Undecided content is retried: the junction may not be resident yet.
    private const int MaxFaces = 12;                    // About 2.8 MB each.
    private const int ResolvesPerFrame = 4;
    private const int PaintsPerFrame = 1;
    private static readonly float[] ArmAngles = { 90f, 0f, -90f };

    private sealed class Entry
    {
        public Kind kind;
        public Vector2 position;
        public float rotation;
        public int cityRevision, zoneRevision;
        public float expires;
        public Content content;
    }

    private sealed class Face
    {
        public RenderTexture texture;
        public MaterialPropertyBlock block;
        public int lastFrame;
    }

    private static readonly Dictionary<int, Entry> entries = new();
    private static readonly Dictionary<string, Face> faces = new();
    private static readonly HashSet<string> unpaintable = new();
    private static int frame = -1, resolves, paints;

    static SignBoards() => AssetPackStore.CityChanging += Clear;

    public static Kind KindOf(string material) => material switch
    {
        "PROP_SIGN_BLUE" => Kind.GuideBlue,
        "PROP_SIGN_GREEN" => Kind.GuideGreen,
        "PROP_BILLBOARD" => Kind.Billboard,
        _ => Kind.None,
    };

    /// <summary>Properties replacing this sign's face image, or null to draw the model's fixed image.</summary>
    public static MaterialPropertyBlock Properties(Sign sign, Kind kind)
    {
        if (!GraphicsConfig.SignText) return null;
        if (frame != Time.frameCount) { frame = Time.frameCount; resolves = 0; paints = 0; }
        var content = ContentOf(sign, kind);
        if (content == null || unpaintable.Contains(content.key)) return null;
        if (faces.TryGetValue(content.key, out var face)) { face.lastFrame = frame; return face.block; }
        if (paints >= PaintsPerFrame || !MakeRoom()) return null;
        paints++;
        var texture = SignFacePainter.Paint(content);
        if (texture == null) { unpaintable.Add(content.key); return null; }
        face = new Face { texture = texture, block = new MaterialPropertyBlock(), lastFrame = frame };
        face.block.SetTexture("_BaseMap", texture);
        face.block.SetTexture("_MainTex", texture);
        faces.Add(content.key, face);
        return face.block;
    }

    public static void Clear()
    {
        foreach (var face in faces.Values) Release(face);
        faces.Clear();
        entries.Clear();
        unpaintable.Clear();
    }

    private static Content ContentOf(Sign sign, Kind kind)
    {
        int cityRevision = CityDataCache.Instance != null ? CityDataCache.Instance.Revision : 0;
        int zoneRevision = ZoneManager.Instance != null ? ZoneManager.Instance.ZoneRevision : 0;
        entries.TryGetValue(sign.id, out var entry);
        if (entry != null && entry.kind == kind && entry.position == sign.position && entry.rotation == sign.rotation
            && entry.cityRevision == cityRevision && entry.zoneRevision == zoneRevision && Time.unscaledTime < entry.expires)
            return entry.content;
        // Over the budget, keep showing the previous content of a sign that only had its data revised.
        if (resolves >= ResolvesPerFrame) return entry != null && entry.kind == kind ? entry.content : null;
        resolves++;
        var content = kind == Kind.Billboard ? Billboard(sign) : Guide(sign, kind);
        entries[sign.id] = new Entry
        {
            kind = kind, position = sign.position, rotation = sign.rotation,
            cityRevision = cityRevision, zoneRevision = zoneRevision,
            expires = content != null ? float.PositiveInfinity : Time.unscaledTime + RetrySeconds,
            content = content,
        };
        return content;
    }

    /// <summary>
    /// The nearest junction ahead of a reader facing the sign where a named road other than the approach road's own crosses,
    /// with arrows only along named roads (the approach road's continuation counts when it is named). Each arrow names
    /// the first district other than the approach road's along its initial direction. Turns follow the road markings' rules.
    /// </summary>
    private static Content Guide(Sign sign, Kind kind)
    {
        var cache = CityDataCache.Instance;
        var connected = RoadMarkingRules.ConnectedPaths;
        if (cache == null || connected == null || ZoneManager.Instance == null) return null;
        // The face is the model's +Z, so a reader travels toward its -Z.
        Vector3 back = Quaternion.Euler(0f, sign.rotation, 0f) * Vector3.back;
        var forward = new Vector2(back.x, back.z).normalized;
        var candidates = new List<(float distance, int node, Vector2 position)>();
        var range = new Rect(sign.position.x - JunctionRange, sign.position.y - JunctionRange, JunctionRange * 2f, JunctionRange * 2f);
        foreach (var node in cache.NodesIn(range))
        {
            if (node.position == null || node.position.Length < 3) continue;
            var position = new Vector2(node.position[0], node.position[2]);
            var offset = position - sign.position;
            float distance = Vector2.Dot(offset, forward);
            if (distance <= 0f || distance > JunctionRange || Mathf.Abs(offset.x * forward.y - offset.y * forward.x) > JunctionLateral) continue;
            candidates.Add((distance, node.node_id, position));
        }
        candidates.Sort((a, b) => a.distance.CompareTo(b.distance));

        var directions = new Vector2?[3];
        foreach (var candidate in candidates)
        {
            var roads = connected(candidate.node).FindAll(p => RoadMarkingRules.IsRoad(p) && p.status == Constants.STATUS_ACTIVE);
            if (roads.Count < 3 || !NamedArms(roads, candidate.node, forward, directions, out int approachZone)) continue;
            var content = new Content { kind = kind, distance = Mathf.Max(50, Mathf.RoundToInt(candidate.distance / 50f) * 50) };
            for (int arm = 0; arm < 3; arm++)
                if (directions[arm] is Vector2 direction) content.arms[arm] = Destination(candidate.position, direction, approachZone) ?? "";
            content.key = $"{kind}|{content.distance}|{Encode(content.arms[0])}|{Encode(content.arms[1])}|{Encode(content.arms[2])}";
            return content;
        }
        return null;
    }

    private static bool Named(PathSummary road) => road.road_id is int id && id > 0;

    /// <summary>
    /// Fill directions (left, straight, right) with the enterable named roads at the junction, keeping per arm the road closest
    /// to the arm's angle. False when no named road other than the approach road's own crosses here.
    /// </summary>
    private static bool NamedArms(List<PathSummary> roads, int junction, Vector2 forward, Vector2?[] directions, out int approachZone)
    {
        System.Array.Clear(directions, 0, directions.Length);
        var deviations = new[] { float.MaxValue, float.MaxValue, float.MaxValue };
        var armRoads = new List<int>();
        PathSummary approach = null;
        float approachAngle = 0f;
        foreach (var road in roads)
        {
            var outward = RoadMarkingRules.Outward(road, junction);
            float angle = Vector2.SignedAngle(forward, outward);
            var turn = RoadMarkingRules.Turn(forward, outward);
            if (turn == RoadMarkingTurns.None)
            {
                if (Mathf.Abs(angle) > approachAngle) { approachAngle = Mathf.Abs(angle); approach = road; }
                continue;
            }
            if (!Named(road) || !VehicleManager.DirectionAllowsEntry(road.travel_direction, road.start_node_id == junction)) continue;
            armRoads.Add(road.road_id.Value);
            int arm = turn == RoadMarkingTurns.Left ? 0 : turn == RoadMarkingTurns.Straight ? 1 : 2;
            float deviation = Mathf.Abs(Mathf.DeltaAngle(angle, ArmAngles[arm]));
            if (deviation >= deviations[arm]) continue;
            deviations[arm] = deviation;
            directions[arm] = outward;
        }
        approachZone = approach != null ? approach.zone_id : Constants.VALUE_NONE;
        int approachRoad = approach != null && Named(approach) ? approach.road_id.Value : Constants.VALUE_NONE;
        return armRoads.Exists(id => id != approachRoad);
    }

    private static string Encode(string arm) => arm == null ? "\u0001" : arm;

    private static string Destination(Vector2 origin, Vector2 direction, int exclude)
    {
        var zones = ZoneManager.Instance;
        for (float distance = DestinationStep; distance <= DestinationRange; distance += DestinationStep)
        {
            var point = origin + direction * distance;
            int zone = zones.GetZoneIdAtPoint(new Vector3(point.x, 0f, point.y));
            if (zone == Constants.VALUE_NONE || zone == exclude) continue;
            if (zones.GetAllZones().TryGetValue(zone, out var data) && !string.IsNullOrEmpty(data.name)) return data.name;
        }
        return null;
    }

    /// <summary>
    /// A firm with its own building within range, fixed per sign. The city copy holds only buildings, so tenant firms
    /// (shops, offices) are not candidates.
    /// </summary>
    private static Content Billboard(Sign sign)
    {
        var firm = Firm(sign.position, sign.id);
        if (firm == null) return null;
        int palette = (int)(unchecked((uint)firm.agent_id * 2246822519u) % (uint)SignFacePainter.PaletteCount);
        return new Content { kind = Kind.Billboard, name = firm.name, palette = palette, key = $"{Kind.Billboard}|{palette}|{firm.name}" };
    }

    /// <summary>One of the firms with a building of their own around a place, the same for the same seed. Null where there is none.</summary>
    public static BuildingSummary Firm(Vector2 position, int seed)
    {
        var cache = CityDataCache.Instance;
        if (cache == null) return null;
        var range = new Rect(position.x - BillboardRange, position.y - BillboardRange, BillboardRange * 2f, BillboardRange * 2f);
        var firms = cache.BuildingsIn(range).FindAll(b =>
        {
            if (b.type != Constants.TYPE_STANDARD || b.public_facility || b.status != Constants.STATUS_ACTIVE || string.IsNullOrEmpty(b.name)) return false;
            var center = b.centerPointArray;
            return center != null && center.Length >= 2 && (new Vector2(center[0], center[1]) - position).sqrMagnitude <= BillboardRange * BillboardRange;
        });
        if (firms.Count == 0) return null;
        firms.Sort((a, b) => a.agent_id.CompareTo(b.agent_id));
        return firms[(int)(unchecked((uint)seed * 2654435761u) % (uint)firms.Count)];
    }

    /// <summary>Free the least recently drawn face when full. False when every face was drawn this frame.</summary>
    private static bool MakeRoom()
    {
        if (faces.Count < MaxFaces) return true;
        string oldest = null;
        int oldestFrame = frame;
        foreach (var pair in faces)
        {
            if (pair.Value.lastFrame >= oldestFrame) continue;
            oldestFrame = pair.Value.lastFrame;
            oldest = pair.Key;
        }
        if (oldest == null) return false;
        Release(faces[oldest]);
        faces.Remove(oldest);
        return true;
    }

    private static void Release(Face face)
    {
        if (face.texture == null) return;
        face.texture.Release();
        if (Application.isPlaying) Object.Destroy(face.texture);
        else Object.DestroyImmediate(face.texture);
    }
}
