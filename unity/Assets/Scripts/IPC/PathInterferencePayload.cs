using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>
/// Payload for world:highlight_objects.
/// Contains parcels, buildings, existing paths, rivers, and runway airspace obstacles affected by planned/unstarted paths.
/// Matches backend compute_path_interference / POST /paths/validate: 4 parcel construction eligibility classes,
/// agent_id for buildings on those parcels, existing path_id for elevation collisions,
/// river ID strings for ground-level crossings, and buildings / aggregated terrain cells exceeding runway airspace.
/// </summary>
public class PathInterferencePayload
{
    public List<int> BlockingParcels = new List<int>();
    public List<int> RemovableParcels = new List<int>();
    public List<int> ShavableParcels = new List<int>();
    public List<int> ExemptParcels = new List<int>();
    public List<int> BuildingIds = new List<int>();
    public List<int> CollidingPathIds = new List<int>();
    public List<string> CollidingRiverIds = new List<string>();
    public List<int> AirspaceBuildingIds = new List<int>();
    public List<Vector3> AirspaceTerrainCells = new List<Vector3>();

    public bool IsEmpty =>
        BlockingParcels.Count == 0 && RemovableParcels.Count == 0
        && ShavableParcels.Count == 0 && ExemptParcels.Count == 0
        && BuildingIds.Count == 0 && CollidingPathIds.Count == 0
        && CollidingRiverIds.Count == 0
        && AirspaceBuildingIds.Count == 0 && AirspaceTerrainCells.Count == 0;

    /// <summary>
    /// Builds from IPC params.
    /// parcelsToken is a JObject with {blocking,removable,shavable,exempt};
    /// buildingIds / collidingPathIds / airspaceBuildingIds are nullable int arrays;
    /// collidingRiverIdsToken is a nullable JArray of strings;
    /// airspaceTerrainCellsToken is a nullable JArray of [x, y, z] cell centers.
    /// </summary>
    public static PathInterferencePayload FromParams(
        JToken parcelsToken, int[] buildingIds, int[] collidingPathIds, JToken collidingRiverIdsToken = null,
        int[] airspaceBuildingIds = null, JToken airspaceTerrainCellsToken = null)
    {
        var payload = new PathInterferencePayload();

        if (parcelsToken is JObject parcels)
        {
            payload.BlockingParcels = ReadIntList(parcels, "blocking");
            payload.RemovableParcels = ReadIntList(parcels, "removable");
            payload.ShavableParcels = ReadIntList(parcels, "shavable");
            payload.ExemptParcels = ReadIntList(parcels, "exempt");
        }

        if (buildingIds != null) payload.BuildingIds.AddRange(buildingIds);
        if (collidingPathIds != null) payload.CollidingPathIds.AddRange(collidingPathIds);
        if (collidingRiverIdsToken is JArray riverArr)
        {
            foreach (var item in riverArr)
            {
                string id = item?.ToString();
                if (!string.IsNullOrEmpty(id)) payload.CollidingRiverIds.Add(id);
            }
        }
        if (airspaceBuildingIds != null) payload.AirspaceBuildingIds.AddRange(airspaceBuildingIds);
        if (airspaceTerrainCellsToken is JArray cellArr)
        {
            foreach (var item in cellArr)
            {
                if (item is JArray coords && coords.Count >= 3)
                {
                    payload.AirspaceTerrainCells.Add(new Vector3((float)coords[0], (float)coords[1], (float)coords[2]));
                }
            }
        }

        return payload;
    }

    private static List<int> ReadIntList(JObject obj, string key)
    {
        var list = new List<int>();
        if (obj.TryGetValue(key, out var tok) && tok is JArray arr)
        {
            foreach (var item in arr)
            {
                list.Add((int)item);
            }
        }
        return list;
    }
}
