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
    private const float WaveDuration = .4f, RiseDuration = .26f, MaxAnimationStep = 1f / 30f;

    private sealed class Stage
    {
        public GameObject ground;
        public PropManager forest;
        public bool geometryReady, forestReady;
        public readonly List<BuildingRise> buildings = new();
    }

    private sealed class BuildingRise
    {
        public Transform item;
        public Vector3 scale;
        public float delay;
        public FarBuildingMember far;
        public InstancedPartMember[] parts;
    }

    private readonly Stage wilderness = new(), village = new(), metropolis = new();
    private GameObject villageRoad, trafficRoot;
    private OpeningTraffic preparedTraffic;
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
            RenderWorkScheduler.Start(instance, instance.WarmLandscape(), "Opening landscape");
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
        var json = Resources.Load<TextAsset>("Config/opening_city").text;
        var reading = BackgroundWork.Run(() => JsonConvert.DeserializeObject<City>(json));
        while (!reading.IsCompleted) yield return null;
        city = reading.GetAwaiter().GetResult();
        restoreMasters = MasterDataStore.Instance.UseRenderingMasters(city.agents, city.paths, city.subBuildings, city.generalParams);
        var shot = city.camera;
        movieCamera.transform.SetPositionAndRotation(new Vector3(shot.x, shot.y, shot.z), Quaternion.Euler(shot.pitch, shot.yaw, 0));
        paths = FindFirstObjectByType<PathManager>();
        parcels = FindFirstObjectByType<ParcelManager>();
        yield return BuildLandscape();
        var center = Cell(shot.x, shot.z);
        for (int z = center.y - 1; z <= center.y + 3; z++)
            for (int x = center.x - 2; x <= center.x + 2; x++) forestCells.Add(new Vector2Int(x, z));
        RenderWorkScheduler.Start(this, PrepareGeometry(), "Opening scenery");
        yield return PrepareForest(wilderness, null);
        RenderWorkScheduler.Start(this, PrepareLaterForests(), "Opening forest");
    }

    private GameObject HiddenRoot(string name)
    {
        var root = new GameObject(name);
        root.SetActive(false);
        root.transform.SetParent(transform, false);
        return root;
    }

    private IEnumerator PrepareLaterForests()
    {
        yield return PrepareForest(village, city.villageObstacles);
        // At most two sets of tree buffers are resident, even if the player stays on the first page.
        while (shownStage < 2) yield return null;
        yield return PrepareForest(metropolis, city.obstacles);
    }

    private IEnumerator PrepareForest(Stage stage, List<PropObstacleItem> exclusions)
    {
        var obstacles = new List<PropObstacleItem>(city.waterObstacles);
        if (exclusions != null) obstacles.AddRange(exclusions);
        var snapshot = new ForestOverviewResponse { coastline = city.coastline,
            scatters = new List<PropScatterItem> { city.forest }, obstacles = obstacles };
        stage.forest = PropManager.Instance.CreateSnapshot(transform);
        yield return stage.forest.ShowSnapshot(snapshot, forestCells);
        stage.forestReady = true;
    }

    private IEnumerator PrepareGeometry()
    {
        village.ground = HiddenRoot("Opening village road");
        metropolis.ground = HiddenRoot("Opening city streets");
        paths.PresentationRoot = village.ground.transform;
        foreach (var node in city.nodes)
            if (node.node_id == city.settlementRoad.start_node_id || node.node_id == city.settlementRoad.end_node_id)
                paths.CreateOrUpdateNode(node);
        PrepareRoad(city.settlementRoad);
        villageRoad = paths.DetachPathVisual(city.settlementRoad.path_id);
        yield return PrepareRoadSections(village.ground);
        // Both stages use the same road ID. Keep the finished dirt road in its stage while the manager builds the paved network.
        paths.ClearAllCells();
        yield return PrepareBuildings(village, city.settlementHouses);
        village.geometryReady = true;
        RenderWorkScheduler.Start(this, PrepareMetropolis(), "Opening city", priority: RenderWorkPriority.Low);
    }

    private IEnumerator PrepareMetropolis()
    {
        paths.PresentationRoot = metropolis.ground.transform;
        foreach (var node in city.nodes)
        {
            paths.CreateOrUpdateNode(node);
            yield return RenderWorkScheduler.Continue;
        }
        foreach (var road in city.roads)
        {
            PrepareRoad(road);
            yield return RenderWorkScheduler.Continue;
        }
        foreach (var parcel in city.parcels)
        {
            // Buildings read their sites from the parcel index. Individual parcel renderers are hidden and this shot needs no picking colliders.
            parcels.RegisterParcelDataForLines(parcel);
            yield return RenderWorkScheduler.Continue;
        }
        yield return PrepareRoadSections(metropolis.ground);
        yield return PrepareBuildings(metropolis, city.buildings);
        trafficRoot = HiddenRoot("Opening traffic");
        preparedTraffic = new OpeningTraffic();
        yield return preparedTraffic.Prepare(trafficRoot.transform, movieCamera, paths, city.roads, city.trainRoute);
        metropolis.geometryReady = true;
    }

    private void PrepareRoad(PathSummary road)
    {
        var lod = paths.EvaluatePathDrawLod(road, movieCamera.transform.position, true, out _);
        if (lod == DrawLod.Far) paths.CreateOrUpdateFarPath(road);
        else if (lod != DrawLod.Hidden) paths.CreateOrUpdatePath(road, drawLod: lod);
    }

    private IEnumerator PrepareRoadSections(GameObject root)
    {
        foreach (var part in root.GetComponentsInChildren<SplinePartLod>(true))
            if (part != null && !part.IsInitialRenderReady) yield return part.PrepareAt(movieCamera.transform.position);
    }

    private IEnumerator PrepareBuildings(Stage stage, BuildingSummary[] records)
    {
        var manager = BuildingManager.Instance;
        float tanHalfFov = Mathf.Tan(movieCamera.fieldOfView * .5f * Mathf.Deg2Rad);
        var planes = GeometryUtility.CalculateFrustumPlanes(movieCamera);
        foreach (var building in records)
        {
            var lod = manager.DetermineDesiredDrawLod(building, movieCamera.transform.position, tanHalfFov, movieCamera.orthographic);
            if (lod == DrawLod.Far) manager.CreateFarBuildingObject(building);
            else if (lod != DrawLod.Hidden) manager.CreateOrUpdateBuildingObject(building, false, drawLod: lod);
            var house = manager.GetBuildingObject(building.agent_id);
            if (house != null)
            {
                house.SetActive(false);
                if (house.TryGetComponent(out BuildingExteriorRenderer exterior))
                {
                    // Site decorations outside the fixed shot can finish on the normal exterior worker after the reveal.
                    var site = manager.GetBuildingTerrainBounds(building, parcels.GetParcelSummary(building.parcel_id));
                    float span = Mathf.Max(site.width, site.height);
                    var bounds = new Bounds(new Vector3(site.center.x, house.transform.position.y, site.center.y),
                        new Vector3(site.width, span * 2f, site.height));
                    if (GeometryUtility.TestPlanesAABB(planes, bounds)) yield return exterior.PrepareWhileHidden();
                }
                var at = movieCamera.WorldToViewportPoint(house.transform.position);
                var rise = new BuildingRise { item = house.transform, scale = house.transform.localScale,
                    delay = Mathf.Clamp01(at.x) * WaveDuration, far = house.GetComponent<FarBuildingMember>(),
                    parts = house.GetComponentsInChildren<InstancedPartMember>(true) };
                // Combined meshes and instanced decorations cache their owner's transform. Register them only at the settled height.
                if (rise.far != null) rise.far.enabled = false;
                foreach (var part in rise.parts) part.enabled = false;
                stage.buildings.Add(rise);
            }
            yield return RenderWorkScheduler.Continue;
        }
        stage.buildings.Sort((a, b) => a.delay.CompareTo(b.delay));
    }

    private IEnumerator EnterStage(int stage)
    {
        if (stage == 1)
        {
            while (!wilderness.forestReady) yield return null;
            wilderness.forest.PresentSnapshot();
            SetWeather("overcast");
            movieCamera.clearFlags = worldClear;
            movieCamera.cullingMask = worldMask;
            yield break;
        }

        bool final = stage == 3;
        var next = final ? metropolis : village;
        var previous = final ? village : wilderness;
        while (!next.geometryReady || !next.forestReady) yield return null;

        next.forest.PresentSnapshot();
        next.ground.SetActive(true);
        SetWeather(final ? "clear" : "drizzle");
        if (final) village.ground.SetActive(false);
        else if (villageRoad != null) StartCoroutine(RaiseRoad(villageRoad.transform));
        yield return RevealBuildings(next, previous);
        previous.forest.gameObject.SetActive(false);
        next.forest.SnapshotClip = Vector4.zero;
        Destroy(previous.forest.gameObject);
        if (final)
        {
            trafficRoot.SetActive(true);
            traffic = preparedTraffic;
        }
    }

    private IEnumerator BuildLandscape()
    {
        var owned = gameObject.AddComponent<TerrainTileResources>();
        using var stream = new GZipStream(new MemoryStream(Resources.Load<TextAsset>("Config/opening_heightmap").bytes), CompressionMode.Decompress);
        using var reader = new BinaryReader(stream);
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
            yield return RenderWorkScheduler.Continue;
        }
        CoastlineStore.SetFromGeoJson(city.coastline["coordinates"]);
        RiverStore.SetFromJson(city.rivers);
        foreach (var river in RiverStore.Rivers) RiverSurfaceManager.Instance.CreateSurface(river, transform);
        WaterSurfaceManager.Instance.BuildSurfaces(city.lakes);
        Utils.InvalidateHeightCache();
    }

    private static float RiseFactor(float elapsed)
    {
        float t = Mathf.Clamp01(elapsed / RiseDuration) - 1f;
        return 1f + t * t * (2.5f * t + 1.5f);
    }

    private static IEnumerator RaiseRoad(Transform road)
    {
        var position = road.localPosition;
        for (float t = 0f; t < RiseDuration && road != null; t += Mathf.Min(Time.unscaledDeltaTime, MaxAnimationStep))
        {
            road.localPosition = position + Vector3.up * ((RiseFactor(t) - 1f) * 1.2f);
            yield return null;
        }
        if (road != null) road.localPosition = position;
    }

    private IEnumerator RevealBuildings(Stage next, Stage previous)
    {
        var buildings = next.buildings;
        var replaced = previous.buildings;
        int first = 0, started = 0, retired = 0;
        // A long first GPU frame must not consume the entire rise before the player sees it.
        float elapsed = 0f;
        while (first < buildings.Count || retired < replaced.Count)
        {
            if (previous.forest.gameObject.activeSelf)
            {
                if (elapsed < WaveDuration)
                {
                    var ray = movieCamera.ViewportPointToRay(new Vector3(elapsed / WaveDuration, .5f));
                    var normal = Vector3.Cross(movieCamera.transform.up, ray.direction).normalized;
                    var plane = new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(normal, ray.origin));
                    previous.forest.SnapshotClip = plane;
                    next.forest.SnapshotClip = -plane;
                }
                else
                {
                    previous.forest.gameObject.SetActive(false);
                    next.forest.SnapshotClip = Vector4.zero;
                }
            }
            while (retired < replaced.Count && elapsed >= replaced[retired].delay)
                replaced[retired++].item.gameObject.SetActive(false);
            while (started < buildings.Count && elapsed >= buildings[started].delay) started++;
            for (int index = first; index < started; index++)
            {
                var building = buildings[index];
                float age = elapsed - building.delay;
                var item = building.item;
                if (age >= RiseDuration)
                {
                    item.localScale = building.scale;
                    item.gameObject.SetActive(true);
                    if (building.far != null) building.far.enabled = true;
                    foreach (var part in building.parts) part.enabled = true;
                    first++;
                }
                else
                {
                    item.localScale = new Vector3(building.scale.x, building.scale.y * Mathf.Max(.001f, RiseFactor(age)), building.scale.z);
                    item.gameObject.SetActive(true);
                }
            }
            yield return null;
            elapsed += Mathf.Min(Time.unscaledDeltaTime, MaxAnimationStep);
        }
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
        if (movie.paths != null) movie.paths.PresentationRoot = null;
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
