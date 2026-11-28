using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using GeneratedModels;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>久米島の保存時点の描画データを、本編と同じ地形・道路・建物の描画処理へ渡す。</summary>
public sealed class OpeningMovie : MonoBehaviour
{
    private sealed class Shot { public float x, y, z, yaw, pitch; }
    private sealed class Tile { public int x, z, width, depth, resolution; }
    private sealed class City
    {
        public Shot camera;
        public MasterDataStore.GeneralParamsItem generalParams;
        public int groundCover;
        public Tile[] tiles;
        public JArray rivers;
        public JObject coastline;
        public List<PropObstacleItem> obstacles, villageObstacles, waterObstacles;
        public WaterSurfaceManager.WaterSurfaceDto[] lakes;
        public PropScatterItem forest;
        public Dictionary<int, MasterDataStore.AgentMasterItem> agents;
        public Dictionary<int, PathMasterItem> paths;
        public Dictionary<int, MasterDataStore.SubBuildingMasterItem> subBuildings;
        public NodeData[] nodes;
        public PathSummary settlementRoad;
        public BuildingSummary[] settlementHouses, buildings;
        public ParcelSummary[] parcels;
        public PathSummary[] roads;
        public int[] trainRoute;
    }

    private static OpeningMovie instance;
    public static bool IsVisible => instance != null;
    internal static bool HasLandscape => instance != null && instance.shownStage >= 1;
    internal static int? GroundCover => instance?.city?.groundCover;
    internal static OpeningTraffic Traffic => instance?.traffic;

    // 導入のインスタンスは通常画面と撮影用ターゲットの両方に出す。視点によるLOD・可視判定には本編カメラを使う。
    internal static Camera InstanceDrawCamera(Camera view) => IsVisible ? null : view;
    private readonly Dictionary<Vector2Int, Terrain> tiles = new();
    private City city;
    private Action restoreMasters;
    private Coroutine warming;
    private readonly List<Vector2Int> forestCells = new();
    private OpeningTraffic traffic;
    private PathManager paths;
    private ParcelManager parcels;
    private Camera movieCamera;
    private int worldMask, previousWeather;
    private bool previousWeatherLocked, changedWeather, busy;
    private int shownStage, targetStage;
    private CameraClearFlags worldClear;
    private Color previousBackground;
    private Vector3 previousPosition;
    private Quaternion previousRotation;
    private bool cameraWasEnabled;

    internal static bool TryGetTerrain(Vector3 p, out Terrain terrain)
    {
        terrain = null;
        return instance != null && instance.tiles.TryGetValue(Cell(p.x, p.z), out terrain);
    }

    private static Vector2Int Cell(float x, float z) => new(Mathf.FloorToInt(x / 500f), Mathf.FloorToInt(z / 500f));

    public static IEnumerator Show(int stage)
    {
        if (instance == null)
        {
            instance = new GameObject("Opening Movie").AddComponent<OpeningMovie>();
            instance.PrepareCamera();
            instance.warming = instance.StartCoroutine(instance.WarmLandscape());
        }
        var movie = instance;
        movie.targetStage = Mathf.Max(movie.targetStage, stage);
        if (movie.busy)
        {
            while (ReferenceEquals(movie, instance) && movie.busy && movie.shownStage < stage) yield return null;
            yield break;
        }
        movie.busy = true;
        try
        {
            while (ReferenceEquals(movie, instance) && movie.shownStage < movie.targetStage)
            {
                int next = movie.shownStage + 1;
                // 生成はムービーの寿命に結びつけ、途中で閉じたときは次のセッションへ持ち越さない。
                yield return movie.StartCoroutine(movie.EnterStage(next));
                if (ReferenceEquals(movie, instance)) movie.shownStage = next;
            }
        }
        finally { if (movie != null) movie.busy = false; }
    }

    private void PrepareCamera()
    {
        movieCamera = CameraController.Instance.GetComponent<Camera>();
        worldMask = movieCamera.cullingMask;
        worldClear = movieCamera.clearFlags;
        previousBackground = movieCamera.backgroundColor;
        previousPosition = movieCamera.transform.position;
        previousRotation = movieCamera.transform.rotation;
        cameraWasEnabled = movieCamera.enabled;
        movieCamera.enabled = true;
        movieCamera.cullingMask = 0;
        movieCamera.clearFlags = CameraClearFlags.SolidColor;
        movieCamera.backgroundColor = Color.black;
    }

    private IEnumerator WarmLandscape()
    {
        // 最初の字幕を読んでいる間に地形を準備する。カメラは次のページまで黒のまま。
        yield return null;
        city = JsonConvert.DeserializeObject<City>(Resources.Load<TextAsset>("Config/opening_city").text);
        restoreMasters = MasterDataStore.Instance.UseRenderingMasters(city.agents, city.paths, city.subBuildings, city.generalParams);
        var shot = city.camera;
        movieCamera.transform.SetPositionAndRotation(new Vector3(shot.x, shot.y, shot.z), Quaternion.Euler(shot.pitch, shot.yaw, 0));
        paths = FindFirstObjectByType<PathManager>();
        parcels = FindFirstObjectByType<ParcelManager>();
        yield return BuildLandscape();
        var center = Cell(shot.x, shot.z);
        for (int z = center.y - 1; z <= center.y + 3; z++)
            for (int x = center.x - 2; x <= center.x + 2; x++) forestCells.Add(new Vector2Int(x, z));
        yield return ShowForest(new List<PropObstacleItem>());
        warming = null;
    }

    private IEnumerator EnterStage(int stage)
    {
        if (stage == 1)
        {
            if (warming != null) yield return warming;
            SetWeather("overcast");
            movieCamera.clearFlags = worldClear;
            movieCamera.cullingMask = worldMask;
            yield break;
        }

        bool final = stage == 3;
        if (final)
        {
            BuildingManager.Instance.ClearAllCells();
            paths.ClearAllCells();
        }
        SetWeather(final ? "clear" : "drizzle");
        yield return ShowForest(final ? city.obstacles : city.villageObstacles);
        foreach (var node in city.nodes)
            if (final || node.node_id == city.settlementRoad.start_node_id || node.node_id == city.settlementRoad.end_node_id)
                paths.CreateOrUpdateNode(node);
        var roads = final ? city.roads : new[] { city.settlementRoad };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var road in roads)
        {
            var lod = paths.EvaluatePathDrawLod(road, movieCamera.transform.position, true, out _);
            if (lod == DrawLod.Far) paths.CreateOrUpdateFarPath(road);
            else if (lod != DrawLod.Hidden) paths.CreateOrUpdatePath(road, drawLod: lod);
            var roadObject = paths.GetPathObject(road.path_id);
            if (roadObject != null && lod != DrawLod.Far) StartCoroutine(RaiseRoad(roadObject.transform));
            if (watch.ElapsedMilliseconds > 14) { yield return null; watch.Restart(); }
        }
        if (final)
        {
            foreach (var parcel in city.parcels)
            {
                parcels.CreateOrUpdateParcelObject(parcel);
                if (watch.ElapsedMilliseconds > 14) { yield return null; watch.Restart(); }
            }
        }
        var buildings = final ? city.buildings : city.settlementHouses;
        float tanHalfFov = Mathf.Tan(movieCamera.fieldOfView * .5f * Mathf.Deg2Rad);
        var reveal = new List<(Transform item, Vector3 scale, float delay)>();
        foreach (var building in buildings)
        {
            var manager = BuildingManager.Instance;
            var lod = manager.DetermineDesiredDrawLod(building, movieCamera.transform.position, tanHalfFov, movieCamera.orthographic);
            if (lod == DrawLod.Far) manager.CreateFarBuildingObject(building);
            else if (lod != DrawLod.Hidden) manager.CreateOrUpdateBuildingObject(building, false, drawLod: lod);
            var house = manager.GetBuildingObject(building.agent_id);
            if (house != null)
            {
                var item = house.transform;
                var screen = movieCamera.WorldToViewportPoint(item.position);
                if (screen.z > 0 && screen.x > -.25f && screen.x < 1.25f)
                {
                    reveal.Add((item, item.localScale, Mathf.Clamp01(screen.x) * .4f));
                    item.localScale = new Vector3(item.localScale.x, .001f, item.localScale.z);
                }
            }
            if (watch.ElapsedMilliseconds > 14) { yield return null; watch.Restart(); }
        }
        yield return RevealBuildings(reveal);
        if (final) traffic = new OpeningTraffic(transform, movieCamera, paths, roads, city.trainRoute);
    }

    private IEnumerator ShowForest(List<PropObstacleItem> exclusions)
    {
        var obstacles = new List<PropObstacleItem>(city.waterObstacles);
        obstacles.AddRange(exclusions);
        var snapshot = new ForestOverviewResponse { coastline = city.coastline,
            scatters = new List<PropScatterItem> { city.forest }, obstacles = obstacles };
        yield return PropManager.Instance.ShowSnapshot(snapshot, forestCells);
    }

    private IEnumerator BuildLandscape()
    {
        var owned = gameObject.AddComponent<TerrainTileResources>();
        using var stream = new GZipStream(new MemoryStream(Resources.Load<TextAsset>("Config/opening_heightmap").bytes), CompressionMode.Decompress);
        using var reader = new BinaryReader(stream);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var tile in city.tiles)
        {
            int r = tile.resolution;
            const float belowSea = 900f, span = 1250f;
            var heights = TerrainManager.ConvertFloat16BinaryToHeights(reader.ReadBytes(r * r * 2), r, r, span, belowSea);
            var data = owned.Own(new TerrainData { heightmapResolution = r, alphamapResolution = 16,
                size = new Vector3(tile.width, span, tile.depth) });
            data.SetHeights(0, 0, heights);
            var terrain = Utils.CachedTerrainManager.CreateRenderedTile(data, transform,
                new Vector3(tile.x, -belowSea, tile.z), $"Opening terrain {tile.x} {tile.z}");
            terrain.gameObject.layer = LayerMask.NameToLayer("Ground");
            for (int z = tile.z; z < tile.z + tile.depth; z += 500)
                for (int x = tile.x; x < tile.x + tile.width; x += 500) tiles[Cell(x, z)] = terrain;
            if (watch.ElapsedMilliseconds > 14) { yield return null; watch.Restart(); }
        }
        CoastlineStore.SetFromGeoJson(city.coastline["coordinates"]);
        RiverStore.SetFromJson(city.rivers);
        foreach (var river in RiverStore.Rivers) RiverSurfaceManager.Instance.CreateSurface(river, transform);
        WaterSurfaceManager.Instance.BuildSurfaces(city.lakes);
        Utils.InvalidateHeightCache();
    }

    private static float RiseFactor(float elapsed)
    {
        float t = Mathf.Clamp01(elapsed / .26f) - 1f;
        return 1f + t * t * (2.5f * t + 1.5f);
    }

    private static IEnumerator RaiseRoad(Transform road)
    {
        var position = road.localPosition;
        for (float t = 0f; t < .26f && road != null; t += Time.unscaledDeltaTime)
        {
            road.localPosition = position + Vector3.up * ((RiseFactor(t) - 1f) * 1.2f);
            yield return null;
        }
        if (road != null) road.localPosition = position;
    }

    private static IEnumerator RevealBuildings(List<(Transform item, Vector3 scale, float delay)> buildings)
    {
        // 読み込み時間や建物数にかかわらず、画面左端から右端へ一続きの動きにする。
        for (float t = 0f; t < .66f; t += Mathf.Min(Time.unscaledDeltaTime, .1f))
        {
            foreach (var (item, scale, delay) in buildings)
            {
                if (item == null) continue;
                item.localScale = new Vector3(scale.x, scale.y * Mathf.Max(.001f, RiseFactor(t - delay)), scale.z);
            }
            yield return null;
        }
        foreach (var (item, scale, _) in buildings) if (item != null) item.localScale = scale;
    }

    private void SetWeather(string id)
    {
        var weather = WeatherController.Instance;
        if (weather == null) return;
        if (!changedWeather) { previousWeather = weather.CurrentIndex; previousWeatherLocked = weather.Locked; changedWeather = true; }
        weather.SelectWeather(WeatherPreset.IndexOf(id));
    }

    private void LateUpdate() { traffic?.Move(Time.unscaledDeltaTime); }

    public static void Close()
    {
        if (instance == null) return;
        var movie = instance;
        movie.StopAllCoroutines();
        movie.gameObject.SetActive(false);
        instance = null;
        if (movie.city != null) PropManager.Instance?.ClearAllCells();
        if (movie.city != null)
        {
            BuildingManager.Instance?.ClearAllCells();
            movie.paths?.ClearAllCells();
            movie.parcels?.ClearAllCells();
            WaterSurfaceManager.Instance?.Clear();
            RiverStore.Clear();
            CoastlineStore.Clear();
            Utils.InvalidateHeightCache();
        }
        movie.movieCamera.cullingMask = movie.worldMask;
        movie.movieCamera.clearFlags = movie.worldClear;
        movie.movieCamera.backgroundColor = movie.previousBackground;
        movie.movieCamera.transform.SetPositionAndRotation(movie.previousPosition, movie.previousRotation);
        movie.movieCamera.enabled = movie.cameraWasEnabled;
        movie.restoreMasters?.Invoke();
        if (movie.changedWeather) WeatherController.Instance?.SelectWeather(movie.previousWeather, movie.previousWeatherLocked);
        Destroy(movie.gameObject);
    }
}
