using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// Static store for city settings fetched from GET /api/v1/city and /sessions.
/// Shares the city government's agent ID and the traffic side across consumers of the same city.
///
/// traffic_hand is fixed per city and never changes during play.
/// Station path platform placement uses it to resolve platform_side inner/outer to left/right
/// in TrackPath.ResolvePlatformExtents. Vehicle rendering (VehicleManager) also
/// reads the same value rather than fetching city settings independently.
///
/// IpcStateCoordinator calls Load whenever a different city (session_id) is opened, before drawing it.
/// Use the default (left-hand traffic) if fetching fails.
/// </summary>
public static class CityInfoStore
{
    /// <summary>City traffic side (Constants.TRAFFIC_HAND_LEFT / TRAFFIC_HAND_RIGHT).</summary>
    public static int TrafficHand { get; private set; } = Constants.TRAFFIC_HAND_LEFT;
    public static int? CityAgentId { get; private set; }
    public static int SimulationDays { get; private set; }
    /// <summary>Language of the city (names and shops in it), which is separate from the display language. Null until known.</summary>
    public static string Language { get; private set; }
    public static int ObstructionLightHeight { get; private set; } = DefaultLightHeight;
    private const int DefaultLightHeight = 60;
    private static int generation;

    /// <summary>
    /// Number of the city's current epoch. Visual effects that are drawn once per epoch use it as the lottery key.
    /// CellDataLoader refreshes it on every synchronization with the core, because it advances without the city being reopened.
    /// </summary>
    public static int Epoch { get; private set; }

    /// <summary>Fetch the opened city's settings from /city/.</summary>
    public static IEnumerator Load()
    {
        int request = ++generation;
        ObstructionLightHeight = DefaultLightHeight;
        TrafficHand = Constants.TRAFFIC_HAND_LEFT;
        CityAgentId = null;
        SimulationDays = 0;
        Language = null;
        Epoch = 0;
        yield return ApiClient.Get<CityEnvelope>("/city/",
            env =>
            {
                if (request != generation || env?.city == null) return;
                TrafficHand = env.city.traffic_hand;
                CityAgentId = env.city.city_agent_id;
                ObstructionLightHeight = env.city.obstruction_light_height;
                SimulationDays = env.city.simulation_days;
                Epoch = env.city.epoch ?? 0;
            },
            err => Debug.LogWarning($"CityInfoStore: 都市情報の取得に失敗: {err}"));
        if (request != generation) yield break;
        yield return ApiClient.Get<Session>("/sessions",
            session => { if (request == generation) Language = session?.language; },
            err => Debug.LogWarning($"CityInfoStore: 都市の言語の取得に失敗: {err}"));
    }

    // 都市の同期と設定の保存が重なっても、先に送った要求で新しい値を上書きしない。
    public static IEnumerator Refresh()
    {
        int request = ++generation;
        yield return ApiClient.Get<CityEnvelope>("/city/", env =>
        {
            if (request != generation || env?.city == null) return;
            Epoch = env.city.epoch ?? 0;
            SimulationDays = env.city.simulation_days;
            SetObstructionLightHeight(env.city.obstruction_light_height);
        }, err => Debug.LogWarning($"CityInfoStore: 都市情報の更新に失敗: {err}"));
    }

    private static void SetObstructionLightHeight(int height)
    {
        int previous = ObstructionLightHeight;
        if (height == previous) return;
        ObstructionLightHeight = height;
        BuildingManager.Instance?.RefreshRooftopLights(previous);
    }

    // GET /api/v1/city response (required fields only).
    [Serializable]
    private class CityEnvelope { public CityInfo city; }
    [Serializable]
    private class Session { public string language; }
    [Serializable]
    private class CityInfo
    {
        public int traffic_hand;
        public int? city_agent_id;
        public int? epoch;
        public int simulation_days;
        public int obstruction_light_height = DefaultLightHeight;
    }
}
