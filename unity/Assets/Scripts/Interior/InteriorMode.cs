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
/// Rendering-only interior view mode for entering buildings (mayor's office and household visits).
/// Never modifies simulation state or economic time. Manages camera takeover, host building visibility,
/// look-around and bounded horizontal movement, top-left controls hint HUD, hotspot interaction,
/// and exit transitions (camera pullout or dark fade).
/// </summary>
[DefaultExecutionOrder(95)]
public sealed partial class InteriorMode : MonoBehaviour
{
    private const float PulloutDuration = 2.6f;
    private const float SeatApproachDuration = 1.55f;
    private const float SeatPauseDuration = 0.30f;
    private const float FadeOutDuration = 0.24f;
    private const float FadeInDuration = 0.30f;
    private const float OpeningFadeInDuration = 0.75f;
    private const float OpeningReadyTimeoutSeconds = 10f;
    private const float CurtainRevealDelay = 0.10f;
    private const float CurtainOpenDuration = 1.45f;
    private const float AutoExitAfterCurtainDelay = 0.30f;
    private const float LoadingTransitionTimeoutSeconds = 12f;
    private const float DirectPulloutMaxDistance = 180f;
    private const float LookSensitivity = 0.14f;
    private const float MoveSpeed = 2.4f;
    private const float DefaultWallMargin = 0.25f;
    private Vector3 RoomSize => viewConfig.RoomSize;
    private const float ClickDragThresholdSqr = 36f;
    private const string HotspotClickSoundResource = "Audio/Effects/confirm";
    // URP Light Layer 1 dedicated to interior rooms so the outdoor sun never lights or casts shadows inside.
    public const uint InteriorLightLayer = 1u << 1;

    public static InteriorMode Instance { get; private set; }
    public static bool IsActive => Instance != null && Instance.active;
    public static bool IsMenuMode => IsActive && Instance.isMenuMode;
    public static bool IsLoadingBackdrop => IsActive && Instance.isLoadingBackdrop;
    public static bool IsLoadingTransition => IsActive && Instance.isLoadingTransition;
    public static bool IsMenuOverlayVisible => IsActive && Instance.isMenuMode && Instance.roomRoot != null;
    public static bool IsShowingRoom => IsActive && !Instance.isLoadingTransition && Instance.roomRoot != null;
    public static bool UsesIsolatedCamera => IsActive && Instance.isolatedCamera != null;
    internal static Camera IsolatedCamera => Instance != null ? Instance.isolatedCamera : null;
    public static bool BlocksCamera => IsActive;
    public static bool BlocksWorldInput => IsActive || (Instance != null && Instance.exitFrame == Time.frameCount);
    public static bool IsIsolatedStage => IsActive && Instance.placement.IsIsolated;
    // Suppress world ambience and 3D effects throughout in-game interior visits, including loading transitions before the room builds.
    public static bool SuppressesWorldAudio =>
        IsActive && !Instance.isMenuMode && (Instance.roomRoot != null || Instance.isLoadingTransition);
    // Gameplay visits keep Tauri's HUD and non-edit popups visible once the room is ready; startup intros,
    // loading transitions, and exit animations continue cloaking Tauri UI.
    public static bool AllowsGameplayUi =>
        IsActive && !Instance.isMenuMode && !Instance.isLoadingBackdrop
        && Instance.allowGameplayUi && !Instance.isLoadingTransition && !Instance.exiting;
    public static bool HidesGameplayUi =>
        IsActive && !Instance.isMenuMode && !Instance.isLoadingBackdrop && !AllowsGameplayUi;
    public static string[] ActiveKeepWindowTypes => IsActive && !Instance.exiting ? Instance.keepWindowTypes : null;

    private static readonly Dictionary<string, Func<IInteriorRoomBuilder>> BuilderFactories =
        new Dictionary<string, Func<IInteriorRoomBuilder>>(StringComparer.Ordinal);

    private bool active;
    private bool exiting;
    private bool isMenuMode;
    private bool isLoadingBackdrop;
    private bool isLoadingTransition;
    private bool allowGameplayUi;
    private bool suspended;
    private bool openingBlackout;
    private bool openingLocked;
    private int openingGeneration;
    private int openingSceneGeneration;
    private int openingSceneStage;
    private bool curtainRevealStarted;
    private bool curtainOpening;
    private int exitFrame = -1;
    // Esc that asks to leave is not also a skip, so the exit plays like leaving by a held hotspot.
    private int escapeExitFrame = -1;
    private string currentKind;
    private int? currentHouseholdId;
    private string[] keepWindowTypes;
    private InteriorPlacementResult placement;
    private InteriorViewConfig viewConfig;
    private IInteriorRoomBuilder activeBuilder;
    private GameObject roomRoot;
    private readonly List<InteriorHotspot> hotspots = new List<InteriorHotspot>();
    private readonly List<float> hotspotCuePhases = new List<float>();
    private float hotspotCueElapsed;
    private InteriorHotspot hoveredHotspot;

    private Camera cameraRef;
    private Camera isolatedCamera;
    private Camera ActiveViewCamera => isolatedCamera != null ? isolatedCamera : cameraRef;
    private IpcClient ipc;
    private AudioSource soundSource;
    private AudioClip hotspotClickSound;
    private float soundVolume;
    private Coroutine enterCoroutine;
    private Coroutine curtainCoroutine;
    private Coroutine exitCoroutine;
    private Coroutine openingSceneCoroutine;
    private Coroutine revalidateCoroutine;
    private int sessionGeneration;
    // Non-menu/non-backdrop enter still awaiting coroutine completion; notified if cancelled before becoming active.
    private string pendingEnterKind;
    private int? pendingEnterBuildingId;

    // Saved camera state before entering the room.
    private Vector3 savedPos;
    private Quaternion savedRot;
    private float savedFov;
    private float savedNear;
    private Vector3 savedLoadCenter;

    // Look-around angles and walkable position in room-local space relative to initial gaze.
    private Vector3 currentEyeLocal;
    private Rect[] moveAreas;
    private float baseLocalYaw;
    private float baseLocalPitch;
    private float yawOffset;
    private float pitchOffset;
    private bool rotating;
    private Vector2 prevMouse;
    private double pressStartedAt;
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
    private Cubemap closedRoomReflection;
    private MaterialPropertyBlock roomAmbient;
    private bool pendingProbeRefresh;

    private static readonly int ShArId = Shader.PropertyToID("unity_SHAr");
    private static readonly int ShAgId = Shader.PropertyToID("unity_SHAg");
    private static readonly int ShAbId = Shader.PropertyToID("unity_SHAb");
    private static readonly int ShBrId = Shader.PropertyToID("unity_SHBr");
    private static readonly int ShBgId = Shader.PropertyToID("unity_SHBg");
    private static readonly int ShBbId = Shader.PropertyToID("unity_SHBb");
    private static readonly int ShCId = Shader.PropertyToID("unity_SHC");
    private static readonly int ProbesOcclusionId = Shader.PropertyToID("unity_ProbesOcclusion");

    // Screen-space dark fade overlay used for windowless / isolated exits, and top-left controls hint bar.
    private CanvasGroup fadeOverlay;
    private InteriorControlsHud controlsHud;
    private InteriorHotspotBillboardHud billboardHud;
    private GUIStyle tooltipStyle;
    private Texture2D tooltipBg;

    private bool ShouldShowControlsHud =>
        active
        && !exiting
        && !isLoadingBackdrop
        && !isLoadingTransition
        && !openingLocked
        && !suspended
        && roomRoot != null
        && !viewConfig.AutoExitAfterCurtain
        && (isMenuMode || GameStateManager.Instance == null || GameStateManager.Instance.IsWorldVisible);

    private bool ShouldShowHotspotBillboards =>
        active
        && !exiting
        && !isLoadingBackdrop
        && !isLoadingTransition
        && !openingLocked
        && !curtainOpening
        && !suspended
        && roomRoot != null
        && (isMenuMode || GameStateManager.Instance == null || GameStateManager.Instance.IsWorldVisible);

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
        controlsHud = new InteriorControlsHud(transform);
        billboardHud = new InteriorHotspotBillboardHud(transform);
        soundSource = gameObject.AddComponent<AudioSource>();
        soundSource.playOnAwake = false;
        soundSource.spatialBlend = 0f;
        hotspotClickSound = Resources.Load<AudioClip>(HotspotClickSoundResource);
        BindEvents();
    }

    private void OnDestroy()
    {
        ForceCloseImmediate();
        UnbindEvents();
        controlsHud?.Dispose();
        controlsHud = null;
        billboardHud?.Dispose();
        billboardHud = null;
        if (tooltipBg != null) Destroy(tooltipBg);
        if (fadeOverlay != null) Destroy(fadeOverlay.gameObject);
        DisposeOpeningScenes();
        if (Instance == this) Instance = null;
    }

    /// <summary>
    /// Cell streaming center while inside a windowed interior: the host building / room position.
    /// Returns false on isolated stages because Camera.main stays at the outdoor city viewpoint.
    /// </summary>
    public static bool TryGetLoadCenter(out Vector3 center)
    {
        if (!IsActive || UsesIsolatedCamera || Instance.roomRoot == null || Instance.suspended)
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
        bool menuMode = request.Variant == "menu" || request.GetPayloadBool("menu_mode");
        bool loadingBackdrop = request.Variant == "loading_backdrop";
        if (!menuMode && !loadingBackdrop)
        {
            pendingEnterKind = request.Kind;
            pendingEnterBuildingId = request.BuildingId;
        }
        else
        {
            pendingEnterKind = null;
            pendingEnterBuildingId = null;
        }
        enterCoroutine = StartCoroutine(EnterCoroutine(request, ++sessionGeneration));
    }

    /// <summary>
    /// Hold the viewport solid black from the first post-splash frame until the opening flow
    /// either shows first-launch captions or fades in the main-menu mayor's office.
    /// </summary>
    public void BeginStartupBlackout()
    {
        if (GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted()) return;
        openingGeneration++;
        StopOpeningScene();
        openingBlackout = true;
        openingLocked = true;
        EnsureFadeOverlay();
        SetFadeAlpha(1f);
        SyncControlsHudVisibility();
    }

    /// <summary>
    /// メインメニューの市長室で、スプラッシュ後の暗転と初回起動の導入を進める。
    /// 場面 0 は暗転のまま歓迎の字幕を待つ。場面 1 以降は部屋の準備を待って上下に黒帯を出し、その場面のカットを映す。
    /// 前の場面のカットが再生中なら、次の場面へ進む要求や通常終了(-1, skip=false)はそのカットを見終えるまで待ってから切り替える。
    /// 場面 -1 は既定の構図に戻して帯を外し(導入が無い起動では暗転からフェードインし)、部屋の操作を有効にする。skip=true のときは再生中のカットを待たずに中断する。
    /// onComplete(true, canAdvance) で Tauri に字幕を出してよいことと、その時点で次へ進んでよいかを知らせる。
    /// 字幕をカット開始と一緒に出す場面は canAdvance=false で返し、全カットを見終えたタイミングで onCutsFinished を呼ぶ。
    /// </summary>
    public IEnumerator PresentOpeningStage(int stage, bool skip = false, Action<bool, bool> onComplete = null, Action onCutsFinished = null)
    {
        int gen = ++openingGeneration;
        if (skip || stage == 0 || (stage > 0 && stage <= openingSceneStage)) StopOpeningScene();

        if (stage == 0)
        {
            openingBlackout = true;
            openingLocked = true;
            EnsureFadeOverlay();
            SetFadeAlpha(1f);
            SetHovered(null);
            SyncControlsHudVisibility();
            onComplete?.Invoke(true, true);
            yield break;
        }

        // 前の場面のカットが再生中なら途中で打ち切らず、見終えたところで次の場面や終了へ移る。
        while (openingSceneStage != 0)
        {
            if (!openingLocked || OpeningCancelled(gen))
            {
                onComplete?.Invoke(false, false);
                yield break;
            }
            yield return null;
        }

        if (stage > 0)
        {
            openingLocked = true;
            float deadline = Time.unscaledTime + OpeningReadyTimeoutSeconds;
            while (openingLocked && gen == openingGeneration && !IsMenuOverlayVisible && Time.unscaledTime < deadline)
            {
                if (GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted())
                {
                    onComplete?.Invoke(false, false);
                    yield break;
                }
                yield return null;
            }
            if (!openingLocked || gen != openingGeneration)
            {
                onComplete?.Invoke(false, false);
                yield break;
            }
            if (openingBlackout && cinemaBarsShown <= 0f)
            {
                // Let the newly built room render two frames behind black so shaders and lighting settle before fading in.
                for (int i = 0; i < 2; i++)
                {
                    if (!openingLocked || OpeningCancelled(gen))
                    {
                        onComplete?.Invoke(false, false);
                        yield break;
                    }
                    yield return null;
                }
            }
            SyncControlsHudVisibility();
            // 導入が終わるまで暗転幕はカットの切り替えに使う。
            openingBlackout = true;
            EnsureFadeOverlay();
            SetCinemaBars(1f);
            SetOpeningFocus(true);
            ShowAllTrophies(true);
            OpeningScene scene = OpeningScenes[stage - 1];
            bool captionReady = false;
            int sceneGen = ++openingSceneGeneration;
            openingSceneStage = stage;
            openingSceneCoroutine = StartCoroutine(PlayOpeningScene(scene, sceneGen, () => captionReady = true, onCutsFinished));
            if (openingSceneStage == 0) openingSceneCoroutine = null;
            while (!captionReady)
            {
                if (!openingLocked || OpeningCancelled(gen))
                {
                    onComplete?.Invoke(false, false);
                    yield break;
                }
                yield return null;
            }
            onComplete?.Invoke(true, scene.CaptionAfterCuts);
            yield break;
        }

        if (cinemaBarsShown > 0f)
        {
            yield return EndOpeningScenes(gen);
            if (OpeningCancelled(gen))
            {
                onComplete?.Invoke(false, false);
                yield break;
            }
        }
        else if (openingBlackout)
        {
            EnsureFadeOverlay();
            float startAlpha = fadeOverlay != null ? fadeOverlay.alpha : 1f;
            if (startAlpha > 0.001f)
            {
                float deadline = Time.unscaledTime + OpeningReadyTimeoutSeconds;
                while (gen == openingGeneration && !IsMenuOverlayVisible && Time.unscaledTime < deadline)
                {
                    if (GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted())
                    {
                        onComplete?.Invoke(false, false);
                        yield break;
                    }
                    yield return null;
                }
                if (gen != openingGeneration)
                {
                    onComplete?.Invoke(false, false);
                    yield break;
                }
                if (startAlpha >= 0.999f)
                {
                    // Let the newly built room render two frames behind black so shaders and lighting settle before fading in.
                    for (int i = 0; i < 2; i++)
                    {
                        if (OpeningCancelled(gen))
                        {
                            onComplete?.Invoke(false, false);
                            yield break;
                        }
                        yield return null;
                    }
                }
                yield return OpeningTween(OpeningFadeInDuration * startAlpha, gen, t => SetFadeAlpha(startAlpha * (1f - t)));
                if (OpeningCancelled(gen))
                {
                    onComplete?.Invoke(false, false);
                    yield break;
                }
            }
        }

        ClearOpeningPresentation(bringToForegroundIfMenu: true);
        onComplete?.Invoke(true, true);
    }

    private void StopOpeningScene()
    {
        openingSceneGeneration++;
        openingSceneStage = 0;
        if (openingSceneCoroutine != null)
        {
            StopCoroutine(openingSceneCoroutine);
            openingSceneCoroutine = null;
        }
    }

    /// <summary>Release any post-splash blackout, first-launch blackout, cinema bars, and interaction lock.</summary>
    public void ClearOpeningPresentation(bool bringToForegroundIfMenu = false)
    {
        openingGeneration++;
        StopOpeningScene();
        bool wasLocked = openingLocked;
        bool wasBlackout = openingBlackout;
        openingBlackout = false;
        openingLocked = false;
        SetCinemaBars(0f);
        SetOpeningFocus(false);
        if (wasLocked) ShowAllTrophies(false);
        if (wasBlackout && !exiting) SetFadeAlpha(0f);
        if (wasLocked || wasBlackout) SyncControlsHudVisibility();
        if (bringToForegroundIfMenu && wasLocked && active && isMenuMode && !exiting)
        {
            WindowUtil.BringToForeground();
        }
    }

    /// <summary>
    /// Keep (or immediately open) the closed-curtain mayor's office while a city loads behind Tips
    /// so the player stays inside the room without a black loading overlay.
    /// </summary>
    public void EnterLoadingBackdrop()
    {
        BindEvents();
        ClearOpeningPresentation();
        if (active && roomRoot != null && activeBuilder is MayorOfficeBuilder office && placement.IsIsolated)
        {
            sessionGeneration++;
            CancelCoroutines();
            pendingEnterKind = null;
            pendingEnterBuildingId = null;
            office.PrepareForLoadingBackdrop();
            exiting = false;
            isMenuMode = false;
            isLoadingBackdrop = true;
            isLoadingTransition = false;
            allowGameplayUi = false;
            currentHouseholdId = null;
            curtainRevealStarted = false;
            curtainOpening = false;
            keepWindowTypes = new[] { "tips" };
            SetHovered(null);
            hotspotCueElapsed = 0f;
            for (int i = 0; i < hotspots.Count; i++)
            {
                if (hotspots[i] != null) hotspots[i].Interactable = false;
            }
            activeBuilder?.SetCurtainOpen(0f);
            SetRoomEnvironment(false);
            ResetCameraPoseToViewConfig();
            SetFadeAlpha(0f);
            SyncControlsHudVisibility();
            LoadingOverlay.Refresh();
            GraphicsConfig.ApplyAntiAliasing();
            CameraController.Instance?.RefreshCameraModePresentation();
            return;
        }

        Enter(new InteriorEnterRequest
        {
            Kind = "mayor_office",
            BuildingId = null,
            Variant = "loading_backdrop",
            Floor = "top",
            KeepWindowTypes = new[] { "tips" },
        });
    }

    /// <summary>
    /// Record the newly loaded city's initial session camera without disturbing the active room camera,
    /// and update cell streaming so terrain and buildings load around the incoming city viewpoint.
    /// </summary>
    public void SetPendingSessionCamera(Vector3 pos, Quaternion rot)
    {
        savedPos = pos;
        savedRot = rot;
        savedLoadCenter = ComputeGroundPoint(pos, rot);
        CameraCellChecker.Instance?.ResetViewState();
    }

    public void UpdateRoom(InteriorUpdateRequest update)
    {
        if (!active || activeBuilder == null || update == null) return;
        activeBuilder.UpdateRoom(update);
        for (int i = 0; i < hotspots.Count; i++)
        {
            var spot = hotspots[i];
            if (spot == null) continue;
            if (update.Labels != null && update.Labels.TryGetValue(spot.HotspotId, out string label) && !string.IsNullOrEmpty(label))
            {
                spot.TooltipLabel = label;
                spot.MarkBillboardDirty();
            }
            if (spot.HasBillboardLabel && !string.IsNullOrEmpty(spot.BillboardTextureKey))
            {
                string png = update.GetString(spot.BillboardTextureKey);
                if (!string.IsNullOrEmpty(png)) spot.UpdateBillboardTexture(png);
            }
            spot.RefreshOriginalMaterials();
        }
    }

    public void Exit(string transition, string expectedKind = null)
    {
        if (!string.IsNullOrEmpty(expectedKind))
        {
            string activeOrPendingKind = active ? currentKind : pendingEnterKind;
            if (!string.Equals(activeOrPendingKind, expectedKind, StringComparison.Ordinal))
                return;
        }
        if (!active)
        {
            ForceCloseImmediate();
            return;
        }
        if (exiting) return;
        if (isLoadingTransition)
        {
            CloseImmediate("exited", restoreCamera: !isMenuMode && !isLoadingBackdrop);
            return;
        }
        string resolved = string.IsNullOrEmpty(transition) ? viewConfig.DefaultExitTransition : transition;
        if (resolved == "immediate")
        {
            CloseImmediate("exited", restoreCamera: !isMenuMode && !isLoadingBackdrop);
            return;
        }
        BeginExitTransition(resolved);
    }

    /// <summary>Immediately tear down the interior without animations (city switch, reset, shutdown, or mode handoff).</summary>
    public void ForceCloseImmediate(bool restoreCamera = false) => CloseImmediate("exited", restoreCamera);

    /// <summary>
    /// Hand Camera.main and the city around the room to the aerial photo and back. While suspended the room is hidden, the host
    /// building is shown whole, the camera uses the outdoor renderer, streaming follows the camera, and input is ignored.
    /// The caller restores the camera pose itself.
    /// </summary>
    public void SetSuspended(bool value)
    {
        if (suspended == value || roomRoot == null) return;
        suspended = value;
        roomRoot.SetActive(!value);
        if (isolatedCamera != null) isolatedCamera.enabled = !value;
        if (value)
        {
            ObjectVisibilityFilter.SetInteriorHiddenBuilding(null);
            BuildingManager.Instance?.SetInteriorOpening(null);
            RestoreInteriorRenderer();
        }
        else
        {
            ApplyRoomPlacementTransform();
            ApplyInteriorRenderer(ActiveViewCamera);
        }
        SetHovered(null);
        SyncControlsHudVisibility();
        CameraCellChecker.Instance?.ResetViewState();
    }

    private void CloseImmediate(string reason, bool restoreCamera = false)
    {
        sessionGeneration++;
        CancelCoroutines();
        bool wasActive = active;
        bool wasMenu = isMenuMode;
        bool wasLoadingTransition = isLoadingTransition;
        bool wasIsolated = isolatedCamera != null;
        string oldKind = currentKind;
        int? oldBuilding = pendingEnterBuildingId ?? placement.BuildingId;
        string cancelledKind = pendingEnterKind;
        int? cancelledBuilding = pendingEnterBuildingId;
        pendingEnterKind = null;
        pendingEnterBuildingId = null;
        active = false;
        exiting = false;
        isMenuMode = false;
        isLoadingBackdrop = false;
        isLoadingTransition = false;
        allowGameplayUi = false;
        currentHouseholdId = null;
        curtainRevealStarted = false;
        curtainOpening = false;
        keepWindowTypes = null;
        CleanupRoomAndFilter();
        if (!openingBlackout) SetFadeAlpha(0f);
        SyncControlsHudVisibility();
        if (wasActive && !wasIsolated && cameraRef != null && savedFov > 1f && savedNear > 0f)
        {
            cameraRef.fieldOfView = savedFov;
            cameraRef.nearClipPlane = savedNear;
            if ((wasLoadingTransition || restoreCamera) && CameraController.Instance != null
                && GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted())
            {
                Vector3 safePos = savedPos;
                safePos.y = Mathf.Max(safePos.y, Utils.GetGroundHeight(safePos) + 2f);
                CameraController.Instance.SetView(safePos, savedRot);
            }
        }
        LoadingOverlay.Refresh();
        if (wasActive)
        {
            exitFrame = Time.frameCount;
            IpcClient.Instance?.EmitInteriorState(false, oldKind, oldBuilding, reason, wasMenu);
            CameraController.Instance?.RefreshCameraModePresentation();
            CameraCellChecker.Instance?.ResetViewState();
        }
        if (!string.IsNullOrEmpty(cancelledKind) && (!wasActive || wasMenu || oldKind != cancelledKind))
        {
            // Notify the headless UI controller when a player room enter is cancelled before becoming active.
            IpcClient.Instance?.EmitInteriorState(false, cancelledKind, cancelledBuilding, reason, false);
        }
    }

    private void CloseCompetingModes()
    {
        DriveMode.Instance?.Close(true);
        CitizenFollow.Instance?.Stop(true);
        RadialMenuController.Instance?.CloseAndCancel();
        if (CameraController.Instance != null)
        {
            CameraController.Instance.StopCinematicMode();
            CameraController.Instance.SetFlyMode(false);
            CameraController.Instance.SetTopDownMode(false);
        }
    }

    private void CaptureSavedCamera()
    {
        savedPos = cameraRef.transform.position;
        savedRot = cameraRef.transform.rotation;
        savedFov = cameraRef.fieldOfView;
        savedNear = cameraRef.nearClipPlane;
        savedLoadCenter = ComputeGroundPoint(savedPos, savedRot);
    }

    private void ApplyRoomPlacementTransform()
    {
        if (roomRoot == null) return;
        roomRoot.transform.SetPositionAndRotation(placement.RoomPosition, placement.RoomRotation);
        // When the building model embeds an interior window marker, snap the room's window center directly onto it.
        if (placement.HasWindowAnchor)
        {
            Vector3 snappedPos = placement.WindowAnchorPos - placement.RoomRotation * viewConfig.WindowCenterLocal;
            roomRoot.transform.position = snappedPos;
            placement.RoomPosition = snappedPos;
        }

        // 窓の位置が確定した建物は、室内に重なる面だけを除き、窓下の外構や左右の別棟を残す。
        bool keepGrounds = viewConfig.HasWindow && placement.HasWindowAnchor;
        ObjectVisibilityFilter.SetInteriorHiddenBuilding(keepGrounds ? null : placement.BuildingId);
        Vector3 offset = placement.RoomPosition - placement.BuildingCenter;
        Vector3 right = roomRoot.transform.right;
        Vector3 forward = roomRoot.transform.forward;
        float x = Vector3.Dot(offset, right);
        var opening = Rect.MinMaxRect(x + viewConfig.OpeningX.x, offset.y, x + viewConfig.OpeningX.y, offset.y + RoomSize.y);
        float back = Vector3.Dot(offset, forward) + viewConfig.OpeningBackZ;
        BuildingManager.Instance?.SetInteriorOpening(keepGrounds ? placement.BuildingId : null, right, opening, forward, back);
    }

    private IEnumerator EnterCoroutine(InteriorEnterRequest request, int expectedGeneration)
    {
        bool menuMode = request.Variant == "menu" || request.GetPayloadBool("menu_mode");
        bool loadingBackdrop = request.Variant == "loading_backdrop";
        bool useLoadingOverlay = !menuMode && !loadingBackdrop && request.GetPayloadBool("use_loading_overlay");
        bool requestAllowGameplayUi = !menuMode && !loadingBackdrop && request.GetPayloadBool("allow_gameplay_ui");

        // Wait briefly for the initial session camera to settle so the exit target has the true default view.
        if (!menuMode && !loadingBackdrop)
        {
            float deadline = Time.unscaledTime + 5f;
            while (CameraController.Instance != null && !CameraController.Instance.IsSessionCameraReady && Time.unscaledTime < deadline)
                yield return null;
            if (expectedGeneration != sessionGeneration) yield break;
        }

        if (!BuilderFactories.TryGetValue(request.Kind, out Func<IInteriorRoomBuilder> factory))
        {
            pendingEnterKind = null;
            pendingEnterBuildingId = null;
            Debug.LogWarning($"InteriorMode: unknown interior kind '{request.Kind}'");
            IpcClient.Instance?.EmitInteriorState(false, request.Kind, request.BuildingId, "failed", menuMode);
            yield break;
        }

        // Camera.main returns null while LoadingOverlay disables the camera in GameState.Menu,
        // so fall back to CameraController's camera component.
        cameraRef = ResolveMainCamera();
        if (cameraRef == null)
        {
            pendingEnterKind = null;
            pendingEnterBuildingId = null;
            Debug.LogWarning($"InteriorMode: failed to resolve main camera for kind '{request.Kind}' (menu={menuMode})");
            IpcClient.Instance?.EmitInteriorState(false, request.Kind, request.BuildingId, "failed", menuMode);
            yield break;
        }

        // On isolated stages Camera.main stays at the outdoor city viewpoint; inside windowed rooms use savedPos/savedRot.
        Vector3 refPos = (active && !UsesIsolatedCamera) ? savedPos : cameraRef.transform.position;
        Quaternion refRot = (active && !UsesIsolatedCamera) ? savedRot : cameraRef.transform.rotation;

        // When entering from gameplay, cover the viewport with the shared LoadingOverlay first so jumping
        // from a distant camera and streaming cells around the destination building never pop or stutter.
        bool preparedUnderOverlay = false;
        if (useLoadingOverlay)
        {
            CloseCompetingModes();
            bool hadActiveRoomEarly = active;
            bool prevUsedIsolatedEarly = isolatedCamera != null;
            string prevKindEarly = currentKind;
            int? prevBuildingEarly = placement.BuildingId;
            bool prevMenuEarly = isMenuMode;
            bool prevBackdropEarly = isLoadingBackdrop;
            if (hadActiveRoomEarly) CleanupRoomAndFilter();
            if (!hadActiveRoomEarly || prevUsedIsolatedEarly) CaptureSavedCamera();
            preparedUnderOverlay = true;

            active = true;
            exiting = false;
            isMenuMode = false;
            isLoadingBackdrop = false;
            isLoadingTransition = true;
            allowGameplayUi = requestAllowGameplayUi;
            currentKind = request.Kind;
            currentHouseholdId = null;
            keepWindowTypes = null;
            curtainRevealStarted = false;
            curtainOpening = false;
            rotating = false;
            SetHovered(null);
            if (hadActiveRoomEarly && !prevMenuEarly && !prevBackdropEarly && !string.IsNullOrEmpty(prevKindEarly))
            {
                // Notify the previous room's UI controller (e.g. headless mayor_office_letter) after switching
                // currentKind so its close-triggered interior:exit(kind) cannot tear down the incoming room.
                IpcClient.Instance?.EmitInteriorState(false, prevKindEarly, prevBuildingEarly, "replaced", false);
            }
            SyncControlsHudVisibility();
            LoadingOverlay.Refresh();
            GraphicsConfig.ApplyAntiAliasing();
            CameraController.Instance?.RefreshCameraModePresentation();
            // Let Unity present one full frame of the opaque loading overlay before relocating the camera.
            yield return null;
            if (expectedGeneration != sessionGeneration) yield break;
        }

        if (request.Kind == HouseholdRoomBuilder.Kind)
        {
            yield return HouseholdRoomBuilder.LoadHousehold(request);
            if (expectedGeneration != sessionGeneration) yield break;
            if (request.Household == null)
            {
                CloseImmediate("failed");
                yield break;
            }
        }

        InteriorPlacementResult resolvedPlacement = default;
        yield return InteriorPlacement.Resolve(
            request,
            menuMode || loadingBackdrop,
            refPos,
            refRot,
            r => resolvedPlacement = r);
        if (expectedGeneration != sessionGeneration) yield break;
        if (request.Household != null && resolvedPlacement.Building == null)
        {
            CloseImmediate("failed");
            yield break;
        }

        if (!preparedUnderOverlay)
        {
            // Close competing camera / follow / drive modes cleanly before taking over the camera.
            CloseCompetingModes();
        }

        // Seamless in-place transition from an already-displayed room (menu / loading backdrop -> loaded city).
        if (!preparedUnderOverlay && active && roomRoot != null && activeBuilder != null && currentKind == request.Kind && !menuMode && !loadingBackdrop)
        {
            bool wasUsingIsolated = isolatedCamera != null;
            if (wasUsingIsolated && !resolvedPlacement.IsIsolated)
            {
                // Capture the live outdoor city camera before handing Camera.main over to the windowed room.
                CaptureSavedCamera();
            }

            placement = resolvedPlacement;
            keepWindowTypes = request.KeepWindowTypes;
            isMenuMode = false;
            isLoadingBackdrop = false;
            isLoadingTransition = false;
            allowGameplayUi = requestAllowGameplayUi;
            currentHouseholdId = request.Household?.agent_id;
            curtainRevealStarted = false;
            curtainOpening = false;
            exiting = false;
            rotating = false;
            SetHovered(null);

            roomRoot.transform.SetPositionAndRotation(placement.RoomPosition, placement.RoomRotation);

            if (activeBuilder.TrySeamlessTransition(
                roomRoot.transform,
                request,
                placement,
                hotspots,
                this,
                ApplyInteriorRenderingToSubtree,
                out InteriorViewConfig nextConfig))
            {
                viewConfig = nextConfig;
                ApplyRoomPlacementTransform();
                if (wasUsingIsolated && !placement.IsIsolated)
                {
                    RestoreInteriorRenderer();
                    DestroyIsolatedCamera();
                    LoadingOverlay.Refresh();
                    ApplyInteriorRenderer(cameraRef);
                    cameraRef.enabled = true;
                    cameraRef.orthographic = false;
                    cameraRef.fieldOfView = viewConfig.FieldOfView > 1f ? viewConfig.FieldOfView : 56f;
                    cameraRef.nearClipPlane = viewConfig.NearClipPlane > 0.005f ? viewConfig.NearClipPlane : 0.06f;
                }
                RefreshInteriorLightingForRoom(roomRoot.transform);
                ResetCameraPoseToViewConfig();
                RebuildHotspotCuePhases();
                billboardHud?.Clear();
                hotspotCueElapsed = 0f;

                pendingEnterKind = null;
                pendingEnterBuildingId = null;
                SyncControlsHudVisibility();
                GraphicsConfig.ApplyAntiAliasing();
                IpcClient.Instance?.EmitInteriorState(true, currentKind, placement.BuildingId, "entered", false,
                    allowGameplayUi: allowGameplayUi);
                CameraController.Instance?.RefreshCameraModePresentation();
                CameraCellChecker.Instance?.ResetViewState();
                enterCoroutine = null;
                yield break;
            }
        }

        if (!preparedUnderOverlay)
        {
            bool hadActiveRoom = active;
            bool prevUsedIsolated = isolatedCamera != null;
            string prevKind = currentKind;
            int? prevBuilding = placement.BuildingId;
            bool prevMenu = isMenuMode;
            bool prevBackdrop = isLoadingBackdrop;
            if (hadActiveRoom) CleanupRoomAndFilter();
            if (!hadActiveRoom || prevUsedIsolated) CaptureSavedCamera();
            currentKind = request.Kind;
            if (hadActiveRoom && !prevMenu && !prevBackdrop && !string.IsNullOrEmpty(prevKind))
            {
                IpcClient.Instance?.EmitInteriorState(false, prevKind, prevBuilding, "replaced", false);
            }
        }

        placement = resolvedPlacement;
        currentKind = request.Kind;
        currentHouseholdId = request.Household?.agent_id;
        keepWindowTypes = useLoadingOverlay ? null : request.KeepWindowTypes;
        isMenuMode = menuMode;
        isLoadingBackdrop = loadingBackdrop;
        isLoadingTransition = useLoadingOverlay;
        allowGameplayUi = requestAllowGameplayUi;
        curtainRevealStarted = false;
        curtainOpening = false;
        active = true;
        exiting = false;
        rotating = false;
        SetHovered(null);

        roomRoot = new GameObject($"Interior_{request.Kind}");
        roomRoot.transform.SetPositionAndRotation(placement.RoomPosition, placement.RoomRotation);
        hotspots.Clear();

        activeBuilder = factory();
        try
        {
            activeBuilder.Build(roomRoot.transform, request, placement, hotspots, out viewConfig);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            CloseImmediate("failed");
            yield break;
        }
        RebuildHotspotCuePhases();
        hotspotCueElapsed = 0f;
        ApplyRoomPlacementTransform();

        Camera viewCam = placement.IsIsolated ? EnsureIsolatedCamera() : cameraRef;
        SetupInteriorLighting(roomRoot.transform, viewCam);

        // Apply camera pose and projection to the active interior view camera (isolatedCamera for off-map stages,
        // Camera.main for windowed in-city rooms so the outdoor world renders through the window).
        viewCam.enabled = true;
        viewCam.orthographic = false;
        viewCam.fieldOfView = viewConfig.FieldOfView > 1f ? viewConfig.FieldOfView : 56f;
        viewCam.nearClipPlane = viewConfig.NearClipPlane > 0.005f ? viewConfig.NearClipPlane : 0.06f;

        ResetCameraPoseToViewConfig();
        CameraCellChecker.Instance?.ResetViewState();

        if (useLoadingOverlay)
        {
            if (!placement.IsIsolated && CellDataLoader.Instance != null)
            {
                // Let CameraCellChecker submit the cell change around the destination room before polling readiness.
                yield return null;
                if (expectedGeneration != sessionGeneration) yield break;

                int readyFrames = 0;
                float deadline = Time.unscaledTime + LoadingTransitionTimeoutSeconds;
                while (readyFrames < 3 && Time.unscaledTime < deadline)
                {
                    bool ready = CellDataLoader.Instance == null || CellDataLoader.Instance.IsInitialSceneReady;
                    readyFrames = ready ? readyFrames + 1 : 0;
                    yield return null;
                    if (expectedGeneration != sessionGeneration) yield break;
                }

                // Re-resolve placement once surrounding terrain and the host building have streamed in
                // so the window height matches the detailed building rather than overview terrain.
                if (placement.BuildingId.HasValue)
                {
                    InteriorPlacementResult refreshed = default;
                    yield return InteriorPlacement.Resolve(
                        request,
                        false,
                        refPos,
                        refRot,
                        r => refreshed = r);
                    if (expectedGeneration != sessionGeneration) yield break;
                    if (request.Household != null && (refreshed.Building == null || refreshed.BuildingId != placement.BuildingId))
                    {
                        CloseImmediate("failed");
                        yield break;
                    }
                    if (!refreshed.IsIsolated && refreshed.BuildingId == placement.BuildingId)
                    {
                        placement = refreshed;
                        ApplyRoomPlacementTransform();
                        ResetCameraPoseToViewConfig();
                        RefreshInteriorLightingForRoom(roomRoot.transform);
                    }
                }
            }

            // 地盤高の再解決後の室内を一度描画してからカバーを外す。
            yield return null;
            if (expectedGeneration != sessionGeneration) yield break;
            keepWindowTypes = request.KeepWindowTypes;
            isLoadingTransition = false;
        }

        pendingEnterKind = null;
        pendingEnterBuildingId = null;
        SyncControlsHudVisibility();
        LoadingOverlay.Refresh();
        GraphicsConfig.ApplyAntiAliasing();
        enterCoroutine = null;
        if (!loadingBackdrop)
        {
            // Emit entered before RefreshCameraModePresentation uncloaks gameplay UI so Tauri closes
            // leftover outdoor popups and disables 3D-edit HUD icons before they reappear.
            IpcClient.Instance?.EmitInteriorState(true, currentKind, placement.BuildingId, "entered", isMenuMode,
                request.Household?.agent_id, (activeBuilder as HouseholdRoomBuilder)?.Powered, allowGameplayUi);
        }
        CameraController.Instance?.RefreshCameraModePresentation();
        if ((isMenuMode && !openingLocked) || useLoadingOverlay)
        {
            // Bring Unity to the foreground so hotspots, movement, and Escape work immediately without an extra click.
            WindowUtil.BringToForeground();
        }
    }

    private void SetupInteriorLighting(Transform parent, Camera viewCam)
    {
        IsolateOutdoorSun();
        ApplyInteriorRenderer(viewCam);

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

        roomReflectionProbe = CreateRoomReflectionProbe(parent);
        RefreshInteriorLightingForRoom(parent);
    }

    private void RefreshInteriorLightingForRoom(Transform parent)
    {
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
        SetRoomEnvironment(!viewConfig.CurtainStartsClosed);
        pendingProbeRefresh = roomReflectionProbe.mode == ReflectionProbeMode.Realtime;
    }

    private void ApplyInteriorRenderingToSubtree(GameObject subtree)
    {
        if (subtree == null || roomRoot == null) return;
        foreach (Renderer renderer in subtree.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null || renderer is ParticleSystemRenderer) continue;
            renderer.renderingLayerMask = InteriorLightLayer;
            renderer.lightProbeUsage = LightProbeUsage.CustomProvided;
            renderer.SetPropertyBlock(roomAmbient);
        }
    }

    private void SetRoomEnvironment(bool curtainOpen)
    {
        bool daylight = curtainOpen && viewConfig.HasWindow && !placement.IsIsolated;
        Transform room = roomRoot.transform;
        roomAmbient = BuildInteriorAmbientBlock(room, daylight, viewConfig.AmbientIntensity ?? 1f);
        ApplyInteriorRenderingToSubtree(roomRoot);

        // 反射の境界が天井や壁に重なると、屋外の空が混ざる。部屋の回転を含む外接箱の外で混ぜる。
        var probe = roomReflectionProbe;
        probe.intensity = viewConfig.AmbientIntensity ?? 1f;
        Vector3 right = room.right * RoomSize.x;
        Vector3 forward = room.forward * RoomSize.z;
        probe.size = new Vector3(Mathf.Abs(right.x) + Mathf.Abs(forward.x), RoomSize.y,
            Mathf.Abs(right.z) + Mathf.Abs(forward.z)) + Vector3.one * 0.2f;
        probe.blendDistance = 0.05f;
        if (QualitySettings.realtimeReflectionProbes)
        {
            // 閉幕中も室内だけを撮って石の天板に照明と布を映す。背景に屋外の空を混ぜない。
            probe.mode = ReflectionProbeMode.Realtime;
            probe.clearFlags = daylight ? ReflectionProbeClearFlags.Skybox : ReflectionProbeClearFlags.SolidColor;
            probe.backgroundColor = new Color(0.12f, 0.08f, 0.05f);
            probe.farClipPlane = daylight ? 1000f : 6f;
            probe.RenderProbe();
        }
        else
        {
            // リアルタイム反射が無効な画質でも屋外の既定キューブマップへ戻さない。
            if (closedRoomReflection == null)
            {
                const int size = 16;
                closedRoomReflection = new Cubemap(size, TextureFormat.RGBA32, true) { name = "ClosedRoomReflection" };
                var pixels = new Color[size * size];
                Array.Fill(pixels, new Color(0.12f, 0.08f, 0.05f));
                for (int face = 0; face < 6; face++)
                    closedRoomReflection.SetPixels(pixels, (CubemapFace)face);
                closedRoomReflection.Apply(true, true);
            }
            probe.mode = ReflectionProbeMode.Custom;
            probe.customBakedTexture = closedRoomReflection;
        }
        pendingProbeRefresh = false;
    }

    /// <summary>
    /// Dedicated Base camera for isolated off-map stages (menu, loading backdrop, windowless rooms).
    /// Keeps Camera.main untouched at the outdoor city viewpoint so terrain/building/path streaming
    /// and LOD evaluation run against the real city camera during background loading.
    /// </summary>
    private Camera EnsureIsolatedCamera()
    {
        if (isolatedCamera != null) return isolatedCamera;
        var go = new GameObject("InteriorIsolatedCamera");
        go.transform.SetParent(transform, false);
        isolatedCamera = go.AddComponent<Camera>();
        isolatedCamera.clearFlags = CameraClearFlags.SolidColor;
        isolatedCamera.backgroundColor = Color.black;
        isolatedCamera.cullingMask = ~(1 << 5);
        isolatedCamera.depth = (cameraRef != null ? cameraRef.depth : -1f) + 1f;
        isolatedCamera.allowHDR = cameraRef != null ? cameraRef.allowHDR : true;
        isolatedCamera.allowMSAA = cameraRef != null ? cameraRef.allowMSAA : true;
        isolatedCamera.farClipPlane = 80f;
        isolatedCamera.orthographic = false;

        var urpData = isolatedCamera.GetUniversalAdditionalCameraData();
        if (urpData != null)
        {
            urpData.renderType = CameraRenderType.Base;
            urpData.renderShadows = true;
            urpData.renderPostProcessing = true;
            if (cameraRef != null)
            {
                var mainData = cameraRef.GetUniversalAdditionalCameraData();
                if (mainData != null)
                {
                    urpData.antialiasing = mainData.antialiasing;
                    urpData.antialiasingQuality = mainData.antialiasingQuality;
                    urpData.volumeLayerMask = mainData.volumeLayerMask;
                    urpData.dithering = mainData.dithering;
                    urpData.stopNaN = mainData.stopNaN;
                }
            }
            GraphicsConfig.ApplyCameraAntiAliasing(isolatedCamera);
        }
        return isolatedCamera;
    }

    private void DestroyIsolatedCamera()
    {
        if (isolatedCamera != null)
        {
            // Disable immediately because Destroy defers removal until after this frame renders.
            isolatedCamera.enabled = false;
            isolatedCamera.gameObject.SetActive(false);
            Destroy(isolatedCamera.gameObject);
            isolatedCamera = null;
        }
    }

    private void ApplyInteriorRenderer(Camera targetCamera)
    {
        RestoreInteriorRenderer();
        if (targetCamera == null) return;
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

        var camData = targetCamera.GetUniversalAdditionalCameraData();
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
    private static MaterialPropertyBlock BuildInteriorAmbientBlock(Transform room, bool windowed, float intensity)
    {
        Vector3 up = room.up;
        Vector3 fwd = room.forward;

        // Accumulate non-negative linear hemisphere contributions: E(N) = constTerm + dot(dirTerm, N).
        Color constTerm = windowed ? new Color(0.055f, 0.050f, 0.045f) : new Color(0.058f, 0.050f, 0.042f);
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

        // 窓側を向く面には天空光を足し、逆光になる面と床には室内で反射した分だけを残す。
        AddHemisphere(up, windowed ? new Color(0.094f, 0.086f, 0.077f) : new Color(0.115f, 0.097f, 0.079f));
        AddHemisphere(-up, windowed ? new Color(0.064f, 0.056f, 0.049f) : new Color(0.073f, 0.062f, 0.052f));
        AddHemisphere(fwd, windowed ? new Color(0.19f, 0.204f, 0.225f) : new Color(0.052f, 0.047f, 0.04f));
        AddHemisphere(-fwd, new Color(0.058f, 0.051f, 0.045f));

        var sh = new SphericalHarmonicsL2();
        sh[0, 0] = constTerm.r; sh[0, 3] = dirR.x; sh[0, 1] = dirR.y; sh[0, 2] = dirR.z;
        sh[1, 0] = constTerm.g; sh[1, 3] = dirG.x; sh[1, 1] = dirG.y; sh[1, 2] = dirG.z;
        sh[2, 0] = constTerm.b; sh[2, 3] = dirB.x; sh[2, 1] = dirB.y; sh[2, 2] = dirB.z;

        var coeffs = new SHCoefficients(sh * intensity);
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

    private ReflectionProbe CreateRoomReflectionProbe(Transform parent)
    {
        var go = new GameObject("InteriorReflectionProbe");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0f, RoomSize.y * 0.5f, 0f);
        var probe = go.AddComponent<ReflectionProbe>();
        probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
        probe.boxProjection = true;
        probe.resolution = 256;
        probe.importance = 10;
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
        if (ipc != IpcClient.Instance) BindEvents();
        // 導入の字幕は Tauri の「次へ」で進む。3D 側にフォーカスがあっても Enter と Space で進められるよう、確定キーとして知らせる。
        if (openingLocked && Application.isFocused && (InputUtil.WorldEnterWasPressed || InputUtil.KeyWasPressedThisFrame(Key.Space)))
            IpcClient.Instance?.EmitConfirmKey();
        if (!active)
        {
            SyncControlsHudVisibility();
            return;
        }
        if (!isMenuMode && !isLoadingBackdrop && GameStateManager.Instance != null && !GameStateManager.Instance.IsGameStarted())
        {
            ForceCloseImmediate();
            return;
        }
        if (exiting || isLoadingTransition || suspended)
        {
            SyncControlsHudVisibility();
            SetHovered(null);
            return;
        }

        // During background loading (e.g. sessions without a mayor's office intro), exit smoothly once revealed.
        if (isLoadingBackdrop)
        {
            SyncControlsHudVisibility();
            SetHovered(null);
            if (GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted() && GameStateManager.Instance.IsWorldVisible)
            {
                BeginExitTransition("fade_to_default");
            }
            return;
        }

        // Wait until the loading screen lifts before accepting look-around, clicks, Escape, or curtain reveal.
        if (!isMenuMode && GameStateManager.Instance != null && !GameStateManager.Instance.IsWorldVisible)
        {
            SyncControlsHudVisibility();
            SetHovered(null);
            return;
        }
        SyncControlsHudVisibility();
        if (pendingProbeRefresh)
        {
            pendingProbeRefresh = false;
            if (roomReflectionProbe != null) roomReflectionProbe.RenderProbe();
        }

        if (!isMenuMode && viewConfig.OpenCurtainOnReveal && !curtainRevealStarted)
        {
            curtainRevealStarted = true;
            curtainOpening = true;
            curtainCoroutine = StartCoroutine(CurtainOpenCoroutine(sessionGeneration));
        }

        if (!isMenuMode && !curtainOpening && Application.isFocused && InputUtil.KeyWasPressedThisFrame(Key.Escape))
        {
            // 長押し中の Esc は操作の取消しに使い、訪問そのものは終了しない。
            if (pressedHotspot != null || (!viewConfig.AllowEscapeExit && !viewConfig.AutoExitAfterCurtain))
                pressedHotspot = null;
            else if (viewConfig.AllowEscapeExit)
            {
                escapeExitFrame = Time.frameCount;
                BeginExitTransition(viewConfig.DefaultExitTransition, backOut: true);
            }
            else
                BeginExitTransition(viewConfig.DefaultExitTransition);
            return;
        }

        if (openingLocked)
        {
            SetHovered(null);
            return;
        }

        HandleLookAround();
        HandleMovement();
        if (!curtainOpening)
        {
            HandleHotspots();
            billboardHud?.Sync(roomRoot != null ? roomRoot.transform : null, ActiveViewCamera, hotspots, hoveredHotspot, Time.unscaledDeltaTime);
            RenderHotspotCues(allowCue: true);
        }
        else
        {
            billboardHud?.SetVisible(false);
            SetHovered(null);
            hotspotCueElapsed = 0f;
            RenderHotspotCues(allowCue: false);
        }
    }

    private IEnumerator CurtainOpenCoroutine(int expectedGeneration)
    {
        bool skipped = false;
        float wait = 0f;
        while (wait < CurtainRevealDelay)
        {
            if (expectedGeneration != sessionGeneration) yield break;
            if (SkipPressed()) { skipped = true; break; }
            wait += Time.unscaledDeltaTime;
            yield return null;
        }

        if (!skipped)
        {
            float elapsed = 0f;
            while (elapsed < CurtainOpenDuration)
            {
                if (expectedGeneration != sessionGeneration) yield break;
                if (SkipPressed()) { skipped = true; break; }
                elapsed += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(elapsed / CurtainOpenDuration);
                activeBuilder?.SetCurtainOpen(Mathf.SmoothStep(0f, 1f, u));
                yield return null;
            }
        }

        if (expectedGeneration != sessionGeneration) yield break;
        activeBuilder?.SetCurtainOpen(1f);
        SetRoomEnvironment(true);
        curtainOpening = false;
        curtainCoroutine = null;

        if (viewConfig.AutoExitAfterCurtain)
        {
            if (!skipped)
            {
                float pause = 0f;
                while (pause < AutoExitAfterCurtainDelay)
                {
                    if (expectedGeneration != sessionGeneration) yield break;
                    if (SkipPressed()) break;
                    pause += Time.unscaledDeltaTime;
                    yield return null;
                }
            }
            if (expectedGeneration == sessionGeneration && active && !exiting)
            {
                BeginExitTransition(viewConfig.DefaultExitTransition);
            }
        }
    }

    private void HandleLookAround()
    {
        if (!Application.isFocused || viewConfig.AutoExitAfterCurtain)
        {
            rotating = false;
            return;
        }
        if (InputUtil.RightMouseWasPressedThisFrame)
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                rotating = false;
                return;
            }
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

    private void HandleMovement()
    {
        if (!Application.isFocused || roomRoot == null || viewConfig.AutoExitAfterCurtain) return;

        float moveX = 0f;
        float moveZ = 0f;
        if (InputUtil.KeyPressed(Key.D) || InputUtil.KeyPressed(Key.RightArrow)) moveX += 1f;
        if (InputUtil.KeyPressed(Key.A) || InputUtil.KeyPressed(Key.LeftArrow)) moveX -= 1f;
        if (InputUtil.KeyPressed(Key.W) || InputUtil.KeyPressed(Key.UpArrow)) moveZ += 1f;
        if (InputUtil.KeyPressed(Key.S) || InputUtil.KeyPressed(Key.DownArrow)) moveZ -= 1f;
        if (moveX == 0f && moveZ == 0f) return;

        // Horizontal movement along the camera's current yaw only; keep eye height fixed with no bobbing.
        float yawRad = (baseLocalYaw + yawOffset) * Mathf.Deg2Rad;
        float sin = Mathf.Sin(yawRad);
        float cos = Mathf.Cos(yawRad);
        Vector3 localForward = new Vector3(sin, 0f, cos);
        Vector3 localRight = new Vector3(cos, 0f, -sin);
        Vector3 dir = localForward * moveZ + localRight * moveX;
        if (dir.sqrMagnitude > 1f) dir.Normalize();

        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        Vector3 next = currentEyeLocal + dir * (MoveSpeed * dt);
        Vector2 reach = ClampToMoveAreas(new Vector2(next.x, next.z));
        next = new Vector3(reach.x, viewConfig.EyeLocal.y, reach.y);
        if ((next - currentEyeLocal).sqrMagnitude < 1e-10f) return;

        currentEyeLocal = next;
        ApplyCameraPose();
    }

    private void ResetCameraPoseToViewConfig()
    {
        Vector3 localDir = (viewConfig.LookAtLocal - viewConfig.EyeLocal).normalized;
        Quaternion baseLocalRot = Quaternion.LookRotation(localDir, Vector3.up);
        Vector3 baseEuler = baseLocalRot.eulerAngles;
        baseLocalYaw = baseEuler.y;
        baseLocalPitch = baseEuler.x > 180f ? baseEuler.x - 360f : baseEuler.x;
        currentEyeLocal = viewConfig.EyeLocal;
        yawOffset = 0f;
        pitchOffset = 0f;
        ResolveMoveBounds();
        ApplyCameraPose();
    }

    // 重なった長方形の間は、移動先に最も近い範囲へ寄せることで行き来する。
    private Vector2 ClampToMoveAreas(Vector2 target)
    {
        Vector2 best = target;
        float bestDistance = float.PositiveInfinity;
        foreach (Rect area in moveAreas)
        {
            var reach = new Vector2(Mathf.Clamp(target.x, area.xMin, area.xMax), Mathf.Clamp(target.y, area.yMin, area.yMax));
            float distance = (reach - target).sqrMagnitude;
            if (distance < bestDistance)
            {
                best = reach;
                bestDistance = distance;
            }
        }
        return best;
    }

    private void ResolveMoveBounds()
    {
        Vector3 eye = viewConfig.EyeLocal;
        if (viewConfig.MoveAreas != null && viewConfig.MoveAreas.Length > 0)
        {
            moveAreas = (Rect[])viewConfig.MoveAreas.Clone();
            Rect first = moveAreas[0];
            moveAreas[0] = Rect.MinMaxRect(Mathf.Min(first.xMin, eye.x), Mathf.Min(first.yMin, eye.z),
                Mathf.Max(first.xMax, eye.x), Mathf.Max(first.yMax, eye.z));
            return;
        }

        // Fallback when a room builder omits explicit bounds: derive local XZ bounds from room meshes inset by a wall margin.
        if (roomRoot != null && TryComputeRoomLocalXZBounds(roomRoot.transform, out Vector2 minXZ, out Vector2 maxXZ))
        {
            float minX = minXZ.x + DefaultWallMargin;
            float maxX = maxXZ.x - DefaultWallMargin;
            float minZ = minXZ.y + DefaultWallMargin;
            float maxZ = maxXZ.y - DefaultWallMargin;
            if (minX > maxX) minX = maxX = eye.x;
            if (minZ > maxZ) minZ = maxZ = eye.z;
            moveAreas = new[] { Rect.MinMaxRect(Mathf.Min(minX, eye.x), Mathf.Min(minZ, eye.z), Mathf.Max(maxX, eye.x), Mathf.Max(maxZ, eye.z)) };
            return;
        }

        moveAreas = new[] { new Rect(eye.x, eye.z, 0f, 0f) };
    }

    private static bool TryComputeRoomLocalXZBounds(Transform root, out Vector2 minXZ, out Vector2 maxXZ)
    {
        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minZ = float.PositiveInfinity;
        float maxZ = float.NegativeInfinity;
        bool found = false;

        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(false))
        {
            if (mf == null || mf.sharedMesh == null) continue;
            Bounds b = mf.sharedMesh.bounds;
            Vector3 c = b.center;
            Vector3 e = b.extents;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Vector3 localCorner = new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z);
                        Vector3 roomLocal = root.InverseTransformPoint(mf.transform.TransformPoint(localCorner));
                        if (roomLocal.x < minX) minX = roomLocal.x;
                        if (roomLocal.x > maxX) maxX = roomLocal.x;
                        if (roomLocal.z < minZ) minZ = roomLocal.z;
                        if (roomLocal.z > maxZ) maxZ = roomLocal.z;
                        found = true;
                    }
                }
            }
        }

        minXZ = found ? new Vector2(minX, minZ) : Vector2.zero;
        maxXZ = found ? new Vector2(maxX, maxZ) : Vector2.zero;
        return found;
    }

    private void ApplyCameraPose()
    {
        Camera viewCam = ActiveViewCamera;
        if (viewCam == null || roomRoot == null) return;
        Transform t = roomRoot.transform;
        Vector3 worldPos = t.TransformPoint(currentEyeLocal);
        Quaternion localRot = Quaternion.Euler(baseLocalPitch + pitchOffset, baseLocalYaw + yawOffset, 0f);
        viewCam.transform.SetPositionAndRotation(worldPos, t.rotation * localRot);
    }

    private void SyncControlsHudVisibility()
    {
        controlsHud?.SetVisible(ShouldShowControlsHud);
        if (!ShouldShowHotspotBillboards) billboardHud?.SetVisible(false);
    }

    private void HandleHotspots()
    {
        if (ActiveViewCamera == null || roomRoot == null || !Application.isFocused
            || (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()))
        {
            SetHovered(null);
            return;
        }

        InteriorHotspot hitHotspot = RaycastHotspot(InputUtil.MousePosition);
        SetHovered(hitHotspot);

        if (InputUtil.LeftMouseWasPressedThisFrame && hitHotspot != null && hitHotspot.Interactable)
        {
            pressStartedAt = Time.unscaledTimeAsDouble;
            clickDownPos = InputUtil.MousePosition;
            pressedHotspot = hitHotspot;
        }
        if (pressedHotspot == null) return;

        // 長押しは対象の上での手ぶれを許容し、離すのを待たずに一度だけ確定する。
        if (pressedHotspot.HoldDuration > 0f)
        {
            if (!InputUtil.LeftMouseIsPressed || hitHotspot != pressedHotspot || !pressedHotspot.Interactable || rotating)
            {
                pressedHotspot = null;
                return;
            }
            if (Time.unscaledTimeAsDouble - pressStartedAt < pressedHotspot.HoldDuration) return;
        }
        else
        {
            if (((Vector2)InputUtil.MousePosition - clickDownPos).sqrMagnitude > ClickDragThresholdSqr)
            {
                pressedHotspot = null;
                return;
            }
            if (!InputUtil.LeftMouseWasReleasedThisFrame) return;
        }

        InteriorHotspot clicked = pressedHotspot;
        pressedHotspot = null;
        if (clicked == hitHotspot && clicked.Interactable)
        {
            PlayHotspotClickSound();
            if (clicked.HotspotId == HouseholdRoomBuilder.ExitDoor)
                BeginExitTransition(viewConfig.DefaultExitTransition, backOut: true);
            else
                IpcClient.Instance?.EmitInteriorHotspotClicked(currentKind, clicked.HotspotId);
        }
    }

    private InteriorHotspot RaycastHotspot(Vector2 screenPos)
    {
        Camera viewCam = ActiveViewCamera;
        if (viewCam == null) return null;
        Ray ray = viewCam.ScreenPointToRay(screenPos);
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
        if (next == null) pressedHotspot = null;
        if (hoveredHotspot == next) return;
        if (hoveredHotspot != null) hoveredHotspot.SetHovered(false);
        hoveredHotspot = next;
        if (hoveredHotspot != null) hoveredHotspot.SetHovered(true);
    }

    private void RebuildHotspotCuePhases()
    {
        hotspotCuePhases.Clear();
        if (hotspots.Count == 0) return;

        // Space sweep phases evenly only across cue-enabled HotspotIds so disabled props do not consume cycle slots
        // while separate highlighted targets glide sequentially rather than flashing in lockstep.
        var groupIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        int groupCount = 0;
        for (int i = 0; i < hotspots.Count; i++)
        {
            InteriorHotspot spot = hotspots[i];
            if (spot == null || !spot.ShowIdleCue) continue;
            string key = !string.IsNullOrEmpty(spot.HotspotId) ? spot.HotspotId : i.ToString();
            if (!groupIndex.ContainsKey(key))
                groupIndex[key] = groupCount++;
        }

        float step = groupCount > 1 ? InteriorHotspot.CueCycleDuration / groupCount : 0f;
        for (int i = 0; i < hotspots.Count; i++)
        {
            InteriorHotspot spot = hotspots[i];
            if (spot == null || !spot.ShowIdleCue)
            {
                hotspotCuePhases.Add(0f);
                continue;
            }
            string key = !string.IsNullOrEmpty(spot.HotspotId) ? spot.HotspotId : i.ToString();
            hotspotCuePhases.Add(groupIndex[key] * step);
        }
    }

    private void RenderHotspotCues(bool allowCue)
    {
        if (hotspots.Count == 0) return;
        Camera viewCam = ActiveViewCamera;
        if (viewCam == null) return;

        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (allowCue) hotspotCueElapsed += dt;

        for (int i = 0; i < hotspots.Count; i++)
        {
            InteriorHotspot spot = hotspots[i];
            if (spot == null) continue;
            float phase = i < hotspotCuePhases.Count ? hotspotCuePhases[i] : 0f;
            spot.RenderCue(viewCam, hotspotCueElapsed, phase, allowCue, dt);
        }
    }

    private void BeginExitTransition(string transition, bool backOut = false)
    {
        if (!active || exiting) return;
        exiting = true;
        curtainOpening = false;
        if (curtainCoroutine != null) { StopCoroutine(curtainCoroutine); curtainCoroutine = null; }
        SetHovered(null);
        // Hide the kept intro windows immediately while the exit animation plays.
        keepWindowTypes = null;
        SyncControlsHudVisibility();
        CameraController.Instance?.RefreshCameraModePresentation();
        if (exitCoroutine != null) StopCoroutine(exitCoroutine);
        exitCoroutine = StartCoroutine(ExitTransitionCoroutine(transition, sessionGeneration, backOut));
    }

    private IEnumerator ExitTransitionCoroutine(string transition, int expectedGeneration, bool backOut)
    {
        Vector3 targetPos = UsesIsolatedCamera && cameraRef != null ? cameraRef.transform.position : savedPos;
        Quaternion targetRot = UsesIsolatedCamera && cameraRef != null ? cameraRef.transform.rotation : savedRot;
        bool takeOffice = transition == "take_office" && viewConfig.ExitSeatLocal.HasValue;
        backOut |= takeOffice;
        if (transition == "take_office") transition = viewConfig.DefaultExitTransition;

        if (transition == "pullout_overlook" && !placement.IsIsolated && roomRoot != null && cameraRef != null)
        {
            Vector3 roomOrigin = placement.RoomPosition;
            bool distantSavedReturn = viewConfig.ReturnToSavedCameraOnExit
                && Vector3.Distance(roomOrigin, savedPos) > DirectPulloutMaxDistance;
            if (!viewConfig.ReturnToSavedCameraOnExit || distantSavedReturn)
            {
                ComputeBuildingOverlookView(out targetPos, out targetRot);
            }
            if (takeOffice)
            {
                Pose seat = viewConfig.ExitSeatLocal.Value.GetTransformedBy(roomRoot.transform);
                Transform cam = cameraRef.transform;
                Pose start = new Pose(cam.position, cam.rotation);
                float time = 0f;
                while (time < SeatApproachDuration + SeatPauseDuration)
                {
                    yield return null;
                    if (expectedGeneration != sessionGeneration) yield break;
                    if (SkipPressed())
                    {
                        FinishExit(targetPos, targetRot);
                        yield break;
                    }
                    time += Time.unscaledDeltaTime;
                    Pose pose = SeatApproachPose(start, seat, time / SeatApproachDuration);
                    cam.SetPositionAndRotation(pose.position, pose.rotation);
                }
            }

            // 着席時も窓を通過する時刻と奥行きは標準視点からの引きと揃える。
            Vector3 p0 = takeOffice ? roomRoot.transform.TransformPoint(viewConfig.EyeLocal) : cameraRef.transform.position;
            Vector3 seatPos = cameraRef.transform.position;
            Quaternion r0 = cameraRef.transform.rotation;
            float roomNear = cameraRef.nearClipPlane;

            Vector3 fwd = (placement.RoomRotation * Vector3.forward).normalized;
            Vector3 right = placement.RoomRotation * Vector3.right;
            float windowPassLocalZ = viewConfig.WindowCenterLocal.z + 0.45f;

            Vector3 c1 = roomRoot.transform.TransformPoint(new Vector3(0f, viewConfig.WindowCenterLocal.y, viewConfig.WindowCenterLocal.z + 5.4f));
            Vector3 c2 = new Vector3(
                Mathf.Lerp(c1.x, targetPos.x, 0.78f),
                Mathf.Lerp(c1.y, targetPos.y, 0.34f),
                Mathf.Lerp(c1.z, targetPos.z, 0.78f)) + fwd * 2.0f;

            float uExit = FindWindowExitU(p0, c1, c2, targetPos, roomOrigin, fwd, windowPassLocalZ);

            float windowT = SmoothStep01(uExit);
            Vector3 windowPos = CubicBezier(p0, c1, c2, targetPos, windowT);
            // 窓の手前は二乗時間のベジェ曲線で加速する。終端の速度は制御点から終点への
            // ベクトルの6倍なので、屋外の軌道を通過時刻で微分した値から最後の制御点を求める。
            Vector3 windowControl = windowPos;
            if (takeOffice)
            {
                Vector3 tangent = Vector3.Lerp(
                    Vector3.Lerp(c1 - p0, c2 - c1, windowT),
                    Vector3.Lerp(c2 - c1, targetPos - c2, windowT), windowT);
                windowControl -= tangent * (3f * uExit * uExit * (1f - uExit));
            }
            Quaternion rFwd = Quaternion.LookRotation(backOut ? -fwd : fwd, Vector3.up);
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
            bool skippedPullout = false;
            float duration = distantSavedReturn ? 0.95f : PulloutDuration;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                if (expectedGeneration != sessionGeneration) yield break;
                if (SkipPressed()) { skippedPullout = true; break; }
                elapsed += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(elapsed / duration);

                float posT = SmoothStep01(u);
                float turnS = Mathf.Clamp01((u - uExit) / Mathf.Max(0.05f, 1f - uExit));
                // 椅子と住宅の扉からは室内を向いたまま後退し、窓を抜けてから画角を戻す。
                float outdoorBlend = backOut ? SmoothStep01(turnS / 0.2f) : 1f;
                Vector3 pos = takeOffice && u < uExit
                    ? SeatPullbackPosition(seatPos, windowControl, windowPos, u / uExit)
                    : CubicBezier(p0, c1, c2, targetPos, posT);

                // 高層住宅の低層階では、屋上へ向かう曲線が窓の手前で天井を突き抜ける。
                // 窓までは奥行きだけを曲線から取り、窓の中心を抜けてから上昇する。
                if (currentKind == HouseholdRoomBuilder.Kind)
                {
                    float depth = Vector3.Dot(pos - p0, fwd);
                    Vector3 window = placement.WindowAnchorPos - p0;
                    float distance = Vector3.Dot(window, fwd);
                    Vector3 through = p0 + fwd * depth
                        + (window - fwd * distance) * SmoothStep01(depth / Mathf.Max(.01f, distance));
                    pos = Vector3.Lerp(through, pos, SmoothStep01(turnS / .35f));
                }

                if (takeOffice)
                {
                    // 室内では椅子の真後ろを通る。屋外の軌道が椅子の延長線を越えたら
                    // 横移動を滑らかに始め、窓の中央へ寄ってから折り返す動きを防ぐ。
                    float lateral = Vector3.Dot(pos - seatPos, right);
                    float follow = u < uExit ? 0f : SmoothStep01(lateral / 0.8f);
                    pos -= right * (lateral * (1f - follow));
                    pos.y = Mathf.Lerp(seatPos.y, pos.y, outdoorBlend);
                    // 背もたれの内側を通る間だけ手前を切り、離れたら椅子全体が見えるようにする。
                    cameraRef.nearClipPlane = u < uExit
                        ? Mathf.Min(0.65f, roomNear + Vector3.Dot(seatPos - pos, r0 * Vector3.forward))
                        : roomNear;
                }

                if (!revealedBuilding && (u >= uExit || Vector3.Dot(pos - roomOrigin, fwd) >= windowPassLocalZ))
                {
                    revealedBuilding = true;
                    CleanupRoomAndFilter();
                    // Notify UI when the camera leaves the room and world ambience resumes.
                    IpcClient.Instance?.EmitInteriorState(true, currentKind, placement.BuildingId, "leaving", isMenuMode);
                }

                // 窓を越えてから建物を見下ろす角度へ移る。
                float alignT = SmoothStep01(u / Mathf.Max(0.05f, uExit));
                float oneMinusS = 1f - turnS;
                float turnT = 3f * oneMinusS * oneMinusS * turnS * 0.45f
                    + 3f * oneMinusS * turnS * turnS
                    + turnS * turnS * turnS;
                float yaw = yaw0 + alignDeltaYaw * alignT + turnDeltaYaw * turnT;
                float basePitch = takeOffice ? Mathf.Lerp(pitch0, 18f, outdoorBlend) : Mathf.Lerp(pitch0, 0f, alignT);
                float pitch = Mathf.Lerp(basePitch, pitchEnd, turnT);

                cameraRef.transform.SetPositionAndRotation(pos, Quaternion.Euler(pitch, yaw, 0f));
                cameraRef.fieldOfView = Mathf.Lerp(viewConfig.FieldOfView, savedFov, posT * outdoorBlend);
                if (distantSavedReturn && u > 0.55f)
                {
                    SetFadeAlpha(Mathf.Clamp01((u - 0.55f) / 0.45f));
                }
                yield return null;
            }
            if (!revealedBuilding) CleanupRoomAndFilter();

            // When returning to a saved camera far from city hall, fade cleanly onto the saved viewpoint after clearing the window.
            if (distantSavedReturn)
            {
                targetPos = savedPos;
                targetRot = savedRot;
                cameraRef.fieldOfView = savedFov;
                cameraRef.nearClipPlane = savedNear;
                cameraRef.transform.SetPositionAndRotation(targetPos, targetRot);
                if (!skippedPullout)
                {
                    float fadeIn = 0f;
                    while (fadeIn < FadeInDuration)
                    {
                        if (expectedGeneration != sessionGeneration) yield break;
                        if (SkipPressed()) break;
                        fadeIn += Time.unscaledDeltaTime;
                        SetFadeAlpha(1f - Mathf.Clamp01(fadeIn / FadeInDuration));
                        yield return null;
                    }
                }
                SetFadeAlpha(0f);
            }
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
            IpcClient.Instance?.EmitInteriorState(true, currentKind, placement.BuildingId, "leaving", isMenuMode);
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

    private static Pose SeatApproachPose(Pose start, Pose seat, float t)
    {
        // 移動と着座を同じ時間配分で進め、振り向く間も水平線を保つ。
        Vector3 from = start.rotation.eulerAngles;
        Vector3 to = seat.rotation.eulerAngles;
        float turn = SmoothStep01(t);
        Vector3 pos = Vector3.Lerp(start.position, seat.position, turn);
        return new Pose(pos, Quaternion.Euler(
            Mathf.LerpAngle(from.x, to.x, turn), Mathf.LerpAngle(from.y, to.y, turn), 0f));
    }

    private static Vector3 SeatPullbackPosition(Vector3 seat, Vector3 control, Vector3 window, float t)
    {
        // 着席後は高さだけを先に変えず、窓へ向かう線上からゆっくり後退を始める。
        Vector3 startControl = Vector3.Lerp(seat, window, 0.15f);
        return CubicBezier(seat, startControl, control, window, t * t);
    }

    private void FinishExit(Vector3 finalPos, Quaternion finalRot)
    {
        string oldKind = currentKind;
        int? oldBuilding = placement.BuildingId;
        bool wasMenu = isMenuMode;
        CleanupRoomAndFilter();
        SetFadeAlpha(0f);

        if (cameraRef != null && savedFov > 1f && savedNear > 0f)
        {
            cameraRef.fieldOfView = savedFov;
            cameraRef.nearClipPlane = savedNear;
        }

        active = false;
        exiting = false;
        isMenuMode = false;
        isLoadingBackdrop = false;
        isLoadingTransition = false;
        allowGameplayUi = false;
        currentHouseholdId = null;
        curtainRevealStarted = false;
        curtainOpening = false;
        keepWindowTypes = null;
        exitFrame = Time.frameCount;
        exitCoroutine = null;
        SyncControlsHudVisibility();
        LoadingOverlay.Refresh();

        IpcClient.Instance?.EmitInteriorState(false, oldKind, oldBuilding, "exited", wasMenu);
        if (CameraController.Instance != null)
        {
            Vector3 safePos = finalPos;
            safePos.y = Mathf.Max(safePos.y, Utils.GetGroundHeight(safePos) + 2f);
            CameraController.Instance.SetView(safePos, finalRot);
            CameraController.Instance.RefreshCameraModePresentation();
        }
        CameraCellChecker.Instance?.ResetViewState();
    }

    /// <summary>
    /// Close overlook framing in front of the building's window-facing facade, elevated well above roof height
    /// so the pullout clears buildings across the street and frames city hall closely.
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

    private bool SkipPressed()
    {
        if (!Application.isFocused || Time.frameCount == escapeExitFrame) return false;
        return InputUtil.KeyWasPressedThisFrame(Key.Escape)
            || InputUtil.KeyWasPressedThisFrame(Key.Space)
            || InputUtil.LeftMouseWasPressedThisFrame;
    }

    private static Camera ResolveMainCamera()
    {
        if (Camera.main != null) return Camera.main;
        if (CameraController.Instance != null) return CameraController.Instance.GetComponent<Camera>();
        return null;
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
        suspended = false;
        RestoreInteriorRenderer();
        DestroyIsolatedCamera();
        RestoreOutdoorSun();
        roomReflectionProbe = null;
        roomAmbient = null;
        if (closedRoomReflection != null) Destroy(closedRoomReflection);
        closedRoomReflection = null;
        pendingProbeRefresh = false;
        SetHovered(null);
        billboardHud?.Clear();
        hotspots.Clear();
        hotspotCuePhases.Clear();
        hotspotCueElapsed = 0f;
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
        BuildingManager.Instance?.SetInteriorOpening(null);
        LoadingOverlay.Refresh();
        GraphicsConfig.ApplyAntiAliasing();
    }

    private void CancelCoroutines()
    {
        if (enterCoroutine != null) { StopCoroutine(enterCoroutine); enterCoroutine = null; }
        if (curtainCoroutine != null) { StopCoroutine(curtainCoroutine); curtainCoroutine = null; }
        if (exitCoroutine != null) { StopCoroutine(exitCoroutine); exitCoroutine = null; }
        if (revalidateCoroutine != null) { StopCoroutine(revalidateCoroutine); revalidateCoroutine = null; }
    }

    private void BindEvents()
    {
        if (ipc == IpcClient.Instance) return;
        UnbindEvents();
        ipc = IpcClient.Instance;
        if (ipc == null) return;
        // Keep the room alive during loading (EnterLoadingBackdrop handles game:loading); close on end or edit modes.
        ipc.OnSessionReset += HandleSessionReset;
        ipc.OnSessionReload += HandleSessionReload;
        ipc.OnSessionForceReload += HandleSessionReload;
        ipc.OnGameEnd += HandleGameEnd;
        ipc.OnWorldChangeState += HandleWorldChangeState;
        ipc.OnAmbienceVolume += SetSoundVolume;
    }

    private void UnbindEvents()
    {
        if (ipc == null) return;
        ipc.OnSessionReset -= HandleSessionReset;
        ipc.OnSessionReload -= HandleSessionReload;
        ipc.OnSessionForceReload -= HandleSessionReload;
        ipc.OnGameEnd -= HandleGameEnd;
        ipc.OnWorldChangeState -= HandleWorldChangeState;
        ipc.OnAmbienceVolume -= SetSoundVolume;
        ipc = null;
    }

    private void SetSoundVolume(float value)
    {
        soundVolume = float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Clamp01(value);
    }

    private void PlayHotspotClickSound()
    {
        if (hotspotClickSound == null || soundSource == null || soundVolume <= 0f) return;
        soundSource.PlayOneShot(hotspotClickSound, soundVolume);
    }

    private void HandleSessionReset()
    {
        if (!isMenuMode && !isLoadingBackdrop) ForceCloseImmediate();
    }

    private void HandleSessionReload()
    {
        if (!active || exiting || isMenuMode || isLoadingBackdrop || isLoadingTransition
            || placement.IsIsolated || !placement.BuildingId.HasValue || placement.Building == null)
            return;
        if (revalidateCoroutine != null) StopCoroutine(revalidateCoroutine);
        revalidateCoroutine = StartCoroutine(RevalidateRoomAfterReloadCoroutine(sessionGeneration));
    }

    /// <summary>
    /// Verify after an epoch or map-based reload that the host building (and visited household, if any)
    /// still exists with unchanged geometry; exit cleanly to the outdoor camera if demolished, rebuilt, or vacated.
    /// </summary>
    private IEnumerator RevalidateRoomAfterReloadCoroutine(int expectedGeneration)
    {
        int buildingId = placement.BuildingId.Value;
        GeneratedModels.BuildingSummary before = placement.Building;
        GeneratedModels.BuildingSummary after = null;
        yield return ApiClient.Get<GeneratedModels.BuildingSummary>(
            $"/buildings/{buildingId}",
            fetched => after = fetched,
            _ => { });
        if (expectedGeneration != sessionGeneration || !active || exiting) yield break;

        if (!IsSameHostBuilding(before, after))
        {
            revalidateCoroutine = null;
            CloseImmediate("exited", restoreCamera: true);
            yield break;
        }

        if (currentHouseholdId.HasValue)
        {
            int householdId = currentHouseholdId.Value;
            GeneratedModels.AgentData household = null;
            yield return ApiClient.Get<GeneratedModels.AgentResponse>(
                $"/agents/{householdId}",
                response => household = response?.economic_agent,
                _ => { });
            if (expectedGeneration != sessionGeneration || !active || exiting) yield break;

            if (household == null || household.agent_id != householdId
                || household.variant != Constants.VARIANT_HOUSEHOLD
                || household.building_agent_id != buildingId)
            {
                revalidateCoroutine = null;
                CloseImmediate("exited", restoreCamera: true);
                yield break;
            }
        }

        revalidateCoroutine = null;
    }

    private static bool IsSameHostBuilding(GeneratedModels.BuildingSummary before, GeneratedModels.BuildingSummary after)
    {
        if (before == null || after == null || after.agent_id != before.agent_id) return false;
        if (after.status == Constants.STATUS_DEMOLISHING
            || after.status == Constants.STATUS_COLLAPSED
            || after.status == Constants.STATUS_CANCELED
            || after.status == Constants.STATUS_EMPTY)
            return false;
        if (after.variant != before.variant
            || after.floors != before.floors
            || after.bd_type != before.bd_type
            || !Mathf.Approximately(after.visual_variant, before.visual_variant))
            return false;
        float[] bcp = before.centerPointArray;
        float[] acp = after.centerPointArray;
        if (acp == null || acp.Length < 2) return false;
        if (bcp != null && bcp.Length >= 2
            && (Mathf.Abs(acp[0] - bcp[0]) > 0.05f || Mathf.Abs(acp[1] - bcp[1]) > 0.05f))
            return false;
        return true;
    }

    private void HandleGameEnd()
    {
        if (!isMenuMode) ForceCloseImmediate();
    }

    private void HandleWorldChangeState(string state, Dictionary<string, object> _)
    {
        if (active && !isMenuMode && !isLoadingBackdrop && state != "STATE_NORMAL")
            ForceCloseImmediate(restoreCamera: true);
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
        if (!active || exiting || isLoadingTransition || hoveredHotspot == null || string.IsNullOrEmpty(hoveredHotspot.TooltipLabel))
            return;
        if (isLoadingBackdrop || (!isMenuMode && GameStateManager.Instance != null && !GameStateManager.Instance.IsWorldVisible))
            return;
        // 常時表示ビルボードが出ている対象にはカーソル追従ツールチップを重複表示しない。
        if (billboardHud != null && billboardHud.IsVisibleFor(hoveredHotspot) && hoveredHotspot.HoldDuration <= 0f)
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
        if (pressedHotspot == hoveredHotspot && pressedHotspot.HoldDuration > 0f)
        {
            float progress = Mathf.Clamp01((float)((Time.unscaledTimeAsDouble - pressStartedAt) / pressedHotspot.HoldDuration));
            Rect track = new Rect(x, y + size.y - 4f, size.x, 4f);
            Color previous = GUI.color;
            GUI.color = new Color(0.36f, 0.33f, 0.30f);
            GUI.DrawTexture(track, Texture2D.whiteTexture);
            track.width *= progress;
            GUI.color = new Color(1f, 0.81f, 0.43f);
            GUI.DrawTexture(track, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
