using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Generate near decorations from per-road equipment selection. Counts are rendering-only, unused by economic calculations.
/// </summary>
public static class RoadEquipmentGenerator
{
    // Separate shape-sampling density from equipment spacing, preventing clustered posts after road subdivision.
    private const float EndClearance = 3f;
    private const float LampSpacing = 24f;
    private const float PoleSpacing = 32f;
    private const float BoxSpacing = 64f;
    private const float PanelLength = 2f;        // 柵・植え込みの帯のモデル1枚の長さ。
    private const float HedgeOffset = 0.46f;     // 歩道の車道側の端から、植え込みの帯の中心まで。縁石の上の柵(0.12m)の歩道側に並ぶ。
    private const float HedgeBandWidth = 0.75f;  // 歩道の車道側の端から、帯の歩道側の縁まで。
    private static readonly Dictionary<string, Material> Materials = new();

    // Street-equipment materials resolve by name and may come from asset packs. Reload on city switches.
    static RoadEquipmentGenerator() => AssetPackStore.CityChanging += () => { Materials.Clear(); StripCache.Clear(); };

    /// <summary>Nearby path passage spaces that may pass overhead, set by PathManager.</summary>
    public static System.Func<PathSummary, List<PillarClearance.Corridor>> OverheadProvider;

    /// <param name="keepClear">
    /// Spline-distance intervals excluding point equipment (poles/lights/trees/benches, etc.), x=start/y=end. Pass 303 LRT
    /// platform intervals. Fences at pavement edges do not overlap platforms and are excluded from this rule.
    /// </param>
    public static void Generate(GameObject parent, SplineComputer spline, PathSummary path,
        float width, float sidewalkWidth, float? treeSpacing, IReadOnlyList<Vector2> keepClear = null, RoadAccessPlan access = null)
    {
        var master = MasterDataStore.Instance?.GetPathMaster(path.path_variant);
        if (master == null || (path.streetlight_type == 0 && path.fence_type == 0 && path.street_tree_type == 0 && path.utility_mode == 0
            && path.bench_type == 0 && path.bin_type == 0 && path.planter_type == 0 && path.advert_type == 0)) return;
        var prefabs = new Dictionary<string, GameObject>();
        var sink = PathDrawContext.BatchedDrawing ? new InstanceSink() : null;
        GameObject Prefab(string part)
        {
            if (prefabs.TryGetValue(part, out var prefab)) return prefab;
            string resource = null;
            // 単色で塗るプレビューは葉の板を抜けない。板を持たない専用の遠景モデルがあれば、それを置く。
            if (sink == null) prefab = Resolve(path, part + "_far", out resource);
            prefabs[part] = prefab = prefab ?? Resolve(path, part, out resource);
            if (prefab != null && sink != null) sink.resources[prefab] = resource;
            return prefab;
        }
        float length = spline.CalculateLength();
        if (length <= EndClearance * 2f) return;
        var along = new SplineDistanceTable(spline);
        // Omit roadside equipment on elevated/underground spans, except streetlights, which also stand on elevated decks.
        // Point equipment and hedges also avoid keepClear; poles, boxes, streetlights and trees avoid overhead paths.
        var belowClear = new List<Vector2>();
        var elevatedClear = new List<Vector2>();
        void AddRange(List<Vector2> target, TrackCorridorInfo.PercentRange range) =>
            target.Add(new Vector2((float)range.From * length, (float)range.To * length));
        foreach (var tunnel in PathTunnelParts.Ranges(spline, path)) AddRange(belowClear, tunnel);
        if (master.height_editable == true && !PathManager.IsGroundedPath(path))
        {
            float baseHeight = master.base_height.GetValueOrDefault();
            int samples = Mathf.Max(2, Mathf.CeilToInt(length / PathManager.TERRAIN_SAMPLE_INTERVAL) + 1);
            var sampled = new List<Vector3>(samples);
            for (int i = 0; i < samples; i++)
                sampled.Add(spline.EvaluatePosition((double)i / (samples - 1)));
            foreach (var range in TrackPath.GetBelowGroundPercentRanges(sampled, baseHeight)) AddRange(belowClear, range);
            foreach (var range in TrackPath.GetElevatedPercentRanges(sampled, baseHeight)) AddRange(elevatedClear, range);
        }
        var structureClear = new List<Vector2>(belowClear);
        structureClear.AddRange(elevatedClear);
        var lampClear = keepClear != null ? new List<Vector2>(keepClear) : new List<Vector2>();
        lampClear.AddRange(belowClear);
        var outdoorClear = new List<Vector2>(lampClear);
        outdoorClear.AddRange(elevatedClear);
        var above = OverheadProvider?.Invoke(path);
        // Grade-separated overhead paths exceed own occupancy height; use half that as threshold to distinguish neighboring roads at terrain-induced height differences.
        float rise = master.height.GetValueOrDefault() * .5f;
        var radii = new Dictionary<string, float>();
        bool Covered(string part, Pose pose)
        {
            if (above == null || above.Count == 0) return false;
            if (!radii.TryGetValue(part, out float radius)) radii[part] = radius = HorizontalRadius(Prefab(part));
            return PillarClearance.PassesAbove(pose.position, radius, rise, above);
        }
        var occupied = new Dictionary<Vector2Int, List<Vector3>>();
        float edge = width * 0.5f;
        float offset = Mathf.Max(0f, edge - 0.3f);
        bool centralMall = path.path_variant == 304;
        bool twinMall = path.path_variant == 305;
        bool lrtMall = path.path_variant == 303;
        if (centralMall) offset = 0f;
        else if (twinMall) offset = width * .2f;
        else if (lrtMall) offset = edge - .9f;
        float surface = SurfaceHeight(path, "body");
        if (sidewalkWidth > 0f)
        {
            var strip = EquipmentStrip(path);
            offset = edge - sidewalkWidth * (1f - strip.Middle);
            surface = strip.Height;
        }
        if (lrtMall && master.wire_spacing.GetValueOrDefault() > 0f)
        {
            // Double-track poles stand on both sides. Equipment rows (0.9m inside road edge) lie outside vehicle envelopes; avoid only pole bases.
            foreach (float d in LrtRoadParts.PoleDistances(length, master.wire_spacing.Value))
                for (int side = -1; side <= 1; side += 2)
                    Reserve(occupied, Sample(along, d, side * LrtRoadParts.MALL_POLE_OFFSET, surface).position, 2f);
        }
        var metal = new Batch(parent, "EquipmentMetal", MaterialFor("PATH_EQUIPMENT_METAL", new Color(0.32f, 0.35f, 0.37f)));
        var concrete = new Batch(parent, "EquipmentConcrete", MaterialFor("PATH_EQUIPMENT_CONCRETE", new Color(0.62f, 0.61f, 0.57f)));
        var lamp = new Batch(parent, "EquipmentLamp", MaterialFor("PATH_EQUIPMENT_LAMP", new Color(1f, 0.91f, 0.67f)));
        var leaves = new Batch(parent, "EquipmentLeaves", MaterialFor("PATH_EQUIPMENT_LEAVES", new Color(0.24f, 0.43f, 0.19f)));

        // Fix poles first, then connect only their attachment points with wires. Boxes have independent spacing.
        // Unpaved roads may have overhead wiring, but omit aboveground boxes for underground wiring.
        if (master.utility_mode_allowed && path.utility_mode != Constants.PATH_UTILITY_NONE
            && !(path.path_variant == 201 && path.utility_mode == Constants.PATH_UTILITY_UNDERGROUND))
        {
            bool overhead = path.utility_mode == Constants.PATH_UTILITY_OVERHEAD;
            string utilityPart = overhead ? "utility_pole" : "utility_box";
            float utilitySpacing = overhead ? PoleSpacing : BoxSpacing;
            Vector3? previous = null;
            for (float distance = EndClearance; distance <= length - EndClearance; distance += utilitySpacing)
            {
                if (LrtPlatformParts.Contains(outdoorClear, distance)) { previous = null; continue; }
                if (access?.Blocks(1, distance, 1f) == true) continue;
                Pose pose = Sample(along, distance, offset, surface);
                // Do not connect across omitted poles, preventing wires from piercing overhead paths, bridges, or tunnels.
                if (Covered(utilityPart, pose)) { previous = null; continue; }
                if (!Reserve(occupied, pose.position, 2f)) continue;
                if (!PlacePrefab(parent, Prefab(utilityPart), pose, sink))
                {
                    if (overhead)
                    {
                        concrete.Box(pose, new Vector3(0f, 4f, 0f), new Vector3(0.22f, 8f, 0.22f));
                        metal.Box(pose, new Vector3(0f, 7.6f, 0f), new Vector3(1.6f, 0.12f, 0.12f));
                    }
                    else concrete.Box(pose, new Vector3(0f, 0.65f, 0f), new Vector3(0.65f, 1.3f, 0.9f));
                }
                if (overhead)
                {
                    Vector3 top = pose.position + Vector3.up * 7.6f;
                    if (previous.HasValue) Wire(metal, previous.Value, top);
                    previous = top;
                }
            }
        }
        if (master.streetlight_type_allowed && path.streetlight_type == Constants.PATH_EQUIPMENT_STANDARD)
        {
            var light = Prefab("streetlight");
            Vector3 bulb = LampCenter(light);
            // Narrow residential roads use lighting only on the right along start→end.
            int firstSide = centralMall || path.path_variant == 211 || path.path_variant == 212 ? 1 : -1;
            foreach (float distance in Distances(length, LampSpacing, LampSpacing * 0.25f, lampClear))
                for (int side = firstSide; side <= 1; side += 2)
                {
                    if (access?.Blocks(side, distance, 1f) == true) continue;
                    Pose pose = Sample(along, distance, offset * side, surface);
                    if (Covered("streetlight", pose) || !Reserve(occupied, pose.position, 2f)) continue;
                    // 配置判定に通った灯具だけを照明にも使う。単色プレビューは灯具の形だけを描く。
                    if (sink != null)
                    {
                        var world = StreetLightPose(pose, bulb);
                        sink.instances.Add(new InstancedPartRenderer.Instance { lamp = RoadLightBatch.Kind.Street, local = parent.transform.worldToLocalMatrix * world });
                    }
                    if (PlacePrefab(parent, light, pose, sink, faceRoad: true)) continue;
                    metal.Box(pose, new Vector3(0f, 3f, 0f), new Vector3(0.12f, 6f, 0.12f));
                    metal.Box(pose, new Vector3(-0.65f, 6f, 0f), new Vector3(1.4f, 0.12f, 0.12f));
                    lamp.Box(pose, new Vector3(-1.15f, 5.9f, 0f), new Vector3(0.65f, 0.12f, 0.35f));
                }
        }
        if (master.street_tree_type_allowed && path.street_tree_type == Constants.PATH_EQUIPMENT_STANDARD)
        {
            float spacing = treeSpacing.GetValueOrDefault() > 0f ? treeSpacing.Value : 20f;
            var centerTree = Prefab("center_tree");
            float centerWidth = master.center_width.GetValueOrDefault();
            if (centerTree != null && centerWidth > 0f && length > centerWidth + EndClearance * 2f)
            {
                float centerSurface = SurfaceHeight(path, "center");
                foreach (float distance in Distances(length, spacing, spacing * .5f, outdoorClear))
                {
                    if (distance < centerWidth * .5f + EndClearance || distance > length - centerWidth * .5f - EndClearance) continue;
                    Pose pose = Sample(along, distance, 0f, centerSurface);
                    if (!Covered("center_tree", pose) && Reserve(occupied, pose.position, 3f)) PlacePrefab(parent, centerTree, pose, sink);
                }
            }
            foreach (float distance in Distances(length, spacing, spacing * 0.5f, outdoorClear))
                for (int side = centralMall ? 1 : -1; side <= 1; side += 2)
                {
                    if (access?.Blocks(side, distance, 1.5f) == true) continue;
                    Pose pose = Sample(along, distance, offset * side, surface);
                    if (Covered("tree", pose) || !Reserve(occupied, pose.position, 3f)) continue;
                    if (PlacePrefab(parent, Prefab("tree"), pose, sink)) continue;
                    concrete.Box(pose, new Vector3(0f, 1f, 0f), new Vector3(0.2f, 2f, 0.2f));
                    leaves.Box(pose, new Vector3(0f, 3f, 0f), new Vector3(1.8f, 2.5f, 1.8f));
                }
        }
        Furniture("bench", master.bench_type_allowed, path.bench_type, 24f, 0f, 2f);
        Furniture("bin", master.bin_type_allowed, path.bin_type, 24f, 3f, 1.2f);
        Furniture("planter", master.planter_type_allowed, path.planter_type, 24f, 17f, 2.5f);
        Furniture("advert", master.advert_type_allowed, path.advert_type, 48f, 21f, 2f);
        // 植え込みは、点設備のモデル(planter)を持つ道路では上の点設備、帯のモデルを持つ道路では縁に沿う帯になる。
        // 帯は歩道の縁(hedge)と中央分離帯(center_hedge)。中央分離帯は街路樹と同じ区間に敷き、木は帯の中に立つ。
        if (master.planter_type_allowed && path.planter_type == Constants.PATH_EQUIPMENT_STANDARD)
        {
            if (sidewalkWidth > 0f && Prefab("hedge") != null)
            {
                float hedgeSurface = SurfaceHeight(path, "sidewalk", 0.5f - HedgeOffset / sidewalkWidth);
                for (int side = -1; side <= 1; side += 2)
                    Strip("hedge", side, side * (edge - sidewalkWidth + HedgeOffset), hedgeSurface, EndClearance, length - EndClearance);
            }
            float medianWidth = master.center_width.GetValueOrDefault();
            if (medianWidth > 0f && Prefab("center_hedge") != null)
                Strip("center_hedge", 0, 0f, SurfaceHeight(path, "center"), medianWidth * .5f + EndClearance, length - medianWidth * .5f - EndClearance);
        }

        // 帯のモデルを from〜to に隙間なく並べる。建物の出入口と、点設備を置かない区間では切る。side=0 は道路の中央。
        void Strip(string part, int side, float lateral, float height, float from, float to)
        {
            for (float d = from; d < to - .01f;)
            {
                float start = d;
                d = Mathf.Min(d + PanelLength, to);
                float middle = (start + d) * .5f;
                if (LrtPlatformParts.Contains(outdoorClear, middle)) continue;
                if (side != 0 && access?.Blocks(side, middle, (d - start) * .5f + .05f) == true) continue;
                PlacePanel(parent, Prefab(part), Sample(along, start, lateral, height).position, Sample(along, d, lateral, height).position, sink);
            }
        }

        void Furniture(string part, bool allowed, int selected, float spacing, float phase, float clearance)
        {
            if (!allowed || selected != Constants.PATH_EQUIPMENT_STANDARD) return;
            var prefab = Prefab(part);
            if (prefab == null) return;
            bool pair = !centralMall || part == "bench";
            float lateral = centralMall ? (pair ? .95f : 0f) : offset;
            foreach (float distance in Distances(length, spacing, phase, outdoorClear))
                for (int side = pair ? -1 : 1; side <= 1; side += 2)
                {
                    if (access?.Blocks(side, distance, clearance) == true) continue;
                    Pose pose = Sample(along, distance, lateral * side, surface);
                    // Center-island benches face outward. Two-row layouts face the central aisle, keeping shop fronts clear.
                    if (centralMall && part == "bench") pose.rotation *= Quaternion.Euler(0f, 180f, 0f);
                    if (Reserve(occupied, pose.position, part == "bench" && centralMall ? 1.8f : clearance))
                        PlacePrefab(parent, prefab, pose, sink);
                }
        }
        if (master.fence_type_allowed && path.fence_type == Constants.PATH_EQUIPMENT_STANDARD)
        {
            // Pedestrian paths without separate sidewalks place fences inside pavement edges.
            float fenceOffset = sidewalkWidth > 0f ? edge - sidewalkWidth + 0.12f : Mathf.Max(0f, edge - 0.12f);
            // Posts (0.07m square) rest on sidewalk tops at their center's lateral position. After width scaling, a curb/walking-surface step
            // at 0.085–0.155m from the road boundary would leave half a post floating; author sidewalk steps outside that range.
            float fenceSurface = sidewalkWidth > 0f
                ? SurfaceHeight(path, "sidewalk", 0.5f - 0.12f / sidewalkWidth)
                : SurfaceHeight(path, "body");
            for (int side = -1; side <= 1; side += 2)
            {
                Pose previous = Sample(along, EndClearance, side * fenceOffset, fenceSurface);
                if (!LrtPlatformParts.Contains(structureClear, EndClearance) && access?.Blocks(side, EndClearance, .05f) != true)
                    metal.Box(previous, new Vector3(0f, 0.5f, 0f), new Vector3(0.07f, 1f, 0.07f));
                // Close fence ends independently of sidewalks. No automatic connection across intersections, preserving access.
                for (float d = EndClearance; d < length - EndClearance;)
                {
                    float previousDistance = d;
                    d = Mathf.Min(d + PanelLength, length - EndClearance);
                    Pose next = Sample(along, d, side * fenceOffset, fenceSurface);
                    float middle = (d + previousDistance) * .5f;
                    if (!LrtPlatformParts.Contains(structureClear, d) && access?.Blocks(side, d, .05f) != true)
                        metal.Box(next, new Vector3(0f, 0.5f, 0f), new Vector3(0.07f, 1f, 0.07f));
                    if (LrtPlatformParts.Contains(structureClear, middle) || access?.Blocks(side, middle, (d - previousDistance) * .5f + .05f) == true)
                    { previous = next; continue; }
                    if (!PlacePanel(parent, Prefab("fence"), previous.position, next.position, sink))
                    {
                        metal.Bar(previous.position + Vector3.up * 0.5f, next.position + Vector3.up * 0.5f, 0.05f);
                        metal.Bar(previous.position + Vector3.up * 0.95f, next.position + Vector3.up * 0.95f, 0.05f);
                    }
                    previous = next;
                }
            }
        }
        metal.Finish(); concrete.Finish(); lamp.Finish(); leaves.Finish();
        if (sink != null) InstancedPartMember.Add(parent, sink.instances, road: true);
    }

    /// <summary>共有モデルのインスタンシングで描く設備の受け皿。resources はモデルからリソースパスを引く。</summary>
    private sealed class InstanceSink
    {
        public readonly Dictionary<GameObject, string> resources = new();
        public readonly List<InstancedPartRenderer.Instance> instances = new();
    }

    private static IEnumerable<float> Distances(float length, float spacing, float phase, IReadOnlyList<Vector2> keepClear)
    {
        for (float d = EndClearance + phase; d <= length - EndClearance; d += spacing)
            if (!LrtPlatformParts.Contains(keepClear, d)) yield return d;
    }

    /// <summary>
    /// スプラインの始点からの距離を位置(percent)に変える表。Travel(0, 距離) は毎回始点からサンプルを辿るので、
    /// 全長に沿って設備を並べると全長の2乗の時間がかかる。サンプル間の補間は Travel と同じ。
    /// </summary>
    private sealed class SplineDistanceTable
    {
        public readonly SplineComputer spline;
        private readonly SplineSample[] samples;
        private readonly float[] cumulative;

        public SplineDistanceTable(SplineComputer spline)
        {
            this.spline = spline;
            var collection = new SampleCollection();
            spline.GetSamples(collection);
            samples = collection.samples;
            cumulative = new float[samples.Length];
            for (int i = 1; i < samples.Length; i++)
                cumulative[i] = cumulative[i - 1] + Vector3.Distance(samples[i - 1].position, samples[i].position);
        }

        public double Percent(float distance)
        {
            if (samples.Length == 0) return 0.0;
            int i = System.Array.BinarySearch(cumulative, distance);
            if (i >= 0) return samples[i].percent;
            i = ~i;
            if (i == 0) return samples[0].percent;
            if (i >= samples.Length) return samples[samples.Length - 1].percent;
            float span = cumulative[i] - cumulative[i - 1];
            double t = span > 0f ? (distance - cumulative[i - 1]) / span : 1.0;
            return samples[i - 1].percent + (samples[i].percent - samples[i - 1].percent) * t;
        }
    }

    private static Pose Sample(SplineDistanceTable along, float distance, float offset, float surface)
    {
        var sample = along.spline.Evaluate(RoadPath.ClampSplinePercent(along.Percent(distance)));
        Vector3 forward = Vector3.ProjectOnPlane(sample.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Vector3 normal = Vector3.Cross(sample.forward, right).normalized;
        Vector3 position = sample.position + right * offset
            + Vector3.up * RoadPartHeights.BODY_ABOVE_SPLINE
            + normal * (surface - RoadPartHeights.BODY_ABOVE_SPLINE);
        // Inward is local -X. Align imported lamp orientation during placement.
        return new Pose(position, Quaternion.LookRotation(offset < 0f ? -forward : forward, Vector3.up));
    }

    /// <summary>
    /// Road-part (body/sidewalk/center) top height above spline. widthFraction is lateral position relative to part width
    /// (-0.5–0.5, positive toward sidewalk curb). Intersection signal posts also use this height.
    /// </summary>
    internal static float SurfaceHeight(PathSummary path, string part, float widthFraction = 0f)
    {
        // 路面は原点、歩道の段差はモデルの相対高さで定義する。
        if (part == "body") return RoadPartHeights.BODY_ABOVE_SPLINE;
        string resourcePath = $"{PathParts.Folder(path)}/{part}";
        var prefab = ModelManager.Instance?.GetModel(resourcePath);
        if (prefab == null)
        {
            resourcePath = $"Models/Paths/p{path.path_type}/{part}";
            prefab = ModelManager.Instance?.GetModel(resourcePath);
        }
        var mesh = prefab != null ? prefab.GetComponent<MeshFilter>()?.sharedMesh : null;
        if (mesh == null) return RoadPartHeights.BODY_ABOVE_SPLINE;
        return SurfaceHeightAt(mesh, widthFraction, out _);
    }

    /// <summary>One strip of a sidewalk's top (curb, walk, lawn, ...): its extent from the curb as fractions of the sidewalk's width, and its height above the spline.</summary>
    internal readonly struct SidewalkStrip
    {
        public readonly float From, To, Height;
        public readonly Material Material;
        public float Middle => (From + To) * .5f;

        public SidewalkStrip(float from, float to, float height, Material material)
        {
            From = from;
            To = to;
            Height = height;
            Material = material;
        }
    }

    private static readonly Dictionary<Mesh, SidewalkStrip[]> StripCache = new();

    /// <summary>
    /// Strips of the path's sidewalk from the curb outward, read from the upward faces of the model (left-side part: curb at +X). Empty without a sidewalk model.
    /// </summary>
    internal static SidewalkStrip[] SidewalkStrips(PathSummary path)
    {
        var models = ModelManager.Instance;
        if (models == null) return System.Array.Empty<SidewalkStrip>();
        var prefab = models.GetModel($"{PathParts.Folder(path)}/sidewalk", true) ?? models.GetModel($"Models/Paths/p{path.path_type}/sidewalk", true);
        var mesh = prefab != null ? prefab.GetComponent<MeshFilter>()?.sharedMesh : null;
        if (mesh == null) return System.Array.Empty<SidewalkStrip>();
        if (StripCache.TryGetValue(mesh, out var cached)) return cached;
        var materials = prefab.GetComponent<MeshRenderer>()?.sharedMaterials;
        var vertices = mesh.vertices;
        var bounds = mesh.bounds;
        var strips = new List<SidewalkStrip>();
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            var triangles = mesh.GetTriangles(sub);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                if (Vector3.Cross(b - a, c - a).normalized.y < .9f) continue;
                float from = (bounds.max.x - Mathf.Max(a.x, b.x, c.x)) / bounds.size.x, to = (bounds.max.x - Mathf.Min(a.x, b.x, c.x)) / bounds.size.x;
                // The two triangles of a strip both span its width.
                if (strips.Exists(s => Mathf.Abs(s.From - from) < .001f && Mathf.Abs(s.To - to) < .001f)) continue;
                strips.Add(new SidewalkStrip(from, to, RoadPartHeights.SIDEWALK_ABOVE_SPLINE + Mathf.Max(a.y, b.y, c.y),
                    materials != null && materials.Length > 0 ? RoadPath.GetOrCreateRoadMaterial(materials[Mathf.Min(sub, materials.Length - 1)]) : null));
            }
        }
        strips.Sort((a, b) => a.From.CompareTo(b.From));
        return StripCache[mesh] = strips.ToArray();
    }

    /// <summary>Where trees, lights and poles stand: the strip next to the curb, which leaves the walk clear on sidewalks divided into strips.</summary>
    private static SidewalkStrip EquipmentStrip(PathSummary path)
    {
        var strips = SidewalkStrips(path);
        return strips.Length > 1 ? strips[1] : new SidewalkStrip(0f, 1f, SurfaceHeight(path, "sidewalk"), null);
    }

    // 歩道には縁石と舗装が別の材質で入る。敷地へつなぐ位置の上面と材質を同じ三角形から取る。
    internal static float SurfaceHeightAt(Mesh mesh, float widthFraction, out int materialIndex)
    {
        int topIndex = 0;
        // Curb/walking-surface heights differ. Use top height at placement lateral position, not full bounds maximum.
        Vector3 point = mesh.bounds.center;
        point.x += widthFraction * mesh.bounds.size.x;
        float top = float.NegativeInfinity;
        var vertices = mesh.vertices;
        var triangles = mesh.triangles;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
            float det = (b.z-c.z)*(a.x-c.x)+(c.x-b.x)*(a.z-c.z);
            if (Mathf.Abs(det) < 1e-8f) continue;
            float u = ((b.z-c.z)*(point.x-c.x)+(c.x-b.x)*(point.z-c.z))/det;
            float v = ((c.z-a.z)*(point.x-c.x)+(a.x-c.x)*(point.z-c.z))/det;
            if (u < -0.0001f || v < -0.0001f || u+v > 1.0001f) continue;
            float y = u*a.y+v*b.y+(1f-u-v)*c.y;
            if (y <= top) continue;
            top = y;
            topIndex = i;
        }
        materialIndex = 0;
        while (materialIndex + 1 < mesh.subMeshCount && topIndex >= mesh.GetIndexCount(materialIndex))
        {
            topIndex -= (int)mesh.GetIndexCount(materialIndex);
            materialIndex++;
        }
        return RoadPartHeights.SIDEWALK_ABOVE_SPLINE + (float.IsNegativeInfinity(top) ? 0f : top);
    }

    /// <summary>Whether outdoor point equipment (poles/boxes/streetlights/trees) is selected. Rebuild when overhead paths change.</summary>
    public static bool HasOutdoorEquipment(PathSummary path) =>
        path.utility_mode != Constants.PATH_UTILITY_NONE || path.streetlight_type != Constants.PATH_EQUIPMENT_NONE
        || path.street_tree_type != Constants.PATH_EQUIPMENT_NONE;

    /// <summary>
    /// 歩道の縁の植え込みの帯が、歩道の車道側の端から占める幅。帯を敷かない道路は0。歩行者はこの内側を歩かない。
    /// </summary>
    public static float SidewalkHedgeWidth(PathSummary path, float sidewalkWidth)
    {
        if (sidewalkWidth <= 0f || path.planter_type != Constants.PATH_EQUIPMENT_STANDARD) return 0f;
        var master = MasterDataStore.Instance?.GetPathMaster(path.path_variant);
        return master != null && master.planter_type_allowed && Resolve(path, "hedge", out _) != null ? HedgeBandWidth : 0f;
    }

    /// <summary>Maximum horizontal distance from origin (foot) to outline, independent of placement orientation.</summary>
    private static float HorizontalRadius(GameObject prefab)
    {
        var bounds = PillarClearance.GetPrefabBounds(prefab);
        if (!bounds.HasValue) return 0f;
        Vector3 min = bounds.Value.min, max = bounds.Value.max, scale = prefab.transform.localScale;
        return new Vector2(Mathf.Max(-min.x, max.x) * Mathf.Abs(scale.x), Mathf.Max(-min.z, max.z) * Mathf.Abs(scale.z)).magnitude;
    }

    internal static GameObject Resolve(PathSummary path, string part, out string resource)
    {
        resource = $"{PathParts.Folder(path)}/{part}";
        var prefab = ModelManager.Instance?.GetModel(resource, true);
        if (prefab != null) return prefab;
        // 共通の進入灯は簡易型のパーツを使い、誘導路付きにも外観固有の差し替えを許す。
        if (path.path_variant == Constants.RUNWAY_WITH_TAXIWAY && part.StartsWith("approach_", System.StringComparison.Ordinal))
        {
            resource = $"Models/Paths/p{Constants.RUNWAY_SIMPLE}/{part}";
            prefab = ModelManager.Instance?.GetModel(resource, true);
            if (prefab != null) return prefab;
        }
        resource = $"Models/Paths/p{path.path_type}/{part}";
        return ModelManager.Instance?.GetModel(resource, true);
    }

    // 灯具のレンズだけに使うサブメッシュ。パス全体の同名材質（路盤）を発光させない。
    internal static Vector3 LampCenter(GameObject prefab)
    {
        var filter = prefab != null ? prefab.GetComponentInChildren<MeshFilter>() : null;
        if (filter == null || filter.sharedMesh == null || !filter.TryGetComponent<Renderer>(out var renderer))
            return new Vector3(-1.15f, 5.9f, 0f);
        var mesh = filter.sharedMesh;
        var materials = renderer.sharedMaterials;
        Vector3 center = new Vector3(mesh.bounds.center.x * 1.8f, mesh.bounds.max.y - .14f, mesh.bounds.center.z);
        for (int i = 0; i < mesh.subMeshCount && i < materials.Length; i++)
        {
            if (materials[i] == null || materials[i].name != "PATH_ROADBED") continue;
            center = mesh.GetSubMesh(i).bounds.center;
            break;
        }
        var local = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
        center = Vector3.Scale(prefab.transform.localScale, local.MultiplyPoint3x4(center));
        if (mesh.bounds.center.x > 0f) center = Quaternion.Euler(0, 180, 0) * center;
        return center;
    }

    internal static Matrix4x4 StreetLightPose(Pose pose, Vector3 bulb)
    {
        // 配置行列の原点は灯具の真下。長手方向では隣の街灯と淡い光が重なる範囲まで確保する。
        float height = Mathf.Max(1f, bulb.y);
        float radius = Mathf.Clamp(height * 1.85f, 6.5f, 13f);
        Vector3 origin = pose.position + pose.rotation * new Vector3(bulb.x, 0f, bulb.z);
        return Matrix4x4.TRS(origin, pose.rotation, new Vector3(radius, height, radius * 1.62f));
    }

    private static bool PlacePrefab(GameObject parent, GameObject prefab, Pose pose, InstanceSink sink, bool faceRoad = false)
    {
        if (prefab == null) return false;
        // FBX axis conversion can flip X; use the imported lamp's projection side as reference.
        var mesh = prefab.GetComponent<MeshFilter>()?.sharedMesh;
        if (faceRoad && mesh != null && mesh.bounds.center.x > 0f)
            pose.rotation *= Quaternion.Euler(0f, 180f, 0f);
        if (sink != null)
        {
            AddInstance(parent, prefab, Matrix4x4.TRS(pose.position, pose.rotation, prefab.transform.localScale), sink);
            return true;
        }
        var go = Object.Instantiate(prefab, pose.position, pose.rotation, parent.transform);
        PreparePrefab(go);
        return true;
    }

    /// <summary>world は子オブジェクトとして置いたときのモデルのルートと同じ姿勢。</summary>
    private static void AddInstance(GameObject parent, GameObject prefab, Matrix4x4 world, InstanceSink sink) =>
        sink.instances.Add(new InstancedPartRenderer.Instance { path = sink.resources[prefab], local = parent.transform.worldToLocalMatrix * world });

    private static void PreparePrefab(GameObject go)
    {
        foreach (var collider in go.GetComponentsInChildren<Collider>()) Object.Destroy(collider);
        foreach (var renderer in go.GetComponentsInChildren<MeshRenderer>())
        {
            var mats = renderer.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = RoadPath.GetOrCreateRoadMaterial(mats[i]);
            renderer.sharedMaterials = mats;
        }
    }

    /// <summary>柵・植え込みの帯のモデル1枚を a〜b に渡す。</summary>
    private static bool PlacePanel(GameObject parent, GameObject prefab, Vector3 a, Vector3 b, InstanceSink sink)
    {
        var mesh = prefab != null ? prefab.GetComponent<MeshFilter>()?.sharedMesh : null;
        if (mesh == null || mesh.bounds.size.z < 0.001f || (b-a).sqrMagnitude < 0.00001f) return false;
        // Preserve panel width/height; fit only length between its ends. Fence posts remain independently upright.
        float scale = Vector3.Distance(a,b) / mesh.bounds.size.z;
        if (sink != null)
        {
            Quaternion rotation = Quaternion.LookRotation(b-a);
            Vector3 position = (a+b)*0.5f - rotation * Vector3.forward * (mesh.bounds.center.z * scale);
            AddInstance(parent, prefab, Matrix4x4.TRS(position, rotation, new Vector3(1f, 1f, scale)), sink);
            return true;
        }
        var go = Object.Instantiate(prefab, (a+b)*0.5f, Quaternion.LookRotation(b-a), parent.transform);
        go.transform.localScale = new Vector3(1f, 1f, scale);
        go.transform.position -= go.transform.forward * (mesh.bounds.center.z * scale);
        PreparePrefab(go);
        return true;
    }

    private static bool Reserve(Dictionary<Vector2Int, List<Vector3>> occupied, Vector3 p, float clearance)
    {
        const float cellSize = 3f;
        var cell = new Vector2Int(Mathf.FloorToInt(p.x/cellSize), Mathf.FloorToInt(p.z/cellSize));
        for (int x=-1;x<=1;x++) for (int z=-1;z<=1;z++)
            if (occupied.TryGetValue(cell + new Vector2Int(x,z), out var neighbors))
                foreach (var other in neighbors)
                    if ((other-p).sqrMagnitude < clearance*clearance) return false;
        if (!occupied.TryGetValue(cell, out var entries)) occupied[cell] = entries = new List<Vector3>();
        entries.Add(p);
        return true;
    }

    private static void Wire(Batch batch, Vector3 a, Vector3 b)
    {
        Vector3 prev = a;
        for (int i = 1; i <= 12; i++)
        {
            float t = i / 12f;
            Vector3 next = Vector3.Lerp(a, b, t) - Vector3.up * (0.4f * 4f * t * (1f - t));
            batch.Bar(prev, next, 0.025f);
            prev = next;
        }
    }

    private static Material MaterialFor(string name, Color color)
    {
        var existing = RoadPath.GetOrCreateRoadMaterialByName(name);
        if (existing != null) return existing;
        if (Materials.TryGetValue(name, out var cached)) return cached;
        var source = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")) { name = name, color = color };
        cached = RoadPath.GetOrCreateRoadMaterial(source);
        Object.Destroy(source);
        Materials[name] = cached;
        return cached;
    }

    // Combine simple geometry per road/material; do not create a GameObject/Collider for every post.
    private sealed class Batch
    {
        private readonly GameObject parent;
        private readonly string name;
        private readonly Material material;
        private readonly List<Vector3> vertices = new();
        private readonly List<int> triangles = new();
        public Batch(GameObject parent, string name, Material material) { this.parent = parent; this.name = name; this.material = material; }
        public void Bar(Vector3 a, Vector3 b, float thickness)
        {
            if ((b-a).sqrMagnitude < 0.00001f) return;
            Box(new Pose((a+b)*0.5f, Quaternion.LookRotation(b-a)), Vector3.zero, new Vector3(thickness, thickness, Vector3.Distance(a,b)));
        }
        public void Box(Pose pose, Vector3 center, Vector3 size)
        {
            Vector3[] p = new Vector3[8];
            for (int i = 0; i < 8; i++)
                p[i] = parent.transform.InverseTransformPoint(pose.position + pose.rotation * (center + Vector3.Scale(size, new Vector3((i&1)==0 ? -0.5f:0.5f, (i&2)==0 ? -0.5f:0.5f, (i&4)==0 ? -0.5f:0.5f))));
            int[] faces = {0,2,3,1, 4,5,7,6, 0,4,6,2, 1,3,7,5, 0,1,5,4, 2,6,7,3};
            for (int i = 0; i < faces.Length; i += 4)
            {
                int n = vertices.Count;
                for (int j=0;j<4;j++) vertices.Add(p[faces[i+j]]);
                triangles.AddRange(new[] {n,n+1,n+2,n,n+2,n+3});
            }
        }
        public void Finish()
        {
            if (vertices.Count == 0) return;
            var mesh = new Mesh {name=name, indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.SetVertices(vertices); mesh.SetTriangles(triangles,0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var go = new GameObject(name); go.transform.SetParent(parent.transform,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial=material;
            go.AddComponent<IntersectionMeshOwner>().OwnedMesh=mesh;
        }
    }
}
