using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Aerial photo of the city rectangle for the UI's 2D map and the mayor's office wall map, written to
/// <user folder>/aerial/<save id>/ as a JPEG tile pyramid. Level 0 is 0.5 m per pixel and each level halves the resolution.
/// Every level is cut into TileSize tiles numbered from the north-west (`<level>/<column>_<row>.jpg`) with edge tiles cropped
/// to the city, so the last level is a single tile of the whole city. manifest.json lists each level's size.
///
/// Each shot is one level-1 tile (512 m square at 0.5 m/px = 1024 px) taken by Camera.main with the top-down orthographic
/// projection of CameraController's top-down mode, keeping streaming and near-LOD generation working while temporarily widening
/// GraphicsConfig render distances so every building, road, and road marking in the shot renders with detail models.
/// Shots run in quadtree order and every parent is reduced from its four children as soon as they exist, so only a few tiles
/// stay in memory and no level is decoded from JPEG again. LoadingOverlay covers the screen meanwhile. The previous photo is
/// replaced only after every tile is written.
/// </summary>
[DefaultExecutionOrder(5000)]
public sealed class AerialPhotoCapture : MonoBehaviour
{
    public const int TileSize = 512;
    private const float BaseMetersPerPixel = 0.5f;
    private const int ShotLevel = 1;
    private const int ShotPixels = TileSize << ShotLevel;
    private const float ShotMeters = ShotPixels * BaseMetersPerPixel;
    private const int JpegQuality = 80;
    private const int OverviewMaxSize = 2560;
    private const float ReadyTimeoutSeconds = 15f;
    private const int ReadyFrames = 3;
    private const string FolderName = "aerial";
    private const string ManifestName = "manifest.json";
    // Straight-down orthographic shots drop Fresnel sky reflection to ~2%, making the normal deep water color nearly black.
    // Swap water renderers to runtime clones with a brighter deep body color only while capturing, leaving assets untouched.
    private static readonly Color AerialWaterDeepColor = new Color(0.08f, 0.22f, 0.35f, 1f);
    private static readonly int DeepColorId = Shader.PropertyToID("_DeepColor");
    private static readonly int RiverWaterColorId = Shader.PropertyToID("_RiverWaterColor");

    public static AerialPhotoCapture Instance { get; private set; }
    public static bool IsCapturing => Instance != null && Instance.capturing;
    /// <summary>Raised with the save ID after a new photo replaced the previous one.</summary>
    public static event Action<string> Updated;

    private sealed class Manifest
    {
        public int tile_size;
        public float min_x, min_z, width, height;
        public List<Level> levels = new List<Level>();
    }

    private sealed class Level
    {
        public float meters_per_pixel;
        public int width, height, columns, rows;
    }

    /// <summary>Pixels are in texture order: row 0 is the southern edge.</summary>
    private sealed class Tile
    {
        public int Width, Height;
        public Color32[] Pixels;
    }

    private sealed class TileSlot
    {
        public Tile Value;
    }

    private bool capturing;
    private bool cancelRequested;
    private bool failed;
    private bool capturePending;
    private Color32[] capturedShot;
    private int shotsDone, shotsTotal;
    private Manifest manifest;
    private string partialFolder;
    private Camera cam;
    private TerrainManager terrain;
    private BuildingManager buildings;
    private PathManager paths;
    private PropManager props;
    private UniversalRenderPipelineAsset pipeline;
    private float savedShadowDistance;
    private bool aspectOverridden;
    private bool graphicsOverridden;
    private float savedFarDistanceScale;
    private float savedPropDistanceScale;
    private bool savedDetailModels;
    private bool savedBuildingFade;
    private bool waterMaterialOverridden;
    private readonly List<(Renderer renderer, Material original)> savedWaterMaterials = new List<(Renderer, Material)>();
    private readonly List<Material> aerialWaterClones = new List<Material>();
    private Vector4 savedRiverWaterColor;
    private Volume vignetteOverrideVolume;
    private VolumeProfile vignetteOverrideProfile;
    private IpcClient ipc;

    private bool Stopped => cancelRequested || failed;

    public static AerialPhotoCapture Ensure()
    {
        if (Instance == null) new GameObject("AerialPhotoCapture").AddComponent<AerialPhotoCapture>();
        return Instance;
    }

    private void Awake() { Instance = this; }

    private void LateUpdate()
    {
        if (!capturePending) return;
        capturePending = false;
        if (Stopped || cam == null) return;
        // Run after PropManager, InstancedPartRenderer, and vehicle/pedestrian managers submit Graphics.RenderMesh* in LateUpdate.
        RoadMarkingAtlas.Refresh(cam, ignoreFrameBudget: true);
        capturedShot = CaptureShot();
    }

    private void OnDestroy()
    {
        capturePending = false;
        capturedShot = null;
        // The pipeline asset and GraphicsConfig outlive play mode in the editor, so never leave capture overrides behind.
        if (capturing && pipeline != null) pipeline.shadowDistance = savedShadowDistance;
        if (aspectOverridden && cam != null) { cam.ResetAspect(); aspectOverridden = false; }
        RestoreAerialWaterMaterial();
        RestoreGraphicsOverrides();
        if (capturing) WeatherController.Instance?.SetAerialLook(false);
        DisposeVignetteOverride();
        UnbindIpc();
        if (Instance == this) Instance = null;
    }

    /// <summary>aerial:capture. Always answered with aerial:finished; a request during a capture is ignored.</summary>
    public void Begin(string saveId)
    {
        if (capturing) return;
        Camera camera = CameraController.Instance != null ? CameraController.Instance.GetComponent<Camera>() : Camera.main;
        if (FolderFor(saveId) == null || camera == null
            || GameStateManager.Instance == null || !GameStateManager.Instance.IsGameStarted())
        {
            IpcClient.Instance?.EmitAerialFinished("failed", saveId);
            return;
        }
        cam = camera;
        StartCoroutine(Run(saveId));
    }

    /// <summary>aerial:cancel. Ignored when nothing is being captured.</summary>
    public void Cancel()
    {
        if (capturing) cancelRequested = true;
    }

    /// <summary>
    /// Stitch the finest pyramid level fitting within OverviewMaxSize into one whole-city texture for the wall map,
    /// falling back to the single coarsest tile if any tile is missing. Returns null when the save has no photo.
    /// The caller destroys the returned texture.
    /// </summary>
    public static Texture2D LoadOverview(string saveId)
    {
        string folder = FolderFor(saveId);
        if (folder == null) return null;
        try
        {
            var stored = JsonConvert.DeserializeObject<Manifest>(File.ReadAllText(Path.Combine(folder, ManifestName)));
            if (stored?.levels == null || stored.levels.Count == 0 || stored.tile_size <= 0) return null;
            int coarsest = stored.levels.Count - 1;
            int selected = coarsest;
            for (int i = 0; i < stored.levels.Count; i++)
            {
                Level candidate = stored.levels[i];
                if (candidate != null && candidate.width > 0 && candidate.height > 0
                    && Mathf.Max(candidate.width, candidate.height) <= OverviewMaxSize)
                {
                    selected = i;
                    break;
                }
            }
            Texture2D texture = TryLoadLevel(folder, stored.tile_size, selected, stored.levels[selected]);
            if (texture != null) return texture;
            if (selected != coarsest)
                return TryLoadLevel(folder, stored.tile_size, coarsest, stored.levels[coarsest]);
        }
        catch (Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException) { }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException)
        {
            Debug.LogWarning($"AerialPhotoCapture: failed to read the aerial overview: {e.Message}");
        }
        return null;
    }

    private static Texture2D TryLoadLevel(string folder, int tileSize, int levelIndex, Level level)
    {
        if (level == null || level.width <= 0 || level.height <= 0 || level.columns <= 0 || level.rows <= 0) return null;
        if (level.columns == 1 && level.rows == 1)
        {
            string path = TilePath(folder, levelIndex, 0, 0);
            if (!File.Exists(path)) return null;
            byte[] bytes = File.ReadAllBytes(path);
            var single = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "AerialOverview" };
            if (single.LoadImage(bytes)) return single;
            Destroy(single);
            return null;
        }

        var pixels = new Color32[level.width * level.height];
        var tileTex = new Texture2D(2, 2, TextureFormat.RGB24, false);
        try
        {
            for (int row = 0; row < level.rows; row++)
            for (int column = 0; column < level.columns; column++)
            {
                string path = TilePath(folder, levelIndex, column, row);
                if (!File.Exists(path)) return null;
                if (!tileTex.LoadImage(File.ReadAllBytes(path))) return null;
                int tw = tileTex.width, th = tileTex.height;
                int dstX = column * tileSize;
                // Tiles are numbered north-to-south while Texture2D row 0 is the southern edge.
                int dstY = level.height - (row * tileSize + th);
                if (dstX < 0 || dstY < 0 || dstX + tw > level.width || dstY + th > level.height) return null;
                Color32[] src = tileTex.GetPixels32();
                for (int y = 0; y < th; y++)
                    Array.Copy(src, y * tw, pixels, (dstY + y) * level.width + dstX, tw);
            }
        }
        finally
        {
            Destroy(tileTex);
        }

        var result = new Texture2D(level.width, level.height, TextureFormat.RGB24, false) { name = "AerialOverview" };
        result.SetPixels32(pixels);
        result.Apply(false);
        return result;
    }

    /// <summary>Save IDs and scenario IDs use only these characters, so the ID is safe as one folder name.</summary>
    private static string FolderFor(string saveId)
    {
        if (UserDataDir.Root == null || string.IsNullOrEmpty(saveId) || saveId.Length > 300) return null;
        foreach (char c in saveId)
            if (!(c < 128 && (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '~'))) return null;
        return Path.Combine(UserDataDir.Root, FolderName, saveId);
    }

    private static string TilePath(string folder, int level, int column, int row) =>
        Path.Combine(folder, level.ToString(), $"{column}_{row}.jpg");

    private IEnumerator Run(string saveId)
    {
        capturing = true;
        cancelRequested = failed = false;
        BindIpc();
        terrain = FindAnyObjectByType<TerrainManager>();
        buildings = CellDataLoader.Instance != null ? CellDataLoader.Instance.buildingManager : FindAnyObjectByType<BuildingManager>();
        paths = CellDataLoader.Instance != null ? CellDataLoader.Instance.pathManager : FindAnyObjectByType<PathManager>();
        props = CellDataLoader.Instance != null ? CellDataLoader.Instance.propManager : FindAnyObjectByType<PropManager>();
        pipeline = UniversalRenderPipeline.asset;
        savedShadowDistance = pipeline != null ? pipeline.shadowDistance : 0f;
        var camPos = cam.transform.position;
        var camRot = cam.transform.rotation;
        bool camOrthographic = cam.orthographic;
        float camSize = cam.orthographicSize, camFov = cam.fieldOfView, camNear = cam.nearClipPlane, camFar = cam.farClipPlane;

        InteriorMode.Instance?.SetSuspended(true);
        WeatherController.Instance?.SetAerialLook(true);
        SetVignetteSuppressed(true);
        LoadingOverlay.Refresh();
        // Present one covered frame before the camera leaves the current view.
        yield return null;

        string finalFolder = FolderFor(saveId);
        partialFolder = finalFolder + ".partial";
        manifest = Plan();
        if (manifest == null || !Try(() => { DeleteFolder(partialFolder); Directory.CreateDirectory(partialFolder); }))
            failed = true;

        if (!Stopped)
        {
            ApplyGraphicsOverrides();
            ApplyAerialWaterMaterial();
            Level shots = manifest.levels[ShotLevel];
            shotsTotal = shots.columns * shots.rows;
            shotsDone = 0;
            ipc?.EmitAerialProgress(shotsDone, shotsTotal);
            cam.orthographic = true;
            cam.orthographicSize = ShotMeters * .5f;
            // Match the 1:1 shot bounds so frustum-based detail selection neither clips portrait edges nor builds off-shot widescreen details.
            cam.aspect = 1f;
            aspectOverridden = true;
            yield return BuildTile(manifest.levels.Count - 1, 0, 0, new TileSlot());
        }

        // Rename the previous photo aside instead of deleting it first: a tile the UI is reading then fails the rename with nothing lost.
        string staleFolder = finalFolder + ".old";
        bool done = !Stopped && Try(() =>
        {
            File.WriteAllText(Path.Combine(partialFolder, ManifestName), JsonConvert.SerializeObject(manifest));
            DeleteFolder(staleFolder);
            if (Directory.Exists(finalFolder)) Directory.Move(finalFolder, staleFolder);
            Directory.Move(partialFolder, finalFolder);
        });
        Try(() => DeleteFolder(done ? staleFolder : partialFolder));

        cam.transform.SetPositionAndRotation(camPos, camRot);
        cam.orthographic = camOrthographic;
        cam.orthographicSize = camSize;
        cam.fieldOfView = camFov;
        cam.nearClipPlane = camNear;
        cam.farClipPlane = camFar;
        if (aspectOverridden) { cam.ResetAspect(); aspectOverridden = false; }
        if (pipeline != null) pipeline.shadowDistance = savedShadowDistance;
        RestoreAerialWaterMaterial();
        RestoreGraphicsOverrides();
        InteriorMode.Instance?.SetSuspended(false);
        // Keep the cover until the view the player returns to has streamed back in.
        yield return WaitUntilReady(stoppable: false, requireNearLod: false);

        WeatherController.Instance?.SetAerialLook(false);
        SetVignetteSuppressed(false);
        capturing = false;
        manifest = null;
        UnbindIpc();
        LoadingOverlay.Refresh();
        IpcClient.Instance?.EmitAerialFinished(done ? "done" : cancelRequested ? "cancelled" : "failed", saveId);
        if (done) Updated?.Invoke(saveId);
    }

    private Manifest Plan()
    {
        if (terrain == null) return null;
        int width = terrain.GetMapWidth(), height = terrain.GetMapHeight();
        var plan = new Manifest { tile_size = TileSize, min_x = -width * .5f, min_z = -height * .5f, width = width, height = height };
        int baseWidth = Mathf.CeilToInt(width / BaseMetersPerPixel);
        int baseHeight = Mathf.CeilToInt(height / BaseMetersPerPixel);
        for (int w = baseWidth, h = baseHeight; ; w = (w + 1) / 2, h = (h + 1) / 2)
        {
            float scale = BaseMetersPerPixel * (1 << plan.levels.Count);
            var level = new Level { meters_per_pixel = scale, width = w, height = h, columns = (w + TileSize - 1) / TileSize, rows = (h + TileSize - 1) / TileSize };
            plan.levels.Add(level);
            if (plan.levels.Count > ShotLevel && level.columns == 1 && level.rows == 1) return plan;
        }
    }

    private bool Exists(int level, int column, int row) =>
        column < manifest.levels[level].columns && row < manifest.levels[level].rows;

    private IEnumerator BuildTile(int level, int column, int row, TileSlot slot)
    {
        var children = new Tile[4];
        if (level == ShotLevel)
        {
            yield return Shoot(column, row, children);
        }
        else
        {
            for (int j = 0; j < 2; j++)
            for (int i = 0; i < 2; i++)
            {
                if (!Exists(level - 1, column * 2 + i, row * 2 + j)) continue;
                var child = new TileSlot();
                yield return BuildTile(level - 1, column * 2 + i, row * 2 + j, child);
                children[j * 2 + i] = child.Value;
            }
        }
        if (Stopped) yield break;
        slot.Value = Reduce(children);
        Write(level, column, row, slot.Value);
    }

    /// <summary>Shoot the level-1 tile at (column, row) and write its level-0 tiles into children (index j*2+i, j=0 north, i=0 west).</summary>
    private IEnumerator Shoot(int column, int row, Tile[] children)
    {
        float west = manifest.min_x + column * ShotMeters;
        float north = manifest.min_z + manifest.height - row * ShotMeters;
        float half = ShotMeters * .5f;
        var center = new Vector3(west + half, 0f, north - half);
        GroundRange(west, north - ShotMeters, west + ShotMeters, north, out float low, out float high);
        // Same relation as the top-down mode, whose camera height equals the orthographic size, measured from the highest ground here.
        float height = high + half;
        cam.transform.SetPositionAndRotation(new Vector3(center.x, height, center.z), Quaternion.Euler(90f, 0f, 0f));
        cam.nearClipPlane = 1f;
        cam.farClipPlane = height - low + 100f;
        // Shadows end at the shadow distance from the camera; reach the shot's farthest corner so tiles join without shadowless rims.
        if (pipeline != null)
            pipeline.shadowDistance = Mathf.Max(savedShadowDistance, Mathf.Sqrt(2f * half * half + (height - low) * (height - low)));
        CameraCellChecker.Instance?.ResetViewState();

        yield return WaitUntilReady(stoppable: true, requireNearLod: true);
        if (Stopped) yield break;

        capturedShot = null;
        capturePending = true;
        while (capturePending) yield return null;
        if (Stopped) yield break;
        Color32[] shot = capturedShot;
        capturedShot = null;
        if (shot == null) { failed = true; yield break; }
        for (int j = 0; j < 2; j++)
        for (int i = 0; i < 2; i++)
        {
            int c = column * 2 + i, r = row * 2 + j;
            if (!Exists(0, c, r)) continue;
            Level level0 = manifest.levels[0];
            var tile = new Tile { Width = Mathf.Min(TileSize, level0.width - c * TileSize), Height = Mathf.Min(TileSize, level0.height - r * TileSize) };
            tile.Pixels = new Color32[tile.Width * tile.Height];
            for (int y = 0; y < tile.Height; y++)
                Array.Copy(shot, (ShotPixels - 1 - (j * TileSize + y)) * ShotPixels + i * TileSize, tile.Pixels, (tile.Height - 1 - y) * tile.Width, tile.Width);
            children[j * 2 + i] = tile;
            Write(0, c, r, tile);
        }
        shotsDone++;
        ipc?.EmitAerialProgress(shotsDone, shotsTotal);
    }

    private Color32[] CaptureShot()
    {
        Texture2D texture = null;
        try
        {
            texture = CameraCaptureUtil.CaptureTexture(cam, ShotPixels, ShotPixels);
            return texture.GetPixels32();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"AerialPhotoCapture: failed to capture a shot: {e.Message}");
            return null;
        }
        finally
        {
            if (texture != null) Destroy(texture);
        }
    }

    /// <summary>Halve a 2x2 block of tiles (index j*2+i, j=0 north) into their parent, pairing pixels from the north-west corner.</summary>
    private static Tile Reduce(Tile[] children)
    {
        Tile nw = children[0], ne = children[1], sw = children[2];
        int westWidth = nw.Width, northHeight = nw.Height;
        int width = westWidth + (ne?.Width ?? 0), height = northHeight + (sw?.Height ?? 0);
        var parent = new Tile { Width = (width + 1) / 2, Height = (height + 1) / 2 };
        parent.Pixels = new Color32[parent.Width * parent.Height];

        Color32 At(int x, int y)
        {
            x = Mathf.Min(x, width - 1);
            y = Mathf.Min(y, height - 1);
            int i = x < westWidth ? 0 : 1, j = y < northHeight ? 0 : 1;
            Tile t = children[j * 2 + i];
            int lx = x - i * westWidth, ly = y - j * northHeight;
            return t.Pixels[(t.Height - 1 - ly) * t.Width + lx];
        }

        for (int y = 0; y < parent.Height; y++)
        for (int x = 0; x < parent.Width; x++)
        {
            Color32 a = At(2 * x, 2 * y), b = At(2 * x + 1, 2 * y), c = At(2 * x, 2 * y + 1), d = At(2 * x + 1, 2 * y + 1);
            parent.Pixels[(parent.Height - 1 - y) * parent.Width + x] = new Color32(
                (byte)((a.r + b.r + c.r + d.r + 2) / 4), (byte)((a.g + b.g + c.g + d.g + 2) / 4), (byte)((a.b + b.b + c.b + d.b + 2) / 4), 255);
        }
        return parent;
    }

    private void Write(int level, int column, int row, Tile tile)
    {
        if (failed) return;
        failed = !Try(() =>
        {
            string path = TilePath(partialFolder, level, column, row);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, ImageConversion.EncodeArrayToJPG(
                tile.Pixels, GraphicsFormat.R8G8B8A8_UNorm, (uint)tile.Width, (uint)tile.Height, 0, JpegQuality));
        });
    }

    /// <summary>Lowest and highest ground in the rectangle, from the overview heights of the cells it touches (water counts as 0 m).</summary>
    private void GroundRange(float minX, float minZ, float maxX, float maxZ, out float low, out float high)
    {
        low = 0f;
        high = 0f;
        TerrainManager.WorldRectToCellRange(minX, minZ, maxX, maxZ, out Vector2Int minCell, out Vector2Int maxCell);
        for (int z = minCell.y; z <= maxCell.y; z++)
        for (int x = minCell.x; x <= maxCell.x; x++)
        {
            terrain.TryGetCellHeightRange(new Vector2Int(x, z), out float cellLow, out float cellHigh);
            low = Mathf.Min(low, cellLow);
            high = Mathf.Max(high, cellHigh);
        }
    }

    /// <summary>
    /// Wait until the camera has settled and every streaming, terrain, and generation job for its view has finished.
    /// During aerial shots (requireNearLod), also wait for per-object render LOD reevaluation and road-segment switching so
    /// no Far buildings or roads remain in the frame. A timeout keeps one stuck job from blocking the capture.
    /// </summary>
    private IEnumerator WaitUntilReady(bool stoppable, bool requireNearLod)
    {
        yield return null;
        float deadline = Time.unscaledTime + ReadyTimeoutSeconds;
        int readyFrames = 0;
        while (readyFrames < ReadyFrames && Time.unscaledTime < deadline
            && GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted())
        {
            if (stoppable && Stopped) yield break;
            bool ready = LodCamera.Settled && (CellDataLoader.Instance == null || CellDataLoader.Instance.IsInitialSceneReady);
            if (ready && requireNearLod)
            {
                ready = (buildings == null || buildings.IsDrawLodReadyForCapture(cam))
                    && (paths == null || paths.IsDrawLodReadyForCapture(cam))
                    && (props == null || props.IsDrawLodReadyForCapture(cam))
                    && !SplinePartLod.IsBusy;
            }
            readyFrames = ready ? readyFrames + 1 : 0;
            yield return null;
        }
    }

    // Keep Normal detail models active out to the farthest corner of any shot regardless of elevation span or player graphics settings.
    // 網点の途中の建物を写さないよう、撮影中は入れ替えを一度に済ませる。
    private void ApplyGraphicsOverrides()
    {
        if (graphicsOverridden) return;
        savedFarDistanceScale = GraphicsConfig.FarDistanceScale;
        savedPropDistanceScale = GraphicsConfig.PropDistanceScale;
        savedDetailModels = GraphicsConfig.DetailModels;
        savedBuildingFade = GraphicsConfig.BuildingFade;
        float half = ShotMeters * .5f;
        float maxCornerDist = Mathf.Sqrt(3f * half * half);
        Level shots = manifest.levels[ShotLevel];
        for (int r = 0; r < shots.rows; r++)
        for (int c = 0; c < shots.columns; c++)
        {
            float west = manifest.min_x + c * ShotMeters;
            float north = manifest.min_z + manifest.height - r * ShotMeters;
            GroundRange(west, north - ShotMeters, west + ShotMeters, north, out float low, out float high);
            float vertical = high + half - low;
            float cornerDist = Mathf.Sqrt(2f * half * half + vertical * vertical);
            if (cornerDist > maxCornerDist) maxCornerDist = cornerDist;
        }
        // ForestRenderer has the tightest Normal threshold (200 m * FarDistanceScale + half TransitionWidth), so sizing for it covers buildings and paths too.
        float requiredFarScale = Mathf.Max(2.5f, (maxCornerDist + 100f) / 200f);
        float requiredPropScale = Mathf.Max(1f, (maxCornerDist + 100f) / 1350f);
        GraphicsConfig.FarDistanceScale = Mathf.Max(savedFarDistanceScale, requiredFarScale);
        GraphicsConfig.PropDistanceScale = Mathf.Max(savedPropDistanceScale, requiredPropScale);
        GraphicsConfig.DetailModels = true;
        GraphicsConfig.BuildingFade = false;
        GraphicsConfig.ApplyDistances();
        graphicsOverridden = true;
    }

    private void RestoreGraphicsOverrides()
    {
        if (!graphicsOverridden) return;
        GraphicsConfig.FarDistanceScale = savedFarDistanceScale;
        GraphicsConfig.PropDistanceScale = savedPropDistanceScale;
        GraphicsConfig.DetailModels = savedDetailModels;
        GraphicsConfig.BuildingFade = savedBuildingFade;
        GraphicsConfig.ApplyDistances();
        graphicsOverridden = false;
    }

    private void ApplyAerialWaterMaterial()
    {
        if (waterMaterialOverridden) return;
        waterMaterialOverridden = true;
        savedWaterMaterials.Clear();
        aerialWaterClones.Clear();
        var visited = new HashSet<Renderer>();
        var clonesByOriginal = new Dictionary<Material, Material>();
        GameObject[] seaObjects;
        try { seaObjects = GameObject.FindGameObjectsWithTag("SeaObject"); }
        catch { seaObjects = Array.Empty<GameObject>(); }
        foreach (GameObject go in seaObjects)
        {
            if (go == null) continue;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !visited.Add(r)) continue;
                Material original = r.sharedMaterial;
                if (original == null || !original.HasProperty(DeepColorId)) continue;
                if (!clonesByOriginal.TryGetValue(original, out Material clone))
                {
                    clone = new Material(original) { name = original.name + " (Aerial)" };
                    clone.SetColor(DeepColorId, AerialWaterDeepColor);
                    clonesByOriginal.Add(original, clone);
                    aerialWaterClones.Add(clone);
                }
                savedWaterMaterials.Add((r, original));
                r.sharedMaterial = clone;
            }
        }
        // Keep narrow terrain-baked riverbeds consistent with cloned river surfaces, restoring the raw linear vector without gamma drift.
        savedRiverWaterColor = Shader.GetGlobalVector(RiverWaterColorId);
        Color riverColor = AerialWaterDeepColor;
        riverColor.a = savedRiverWaterColor.w;
        Shader.SetGlobalColor(RiverWaterColorId, riverColor);
    }

    private void RestoreAerialWaterMaterial()
    {
        if (!waterMaterialOverridden) return;
        waterMaterialOverridden = false;
        foreach (var (r, original) in savedWaterMaterials)
            if (r != null) r.sharedMaterial = original;
        savedWaterMaterials.Clear();
        foreach (Material clone in aerialWaterClones)
            if (clone != null) Destroy(clone);
        aerialWaterClones.Clear();
        Shader.SetGlobalVector(RiverWaterColorId, savedRiverWaterColor);
    }

    private static void DeleteFolder(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, true);
    }

    private static bool Try(Action work)
    {
        try
        {
            work();
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            Debug.LogWarning($"AerialPhotoCapture: failed to write the aerial photo: {e.Message}");
            return false;
        }
    }

    // Suppress screen-edge vignette while shooting tiles so neighboring shots do not darken into a grid at tile seams.
    private void SetVignetteSuppressed(bool suppressed)
    {
        if (suppressed)
        {
            if (vignetteOverrideVolume == null)
            {
                var go = new GameObject("AerialVignetteOverride");
                go.transform.SetParent(transform, false);
                vignetteOverrideVolume = go.AddComponent<Volume>();
                vignetteOverrideVolume.isGlobal = true;
                vignetteOverrideVolume.priority = 200f;
                vignetteOverrideProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                var vignette = vignetteOverrideProfile.Add<Vignette>(true);
                vignette.intensity.Override(0f);
                vignetteOverrideVolume.sharedProfile = vignetteOverrideProfile;
            }
            vignetteOverrideVolume.enabled = true;
        }
        else if (vignetteOverrideVolume != null)
        {
            vignetteOverrideVolume.enabled = false;
        }
    }

    private void DisposeVignetteOverride()
    {
        if (vignetteOverrideVolume != null)
        {
            vignetteOverrideVolume.sharedProfile = null;
            Destroy(vignetteOverrideVolume.gameObject);
            vignetteOverrideVolume = null;
        }
        if (vignetteOverrideProfile != null)
        {
            foreach (VolumeComponent component in vignetteOverrideProfile.components)
                if (component != null) Destroy(component);
            Destroy(vignetteOverrideProfile);
            vignetteOverrideProfile = null;
        }
    }

    // Switching or closing the city ends the capture; its tiles belong to the city it started on.
    private void BindIpc()
    {
        UnbindIpc();
        ipc = IpcClient.Instance;
        if (ipc == null) return;
        ipc.OnSessionReset += Cancel;
        ipc.OnGameEnd += Cancel;
    }

    private void UnbindIpc()
    {
        if (ipc == null) return;
        ipc.OnSessionReset -= Cancel;
        ipc.OnGameEnd -= Cancel;
        ipc = null;
    }
}
