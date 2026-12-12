using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// Rendering-only interior view mode for entering buildings (mayor's office intro, future household visits).
/// Never modifies simulation state or economic time. Manages camera takeover, target-building hiding,
/// look-around input, hotspot interaction, and exit transitions (camera pullout or dark fade).
/// </summary>
[DefaultExecutionOrder(95)]
public sealed class InteriorMode : MonoBehaviour
{
    private const float PulloutDuration = 2.6f;
    private const float FadeOutDuration = 0.24f;
    private const float FadeInDuration = 0.30f;
    private const float LookSensitivity = 0.14f;
    private const float ClickDragThresholdSqr = 36f;
    // URP Light Layer 1 dedicated to interior rooms so the outdoor sun never lights or casts shadows inside.
    public const uint InteriorLightLayer = 1u << 1;

    public static InteriorMode Instance { get; private set; }
    public static bool IsActive => Instance != null && Instance.active;
    public static bool BlocksCamera => IsActive;
    public static bool BlocksWorldInput => IsActive || (Instance != null && Instance.exitFrame == Time.frameCount);
    public static bool IsIsolatedStage => IsActive && Instance.placement.IsIsolated;
    public static bool SuppressesWorldAudio => IsActive && Instance.roomRoot != null;
    public static string[] ActiveKeepWindowTypes => IsActive && !Instance.exiting ? Instance.keepWindowTypes : null;

    private static readonly Dictionary<string, Func<IInteriorRoomBuilder>> BuilderFactories =
        new Dictionary<string, Func<IInteriorRoomBuilder>>(StringComparer.Ordinal);

    private bool active;
    private bool exiting;
    private int exitFrame = -1;
    private string currentKind;
    private string[] keepWindowTypes;
    private InteriorPlacementResult placement;
    private InteriorViewConfig viewConfig;
    private IInteriorRoomBuilder activeBuilder;
    private GameObject roomRoot;
    private readonly List<InteriorHotspot> hotspots = new List<InteriorHotspot>();
    private InteriorHotspot hoveredHotspot;

    private Camera cameraRef;
    private IpcClient ipc;
    private Coroutine enterCoroutine;
    private Coroutine exitCoroutine;
    private int sessionGeneration;

    // Saved camera state before entering the room.
    private Vector3 savedPos;
    private Quaternion savedRot;
    private float savedFov;
    private float savedNear;
    private Vector3 savedLoadCenter;

    // Look-around angles in room-local space relative to initial gaze.
    private float baseLocalYaw;
    private float baseLocalPitch;
    private float yawOffset;
    private float pitchOffset;
    private bool rotating;
    private Vector2 prevMouse;
    private bool pendingClick;
    private Vector2 clickDownPos;
    private InteriorHotspot pressedHotspot;

    // Saved sun light-layer state so outdoor sunlight is excluded from InteriorLightLayer only while inside a room.
    private Light isolatedSun;
    private UniversalAdditionalLightData isolatedSunData;
    private RenderingLayerMask savedSunLightLayers;
    private bool savedSunCustomShadowLayers;
    private RenderingLayerMask savedSunShadowLayers;

    // Interior-scale SSAO renderer override and local reflection probe refreshed once the room becomes visible.
    private UniversalAdditionalCameraData interiorRendererCameraData;
    private bool swappedCameraRenderer;
    private ReflectionProbe roomReflectionProbe;
    private bool pendingProbeRefresh;

    private static readonly int ShArId = Shader.PropertyToID("unity_SHAr");
    private static readonly int ShAgId = Shader.PropertyToID("unity_SHAg");
    private static readonly int ShAbId = Shader.PropertyToID("unity_SHAb");
    private static readonly int ShBrId = Shader.PropertyToID("unity_SHBr");
    private static readonly int ShBgId = Shader.PropertyToID("unity_SHBg");
    private static readonly int ShBbId = Shader.PropertyToID("unity_SHBb");
    private static readonly int ShCId = Shader.PropertyToID("unity_SHC");
    private static readonly int ProbesOcclusionId = Shader.PropertyToID("unity_ProbesOcclusion");

    // Screen-space dark fade overlay used for windowless / isolated exits.
    private CanvasGroup fadeOverlay;
    private GUIStyle tooltipStyle;
    private Texture2D tooltipBg;

    public static void RegisterBuilder(string kind, Func<IInteriorRoomBuilder> factory)
    {
        if (!string.IsNullOrEmpty(kind) && factory != null)
            BuilderFactories[kind] = factory;
    }

    public static InteriorMode Ensure()
    {
        if (Instance == null) new GameObject("InteriorMode").AddComponent<InteriorMode>();
        return Instance;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        EnsureFadeOverlay();
    }

    private void OnDestroy()
    {
        ForceCloseImmediate();
        UnbindEvents();
        if (tooltipBg != null) Destroy(tooltipBg);
        if (fadeOverlay != null) Destroy(fadeOverlay.gameObject);
        if (Instance == this) Instance = null;
    }

    /// <summary>
    /// Cell streaming center while inside an interior: the host building for windowed rooms,
    /// or the saved overview camera position for isolated rooms so the starting area keeps loading in the background.
    /// </summary>
    public static bool TryGetLoadCenter(out Vector3 center)
    {
        if (!IsActive)
        {
            center = default;
            return false;
        }
        center = Instance.placement.IsIsolated ? Instance.savedLoadCenter : Instance.placement.RoomPosition;
        return true;
    }

    /// <summary>
    /// World-space window center and outward normal for shifting weather precipitation outside the room.
    /// Returns false when isolated or windowless.
    /// </summary>
    public static bool TryGetWindowOutward(out Vector3 windowOrigin, out Vector3 outward)
    {
        if (!IsActive || Instance.placement.IsIsolated || !Instance.viewConfig.HasWindow || Instance.roomRoot == null)
        {
            windowOrigin = default;
            outward = default;
            return false;
        }
        Transform t = Instance.roomRoot.transform;
        windowOrigin = t.TransformPoint(Instance.viewConfig.WindowCenterLocal);
        outward = t.forward;
        return true;
    }

    public void Enter(InteriorEnterRequest request)
    {
        if (request == null || string.IsNullOrEmpty(request.Kind)) return;
        BindEvents();
        CancelCoroutines();
        if (active) CleanupRoomAndFilter();
        enterCoroutine = StartCoroutine(EnterCoroutine(request, ++sessionGeneration));
    }

    public void UpdateRoom(InteriorUpdateRequest update)
    {
        if (!active || activeBuilder == null || update == null) return;
        activeBuilder.UpdateRoom(update);
        for (int i = 0; i < hotspots.Count; i++)
            hotspots[i]?.RefreshOriginalMaterials();
    }

    public void Exit(string transition)
    {
        if (!active)
        {
            CancelCoroutines();
            return;
        }
        if (exiting) return;
        string resolved = string.IsNullOrEmpty(transition) ? viewConfig.DefaultExitTransition : transition;
        if (resolved == "immediate")
        {
            ForceCloseImmediate();
            return;
        }
        BeginExitTransition(resolved);
    }

    /// <summary>Immediately tear down the interior without animations (city switch, reset, shutdown).</summary>
    public void ForceCloseImmediate()
    {
        sessionGeneration++;
        CancelCoroutines();
        bool wasActive = active;
        string oldKind = currentKind;
        int? oldBuilding = placement.BuildingId;
        active = false;
        exiting = false;
        keepWindowTypes = null;
        CleanupRoomAndFilter();
        SetFadeAlpha(0f);
        if (wasActive && cameraRef != null)
        {
            cameraRef.fieldOfView = savedFov;
            cameraRef.nearClipPlane = savedNear;
        }
        if (wasActive)
        {
            exitFrame = Time.frameCount;
            CameraController.Instance?.RefreshCameraModePresentation();
            CameraCellChecker.Instance?.ResetViewState();
            IpcClient.Instance?.EmitInteriorState(false, oldKind, oldBuilding, "exited");
        }
    }

    private IEnumerator EnterCoroutine(InteriorEnterRequest request, int expectedGeneration)
    {
        // Wait briefly for the initial session camera to settle so the exit target has the true default view.
        float deadline = Time.unscaledTime + 5f;
        while (CameraController.Instance != null && !CameraController.Instance.IsSessionCameraReady && Time.unscaledTime < deadline)
            yield return null;
        if (expectedGeneration != sessionGeneration) yield break;

        if (!BuilderFactories.TryGetValue(request.Kind, out Func<IInteriorRoomBuilder> factory))
        {
            Debug.LogWarning($"InteriorMode: unknown interior kind '{request.Kind}'");
            IpcClient.Instance?.EmitInteriorState(false, request.Kind, request.BuildingId, "failed");
            yield break;
        }

        cameraRef = Camera.main;
        if (cameraRef == null)
        {
            IpcClient.Instance?.EmitInteriorState(false, request.Kind, request.BuildingId, "failed");
            yield break;
        }

        InteriorPlacementResult resolvedPlacement = default;
        yield return InteriorPlacement.Resolve(request.BuildingId, request.Floor, request.Kind, r => resolvedPlacement = r);
        if (expectedGeneration != sessionGeneration) yield break;

        // Close competing camera / follow / drive modes cleanly before taking over the camera.
        DriveMode.Instance?.Close(true);
        CitizenFollow.Instance?.Stop(true);
        RadialMenuController.Instance?.CloseAndCancel();
        if (CameraController.Instance != null)
        {
            CameraController.Instance.StopCinematicMode();
            CameraController.Instance.SetFlyMode(false);
            CameraController.Instance.SetTopDownMode(false);
        }

        savedPos = cameraRef.transform.position;
        savedRot = cameraRef.transform.rotation;
        savedFov = cameraRef.fieldOfView;
        savedNear = cameraRef.nearClipPlane;
        savedLoadCenter = ComputeGroundPoint(savedPos, savedRot);

        placement = resolvedPlacement;
        currentKind = request.Kind;
        keepWindowTypes = request.KeepWindowTypes;
        active = true;
        exiting = false;
        rotating = false;
        pendingClick = false;
        hoveredHotspot = null;

        ObjectVisibilityFilter.SetInteriorHiddenBuilding(placement.BuildingId);

        roomRoot = new GameObject($"Interior_{request.Kind}");
        roomRoot.transform.SetPositionAndRotation(placement.RoomPosition, placement.RoomRotation);
        hotspots.Clear();

        activeBuilder = factory();
        activeBuilder.Build(roomRoot.transform, request, placement, hotspots, out viewConfig);
        // When the building model embeds an interior window marker, snap the room's window center directly onto it.
        if (placement.HasWindowAnchor)
        {
            Vector3 snappedPos = placement.WindowAnchorPos - placement.RoomRotation * viewConfig.WindowCenterLocal;
            roomRoot.transform.position = snappedPos;
            placement.RoomPosition = snappedPos;
        }
        SetupInteriorLighting(roomRoot.transform);

        // Apply camera pose and projection.
        cameraRef.orthographic = false;
        cameraRef.fieldOfView = viewConfig.FieldOfView > 1f ? viewConfig.FieldOfView : 56f;
        cameraRef.nearClipPlane = viewConfig.NearClipPlane > 0.005f ? viewConfig.NearClipPlane : 0.06f;

        Vector3 localDir = (viewConfig.LookAtLocal - viewConfig.EyeLocal).normalized;
        Quaternion baseLocalRot = Quaternion.LookRotation(localDir, Vector3.up);
        Vector3 baseEuler = baseLocalRot.eulerAngles;
        baseLocalYaw = baseEuler.y;
        baseLocalPitch = baseEuler.x > 180f ? baseEuler.x - 360f : baseEuler.x;
        yawOffset = 0f;
        pitchOffset = 0f;
        ApplyCameraPose();

        CameraController.Instance?.RefreshCameraModePresentation();
        CameraCellChecker.Instance?.ResetViewState();
        IpcClient.Instance?.EmitInteriorState(true, currentKind, placement.BuildingId, "entered");
        enterCoroutine = null;
    }

    private void SetupInteriorLighting(Transform parent)
    {
        IsolateOutdoorSun();
        ApplyInteriorRenderer();

        // Provide generic warm indoor lighting if a room builder did not author fixture-specific lights.
        if (parent.GetComponentsInChildren<Light>(true).Length == 0)
        {
            CreateRoomSpotLight(
                parent, "InteriorKeyLight", new Vector3(0.45f, 2.58f, 0.45f), Quaternion.Euler(90f, 0f, 0f),
                new Color(1f, 0.88f, 0.70f), 9.2f, 7.2f, 124f, 54f,
                castShadows: GraphicsConfig.SunShadows, shadowStrength: 0.82f);
            CreateRoomPointLight(
                parent, "InteriorBounceLight", new Vector3(-0.6f, 2.20f, -1.1f),
                new Color(1f, 0.93f, 0.84f), 1.75f, 8.5f);
        }

        // Route interior renderers onto InteriorLightLayer and supply dedicated indoor SH ambient via CustomProvided
        // so outdoor sky ambient never washes out shadows inside while the city visible through windows stays untouched.
        MaterialPropertyBlock ambientBlock = BuildInteriorAmbientBlock(parent, viewConfig.HasWindow);
        foreach (Renderer renderer in parent.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            renderer.renderingLayerMask = InteriorLightLayer;
            renderer.lightProbeUsage = LightProbeUsage.CustomProvided;
            renderer.SetPropertyBlock(ambientBlock);
        }
        foreach (Light light in parent.GetComponentsInChildren<Light>(true))
        {
            if (light == null) continue;
            var lightData = light.GetUniversalAdditionalLightData();
            lightData.renderingLayers = InteriorLightLayer;
            lightData.customShadowLayers = false;
            if (light.shadows != LightShadows.None)
            {
                // Override outdoor city-scale pipeline shadow biases so close-range interior shadows do not peter-pan away.
                lightData.usePipelineSettings = false;
                lightData.additionalLightsShadowResolutionTier = UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierHigh;
                lightData.softShadowQuality = GraphicsConfig.SoftShadows ? SoftShadowQuality.Medium : SoftShadowQuality.Low;
                if (!GraphicsConfig.SoftShadows) light.shadows = LightShadows.Hard;
            }
        }

        roomReflectionProbe = CreateRoomReflectionProbe(parent, viewConfig.HasWindow);
        pendingProbeRefresh = roomReflectionProbe != null;
    }

    private void ApplyInteriorRenderer()
    {
        RestoreInteriorRenderer();
        if (cameraRef == null) return;
        var asset = UniversalRenderPipeline.asset;
        if (asset == null) return;
        var list = asset.rendererDataList;
        if (list == null) return;

        int interiorIndex = -1;
        for (int i = 0; i < list.Length; i++)
        {
            var data = list[i];
            if (data != null && data.name.IndexOf("Interior", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                interiorIndex = i;
                break;
            }
        }
        if (interiorIndex < 0) return;

        var camData = cameraRef.GetUniversalAdditionalCameraData();
        if (camData == null) return;
        camData.SetRenderer(interiorIndex);
        interiorRendererCameraData = camData;
        swappedCameraRenderer = true;
    }

    private void RestoreInteriorRenderer()
    {
        if (swappedCameraRenderer && interiorRendererCameraData != null)
        {
            // -1 maps back to the pipeline asset's default outdoor renderer.
            interiorRendererCameraData.SetRenderer(-1);
        }
        swappedCameraRenderer = false;
        interiorRendererCameraData = null;
    }

    /// <summary>
    /// Build a low, warm, directionally oriented L0/L1 Spherical Harmonics probe in linear space
    /// aligned to the room transform so interior corners stay deep while window-facing curves pick up subtle sky fill.
    /// </summary>
    private static MaterialPropertyBlock BuildInteriorAmbientBlock(Transform room, bool windowed)
    {
        Vector3 up = room.up;
        Vector3 fwd = room.forward;

        // Accumulate non-negative linear hemisphere contributions: E(N) = constTerm + dot(dirTerm, N).
        Color constTerm = windowed ? new Color(0.024f, 0.020f, 0.016f) : new Color(0.024f, 0.019f, 0.014f);
        Vector3 dirR = Vector3.zero, dirG = Vector3.zero, dirB = Vector3.zero;

        void AddHemisphere(Vector3 dir, Color linearColor)
        {
            constTerm.r += linearColor.r * 0.5f;
            constTerm.g += linearColor.g * 0.5f;
            constTerm.b += linearColor.b * 0.5f;
            dirR += dir * (linearColor.r * 0.5f);
            dirG += dir * (linearColor.g * 0.5f);
            dirB += dir * (linearColor.b * 0.5f);
        }

        // Warm downward bounce from cream plaster ceiling & chandelier glow, and deep warm bounce from burgundy carpet.
        AddHemisphere(up, windowed ? new Color(0.048f, 0.038f, 0.028f) : new Color(0.064f, 0.048f, 0.032f));
        AddHemisphere(-up, windowed ? new Color(0.026f, 0.011f, 0.008f) : new Color(0.028f, 0.012f, 0.009f));
        // Subtle cool daylight bounce from the +Z window wall (or warm bounce when windowless) plus soft rear-wall fill.
        AddHemisphere(fwd, windowed ? new Color(0.054f, 0.068f, 0.090f) : new Color(0.036f, 0.028f, 0.020f));
        AddHemisphere(-fwd, windowed ? new Color(0.024f, 0.019f, 0.015f) : new Color(0.026f, 0.020f, 0.015f));

        var sh = new SphericalHarmonicsL2();
        sh[0, 0] = constTerm.r; sh[0, 3] = dirR.x; sh[0, 1] = dirR.y; sh[0, 2] = dirR.z;
        sh[1, 0] = constTerm.g; sh[1, 3] = dirG.x; sh[1, 1] = dirG.y; sh[1, 2] = dirG.z;
        sh[2, 0] = constTerm.b; sh[2, 3] = dirB.x; sh[2, 1] = dirB.y; sh[2, 2] = dirB.z;

        var coeffs = new SHCoefficients(sh);
        var block = new MaterialPropertyBlock();
        block.SetVector(ShArId, coeffs.SHAr);
        block.SetVector(ShAgId, coeffs.SHAg);
        block.SetVector(ShAbId, coeffs.SHAb);
        block.SetVector(ShBrId, coeffs.SHBr);
        block.SetVector(ShBgId, coeffs.SHBg);
        block.SetVector(ShBbId, coeffs.SHBb);
        block.SetVector(ShCId, coeffs.SHC);
        block.SetVector(ProbesOcclusionId, coeffs.ProbesOcclusion);
        return block;
    }

    private void IsolateOutdoorSun()
    {
        RestoreOutdoorSun();
        Light sun = RenderSettings.sun;
        if (sun == null) return;
        var data = sun.GetUniversalAdditionalLightData();
        if (data == null) return;

        isolatedSun = sun;
        isolatedSunData = data;
        savedSunLightLayers = data.renderingLayers;
        savedSunCustomShadowLayers = data.customShadowLayers;
        savedSunShadowLayers = data.shadowRenderingLayers;

        uint sunMask = (uint)savedSunLightLayers & ~InteriorLightLayer;
        if (sunMask == 0u) sunMask = 1u;
        data.renderingLayers = sunMask;
        if (savedSunCustomShadowLayers)
        {
            uint shadowMask = (uint)savedSunShadowLayers & ~InteriorLightLayer;
            if (shadowMask == 0u) shadowMask = 1u;
            data.shadowRenderingLayers = shadowMask;
        }
    }

    private void RestoreOutdoorSun()
    {
        if (isolatedSun != null && isolatedSunData != null)
        {
            isolatedSunData.renderingLayers = savedSunLightLayers;
            isolatedSunData.customShadowLayers = savedSunCustomShadowLayers;
            isolatedSunData.shadowRenderingLayers = savedSunShadowLayers;
        }
        isolatedSun = null;
        isolatedSunData = null;
    }

    private static ReflectionProbe CreateRoomReflectionProbe(Transform parent, bool windowed)
    {
        var go = new GameObject("InteriorReflectionProbe");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0f, 1.7f, 0f);
        var probe = go.AddComponent<ReflectionProbe>();
        probe.mode = ReflectionProbeMode.Realtime;
        probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
        probe.clearFlags = windowed ? ReflectionProbeClearFlags.Skybox : ReflectionProbeClearFlags.SolidColor;
        probe.backgroundColor = new Color(0.06f, 0.04f, 0.03f, 1f);
        probe.boxProjection = true;
        probe.size = new Vector3(7.6f, 3.4f, 6.2f);
        probe.resolution = 256;
        probe.importance = 10;
        probe.RenderProbe();
        return probe;
    }

    public static Light CreateRoomPointLight(
        Transform parent, string name, Vector3 localPos, Color color, float intensity, float range)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.intensity = intensity;
        light.range = range;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.ForcePixel;
        return light;
    }

    public static Light CreateRoomSpotLight(
        Transform parent, string name, Vector3 localPos, Quaternion localRot, Color color,
        float intensity, float range, float spotAngle, float innerSpotAngle,
        bool castShadows = false, float shadowStrength = 0.85f,
        float shadowBias = 0.32f, float shadowNormalBias = 0.32f, float shadowNearPlane = 0.15f)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = localRot;
        var light = go.AddComponent<Light>();
        light.type = LightType.Spot;
        light.color = color;
        light.intensity = intensity;
        light.range = range;
        light.spotAngle = spotAngle;
        light.innerSpotAngle = innerSpotAngle;
        light.shadows = castShadows ? LightShadows.Soft : LightShadows.None;
        light.shadowStrength = shadowStrength;
        light.shadowBias = shadowBias;
        light.shadowNormalBias = shadowNormalBias;
        light.shadowNearPlane = shadowNearPlane;
        light.renderMode = LightRenderMode.ForcePixel;
        return light;
    }

    private void Update()
    {
        if (!active) return;
        if (GameStateManager.Instance != null && !GameStateManager.Instance.IsGameStarted())
        {
            ForceCloseImmediate();
            return;
        }
        if (exiting) return;
        // Wait until the loading screen lifts before accepting look-around, clicks, or Escape.
        if (GameStateManager.Instance != null && !GameStateManager.Instance.IsWorldVisible)
        {
            SetHovered(null);
            return;
        }
        if (pendingProbeRefresh)
        {
            pendingProbeRefresh = false;
            if (roomReflectionProbe != null) roomReflectionProbe.RenderProbe();
        }

        if (Application.isFocused && InputUtil.KeyWasPressedThisFrame(Key.Escape))
        {
            BeginExitTransition(viewConfig.DefaultExitTransition);
            return;
        }

        HandleLookAround();
        HandleHotspots();
    }

    private void HandleLookAround()
    {
        if (InputUtil.RightMouseWasPressedThisFrame)
        {
            rotating = true;
            prevMouse = InputUtil.MousePosition;
        }
        if (InputUtil.RightMouseWasReleasedThisFrame || !InputUtil.RightMouseIsPressed)
        {
            rotating = false;
            return;
        }
        if (!rotating) return;

        Vector2 current = InputUtil.MousePosition;
        Vector2 delta = current - prevMouse;
        prevMouse = current;
        if (delta.sqrMagnitude < 1e-4f) return;

        yawOffset += delta.x * LookSensitivity;
        if (viewConfig.MaxYawDelta < 180f)
            yawOffset = Mathf.Clamp(yawOffset, -viewConfig.MaxYawDelta, viewConfig.MaxYawDelta);
        float targetPitch = Mathf.Clamp(baseLocalPitch - delta.y * LookSensitivity + pitchOffset, viewConfig.MinPitch, viewConfig.MaxPitch);
        pitchOffset = targetPitch - baseLocalPitch;
        ApplyCameraPose();
    }

    private void ApplyCameraPose()
    {
        if (cameraRef == null || roomRoot == null) return;
        Transform t = roomRoot.transform;
        Vector3 worldPos = t.TransformPoint(viewConfig.EyeLocal);
        Quaternion localRot = Quaternion.Euler(baseLocalPitch + pitchOffset, baseLocalYaw + yawOffset, 0f);
        cameraRef.transform.SetPositionAndRotation(worldPos, t.rotation * localRot);
    }

    private void HandleHotspots()
    {
        if (cameraRef == null || roomRoot == null) return;
        if (!Application.isFocused || (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()))
        {
            SetHovered(null);
            pendingClick = false;
            return;
        }

        InteriorHotspot hitHotspot = RaycastHotspot(InputUtil.MousePosition);
        SetHovered(hitHotspot);

        if (InputUtil.LeftMouseWasPressedThisFrame && hitHotspot != null && hitHotspot.Interactable)
        {
            pendingClick = true;
            clickDownPos = InputUtil.MousePosition;
            pressedHotspot = hitHotspot;
        }
        if (pendingClick && ((Vector2)InputUtil.MousePosition - clickDownPos).sqrMagnitude > ClickDragThresholdSqr)
        {
            pendingClick = false;
            pressedHotspot = null;
        }
        if (pendingClick && InputUtil.LeftMouseWasReleasedThisFrame)
        {
            InteriorHotspot clicked = pressedHotspot;
            pendingClick = false;
            pressedHotspot = null;
            if (clicked != null && clicked == hitHotspot && clicked.Interactable)
            {
                OnHotspotClicked(clicked);
            }
        }
    }

    private void OnHotspotClicked(InteriorHotspot hotspot)
    {
        IpcClient.Instance?.EmitInteriorHotspotClicked(currentKind, hotspot.HotspotId);
        // Clicking the mayor's chair starts the exit transition immediately while UI closes its windows.
        if (hotspot.HotspotId == "mayor_chair")
        {
            BeginExitTransition(viewConfig.DefaultExitTransition);
        }
    }

    private InteriorHotspot RaycastHotspot(Vector2 screenPos)
    {
        Ray ray = cameraRef.ScreenPointToRay(screenPos);
        RaycastHit[] hits = Physics.RaycastAll(ray, 25f, ~0, QueryTriggerInteraction.Ignore);
        InteriorHotspot best = null;
        float bestDist = float.PositiveInfinity;
        for (int i = 0; i < hits.Length; i++)
        {
            var spot = hits[i].collider.GetComponentInParent<InteriorHotspot>();
            if (spot == null || !spot.transform.IsChildOf(roomRoot.transform)) continue;
            if (hits[i].distance < bestDist)
            {
                bestDist = hits[i].distance;
                best = spot;
            }
        }
        return best;
    }

    private void SetHovered(InteriorHotspot next)
    {
        if (hoveredHotspot == next) return;
        if (hoveredHotspot != null) hoveredHotspot.SetHovered(false);
        hoveredHotspot = next;
        if (hoveredHotspot != null) hoveredHotspot.SetHovered(true);
    }

    private void BeginExitTransition(string transition)
    {
        if (!active || exiting) return;
        exiting = true;
        SetHovered(null);
        // Hide the kept intro windows immediately while the exit animation plays.
        keepWindowTypes = null;
        CameraController.Instance?.RefreshCameraModePresentation();
        if (exitCoroutine != null) StopCoroutine(exitCoroutine);
        exitCoroutine = StartCoroutine(ExitTransitionCoroutine(transition, sessionGeneration));
    }

    private IEnumerator ExitTransitionCoroutine(string transition, int expectedGeneration)
    {
        Vector3 targetPos = savedPos;
        Quaternion targetRot = savedRot;

        if (transition == "pullout_overlook" && !placement.IsIsolated && roomRoot != null && cameraRef != null)
        {
            ComputeBuildingOverlookView(out targetPos, out targetRot);
            Vector3 p0 = cameraRef.transform.position;
            Quaternion r0 = cameraRef.transform.rotation;

            // Single continuous cubic Bezier: glides straight through the window (aligned to the building's exterior facade),
            // then immediately arcs upward while turning ~180 deg back toward city hall.
            Vector3 fwd = (placement.RoomRotation * Vector3.forward).normalized;
            Vector3 roomOrigin = placement.RoomPosition;
            float windowPassLocalZ = viewConfig.WindowCenterLocal.z + 0.45f;

            Vector3 c1 = roomRoot.transform.TransformPoint(new Vector3(0f, viewConfig.WindowCenterLocal.y, viewConfig.WindowCenterLocal.z + 5.4f));
            Vector3 c2 = new Vector3(
                Mathf.Lerp(c1.x, targetPos.x, 0.78f),
                Mathf.Lerp(c1.y, targetPos.y, 0.34f),
                Mathf.Lerp(c1.z, targetPos.z, 0.78f)) + fwd * 2.0f;

            float uExit = FindWindowExitU(p0, c1, c2, targetPos, roomOrigin, fwd, windowPassLocalZ);

            Quaternion rFwd = Quaternion.LookRotation(fwd, Vector3.up);
            Vector3 startEuler = r0.eulerAngles;
            float yaw0 = startEuler.y;
            float pitch0 = startEuler.x > 180f ? startEuler.x - 360f : startEuler.x;
            float yawWindow = rFwd.eulerAngles.y;
            float alignDeltaYaw = Mathf.DeltaAngle(yaw0, yawWindow);

            Vector3 endEuler = targetRot.eulerAngles;
            float yawEnd = endEuler.y;
            float pitchEnd = endEuler.x > 180f ? endEuler.x - 360f : endEuler.x;
            float turnDeltaYaw = Mathf.DeltaAngle(yawWindow, yawEnd);

            bool revealedBuilding = false;
            float elapsed = 0f;
            while (elapsed < PulloutDuration)
            {
                if (expectedGeneration != sessionGeneration) yield break;
                if (SkipPressed()) break;
                elapsed += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(elapsed / PulloutDuration);

                float posT = SmoothStep01(u);
                Vector3 pos = CubicBezier(p0, c1, c2, targetPos, posT);

                if (!revealedBuilding && (u >= uExit || Vector3.Dot(pos - roomOrigin, fwd) >= windowPassLocalZ))
                {
                    revealedBuilding = true;
                    CleanupRoomAndFilter();
                    // Notify UI at the exact moment the camera leaves the room so city BGM fades in together with world ambience.
                    IpcClient.Instance?.EmitInteriorState(true, currentKind, placement.BuildingId, "leaving");
                }

                // Face straight through the window until clearing the glass at uExit, then turn immediately with cubic ease-out.
                float alignT = SmoothStep01(u / Mathf.Max(0.05f, uExit));
                float turnS = Mathf.Clamp01((u - uExit) / Mathf.Max(0.05f, 1f - uExit));
                float oneMinusS = 1f - turnS;
                float turnT = 3f * oneMinusS * oneMinusS * turnS * 0.45f
                    + 3f * oneMinusS * turnS * turnS
                    + turnS * turnS * turnS;
                float yaw = yaw0 + alignDeltaYaw * alignT + turnDeltaYaw * turnT;
                float basePitch = Mathf.Lerp(pitch0, 0f, alignT);
                float pitch = Mathf.Lerp(basePitch, pitchEnd, turnT);

                cameraRef.transform.SetPositionAndRotation(pos, Quaternion.Euler(pitch, yaw, 0f));
                cameraRef.fieldOfView = Mathf.Lerp(viewConfig.FieldOfView, savedFov, posT);
                yield return null;
            }
            if (!revealedBuilding) CleanupRoomAndFilter();
        }
        else if (transition == "fade_to_default" && cameraRef != null)
        {
            float elapsed = 0f;
            bool skipped = false;
            while (elapsed < FadeOutDuration)
            {
                if (expectedGeneration != sessionGeneration) yield break;
                if (SkipPressed()) { skipped = true; break; }
                elapsed += Time.unscaledDeltaTime;
                SetFadeAlpha(Mathf.Clamp01(elapsed / FadeOutDuration));
                yield return null;
            }
            SetFadeAlpha(skipped ? 0f : 1f);
            CleanupRoomAndFilter();
            IpcClient.Instance?.EmitInteriorState(true, currentKind, placement.BuildingId, "leaving");
            cameraRef.fieldOfView = savedFov;
            cameraRef.nearClipPlane = savedNear;
            cameraRef.transform.SetPositionAndRotation(targetPos, targetRot);

            if (!skipped)
            {
                elapsed = 0f;
                while (elapsed < FadeInDuration)
                {
                    if (expectedGeneration != sessionGeneration) yield break;
                    if (SkipPressed()) break;
                    elapsed += Time.unscaledDeltaTime;
                    SetFadeAlpha(1f - Mathf.Clamp01(elapsed / FadeInDuration));
                    yield return null;
                }
            }
            SetFadeAlpha(0f);
        }
        else
        {
            CleanupRoomAndFilter();
        }

        if (expectedGeneration != sessionGeneration) yield break;
        FinishExit(targetPos, targetRot);
    }

    private void FinishExit(Vector3 finalPos, Quaternion finalRot)
    {
        string oldKind = currentKind;
        int? oldBuilding = placement.BuildingId;
        CleanupRoomAndFilter();
        SetFadeAlpha(0f);

        if (cameraRef != null)
        {
            cameraRef.fieldOfView = savedFov;
            cameraRef.nearClipPlane = savedNear;
        }

        active = false;
        exiting = false;
        keepWindowTypes = null;
        exitFrame = Time.frameCount;
        exitCoroutine = null;

        if (CameraController.Instance != null)
        {
            Vector3 safePos = finalPos;
            safePos.y = Mathf.Max(safePos.y, Utils.GetGroundHeight(safePos) + 2f);
            CameraController.Instance.SetView(safePos, finalRot);
            CameraController.Instance.RefreshCameraModePresentation();
        }
        CameraCellChecker.Instance?.ResetViewState();
        IpcClient.Instance?.EmitInteriorState(false, oldKind, oldBuilding, "exited");
    }

    /// <summary>
    /// Close overlook framing in front of the building's window-facing facade, elevated well above roof height
    /// so flying out the window and rotating ~180 degrees clears buildings across the street and frames city hall closely.
    /// </summary>
    private void ComputeBuildingOverlookView(out Vector3 pos, out Quaternion rot)
    {
        float buildingHeight = Mathf.Max(8f, placement.BuildingTopY - placement.BuildingCenter.y);
        float focusY = placement.HasWindowAnchor
            ? Mathf.Lerp(placement.BuildingCenter.y + buildingHeight * 0.35f, placement.WindowAnchorPos.y, 0.45f)
            : placement.BuildingCenter.y + Mathf.Max(4f, buildingHeight * 0.45f);
        Vector3 lookTarget = new Vector3(placement.BuildingCenter.x, focusY, placement.BuildingCenter.z);

        Vector3 frontDir = placement.RoomRotation * Vector3.forward;
        Vector3 sideDir = placement.RoomRotation * Vector3.right;
        Vector3 offsetDir = (frontDir * 0.96f + sideDir * 0.28f).normalized;

        Vector3 anchor = placement.HasWindowAnchor ? placement.WindowAnchorPos : placement.BuildingCenter;
        float horizDist = placement.HasWindowAnchor
            ? Mathf.Clamp(28f + buildingHeight * 0.45f, 36f, 84f)
            : Mathf.Clamp(placement.FrontExtent + 24f, 32f, 44f);
        pos = new Vector3(anchor.x, placement.BuildingCenter.y, anchor.z) + offsetDir * horizDist;
        float minY = placement.HasWindowAnchor
            ? Mathf.Max(placement.WindowAnchorPos.y + 22f, placement.BuildingTopY + 12f, Utils.GetGroundHeight(pos) + 34f)
            : Mathf.Max(placement.BuildingTopY + 30f, Utils.GetGroundHeight(pos) + 34f);
        pos.y = minY;
        rot = Quaternion.LookRotation((lookTarget - pos).normalized, Vector3.up);
    }

    private static float FindWindowExitU(
        Vector3 p0, Vector3 c1, Vector3 c2, Vector3 p3, Vector3 roomOrigin, Vector3 fwd, float passLocalZ)
    {
        float lo = 0f;
        float hi = 1f;
        for (int i = 0; i < 12; i++)
        {
            float mid = (lo + hi) * 0.5f;
            Vector3 p = CubicBezier(p0, c1, c2, p3, SmoothStep01(mid));
            if (Vector3.Dot(p - roomOrigin, fwd) >= passLocalZ) hi = mid;
            else lo = mid;
        }
        return Mathf.Clamp(hi, 0.08f, 0.45f);
    }

    private static Vector3 CubicBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        return u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3;
    }

    private static float SmoothStep01(float t)
    {
        float c = Mathf.Clamp01(t);
        return c * c * (3f - 2f * c);
    }

    private static bool SkipPressed()
    {
        if (!Application.isFocused) return false;
        return InputUtil.KeyWasPressedThisFrame(Key.Escape)
            || InputUtil.KeyWasPressedThisFrame(Key.Space)
            || InputUtil.LeftMouseWasPressedThisFrame;
    }

    private static Vector3 ComputeGroundPoint(Vector3 pos, Quaternion rot)
    {
        Vector3 fwd = rot * Vector3.forward;
        var plane = new Plane(Vector3.up, Vector3.zero);
        var ray = new Ray(pos, fwd);
        return plane.Raycast(ray, out float enter) && enter < 2000f ? ray.GetPoint(enter) : pos;
    }

    private void CleanupRoomAndFilter()
    {
        RestoreInteriorRenderer();
        RestoreOutdoorSun();
        roomReflectionProbe = null;
        pendingProbeRefresh = false;
        SetHovered(null);
        hotspots.Clear();
        if (activeBuilder != null)
        {
            activeBuilder.Dispose();
            activeBuilder = null;
        }
        if (roomRoot != null)
        {
            Destroy(roomRoot);
            roomRoot = null;
        }
        ObjectVisibilityFilter.SetInteriorHiddenBuilding(null);
    }

    private void CancelCoroutines()
    {
        if (enterCoroutine != null) { StopCoroutine(enterCoroutine); enterCoroutine = null; }
        if (exitCoroutine != null) { StopCoroutine(exitCoroutine); exitCoroutine = null; }
    }

    private void BindEvents()
    {
        if (ipc == IpcClient.Instance) return;
        UnbindEvents();
        ipc = IpcClient.Instance;
        if (ipc == null) return;
        // Close on city switches/end or entering an edit mode, but stay open across session:reload (triggered when saving the city flag).
        ipc.OnSessionReset += ForceCloseImmediate;
        ipc.OnGameEnd += ForceCloseImmediate;
        ipc.OnWorldChangeState += HandleWorldChangeState;
    }

    private void UnbindEvents()
    {
        if (ipc == null) return;
        ipc.OnSessionReset -= ForceCloseImmediate;
        ipc.OnGameEnd -= ForceCloseImmediate;
        ipc.OnWorldChangeState -= HandleWorldChangeState;
        ipc = null;
    }

    private void HandleWorldChangeState(string state, Dictionary<string, object> _)
    {
        if (active && state != "STATE_NORMAL")
            ForceCloseImmediate();
    }

    private void EnsureFadeOverlay()
    {
        if (fadeOverlay != null) return;
        var root = new GameObject("InteriorFade", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        root.transform.SetParent(transform, false);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = short.MaxValue - 1;
        fadeOverlay = root.GetComponent<CanvasGroup>();
        fadeOverlay.alpha = 0f;
        fadeOverlay.blocksRaycasts = false;
        var image = new GameObject("Black", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(root.transform, false);
        image.color = Color.black;
        image.raycastTarget = false;
        image.rectTransform.anchorMin = Vector2.zero;
        image.rectTransform.anchorMax = Vector2.one;
        image.rectTransform.offsetMin = Vector2.zero;
        image.rectTransform.offsetMax = Vector2.zero;
    }

    private void SetFadeAlpha(float alpha)
    {
        if (fadeOverlay != null) fadeOverlay.alpha = alpha;
    }

    private void OnGUI()
    {
        if (!active || exiting || hoveredHotspot == null || string.IsNullOrEmpty(hoveredHotspot.TooltipLabel))
            return;
        if (GameStateManager.Instance != null && !GameStateManager.Instance.IsWorldVisible)
            return;

        if (tooltipStyle == null)
        {
            tooltipBg = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tooltipBg.SetPixel(0, 0, new Color(0.08f, 0.08f, 0.10f, 0.88f));
            tooltipBg.Apply();
            tooltipStyle = new GUIStyle(GUI.skin.box)
            {
                font = UiFontProvider.GetFont(15),
                fontSize = 15,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(12, 12, 6, 6),
                normal = { textColor = new Color(0.97f, 0.95f, 0.90f, 1f), background = tooltipBg },
            };
        }

        var content = new GUIContent(hoveredHotspot.TooltipLabel);
        Vector2 size = tooltipStyle.CalcSize(content);
        Vector2 mouse = InputUtil.MousePosition;
        float x = Mathf.Clamp(mouse.x + 16f, 8f, Mathf.Max(8f, Screen.width - size.x - 8f));
        float y = Mathf.Clamp(Screen.height - mouse.y - size.y - 14f, 8f, Mathf.Max(8f, Screen.height - size.y - 8f));
        GUI.Box(new Rect(x, y, size.x, size.y), content, tooltipStyle);
    }
}
