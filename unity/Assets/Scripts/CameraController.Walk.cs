using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Walking through the city at eye height. The player first clicks where to start, with the ordinary camera controls still available,
/// and returns to the view they left when done. Buildings are solid; everything else can be walked through.
/// </summary>
public partial class CameraController
{
    [Header("歩くモード設定")]
    [SerializeField] private Sprite walkModeIcon;

    private const float EyeHeight = 1.6f, WalkSpeed = 2.5f, RunSpeed = 8f;
    private const float WalkFieldOfView = 65f, WalkNearClip = .1f;      // As inside vehicles.
    private const float BodyRadius = .3f, BodyBottom = .5f, BodyTop = 1.75f;
    private const float StepHeight = 1f, DropProbe = 3f, FallSpeed = 6f;
    private const float RoadColliderLift = RoadPartHeights.COLLIDER_ABOVE_SPLINE - RoadPartHeights.BODY_ABOVE_SPLINE;
    private const float WallGap = .02f, StartFromWall = .8f;
    private const float RoofSlope = .5f;

    private enum WalkMode { Off, Choosing, Walking }
    private WalkMode walkMode;
    private Button walkModeButton;
    private Vector3 walkFeet;
    private Vector3 walkReturnPosition;
    private Quaternion walkReturnRotation;
    private float walkReturnFieldOfView, walkReturnNearClip;
    private bool walkPressed;
    private Vector3 walkPressPosition;
    private static readonly RaycastHit[] walkHits = new RaycastHit[32];

    public bool IsWalkMode => walkMode != WalkMode.Off;

    /// <summary>Where to load the surroundings while walking: the walker rather than the point looked at, which is often beyond the horizon.</summary>
    public static bool TryGetWalkCenter(out Vector3 center)
    {
        bool walking = Instance != null && Instance.walkMode == WalkMode.Walking;
        center = walking ? Instance.walkFeet : default;
        return walking;
    }

    public void ToggleWalkMode()
    {
        // Leaving a Button selected also treats Space/arrow keys as Submit/Navigation.
        EventSystem.current?.SetSelectedGameObject(null);
        if (IsWalkMode)
        {
            StopWalkMode();
            return;
        }
        if (!CanStartCameraMode()) return;
        ReleaseCamera();
        CancelCameraGestures();
        RadialMenuController.Instance?.CloseAndCancel();
        walkPressed = false;
        walkMode = WalkMode.Choosing;
        RefreshCameraModePresentation();
    }

    public void StopWalkMode()
    {
        if (!IsWalkMode) return;
        bool walking = walkMode == WalkMode.Walking;
        walkMode = WalkMode.Off;
        cameraModeExitFrame = Time.frameCount;
        if (walking && cam != null)
        {
            transform.SetPositionAndRotation(walkReturnPosition, walkReturnRotation);
            cam.fieldOfView = walkReturnFieldOfView;
            cam.nearClipPlane = walkReturnNearClip;
            currentHeight = walkReturnPosition.y;
            CameraCellChecker.Instance?.ResetViewState();
        }
        CancelCameraGestures();
        RefreshCameraModePresentation();
    }

    /// <summary>Process one frame. False while the start is being chosen, when the ordinary camera controls run as well.</summary>
    private bool HandleWalkMode()
    {
        if (InputUtil.KeyWasPressedThisFrame(Key.Escape))
        {
            StopWalkMode();
            return true;
        }
        if (walkMode == WalkMode.Walking)
        {
            Walk(Time.deltaTime);
            return true;
        }
        if (InputUtil.LeftMouseWasPressedThisFrame)
        {
            walkPressed = EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject();
            walkPressPosition = InputUtil.MousePosition;
        }
        if (!InputUtil.LeftMouseWasReleasedThisFrame || !walkPressed) return false;
        walkPressed = false;
        // A drag moves the camera instead.
        if ((InputUtil.MousePosition - walkPressPosition).magnitude >= dragStartThreshold || !TryPickWalkStart(out Vector3 feet)) return false;
        StartWalking(feet);
        return true;
    }

    /// <summary>The road or ground under the cursor, or the foot of the wall under it. Roofs are not a place to start.</summary>
    private bool TryPickWalkStart(out Vector3 feet)
    {
        Ray ray = cam.ScreenPointToRay(InputUtil.MousePosition);
        Vector3? ground = GetGroundPosition();
        feet = ground ?? default;
        float nearest = ground.HasValue ? Vector3.Distance(ray.origin, feet) : float.PositiveInfinity;
        bool found = ground.HasValue;
        foreach (RaycastHit hit in Physics.RaycastAll(ray, GetGroundRaycastDistance(), Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            bool building = hit.collider.CompareTag("BuildingObject");
            if (hit.distance >= nearest || !building && !hit.collider.CompareTag("PathObject")) continue;
            nearest = hit.distance;
            found = !building || hit.normal.y < RoofSlope;
            feet = hit.point;
            if (building) feet += new Vector3(hit.normal.x, 0f, hit.normal.z).normalized * StartFromWall;
        }
        if (found) feet.y = WalkSurface(feet);
        return found;
    }

    private void StartWalking(Vector3 feet)
    {
        CancelCameraGestures();
        walkReturnPosition = transform.position;
        walkReturnRotation = transform.rotation;
        walkReturnFieldOfView = cam.fieldOfView;
        walkReturnNearClip = cam.nearClipPlane;
        walkMode = WalkMode.Walking;
        walkFeet = feet;
        transform.SetPositionAndRotation(feet + Vector3.up * EyeHeight, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
        cam.fieldOfView = WalkFieldOfView;
        cam.nearClipPlane = WalkNearClip;
        ResetLookAngles();
        RefreshCameraModePresentation();
        CameraCellChecker.Instance?.ResetViewState();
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
            // Only a bridge leads over water.
            bool water = Utils.IsOnWater(next.x, next.z, Utils.GetGroundHeight(next), out float level) && WalkSurface(next) <= level;
            if (!water) walkFeet = next;
        }
        walkFeet.y = Mathf.MoveTowards(walkFeet.y, WalkSurface(walkFeet), FallSpeed * deltaTime);
        transform.position = walkFeet + Vector3.up * EyeHeight;
        currentHeight = transform.position.y;
    }

    /// <summary>Height to stand at: the road within a step above or a drop below the feet, or else the ground.</summary>
    private static float WalkSurface(Vector3 feet)
    {
        float surface = Utils.GetPathSurfaceHeight(feet);
        int count = Physics.RaycastNonAlloc(feet + Vector3.up * StepHeight, Vector3.down, walkHits, StepHeight + DropProbe,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (walkHits[i].collider.CompareTag("PathObject")) surface = Mathf.Max(surface, walkHits[i].point.y - RoadColliderLift);
        return surface;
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
