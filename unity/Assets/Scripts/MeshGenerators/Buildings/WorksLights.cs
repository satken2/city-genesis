using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Night lights of plants, mines, ports and freight yards, which work through the night. They belong to the building rather than to its
/// mesh: every render LOD gets the same lamps at the same places, found again from the plan that places its units
/// (<see cref="WorksLampLayout"/>). <see cref="InstancedPartRenderer"/> draws them while the building has power, all lamps of a kind
/// in an area at once.
/// </summary>
internal static class WorksLights
{
    private const float HeavyPollution = 100f;  // Air pollution (master) of the prebuilt buildings and ports where heavy machines work.
    private const string MastPart = "port_light";

    private static readonly Dictionary<string, WorksLampLayout.Part> models = new();
    private static readonly List<WorksLampLayout.Light> lights = new();

    static WorksLights() => AssetPackStore.CityChanging += models.Clear;

    internal static bool IsWorks(BuildingSummary building)
    {
        MasterDataStore.AgentMasterItem master = null;
        MasterDataStore.Instance?.GetAgentMasterDictionary().TryGetValue(building.variant, out master);
        if (master == null) return false;
        int modelType = master.model_type ?? Constants.MODEL_MODULAR_FLAT;
        if (modelType is Constants.MODEL_PREBUILT or Constants.MODEL_PORT) return master.air_pollution_level >= HeavyPollution;
        return OpenSpaceLayout.IsPlantModel(modelType) || master.bd_type == Constants.BUILDING_FACTORY;
    }

    /// <summary>Hand the lights of an active building to its instanced parts.</summary>
    internal static void Add(BuildingMeshResult result, BuildingSummary building)
    {
        if (building.polygonArray is not { Length: >= 3 } || !IsWorks(building)) return;
        lights.Clear();
        result.Scatter ??= new();
        string prefix = BuildingMeshUtils.GetGlbPrefix1(building);
        int model = BuildingMeshUtils.ResolveModelId(prefix, building.visual_variant), modelType = BuildingMeshBuilder.GetModelType(building);
        WorksLampLayout.Part Find(string part) => Read(prefix, part, model);

        if (modelType == Constants.MODEL_PORT) AddPort(building, prefix, model, Find, result.Scatter);
        else if (OpenSpaceLayout.IsFacilityModel(modelType))
        {
            OpenSpaceLayout.Plan plan = OpenSpaceBuildingMeshBuilder.FacilityPlan(building, modelType);
            BuildingMeshUtils.ResolveParcelContext(building, out _, out Vector3 center);
            WorksLampLayout.AddPlan(plan, at =>
            {
                var world = new Vector3(center.x + at.x, 1000f, center.z + at.y);
                return (plan.Waterside ? Utils.GetPathSurfaceHeight(world) : Utils.GetGroundHeight(world)) - center.y;
            }, Find, lights);
        }
        else if (modelType == Constants.MODEL_PREBUILT)
        {
            Vector2[] footprint = BuildingMeshUtils.GetFootprint(building);
            WorksLampLayout.AddUnit(Find("top-prebuilt"), Vector3.zero, BuildingRoadAccess.PrebuiltRotation(footprint),
                SiteGrading.PrebuiltScale(building, footprint), false, lights);
        }
        else if (modelType == Constants.MODEL_MASHUP) AddWings(building, Find);
        else
        {
            WorksLampLayout.AddHall(ModularBuildingMeshBuilder.ResolveBodyOutline(building, BuildingMeshUtils.GetFootprint(building)),
                Mathf.Max(1, building.floors ?? 1) * BuildingMeshUtils.GetFloorHeight(building), lights);
        }

        WorksLampLayout.Thin(lights);
        foreach (WorksLampLayout.Light light in lights)
            result.Scatter.Add(new InstancedPartRenderer.Instance { lamp = light.Kind, local = RoadLightBatch.WorksPose(light.Position, light.Range) });
    }

    /// <summary>A port's facility module and cranes, and high masts over its yard. A mast is drawn together with its light.</summary>
    private static void AddPort(BuildingSummary building, string prefix, int model, System.Func<string, WorksLampLayout.Part> find,
        List<InstancedPartRenderer.Instance> scatter)
    {
        PortBuildingMeshBuilder.Site site = PortBuildingMeshBuilder.ResolveSite(building);
        PortLayout.Plan plan = site.Plan;
        if (plan.Module != null)
            WorksLampLayout.AddUnit(find("port_building"), new Vector3(plan.Module.Position.x, site.ModuleY, plan.Module.Position.y),
                plan.Module.Rotation, Vector3.one, false, lights);
        WorksLampLayout.Part crane = find("port_crane");
        foreach (PortLayout.Crane at in plan.Cranes)
            WorksLampLayout.AddUnit(crane, new Vector3(at.Position.x, at.Y, at.Position.y),
                Quaternion.LookRotation(new Vector3(at.Normal.x, 0f, at.Normal.y)), Vector3.one, false, lights);

        foreach (string folder in PortBuildingMeshBuilder.PartPrefixes(building, prefix))
        {
            int number = BuildingMeshUtils.FindPartSuffix(folder, MastPart, model);
            if (number < 0) continue;
            foreach (Vector2 foot in WorksLampLayout.Masts(site.Yard, site.Waterlines, plan, crane != null ? -crane.Bounds.min.z : 0f, out float scale))
                scatter.Add(new InstancedPartRenderer.Instance
                {
                    path = BuildingMeshUtils.PartPath(folder, MastPart, number),
                    lamp = RoadLightBatch.Kind.WorksMast,
                    local = Matrix4x4.TRS(new Vector3(foot.x, site.Ground(foot), foot.y), Quaternion.identity, Vector3.one * scale),
                });
            break;
        }
    }

    /// <summary>Wings of a factory on placement cells. Each is one complete model.</summary>
    private static void AddWings(BuildingSummary building, System.Func<string, WorksLampLayout.Part> find)
    {
        if (building.sub_buildings == null || building.centerPointArray is not { Length: >= 2 } center) return;
        float Height(Vector2 offset) => Utils.GetGroundHeight(new Vector3(center[0] + offset.x, 1000f, center[1] + offset.y));
        float baseHeight = Height(Vector2.zero);
        foreach (SubBuildingPlacement wing in building.sub_buildings)
        {
            if (wing?.position is not { Length: >= 2 } || string.IsNullOrEmpty(wing.model_prefix)) continue;
            MashupBuildingMeshBuilder.ResolveDrawnPlacement(wing, building.agent_id, out Vector2 offset, out float angle);
            WorksLampLayout.AddUnit(find($"mashup-{wing.model_prefix}-top-prebuilt"), new Vector3(offset.x, Height(offset) - baseHeight, offset.y),
                Quaternion.Euler(0f, 180f - angle, 0f), Vector3.one, false, lights);
        }
    }

    /// <summary>The standard model of a part, read once. Null if the part is missing.</summary>
    private static WorksLampLayout.Part Read(string prefix, string name, int model)
    {
        int number = BuildingMeshUtils.FindPartSuffix(prefix, name, model);
        if (number < 0 || ModelManager.Instance == null) return null;
        string path = BuildingMeshUtils.PartPath(prefix, name, number);
        if (models.TryGetValue(path, out WorksLampLayout.Part part)) return part;
        GameObject prefab = ModelManager.Instance.GetModel(path, true);
        Mesh mesh = BuildingMeshUtils.CombineModuleMeshes(prefab, out _);
        if (mesh != null)
        {
            part = new WorksLampLayout.Part
            {
                Bounds = mesh.bounds,
                Lamps = WorksLampLayout.Create(mesh.vertices, mesh.triangles),
                Masts = new List<Vector3>(),
            };
            foreach (Transform node in prefab.GetComponentsInChildren<Transform>(true))
                if (node.name.StartsWith("mast_", System.StringComparison.Ordinal)) part.Masts.Add(prefab.transform.InverseTransformPoint(node.position));
            Object.Destroy(mesh);
        }
        models.Add(path, part);
        return part;
    }
}
