using System;
using System.Collections;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Resolved world transform and metadata for placing an interior room.
/// Either attaches to an existing building floor (window facing the building's front edge)
/// or uses an isolated off-map stage when no building exists yet.
/// </summary>
public struct InteriorPlacementResult
{
    public bool IsIsolated;
    public int? BuildingId;
    public Vector3 RoomPosition;
    public Quaternion RoomRotation;
    public bool HasWindowAnchor;
    public Vector3 WindowAnchorPos;
    public Vector3 BuildingCenter;
    public float BuildingTopY;
    public float FrontExtent;
    public BuildingSummary Building;
}

/// <summary>
/// Computes unified world placement for any interior room.
/// Prefers embedded window markers (`interior_window_*` with `center`/`out` children) in prebuilt building models,
/// falling back to front-edge footprint placement (`footprint[0] -> footprint[1]` outward normal -> local +Z).
/// Slums and huts clamp to ground level so their logical floor counts never float the room in midair.
/// </summary>
public static class InteriorPlacement
{
    // Isolated stage away from terrain and AssetManagerRenderer (-20000 / -25000).
    public static readonly Vector3 IsolatedStageOrigin = new Vector3(0f, -15000f, 0f);
    private const string WindowMarkerPrefix = "interior_window_";

    public static IEnumerator Resolve(
        InteriorEnterRequest request,
        bool isolatedOnly,
        Vector3 referencePos,
        Quaternion referenceRot,
        Action<InteriorPlacementResult> onResolved)
    {
        int? buildingId = request.BuildingId;
        if (isolatedOnly)
        {
            onResolved?.Invoke(MakeIsolated());
            yield break;
        }

        if (!buildingId.HasValue || buildingId.Value <= 0)
        {
            onResolved?.Invoke(MakeFloatingOverlook(referencePos, referenceRot));
            yield break;
        }

        int id = buildingId.Value;
        BuildingSummary data = BuildingManager.Instance != null
            ? BuildingManager.Instance.GetBuildingSummary(id)
            : null;

        if (data == null)
        {
            yield return ApiClient.Get<BuildingSummary>(
                $"/buildings/{id}",
                fetched => data = fetched,
                err => Debug.LogWarning($"InteriorPlacement: failed to fetch building {id}: {err}"));
        }

        if (data == null || data.centerPointArray == null || data.centerPointArray.Length < 2)
        {
            onResolved?.Invoke(MakeFloatingOverlook(referencePos, referenceRot));
            yield break;
        }

        if (request.Household != null && (data.agent_id != id || data.polygonArray == null || data.polygonArray.Length < 3 ||
            (data.bd_type != Constants.BUILDING_HOUSE && data.bd_type != Constants.BUILDING_APARTMENT)))
        {
            onResolved?.Invoke(default);
            yield break;
        }

        float[] cp = data.centerPointArray;
        float baseY = ResolveBaseHeight(id, cp[0], cp[1]);
        Quaternion rotation = ResolveFrontRotation(data);

        int rawFloors = Mathf.Max(1, data.floors ?? 1);
        float floorHeight = BuildingMeshUtils.GetFloorHeight(data);
        var master = MasterDataStore.Instance?.GetAgentMaster(data.variant);
        bool groundOnly = master != null && (master.slum == true || master.model_type == Constants.MODEL_HUTS);
        int effectiveFloors = groundOnly ? 1 : rawFloors;

        int floorIndex = request.Household == null
            ? ResolveFloorIndex(request.Floor, effectiveFloors)
            : HouseholdRoomLayout.FloorIndex(request.Household.agent_id, data.bd_type.Value, effectiveFloors);
        float roomY = baseY + floorIndex * floorHeight;
        float topY = baseY + effectiveFloors * floorHeight;

        Vector3 center = new Vector3(cp[0], baseY, cp[1]);
        float frontExtent = ComputeFrontExtent(data, rotation);

        // 既成建物のマーカーは最上段を優先する。世帯は指定階の正面に窓を揃える。
        if (request.Household == null && TryResolveWindowMarker(data, master?.model_type, baseY, floorHeight, request.Kind,
                out Vector3 windowWorldPos, out Quaternion markerRotation, out float modelTopY))
        {
            onResolved?.Invoke(new InteriorPlacementResult
            {
                IsIsolated = false,
                BuildingId = id,
                RoomPosition = windowWorldPos,
                RoomRotation = markerRotation,
                HasWindowAnchor = true,
                WindowAnchorPos = windowWorldPos,
                BuildingCenter = center,
                BuildingTopY = Mathf.Max(topY, modelTopY),
                FrontExtent = frontExtent,
                Building = data,
            });
            yield break;
        }

        // Fallback when the building model has no embedded window marker: place the room's front window
        // flush with the footprint front extent on the requested floor.
        Vector3 fwd = rotation * Vector3.forward;
        float frontShift = Mathf.Max(0f, frontExtent - 3.15f);
        Vector3 roomPos = new Vector3(cp[0], roomY, cp[1]) + fwd * frontShift;
        if (request.Household != null)
        {
            Vector2[] footprint = BuildingMeshUtils.GetFootprint(data);
            int householdId = request.Household.agent_id;
            float half = HouseholdRoomLayout.Size(householdId, data, master).x * 0.5f;
            Vector2 along = (footprint[1] - footprint[0]).normalized;
            // 部屋の +X は footprint[0] を向く。指定階の正面の角に部屋の側壁を合わせて角部屋にし、
            // 部屋の幅の中央を窓の基準点にする。部屋の奥行きは共通の窓合わせで吸収する。
            Vector2 front = HouseholdRoomLayout.Side(householdId) > 0
                ? footprint[0] + along * half
                : footprint[1] - along * half;
            roomPos = new Vector3(cp[0] + front.x, roomY + HouseholdRoomLayout.WindowHeight, cp[1] + front.y);
        }
        onResolved?.Invoke(new InteriorPlacementResult
        {
            IsIsolated = false,
            BuildingId = id,
            RoomPosition = roomPos,
            RoomRotation = rotation,
            HasWindowAnchor = request.Household != null,
            WindowAnchorPos = request.Household != null ? roomPos : default,
            BuildingCenter = center,
            BuildingTopY = topY,
            FrontExtent = frontExtent,
            Building = data,
        });
    }

    /// <summary>
    /// Resolve an embedded `interior_window_*` marker from a prebuilt building's standard prefab parts,
    /// applying the same plan scale, prebuilt rotation, and stacking offset as <see cref="PreBuiltBuildingMeshBuilder"/>.
    /// </summary>
    private static bool TryResolveWindowMarker(
        BuildingSummary data,
        int? modelType,
        float baseY,
        float floorHeight,
        string kind,
        out Vector3 windowWorldPos,
        out Quaternion roomRotation,
        out float modelTopY)
    {
        windowWorldPos = default;
        roomRotation = Quaternion.identity;
        modelTopY = baseY;

        if (modelType != Constants.MODEL_PREBUILT) return false;
        Vector2[] footprint = BuildingMeshUtils.GetFootprint(data);
        if (footprint == null || footprint.Length < 3) return false;

        BuildingMeshUtils.InitializeCache();
        string prefix = BuildingMeshUtils.GetGlbPrefix1(data);
        // Always read the standard model so marker placement does not depend on camera LOD.
        int modelId = BuildingMeshUtils.ResolveModelId(prefix, data.visual_variant);
        GameObject Level(string part)
        {
            int suffix = BuildingMeshUtils.FindPartSuffix(prefix, part, modelId);
            return suffix < 0 ? null : ModelManager.Instance?.GetModel(BuildingMeshUtils.PartPath(prefix, part, suffix), true);
        }

        GameObject baseModel = Level("base-prebuilt");
        GameObject midModel = Level("mid-prebuilt");
        GameObject topModel = Level("top-prebuilt");
        if (baseModel == null && midModel == null && topModel == null) return false;

        int floors = Mathf.Max(1, data.floors ?? 1);
        float stackY = baseModel != null ? floorHeight : 0f;
        int midCount = midModel != null
            ? Mathf.Max(0, floors - (baseModel != null ? 1 : 0) - (topModel != null ? 1 : 0))
            : 0;
        float midTopStackY = stackY + Mathf.Max(0, midCount - 1) * floorHeight;
        float topStackY = stackY + midCount * floorHeight;

        if (topModel != null)
            modelTopY = Mathf.Max(modelTopY, baseY + topStackY + BuildingMeshUtils.StackedHeightByOrigin(topModel));
        else if (midModel != null && midCount > 0)
            modelTopY = Mathf.Max(modelTopY, baseY + topStackY);
        else if (baseModel != null)
            modelTopY = Mathf.Max(modelTopY, baseY + BuildingMeshUtils.StackedHeightByOrigin(baseModel));

        string preferredName = kind == "mayor_office"
            ? "interior_window_mayor"
            : (!string.IsNullOrEmpty(kind) ? WindowMarkerPrefix + kind : null);

        GameObject owner = null;
        Transform marker = null;
        float moduleStackY = 0f;
        float moduleScaleY = 1f;

        if (TryFindMarker(topModel, preferredName, out marker))
        {
            owner = topModel;
            moduleStackY = topStackY;
        }
        else if (midCount > 0 && TryFindMarker(midModel, preferredName, out marker))
        {
            owner = midModel;
            moduleStackY = midTopStackY;
            float rawHeight = BuildingMeshUtils.StackedHeightByOrigin(midModel);
            moduleScaleY = rawHeight > 0.01f ? floorHeight / rawHeight : 1f;
        }
        else if (TryFindMarker(baseModel, preferredName, out marker))
        {
            owner = baseModel;
            moduleStackY = 0f;
        }

        if (owner == null || marker == null) return false;

        Transform centerChild = null;
        Transform outChild = null;
        foreach (Transform child in marker)
        {
            string key = child.name.Split('.')[0];
            if (key == "center") centerChild = child;
            else if (key == "out") outChild = child;
        }

        Quaternion prebuiltRot = BuildingRoadAccess.PrebuiltRotation(footprint);
        Vector3 planScale = SiteGrading.PrebuiltScale(data, footprint);
        float[] cp = data.centerPointArray;

        Vector3 ToWorld(Transform node)
        {
            Vector3 local = owner.transform.InverseTransformPoint(node.position);
            local.x *= planScale.x;
            local.y *= moduleScaleY;
            local.z *= planScale.z;
            Vector3 rotated = prebuiltRot * local;
            return new Vector3(cp[0] + rotated.x, baseY + moduleStackY + rotated.y, cp[1] + rotated.z);
        }

        windowWorldPos = ToWorld(centerChild != null ? centerChild : marker);
        Vector3 outward = Vector3.zero;
        if (outChild != null)
        {
            outward = Vector3.ProjectOnPlane(ToWorld(outChild) - windowWorldPos, Vector3.up);
        }
        roomRotation = outward.sqrMagnitude > 1e-4f
            ? Quaternion.LookRotation(outward.normalized, Vector3.up)
            : ResolveFrontRotation(data);
        return true;
    }

    private static bool TryFindMarker(GameObject model, string preferredName, out Transform marker)
    {
        marker = null;
        if (model == null) return false;
        Transform fallback = null;
        foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
        {
            string baseName = t.name.Split('.')[0];
            if (!baseName.StartsWith(WindowMarkerPrefix, StringComparison.Ordinal)) continue;
            if (!string.IsNullOrEmpty(preferredName) && string.Equals(baseName, preferredName, StringComparison.Ordinal))
            {
                marker = t;
                return true;
            }
            if (fallback == null) fallback = t;
        }
        marker = fallback;
        return marker != null;
    }

    private static InteriorPlacementResult MakeIsolated()
    {
        return new InteriorPlacementResult
        {
            IsIsolated = true,
            BuildingId = null,
            RoomPosition = IsolatedStageOrigin,
            RoomRotation = Quaternion.identity,
            BuildingCenter = IsolatedStageOrigin,
            BuildingTopY = IsolatedStageOrigin.y + 4f,
            Building = null,
        };
    }

    /// <summary>
    /// Place a windowed interior in midair facing the initial session camera's scenery when no city hall exists yet.
    /// Exiting flies out the window and looks back at the room's aerial spot above the city.
    /// </summary>
    private static InteriorPlacementResult MakeFloatingOverlook(Vector3 camPos, Quaternion camRot)
    {
        Vector3 rawFwd = camRot * Vector3.forward;
        Vector3 flatFwd = Vector3.ProjectOnPlane(rawFwd, Vector3.up);
        flatFwd = flatFwd.sqrMagnitude > 1e-4f ? flatFwd.normalized : Vector3.forward;
        Quaternion roomRot = Quaternion.LookRotation(flatFwd, Vector3.up);

        var groundPlane = new Plane(Vector3.up, Vector3.zero);
        var ray = new Ray(camPos, rawFwd);
        Vector3 focus = groundPlane.Raycast(ray, out float enter) && enter > 0f && enter < 2000f
            ? ray.GetPoint(enter)
            : camPos + flatFwd * 60f;

        Vector3 roomXZ = focus - flatFwd * 48f;
        float groundHere = Mathf.Max(0f, Utils.GetGroundHeight(new Vector3(roomXZ.x, 1000f, roomXZ.z)));
        float groundFocus = Mathf.Max(0f, Utils.GetGroundHeight(new Vector3(focus.x, 1000f, focus.z)));
        Vector3 roomPos = new Vector3(roomXZ.x, Mathf.Max(groundHere, groundFocus) + 22f, roomXZ.z);

        return new InteriorPlacementResult
        {
            IsIsolated = false,
            BuildingId = null,
            RoomPosition = roomPos,
            RoomRotation = roomRot,
            HasWindowAnchor = false,
            WindowAnchorPos = default,
            BuildingCenter = roomPos,
            BuildingTopY = roomPos.y + 4f,
            FrontExtent = 3.5f,
            Building = null,
        };
    }

    private static float ResolveBaseHeight(int buildingId, float x, float z)
    {
        GameObject existing = BuildingManager.Instance != null
            ? BuildingManager.Instance.GetBuildingObject(buildingId)
            : null;
        if (existing != null)
            return existing.transform.position.y;
        return Utils.GetGroundHeight(new Vector3(x, 1000f, z));
    }

    /// <summary>
    /// Orient local +Z along the outward normal of the building's front edge (footprint[0] -> footprint[1]),
    /// matching CityFlagpole and BuildingRoadAccess.
    /// </summary>
    private static Quaternion ResolveFrontRotation(BuildingSummary data)
    {
        Vector2[] footprint = BuildingMeshUtils.GetFootprint(data);
        if (footprint != null && footprint.Length >= 2)
        {
            Vector2 edge = footprint[1] - footprint[0];
            if (edge.sqrMagnitude > 1e-6f)
            {
                Vector2 along = edge.normalized;
                Vector2 outward = new Vector2(along.y, -along.x);
                return Quaternion.LookRotation(new Vector3(outward.x, 0f, outward.y), Vector3.up);
            }
        }
        return Quaternion.identity;
    }

    private static float ComputeFrontExtent(BuildingSummary data, Quaternion roomRotation)
    {
        Vector3 fwd3 = roomRotation * Vector3.forward;
        Vector2 fwd = new Vector2(fwd3.x, fwd3.z);
        // GetFootprint already returns center-relative vertices around (0, 0).
        Vector2[] footprint = BuildingMeshUtils.GetFootprint(data);
        float maxProj = 3.5f;
        if (footprint != null)
        {
            for (int i = 0; i < footprint.Length; i++)
            {
                float proj = Vector2.Dot(footprint[i], fwd);
                if (proj > maxProj) maxProj = proj;
            }
        }
        return Mathf.Clamp(maxProj, 3.5f, 30f);
    }

    private static int ResolveFloorIndex(string floorSpec, int effectiveFloors)
    {
        if (effectiveFloors <= 1) return 0;
        if (string.IsNullOrEmpty(floorSpec) || floorSpec == "top")
            return effectiveFloors - 1;
        if (int.TryParse(floorSpec, out int parsed))
            return Mathf.Clamp(parsed, 0, effectiveFloors - 1);
        return 0;
    }
}
