using UnityEngine;
using System.Collections.Generic;
using GeneratedModels;

/// <summary>
/// Mashup building (MODEL_MASHUP) mesh generator.
/// Assemble facilities with multiple wings, such as schools (classroom/gym),
/// using a placement plan (BuildingSummary.sub_buildings) dividing parcels into square cells (MASHUP_CELL_SIZE).
/// Wings are authored smaller than the cells they occupy; the remainder is the gap between wings.
/// The backend resolves cell division and wing allocation; Unity receives only each sub-building's
/// position (relative to center_point), rotation, and floor count (no cell-division logic).
///
/// Assemble each sub-building by stacking base / mid / top parts from the bottom:
/// - mashup-{model_prefix}-base-prebuilt … first floor.
/// - mashup-{model_prefix}-mid-prebuilt  … one repeated floor (count varies with floors).
/// - mashup-{model_prefix}-top-prebuilt  … top; may represent the complete building.
/// Wings marked loose in the sub-building master are drawn off the placement grid (<see cref="ResolveDrawnPlacement"/>).
/// Render all parts at authored size without XYZ scaling; stacking Y follows cumulative authored heights
/// (unlike prebuilt, no mid floor-height Y scaling or floor-height grid).
/// height_per_floor determines only fallback white-box height for wings with no parts.
/// Unlike prebuilt, resolve parts from exterior model-number folders (independent scan per part).
/// No rooftop props or entrance.
///
/// As with prebuilt, rest at the building center's terrain elevation (excluded from IsApplicableModelType slope handling;
/// no concrete foundation). Since large parcels can span slopes, always adjust each sub-building Y
/// to terrain elevation at its own position (difference from center elevation).
///
/// Draw site decorations along the parcel: fences (fence-w / fence-c) opened at the front entry, gates and trails there, and ground panels (floor, only with master draw_floor=yes).
/// 小学校・大学の敷地には運動公園と共通の地面を敷き、棟を避けて校庭・通路・植栽を置く。
/// Extrude the parcel polygon to the maximum rendered height for the collider
/// (so clicking anywhere in the parcel selects the building).
///
/// For Far, <see cref="FarBuildingMeshBuilder"/> places wing-specific distant models in the same layout, stretched to <see cref="WingHeight"/>.
/// </summary>
public class MashupBuildingMeshBuilder : IBuildingMeshGenerator
{
    private const float LOOSE_TURN_DEG = 20f;  // Largest free turn of a loose wing either way, on top of the turns that keep its cells.
    private const float LOOSE_SHIFT = 1f;      // Largest shift (m) of a loose wing along each axis.

    /// <summary>
    /// Generate a mashup building mesh from BuildingSummary.
    /// When isDynamic is true, fences and ground panels follow terrain.
    /// </summary>
    public BuildingMeshResult Generate(BuildingSummary buildingData, bool isDynamic = false)
    {
        if (buildingData == null)
        {
            Debug.LogError("MashupBuildingMeshBuilder: buildingData が null です。");
            return null;
        }

        BuildingMeshUtils.InitializeCache();

        float floorHeight = BuildingMeshUtils.GetFloorHeight(buildingData);
        string glbPrefix = BuildingMeshUtils.GetGlbPrefix1(buildingData);
        int variantNumber = BuildingMeshUtils.ResolveModelId(glbPrefix, buildingData.visual_variant);

        List<CombineInstance> combineInstances = new List<CombineInstance>();
        List<Material> materials = new List<Material>();
        List<Mesh> temporaryMeshes = new List<Mesh>();

        Vector2[] sitePolygon = BuildingMeshUtils.ResolveParcelContext(
            buildingData, out ParcelSummary parcel, out Vector3 centerPointWorld);

        // --- Stack sub-buildings ---
        // maxTopY is the highest rendered sub-building top (local Y), used for collider height.
        float maxTopY = 0f;
        if (buildingData.sub_buildings != null)
        {
            foreach (SubBuildingPlacement placement in buildingData.sub_buildings)
            {
                if (!IsValidPlacement(placement, buildingData))
                {
                    continue;
                }
                float topY = GenerateSubBuilding(
                    placement, buildingData.agent_id, glbPrefix, variantNumber, floorHeight, centerPointWorld,
                    combineInstances, materials, temporaryMeshes);
                maxTopY = Mathf.Max(maxTopY, topY);
            }
        }

        Vector2[] footprint = (buildingData.polygonArray != null && buildingData.polygonArray.Length >= 3)
            ? BuildingMeshUtils.GetFootprint(buildingData)
            : null;
        if (footprint != null && (buildingData.variant is Constants.VARIANT_ELEMENRATY_SCHOOL or 201))
        {
            var campus = OpenSpaceBuildingMeshBuilder.BuildCampus(buildingData, centerPointWorld, out sitePolygon);
            // クリック判定には全棟を含む敷地の押し出しを使う。地面と植栽は街の表示では別に描く。
            if (campus.ColliderMesh != null) temporaryMeshes.Add(campus.ColliderMesh);
            temporaryMeshes.Add(campus.Mesh);
            if (campus.Mesh.vertexCount > 0)
                BuildingMeshUtils.AddSubMeshInstances(campus.Mesh, Matrix4x4.identity, campus.Materials,
                    combineInstances, materials, temporaryMeshes);
        }
        else
        {
            Vector2[] flatGround = SiteGrading.Flat(buildingData, parcel, sitePolygon, centerPointWorld);
            Vector2[] fenceFootprint = flatGround ?? sitePolygon;
            sitePolygon = fenceFootprint is { Length: >= 3 } ? fenceFootprint : footprint;
            Material floorMaterial = BuildingMeshUtils.ResolveFloorMaterialFromMaster(buildingData, glbPrefix);
            ModularBodyBuilder.GenerateSiteDecorations(
                glbPrefix, 0,
                fenceFootprint, null, sitePolygon,
                floorMaterial,
                centerPointWorld, deformToTerrain: isDynamic && flatGround == null,
                combineInstances, materials, temporaryMeshes, frontFootprint: footprint);
        }

        if (combineInstances.Count == 0 && !BuildingExteriorRenderer.HasCapturedWork)
        {
            // If no sub-buildings are registered and no decoration parts exist, show only a white footprint box to indicate presence.
            CleanupMeshes(temporaryMeshes);
            return GenerateFallbackBox(buildingData);
        }

        Mesh finalMesh = new Mesh();
        finalMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        if (combineInstances.Count > 0) finalMesh.CombineMeshes(combineInstances.ToArray(), false, true);
        finalMesh.RecalculateBounds();
        finalMesh.RecalculateNormals();

        CleanupMeshes(temporaryMeshes);

        // Extrude the whole parcel (or footprint if unavailable) to maximum rendered height for the collider.
        Vector2[] colliderFootprint = sitePolygon;
        float colliderHeight = Mathf.Max(maxTopY, floorHeight);
        Mesh colliderMesh = (colliderFootprint != null && colliderFootprint.Length >= 3)
            ? BuildingMeshBuilder.GenerateColliderMesh(colliderFootprint, colliderHeight)
            : null;

        // Submeshes grow with cell count × part count; merge identical materials to limit draw calls.
        return BuildingMeshBuilder.MergeSubMeshes(new BuildingMeshResult(finalMesh, materials.ToArray(), colliderMesh));
    }

    /// <summary>
    /// What stands of a part-built mashup at a share (0-1) of the work: the first share of its wings, in the plan's order, without the
    /// site decorations (the construction site draws its own ground). cells receives the cells each standing wing occupies (CCW).
    /// </summary>
    /// <returns>Highest standing wing top (local Y), 0 when none stands.</returns>
    public static float AppendStanding(BuildingSummary buildingData, float share, Vector3 centerPointWorld,
        List<CombineInstance> combineInstances, List<Material> materials, List<Mesh> temporaryMeshes, List<Vector2[]> cells)
    {
        if (buildingData.sub_buildings == null) return 0f;
        float floorHeight = BuildingMeshUtils.GetFloorHeight(buildingData);
        string glbPrefix = BuildingMeshUtils.GetGlbPrefix1(buildingData);
        int variantNumber = BuildingMeshUtils.ResolveModelId(glbPrefix, buildingData.visual_variant);
        float maxTopY = 0f;
        foreach (SubBuildingPlacement placement in StandingWings(buildingData, share))
        {
            maxTopY = Mathf.Max(maxTopY, GenerateSubBuilding(
                placement, buildingData.agent_id, glbPrefix, variantNumber, floorHeight, centerPointWorld,
                combineInstances, materials, temporaryMeshes));
            MasterDataStore.SubBuildingMasterItem master = MasterDataStore.Instance?.GetSubBuildingMaster(placement.subbuilding_id);
            float halfWidth = (master?.width ?? 1f) * Constants.MASHUP_CELL_SIZE * 0.5f;
            float halfDepth = (master?.height ?? 1f) * Constants.MASHUP_CELL_SIZE * 0.5f;
            ResolveDrawnPlacement(placement, buildingData.agent_id, out Vector2 offset, out float rotationDeg);
            Quaternion rotation = Quaternion.Euler(0f, -rotationDeg + 180f, 0f);
            var cell = new Vector2[4];
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = rotation * new Vector3(i == 0 || i == 3 ? -halfWidth : halfWidth, 0f, i < 2 ? -halfDepth : halfDepth);
                cell[i] = offset + new Vector2(corner.x, corner.z);
            }
            cells.Add(cell);
        }
        return maxTopY;
    }

    /// <summary>割当セルには棟間の余白も含まれる。通路は通常モデルの地上階の実寸を基準にし、接写でも位置を保つ。</summary>
    internal static List<Vector2[]> CampusWings(BuildingSummary data)
    {
        var wings = new List<Vector2[]>();
        if (data.sub_buildings == null) return wings;
        string prefix = BuildingMeshUtils.GetGlbPrefix1(data);
        int modelId = BuildingMeshUtils.ResolveModelId(prefix, data.visual_variant);
        foreach (var placement in data.sub_buildings)
        {
            if (!IsValidPlacement(placement, data)) continue;
            Bounds bounds = new Bounds(Vector3.zero, Vector3.one * Constants.MASHUP_CELL_SIZE);
            foreach (string level in new[] { "base", "mid", "top" })
            {
                string part = $"mashup-{placement.model_prefix}-{level}-prebuilt";
                int number = BuildingMeshUtils.FindPartSuffix(prefix, part, modelId);
                if (number < 0) continue;
                var model = InstancedPartRenderer.GetModel(BuildingMeshUtils.PartPath(prefix, part, number));
                if (model?.render == null) continue;
                bounds = model.layout;
                break;
            }
            ResolveDrawnPlacement(placement, data.agent_id, out Vector2 offset, out float angle);
            var rotation = Quaternion.Euler(0, 180f - angle, 0);
            Vector2 At(float x, float z)
            {
                Vector3 p = rotation * new Vector3(x, 0, z);
                return offset + new Vector2(p.x, p.z);
            }
            Vector3 a = bounds.min, b = bounds.max;
            wings.Add(new[] { At(b.x, b.z), At(a.x, b.z), At(a.x, a.z), At(b.x, a.z) });
        }
        return wings;
    }

    internal static List<SubBuildingPlacement> StandingWings(BuildingSummary buildingData, float share)
    {
        var wings = buildingData.sub_buildings.FindAll(placement => IsValidPlacement(placement, buildingData));
        return wings.GetRange(0, ConstructionSiteStage.StandingCount(share, wings.Count));
    }

    /// <summary>Wings <see cref="AppendStanding"/> stands one by one.</summary>
    public static int WingCount(BuildingSummary buildingData)
    {
        return buildingData.sub_buildings?.FindAll(placement => IsValidPlacement(placement, buildingData)).Count ?? 0;
    }

    private static bool IsValidPlacement(SubBuildingPlacement placement, BuildingSummary buildingData)
    {
        if (placement != null && placement.position != null && placement.position.Length >= 2
            && !string.IsNullOrEmpty(placement.model_prefix))
        {
            return true;
        }
        UnityLog.If(LocalConstants.UNITY_LOG_BUILDING,
            $"[Mashup] agent_id={buildingData.agent_id} の sub_buildings に不正なエントリがあるためスキップします。");
        return false;
    }

    /// <summary>
    /// Where a wing is drawn (position relative to center_point, rotation in the placement's convention).
    /// Wings marked loose in the sub-building master (heaps, parked machines) do not line up on the placement grid: each takes one
    /// of the turns that map its cells onto themselves (quarter turns for square wings, half turns otherwise), a free turn up to
    /// LOOSE_TURN_DEG, and a shift up to LOOSE_SHIFT. The amounts are fixed by the building and the wing's planned position, so
    /// regeneration, LOD changes, and edits to other wings redraw it the same. Other wings keep the planned placement.
    /// </summary>
    public static void ResolveDrawnPlacement(SubBuildingPlacement placement, int agentId, out Vector2 position, out float rotation)
    {
        position = new Vector2(placement.position[0], placement.position[1]);
        rotation = placement.rotation;
        MasterDataStore.SubBuildingMasterItem master = MasterDataStore.Instance != null
            ? MasterDataStore.Instance.GetSubBuildingMaster(placement.subbuilding_id)
            : null;
        if (master == null || !master.loose) return;

        int x = Mathf.RoundToInt(position.x * 2f), z = Mathf.RoundToInt(position.y * 2f);
        float step = Mathf.Approximately(master.width ?? 1f, master.height ?? 1f) ? 90f : 180f;
        rotation += Mathf.Floor(CollapsedBuildingMeshBuilder.Hash01(agentId, x, z, 30) * (360f / step)) * step
            + (CollapsedBuildingMeshBuilder.Hash01(agentId, x, z, 31) * 2f - 1f) * LOOSE_TURN_DEG;
        position += new Vector2(
            CollapsedBuildingMeshBuilder.Hash01(agentId, x, z, 32) * 2f - 1f,
            CollapsedBuildingMeshBuilder.Hash01(agentId, x, z, 33) * 2f - 1f) * LOOSE_SHIFT;
    }

    /// <summary>
    /// A wing's parts from the bottom, one entry per level: base (first floor), mid (each remaining floor), top.
    /// Only existing parts take a level, so top alone may represent the complete wing. Empty when the wing has no parts.
    /// </summary>
    private static List<GameObject> WingLevels(SubBuildingPlacement placement, string glbPrefix, int variantNumber)
    {
        // Resolve each part by independently scanning model-number folders (no common fallback).
        GameObject baseModule = BuildingMeshUtils.GetPartBySuffixScan(glbPrefix, $"mashup-{placement.model_prefix}-base-prebuilt", variantNumber);
        GameObject middleModule = BuildingMeshUtils.GetPartBySuffixScan(glbPrefix, $"mashup-{placement.model_prefix}-mid-prebuilt", variantNumber);
        GameObject topModule = BuildingMeshUtils.GetPartBySuffixScan(glbPrefix, $"mashup-{placement.model_prefix}-top-prebuilt", variantNumber);

        var levels = new List<GameObject>();
        if (baseModule != null) levels.Add(baseModule);
        if (middleModule != null)
        {
            int midCount = Mathf.Max(0, Mathf.Max(1, placement.floors) - (baseModule != null ? 1 : 0) - (topModule != null ? 1 : 0));
            for (int i = 0; i < midCount; i++) levels.Add(middleModule);
        }
        if (topModule != null) levels.Add(topModule);
        return levels;
    }

    /// <summary>Height of the white box drawn for a wing without parts: floors × the wing's height_per_floor (the building's floor height if unset).</summary>
    private static float WingBoxHeight(SubBuildingPlacement placement, float floorHeight)
    {
        float subFloorHeight = placement.height_per_floor is float h && h > 0f ? h : floorHeight;
        return Mathf.Max(1, placement.floors) * subFloorHeight;
    }

    /// <summary>
    /// Height a wing is drawn to above its ground: its levels stacked at authored size, or the white box height without parts.
    /// The distant model of the wing stretches to it (<see cref="FarBuildingMeshBuilder"/>).
    /// </summary>
    public static float WingHeight(SubBuildingPlacement placement, string glbPrefix, int variantNumber, float floorHeight)
    {
        List<GameObject> levels = WingLevels(placement, glbPrefix, variantNumber);
        if (levels.Count == 0) return WingBoxHeight(placement, floorHeight);
        float height = 0f;
        foreach (GameObject level in levels) height += BuildingMeshUtils.StackedHeightByOrigin(level);
        return height;
    }

    /// <summary>
    /// Stack one sub-building and add it to the CombineInstance list.
    /// </summary>
    /// <returns>Local Y of this wing's top (for collider height).</returns>
    private static float GenerateSubBuilding(
        SubBuildingPlacement placement, int agentId, string glbPrefix, int variantNumber, float floorHeight,
        Vector3 centerPointWorld,
        List<CombineInstance> combineInstances, List<Material> materials, List<Mesh> temporaryMeshes)
    {
        List<GameObject> levels = WingLevels(placement, glbPrefix, variantNumber);
        ResolveDrawnPlacement(placement, agentId, out Vector2 xzOffset, out float rotationDeg);

        // Apply rotation using the wall/entrance convention (model X axis along the edge).
        // This aligns model X (width in Blender) with the master width cell-allocation direction
        // (road-facing edge), placing the front corresponding to the wall exterior toward the road.
        Quaternion rotation = Quaternion.Euler(0, -rotationDeg + 180f, 0);

        // Use each wing's placement terrain elevation as its Y reference so it neither floats nor sinks
        // across sloped parcels (subtract center elevation because the building GameObject sits there).
        float terrainY = Utils.GetGroundHeight(
            new Vector3(centerPointWorld.x + xzOffset.x, 1000f, centerPointWorld.z + xzOffset.y));
        float baseY = terrainY - centerPointWorld.y;

        if (levels.Count == 0)
        {
            Debug.LogWarning(
                $"MashupBuildingMeshBuilder: サブ建物のプレハブが見つかりませんでした " +
                $"(prefix={glbPrefix}, model_prefix={placement.model_prefix})。1セル分の白い箱で代替します。");
            float boxHeight = WingBoxHeight(placement, floorHeight);
            AddFallbackCellBox(xzOffset, rotation, baseY, boxHeight, combineInstances, materials, temporaryMeshes);
            return baseY + boxHeight;
        }

        // Stack all parts at actual size (fitHeight=null), with Y determined by cumulative authored height
        // (each actual-size top becomes the next bottom, avoiding gaps or burial).
        float stackY = baseY;
        foreach (GameObject level in levels)
        {
            stackY += BuildingMeshUtils.AddStackedModule(level, stackY, null,
                combineInstances, materials, temporaryMeshes,
                xzOffset: xzOffset, rotation: rotation, alignByOrigin: true);
        }
        return stackY;
    }

    /// <summary>
    /// Replace a sub-building with no parts by a one-cell (MASHUP_CELL_SIZE square)
    /// white box at its placement. Add null material; EnsureMaterials supplies the default.
    /// </summary>
    private static void AddFallbackCellBox(
        Vector2 xzOffset, Quaternion rotation, float baseY, float height,
        List<CombineInstance> combineInstances, List<Material> materials, List<Mesh> temporaryMeshes)
    {
        float half = Constants.MASHUP_CELL_SIZE * 0.5f;
        Vector2[] localCorners =
        {
            new Vector2(-half, -half),
            new Vector2(half, -half),
            new Vector2(half, half),
            new Vector2(-half, half),
        };

        // Transform the cell rectangle into building-local space in AddStackedModule order (rotate → translate).
        Vector2[] rect = new Vector2[localCorners.Length];
        for (int i = 0; i < localCorners.Length; i++)
        {
            Vector3 rotated = rotation * new Vector3(localCorners[i].x, 0f, localCorners[i].y);
            rect[i] = new Vector2(rotated.x + xzOffset.x, rotated.z + xzOffset.y);
        }

        Mesh box = BuildingMeshBuilder.GenerateColliderMesh(rect, height);
        if (box == null)
        {
            return;
        }

        if (!Mathf.Approximately(baseY, 0f))
        {
            Vector3[] vertices = box.vertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i].y += baseY;
            }
            box.vertices = vertices;
        }
        box.RecalculateNormals();
        box.RecalculateBounds();

        combineInstances.Add(new CombineInstance
        {
            mesh = box,
            subMeshIndex = 0,
            transform = Matrix4x4.identity,
        });
        materials.Add(null);
        temporaryMeshes.Add(box);
    }

    /// <summary>
    /// White-box fallback when neither sub-buildings nor site decorations could be generated.
    /// </summary>
    private static BuildingMeshResult GenerateFallbackBox(BuildingSummary buildingData)
    {
        if (buildingData.polygonArray == null || buildingData.polygonArray.Length < 3)
        {
            Debug.LogWarning($"MashupBuildingMeshBuilder: polygon が不正なため空メッシュを返します (agent_id={buildingData.agent_id})。");
            return new BuildingMeshResult(new Mesh(), null);
        }

        Vector2[] footprint = BuildingMeshUtils.GetFootprint(buildingData);
        int floors = Mathf.Max(1, buildingData.floors ?? 1);
        float floorHeight = BuildingMeshUtils.GetFloorHeight(buildingData);
        return BuildingMeshBuilder.GenerateSimpleBuilding(footprint, floors, floorHeight);
    }

    private static void CleanupMeshes(List<Mesh> meshes)
    {
        foreach (var mesh in meshes)
        {
            if (mesh != null)
            {
                Object.Destroy(mesh);
            }
        }
    }
}
