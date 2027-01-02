using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Pedestrians in a path's daily traffic. The core counts them by kind (Constants.PEDESTRIAN_VEHICLE_KEYS) and omits kinds without traffic;
/// every walking trip belongs to exactly one kind, so the kinds add up to everyone on the path.
/// </summary>
public static class PedestrianTraffic
{
    private static readonly string[] keys = Array.ConvertAll(Constants.PEDESTRIAN_VEHICLE_KEYS, kind => kind.ToString());

    /// <summary>People of every kind passing per day.</summary>
    public static float Total(Dictionary<string, float> traffic)
    {
        float total = 0;
        if (traffic != null) foreach (string key in keys) total += Count(traffic, key);
        return total;
    }

    /// <summary>Kind (VEHICLE_PEDESTRIAN_*) of one person on the path, drawn in proportion to traffic. 0 when nobody walks there.</summary>
    public static int Draw(Dictionary<string, float> traffic)
    {
        float pick = UnityEngine.Random.value * Total(traffic);
        int drawn = 0;
        if (traffic == null) return drawn;
        for (int i = 0; i < keys.Length; i++)
        {
            float count = Count(traffic, keys[i]);
            if (count <= 0) continue;
            drawn = Constants.PEDESTRIAN_VEHICLE_KEYS[i];
            pick -= count;
            if (pick <= 0) break;
        }
        return drawn;
    }

    private static float Count(Dictionary<string, float> traffic, string key)
        => traffic.TryGetValue(key, out float value) && !float.IsNaN(value) && !float.IsInfinity(value) ? Mathf.Max(0, value) : 0;
}
