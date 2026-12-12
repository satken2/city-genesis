using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Interior room builder for the mayor's office (`kind = "mayor_office"`).
/// Supports main-menu hub, background loading backdrop, saved-game curtain reveal, and scenario introduction
/// sharing the same windowed room shell, unified camera framing, and animated velvet curtains.
/// When transitioning from the main menu / loading backdrop into a loaded city, swaps the diorama for the briefing board,
/// potted plant -> city flag, and right-wall emblem &amp; city plaque in place via material glow fade transitions.
/// </summary>
public sealed class MayorOfficeBuilder : IInteriorRoomBuilder
{
    private const string ModelRoot = "Models/Interiors/mayor_office/";
    private const string CityPlaqueSlotMaterial = "SLOT_CITY_NAMEPLATE";
    private const string MayorNameplateSlotMaterial = "SLOT_MAYOR_NAMEPLATE";
    private const string WhiteboardSlotMaterial = "SLOT_SCENARIO_WHITEBOARD";
    private const string LampGlowMaterialPrefix = "MAT_LAMP_GLOW";

    // Unified camera framing showing bookshelf, diorama or whiteboard, desk books, nameplate, flag/plant, and right wall
    // so main-menu -> loading -> city arrival transitions stay completely seamless with zero camera jump.
    private static readonly Vector3 UnifiedEyeLocal = new Vector3(-0.36f, 1.54f, -2.52f);
    private static readonly Vector3 UnifiedLookAtLocal = new Vector3(-0.06f, 1.28f, 1.20f);
    // Walkable room-local XZ interior bounds (walls at X=±3.8, back Z=-3.1, front window/curtain Z≈2.64..2.88).
    private static readonly Vector2 MoveBoundsMinXZ = new Vector2(-3.55f, -2.92f);
    private static readonly Vector2 MoveBoundsMaxXZ = new Vector2(3.55f, 2.52f);

    private static readonly Vector3 MayorNameplateLocalPos = new Vector3(0.58f, 0.76f, 0.16f);
    private static readonly Vector3 MayorNameplateLocalEuler = new Vector3(0f, 14f, 0f);
    // トップの市長写真とニューゲームの市章は、右壁の同じ位置に掛ける。
    private static readonly Vector3 WallFrameLocalPos = new Vector3(3.79f, 2.28f, 2.00f);
    private static readonly Vector3 CityNamePlaqueLocalPos = new Vector3(3.79f, 1.42f, WallFrameLocalPos.z);
    private static readonly Vector3 CityFlagLocalPos = new Vector3(2.40f, 0f, 1.56f);
    private static readonly Vector3 CityFlagLocalEuler = new Vector3(0f, 8f, 0f);
    private static readonly Vector3 MenuPlantLocalPos = new Vector3(2.40f, 0f, 1.56f);
    private static readonly Vector3 MenuPlantLocalEuler = new Vector3(0f, -35f, 0f);
    // 脇机の天板右端を市長机の左端（X=-0.595）、手前の縁を Z=0.015 に揃える。
    private static readonly Vector3 DioramaLocalPos = new Vector3(-1.13f, 0f, 0.72f);
    // メインメニュー時の常時表示ビルボードを、脇机と市長机左袖の手前の縁(Z=0.015)の中央へ揃える。
    private static readonly Vector3 NewGameBillboardLocalPos = new Vector3(-1.13f, 0.71f, 0.015f);
    private static readonly Vector3 LoadGameBillboardLocalPos = new Vector3(-0.20f, 0.71f, 0.015f);
    // 市長机の正面幕板に、独立した切り文字の背面原点を合わせる。
    private static readonly Vector3 DeskLogoLocalPos = new Vector3(0.55f, 0.3835f, 0.094f);
    private static readonly Vector3 WhiteboardLocalPos = new Vector3(-1.47f, 0f, 0.38f);
    private static readonly Vector3 WhiteboardLocalEuler = new Vector3(0f, -10f, 0f);
    private static readonly Vector3 WhiteboardLocalScale = new Vector3(1.10f, 1.046f, 1.0f);
    private static readonly Vector3 ChairLocalPos = new Vector3(0.55f, 0f, 1.36f);
    private const float ChairHoldDuration = 1f;
    private static readonly Vector3 ChairLocalEuler = new Vector3(0f, 8f, 0f);
    private static readonly Vector3 CurtainLeftLocalPos = new Vector3(-3.04f, 0f, 2.795f);
    private static readonly Vector3 CurtainRightLocalPos = new Vector3(3.04f, 0f, 2.795f);

    private static readonly Color ClosedFrontLightColor = new Color(1.00f, 0.88f, 0.70f);
    private static readonly Color OpenDaylightColor = new Color(0.76f, 0.88f, 1.00f);
    private const float ClosedFrontIntensity = 3.9f;
    private const float ClosedBounceIntensity = 2.55f;

    private Material cityPlaqueMaterial;
    private Texture2D cityPlaqueTexture;
    private Material mayorNameplateMaterial;
    private Texture2D mayorNameplateTexture;
    private Light frameLight;
    private GameObject mayorPortraitGo;
    private Material mayorAvatarMaterial;
    private Material mayorCaptionMaterial;
    private Texture2D mayorCaptionTexture;
    private Material whiteboardMaterial;
    private Texture2D whiteboardTexture;
    private Material lampGlowMaterial;

    private bool isWindowlessShell;
    private SkinnedMeshRenderer curtainLeft;
    private SkinnedMeshRenderer curtainRight;
    private Light windowFrontLight;
    private Light interiorBounceFill;
    private bool allowDaylight;

    private GameObject deskBooksGo;
    private GameObject bookshelfGo;
    private GameObject dioramaDeskGo;
    private GameObject whiteboardGo;
    private GameObject pottedPlantGo;
    private GameObject cityPlaqueGo;
    private GameObject cityEmblemGo;
    private GameObject cityFlagGo;
    private GameObject chairGo;

    private const string TransitionShaderPath = "Shaders/InteriorTransition";
    private const string TransitionShaderName = "CityGenesis/InteriorTransition";
    private static readonly Color TransitionGlowColor = new Color(1.00f, 0.94f, 0.78f, 1f);
    private const float AppearDuration = 0.52f;
    private const float AppearRiseFraction = 0.28f;
    private const float AppearInitialGlow = 1.8f;
    private const float AppearPeakGlow = 2.6f;
    private const float DisappearDuration = 0.34f;
    private const float DisappearRiseFraction = 0.22f;
    private const float DisappearPeakGlow = 2.2f;
    private const float DisappearTailGlow = 1.4f;
    private const float SwapFlashDuration = 0.48f;
    private const float SwapFlashPeakFraction = 0.30f;
    private const float SwapFlashPeakGlow = 2.6f;

    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int LegacyColorId = Shader.PropertyToID("_Color");
    private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
    private static readonly int MetallicGlossMapId = Shader.PropertyToID("_MetallicGlossMap");
    private static readonly int UseMetallicMapId = Shader.PropertyToID("_UseMetallicMap");
    private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
    private static readonly int BumpScaleId = Shader.PropertyToID("_BumpScale");
    private static readonly int UseBumpMapId = Shader.PropertyToID("_UseBumpMap");
    private static readonly int OcclusionMapId = Shader.PropertyToID("_OcclusionMap");
    private static readonly int OcclusionStrengthId = Shader.PropertyToID("_OcclusionStrength");
    private static readonly int AlphaClipId = Shader.PropertyToID("_AlphaClip");
    private static readonly int CutoffId = Shader.PropertyToID("_Cutoff");
    private static readonly int CullId = Shader.PropertyToID("_Cull");
    private static readonly int TransitionOpacityId = Shader.PropertyToID("_TransitionOpacity");
    private static readonly int TransitionGlowId = Shader.PropertyToID("_TransitionGlow");
    private static readonly int TransitionFresnelId = Shader.PropertyToID("_TransitionFresnel");

    private Shader transitionShader;
    private MonoBehaviour transitionHost;
    private readonly List<Coroutine> activeSwapCoroutines = new List<Coroutine>();
    private readonly List<MaterialTransitionSession> activeTransitions = new List<MaterialTransitionSession>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Register()
    {
        InteriorMode.RegisterBuilder("mayor_office", () => new MayorOfficeBuilder());
    }

    public void Build(
        Transform root,
        InteriorEnterRequest request,
        InteriorPlacementResult placement,
        List<InteriorHotspot> hotspots,
        out InteriorViewConfig viewConfig)
    {
        bool isMenu = request.Variant == "menu" || request.GetPayloadBool("menu_mode");
        bool isLoadingBackdrop = request.Variant == "loading_backdrop";
        bool isLoadReveal = request.Variant == "load_reveal";
        bool useWindowlessShell = request.Variant == "windowless";
        isWindowlessShell = useWindowlessShell;
        allowDaylight = !useWindowlessShell && !isMenu && !isLoadingBackdrop && !placement.IsIsolated;
        bool curtainStartsClosed = request.GetPayloadBool("curtain_closed", isMenu || isLoadingBackdrop || !useWindowlessShell);

        GameObject shellGo = InstantiatePart(useWindowlessShell ? "shell_windowless" : "shell_windowed", root, Vector3.zero, Quaternion.identity);
        GameObject furnitureGo = InstantiatePart("furniture", root, Vector3.zero, Quaternion.identity);
        InstantiatePart("desk_logo", root, DeskLogoLocalPos, Quaternion.identity);
        deskBooksGo = InstantiatePart("desk_books", root, Vector3.zero, Quaternion.identity);
        bookshelfGo = InstantiatePart("bookshelf", root, Vector3.zero, Quaternion.identity);
        ApplyEmissiveLampMaterial(shellGo);
        ApplyEmissiveLampMaterial(furnitureGo);

        if (!useWindowlessShell)
        {
            GameObject leftGo = InstantiatePart("curtain_left", root, CurtainLeftLocalPos, Quaternion.identity);
            GameObject rightGo = InstantiatePart("curtain_right", root, CurtainRightLocalPos, Quaternion.identity);
            curtainLeft = leftGo?.GetComponentInChildren<SkinnedMeshRenderer>();
            curtainRight = rightGo?.GetComponentInChildren<SkinnedMeshRenderer>();
        }

        BuildRoomLights(root, allowDaylight);

        if (isMenu || isLoadingBackdrop)
        {
            dioramaDeskGo = InstantiatePart("diorama_desk", root, DioramaLocalPos, Quaternion.identity);
            if (dioramaDeskGo != null)
            {
                // 机ごと退場させつつ、判定とハイライトは天板上の模型だけに限定する。
                var model = InstantiatePart("city_diorama", dioramaDeskGo.transform, new Vector3(0f, 0.76f, 0f), Quaternion.identity);
                if (isMenu && model != null)
                {
                    InteriorHotspot spot = AddHotspot(model, "new_game", request.GetLabel("new_game", "New Game"), true, hotspots, showIdleCue: true);
                    spot.ConfigureBillboard(
                        NewGameBillboardLocalPos,
                        "new_game_label_png_base64",
                        request.GetPayloadString("new_game_label_png_base64"));
                }

                // 灯体の首振り軸からレンズの少し先まで光源を出し、筒の縁が光を遮らないようにする。
                var pivot = new Vector3(-0.408f, 1.51f, 0.575f);
                var direction = (new Vector3(0f, 0.86f, -0.07f) - pivot).normalized;
                InteriorMode.CreateRoomSpotLight(
                    dioramaDeskGo.transform, "DioramaLight", pivot + direction * 0.19f,
                    Quaternion.LookRotation(direction),
                    new Color(1f, 0.97f, 0.93f), intensity: 1.25f, range: 1.85f, spotAngle: 86f, innerSpotAngle: 48f,
                    castShadows: GraphicsConfig.SunShadows, shadowStrength: 0.65f,
                    shadowBias: 0.16f, shadowNormalBias: 0.15f, shadowNearPlane: 0.06f);
            }

            if (isMenu)
            {
                if (deskBooksGo != null)
                {
                    InteriorHotspot spot = AddHotspot(deskBooksGo, "load_game", request.GetLabel("load_game", "Load"), true, hotspots, showIdleCue: true);
                    spot.ConfigureBillboard(
                        LoadGameBillboardLocalPos,
                        "load_game_label_png_base64",
                        request.GetPayloadString("load_game_label_png_base64"));
                }
                if (bookshelfGo != null)
                    AddHotspot(bookshelfGo, "scenario_manager", request.GetLabel("scenario_manager", "Scenario Manager"), true, hotspots);
            }
            // No city is loaded in the menu / loading backdrop, so stand a potted plant where the city flag goes.
            pottedPlantGo = InstantiatePart("potted_plant", root, MenuPlantLocalPos, Quaternion.Euler(MenuPlantLocalEuler));
        }

        // Desk mayor nameplate: faces the camera and displays "Mayor <Steam name>" (non-interactive).
        GameObject mayorPlateGo = InstantiatePart("nameplate", root, MayorNameplateLocalPos, Quaternion.Euler(MayorNameplateLocalEuler));
        if (mayorPlateGo != null)
        {
            BindSlotMaterial(mayorPlateGo, MayorNameplateSlotMaterial, ref mayorNameplateMaterial);
        }

        if (isMenu && SteamService.Instance != null && SteamService.Instance.Initialized)
        {
            mayorPortraitGo = InstantiatePart("mayor_portrait", root, WallFrameLocalPos, Quaternion.identity);
            if (mayorPortraitGo != null)
            {
                BindSlotMaterial(mayorPortraitGo, "SLOT_MAYOR_AVATAR", ref mayorAvatarMaterial);
                BindSlotMaterial(mayorPortraitGo, "SLOT_MAYOR_CAPTION", ref mayorCaptionMaterial);
                SteamService.Instance.AvatarLoaded += RefreshPortrait;
            }
        }
        ApplyMayorPlates(request.GetPayloadString("mayor_nameplate_png_base64"),
            request.GetPayloadString("mayor_caption_png_base64"));

        if (!isMenu && !isLoadingBackdrop)
        {
            string png = request.GetPayloadString("whiteboard_png_base64");
            if (!string.IsNullOrEmpty(png))
                BuildWhiteboard(root, png);
            BuildCityDecor(root, request, isLoadReveal, hotspots, null, startHidden: false);
        }

        chairGo = InstantiatePart("chair", root, ChairLocalPos, Quaternion.Euler(ChairLocalEuler));
        if (chairGo != null && !isMenu && !isLoadingBackdrop && !isLoadReveal)
        {
            AddHotspot(chairGo, "mayor_chair", request.GetLabel("mayor_chair", "Take Office (Hold)"), true, hotspots, ChairHoldDuration, showIdleCue: true);
        }

        SetCurtainOpen(curtainStartsClosed ? 0f : 1f);
        viewConfig = BuildViewConfig(isMenu || isLoadingBackdrop, isLoadReveal, useWindowlessShell, placement, request, curtainStartsClosed);
    }

    /// <summary>
    /// Seamlessly convert an already-open menu/loading mayor's office into the newly loaded city's office,
    /// fading out removed props and materializing new ones with a brief material glow transition.
    /// </summary>
    public bool TrySeamlessTransition(
        Transform root,
        InteriorEnterRequest request,
        InteriorPlacementResult placement,
        List<InteriorHotspot> hotspots,
        MonoBehaviour coroutineHost,
        Action<GameObject> onSubtreeAdded,
        out InteriorViewConfig viewConfig)
    {
        bool isMenu = request.Variant == "menu" || request.GetPayloadBool("menu_mode");
        bool useWindowlessShell = request.Variant == "windowless";
        if (isWindowlessShell || useWindowlessShell || isMenu || root == null)
        {
            viewConfig = default;
            return false;
        }

        StopSwapEffects();
        ClearHotspotsFromRoom(root, hotspots);

        bool isLoadReveal = request.Variant == "load_reveal";
        allowDaylight = !placement.IsIsolated;
        bool curtainStartsClosed = request.GetPayloadBool("curtain_closed", true);

        ConfigureWindowFrontLight(allowDaylight);

        ClearWallDisplay();
        ApplyPngToMaterial(mayorNameplateMaterial, ref mayorNameplateTexture, "MayorDeskNameplateTexture",
            request.GetPayloadString("mayor_nameplate_png_base64"));
        DestroyGameObject(ref cityFlagGo);
        BuildCityDecor(root, request, isLoadReveal, hotspots, onSubtreeAdded, startHidden: true);

        if (chairGo != null && !isLoadReveal)
        {
            AddHotspot(chairGo, "mayor_chair", request.GetLabel("mayor_chair", "Take Office (Hold)"), true, hotspots, ChairHoldDuration, showIdleCue: true);
        }

        string nextWhiteboardPng = request.GetPayloadString("whiteboard_png_base64");
        bool keepWhiteboard = !string.IsNullOrEmpty(nextWhiteboardPng);
        bool whiteboardNewlyCreated = false;
        if (keepWhiteboard && whiteboardGo == null)
        {
            BuildWhiteboard(root, nextWhiteboardPng);
            if (whiteboardGo != null)
            {
                onSubtreeAdded?.Invoke(whiteboardGo);
                whiteboardGo.SetActive(false);
                whiteboardNewlyCreated = true;
            }
        }

        SetCurtainOpen(curtainStartsClosed ? 0f : 1f);
        viewConfig = BuildViewConfig(false, isLoadReveal, false, placement, request, curtainStartsClosed);

        transitionHost = coroutineHost;
        if (coroutineHost != null)
        {
            activeSwapCoroutines.Add(coroutineHost.StartCoroutine(
                dioramaDeskGo != null
                    ? SwapObjectsCoroutine(dioramaDeskGo, whiteboardGo, 0f, () => DestroyGameObject(ref dioramaDeskGo))
                    : TransitionWhiteboardCoroutine(nextWhiteboardPng, keepWhiteboard, whiteboardNewlyCreated, delay: 0f)));
            activeSwapCoroutines.Add(coroutineHost.StartCoroutine(
                SwapObjectsCoroutine(
                    pottedPlantGo,
                    cityFlagGo,
                    delay: 0.08f,
                    onOutgoingDone: () => DestroyGameObject(ref pottedPlantGo))));
            activeSwapCoroutines.Add(coroutineHost.StartCoroutine(
                AppearObjectsCoroutine(
                    new[] { cityEmblemGo, cityPlaqueGo },
                    delay: 0.18f)));
        }
        else
        {
            // Fallback without a coroutine host: apply all swaps immediately.
            DestroyGameObject(ref dioramaDeskGo);
            if (keepWhiteboard && whiteboardGo != null)
            {
                if (!whiteboardNewlyCreated && !string.IsNullOrEmpty(nextWhiteboardPng))
                    ApplyPngToMaterial(whiteboardMaterial, ref whiteboardTexture, "ScenarioWhiteboardTexture", nextWhiteboardPng);
                whiteboardGo.SetActive(true);
            }
            else if (!keepWhiteboard)
            {
                DestroyGameObject(ref whiteboardGo);
            }
            DestroyGameObject(ref pottedPlantGo);
            if (cityFlagGo != null) cityFlagGo.SetActive(true);
            if (cityEmblemGo != null) cityEmblemGo.SetActive(true);
            if (cityPlaqueGo != null) cityPlaqueGo.SetActive(true);
        }

        return true;
    }

    public void UpdateRoom(InteriorUpdateRequest update)
    {
        if (update == null) return;
        string cityPng = update.GetString("nameplate_png_base64");
        if (!string.IsNullOrEmpty(cityPng))
        {
            ApplyPngToMaterial(cityPlaqueMaterial, ref cityPlaqueTexture, "CityWallPlaqueTexture", cityPng);
        }
        ApplyMayorPlates(update.GetString("mayor_nameplate_png_base64"), update.GetString("mayor_caption_png_base64"));
        string whiteboardPng = update.GetString("whiteboard_png_base64");
        if (!string.IsNullOrEmpty(whiteboardPng))
        {
            ApplyPngToMaterial(whiteboardMaterial, ref whiteboardTexture, "ScenarioWhiteboardTexture", whiteboardPng);
        }
    }

    // 閉じた原形に対し、各シェイプは金具の移動と裾の遅れを含む等間隔の姿勢。
    // スキップや室内の再利用でも、直前の姿勢を残さず指定した開度を再現する。
    private static void SetDrapePose(SkinnedMeshRenderer panel, float opening)
    {
        if (panel == null) return;
        int count = panel.sharedMesh.blendShapeCount;
        float pose = opening * count;
        for (int i = 0; i < count; i++)
        {
            float weight = Mathf.Max(0f, 1f - Mathf.Abs(pose - (i + 1)));
            panel.SetBlendShapeWeight(i, 100f * weight);
        }
    }

    public void SetCurtainOpen(float open01)
    {
        float clamped = Mathf.Clamp01(open01);
        SetDrapePose(curtainLeft, clamped);
        SetDrapePose(curtainRight, clamped);

        // 暗くなりやすい机の正面や壁には、窓から光が入るまで暖色の回り込みを補う。
        float lightT = allowDaylight ? Mathf.SmoothStep(0f, 1f, clamped) : 0f;
        if (interiorBounceFill != null)
            interiorBounceFill.intensity = Mathf.Lerp(ClosedBounceIntensity, 1.15f, lightT);
        if (windowFrontLight != null)
        {
            // 深いひだの内側に光源が入ると布が白く光るため、中央が開くにつれて窓へ寄せる。
            Vector3 frontPos = Vector3.Lerp(new Vector3(0f, 2.45f, 1.85f), new Vector3(-0.35f, 2.42f, 2.75f), lightT);
            Vector3 frontTarget = Vector3.Lerp(new Vector3(0.35f, 0.70f, 0f), new Vector3(0.45f, 0.50f, 0.10f), lightT);
            windowFrontLight.transform.SetLocalPositionAndRotation(frontPos, Quaternion.LookRotation(frontTarget - frontPos));
            windowFrontLight.color = Color.Lerp(ClosedFrontLightColor, OpenDaylightColor, lightT);
            windowFrontLight.intensity = Mathf.Lerp(ClosedFrontIntensity, 6.2f, lightT);
        }
    }

    public void Dispose()
    {
        StopSwapEffects();
        ClearWallDisplay();
        DestroyRuntime(ref mayorNameplateTexture, ref mayorNameplateMaterial);
        DestroyRuntime(ref whiteboardTexture, ref whiteboardMaterial);
        transitionShader = null;
        if (lampGlowMaterial != null)
        {
            UnityEngine.Object.Destroy(lampGlowMaterial);
            lampGlowMaterial = null;
        }
        curtainLeft = null;
        curtainRight = null;
        windowFrontLight = null;
        interiorBounceFill = null;
        deskBooksGo = null;
        bookshelfGo = null;
        dioramaDeskGo = null;
        whiteboardGo = null;
        pottedPlantGo = null;
        frameLight = null;
        cityFlagGo = null;
        chairGo = null;
    }

    // 読み込み背景へ部屋を引き継ぐ時点で、遅れて届く写真の通知も止める。
    public void ClearWallDisplay()
    {
        if (SteamService.Instance != null) SteamService.Instance.AvatarLoaded -= RefreshPortrait;
        if (frameLight != null) frameLight.enabled = false;
        if (mayorPortraitGo != null) mayorPortraitGo.SetActive(false);
        DestroyGameObject(ref mayorPortraitGo);
        DestroyGameObject(ref cityPlaqueGo);
        DestroyGameObject(ref cityEmblemGo);
        if (mayorAvatarMaterial != null) UnityEngine.Object.Destroy(mayorAvatarMaterial);
        mayorAvatarMaterial = null;
        DestroyRuntime(ref mayorCaptionTexture, ref mayorCaptionMaterial);
        DestroyRuntime(ref cityPlaqueTexture, ref cityPlaqueMaterial);
    }

    private void ApplyMayorPlates(string desk, string caption)
    {
        ApplyPngToMaterial(mayorNameplateMaterial, ref mayorNameplateTexture, "MayorDeskNameplateTexture", desk);
        ApplyPngToMaterial(mayorCaptionMaterial, ref mayorCaptionTexture, "MayorCaptionTexture", caption);
        RefreshPortrait();
    }

    private void RefreshPortrait()
    {
        // Steam の写真と UI の銘板はどちらが先に届いても、両方揃ってから掲示する。
        if (mayorPortraitGo == null) return;
        Texture2D avatar = SteamService.Instance?.Avatar;
        bool ready = avatar != null && mayorAvatarMaterial != null && mayorCaptionTexture != null;
        if (ready)
        {
            // Steam の RGBA は上端から並ぶため、写真だけ V 軸を反転する。
            mayorAvatarMaterial.mainTexture = avatar;
            mayorAvatarMaterial.mainTextureScale = new Vector2(1f, -1f);
            mayorAvatarMaterial.mainTextureOffset = Vector2.up;
        }
        mayorPortraitGo.SetActive(ready);
        frameLight.enabled = ready;
    }

    private void BuildWhiteboard(Transform root, string png)
    {
        whiteboardGo = InstantiatePart("whiteboard", root, WhiteboardLocalPos, Quaternion.Euler(WhiteboardLocalEuler));
        if (whiteboardGo == null) return;
        whiteboardGo.transform.localScale = WhiteboardLocalScale;
        BindSlotMaterial(whiteboardGo, WhiteboardSlotMaterial, ref whiteboardMaterial);
        ApplyPngToMaterial(whiteboardMaterial, ref whiteboardTexture, "ScenarioWhiteboardTexture", png);
    }

    private void BuildCityDecor(
        Transform root,
        InteriorEnterRequest request,
        bool isLoadReveal,
        List<InteriorHotspot> hotspots,
        Action<GameObject> onSubtreeAdded,
        bool startHidden)
    {
        // Ceremonial standing city flag on a floor flagpole between the desk and the right wall.
        cityFlagGo = InstantiatePart("city_flag", root, CityFlagLocalPos, Quaternion.Euler(CityFlagLocalEuler));
        if (cityFlagGo != null)
        {
            BindCityInsigniaMaterials(cityFlagGo);
            onSubtreeAdded?.Invoke(cityFlagGo);
            if (!isLoadReveal)
            {
                AddHotspot(cityFlagGo, "city_flag", request.GetLabel("city_flag", "City Emblem & Flag"), true, hotspots);
            }
            if (startHidden) cityFlagGo.SetActive(false);
        }

        // 都市名の銘板画像はニューゲームの導入時だけ UI から届く。
        string cityPng = request.GetPayloadString("nameplate_png_base64");
        if (isLoadReveal || string.IsNullOrEmpty(cityPng)) return;
        frameLight.enabled = true;
        // Wall-mounted city name plaque hung directly below the framed city emblem.
        cityPlaqueGo = InstantiatePart("city_name_plaque", root, CityNamePlaqueLocalPos, Quaternion.identity);
        if (cityPlaqueGo != null)
        {
            BindSlotMaterial(cityPlaqueGo, CityPlaqueSlotMaterial, ref cityPlaqueMaterial);
            ApplyPngToMaterial(
                cityPlaqueMaterial,
                ref cityPlaqueTexture,
                "CityWallPlaqueTexture",
                cityPng);
            onSubtreeAdded?.Invoke(cityPlaqueGo);
            bool editable = request.GetPayloadBool("nameplate_editable", true);
            AddHotspot(cityPlaqueGo, "nameplate", request.GetLabel("nameplate", "City Name"), editable, hotspots);
            if (startHidden) cityPlaqueGo.SetActive(false);
        }

        // Wall-mounted framed city emblem above the city name plaque.
        cityEmblemGo = InstantiatePart("city_emblem", root, WallFrameLocalPos, Quaternion.identity);
        if (cityEmblemGo != null)
        {
            BindCityInsigniaMaterials(cityEmblemGo);
            onSubtreeAdded?.Invoke(cityEmblemGo);
            AddHotspot(cityEmblemGo, "city_flag", request.GetLabel("city_flag", "City Emblem & Flag"), true, hotspots);
            if (startHidden) cityEmblemGo.SetActive(false);
        }
    }

    private static InteriorViewConfig BuildViewConfig(
        bool isMenuOrBackdrop,
        bool isLoadReveal,
        bool useWindowlessShell,
        InteriorPlacementResult placement,
        InteriorEnterRequest request,
        bool curtainStartsClosed)
    {
        return new InteriorViewConfig
        {
            EyeLocal = UnifiedEyeLocal,
            LookAtLocal = UnifiedLookAtLocal,
            MaxYawDelta = 180f,
            MinPitch = -60f,
            MaxPitch = 65f,
            FieldOfView = 56f,
            NearClipPlane = 0.06f,
            HasWindow = !useWindowlessShell && !isMenuOrBackdrop,
            WindowCenterLocal = new Vector3(0f, 1.85f, 3.1f),
            ExitSeatLocal = isMenuOrBackdrop || isLoadReveal ? null
                : new Pose(ChairLocalPos + Vector3.up * 1.27f, Quaternion.Euler(13f, 180f, 0f)),
            HasMoveBounds = true,
            MoveBoundsMinXZ = MoveBoundsMinXZ,
            MoveBoundsMaxXZ = MoveBoundsMaxXZ,
            DefaultExitTransition = (!useWindowlessShell && !placement.IsIsolated) ? "pullout_overlook" : "fade_to_default",
            CurtainStartsClosed = curtainStartsClosed,
            OpenCurtainOnReveal = !useWindowlessShell && !isMenuOrBackdrop && curtainStartsClosed,
            AutoExitAfterCurtain = isLoadReveal || request.GetPayloadBool("auto_exit_after_curtain"),
            ReturnToSavedCameraOnExit = isLoadReveal || request.GetPayloadBool("return_to_saved_camera"),
            AllowEscapeExit = !isMenuOrBackdrop && !isLoadReveal && request.GetPayloadBool("allow_escape_exit"),
        };
    }

    private IEnumerator TransitionWhiteboardCoroutine(string nextPng, bool keepWhiteboard, bool newlyCreated, float delay)
    {
        if (!keepWhiteboard)
        {
            yield return DisappearObjectCoroutine(whiteboardGo, delay, () => DestroyGameObject(ref whiteboardGo));
            yield break;
        }
        if (whiteboardGo == null) yield break;
        if (newlyCreated)
        {
            yield return AppearObjectsCoroutine(new[] { whiteboardGo }, delay);
            yield break;
        }
        if (string.IsNullOrEmpty(nextPng)) yield break;

        if (delay > 0f) yield return WaitUnscaled(delay);
        if (whiteboardGo == null) yield break;

        Shader shader = ResolveTransitionShader();
        if (shader == null)
        {
            ApplyPngToMaterial(whiteboardMaterial, ref whiteboardTexture, "ScenarioWhiteboardTexture", nextPng);
            yield break;
        }

        var session = BeginTransition(whiteboardGo, shader, restoresOriginals: true, opacity: 1f, glow: 0f, fresnel: 0.6f);
        session.PendingPeakAction = () =>
            ApplyPngToMaterial(whiteboardMaterial, ref whiteboardTexture, "ScenarioWhiteboardTexture", nextPng);

        float elapsed = 0f;
        while (elapsed < SwapFlashDuration)
        {
            if (whiteboardGo == null) break;
            elapsed += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(elapsed / SwapFlashDuration);
            float glow;
            float fresnel;
            if (u < SwapFlashPeakFraction)
            {
                float p = u / SwapFlashPeakFraction;
                glow = SwapFlashPeakGlow * (1f - (1f - p) * (1f - p));
                fresnel = Mathf.Lerp(0.6f, 2.0f, p);
            }
            else
            {
                session.RunPendingPeakAction();
                float p = (u - SwapFlashPeakFraction) / (1f - SwapFlashPeakFraction);
                glow = SwapFlashPeakGlow * Mathf.Pow(1f - p, 2.4f);
                fresnel = Mathf.Lerp(2.0f, 0.4f, p);
            }
            session.SetState(1f, glow, fresnel);
            yield return null;
        }

        FinishTransition(session);
    }

    private IEnumerator SwapObjectsCoroutine(GameObject outgoing, GameObject incoming, float delay, Action onOutgoingDone)
    {
        if (delay > 0f) yield return WaitUnscaled(delay);
        if (outgoing != null)
        {
            yield return DisappearObjectCoroutine(outgoing, 0f, onOutgoingDone);
        }
        if (incoming != null)
        {
            yield return AppearObjectsCoroutine(new[] { incoming }, 0f);
        }
    }

    private IEnumerator DisappearObjectCoroutine(GameObject target, float delay, Action onDone)
    {
        if (delay > 0f) yield return WaitUnscaled(delay);
        if (target == null)
        {
            onDone?.Invoke();
            yield break;
        }

        Shader shader = ResolveTransitionShader();
        if (shader == null)
        {
            onDone?.Invoke();
            yield break;
        }

        var session = BeginTransition(target, shader, restoresOriginals: false, opacity: 1f, glow: 0f, fresnel: 0.6f);
        float elapsed = 0f;
        while (elapsed < DisappearDuration)
        {
            if (target == null) break;
            elapsed += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(elapsed / DisappearDuration);
            float opacity;
            float glow;
            float fresnel;
            if (u < DisappearRiseFraction)
            {
                float p = u / DisappearRiseFraction;
                opacity = 1f;
                glow = DisappearPeakGlow * (1f - (1f - p) * (1f - p));
                fresnel = Mathf.Lerp(0.6f, 2.2f, p);
            }
            else
            {
                float p = (u - DisappearRiseFraction) / (1f - DisappearRiseFraction);
                opacity = Mathf.Pow(1f - p, 1.8f);
                // Keep glow bright as opacity drops so the silhouette fades cleanly as light rather than turning muddy.
                glow = Mathf.Lerp(DisappearPeakGlow, DisappearTailGlow, p);
                fresnel = 2.2f;
            }
            session.SetState(opacity, glow, fresnel);
            yield return null;
        }

        FinishTransition(session);
        onDone?.Invoke();
    }

    private IEnumerator AppearObjectsCoroutine(GameObject[] targets, float delay)
    {
        if (delay > 0f) yield return WaitUnscaled(delay);
        if (targets == null || targets.Length == 0) yield break;

        Shader shader = ResolveTransitionShader();
        if (shader == null)
        {
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] != null) targets[i].SetActive(true);
            }
            yield break;
        }

        var sessions = new List<MaterialTransitionSession>(targets.Length);
        for (int i = 0; i < targets.Length; i++)
        {
            GameObject target = targets[i];
            if (target == null) continue;
            var session = BeginTransition(target, shader, restoresOriginals: true, opacity: 0f, glow: AppearInitialGlow, fresnel: 2.0f);
            target.SetActive(true);
            sessions.Add(session);
        }
        if (sessions.Count == 0) yield break;

        float elapsed = 0f;
        while (elapsed < AppearDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(elapsed / AppearDuration);
            float opacity;
            float glow;
            float fresnel;
            if (u < AppearRiseFraction)
            {
                float p = u / AppearRiseFraction;
                opacity = Mathf.SmoothStep(0f, 1f, p);
                glow = Mathf.Lerp(AppearInitialGlow, AppearPeakGlow, 1f - (1f - p) * (1f - p));
                fresnel = 2.0f;
            }
            else
            {
                float p = (u - AppearRiseFraction) / (1f - AppearRiseFraction);
                opacity = 1f;
                glow = AppearPeakGlow * Mathf.Pow(1f - p, 2.4f);
                fresnel = Mathf.Lerp(2.0f, 0.4f, p);
            }
            for (int i = 0; i < sessions.Count; i++)
            {
                sessions[i].SetState(opacity, glow, fresnel);
            }
            yield return null;
        }

        for (int i = 0; i < sessions.Count; i++)
        {
            FinishTransition(sessions[i]);
        }
    }

    private static IEnumerator WaitUnscaled(float seconds)
    {
        float t = 0f;
        while (t < seconds)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private Shader ResolveTransitionShader()
    {
        if (transitionShader == null)
        {
            transitionShader = Resources.Load<Shader>(TransitionShaderPath) ?? Shader.Find(TransitionShaderName);
        }
        return transitionShader;
    }

    private MaterialTransitionSession BeginTransition(
        GameObject target, Shader shader, bool restoresOriginals, float opacity, float glow, float fresnel)
    {
        var session = MaterialTransitionSession.Begin(target, shader, restoresOriginals, opacity, glow, fresnel);
        activeTransitions.Add(session);
        return session;
    }

    private void FinishTransition(MaterialTransitionSession session)
    {
        if (session == null) return;
        activeTransitions.Remove(session);
        session.CompleteAndDispose();
    }

    private void StopSwapEffects()
    {
        if (transitionHost != null)
        {
            for (int i = 0; i < activeSwapCoroutines.Count; i++)
            {
                if (activeSwapCoroutines[i] != null) transitionHost.StopCoroutine(activeSwapCoroutines[i]);
            }
        }
        activeSwapCoroutines.Clear();
        for (int i = 0; i < activeTransitions.Count; i++)
        {
            activeTransitions[i].CompleteAndDispose();
        }
        activeTransitions.Clear();
        transitionHost = null;
    }

    /// <summary>
    /// Temporarily replaces a prop's renderer materials with InteriorTransition instances,
    /// keeping base maps synced and restoring original materials and hotspot state on completion or abort.
    /// </summary>
    private sealed class MaterialTransitionSession
    {
        private readonly GameObject target;
        private readonly bool restoresOriginals;
        private readonly InteriorHotspot hotspot;
        private readonly bool savedInteractable;
        private readonly List<RendererSlot> slots = new List<RendererSlot>();
        private bool disposed;

        public Action PendingPeakAction;

        private sealed class RendererSlot
        {
            public Renderer Renderer;
            public Material[] Originals;
            public Material[] Temps;
        }

        private MaterialTransitionSession(GameObject target, bool restoresOriginals)
        {
            this.target = target;
            this.restoresOriginals = restoresOriginals;
            hotspot = target != null ? target.GetComponent<InteriorHotspot>() : null;
            if (hotspot != null)
            {
                hotspot.SetHovered(false);
                savedInteractable = hotspot.Interactable;
                hotspot.Interactable = false;
            }
        }

        public static MaterialTransitionSession Begin(
            GameObject target, Shader shader, bool restoresOriginals, float opacity, float glow, float fresnel)
        {
            var session = new MaterialTransitionSession(target, restoresOriginals);
            if (target == null || shader == null) return session;

            foreach (Renderer renderer in target.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null) continue;
                Material[] originals = renderer.sharedMaterials;
                var temps = new Material[originals.Length];
                for (int i = 0; i < originals.Length; i++)
                {
                    temps[i] = originals[i] != null ? CreateTransitionMaterial(originals[i], shader) : null;
                }
                renderer.sharedMaterials = temps;
                session.slots.Add(new RendererSlot
                {
                    Renderer = renderer,
                    Originals = originals,
                    Temps = temps,
                });
            }

            session.SetState(opacity, glow, fresnel);
            return session;
        }

        public void RunPendingPeakAction()
        {
            if (PendingPeakAction == null) return;
            Action action = PendingPeakAction;
            PendingPeakAction = null;
            action();
        }

        public void SetState(float opacity, float glowIntensity, float fresnel)
        {
            if (disposed) return;
            Color hdrGlow = TransitionGlowColor * glowIntensity;
            for (int i = 0; i < slots.Count; i++)
            {
                RendererSlot slot = slots[i];
                for (int m = 0; m < slot.Temps.Length; m++)
                {
                    Material temp = slot.Temps[m];
                    if (temp == null) continue;
                    if (!temp.HasProperty(TransitionOpacityId))
                    {
                        Color tint = slot.Originals[m].GetColor(BaseColorId);
                        tint.a *= opacity;
                        temp.SetColor(BaseColorId, tint);
                        continue;
                    }
                    SyncBaseMap(slot.Originals[m], temp);
                    temp.SetFloat(TransitionOpacityId, opacity);
                    temp.SetColor(TransitionGlowId, hdrGlow);
                    temp.SetFloat(TransitionFresnelId, fresnel);
                }
            }
        }

        public void CompleteAndDispose()
        {
            if (disposed) return;
            disposed = true;
            RunPendingPeakAction();

            if (restoresOriginals && target != null)
            {
                for (int i = 0; i < slots.Count; i++)
                {
                    RendererSlot slot = slots[i];
                    if (slot.Renderer != null)
                    {
                        slot.Renderer.sharedMaterials = slot.Originals;
                    }
                }
                if (hotspot != null)
                {
                    hotspot.Interactable = savedInteractable;
                    hotspot.RefreshOriginalMaterials();
                }
            }

            for (int i = 0; i < slots.Count; i++)
            {
                Material[] temps = slots[i].Temps;
                for (int m = 0; m < temps.Length; m++)
                {
                    if (temps[m] != null) UnityEngine.Object.Destroy(temps[m]);
                }
            }
            slots.Clear();
        }

        private static Material CreateTransitionMaterial(Material src, Shader shader)
        {
            // 透明な覆いが深度を先に書くと退場中に中身が消えるため、元の透明材質のまま薄くする。
            if (src.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") && src.HasProperty(BaseColorId))
                return new Material(src);

            var mat = new Material(shader) { name = src.name + " (InteriorTransition)" };

            SyncBaseMap(src, mat);

            if (src.HasProperty(BaseColorId))
                mat.SetColor(BaseColorId, src.GetColor(BaseColorId));
            else if (src.HasProperty(LegacyColorId))
                mat.SetColor(BaseColorId, src.GetColor(LegacyColorId));

            if (src.HasProperty(SmoothnessId))
                mat.SetFloat(SmoothnessId, src.GetFloat(SmoothnessId));
            if (src.HasProperty(MetallicId))
                mat.SetFloat(MetallicId, src.GetFloat(MetallicId));

            Texture metallicMap = src.HasProperty(MetallicGlossMapId) ? src.GetTexture(MetallicGlossMapId) : null;
            bool useMetallicMap = metallicMap != null && src.IsKeywordEnabled("_METALLICSPECGLOSSMAP");
            mat.SetFloat(UseMetallicMapId, useMetallicMap ? 1f : 0f);
            if (useMetallicMap) mat.SetTexture(MetallicGlossMapId, metallicMap);

            Texture bumpMap = src.HasProperty(BumpMapId) ? src.GetTexture(BumpMapId) : null;
            bool useBumpMap = bumpMap != null && src.IsKeywordEnabled("_NORMALMAP");
            mat.SetFloat(UseBumpMapId, useBumpMap ? 1f : 0f);
            if (useBumpMap)
            {
                mat.SetTexture(BumpMapId, bumpMap);
                if (src.HasProperty(BumpScaleId)) mat.SetFloat(BumpScaleId, src.GetFloat(BumpScaleId));
            }

            if (src.HasProperty(OcclusionMapId))
            {
                Texture occMap = src.GetTexture(OcclusionMapId);
                if (occMap != null) mat.SetTexture(OcclusionMapId, occMap);
            }
            if (src.HasProperty(OcclusionStrengthId))
                mat.SetFloat(OcclusionStrengthId, src.GetFloat(OcclusionStrengthId));

            bool alphaClip = src.IsKeywordEnabled("_ALPHATEST_ON")
                || (src.HasProperty(AlphaClipId) && src.GetFloat(AlphaClipId) > 0.5f);
            mat.SetFloat(AlphaClipId, alphaClip ? 1f : 0f);
            if (src.HasProperty(CutoffId))
                mat.SetFloat(CutoffId, src.GetFloat(CutoffId));
            if (src.HasProperty(CullId))
                mat.SetFloat(CullId, src.GetFloat(CullId));

            return mat;
        }

        private static void SyncBaseMap(Material src, Material dst)
        {
            if (src == null || dst == null) return;
            Texture tex = src.HasProperty(BaseMapId) ? src.GetTexture(BaseMapId) : src.mainTexture;
            if (dst.GetTexture(BaseMapId) != tex)
            {
                dst.SetTexture(BaseMapId, tex);
            }
            Vector2 scale = src.HasProperty(BaseMapId) ? src.GetTextureScale(BaseMapId) : src.mainTextureScale;
            Vector2 offset = src.HasProperty(BaseMapId) ? src.GetTextureOffset(BaseMapId) : src.mainTextureOffset;
            if (dst.GetTextureScale(BaseMapId) != scale) dst.SetTextureScale(BaseMapId, scale);
            if (dst.GetTextureOffset(BaseMapId) != offset) dst.SetTextureOffset(BaseMapId, offset);
        }
    }

    private static InteriorHotspot AddHotspot(
        GameObject target,
        string id,
        string label,
        bool interactable,
        List<InteriorHotspot> hotspots,
        float holdDuration = 0f,
        bool showIdleCue = false)
    {
        var spot = target.GetComponent<InteriorHotspot>() ?? target.AddComponent<InteriorHotspot>();
        spot.Configure(id, label, interactable, holdDuration, showIdleCue);
        hotspots.Add(spot);
        return spot;
    }

    private static void ClearHotspotsFromRoom(Transform root, List<InteriorHotspot> hotspots)
    {
        for (int i = 0; i < hotspots.Count; i++)
        {
            if (hotspots[i] != null)
            {
                hotspots[i].SetHovered(false);
                UnityEngine.Object.Destroy(hotspots[i]);
            }
        }
        hotspots.Clear();
        if (root == null) return;
        foreach (InteriorHotspot leftover in root.GetComponentsInChildren<InteriorHotspot>(true))
        {
            if (leftover == null) continue;
            leftover.SetHovered(false);
            UnityEngine.Object.Destroy(leftover);
        }
    }

    private static void DestroyGameObject(ref GameObject go)
    {
        if (go != null)
        {
            UnityEngine.Object.Destroy(go);
            go = null;
        }
    }

    /// <summary>
    /// 部屋に常設する5灯。展示台の照明は模型の表示期間だけ使うため、展示台側に持たせる。
    /// </summary>
    private void BuildRoomLights(Transform root, bool windowed)
    {
        // 1. シャンデリアの下飾りが影を落とさないよう、最下端のすぐ下から机を照らす。
        InteriorMode.CreateRoomSpotLight(
            root, "PendantKeyLight",
            new Vector3(0.45f, 2.41f, 0.45f),
            Quaternion.Euler(90f, 0f, 0f),
            new Color(1.00f, 0.87f, 0.68f),
            intensity: 6.2f,
            range: 7.2f,
            spotAngle: 130f,
            innerSpotAngle: 60f,
            castShadows: GraphicsConfig.SunShadows,
            shadowStrength: 0.88f,
            shadowBias: 0.32f,
            shadowNormalBias: 0.32f,
            shadowNearPlane: 0.15f);

        // 2. Banker's desk lamp (under green glass shade at 1.29, 1.085, 0.70): focused warm amber pool on the desk.
        InteriorMode.CreateRoomPointLight(
            root, "DeskLampLight",
            new Vector3(1.29f, 0.99f, 0.70f),
            new Color(1.00f, 0.74f, 0.36f),
            intensity: 0.65f,
            range: 2.6f);

        // 3. Front window/curtain key: blends smoothly from warm indoor fill (closed) to daylight (open) in SetCurtainOpen.
        windowFrontLight = InteriorMode.CreateRoomSpotLight(
            root, "WindowFrontKey",
            Vector3.zero,
            Quaternion.identity,
            ClosedFrontLightColor,
            intensity: ClosedFrontIntensity,
            range: 8.5f,
            spotAngle: 120f,
            innerSpotAngle: 50f,
            castShadows: false,
            shadowStrength: 0.82f,
            shadowBias: 0.32f,
            shadowNormalBias: 0.32f,
            shadowNearPlane: 0.20f);
        ConfigureWindowFrontLight(windowed);

        // 4. Restrained rear-side bounce keeping whiteboard, desk front moldings, and plaques readable without washing out shadows.
        interiorBounceFill = InteriorMode.CreateRoomPointLight(
            root, "InteriorBounceFill",
            new Vector3(0.90f, 2.10f, -1.25f),
            new Color(1.00f, 0.92f, 0.80f),
            intensity: ClosedBounceIntensity,
            range: 8.5f);

        // 窓際の壁にはシャンデリアの光が届きにくいため、写真と市章を斜め上から照らす。
        frameLight = InteriorMode.CreateRoomSpotLight(
            root, "FrameLight", new Vector3(2.14f, 2.91f, 2.22f),
            Quaternion.LookRotation(new Vector3(1.65f, -0.97f, -0.18f)),
            new Color(1f, 0.96f, 0.89f), intensity: 2.2f, range: 3.5f, spotAngle: 87f, innerSpotAngle: 48f);
        frameLight.enabled = false;
    }

    private void ConfigureWindowFrontLight(bool windowed)
    {
        if (windowFrontLight == null) return;
        windowFrontLight.spotAngle = windowed ? 114f : 120f;
        windowFrontLight.innerSpotAngle = windowed ? 46f : 50f;
        bool castShadows = windowed && GraphicsConfig.SunShadows;
        windowFrontLight.shadows = castShadows
            ? (GraphicsConfig.SoftShadows ? LightShadows.Soft : LightShadows.Hard)
            : LightShadows.None;
        if (castShadows)
        {
            var lightData = windowFrontLight.GetUniversalAdditionalLightData();
            if (lightData != null)
            {
                lightData.usePipelineSettings = false;
                lightData.additionalLightsShadowResolutionTier = UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierHigh;
                lightData.softShadowQuality = GraphicsConfig.SoftShadows ? SoftShadowQuality.Medium : SoftShadowQuality.Low;
            }
        }
    }

    private void ApplyEmissiveLampMaterial(GameObject root)
    {
        if (root == null) return;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            Material[] mats = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
            {
                Material src = mats[i];
                if (src == null || !src.name.StartsWith(LampGlowMaterialPrefix, StringComparison.Ordinal)) continue;
                if (lampGlowMaterial == null)
                {
                    lampGlowMaterial = new Material(src) { name = LampGlowMaterialPrefix + " (Runtime Emissive)" };
                    lampGlowMaterial.EnableKeyword("_EMISSION");
                    if (lampGlowMaterial.HasProperty("_EmissionColor"))
                        lampGlowMaterial.SetColor("_EmissionColor", new Color(1.0f, 0.86f, 0.58f) * 2.2f);
                }
                mats[i] = lampGlowMaterial;
                changed = true;
            }
            if (changed) renderer.sharedMaterials = mats;
        }
    }

    private static void DestroyRuntime(ref Texture2D tex, ref Material mat)
    {
        if (tex != null)
        {
            UnityEngine.Object.Destroy(tex);
            tex = null;
        }
        if (mat != null)
        {
            UnityEngine.Object.Destroy(mat);
            mat = null;
        }
    }

    private static GameObject InstantiatePart(string partName, Transform parent, Vector3 localPos, Quaternion localRot)
    {
        if (ModelManager.Instance == null) return null;
        GameObject prefab = ModelManager.Instance.GetModel(ModelRoot + partName);
        if (prefab == null) return null;
        GameObject instance = UnityEngine.Object.Instantiate(prefab, parent);
        instance.name = partName;
        instance.transform.localPosition = localPos;
        instance.transform.localRotation = localRot;
        instance.transform.localScale = Vector3.one;
        return instance;
    }

    private static void BindCityInsigniaMaterials(GameObject root)
    {
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            Material[] mats = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
            {
                Material shared = CityInsignia.MaterialFor(mats[i]);
                if (shared != null)
                {
                    mats[i] = shared;
                    changed = true;
                }
            }
            if (changed) renderer.sharedMaterials = mats;
        }
    }

    private static void BindSlotMaterial(GameObject root, string slotPrefix, ref Material runtimeMat)
    {
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            Material[] mats = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
            {
                Material src = mats[i];
                if (src == null || !src.name.StartsWith(slotPrefix, StringComparison.Ordinal)) continue;
                if (runtimeMat == null)
                {
                    runtimeMat = new Material(src) { name = slotPrefix + " (Runtime)" };
                    // Neutralize base color tint and curb specular glare so Canvas2D text stays legible from any angle.
                    if (runtimeMat.HasProperty("_BaseColor"))
                        runtimeMat.SetColor("_BaseColor", Color.white);
                    else if (runtimeMat.HasProperty("_Color"))
                        runtimeMat.SetColor("_Color", Color.white);
                    if (runtimeMat.HasProperty("_Smoothness"))
                        runtimeMat.SetFloat("_Smoothness", 0.15f);
                }
                mats[i] = runtimeMat;
                changed = true;
            }
            if (changed) renderer.sharedMaterials = mats;
        }
    }

    private static void ApplyPngToMaterial(Material mat, ref Texture2D slotTex, string texName, string pngBase64)
    {
        if (mat == null || string.IsNullOrEmpty(pngBase64)) return;
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(pngBase64);
        }
        catch (FormatException e)
        {
            Debug.LogWarning($"MayorOfficeBuilder: invalid plaque base64: {e.Message}");
            return;
        }

        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true)
        {
            name = texName,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        if (!tex.LoadImage(bytes))
        {
            UnityEngine.Object.Destroy(tex);
            return;
        }
        tex.Apply(true, true);

        if (slotTex != null) UnityEngine.Object.Destroy(slotTex);
        slotTex = tex;

        if (mat.HasProperty("_BaseMap"))
            mat.SetTexture("_BaseMap", slotTex);
        else
            mat.mainTexture = slotTex;
        HoverMaterials.Refresh(mat);
    }
}
