using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Distant (Far) buildings. Draw one distant model per placement unit, stretched to the unit's height (no stacking).
/// Placement units are wings (BuildingSummary.sub_buildings) or a plant's units (<see cref="OpenSpaceLayout.Prop.Unit"/>);
/// buildings without either use the entire building as one unit.
/// - Whole building: fit `far` to the footprint bounding rectangle aligned to the front edge (vertex 0→1, same as prebuilt) × floors×floor height.
/// - Wing: draw `mashup-{model_prefix}-far` at its authored XZ size about its origin, as the normal assembly draws the wing's parts
///   (wings are authored smaller than their cells and the remainder is the gap between wings), × the wing's assembled height
///   (MashupBuildingMeshBuilder.WingHeight), where the normal assembly draws the wing (MashupBuildingMeshBuilder.ResolveDrawnPlacement).
///   Wings without distant models stretch a unit cube to the occupied cells (sub-building master width×height cells).
/// - Site that draws its ground (<see cref="BuildingMeshBuilder.HasGroundSite"/>): the floor of master draw_floor over the site the detailed mesh covers,
///   laid on the terrain as a crop is, under everything else.
///   Such a site with nothing to show from afar is the terrain itself, never a box.
/// - 農地は地形に沿う作付けと作業場の面に畝と草の模様を残す。株のメッシュは遠景では使わない。
/// - A landfill's garbage, soil, and roads (<see cref="OpenSpaceLayout.Surface.FarLift"/>) cover the hill the backend has raised.
/// - Depot: a strip of the track material along each track, the shed's `yard_shed*_far` where the detailed mesh stands them, and the units around the tracks as a plant's.
/// - Port: the quay slab, yard, and in-site roads, and the `{part}_far` of its facility module, cranes, and yard cargo where the detailed mesh stands them.
///   Parts without distant models are left out.
/// - Plant unit: draw `{part}_far` at its authored size, scaled as the plan scales the unit, where the plan places it. Units without distant models are left out.
///   A unit span (<see cref="OpenSpaceLayout.Span.Unit"/>) draws `{part}_far` and its legs' `{leg}_far` piece by piece as the detailed mesh lays them.
/// Resolve models by scanning exterior model-number folders.
/// Fit height above the model origin (contact plane), so underground/underwater geometry below origin scales identically.
/// Keep the model's materials and UVs; triangles sharing a material go into one submesh across wings.
/// Unit cubes have a null material, which the caller replaces with the default building material.
/// </summary>
public static class FarBuildingMeshBuilder
{
    private static Mesh unitBox;

    private sealed class CachedModelGeometry
    {
        public Vector3[] vertices;
        public Vector2[] uvs;
        public Bounds bounds;
        public int[][] subMeshTriangles;
        public Material[] materials;
    }

    private static readonly Dictionary<GameObject, CachedModelGeometry> modelGeometryCache = new Dictionary<GameObject, CachedModelGeometry>();

    static FarBuildingMeshBuilder() => AssetPackStore.CityChanging += ClearModelGeometryCache;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ClearModelGeometryCache() => modelGeometryCache.Clear();

    /// <summary>
    /// Cache extracted managed geometry per distant-part prefab so hundreds of far buildings do not repeatedly
    /// combine, copy vertex arrays from native Mesh memory, and destroy temporary meshes.
    /// </summary>
    private static CachedModelGeometry GetModelGeometry(GameObject model)
    {
        if (model == null) return null;
        if (modelGeometryCache.TryGetValue(model, out CachedModelGeometry cached)) return cached;
        Mesh combined = BuildingMeshUtils.CombineModuleMeshes(model, out Material[] materials);
        if (combined == null)
        {
            modelGeometryCache[model] = null;
            return null;
        }
        Vector2[] uv = combined.uv;
        int vertexCount = combined.vertexCount;
        var triangles = new int[combined.subMeshCount][];
        for (int s = 0; s < combined.subMeshCount; s++) triangles[s] = combined.GetTriangles(s);
        cached = new CachedModelGeometry
        {
            vertices = combined.vertices,
            uvs = uv.Length == vertexCount ? uv : new Vector2[vertexCount],
            bounds = combined.bounds,
            subMeshTriangles = triangles,
            materials = materials,
        };
        Object.Destroy(combined);
        modelGeometryCache[model] = cached;
        return cached;
    }

    /// <returns>Null for buildings without wings or distant models that do not draw their ground (caller uses an extruded footprint box).</returns>
    public static BuildingMeshResult Generate(BuildingSummary buildingData)
    {
        string prefix = BuildingMeshUtils.GetGlbPrefix1(buildingData);
        var parts = new BuildingMeshParts();

        List<Color32> shades = null;
        int modelType = BuildingMeshBuilder.GetModelType(buildingData);
        bool site = BuildingMeshBuilder.HasGroundSite(modelType);
        Vector3 center = Vector3.zero;
        float Ground(Vector2 at) => Utils.GetGroundHeight(new Vector3(center.x + at.x, 1000f, center.z + at.y)) - center.y;
        if (site)
        {
            BuildingMeshUtils.ResolveParcelContext(buildingData, out _, out center);
            Vector2[] ground = modelType == Constants.MODEL_MODULAR_GROUND
                ? ModularBuildingMeshBuilder.SitePolygon(buildingData, modelType, out _, out _)
                : OpenSpaceBuildingMeshBuilder.GroundSite(buildingData, modelType);
            Material floor = BuildingMeshUtils.ResolveFloorMaterialFromMaster(buildingData, prefix);
            if (floor != null && ground != null && ground.Length >= 3)
            {
                AddGround(ground, floor, Ground, parts);
                if (modelType == Constants.MODEL_PARK)
                {
                    int modelId = BuildingMeshUtils.ResolveModelId(prefix, buildingData.visual_variant);
                    var tree = BuildingMeshUtils.GetPartBySuffixScan(prefix, "site_tree1_far", modelId);
                    var materials = BuildingMeshUtils.GetModuleMaterials(tree);
                    var leaves = materials == null ? null : System.Array.Find(materials, m => m != null && m.shader.name == "CityGenesis/Foliage");
                    shades = AddTrees(ground, center, Ground, parts, leaves ?? AssetPackStore.LoadNamedMaterial("PATH_TREE"));
                }
            }
        }
        if (modelType == Constants.MODEL_PORT)
        {
            AddPort(buildingData, prefix, parts);
        }
        else if (modelType == Constants.MODEL_RAIL_YARD)
        {
            AddRailYard(buildingData, prefix, Ground, parts);
        }
        else if (OpenSpaceLayout.IsFacilityModel(modelType) || buildingData.sub_buildings is { Count: > 0 })
        {
            AddPlacements(buildingData, modelType, prefix, Ground, parts);
        }
        else if (buildingData.polygonArray is { Length: >= 3 })
        {
            AddWhole(buildingData, prefix, Mathf.Max(1, buildingData.floors ?? 1) * BuildingMeshUtils.GetFloorHeight(buildingData), parts);
        }

        if (parts.triangles.Count == 0)
        {
            return site ? new BuildingMeshResult(new Mesh(), new Material[0]) : null;
        }
        Mesh mesh = parts.ToMesh();
        if (shades != null)
        {
            while (shades.Count < mesh.vertexCount) shades.Add(Color.white);
            mesh.SetColors(shades);
        }
        return BuildingMeshBuilder.MergeSubMeshes(new BuildingMeshResult(mesh, parts.materials.ToArray()));
    }

    internal static void AddGround(Vector2[] polygon, Material material, System.Func<Vector2, float> ground, BuildingMeshParts parts, float uvScale = 1f)
        => AddSurface(new OpenSpaceLayout.Surface { Polygon = polygon, Lift = ModularBodyBuilder.GROUND_OFFSET }, material, ground, parts, uvScale);

    // 建設中は詳細と同じ順序で建ったものを選び、その中で遠景モデルのあるものを描く。
    internal static void AddPlacements(BuildingSummary buildingData, int modelType, string prefix,
        System.Func<Vector2, float> Ground, BuildingMeshParts parts, float? standingShare = null)
    {
        int variantNumber = BuildingMeshUtils.ResolveModelId(prefix, buildingData.visual_variant);
        if (OpenSpaceLayout.IsFacilityModel(modelType))
        {
            OpenSpaceLayout.Plan plan = OpenSpaceBuildingMeshBuilder.FacilityPlan(buildingData, modelType);
            if (plan.Waterside)
            {
                // A waterside plan's units stand at the water's surface over water, as its detailed mesh places them.
                BuildingMeshUtils.ResolveParcelContext(buildingData, out _, out Vector3 center);
                Ground = at => Utils.GetPathSurfaceHeight(new Vector3(center.x + at.x, 1000f, center.z + at.y)) - center.y;
            }
            if (standingShare.HasValue) plan = OpenSpaceBuildingMeshBuilder.Standing(plan, standingShare.Value);
            foreach (OpenSpaceLayout.Prop unit in plan.Props)
            {
                GameObject model = unit.Unit ? BuildingMeshUtils.GetPartBySuffixScan(prefix, unit.Part + "_far", variantNumber) : null;
                if (model == null) continue;
                if (unit is OpenSpaceLayout.EmergencyBody body)
                {
                    EmergencyBuildingMesh.Append(body, model, DrawLod.Far, Ground(unit.Position) + .02f, parts);
                    continue;
                }
                AddStretched(model, null, 0f, Quaternion.LookRotation(new Vector3(unit.Forward.x, 0f, unit.Forward.y)),
                    new Vector3(unit.Position.x, Ground(unit.Ground ?? unit.Position) + unit.Lift, unit.Position.y), parts, unit.Scale);
            }
            var pieces = new List<Matrix4x4>();
            var legs = new List<Matrix4x4>();
            foreach (OpenSpaceLayout.Span span in plan.Spans)
            {
                GameObject model = span.Unit ? BuildingMeshUtils.GetPartBySuffixScan(prefix, span.Part + "_far", variantNumber) : null;
                if (model == null) continue;
                GameObject leg = span.Leg != null ? BuildingMeshUtils.GetPartBySuffixScan(prefix, span.Leg + "_far", variantNumber) : null;
                CachedModelGeometry body = GetModelGeometry(model);
                CachedModelGeometry support = leg != null ? GetModelGeometry(leg) : null;
                if (body == null) continue;
                pieces.Clear();
                legs.Clear();
                OpenSpaceBuildingMeshBuilder.SpanTransforms(span, 2f * Mathf.Max(-body.bounds.min.x, body.bounds.max.x), support != null ? support.bounds.max.y : 0f, Ground, pieces, legs);
                foreach (Matrix4x4 matrix in pieces) AddTransformed(body, matrix, parts);
                if (support != null) foreach (Matrix4x4 matrix in legs) AddTransformed(support, matrix, parts);
            }
            foreach (OpenSpaceLayout.Surface crop in plan.Surfaces)
            {
                if (!crop.FarmGround && crop.FarLift <= 0f) continue;
                if (crop.Rows.HasValue && ClosedBuildingLook.IsClosed(buildingData))
                {
                    AddSurface(crop, AssetPackStore.LoadNamedMaterial(ClosedBuildingLook.FieldMaterial), Ground, parts);
                    continue;
                }
                GameObject part = BuildingMeshUtils.GetPartBySuffixScan(prefix, crop.Material, variantNumber);
                Material[] materials = part != null ? BuildingMeshUtils.GetModuleMaterials(part) : null;
                if (materials != null && materials.Length > 0) AddSurface(crop, materials[0], Ground, parts);
            }
        }
        else if (buildingData.sub_buildings != null && buildingData.sub_buildings.Count > 0)
        {
            // Building GO is placed at center terrain elevation; rest wings on their own terrain-height difference (same as normal assembly).
            Vector2 origin = buildingData.centerPointArray != null && buildingData.centerPointArray.Length >= 2
                ? new Vector2(buildingData.centerPointArray[0], buildingData.centerPointArray[1])
                : Vector2.zero;
            float centerY = Utils.GetGroundHeight(new Vector3(origin.x, 1000f, origin.y));
            float floorHeight = BuildingMeshUtils.GetFloorHeight(buildingData);
            var wings = standingShare.HasValue ? MashupBuildingMeshBuilder.StandingWings(buildingData, standingShare.Value) : buildingData.sub_buildings;
            foreach (SubBuildingPlacement placement in wings)
            {
                if (placement?.position == null || placement.position.Length < 2 || string.IsNullOrEmpty(placement.model_prefix))
                {
                    continue;
                }
                var master = MasterDataStore.Instance?.GetSubBuildingMaster(placement.subbuilding_id);
                float halfWidth = (master?.width ?? 1f) * Constants.MASHUP_CELL_SIZE * 0.5f;
                float halfDepth = (master?.height ?? 1f) * Constants.MASHUP_CELL_SIZE * 0.5f;
                MashupBuildingMeshBuilder.ResolveDrawnPlacement(placement, buildingData.agent_id, out Vector2 offset, out float rotation);
                float baseY = Utils.GetGroundHeight(new Vector3(origin.x + offset.x, 1000f, origin.y + offset.y)) - centerY;
                GameObject model = BuildingMeshUtils.GetPartBySuffixScan(prefix, $"mashup-{placement.model_prefix}-far", variantNumber);
                if (standingShare.HasValue && model == null) continue;
                AddStretched(model, model != null ? (Rect?)null : new Rect(-halfWidth, -halfDepth, halfWidth * 2f, halfDepth * 2f),
                    MashupBuildingMeshBuilder.WingHeight(placement, prefix, variantNumber, floorHeight), Quaternion.Euler(0f, -rotation + 180f, 0f),
                    new Vector3(offset.x, baseY, offset.y), parts);
            }
        }
    }

    private const float ContainerUse = .25f; // Operation rate whose container piles stand for the yard from afar, since the mesh does not follow the rate as the detailed yard does.

    private const float PortRoadLift = .3f;  // Keeps the in-site roads clear of the yard's depth from afar (m).

    private static void AddPort(BuildingSummary buildingData, string prefix, BuildingMeshParts parts)
    {
        PortBuildingMeshBuilder.Site site = PortBuildingMeshBuilder.ResolveSite(buildingData);
        Mesh slab = PortBuildingMeshBuilder.SlabMesh(buildingData, site, out Material[] slabMaterials);
        if (slab != null)
        {
            AddMesh(slab, slabMaterials, parts);
            Object.Destroy(slab);
        }
        Material floor = BuildingMeshUtils.ResolveFloorMaterialFromMaster(buildingData, prefix);
        if (floor != null) AddGround(site.Yard, floor, site.Ground, parts, ModularBodyBuilder.GROUND_UV_SCALE);
        Material asphalt = BuildingMeshUtils.GetPartBySuffixScan(prefix, PortLayout.ROAD_PART, site.VariantNumber) is GameObject road
            ? BuildingMeshUtils.GetModuleMaterials(road)?[0] : null;
        foreach (OpenSpaceLayout.Surface surface in site.Plan.Roads)
        {
            if (asphalt != null && surface.Material == PortLayout.ROAD_PART)
                AddSurface(new OpenSpaceLayout.Surface { Polygon = surface.Polygon, Holes = surface.Holes, Lift = PortRoadLift }, asphalt, site.Ground, parts);
        }

        CachedModelGeometry Far(string from, string part) => GetModelGeometry(BuildingMeshUtils.GetPartBySuffixScan(from, part + "_far", site.VariantNumber));
        void Stand(CachedModelGeometry model, Vector2 at, float y, Vector2 forward, float tall = 1f)
        {
            if (model != null)
                AddTransformed(model, Matrix4x4.TRS(new Vector3(at.x, y, at.y), Quaternion.LookRotation(new Vector3(forward.x, 0f, forward.y)), new Vector3(1f, tall, 1f)), parts);
        }
        PortLayout.Module module = site.Plan.Module;
        if (module != null && Far(prefix, "port_building") is CachedModelGeometry building)
            AddTransformed(building, Matrix4x4.TRS(new Vector3(module.Position.x, site.ModuleY, module.Position.y), module.Rotation, Vector3.one), parts);
        CachedModelGeometry craneModel = Far(prefix, "port_crane");
        foreach (PortLayout.Crane crane in site.Plan.Cranes) Stand(craneModel, crane.Position, crane.Y, crane.Normal);

        CachedModelGeometry[] cargo = site.CargoParts.ConvertAll(part => Far(part.prefix, part.name)).ToArray();
        foreach (PortLayout.Stack stack in site.Plan.Stacks)
        {
            int kind = site.Stacked ? PortLayout.TierColor(stack, 0, cargo.Length) : PortLayout.CargoKind(stack, cargo.Length);
            int tiers = 1;
            if (site.Stacked)
            {
                for (tiers = 0; tiers < stack.Tiers && PortLayout.TierUse(stack, tiers) < ContainerUse; tiers++) { }
                if (tiers == 0) continue;
            }
            Stand(cargo[kind], stack.Center, PortBuildingMeshBuilder.StackBase(stack, site.Plan.Cargo.Length, site.Plan.Cargo.Width, site.Ground), stack.Along, tiers);
        }
    }

    /// <summary>Add a mesh already in the building's coordinates.</summary>
    private static void AddMesh(Mesh mesh, Material[] materials, BuildingMeshParts parts)
    {
        int first = parts.vertices.Count;
        parts.vertices.AddRange(mesh.vertices);
        parts.uvs.AddRange(new Vector2[mesh.vertexCount]);
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            List<int> triangles = parts.TrianglesFor(materials[s]);
            foreach (int index in mesh.GetTriangles(s)) triangles.Add(first + index);
        }
    }

    private const float TrackStripHalf = 1.7f; // Leaves the ground visible between neighboring tracks, so they read as tracks from afar.
    private const float TrackStripTop = .3f;
    private const float TrackStripStep = 12f;

    private static void AddRailYard(BuildingSummary buildingData, string prefix, System.Func<Vector2, float> ground, BuildingMeshParts parts)
    {
        RailYardBuildingMeshBuilder.Site site = RailYardBuildingMeshBuilder.ResolveSite(buildingData);
        if (site == null || site.Layout.Rows.Count == 0) return;
        // Beds lie on the ground; a guideway without a bed stands over it as a beam.
        GameObject track = BuildingMeshUtils.GetPartBySuffixScan(prefix, "site_ballast", 0);
        bool beam = track == null;
        if (beam) track = RailYardBuildingMeshBuilder.TrackModel(site.Profile);
        Material[] materials = track != null ? BuildingMeshUtils.GetModuleMaterials(track) : null;
        if (materials is { Length: > 0 })
        {
            Bounds bounds = beam ? RailYardBuildingMeshBuilder.TrackBounds(site.Profile) ?? default : default;
            foreach (Vector2[] axis in site.Layout.LocalAxes())
                AddStrip(axis, beam ? bounds.extents.x : TrackStripHalf, beam ? RailYardBuildingMeshBuilder.TRACK_LIFT + bounds.max.y : TrackStripTop,
                    beam, RoadPath.GetOrCreateRoadMaterial(materials[0]), ground, parts);
        }
        foreach (var (name, matrix) in RailYardBuildingMeshBuilder.ShedParts(site.Layout))
        {
            CachedModelGeometry model = GetModelGeometry(BuildingMeshUtils.GetPartBySuffixScan(prefix, name + "_far", 0));
            if (model != null) AddTransformed(model, Matrix4x4.Translate(Vector3.up * ground(new Vector2(matrix.m03, matrix.m23))) * matrix, parts);
        }
        foreach (OpenSpaceLayout.Prop unit in OpenSpaceBuildingMeshBuilder.RailYardPlan(buildingData, site, null, out _).Props)
        {
            GameObject model = unit.Unit ? BuildingMeshUtils.GetPartBySuffixScan(prefix, unit.Part + "_far", 0) : null;
            if (model != null)
                AddStretched(model, null, 0f, Quaternion.LookRotation(new Vector3(unit.Forward.x, 0f, unit.Forward.y)),
                    new Vector3(unit.Position.x, ground(unit.Position), unit.Position.y), parts);
        }
    }

    /// <summary>A flat strip along a line, top over the ground (m). sides adds its two sides down to the ground.</summary>
    private static void AddStrip(Vector2[] line, float half, float top, bool sides, Material material, System.Func<Vector2, float> ground, BuildingMeshParts parts)
    {
        List<int> triangles = parts.TrianglesFor(material);
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int first = parts.vertices.Count;
            foreach (Vector3 v in new[] { a, b, c, d }) { parts.vertices.Add(v); parts.uvs.Add(new Vector2(v.x, v.z)); }
            triangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
        }
        for (int i = 0; i + 1 < line.Length; i++)
        {
            Vector2 run = line[i + 1] - line[i], side = new Vector2(-run.y, run.x).normalized * half;
            int pieces = Mathf.Max(1, Mathf.CeilToInt(run.magnitude / TrackStripStep));
            for (int k = 0; k < pieces; k++)
            {
                Vector2 from = line[i] + run * (k / (float)pieces), to = line[i] + run * ((k + 1) / (float)pieces);
                float low = ground(from), next = ground(to);
                Vector3 Point(Vector2 at, float y) => new Vector3(at.x, y, at.y);
                Quad(Point(from + side, low + top), Point(to + side, next + top), Point(to - side, next + top), Point(from - side, low + top));
                if (!sides) continue;
                Quad(Point(from + side, low), Point(to + side, next), Point(to + side, next + top), Point(from + side, low + top));
                Quad(Point(to - side, next), Point(from - side, low), Point(from - side, low + top), Point(to - side, next + top));
            }
        }
    }

    // 風車の敷地は羽根の回転に必要な空間を含む。遠景も超遠景も塔の原点を動かさず、静止した羽根を実寸で描く。
    internal static bool AddTurbine(string prefix, int modelId, Quaternion rotation, Vector3 center, BuildingMeshParts parts)
    {
        var model = BuildingMeshUtils.GetPartBySuffixScan(prefix, "far", modelId)
            ?? BuildingMeshUtils.GetPartBySuffixScan(prefix, "top-prebuilt", modelId);
        var geometry = GetModelGeometry(model);
        if (geometry == null) return false;
        AddTransformed(geometry, Matrix4x4.TRS(center, rotation, Vector3.one), parts);
        return true;
    }

    /// <summary>建物全体の遠景。風車以外は、正面の辺に向きを合わせた外接矩形と指定の高さへ合わせる。</summary>
    internal static bool AddWhole(BuildingSummary buildingData, string prefix, float height, BuildingMeshParts parts)
    {
        int variantNumber = BuildingMeshUtils.ResolveModelId(prefix, buildingData.visual_variant);
        if (PreBuiltBuildingMeshBuilder.IsWindTurbine(buildingData.variant))
            return AddTurbine(prefix, variantNumber, BuildingRoadAccess.PrebuiltRotation(BuildingMeshUtils.GetFootprint(buildingData)),
                Vector3.zero, parts);
        GameObject model = BuildingMeshUtils.GetPartBySuffixScan(prefix, "far", variantNumber);
        if (model == null) return false;
        Vector2[] footprint = BuildingMeshUtils.GetFootprint(buildingData);
        if (prefix == OpenSpaceLayout.AirportPrefix)
            footprint = ModularBuildingMeshBuilder.TerminalOutline(buildingData, footprint);
        Quaternion rotation = BuildingRoadAccess.PrebuiltRotation(footprint);
        Quaternion inverse = Quaternion.Inverse(rotation);
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (Vector2 point in footprint)
        {
            Vector3 local = inverse * new Vector3(point.x, 0f, point.y);
            min = Vector2.Min(min, new Vector2(local.x, local.z));
            max = Vector2.Max(max, new Vector2(local.x, local.z));
        }
        // 整地した敷地の帯の内側へ収める既成建物は、詳細の形と同じだけ縮める。
        Vector3 planScale = SiteGrading.PrebuiltScale(buildingData, footprint);
        Vector2 middle = (min + max) * .5f, half = Vector2.Scale((max - min) * .5f, new Vector2(planScale.x, planScale.z));
        AddStretched(model, Rect.MinMaxRect(middle.x - half.x, middle.y - half.y, middle.x + half.x, middle.y + half.y),
            height, rotation, Vector3.zero, parts);
        return true;
    }

    /// <summary>
    /// Stretch the model (or unit cube) in unrotated local space to rect in XZ and height vertically, then rotate/translate into place.
    /// A null rect keeps the authored XZ about the model origin; a height of 0 keeps the authored height. scale then applies along the model's axes.
    /// </summary>
    private static void AddStretched(GameObject model, Rect? rect, float height, Quaternion rotation, Vector3 offset, BuildingMeshParts parts, Vector3? scale = null)
    {
        CachedModelGeometry source = GetModelGeometry(model);
        Vector3[] vertices;
        Vector2[] uv;
        Bounds bounds;
        int[][] subMeshTriangles;
        Material[] materials;
        if (source != null)
        {
            vertices = source.vertices;
            uv = source.uvs;
            bounds = source.bounds;
            subMeshTriangles = source.subMeshTriangles;
            materials = source.materials;
        }
        else
        {
            Mesh box = UnitBox;
            vertices = box.vertices;
            Vector2[] boxUv = box.uv;
            uv = boxUv.Length == vertices.Length ? boxUv : new Vector2[vertices.Length];
            bounds = box.bounds;
            subMeshTriangles = new int[box.subMeshCount][];
            for (int s = 0; s < box.subMeshCount; s++) subMeshTriangles[s] = box.GetTriangles(s);
            materials = null;
        }
        float scaleY = height > 0f ? height / Mathf.Max(bounds.max.y, 0.01f) : 1f;
        Vector3 appliedScale = scale ?? Vector3.one;
        int first = parts.vertices.Count;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 v = vertices[i];
            var local = new Vector3(v.x, v.y * scaleY, v.z);
            if (rect is Rect fit)
            {
                local.x = fit.xMin + (v.x - bounds.min.x) * fit.width / Mathf.Max(bounds.size.x, 0.01f);
                local.z = fit.yMin + (v.z - bounds.min.z) * fit.height / Mathf.Max(bounds.size.z, 0.01f);
            }
            parts.vertices.Add(rotation * Vector3.Scale(local, appliedScale) + offset);
        }
        parts.uvs.AddRange(uv);
        for (int s = 0; s < subMeshTriangles.Length; s++)
        {
            Material material = materials != null && materials.Length > 0 ? materials[Mathf.Min(s, materials.Length - 1)] : null;
            List<int> triangles = parts.TrianglesFor(material);
            int[] indices = subMeshTriangles[s];
            for (int i = 0; i < indices.Length; i++)
            {
                triangles.Add(first + indices[i]);
            }
        }
    }

    private const float SurfaceStep = 24f;  // Longest edge of a distant surface's triangles between two readings of the ground (m).

    /// <summary>
    /// 遠景の敷地や作付けの面を、頂点ごとに地形の高さに合わせる。
    /// 作付けは畝に沿って、その他はローカルの XZ に沿って UV を取る。工事現場の土は詳細と同じ縮尺に合わせる。
    /// </summary>
    private static void AddSurface(OpenSpaceLayout.Surface surface, Material material, System.Func<Vector2, float> ground, BuildingMeshParts parts, float uvScale = 1f)
    {
        OpenSpaceBuildingMeshBuilder.Triangulate(surface, out List<Vector2> points, out List<int> source);
        Vector2 along = (surface.Rows ?? Vector2.up) * uvScale, across = new Vector2(along.y, -along.x);
        int first = parts.vertices.Count;
        float step = SurfaceStep, lift = surface.Lift;
        if (surface.FarmGround)
        {
            // 棟の間の狭い部分にも縁から離れた頂点を残す。地形の起伏を粗く拾うぶんだけ土を浮かせる。
            step = 8f;
            lift = .03f;
            material = BuildingManager.FarmGroundMaterial(material, surface.FarmYard);
            parts.uv2 ??= new List<Vector2>();
            while (parts.uv2.Count < first) parts.uv2.Add(Vector2.zero);
        }
        List<int> triangles = parts.TrianglesFor(material);
        if (surface.FarLift > 0f)
        {
            // Covers a raised hill: a triangle's flat face dips under the hill's curve between the points it reads. The curve is gentler
            // on a larger hill, so this step keeps the dip within the lift on any size.
            lift = surface.FarLift;
            step = Mathf.Clamp(Mathf.Sqrt(.24f * Mathf.Sqrt(Mathf.Abs(PolygonUtils.SignedArea(surface.Polygon)))), 4f, SurfaceStep);
        }
        foreach (var (a, b, c) in BuildingMeshBuilder.SubdivideTrianglesByEdgeLength(points, source, step))
        {
            // Plan triangles are counterclockwise in XZ, which faces down; reverse them to face up.
            triangles.Add(first + a);
            triangles.Add(first + c);
            triangles.Add(first + b);
        }
        foreach (Vector2 point in points)
        {
            parts.vertices.Add(new Vector3(point.x, ground(point) + lift, point.y));
            parts.uvs.Add(new Vector2(Vector2.Dot(point - surface.RowOrigin, across), Vector2.Dot(point - surface.RowOrigin, along)));
            if (surface.FarmGround) parts.uv2.Add(OpenSpaceBuildingMeshBuilder.FarmEdge(surface, point));
        }
    }

    private const float TreeStep = 15f;
    private static readonly Vector3[] Crown = {
        new(0, -.04f, 0), new(.12f, 1, 0), new(1, .56f, 0), new(.3f, .61f, .95f),
        new(-.83f, .53f, .55f), new(-.78f, .6f, -.6f), new(.35f, .52f, -.89f)
    };
    private static readonly int[] CrownTriangles = {
        2,1,3, 3,1,4, 4,1,5, 5,1,6, 6,1,2,
        2,3,0, 3,4,0, 4,5,0, 5,6,0, 6,2,0
    };

    // 遠景では園路や競技場の配置を解かず、地形プロップと同じ乱数で木の位置と大きさを固定する。
    // 広い敷地の中央は芝を残し、地形標高は樹冠の中心で一度だけ読む。
    private static List<Color32> AddTrees(Vector2[] site, Vector3 center, System.Func<Vector2, float> ground, BuildingMeshParts parts, Material material)
    {
        if (material == null) return null;
        Vector2 min = site[0], max = site[0], origin = new Vector2(center.x, center.z);
        foreach (Vector2 point in site)
        {
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        var first = Vector2Int.FloorToInt((min + origin) / TreeStep);
        var last = Vector2Int.FloorToInt((max + origin) / TreeStep);
        var corners = new Vector2[4];
        List<int> triangles = null;
        List<Color32> shades = null;
        for (int x = first.x; x <= last.x; x++)
        for (int z = first.y; z <= last.y; z++)
        {
            var sample = PropGeometry.Sample(x, z, TreeStep, 0);
            Vector2 at = sample.position - origin;
            Vector2 edge = Vector2.Min(at - min, max - at);
            if (Mathf.Min(edge.x, edge.y) > TreeStep * (1f + sample.edgeRank)) continue;
            float r = 4.6f * sample.scale;
            corners[0] = at + new Vector2(-r, -r);
            corners[1] = at + new Vector2(r, -r);
            corners[2] = at + new Vector2(r, r);
            corners[3] = at + new Vector2(-r, r);
            if (!OpenSpaceLayout.ContainsPolygon(site, corners)) continue;

            triangles ??= parts.TrianglesFor(material);
            shades ??= new List<Color32>();
            int start = parts.vertices.Count;
            while (shades.Count < start) shades.Add(Color.white);
            var foot = new Vector3(at.x, ground(at), at.y);
            var size = new Vector3(r, (7f + 4f * sample.waterRank) * sample.scale, r);
            // 葉の材質は頂点色の赤を陰影、アルファを葉の塊と抜き板の区別に使う。
            foreach (Vector3 v in Crown)
            {
                parts.vertices.Add(foot + Vector3.Scale(v, size));
                parts.uvs.Add(Vector2.zero);
                byte shade = (byte)(58 + 185 * v.y);
                shades.Add(new Color32(shade, shade, shade, 255));
            }
            foreach (int index in CrownTriangles) triangles.Add(start + index);
        }
        return shades;
    }

    internal static System.Action<Matrix4x4> PartPlacer(GameObject model, BuildingMeshParts parts, out Bounds bounds)
    {
        CachedModelGeometry source = GetModelGeometry(model);
        bounds = source?.bounds ?? default;
        return source == null ? null : matrix => AddTransformed(source, matrix, parts);
    }

    internal static void AddPart(GameObject model, Matrix4x4 matrix, BuildingMeshParts parts)
    {
        CachedModelGeometry source = GetModelGeometry(model);
        if (source != null) AddTransformed(source, matrix, parts);
    }

    /// <summary>Add cached model geometry through a transform relative to the building (a span's piece or leg, which is sheared or stretched).</summary>
    private static void AddTransformed(CachedModelGeometry source, Matrix4x4 matrix, BuildingMeshParts parts)
    {
        int first = parts.vertices.Count;
        Vector3[] vertices = source.vertices;
        for (int i = 0; i < vertices.Length; i++) parts.vertices.Add(matrix.MultiplyPoint3x4(vertices[i]));
        parts.uvs.AddRange(source.uvs);
        for (int s = 0; s < source.subMeshTriangles.Length; s++)
        {
            Material material = source.materials != null && source.materials.Length > 0 ? source.materials[Mathf.Min(s, source.materials.Length - 1)] : null;
            List<int> triangles = parts.TrianglesFor(material);
            int[] indices = source.subMeshTriangles[s];
            for (int i = 0; i < indices.Length; i++) triangles.Add(first + indices[i]);
        }
    }

    /// <summary>Unit-width/depth/height box with origin at bottom center (no bottom face).</summary>
    private static Mesh UnitBox
    {
        get
        {
            if (unitBox != null)
            {
                return unitBox;
            }
            var faces = new[]
            {
                new[] { new Vector3(-.5f, 1f, -.5f), new Vector3(-.5f, 1f, .5f), new Vector3(.5f, 1f, .5f), new Vector3(.5f, 1f, -.5f) },
                new[] { new Vector3(-.5f, 0f, -.5f), new Vector3(-.5f, 1f, -.5f), new Vector3(.5f, 1f, -.5f), new Vector3(.5f, 0f, -.5f) },
                new[] { new Vector3(.5f, 0f, .5f), new Vector3(.5f, 1f, .5f), new Vector3(-.5f, 1f, .5f), new Vector3(-.5f, 0f, .5f) },
                new[] { new Vector3(-.5f, 0f, .5f), new Vector3(-.5f, 1f, .5f), new Vector3(-.5f, 1f, -.5f), new Vector3(-.5f, 0f, -.5f) },
                new[] { new Vector3(.5f, 0f, -.5f), new Vector3(.5f, 1f, -.5f), new Vector3(.5f, 1f, .5f), new Vector3(.5f, 0f, .5f) },
            };
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            foreach (Vector3[] face in faces)
            {
                int first = vertices.Count;
                vertices.AddRange(face);
                triangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
            }
            unitBox = new Mesh { name = "FarUnitBox" };
            unitBox.SetVertices(vertices);
            unitBox.SetTriangles(triangles, 0);
            unitBox.RecalculateBounds();
            return unitBox;
        }
    }
}
