using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>Ride camera placement. Left/Right are passenger seats looking out of that side; Outside follows the vehicle from behind.</summary>
public enum RideView { Driver, Left, Right, Outside }

/// <summary>One selected vehicle, hiding which manager moves it. Rendering only; never changes city state.</summary>
public abstract class RideTarget
{
    /// <summary>False once the vehicle has left the scene, such as a car entering its destination.</summary>
    public abstract bool Alive { get; }

    /// <summary>False for vehicles carrying only cargo, which offer the driver's view but no passenger seats.</summary>
    public abstract bool HasSeats { get; }

    /// <summary>Pose of the body being ridden (+Z forward). For trains, the leading car, available only while boarded.</summary>
    public abstract bool TryGetPose(out Vector3 position, out Quaternion rotation);

    /// <summary>Eye position in body space for the driver and seat views of a vehicle without a cabin model. False until the body is rendered.</summary>
    public abstract bool TryGetEye(RideView view, out Vector3 eye);

    /// <summary>Vehicle-specific fields of vehicle:state.</summary>
    public abstract void Describe(Dictionary<string, object> state);

    /// <summary>Name of the cabin model (<see cref="RideCabin"/>) shown instead of the body in the driver and seat views, if it exists.</summary>
    public virtual string Cabin => null;

    /// <summary>Rendered body that the cabin model replaces.</summary>
    public virtual GameObject Body => null;

    /// <summary>Crowding (0-1) of the cabin, and the seed fixing who sits where until everyone gets off.</summary>
    public virtual void GetCrowding(out float crowding, out int seed) { crowding = 0; seed = 0; }

    public virtual void Selected() { }
    public virtual void Deselected() { }
    public virtual bool Board() => true;
    public virtual void Leave() { if (IsManual) SetManual(false); }

    /// <summary>Control family reported to the vehicle panel ("path" for cars/transit, "air" for aircraft, "sea" for ships).</summary>
    public virtual string ControlKind => "path";
    /// <summary>Whether manual control is currently active on this vehicle.</summary>
    public virtual bool IsManual => false;
    /// <summary>True for aircraft in manual mode, where driver right-drag turns the heading directly like fly mode.</summary>
    public virtual bool SteersWithLook => false;
    /// <summary>Whether A/D set the turn signal in manual mode, by which the vehicle picks its branches.</summary>
    public virtual bool CanSignal => false;
    /// <summary>Turn signal: -1 left, 0 off, 1 right. The vehicle switches it off after the turn.</summary>
    public virtual int Signal { get => 0; set { } }
    /// <summary>Short English caption shown in ModeTextDisplay while riding, or empty when none.</summary>
    public virtual string RideCaption => "";
    public virtual void SetManual(bool enabled) { }
    public virtual void UpdateManual(float dt, Camera viewCamera) { }
    public virtual void ApplyManualLookDelta(float deltaYaw) { }

    /// <summary>
    /// Load of one run whose daily average is known. The core has no load per run, so runs vary within ±20% of the average;
    /// keys identify the run, which keeps its load until people get on or off.
    /// </summary>
    protected static int RunLoad(float average, float capacity, params int[] keys)
    {
        const float Spread = .2f;
        return Mathf.FloorToInt(Mathf.Min(capacity, average * Mathf.Lerp(1 - Spread, 1 + Spread, Noise(1, keys)) + Noise(2, keys)));
    }

    /// <summary>Fixed noise in [0, 1) for a set of integers.</summary>
    private static float Noise(int salt, int[] keys)
    {
        unchecked
        {
            uint h = 0x9E3779B9u ^ (uint)salt;
            foreach (int key in keys)
            {
                h = (h ^ (uint)key) * 0x7FEB352Du;
                h = (h ^ (h >> 15)) * 0x846CA68Bu;
                h ^= h >> 16;
            }
            return (h >> 8) / (float)(1 << 24);
        }
    }

    private GameObject measured;
    private Vector3 extent;

    /// <summary>
    /// Eye just outside a road or rail body, so the opaque shell stays out of the picture. Heights follow body height:
    /// drivers and seated passengers of cars, buses, trucks, and trains sit around 3/4 of it.
    /// </summary>
    protected bool TryGetEyeOutside(GameObject body, RideView view, out Vector3 eye)
    {
        const float HeightRatio = .75f, Gap = 1f;
        eye = default;
        if (body == null) return false;
        if (measured != body)
        {
            measured = body;
            extent = Vector3.Scale(VehicleModelResolver.ModelBounds(body.transform).max, body.transform.localScale);
        }
        eye = view == RideView.Driver ? new Vector3(0, HeightRatio * extent.y, extent.z + Gap)
            : new Vector3((extent.x + Gap) * (view == RideView.Left ? -1 : 1), HeightRatio * extent.y, 0);
        return true;
    }
}

/// <summary>
/// Vehicle clicked in the 3D view: reports it to the vehicle panel (vehicle:state) and rides it with the camera on the panel's request.
/// The vehicle panel stays visible while riding even when the player hides the UI, because it switches views. Getting off goes on by foot from the nearest platform or sidewalk;
/// without one nearby, or when something else takes over, the camera stays at the current location.
/// </summary>
[DefaultExecutionOrder(100)]
public sealed class VehicleRide : MonoBehaviour
{
    private static readonly string[] PanelWindow = { "vehicle_detail" };
    private const float AlightRadius = 300f;    // How far away someone getting off may be put down (m).
    private const float StateInterval = .25f;   // Interval for checking whether vehicle:state has changed.
    // Match InteriorMode's look-around feel (MayorOfficeBuilder).
    private const float LookSensitivity = .14f;
    private const float BasePitch = 5f, MinPitch = -60f, MaxPitch = 65f;

    public static VehicleRide Instance { get; private set; }
    public static bool IsRiding => Instance != null && Instance.riding;
    /// <summary>Whether a cabin model surrounds the camera. It moves with the view, so camera motion blur would smear it.</summary>
    public static bool IsInCabin => Instance != null && Instance.cabin != null && Instance.cabin.Visible;
    public static string[] KeepWindowTypes => IsRiding ? PanelWindow : null;
    public static string RideCaption => IsRiding ? (Instance.lastCaption ?? "") : "";
    /// <summary>Turn signal of the ridden vehicle: -1 left, 0 off, 1 right.</summary>
    public static int Signal => IsRiding ? Instance.target.Signal : 0;

    private RideTarget target;
    private Dictionary<string, object> state = new() { ["alive"] = false };
    private float nextState;
    private bool riding, placed;
    private string lastCaption = "";
    private RideView view;
    private Camera cam;
    private Vector3 position;
    private Quaternion rotation = Quaternion.identity, smoothedRotation = Quaternion.identity;
    private float savedFov, savedNear;
    private float yawOffset, pitchOffset;
    private bool rotating;
    private Vector2 prevMouse;
    private readonly ChaseCamera chase = new();
    private RideCabin cabin;
    private GameObject hiddenBody;
    private IpcClient ipc;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap() => Ensure();

    public static VehicleRide Ensure()
    {
        if (Instance == null) new GameObject("VehicleRide").AddComponent<VehicleRide>();
        return Instance;
    }

    private void Awake() { Instance = this; gameObject.AddComponent<TurnSignalHud>(); }
    private void OnDestroy() { RemoveCabin(); UnbindEvents(); if (Instance == this) Instance = null; }

    public static bool TryGetLoadCenter(out Vector3 center)
    {
        center = IsRiding ? Instance.position : default;
        return IsRiding;
    }

    /// <summary>Viewpoint and horizontal view direction inside a cabin, for keeping rain and snow outside its windows even when looking up or down.</summary>
    public static bool TryGetWindowOutward(out Vector3 origin, out Vector3 outward)
    {
        if (!IsInCabin || Instance.cam == null) { origin = default; outward = default; return false; }
        origin = Instance.cam.transform.position;
        Vector3 flat = Instance.cam.transform.forward;
        flat.y = 0f;
        outward = flat.sqrMagnitude > 1e-6f ? flat.normalized : Vector3.forward;
        return true;
    }

    // ------------------------------------------------------------------
    // Selection and the panel.
    // ------------------------------------------------------------------

    public void Select(RideTarget next)
    {
        Clear();
        target = next;
        IpcClient.Instance?.EmitOpenVehiclePanel();
        EmitState(true);
        target.Selected();
    }

    /// <summary>Reply to a newly opened panel, or repeat the last state after the vehicle is gone.</summary>
    public void SendState() => EmitState(true);

    /// <summary>The panel closed, or another vehicle was selected. Get off and return the vehicle to normal traffic.</summary>
    public void Clear()
    {
        GetOff();
        Clear(true);
    }

    private void Clear(bool handOverView)
    {
        Leave(handOverView, false);
        target?.Deselected();
        target = null;
        state["alive"] = false;
    }

    private void ResetSession() => Clear(false);

    private void EmitState(bool force)
    {
        nextState = Time.unscaledTime + StateInterval;
        if (target != null)
        {
            var next = new Dictionary<string, object>
            {
                ["alive"] = target.Alive,
                ["seats"] = target.HasSeats,
                ["view"] = riding ? view.ToString().ToLowerInvariant() : null,
                ["manual"] = riding && target.IsManual,
                ["control_kind"] = target.ControlKind,
            };
            target.Describe(next);
            if (!force && Same(state, next)) return;
            state = next;
        }
        else if (!force) return;
        IpcClient.Instance?.EmitVehicleState(state);
    }

    private static bool Same(Dictionary<string, object> a, Dictionary<string, object> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var entry in b)
            if (!a.TryGetValue(entry.Key, out var value) || !Equals(value, entry.Value)) return false;
        return true;
    }

    // ------------------------------------------------------------------
    // Riding.
    // ------------------------------------------------------------------

    /// <summary>Board, or switch views while riding.</summary>
    public void Ride(string viewName)
    {
        if (target == null || !target.Alive || !Enum.TryParse(viewName, true, out RideView next)) return;
        if (!target.HasSeats && (next == RideView.Left || next == RideView.Right)) return;
        if (!riding && !Board()) return;
        view = next;
        placed = false;
        ResetLook();
        chase.Reset();
        ApplyCamera();
        RefreshCaption(true);
        EmitState(false);
        WindowUtil.BringToForeground();
    }

    /// <summary>Toggle manual control while riding. Bringing Unity forward lets WASD/RF keys work immediately after clicking the panel button.</summary>
    public void SetManual(bool enabled)
    {
        if (target == null || !target.Alive || !riding) return;
        if (target.IsManual == enabled) return;
        target.SetManual(enabled);
        if (!target.Alive)
        {
            Clear();
            return;
        }
        if (enabled && target.SteersWithLook && view == RideView.Driver)
        {
            // Fold any seat look-around offset into the vehicle heading so forward flight matches the current view.
            target.ApplyManualLookDelta(yawOffset);
            yawOffset = 0f;
        }
        else if (!enabled && target.TryGetPose(out var nextPos, out var nextRot))
        {
            bool relocated = (nextPos - position).sqrMagnitude > 25f;
            position = nextPos; rotation = nextRot;
            if (relocated)
            {
                // Returning to a scheduled route can move the vehicle across the map; snap the view and stream cells there.
                placed = false;
                chase.Reset();
                ApplyCamera();
                CameraCellChecker.Instance?.ResetViewState();
            }
        }
        RefreshCaption(true);
        EmitState(false);
        if (enabled) WindowUtil.BringToForeground();
    }

    private bool Board()
    {
        var input = InputHandler.Instance;
        if (InteriorMode.IsActive || (input != null && !input.IsNormalMode)) return false;
        CitizenFollow.Instance?.Stop(true);
        var controller = CameraController.Instance;
        if (controller != null) controller.ReleaseCamera();
        RadialMenuController.Instance?.CloseAndCancel();
        cam = Camera.main;
        if (cam == null || !target.Board()) return false;
        if (!target.TryGetPose(out position, out rotation)) { target.Leave(); return false; }
        savedFov = cam.fieldOfView; savedNear = cam.nearClipPlane;
        cam.fieldOfView = 65; cam.nearClipPlane = .1f;
        riding = true;
        lastCaption = "";
        cabin = target.Cabin != null ? RideCabin.Create(target.Cabin) : null;
        UpdatePassengers();
        TrafficClock.SetPaused(false);
        RefreshCaption(true);
        CameraCellChecker.Instance?.ResetViewState();
        return true;
    }

    /// <summary>The player gets off, or the ride is over.</summary>
    public void GetOff() => Leave(true, true);

    /// <summary>Something else takes over from the ride.</summary>
    public void Leave() => Leave(true, false);

    private void Leave(bool handOverView, bool onFoot)
    {
        if (!riding) return;
        bool wasInCabin = cabin != null && cabin.Visible;
        GameObject body = hiddenBody;
        Vector3 exitPosition = cam != null ? cam.transform.position : position;
        Quaternion exitRotation = cam != null ? cam.transform.rotation : rotation;
        riding = false;
        lastCaption = "";
        ResetLook();
        RemoveCabin();
        if (wasInCabin && body != null)
        {
            // Lift above the restored body so leaving a stationary train, bus, or ferry does not place the camera inside its hull.
            float top = exitPosition.y;
            foreach (var r in body.GetComponentsInChildren<Renderer>(true))
                if (r.enabled) top = Mathf.Max(top, r.bounds.max.y);
            exitPosition.y = Mathf.Max(exitPosition.y, top + 1.5f);
        }
        target?.Leave();
        if (cam != null)
        {
            cam.fieldOfView = savedFov; cam.nearClipPlane = savedNear;
            bool walking = onFoot && CameraController.Instance != null && Alighting.TryFind(position, AlightRadius, out Vector3 feet)
                && CameraController.Instance.StartWalk(feet, exitRotation.eulerAngles.y);
            if (handOverView && !walking && CameraController.Instance != null)
            {
                exitPosition = CameraController.Instance.ClampToCityBoundary(exitPosition);
                exitPosition.y = Mathf.Max(exitPosition.y, Utils.GetPathSurfaceHeight(exitPosition) + 2f);
                CameraController.Instance.SetView(exitPosition, exitRotation);
            }
        }
        CameraController.Instance?.RefreshCameraModePresentation();
        CameraCellChecker.Instance?.ResetViewState();
        EmitState(false);
    }

    private void Update()
    {
        BindEvents();
        if (target == null) return;
        if (GameStateManager.Instance == null || !GameStateManager.Instance.IsGameStarted()) { ResetSession(); return; }
        if (riding && CitizenFollow.IsFollowing) Leave();
        else if (riding && (!target.Alive || (Application.isFocused && InputUtil.KeyWasPressedThisFrame(Key.Escape)))) GetOff();
        if (!target.Alive)
        {
            EmitState(false);
            Clear();
            return;
        }
        if (riding && view != RideView.Outside) HandleLookAround();
        if (riding && target.IsManual)
        {
            HandleSignal();
            target.UpdateManual(Time.deltaTime * TrafficClock.Scale, cam);
            RefreshCaption(false);
        }
        if (Time.unscaledTime >= nextState) { EmitState(false); UpdatePassengers(); }
    }

    /// <summary>A/D work like the lever: pressing the side that is already on switches it off.</summary>
    private void HandleSignal()
    {
        if (!Application.isFocused || !target.CanSignal) return;
        int side = InputUtil.KeyWasPressedThisFrame(Key.A) || InputUtil.KeyWasPressedThisFrame(Key.LeftArrow) ? -1
            : InputUtil.KeyWasPressedThisFrame(Key.D) || InputUtil.KeyWasPressedThisFrame(Key.RightArrow) ? 1 : 0;
        if (side != 0) target.Signal = target.Signal == side ? 0 : side;
    }

    private void RefreshCaption(bool force)
    {
        string next = riding && target != null ? (target.RideCaption ?? "") : "";
        if (!force && next == lastCaption) return;
        lastCaption = next;
        CameraController.Instance?.RefreshCameraModePresentation();
    }

    private void ResetLook()
    {
        yawOffset = 0f;
        pitchOffset = 0f;
        rotating = false;
    }

    /// <summary>Right-drag look-around from the current seat, matching InteriorMode's sensitivity and pitch limits.</summary>
    private void HandleLookAround()
    {
        if (!Application.isFocused) { rotating = false; return; }
        if (InputUtil.RightMouseWasPressedThisFrame)
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) { rotating = false; return; }
            rotating = true;
            prevMouse = InputUtil.MousePosition;
        }
        if (InputUtil.RightMouseWasReleasedThisFrame || !InputUtil.RightMouseIsPressed) { rotating = false; return; }
        if (!rotating) return;

        Vector2 current = InputUtil.MousePosition;
        Vector2 delta = current - prevMouse;
        prevMouse = current;
        if (delta.sqrMagnitude < 1e-4f) return;

        float deltaYaw = delta.x * LookSensitivity;
        if (target != null && target.IsManual && target.SteersWithLook && view == RideView.Driver)
        {
            target.ApplyManualLookDelta(deltaYaw);
        }
        else
        {
            yawOffset += deltaYaw;
        }
        bool flyLook = target != null && target.IsManual && target.SteersWithLook;
        float minP = flyLook ? -85f : MinPitch;
        float maxP = flyLook ? 85f : MaxPitch;
        pitchOffset = Mathf.Clamp(BasePitch + pitchOffset - delta.y * LookSensitivity, minP, maxP) - BasePitch;
    }

    private void LateUpdate()
    {
        if (!riding || cam == null) return;
        if (target.TryGetPose(out var nextPosition, out var nextRotation)) { position = nextPosition; rotation = nextRotation; }
        ApplyCamera();
    }

    private void ApplyCamera()
    {
        ShowCabin(view != RideView.Outside);
        if (view == RideView.Outside) { chase.Apply(cam, position, rotation * Vector3.forward, Time.unscaledDeltaTime); return; }
        Vector3 eye;
        if (cabin != null) { if (!cabin.Visible) return; eye = cabin.Eye(view); }
        else if (!target.TryGetEye(view, out eye)) return;
        // Smooth only the vehicle's base orientation so look-around stays immediate while turns stay smooth,
        // and position never lags behind the body at speed. In fly-style manual aircraft steering, match heading immediately.
        bool directHeading = target != null && target.IsManual && target.SteersWithLook && view == RideView.Driver;
        smoothedRotation = !placed || directHeading ? rotation
            : Quaternion.Slerp(smoothedRotation, rotation, 1 - Mathf.Exp(-8 * Time.unscaledDeltaTime));
        Vector3 forward = smoothedRotation * Vector3.forward;
        float headingYaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        float slopePitch = -Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        float localYaw = (view == RideView.Driver ? 0f : view == RideView.Left ? -90f : 90f) + yawOffset;
        float pitch = Mathf.Clamp(BasePitch + pitchOffset + slopePitch * Mathf.Cos(localYaw * Mathf.Deg2Rad), -85f, 85f);
        cam.transform.SetPositionAndRotation(position + rotation * eye, Quaternion.Euler(pitch, headingYaw + localYaw, 0f));
        placed = true;
    }

    /// <summary>Put the cabin model where the body is and hide the body. The leading car, and so the body, changes when a train reverses.</summary>
    private void ShowCabin(bool inside)
    {
        if (cabin == null) return;
        var body = inside ? target.Body : null;
        cabin.Visible = body != null;
        if (hiddenBody != body)
        {
            SetBodyHidden(hiddenBody, false);
            SetBodyHidden(body, true);
            hiddenBody = body;
        }
        if (body != null) cabin.Place(position, rotation, body.transform.localScale.z);
    }

    private void UpdatePassengers()
    {
        if (cabin == null) return;
        target.GetCrowding(out float crowding, out int seed);
        cabin.ShowPassengers(crowding, seed);
    }

    private void RemoveCabin()
    {
        SetBodyHidden(hiddenBody, false);
        hiddenBody = null;
        cabin?.Dispose();
        cabin = null;
    }

    private static void SetBodyHidden(GameObject body, bool hidden)
    {
        if (body == null) return;
        foreach (var renderer in body.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = hidden;
    }

    // ------------------------------------------------------------------
    // Session.
    // ------------------------------------------------------------------

    private void BindEvents()
    {
        if (ipc == IpcClient.Instance) return;
        UnbindEvents(); ipc = IpcClient.Instance;
        if (ipc == null) return;
        ipc.OnSessionReset += ResetSession; ipc.OnGameEnd += ResetSession; ipc.OnSessionForceReload += ResetSession;
        ipc.OnWorldChangeState += ChangeState;
    }

    private void UnbindEvents()
    {
        if (ipc == null) return;
        ipc.OnSessionReset -= ResetSession; ipc.OnGameEnd -= ResetSession; ipc.OnSessionForceReload -= ResetSession;
        ipc.OnWorldChangeState -= ChangeState;
        ipc = null;
    }

    private void ChangeState(string next, Dictionary<string, object> parameters)
    {
        if (next != "STATE_NORMAL") Leave();
    }
}
