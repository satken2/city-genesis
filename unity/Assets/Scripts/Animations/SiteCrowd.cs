using System;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// People on a shown building's site, along the lines its model marks (<see cref="BuildingMotionParts.Crowd"/>): walking back and forth,
/// queueing and moving up, or standing about. A line is full at full operation and the number of people follows the operation rate,
/// the rule the window lights and smoke use. Poses come from the clock, so nothing is stored and a building shown again finds
/// its people where the clock puts them. They are drawn with the road pedestrians (<see cref="PedestrianFigures"/>), so the
/// pedestrian setting hides them as well.
///
/// The component also publishes how the building's visitors look (visitor markers) to the road pedestrians at its entrances,
/// whether or not the animation plays.
/// </summary>
public sealed class SiteCrowd : BuildingAnimation, PedestrianFigures.ISource
{
    private const float PERSON = 1.7f;
    private const float WALK_SPACING = 4f;       // Line length per walker at full operation (m).
    private const float STAND_SPACING = 2f;      // Line length per standing person at full operation (m).
    private const float QUEUE_SPACING = .8f;     // Gap between people in a queue (m).
    private const float WALK_SPREAD = .6f;       // Half-width across the line that walkers keep within (m).
    private const float STAND_SPREAD = 1.2f;
    private const float PLAZA_SECONDS = 20f;    // 乗車・降車の各流れが駅前に見える時間の目安。
    private const float QUEUE_SPREAD = .1f;
    private const float WALK_SPEED_JITTER = .25f;
    private const float QUEUE_TURN = 9f;         // Seconds between people leaving the head of a queue.
    private const float QUEUE_STEP = 1.6f;       // Seconds the queue takes to move up one place.
    private const float STAY_MIN = 20f, STAY_MAX = 50f;   // Seconds a standing person stays before someone else takes a place.
    private const float FADE = .4f;              // Seconds people take to appear and disappear.
    private const int VARIANTS = 16;
    private const uint SALT_SPEED = 0x1B873593u, SALT_PHASE = 0xCC9E2D51u, SALT_WAY = 0x85EBCA6Bu, SALT_SIDE = 0xC2B2AE35u,
        SALT_ALONG = 0x27D4EB2Fu, SALT_FACING = 0x165667B1u, SALT_STAY = 0xD3A2646Cu, SALT_VARIANT = 0xFD7046C5u,
        SALT_GAIT = 0x9E3779B1u;

    private struct Line
    {
        public BuildingMotionParts.CrowdKind kind;
        public string set;
        public Vector3 a, b, side;   // World ends and the horizontal unit vector across the line.
        public float length;
        public int count;
    }

    private Line[] lines;
    private Renderer body;
    private bool drawing;
    private int[] stationSlots;
    private int passengers;
    public bool? StationEnd { get; private set; }

    protected override float MovingSize => PERSON;

    private static SiteCrowd Create(GameObject building, BuildingMotionParts parts)
    {
        var crowd = building.AddComponent<SiteCrowd>();
        crowd.body = building.GetComponentInChildren<Renderer>();
        crowd.lines = new Line[parts.Crowds.Count];
        for (int i = 0; i < parts.Crowds.Count; i++)
        {
            BuildingMotionParts.Crowd marker = parts.Crowds[i];
            Vector3 a = building.transform.TransformPoint(marker.A), b = building.transform.TransformPoint(marker.B);
            Vector3 along = Vector3.ProjectOnPlane(b - a, Vector3.up);
            crowd.lines[i] = new Line { kind = marker.Kind, set = marker.Set, a = a, b = b, length = Vector3.Distance(a, b),
                side = along.sqrMagnitude > 1e-6f ? Vector3.Cross(Vector3.up, along).normalized : Vector3.right };
        }
        return crowd;
    }

    public static void Attach(GameObject building, BuildingMotionParts parts, BuildingSummary record)
    {
        if (parts == null || record == null || (parts.Crowds.Count == 0 && parts.Visitors.Count == 0)) return;
        var crowd = Create(building, parts);
        if (parts.Visitors.Count > 0)
        {
            // Shares beyond the whole visitors are scaled down together, keeping their proportions.
            float total = 0;
            foreach (var look in parts.Visitors) total += look.Share;
            var looks = new PedestrianFigures.Look[parts.Visitors.Count];
            for (int i = 0; i < looks.Length; i++)
                looks[i] = new PedestrianFigures.Look(parts.Visitors[i].Set, parts.Visitors[i].Share / Mathf.Max(1f, total));
            PedestrianFigures.SetVisitors(record.agent_id, crowd, looks);
        }
        crowd.Begin(record.agent_id);
    }

    public static void AttachStation(GameObject house, BuildingMotionParts parts, int seed, bool atEnd)
    {
        var crowd = Create(house, parts);
        crowd.StationEnd = atEnd;
        // 短い玄関にも一人は通れる。空いている間は各線に一人ずつ、歩行と待ち合わせを交互に埋める。
        var walk = new List<int>();
        var wait = new List<int>();
        for (int rank = 0; ; rank++)
        {
            int before = walk.Count + wait.Count;
            for (int i = 0; i < crowd.lines.Length; i++)
            {
                Line line = crowd.lines[i];
                if (rank >= Mathf.Max(1, Mathf.RoundToInt(Capacity(line)))) continue;
                (line.kind == BuildingMotionParts.CrowdKind.Walk ? walk : wait).Add(i);
            }
            if (before == walk.Count + wait.Count) break;
        }
        crowd.stationSlots = new int[walk.Count + wait.Count];
        int next = 0;
        for (int i = 0; i < Mathf.Max(walk.Count, wait.Count); i++)
        {
            if (i < walk.Count) crowd.stationSlots[next++] = walk[i];
            if (i < wait.Count) crowd.stationSlots[next++] = wait[i];
        }
        crowd.Begin(seed);
    }

    /// <summary>歩道に最も近い歩行線の広場側 b を経由し、改札側 a まで歩く。</summary>
    public bool TryEntrance(Vector3 sidewalk, out Vector3 via, out Vector3 door)
    {
        via = door = default;
        float best = float.PositiveInfinity;
        foreach (var line in lines)
        {
            if (line.kind != BuildingMotionParts.CrowdKind.Walk) continue;
            float d = Utils.XZDistanceSquared(line.b, sidewalk);
            if (d >= best) continue;
            best = d;
            via = line.b;
            door = line.a;
        }
        return best < float.PositiveInfinity;
    }

    // 駅はパスなので建物台帳への照会や常駐登録をせず、表示範囲内の乗降客と一緒に描く。
    public void AddPassengers(PedestrianFigures figures, float boardingsPerSecond)
    {
        if (boardingsPerSecond <= 0) return;
        // 乗車実績の少ない駅でも、利用のない駅と見分けられるようにする。
        int count = Mathf.Clamp(Mathf.RoundToInt(2 * boardingsPerSecond * PLAZA_SECONDS), 1, stationSlots.Length);
        while (passengers < count) lines[stationSlots[passengers++]].count++;
        while (passengers > count) lines[stationSlots[--passengers]].count--;
        AddFigures(figures);
    }

    protected override void Refresh()
    {
        if (StationEnd.HasValue) return;
        float rate = 0f;
        if (Playing && CityDataCache.Instance != null && CityDataCache.Instance.TryGetBuilding(Seed, out BuildingSummary record))
            rate = BuildingMotion.OperationRate(record);
        bool any = false;
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i].count = Mathf.RoundToInt(Capacity(lines[i]) * rate);
            any |= lines[i].count > 0;
        }
        if (any == drawing) return;
        drawing = any;
        if (drawing) PedestrianFigures.Register(this);
        else PedestrianFigures.Unregister(this);
    }

    // Poses follow the clock when the frame is drawn (AddFigures), so there is nothing to advance.
    protected override void Tick(double clock, float deltaTime) { }

    private void OnDestroy()
    {
        if (StationEnd.HasValue) return;
        PedestrianFigures.Unregister(this);
        PedestrianFigures.ClearVisitors(Seed, this);
    }

    /// <summary>People on the line at full operation.</summary>
    private static float Capacity(Line line) => line.kind switch
    {
        BuildingMotionParts.CrowdKind.Walk => line.length / WALK_SPACING,
        BuildingMotionParts.CrowdKind.Stand => line.length / STAND_SPACING,
        _ => Mathf.Floor(line.length / QUEUE_SPACING) + 1,
    };

    public void AddFigures(PedestrianFigures figures)
    {
        if (!Playing || !isActiveAndEnabled || (body != null && !body.isVisible) || MasterDataStore.Instance?.GeneralParams == null) return;
        double clock = Clock;
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].count <= 0) continue;
            int set = figures.Resolve(lines[i].set);
            switch (lines[i].kind)
            {
                case BuildingMotionParts.CrowdKind.Walk: AddWalkers(figures, set, i, clock); break;
                case BuildingMotionParts.CrowdKind.Queue: AddQueue(figures, set, i, clock); break;
                default: AddStanding(figures, set, i, clock); break;
            }
        }
    }

    /// <summary>
    /// Each walker crosses the line again and again at their own speed, choosing the way and the place across the line anew each time.
    /// They appear and disappear at the ends, as if coming out of the door or arriving from the car park.
    /// </summary>
    private void AddWalkers(PedestrianFigures figures, int set, int index, double clock)
    {
        Line line = lines[index];
        if (line.length < .1f) return;
        for (int k = 0; k < line.count; k++)
        {
            int key = Key(index, k);
            // 狭い出入口では同じ線の人が追い越し合わないよう、歩く速さと向きをそろえて間隔を空ける。
            int flow = StationEnd.HasValue ? Key(index, 0) : key;
            float speed = PedestrianManager.WalkSpeed * (1 + WALK_SPEED_JITTER * (2 * Sample(flow, 0, SALT_SPEED) - 1));
            double t = clock * speed / line.length + Sample(flow, 0, SALT_PHASE);
            if (StationEnd.HasValue) t += (double)k / line.count;
            long cycle = (long)Math.Floor(t);
            float f = (float)(t - cycle);
            bool outward = StationEnd.HasValue && line.count > 1 ? ((Seed + index) & 1) == 0 : Sample(key, cycle, SALT_WAY) < .5f;
            Vector3 from = outward ? line.a : line.b, to = outward ? line.b : line.a;
            float spread = StationEnd.HasValue ? .26f : WALK_SPREAD;
            Vector3 position = Vector3.Lerp(from, to, f) + line.side * (spread * (2 * Sample(key, cycle, SALT_SIDE) - 1));
            float fadeDistance = speed * FADE;
            if (StationEnd.HasValue) fadeDistance = Mathf.Min(fadeDistance, Mathf.Min(.1f * line.length, .25f));
            float fade = Mathf.Clamp01(Mathf.Min(f, 1 - f) * line.length / fadeDistance);
            figures.Add(set, Variant(key, cycle), position, to - from, f * line.length + 2 * Sample(key, 0, SALT_GAIT), true, fade);
        }
    }

    /// <summary>
    /// The head at a leaves every QUEUE_TURN seconds and the rest move up one place, while someone joins at the tail.
    /// A person keeps their look from joining to leaving, since the look follows their place in the order of arrival.
    /// </summary>
    private void AddQueue(PedestrianFigures figures, int set, int index, double clock)
    {
        Line line = lines[index];
        Vector3 toTail = line.length > .01f ? (line.b - line.a) / line.length : Vector3.forward;
        double t = clock / QUEUE_TURN + Sample(Key(index, 0), 0, SALT_PHASE);
        long turn = (long)Math.Floor(t);
        float seconds = (float)(t - turn) * QUEUE_TURN;
        float progress = Mathf.SmoothStep(0, 1, seconds / QUEUE_STEP);
        bool moving = seconds < QUEUE_STEP;
        for (int j = 0; j <= line.count; j++)
        {
            float scale = j == 0 ? 1 - progress : j == line.count ? progress : 1;
            if (scale <= 0) continue;
            long person = turn + j;
            int key = Key(index, 0);
            Vector3 position = line.a + toTail * ((j - progress) * QUEUE_SPACING)
                + line.side * (QUEUE_SPREAD * (2 * Sample(key, person, SALT_SIDE) - 1));
            float walked = (turn + progress) * QUEUE_SPACING + 2 * Sample(key, person, SALT_GAIT);
            figures.Add(set, Variant(key, person), position, -toTail, walked, moving, scale);
        }
    }

    /// <summary>Each standing person stays at a spot along the line for a while, facing any way, then another takes a spot.</summary>
    private void AddStanding(PedestrianFigures figures, int set, int index, double clock)
    {
        Line line = lines[index];
        for (int k = 0; k < line.count; k++)
        {
            int key = Key(index, k);
            float stay = Mathf.Lerp(STAY_MIN, STAY_MAX, Sample(key, 0, SALT_STAY));
            double t = clock / stay + Sample(key, 0, SALT_PHASE);
            long cycle = (long)Math.Floor(t);
            float f = (float)(t - cycle);
            float along = Sample(key, cycle, SALT_ALONG);
            // 柱やベンチが近い駅前では、各人の区間を分け、立ち位置を舗装の狭い帯に収める。
            if (StationEnd.HasValue) along = (k + Mathf.Lerp(.18f, .82f, along)) / line.count;
            float spread = StationEnd.HasValue ? Mathf.Clamp(.08f * line.length, .16f, .4f) : STAND_SPREAD;
            Vector3 position = Vector3.Lerp(line.a, line.b, along)
                + line.side * (spread * (2 * Sample(key, cycle, SALT_SIDE) - 1));
            float angle = Sample(key, cycle, SALT_FACING) * Mathf.PI * 2;
            float fade = Mathf.Clamp01(Mathf.Min(f, 1 - f) * stay / FADE);
            figures.Add(set, Variant(key, cycle), position, new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)), 0, false, fade);
        }
    }

    private int Key(int line, int person) => unchecked(Seed * 7919 + line * 104729 + person);
    private static int Variant(int key, long cycle) => (int)(Sample(key, cycle, SALT_VARIANT) * VARIANTS);
}
