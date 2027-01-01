using UnityEngine;
using System.Collections.Generic;
using GeneratedModels;

/// <summary>
/// Building mesh generator using modular assembly.
/// Generate walls/ground with ModularBodyBuilder, roofs with Flat / House / Gable builders,
/// place rooftop props, then combine/bake.
/// </summary>
public class ModularBuildingMeshBuilder : IBuildingMeshGenerator
{
    private static readonly StageMarker roofMarker = new StageMarker("Building.Roof");
    private static readonly StageMarker combineMarker = new StageMarker("Building.Combine");
    private static readonly StageMarker normalsMarker = new StageMarker("Building.Normals");
    private static readonly StageMarker destroyTemporaryMarker = new StageMarker("Building.DestroyTemporary");

    static Vector2[] GymRoofCorners(Vector2[] outline)
    {
        // 台形を含む凸四辺形では、壁の上端をそのまま大屋根の四隅に使える。
        bool convexQuad = outline.Length == 4;
        for (int i = 0; convexQuad && i < 4; i++)
        {
            Vector2 a = outline[(i + 1) % 4] - outline[i];
            Vector2 b = outline[(i + 2) % 4] - outline[(i + 1) % 4];
            convexQuad = a.x * b.y - a.y * b.x > 0;
        }
        if (convexQuad) return outline;

        // 隅切りや凹部のある棟では正面に妻面を残し、収まる矩形のうち面積の大きいものを選ぶ。
        // 奥行きを延ばすほど収まる幅は狭まるので、直前に収まった幅から調べる。
        Vector2 half = (outline[1] - outline[0]) * .5f;
        Vector2 front = outline[0] + half;
        Vector2 inward = new Vector2(-half.y, half.x).normalized;
        float depth = 0;
        foreach (var p in outline) depth = Mathf.Max(depth, Vector2.Dot(p - front, inward));
        const int steps = 12;
        int width = steps, length = 1, best = 0;
        Vector2[] corners = null;
        while (length <= steps && width > 0)
        {
            Vector2 back = front + inward * (depth * length / steps);
            Vector2 span = half * ((float)width / steps);
            var rect = new[] { front - span, front + span, back + span, back - span };
            if (!OpenSpaceLayout.ContainsPolygon(outline, rect))
            {
                width--;
                continue;
            }
            if (length * width > best)
            {
                corners = rect;
                best = length * width;
            }
            length++;
        }
        return corners;
    }

    // 市民体育館の roofprop は体育室を覆う一枚の大屋根。玄関の後退後の外周に軒先を合わせ、アーチの高さは実寸に保つ。
    static void GymRoof(FlatRoofBuilder.PropPlacement placement, Vector2[] outline,
        List<CombineInstance> instances, List<Material> materials, List<Mesh> temporary)
    {
        var source = placement.Part?.GetComponentInChildren<MeshFilter>()?.sharedMesh;
        if (source == null) return;
        Vector2[] corners = GymRoofCorners(outline);
        if (corners == null) return;

        // 既成建物と同じくローカル +X が正面、+Z が間口方向。台形でも妻面と側面をそれぞれの辺に沿わせる。
        var roof = Object.Instantiate(source);
        temporary.Add(roof);
        Bounds bounds = source.bounds;
        var vertices = roof.vertices;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 v = vertices[i];
            float u = Mathf.InverseLerp(bounds.min.z, bounds.max.z, v.z);
            float t = Mathf.InverseLerp(bounds.max.x, bounds.min.x, v.x);
            Vector2 p = Vector2.Lerp(Vector2.Lerp(corners[0], corners[1], u), Vector2.Lerp(corners[3], corners[2], u), t);
            vertices[i] = new Vector3(p.x, placement.Height + v.y, p.y);
        }
        roof.vertices = vertices;
        BuildingMeshUtils.AddSubMeshInstances(roof, Matrix4x4.identity, placement.Materials, instances, materials, temporary);
    }

    // 客室棟の長辺にラウンジを沿わせる。細い棟や凹形では外周に収まるものだけを残す。
    static void HotelRoof(FlatRoofBuilder.PropPlacement placement, OpenSpaceLayout.HotelPlan hotel,
        List<CombineInstance> instances, List<Material> materials, List<Mesh> temporary)
    {
        var mesh = placement.Part?.GetComponentInChildren<MeshFilter>()?.sharedMesh;
        if (mesh == null) return;
        Vector2[] outline = hotel.Outline;
        Vector2 axis = hotel.Axis;
        Vector2 across = new Vector2(-axis.y, axis.x);
        var bounds = new Bounds();
        foreach (var p in outline)
            bounds.Encapsulate(new Vector3(Vector2.Dot(p-outline[0], axis), 0, Vector2.Dot(p-outline[0], across)));
        float width = mesh.bounds.size.x, depth = mesh.bounds.size.z;
        float span = bounds.size.x - 2, available = bounds.size.z - 2;
        if (width <= 0 || depth <= 0 || span < width || available < depth) return;
        Vector2 center = outline[0] + axis*bounds.center.x + across*bounds.center.z;
        float scale = Mathf.Min(1.7f, span/width, available/depth);
        void Place(float offset, float size)
        {
            Vector2 at = center + axis*offset;
            Vector2 normal = across;
            if (hotel.Projections != null)
            {
                // 屋根を横断する線分の中点を通し、棟の両端でもラウンジを客室の列に沿わせる。
                Vector2 Middle(float x)
                {
                    float sum = 0;
                    for (int i = 0; i < outline.Length; i++)
                    {
                        Vector2 a = outline[i]-center, b = outline[(i+1)%outline.Length]-center;
                        float from = Vector2.Dot(a,axis), to = Vector2.Dot(b,axis);
                        if ((from > x) == (to > x)) continue;
                        sum += Vector2.Dot(Vector2.Lerp(a,b,(x-from)/(to-from)),across);
                    }
                    return center+axis*x+across*(sum*.5f);
                }
                at = Middle(offset);
                float reach = width*size*.4f;
                Vector2 tangent = (Middle(offset+reach)-Middle(offset-reach)).normalized;
                normal = new Vector2(-tangent.y,tangent.x);
            }
            var rotation = Quaternion.LookRotation(new Vector3(normal.x, 0, normal.y));
            while (!OpenSpaceLayout.ContainsPolygon(outline, PortLayout.RotatedRect(at, rotation,
                new Bounds(mesh.bounds.center*size, mesh.bounds.size*size))))
            {
                if (size <= 1) return;
                size = Mathf.Max(1,size-.1f);
            }
            var transform = Matrix4x4.TRS(new Vector3(at.x, placement.Height, at.y), rotation, new Vector3(size, 1, size));
            BuildingMeshUtils.AddSubMeshInstances(mesh, transform, placement.Materials, instances, materials, temporary);
        }
        Place(0, scale);
        if (span >= width*(scale+2)+10)
        {
            Place((span-width)*.5f-2.5f, 1);
            Place(-(span-width)*.5f+2.5f, 1);
        }
    }

    /// <summary>Set while generating a building whose entrance is drawn at street level instead (<see cref="GroundFloorSite.ReplacesEntrance"/>). The walls still make room for it.</summary>
    internal static bool OmitEntrance { get; set; }

    public BuildingMeshResult Generate(BuildingSummary buildingData, bool isDynamic = false)
    {
        if (buildingData.polygonArray == null || buildingData.polygonArray.Length < 3)
        {
            Debug.LogWarning($"[MBMB] Invalid polygon data for Building ID: {buildingData.agent_id}. Using default building.");
            return BuildingMeshBuilder.GenerateSimpleBuilding(BuildingMeshUtils.GetFootprint(buildingData), 1, LocalConstants.FLOOR_HEIGHT);
        }

        Vector2[] footprint = BuildingMeshUtils.GetFootprint(buildingData);
        int floors = Mathf.Max(1, buildingData.floors ?? 1);
        string prefix = BuildingMeshUtils.ResolveModelNaming(buildingData).Prefix;
        float floorHeight = BuildingMeshUtils.GetFloorHeight(buildingData);
        float visual_variant = buildingData.visual_variant;
        float visual_variant2 = buildingData.visual_variant2;
        int modelType = GetModelType(buildingData);
        int buildingShape = GetBuildingShape(buildingData);

        Vector2[] fenceFootprint = SitePolygon(buildingData, modelType, out Vector3 centerPointWorld, out bool graded);

        Material floorMaterial = BuildingMeshUtils.ResolveFloorMaterialFromMaster(buildingData, prefix);

        return GenerateInternal(footprint, floors, prefix, floorHeight, visual_variant, visual_variant2, modelType, buildingShape, fenceFootprint, centerPointWorld, isDynamic && !graded,
            floorMaterial: floorMaterial, fillFringe: BuildingMeshUtils.GetFringe(buildingData), siteOwner: buildingData);
    }

    /// <summary>
    /// Site the fence, tiles, and ground panel cover (local XZ): the parcel, or the footprint for a ground model without one (null for other
    /// models without one). On a graded site they stand on its flat ground (graded), which needs no terrain following.
    /// </summary>
    public static Vector2[] SitePolygon(BuildingSummary buildingData, int modelType, out Vector3 centerPointWorld, out bool graded)
    {
        Vector2[] site = BuildingMeshUtils.ResolveParcelContext(buildingData, out ParcelSummary parcel, out centerPointWorld);
        if (site == null && modelType == Constants.MODEL_MODULAR_GROUND)
        {
            site = (Vector2[])BuildingMeshUtils.GetFootprint(buildingData).Clone();
            UnityLog.If(LocalConstants.UNITY_LOG_BUILDING,
                () => $"[MBMB] parcel_id={buildingData.parcel_id} から fenceFootprint を取得できなかったため、building footprint をフォールバックします。");
        }
        Vector2[] flatGround = SiteGrading.Flat(buildingData, parcel, site, centerPointWorld);
        graded = flatGround != null;
        return flatGround ?? site;
    }

    /// <summary>
    /// The building's own body up to builtFloors floors, standing on its foundation, without its site (fence, ground panel, scatter,
    /// parking lot): the finished part of a construction site, which draws its own ground. Below the full floor count the body is
    /// left open at that floor (no roof, rooftop props, or top-floor parts). Null when the building has no body to draw.
    /// </summary>
    public static BuildingMeshResult GenerateShell(BuildingSummary buildingData, int builtFloors)
    {
        int modelType = GetModelType(buildingData);
        int floors = Mathf.Max(1, buildingData.floors ?? 1);
        int buildingShape = GetBuildingShape(buildingData);
        builtFloors = Mathf.Min(builtFloors, floors);
        // SHAPE_FULL draws only its top floor, which a part-built body does not have yet.
        if (modelType == Constants.MODEL_MODULAR_GROUND || builtFloors < 1 || (buildingShape == Constants.SHAPE_FULL && builtFloors < floors)
            || buildingData.polygonArray == null || buildingData.polygonArray.Length < 3)
        {
            return null;
        }
        BuildingMeshUtils.ResolveParcelContext(buildingData, out _, out Vector3 centerPointWorld);
        return GenerateInternal(BuildingMeshUtils.GetFootprint(buildingData), floors, BuildingMeshUtils.ResolveModelNaming(buildingData).Prefix,
            BuildingMeshUtils.GetFloorHeight(buildingData), buildingData.visual_variant, buildingData.visual_variant2, modelType, buildingShape,
            null, centerPointWorld, builtFloors: builtFloors, siteDecorations: false, siteOwner: buildingData);
    }

    // 工事中と遠景でも、平場には車道が、元の区画には植栽帯までが収まる同じ位置に本体を置く。
    internal static Vector2[] TerminalOutline(BuildingSummary data, Vector2[] footprint, Vector2[] flat = null)
    {
        if (data == null) return OpenSpaceLayout.AirportFootprint(footprint, flat, null);
        var parcel = BuildingMeshUtils.ResolveParcelContext(data, out var summary, out var center);
        flat ??= SiteGrading.Flat(data, summary, parcel, center) ?? parcel;
        return OpenSpaceLayout.AirportFootprint(footprint, flat, parcel);
    }

    /// <summary>
    /// Outline the body's walls stand on: the footprint with the edges bearing the entrance or exterior stairs set back.
    /// The footprint itself for a building with neither, or whose body another builder draws.
    /// What a construction site stands around the body (scaffolding, site top, frame) follows this outline to stay flush with the finished floors.
    /// </summary>
    public static Vector2[] ResolveBodyOutline(BuildingSummary buildingData, Vector2[] footprint)
    {
        int modelType = GetModelType(buildingData);
        if (footprint == null || !BuildingMeshBuilder.IsApplicableModelType(modelType)) return footprint;
        var prefix = BuildingMeshUtils.ResolveModelNaming(buildingData).Prefix;
        if (prefix == OpenSpaceLayout.AirportPrefix)
            footprint = TerminalOutline(buildingData, footprint);
        return ResolveWalls(buildingData, footprint, prefix, modelType);
    }

    /// <summary>
    /// Outline (local XZ) no view passes through from the ground to height: the walls drawn in past their recesses, such as balconies and arcades,
    /// and by margin. Null for buildings that are not their outline carried straight up, have open sides (parking garages), or are too thin,
    /// and for those of asset packs, whose walls may be open anywhere.
    /// </summary>
    internal static Vector2[] ResolveSolid(BuildingSummary buildingData, float margin, out float height)
    {
        int floors = Mathf.Max(1, buildingData.floors ?? 1);
        height = floors * BuildingMeshUtils.GetFloorHeight(buildingData);
        if (!BuildingMeshBuilder.IsApplicableModelType(GetModelType(buildingData)) || buildingData.polygonArray == null || buildingData.polygonArray.Length < 3
            || (GetBuildingShape(buildingData) == Constants.SHAPE_FULL && floors > 1)) return null;
        string prefix = BuildingMeshUtils.ResolveModelNaming(buildingData).Prefix;
        if (AssetPackStore.HasUnit(ModelWeights.BUILDING_ROOT + prefix)) return null;
        int suffix = ModularBodyBuilder.ResolveBuildingVariant(prefix, BuildingMeshUtils.ResolveModelId(prefix, buildingData.visual_variant));
        if (BuildingMeshUtils.GetPartNoPosition(prefix, "interior-floor", suffix, true) != null) return null;
        Vector2[] walls = ResolveBodyOutline(buildingData, BuildingMeshUtils.GetFootprint(buildingData));
        if (walls == null || walls.Length < 3) return null;
        Vector2[] solid = BuildingMeshUtils.OffsetPolygonOutward(walls, -(ModularBodyBuilder.WallRecess(prefix, suffix, walls.Length) + margin));
        if (PolygonUtils.SignedArea(solid) <= 0f) return null;
        foreach (Vector2 p in solid)
            if (!PolygonUtils.Contains(walls, p)) return null;
        return solid;
    }

    // 搭乗橋の採否も含め、建物が未描画のときも描画時と同じ外付け部品で壁の位置を求める。
    internal static Vector2[] ResolveWalls(BuildingSummary buildingData, Vector2[] footprint, string prefix, int modelType)
    {
        var layout = CreateLayout(footprint, Mathf.Max(1, buildingData.floors ?? 1), prefix,
            BuildingMeshUtils.GetFloorHeight(buildingData), buildingData.visual_variant, modelType, GetBuildingShape(buildingData));
        Vector2[] body = layout?.Body ?? footprint;
        layout?.Release();
        if (prefix != OpenSpaceLayout.ResortHotelPrefix) return body;
        BuildingMeshUtils.ResolveParcelContext(buildingData, out _, out Vector3 center);
        return OpenSpaceLayout.Hotel(body, BuildingMeshUtils.ResolveModelId(prefix, buildingData.visual_variant), center).Outline;
    }

    /// <summary>
    /// Fit exterior stairs/entrance inside the footprint, setting the body outline back to make room. Null if the building has neither.
    /// SHAPE_FULL draws only the top floor, so omit exterior stairs; allow entrances only for single-floor buildings with ground-level walls.
    /// </summary>
    private static ExteriorStairBuilder.Layout CreateLayout(
        Vector2[] footprint, int floors, string prefix, float floorHeight, float visual_variant, int modelType, int buildingShape)
    {
        if (modelType == Constants.MODEL_MODULAR_GROUND) return null;
        int partSuffix = ModularBodyBuilder.ResolveBuildingVariant(prefix, BuildingMeshUtils.ResolveModelId(prefix, visual_variant));
        Bounds? entrance = null;
        if ((buildingShape != Constants.SHAPE_FULL || floors == 1)
            && BuildingMeshBuilder.TryGetEntranceBounds(prefix, partSuffix, out Bounds entranceBounds))
            entrance = entranceBounds;
        return ExteriorStairBuilder.Create(footprint, prefix, partSuffix, floorHeight, buildingShape != Constants.SHAPE_FULL, entrance);
    }

    /// <summary>
    /// Generate a modular mesh with explicit building_shape.
    /// Used for previews etc. that override master data.
    /// </summary>
    public static BuildingMeshResult GenerateWithBuildingShape(
        Vector2[] footprint,
        int floors,
        string prefix,
        float floorHeight,
        float visual_variant,
        float visual_variant2,
        int buildingShape)
    {
        int modelType = Constants.MODEL_MODULAR_FLAT;
        // Previews have no world placement, so omit foundations requiring terrain sampling.
        return GenerateInternal(footprint, floors, prefix, floorHeight, visual_variant, visual_variant2, modelType, buildingShape, null, Vector3.zero, generateFoundation: false);
    }

    private static BuildingMeshResult GenerateInternal(
        Vector2[] footprint,
        int floors,
        string prefix,
        float floorHeight,
        float visual_variant,
        float visual_variant2,
        int modelType,
        int buildingShape,
        Vector2[] fenceFootprint,
        Vector3 centerPointWorld,
        bool isDynamic = false,
        bool generateFoundation = true,
        Material floorMaterial = null,
        Vector2[] fillFringe = null,
        BuildingMeshResult lot = null,
        int builtFloors = int.MaxValue,
        bool siteDecorations = true,
        BuildingSummary siteOwner = null)
    {
        bool complete = builtFloors >= floors;
        bool isGroundModel = modelType == Constants.MODEL_MODULAR_GROUND;

        // Fit exterior stairs/entrance inside the original footprint; use the setback body outline for walls, roof, floors, foundation, and rooftop props.
        if (prefix == OpenSpaceLayout.AirportPrefix)
            footprint = TerminalOutline(siteOwner, footprint, fenceFootprint);
        Vector2[] occupiedFootprint = footprint;
        var layout = CreateLayout(footprint, floors, prefix, floorHeight, visual_variant, modelType, buildingShape);
        if (layout != null) footprint = layout.Body;
        var hotel = prefix == OpenSpaceLayout.ResortHotelPrefix
            ? OpenSpaceLayout.Hotel(footprint, BuildingMeshUtils.ResolveModelId(prefix, visual_variant), centerPointWorld) : null;
        if (hotel != null) footprint = hotel.Outline;

        // 台形では玄関のために壁を後退させると辺の中点も動く。玄関の採否と位置を確定してから通路を引く。
        if (siteDecorations && siteOwner != null && !isGroundModel && fenceFootprint != null)
        {
            lot = OpenSpaceBuildingMeshBuilder.BuildLot(siteOwner, prefix, centerPointWorld, floorMaterial, layout);
            if (lot != null)
            {
                fenceFootprint = null;
                floorMaterial = null;
            }
        }

        // 1. Generate walls, ground, fences, and scatter parts.
        var bodyData = ModularBodyBuilder.GenerateBody(
            footprint, floors, prefix, floorHeight, visual_variant, buildingShape,
            modelType, fenceFootprint, centerPointWorld, isDynamic, floorMaterial, layout,
            occupiedFootprint, visual_variant2, fillFringe, builtFloors, siteDecorations, hotel);

        var combineInstances = bodyData.CombineInstances;
        var allMaterials = bodyData.Materials;
        var temporaryMeshes = bodyData.TemporaryMeshes;
        layout?.Append(floors, Mathf.Min(floors, builtFloors), floorHeight, combineInstances, allMaterials, temporaryMeshes);
        int resolvedSuffix = bodyData.ResolvedSuffix;
        // Place roofs on the floor-height grid. Do not raise them for parapets/lights in top parts.
        float buildingHeight = bodyData.BuildingHeight > 0f ? bodyData.BuildingHeight : floors * floorHeight;

        // Foundation (concrete): extrude the footprint in Y to fill downhill gaps
        // that make buildings look suspended. Only for supported model_type values (IsApplicableModelType).
        // Previews (generateFoundation=false) lack world placement/terrain sampling and omit foundations.
        if (generateFoundation && BuildingMeshBuilder.IsApplicableModelType(modelType)
            && footprint != null && footprint.Length >= 3)
        {
            Mesh foundationMesh = BuildingMeshBuilder.GenerateFoundationMesh(footprint, centerPointWorld);
            if (foundationMesh != null)
            {
                combineInstances.Add(new CombineInstance
                {
                    mesh = foundationMesh,
                    subMeshIndex = 0,
                    transform = Matrix4x4.identity
                });
                allMaterials.Add(BuildingMeshBuilder.GetCommonConcreteMaterial());
                temporaryMeshes.Add(foundationMesh);
            }
        }

        UnityLog.If(LocalConstants.UNITY_LOG_BUILDING, $"[MBMB-DEBUG] bodyData.IsValid={bodyData.IsValid}, combineInstances.Count={combineInstances?.Count}, allMaterials.Count={allMaterials?.Count}, resolvedSuffix={resolvedSuffix}");

        if (!isGroundModel)
        {
            bool slabRoof = modelType == Constants.MODEL_MODULAR_FLAT;
            bool hasInteriorFloors = buildingShape != Constants.SHAPE_FULL && InteriorFloorBuilder.Append(
                footprint, Mathf.Min(floors, builtFloors), floorHeight, prefix, resolvedSuffix, slabRoof && complete,
                combineInstances, allMaterials, temporaryMeshes);
            // 2. Generate roof (select builder by model_type). A part-built body has none.
            BuildingMeshResult roofResult = null;
            var placement = default(FlatRoofBuilder.PropPlacement);
            if (complete) using (roofMarker.Auto())
            {
                placement = new FlatRoofBuilder.PropPlacement(
                    BuildingMeshUtils.GetPartNoPosition(prefix, "roofprop", resolvedSuffix, true), buildingHeight);
                switch (modelType)
                {
                    case Constants.MODEL_MODULAR_HOUSE:
                        // Walls/corners/ground match FLAT. Only the roof becomes a residential hip roof, using the same ceil material as FLAT.
                        roofResult = HouseRoofBuilder.GenerateRoof(
                            footprint, buildingHeight, floorHeight, prefix, resolvedSuffix,
                            allMaterials.Count > 0 ? allMaterials.ToArray() : null);
                        break;
                    case Constants.MODEL_MODULAR_GABLE:
                        // Walls/corners/ground match FLAT. Only the roof becomes a gable roof, using the same ceil material as FLAT.
                        roofResult = GableRoofBuilder.GenerateRoof(
                            footprint, buildingHeight, floorHeight, prefix, resolvedSuffix,
                            allMaterials.Count > 0 ? allMaterials.ToArray() : null);
                        break;
                    case Constants.MODEL_MODULAR_SHED:
                        // Walls/corners/ground match FLAT. Only the roof becomes a shed roof (corrugated metal).
                        roofResult = ShedRoofBuilder.GenerateRoof(
                            footprint, buildingHeight, floorHeight, prefix, resolvedSuffix,
                            allMaterials.Count > 0 ? allMaterials.ToArray() : null);
                        break;
                    case Constants.MODEL_MODULAR_FLAT:
                    default:
                        if (!hasInteriorFloors)
                            roofResult = FlatRoofBuilder.GenerateRoof(
                                footprint, buildingHeight, prefix, resolvedSuffix,
                                allMaterials.Count > 0 ? allMaterials.ToArray() : null, floors, ref placement);
                        break;
                }
            }

            if (roofResult?.Mesh != null)
            {
                AppendMeshInstances(roofResult.Mesh, roofResult.Materials, combineInstances, allMaterials);
                temporaryMeshes.Add(roofResult.Mesh);
                UnityLog.If(LocalConstants.UNITY_LOG_BUILDING, $"[MBMB-DEBUG] Roof appended. combineInstances.Count={combineInstances.Count}");
            }
            else if (complete && !(hasInteriorFloors && slabRoof))
            {
                Debug.LogWarning($"[MBMB-DEBUG] Roof is null or mesh is null. roofResult={(roofResult == null ? "null" : "not null")}");
            }

            // 3. Rooftop props.
            if (complete && hotel != null)
                HotelRoof(placement, hotel, combineInstances, allMaterials, temporaryMeshes);
            else if (complete && prefix == "a1103")
                GymRoof(placement, footprint, combineInstances, allMaterials, temporaryMeshes);
            else if (complete)
            {
                BuildingMeshBuilder.GenerateRoofprop(placement, visual_variant2, footprint,
                    combineInstances, allMaterials, temporaryMeshes);
            }

            UnityLog.If(LocalConstants.UNITY_LOG_BUILDING, $"[MBMB-DEBUG] After roofprop. combineInstances.Count={combineInstances.Count}");

            // 4. Entrance (omit if rejected because it cannot fit inside the original footprint).
            if (layout?.Entrance != null && !OmitEntrance)
            {
                BuildingMeshBuilder.GenerateEntrance(
                    prefix, resolvedSuffix, footprint,
                    combineInstances, allMaterials, temporaryMeshes);
            }
        }

        // The parking lot's mesh (OpenSpaceBuildingMeshBuilder.BuildLot) joins the body and is released with the other temporaries.
        if (lot?.Mesh != null)
        {
            // Its submeshes are merged by material, so each one's vertices lie scattered among the others'; repack them so that
            // recombining by submesh does not copy the vertices in between.
            Mesh packed = BuildingMeshUtils.CompactSubMeshVertices(lot.Mesh);
            AppendMeshInstances(packed, lot.Materials, combineInstances, allMaterials);
            temporaryMeshes.Add(lot.Mesh);
            if (packed != lot.Mesh) temporaryMeshes.Add(packed);
        }

        // Props handed to GPU instancing count as drawn content, so an empty body does not get the fallback shape.
        if (combineInstances.Count == 0 && !BuildingExteriorRenderer.HasCapturedWork
            && !(InstancedPartRenderer.Sink?.Count > 0))
        {
            Debug.LogWarning($"[MBMB] パーツが0件 → 白い箱フォールバック");
            foreach (Mesh temp in temporaryMeshes)
            {
                Object.Destroy(temp);
            }
            if (isGroundModel && fenceFootprint != null && fenceFootprint.Length >= 3)
            {
                return BuildingMeshBuilder.GenerateSimpleBuilding(fenceFootprint, 1, floorHeight);
            }
            return BuildingMeshBuilder.GenerateSimpleBuilding(footprint, floors, floorHeight);
        }

        UnityLog.If(LocalConstants.UNITY_LOG_BUILDING, $"[MBMB] 結合: {combineInstances.Count}インスタンス, {allMaterials.Count}マテリアル");

        // 4. Combine meshes.
        Mesh finalMesh = new Mesh();
        finalMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        // A ground-only building whose only content is deferred (ground panel) has nothing to combine now.
        using (combineMarker.Auto())
            if (combineInstances.Count > 0) finalMesh.CombineMeshes(combineInstances.ToArray(), false, true);
        using (normalsMarker.Auto())
        {
            BuildingMeshUtils.UpdateNormals(finalMesh, allMaterials);
            finalMesh.RecalculateBounds();
        }

        using (destroyTemporaryMarker.Auto())
        {
            foreach (Mesh temp in temporaryMeshes)
            {
                Object.Destroy(temp);
            }
        }

        // 5. Generate collider.
        Vector2[] colliderFootprint = isGroundModel && fenceFootprint != null && fenceFootprint.Length >= 3
            ? fenceFootprint : occupiedFootprint;
        float colliderHeight = isGroundModel ? floorHeight : buildingHeight;
        Mesh colliderMesh = BuildingMeshBuilder.GenerateColliderMesh(colliderFootprint, colliderHeight);
        // The lot is part of the building to click on.
        if (colliderMesh == null) colliderMesh = lot?.ColliderMesh;
        else if (lot?.ColliderMesh != null)
        {
            var whole = CombineColliders(colliderMesh, lot.ColliderMesh);
            Object.Destroy(colliderMesh);
            Object.Destroy(lot.ColliderMesh);
            colliderMesh = whole;
        }

        var result = new BuildingMeshResult(finalMesh, allMaterials.ToArray(), colliderMesh);
        return BuildingMeshBuilder.MergeSubMeshes(result);
    }

    internal static Mesh CombineColliders(Mesh body, Mesh lot)
    {
        var whole = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        whole.CombineMeshes(new[]
        {
            new CombineInstance { mesh = body, transform = Matrix4x4.identity },
            new CombineInstance { mesh = lot, transform = Matrix4x4.identity },
        }, true, true);
        whole.RecalculateBounds();
        return whole;
    }

    internal static int GetModelType(BuildingSummary buildingData)
    {
        if (MasterDataStore.Instance != null && MasterDataStore.Instance.IsInitialized)
        {
            var agentMaster = MasterDataStore.Instance.GetAgentMaster(buildingData.variant);
            if (agentMaster?.model_type != null)
            {
                return agentMaster.model_type.Value;
            }
        }
        return Constants.MODEL_MODULAR_FLAT;
    }

    private static int GetBuildingShape(BuildingSummary buildingData)
    {
        if (MasterDataStore.Instance != null && MasterDataStore.Instance.IsInitialized)
        {
            var agentMaster = MasterDataStore.Instance.GetAgentMaster(buildingData.variant);
            if (agentMaster?.building_shape != null)
            {
                return agentMaster.building_shape.Value;
            }
        }
        return Constants.SHAPE_OFFICE;
    }

    /// <summary>
    /// Utility adding existing meshes to the CombineInstance list.
    /// </summary>
    private static void AppendMeshInstances(Mesh source, Material[] sourceMaterials, List<CombineInstance> combineInstances, List<Material> materials)
    {
        if (source == null || source.subMeshCount == 0)
        {
            return;
        }

        for (int subIndex = 0; subIndex < source.subMeshCount; subIndex++)
        {
            combineInstances.Add(new CombineInstance
            {
                mesh = source,
                subMeshIndex = subIndex,
                transform = Matrix4x4.identity
            });

            Material material = null;
            if (sourceMaterials != null && subIndex < sourceMaterials.Length)
            {
                material = sourceMaterials[subIndex];
            }
            materials.Add(material);
        }
    }
}
