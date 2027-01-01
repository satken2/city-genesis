using UnityEngine;

/// <summary>
/// Camera change detection state. Use Update for fetch ranges/view checks, UpdateProjection for projected LOD, and UpdatePosition for distance LOD.
/// The LOD checks also report a change when LodCamera.Version advances, because the thresholds moved.
/// </summary>
public struct LodViewState
{
    private bool initialized;
    private Vector3 position;
    private Quaternion rotation;
    private float projection, aspect;
    private int pixels;
    private bool orthographic;
    private int distanceVersion;

    /// <summary>距離だけを使う場合は向きと投影の変化を無視する。</summary>
    public bool UpdatePosition(Camera camera, float moveThreshold = 4f)
    {
        if (camera == null) return false;
        if (initialized && distanceVersion == LodCamera.Version
            && (camera.transform.position-position).sqrMagnitude < moveThreshold*moveThreshold) return false;
        initialized = true;
        position = camera.transform.position;
        distanceVersion = LodCamera.Version;
        return true;
    }

    /// <summary>
    /// For projected LOD. Check only position, FOV (orthographic size), and projection type; ignore rotation and aspect ratio.
    /// Use only one of Update / UpdatePosition / UpdateProjection per instance.
    /// </summary>
    public bool UpdateProjection(Camera camera, float moveThreshold = 4f)
    {
        if (camera == null) return false;
        float nextProjection = camera.orthographic ? camera.orthographicSize : camera.fieldOfView;
        bool changed = !initialized || distanceVersion != LodCamera.Version
            || (camera.transform.position-position).sqrMagnitude >= moveThreshold*moveThreshold
            || Mathf.Abs(projection-nextProjection) > 0.01f || orthographic != camera.orthographic;
        if (!changed) return false;
        initialized = true;
        position = camera.transform.position;
        projection = nextProjection;
        orthographic = camera.orthographic;
        distanceVersion = LodCamera.Version;
        return true;
    }

    // 視野に入った建物と、操作が止まった後の接写は、位置が同じでも再判定する。
    public bool UpdateDetail(Camera camera)
    {
        if (camera == null) return false;
        bool changed = Update(camera, DrawLodConfig.REEVALUATE_CAMERA_MOVE_DISTANCE) || distanceVersion != LodCamera.Version;
        distanceVersion = LodCamera.Version;
        return changed;
    }

    public bool Update(Camera camera, float moveThreshold = 4f)
    {
        if (camera == null) return false;
        float nextProjection = camera.orthographic ? camera.orthographicSize : camera.fieldOfView;
        bool changed = !initialized || (camera.transform.position-position).sqrMagnitude >= moveThreshold*moveThreshold
            || Quaternion.Angle(rotation, camera.transform.rotation) >= 1f
            || Mathf.Abs(projection-nextProjection) > 0.01f || Mathf.Abs(aspect-camera.aspect) > 0.001f
            || pixels != camera.pixelHeight || orthographic != camera.orthographic;
        if (!changed) return false;
        initialized = true;
        position = camera.transform.position;
        rotation = camera.transform.rotation;
        projection = nextProjection;
        aspect = camera.aspect;
        pixels = camera.pixelHeight;
        orthographic = camera.orthographic;
        return true;
    }
}

/// <summary>
/// カメラの実際の移動・回転・ズームから、詳細を作り始めてよいかを全生成器で共有する。
/// セルの入れ替えとは独立に、減速や静止だけでも再評価を起こす。
/// </summary>
public static class LodCamera
{
    private const float FastScreensPerSecond = .65f;
    public const float StreetHeight = 20f;
    private const double FastHoldSeconds = .15;
    private const double SettleSeconds = .4;
    private static readonly Plane[] planes = new Plane[6];
    private static Camera source;
    private static Vector3 position;
    private static Quaternion rotation;
    private static float aspect;
    private static double lastMotion, lastFast;
    private static int revision;
    public static int Version => unchecked(GraphicsConfig.DistanceVersion + revision);
    public static bool Fast { get; private set; }
    // 高速移動前に近景だった範囲を、個々の木の状態を持たずに判定する。
    public static Vector3 FastStartPosition { get; private set; }
    public static bool Settled { get; private set; } = true;
    public static bool Orthographic { get; private set; }
    public static float Projection { get; private set; } = Mathf.Tan(30f * Mathf.Deg2Rad);
    /// <summary>Camera height above the ground or the water (m).</summary>
    public static float Height { get; private set; } = float.PositiveInfinity;
    /// <summary>Whether the camera looks from about street level, as when walking or riding. Other cameras stay higher.</summary>
    public static bool Street => !Orthographic && Height < StreetHeight;

    public static void Reset()
    {
        source = null;
        Projection = Mathf.Tan(30f * Mathf.Deg2Rad);
        Orthographic = false;
        Height = float.PositiveInfinity;
        Fast = false;
        Settled = true;
        lastMotion = lastFast = double.NegativeInfinity;
        revision++;
    }

    public static void Sample(Camera camera, double now, float deltaTime, bool loading)
    {
        if (camera == null) return;
        Vector3 next = camera.transform.position;
        Quaternion orientation = camera.transform.rotation;
        float projection = DrawLodEvaluator.GetTanHalfFov(camera);
        bool first = source == null || source != camera;
        bool changed = first || next != position || !orientation.Equals(rotation) || camera.aspect != aspect
            || projection != Projection || camera.orthographic != Orthographic;
        if (changed) Height = next.y - Utils.GetPathSurfaceHeight(next);
        if (first || loading)
        {
            lastMotion = lastFast = double.NegativeInfinity;
        }
        else if (changed)
        {
            // 画面の縦幅を単位にする。地面すれすれでは歩行程度の速度で高速扱いにしない。
            bool street = !camera.orthographic && Height < StreetHeight;
            float span = camera.orthographic ? projection : projection * Mathf.Max(StreetHeight, Height);
            float pan = Vector3.Distance(next, position) / (2f * span);
            // 微小な回転が続くときも停止と取り違えないよう、視線の差から角度を求める。
            float chord = (rotation * Vector3.forward - orientation * Vector3.forward).magnitude;
            float turn = 2f * Mathf.Asin(Mathf.Min(1f, chord * .5f)) * Mathf.Rad2Deg / Mathf.Max(1f, camera.fieldOfView);
            float zoom = Orthographic != camera.orthographic ? 1f : Mathf.Abs(projection - Projection) / projection;
            // 歩く目線では首を振っても周りの同じ物を見るだけで、歩き続けても必要な物は近くに限られる。向きの変化と歩く速さでは生成を待たせない。
            float speed = Mathf.Max(pan, Mathf.Max(street ? 0f : turn, zoom)) / Mathf.Max(.001f, deltaTime);
            if (speed > (street ? FastScreensPerSecond : .001f)) lastMotion = now;
            if (speed >= FastScreensPerSecond)
            {
                if (!Fast) FastStartPosition = position;
                lastFast = now;
            }
        }
        if (changed)
        {
            source = camera;
            position = next;
            rotation = orientation;
            Projection = projection;
            Orthographic = camera.orthographic;
            aspect = camera.aspect;
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
        }

        bool fast = now - lastFast < FastHoldSeconds;
        bool settled = now - lastMotion >= SettleSeconds;
        if (first || Fast != fast || Settled != settled) revision++;
        Fast = fast;
        Settled = settled;
    }

    public static bool InView(Vector3 center, float radius) => BoundsInView(new Bounds(center, Vector3.one * (2f * radius)));

    public static bool BoundsInView(Bounds bounds) => source == null || GeometryUtility.TestPlanesAABB(planes, bounds);
}
