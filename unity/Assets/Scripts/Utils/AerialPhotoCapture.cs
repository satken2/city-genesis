using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Aerial photo of the city rectangle for the UI's 2D map and the mayor's office wall map, written to
/// <user folder>/aerial/<save id>/ as a JPEG tile pyramid. Level 0 is 1 m per pixel and each level halves the resolution.
/// Every level is cut into TileSize tiles numbered from the north-west (`<level>/<column>_<row>.jpg`) with edge tiles cropped
/// to the city, so the last level is a single tile of the whole city. manifest.json lists each level's size.
///
/// Each shot is one level-1 tile taken by Camera.main with the top-down orthographic projection of CameraController's top-down mode,
/// which keeps streaming and draw LOD working as they do for the player. Shots run in quadtree order and every parent is reduced
/// from its four children as soon as they exist, so only a few tiles stay in memory and no level is decoded from JPEG again.
/// LoadingOverlay covers the screen meanwhile. The previous photo is replaced only after every tile is written.
/// </summary>
public sealed class AerialPhotoCapture : MonoBehaviour
{
    public const int TileSize = 512;
    private const int ShotLevel = 1;
    private const int ShotMeters = TileSize << ShotLevel;
    private const int JpegQuality = 50;
    private const float ReadyTimeoutSeconds = 15f;
    private const int ReadyFrames = 3;
    private const string FolderName = "aerial";
    private const string ManifestName = "manifest.json";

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
        public int meters_per_pixel, width, height, columns, rows;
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
    private int shotsDone, shotsTotal;
    private Manifest manifest;
    private string partialFolder;
    private Camera cam;
    private TerrainManager terrain;
    private UniversalRenderPipelineAsset pipeline;
    private float savedShadowDistance;
    private IpcClient ipc;

    private bool Stopped => cancelRequested || failed;

    public static AerialPhotoCapture Ensure()
    {
        if (Instance == null) new GameObject("AerialPhotoCapture").AddComponent<AerialPhotoCapture>();
        return Instance;
    }

    private void Awake() { Instance = this; }

    private void OnDestroy()
    {
        // The pipeline asset outlives play mode in the editor, so never leave the widened shadow distance behind.
        if (capturing && pipeline != null) pipeline.shadowDistance = savedShadowDistance;
        if (capturing) WeatherController.Instance?.SetAerialLook(false);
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

    /// <summary>The single coarsest tile showing the whole city, or null when the save has no photo. The caller destroys it.</summary>
    public static Texture2D LoadOverview(string saveId)
    {
        string folder = FolderFor(saveId);
        if (folder == null) return null;
        try
        {
            var stored = JsonConvert.DeserializeObject<Manifest>(File.ReadAllText(Path.Combine(folder, ManifestName)));
            if (stored?.levels == null || stored.levels.Count == 0) return null;
            byte[] bytes = File.ReadAllBytes(TilePath(folder, stored.levels.Count - 1, 0, 0));
            var texture = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "AerialOverview" };
            if (texture.LoadImage(bytes)) return texture;
            Destroy(texture);
        }
        catch (Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException) { }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException)
        {
            Debug.LogWarning($"AerialPhotoCapture: failed to read the aerial overview: {e.Message}");
        }
        return null;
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
        pipeline = UniversalRenderPipeline.asset;
        savedShadowDistance = pipeline != null ? pipeline.shadowDistance : 0f;
        var camPos = cam.transform.position;
        var camRot = cam.transform.rotation;
        bool camOrthographic = cam.orthographic;
        float camSize = cam.orthographicSize, camFov = cam.fieldOfView, camNear = cam.nearClipPlane, camFar = cam.farClipPlane;

        InteriorMode.Instance?.SetSuspended(true);
        WeatherController.Instance?.SetAerialLook(true);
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
            Level shots = manifest.levels[ShotLevel];
            shotsTotal = shots.columns * shots.rows;
            shotsDone = 0;
            ipc?.EmitAerialProgress(shotsDone, shotsTotal);
            cam.orthographic = true;
            cam.orthographicSize = ShotMeters * .5f;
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
        if (pipeline != null) pipeline.shadowDistance = savedShadowDistance;
        InteriorMode.Instance?.SetSuspended(false);
        // Keep the cover until the view the player returns to has streamed back in.
        yield return WaitUntilReady(stoppable: false);

        WeatherController.Instance?.SetAerialLook(false);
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
        for (int w = width, h = height, scale = 1; ; w = (w + 1) / 2, h = (h + 1) / 2, scale *= 2)
        {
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

        yield return WaitUntilReady(stoppable: true);
        if (Stopped) yield break;

        Color32[] shot = CaptureShot();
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
                Array.Copy(shot, (ShotMeters - 1 - (j * TileSize + y)) * ShotMeters + i * TileSize, tile.Pixels, (tile.Height - 1 - y) * tile.Width, tile.Width);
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
            texture = CameraCaptureUtil.CaptureTexture(cam, ShotMeters, ShotMeters);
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
    /// Wait until the camera has settled and every streaming and generation job for its view has finished, as the visit transition does.
    /// A timeout keeps one stuck job from blocking the capture.
    /// </summary>
    private IEnumerator WaitUntilReady(bool stoppable)
    {
        yield return null;
        float deadline = Time.unscaledTime + ReadyTimeoutSeconds;
        int readyFrames = 0;
        while (readyFrames < ReadyFrames && Time.unscaledTime < deadline
            && GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted())
        {
            if (stoppable && Stopped) yield break;
            bool ready = LodCamera.Settled && (CellDataLoader.Instance == null || CellDataLoader.Instance.IsInitialSceneReady);
            readyFrames = ready ? readyFrames + 1 : 0;
            yield return null;
        }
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
