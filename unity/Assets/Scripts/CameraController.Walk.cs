using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// Walking through the city at eye height, entered by zooming in beyond the lowest height of the overhead camera. The camera then swings down around
/// the place under the cursor (<see cref="StreetDescent"/>) as far as the wheel is turned. Turned on, it drops to the ground there and walking starts;
/// left alone, it swings back. Zooming out while walking, or Esc, rises above the walker.
/// Buildings are solid; everything else can be walked through. Platforms are left only where they are about level with their surroundings;
/// stations have entrances for the rest (<see cref="StationGates"/>).
/// </summary>
public partial class CameraController
{
    public const float EyeHeight = 1.6f;
    private const float WalkSpeed = 2.5f, RunSpeed = 8f;
    private const float WalkFieldOfView = 65f, WalkNearClip = .1f;      // As inside vehicles.
    private const float BodyRadius = .3f, BodyBottom = .5f, BodyTop = 1.75f;
    private const float StepHeight = 1f, DropProbe = 3f, FallSpeed = 6f;
    private const float RoadColliderLift = RoadPartHeights.COLLIDER_ABOVE_SPLINE - RoadPartHeights.BODY_ABOVE_SPLINE;
    private const float WallGap = .02f;
    private const float PlatformSnap = 2f;         // From the picking strip under a platform to its surface, and a little beyond its edge.

    private const float SwingNotches = 4f;         // Wheel notches from the lowest height to the drop.
    private const float WheelRest = .2f;           // A wheel spun from afar stops at the lowest height; only a new turn goes on.
    private const float SwingPatience = .6f;       // Seconds without the wheel before swinging back.
    private const float SwingBackSeconds = .5f, SwingSharpness = 12f, MoveSeconds = .7f;
    private const float LowestSlack = .5f;
    private const float RisePitchMin = 35f, RisePitchMax = 70f;
    private const float FrontStreetReach = 15f, FrontStandOff = 1.6f, FrontWithoutStreet = 3f;

    // Windows used on foot, kept even when the player hides the UI: the clicked vehicle and the signs of a station.
    private static readonly string[] WalkWindowTypes = { "vehicle_detail", StationGates.WindowType };

    private enum WalkMode { Off, Swinging, Dropping, Walking, Rising }
    private WalkMode walkMode;
    private StreetDescent descent;
    private CameraPose moveHigh;                   // Upper end of the drop or the rise.
    private CameraPose moveLow;
    private float moveTime;
    private float swing, swingTarget;              // 0 at the overhead view, 1 at the drop.
    private float lastWheelTime = float.NegativeInfinity;
    private Vector3 walkFeet;                      // While swinging and dropping, where the walker will stand.
    private PlatformDecks.Deck walkPlatform;       // Platform stood on. Its path may since have been drawn again with other decks.
    private Vector3 walkPlatformAlong;
    private float overheadPitch, overheadFieldOfView, overheadNearClip;
    private static readonly RaycastHit[] walkHits = new RaycastHit[32];

    public bool IsWalkMode => walkMode != WalkMode.Off;

    /// <summary>Someone on foot, past the way down. platform is the one they stand on, or null.</summary>
    public static bool TryGetWalker(out Vector3 feet, out PlatformDecks.Deck platform)
    {
        bool walking = Instance != null && Instance.walkMode == WalkMode.Walking;
        feet = walking ? Instance.walkFeet : default;
        platform = walking ? Instance.walkPlatform : null;
        return walking;
    }

    /// <summary>Start walking at a place straight away, after getting out of a vehicle. False when walking is not possible now.</summary>
    public bool StartWalk(Vector3 feet, float yaw)
    {
        if (IsWalkMode || !CanStartCameraMode()) return false;
        if (cam == null) cam = GetComponent<Camera>();
        ReleaseCamera();
        CancelCameraGestures();
        overheadPitch = (RisePitchMin + RisePitchMax) * .5f;
        overheadFieldOfView = cam.fieldOfView;
        overheadNearClip = cam.nearClipPlane;
        cam.fieldOfView = WalkFieldOfView;
        cam.nearClipPlane = WalkNearClip;
        walkMode = WalkMode.Walking;
        WalkTo(feet, yaw);
        RefreshCameraModePresentation();
        return true;
    }

    /// <summary>Carry the walker to another place.</summary>
    public void WalkTo(Vector3 feet, float yaw)
    {
        if (walkMode != WalkMode.Walking) return;
        walkFeet = feet;
        walkPlatform = null;
        ApplyPose(new CameraPose(feet + Vector3.up * EyeHeight, yaw, 0f));
        ResetLookAngles();
        currentHeight = transform.position.y;
        ViewCut.Play();
        CameraCellChecker.Instance?.ResetViewState();
    }

    /// <summary>
    /// The walker, from the moment the place is chosen. Loading the surroundings from here rather than from the point looked at, which is often
    /// beyond the horizon, also gets the street ready before the camera arrives.
    /// </summary>
    public static bool TryGetWalkCenter(out Vector3 center)
    {
        bool walking = Instance != null && Instance.IsWalkMode;
        center = walking ? Instance.walkFeet : default;
        return walking;
    }

    /// <summary>Leave at once, for whatever takes the camera next.</summary>
    public void StopWalkMode()
    {
        if (!IsWalkMode) return;
        ApplyPose(walkMode == WalkMode.Swinging || walkMode == WalkMode.Dropping ? descent.start : OverheadPose());
        EndWalkMode();
    }

    private void EndWalkMode()
    {
        walkMode = WalkMode.Off;
        cameraModeExitFrame = Time.frameCount;
        cam.fieldOfView = overheadFieldOfView;
        cam.nearClipPlane = overheadNearClip;
        currentHeight = transform.position.y;
        CancelCameraGestures();
        RefreshCameraModePresentation();
        CameraCellChecker.Instance?.ResetViewState();
    }

    /// <summary>Start swinging down when the wheel is turned at the lowest height. False when the wheel should do nothing here.</summary>
    private bool TryStartSwing(float scroll, bool wheelRested)
    {
        if (scroll <= 0f || !wheelRested || isTopDownMode || !CanStartCameraMode()) return false;
        if (transform.position.y - Utils.GetPathSurfaceHeight(transform.position) > LowestHeight + LowestSlack) return false;
        if (!TryFindLanding(out Vector3 feet, out float heading)) return false;
        CancelCameraGestures();
        Vector3 euler = transform.rotation.eulerAngles;
        var start = new CameraPose(transform.position, euler.y, NormalizePitchAngle(euler.x));
        descent = new StreetDescent(start, feet + Vector3.up * EyeHeight, heading);
        walkFeet = feet;
        walkPlatform = null;
        overheadPitch = Mathf.Clamp(start.pitch, RisePitchMin, RisePitchMax);
        overheadFieldOfView = cam.fieldOfView;
        overheadNearClip = cam.nearClipPlane;
        swing = swingTarget = 0f;
        walkMode = WalkMode.Swinging;
        TurnSwing(scroll);
        CameraCellChecker.Instance?.ResetViewState();
        return true;
    }

    private void TurnSwing(float scroll) => swingTarget = Mathf.Clamp01(swingTarget + scroll / SwingNotches);

    private void HandleWalkMode()
    {
        float deltaTime = Time.deltaTime;
        float scroll = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject() ? 0f : InputUtil.ScrollY;
        if (scroll != 0f) lastWheelTime = Time.unscaledTime;
        switch (walkMode)
        {
            case WalkMode.Swinging:
                // Any other operation means the player is not going down.
                bool otherInput = InputUtil.AnyKeyDown || InputUtil.LeftMouseWasPressedThisFrame || InputUtil.RightMouseWasPressedThisFrame;
                if (otherInput) lastWheelTime = float.NegativeInfinity;
                if (scroll != 0f) TurnSwing(scroll);
                else if (Time.unscaledTime - lastWheelTime > SwingPatience) swingTarget = Mathf.MoveTowards(swingTarget, 0f, deltaTime / SwingBackSeconds);
                swing = Mathf.Lerp(swing, swingTarget, 1f - Mathf.Exp(-SwingSharpness * deltaTime));
                if (swingTarget >= 1f) BeginMove(WalkMode.Dropping, descent.Swing(swing), descent.landing);
                else if (swingTarget <= 0f && swing < .002f)
                {
                    ApplyPose(descent.start);
                    EndWalkMode();
                }
                else ApplyPose(descent.Swing(swing));
                break;
            case WalkMode.Dropping:
                if (!Move(deltaTime, true)) break;
                walkMode = WalkMode.Walking;
                ResetLookAngles();
                break;
            case WalkMode.Walking:
                if (scroll < 0f || InputUtil.KeyWasPressedThisFrame(Key.Escape))
                {
                    Vector3 euler = transform.rotation.eulerAngles;
                    BeginMove(WalkMode.Rising, OverheadPose(), new CameraPose(transform.position, euler.y, NormalizePitchAngle(euler.x)));
                }
                else Walk(deltaTime);
                break;
            case WalkMode.Rising:
                if (Move(deltaTime, false)) EndWalkMode();
                break;
        }
        currentHeight = transform.position.y;
    }

    private void BeginMove(WalkMode mode, CameraPose high, CameraPose low)
    {
        walkMode = mode;
        moveHigh = high;
        moveLow = low;
        moveTime = 0f;
        cam.nearClipPlane = WalkNearClip;
        RefreshCameraModePresentation();
    }

    /// <summary>Advance the drop or the rise. True once it has arrived.</summary>
    private bool Move(float deltaTime, bool down)
    {
        moveTime = Mathf.Min(1f, moveTime + deltaTime / MoveSeconds);
        float t = down ? moveTime : 1f - moveTime;
        ApplyPose(StreetDescent.Between(moveHigh, moveLow, t));
        cam.fieldOfView = Mathf.Lerp(overheadFieldOfView, WalkFieldOfView, t);
        return moveTime >= 1f;
    }

    /// <summary>Looking down at the walker from the lowest height, in the direction they face.</summary>
    private CameraPose OverheadPose()
    {
        float yaw = transform.eulerAngles.y;
        Vector3 position = walkFeet - StreetDescent.Direction(yaw, overheadPitch) * (LowestHeight / Mathf.Sin(overheadPitch * Mathf.Deg2Rad));
        position = ClampToCityBoundary(position);
        position.y = Mathf.Max(position.y, Utils.GetPathSurfaceHeight(position) + LowestHeight);
        return new CameraPose(position, yaw, overheadPitch);
    }

    private void ApplyPose(CameraPose pose) => transform.SetPositionAndRotation(pose.position, Quaternion.Euler(pose.pitch, pose.yaw, 0f));

    /// <summary>
    /// The road or ground under the cursor, keeping the direction of the view. For a building, whose roof covers most of what is seen from above,
    /// the street in front of it, facing it.
    /// </summary>
    private bool TryFindLanding(out Vector3 feet, out float heading)
    {
        heading = transform.eulerAngles.y;
        Ray ray = cam.ScreenPointToRay(InputUtil.MousePosition);
        Vector3? ground = GetGroundPosition();
        feet = ground ?? default;
        float nearest = ground.HasValue ? Vector3.Distance(ray.origin, feet) : float.PositiveInfinity;
        bool found = ground.HasValue;
        Collider building = null, path = null;
        foreach (RaycastHit hit in Physics.RaycastAll(ray, GetGroundRaycastDistance(), Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            bool isBuilding = hit.collider.CompareTag("BuildingObject");
            if (hit.distance >= nearest || !isBuilding && !hit.collider.CompareTag("PathObject")) continue;
            nearest = hit.distance;
            found = true;
            building = isBuilding ? hit.collider : null;
            path = isBuilding ? null : hit.collider;
            feet = hit.point;
            if (!isBuilding) feet.y -= RoadColliderLift;
        }
        if (!found) return false;
        if (building != null) FindFrontStreet(building, ref feet, ref heading);
        else if (path != null && path.TryGetComponent(out ObjectIdInfo info) && PlatformDecks.TryNearest(feet, PlatformSnap, out var deck, out Vector3 place)
            && deck.path == info.id) feet = place;
        feet.y = WalkSurface(feet, out _, out _);
        return !IsOverWater(feet);
    }

    private static void FindFrontStreet(Collider building, ref Vector3 feet, ref float heading)
    {
        var data = building.TryGetComponent(out ObjectIdInfo info) ? BuildingManager.Instance?.GetBuildingSummary(info.id) : null;
        var center = data?.centerPointArray;
        if (center == null || center.Length < 2) return;
        var footprint = BuildingMeshUtils.GetFootprint(data);
        if (footprint == null || footprint.Length < 3) return;
        var origin = new Vector2(center[0], center[1]);
        Vector2 a = footprint[0] + origin, b = footprint[1] + origin, along = (b - a).normalized;
        Vector2 at = a + along * Mathf.Clamp(Vector2.Dot(new Vector2(feet.x, feet.z) - a, along), 0f, (b - a).magnitude);
        var outward = new Vector3(along.y, 0f, -along.x);
        var front = new Vector3(at.x, 0f, at.y);
        float distance = FrontWithoutStreet;
        for (float d = 0f; d <= FrontStreetReach; d += .5f)
        {
            Vector3 p = front + outward * d;
            p.y = Utils.GetPathSurfaceHeight(p);
            if (!TryGetRoadSurface(p, out _)) continue;
            distance = d + FrontStandOff;
            break;
        }
        feet = front + outward * distance;
        feet.y = Utils.GetPathSurfaceHeight(feet);
        heading = Mathf.Atan2(-outward.x, -outward.z) * Mathf.Rad2Deg;
    }

    private void Walk(float deltaTime)
    {
        ApplyMouseLook();
        Vector3 input = new Vector3(GetAxisRawHorizontal(), 0f, GetAxisRawVertical());
        if (input != Vector3.zero)
        {
            bool run = InputUtil.KeyPressed(Key.LeftShift) || InputUtil.KeyPressed(Key.RightShift);
            Vector3 step = Quaternion.Euler(0f, lookYaw, 0f) * input.normalized * ((run ? RunSpeed : WalkSpeed) * deltaTime);
            Vector3 next = ClampToCityBoundary(SlideAlongBuildings(walkFeet, step));
            if (!CanStep(next) && walkPlatform != null) next = walkFeet + Vector3.Project(step, walkPlatformAlong);
            if (CanStep(next)) walkFeet = next;
        }
        float surface = WalkSurface(walkFeet, out PlatformDecks.Deck platform, out Vector3 along);
        // A platform disappears for a moment while its path is drawn again.
        if (platform == null && walkPlatform != null && !PlatformDecks.IsShown(walkPlatform.path) && IsPathActive(walkPlatform.path)) surface = walkFeet.y;
        else
        {
            walkPlatform = platform;
            walkPlatformAlong = along;
        }
        walkFeet.y = Mathf.MoveTowards(walkFeet.y, surface, FallSpeed * deltaTime);
        transform.position = walkFeet + Vector3.up * EyeHeight;
    }

    /// <summary>Nobody steps onto water, or off a platform that is more than a step above or below its surroundings.</summary>
    private bool CanStep(Vector3 next)
    {
        if (IsOverWater(next)) return false;
        if (walkPlatform == null) return true;
        float surface = WalkSurface(next, out PlatformDecks.Deck platform, out _);
        return platform != null || Mathf.Abs(surface - walkFeet.y) <= StepHeight;
    }

    private static bool IsPathActive(int path)
    {
        var paths = FindAnyObjectByType<PathManager>();
        return paths != null && paths.GetPathData(path)?.status == Constants.STATUS_ACTIVE;
    }

    /// <summary>Whether someone here would stand on water. Only a bridge or a platform leads over it.</summary>
    private static bool IsOverWater(Vector3 feet)
        => Utils.IsOnWater(feet.x, feet.z, Utils.GetGroundHeight(feet), out float level)
            && WalkSurface(feet, out PlatformDecks.Deck platform, out _) <= level && platform == null;

    /// <summary>
    /// Height to stand at: the road or platform within a step above or a drop below the feet, or else the ground. Under the ground, only platforms can
    /// be stood on.
    /// </summary>
    private static float WalkSurface(Vector3 feet, out PlatformDecks.Deck platform, out Vector3 along)
    {
        float surface = Utils.GetPathSurfaceHeight(feet);
        if (TryGetRoadSurface(feet, out float road)) surface = Mathf.Max(surface, road);
        if (PlatformDecks.TryStand(feet, StepHeight, DropProbe, out platform, out float deck, out along)
            && (deck >= surface || surface > feet.y + StepHeight)) return deck;
        platform = null;
        return surface;
    }

    private static bool TryGetRoadSurface(Vector3 feet, out float height)
    {
        height = float.NegativeInfinity;
        int count = Physics.RaycastNonAlloc(feet + Vector3.up * StepHeight, Vector3.down, walkHits, StepHeight + DropProbe,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (walkHits[i].collider.CompareTag("PathObject")) height = Mathf.Max(height, walkHits[i].point.y - RoadColliderLift);
        return height > float.NegativeInfinity;
    }

    /// <summary>Move by step, turning along the walls in the way.</summary>
    private static Vector3 SlideAlongBuildings(Vector3 feet, Vector3 step)
    {
        // Two turns are enough for a corner.
        for (int turn = 0; turn < 3 && step.sqrMagnitude > 1e-8f; turn++)
        {
            float length = step.magnitude, free = length;
            Vector3 direction = step / length, normal = Vector3.zero;
            int count = Physics.CapsuleCastNonAlloc(feet + Vector3.up * (BodyBottom + BodyRadius), feet + Vector3.up * (BodyTop - BodyRadius), BodyRadius,
                direction, walkHits, length + WallGap, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                // A wall already touched at the start is reported at distance 0 without a usable normal; let the walker out of it.
                if (walkHits[i].distance <= 0f || !walkHits[i].collider.CompareTag("BuildingObject")) continue;
                float reach = Mathf.Max(0f, walkHits[i].distance - WallGap);
                if (reach >= free) continue;
                free = reach;
                normal = new Vector3(walkHits[i].normal.x, 0f, walkHits[i].normal.z).normalized;
            }
            feet += direction * free;
            if (normal == Vector3.zero) break;
            step = Vector3.ProjectOnPlane(direction * (length - free), normal);
        }
        return feet;
    }
}
