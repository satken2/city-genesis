using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Interior room builder for the mayor's office scenario introduction (`kind = "mayor_office"`).
/// Uses the windowed shell when placed on top of a city hall, or the windowless blind shell on the isolated stage.
/// Places the framed city emblem above the wall-mounted city name plaque on the right wall, stands the ceremonial
/// city flag on a floor pole between the desk and the right wall, wires the desk mayor nameplate ("Mayor <Steam name>"),
/// and displays the standing scenario briefing whiteboard via Canvas2D PNGs.
/// </summary>
public sealed class MayorOfficeBuilder : IInteriorRoomBuilder
{
    private const string ModelRoot = "Models/Interiors/mayor_office/";
    private const string CityPlaqueSlotMaterial = "SLOT_CITY_NAMEPLATE";
    private const string MayorNameplateSlotMaterial = "SLOT_MAYOR_NAMEPLATE";
    private const string WhiteboardSlotMaterial = "SLOT_SCENARIO_WHITEBOARD";
    private const string LampGlowMaterialPrefix = "MAT_LAMP_GLOW";

    private static readonly Vector3 MayorNameplateLocalPos = new Vector3(0.58f, 0.76f, 0.16f);
    private static readonly Vector3 MayorNameplateLocalEuler = new Vector3(0f, 14f, 0f);
    private static readonly Vector3 CityNamePlaqueLocalPos = new Vector3(3.79f, 1.42f, 1.70f);
    private static readonly Vector3 CityEmblemLocalPos = new Vector3(3.79f, 2.28f, 1.70f);
    private static readonly Vector3 CityFlagLocalPos = new Vector3(2.40f, 0f, 1.56f);
    private static readonly Vector3 CityFlagLocalEuler = new Vector3(0f, 8f, 0f);
    private static readonly Vector3 WhiteboardLocalPos = new Vector3(-1.47f, 0f, 0.38f);
    private static readonly Vector3 WhiteboardLocalEuler = new Vector3(0f, -10f, 0f);
    private static readonly Vector3 WhiteboardLocalScale = new Vector3(1.10f, 1.046f, 1.0f);
    private static readonly Vector3 ChairLocalPos = new Vector3(0.55f, 0f, 1.36f);
    private static readonly Vector3 ChairLocalEuler = new Vector3(0f, 8f, 0f);

    private Material cityPlaqueMaterial;
    private Texture2D cityPlaqueTexture;
    private Material mayorNameplateMaterial;
    private Texture2D mayorNameplateTexture;
    private Material whiteboardMaterial;
    private Texture2D whiteboardTexture;
    private Material lampGlowMaterial;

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
        bool windowed = !placement.IsIsolated && request.Variant != "windowless";

        GameObject shellGo = InstantiatePart(windowed ? "shell_windowed" : "shell_windowless", root, Vector3.zero, Quaternion.identity);
        GameObject furnitureGo = InstantiatePart("furniture", root, Vector3.zero, Quaternion.identity);
        ApplyEmissiveLampMaterial(shellGo);
        ApplyEmissiveLampMaterial(furnitureGo);
        BuildRoomLights(root, windowed);

        // Standing whiteboard on the left displaying the scenario briefing texture from Tauri.
        GameObject whiteboardGo = InstantiatePart("whiteboard", root, WhiteboardLocalPos, Quaternion.Euler(WhiteboardLocalEuler));
        if (whiteboardGo != null)
        {
            whiteboardGo.transform.localScale = WhiteboardLocalScale;
            BindSlotMaterial(whiteboardGo, WhiteboardSlotMaterial, ref whiteboardMaterial);
            ApplyPngToMaterial(
                whiteboardMaterial,
                ref whiteboardTexture,
                "ScenarioWhiteboardTexture",
                request.GetPayloadString("whiteboard_png_base64"));
        }

        // Desk mayor nameplate: faces the camera and displays "Mayor <Steam name>" (non-interactive).
        GameObject mayorPlateGo = InstantiatePart("nameplate", root, MayorNameplateLocalPos, Quaternion.Euler(MayorNameplateLocalEuler));
        if (mayorPlateGo != null)
        {
            BindSlotMaterial(mayorPlateGo, MayorNameplateSlotMaterial, ref mayorNameplateMaterial);
            ApplyPngToMaterial(
                mayorNameplateMaterial,
                ref mayorNameplateTexture,
                "MayorDeskNameplateTexture",
                request.GetPayloadString("mayor_nameplate_png_base64"));
        }

        // Wall-mounted city name plaque hung directly below the framed city emblem (clickable to rename city).
        GameObject cityPlaqueGo = InstantiatePart("city_name_plaque", root, CityNamePlaqueLocalPos, Quaternion.identity);
        if (cityPlaqueGo != null)
        {
            BindSlotMaterial(cityPlaqueGo, CityPlaqueSlotMaterial, ref cityPlaqueMaterial);
            ApplyPngToMaterial(
                cityPlaqueMaterial,
                ref cityPlaqueTexture,
                "CityWallPlaqueTexture",
                request.GetPayloadString("nameplate_png_base64"));
            var spot = cityPlaqueGo.AddComponent<InteriorHotspot>();
            bool editable = request.GetPayloadBool("nameplate_editable", true);
            spot.Configure("nameplate", request.GetLabel("nameplate", "City Name"), editable);
            hotspots.Add(spot);
        }

        // Wall-mounted framed city emblem above the city name plaque (opens insignia editor).
        GameObject emblemGo = InstantiatePart("city_emblem", root, CityEmblemLocalPos, Quaternion.identity);
        if (emblemGo != null)
        {
            BindCityInsigniaMaterials(emblemGo);
            var spot = emblemGo.AddComponent<InteriorHotspot>();
            spot.Configure("city_flag", request.GetLabel("city_flag", "City Emblem & Flag"), true);
            hotspots.Add(spot);
        }

        // Ceremonial standing city flag on a floor flagpole between the desk and the right wall.
        GameObject flagGo = InstantiatePart("city_flag", root, CityFlagLocalPos, Quaternion.Euler(CityFlagLocalEuler));
        if (flagGo != null)
        {
            BindCityInsigniaMaterials(flagGo);
            var spot = flagGo.AddComponent<InteriorHotspot>();
            spot.Configure("city_flag", request.GetLabel("city_flag", "City Emblem & Flag"), true);
            hotspots.Add(spot);
        }

        GameObject chairGo = InstantiatePart("chair", root, ChairLocalPos, Quaternion.Euler(ChairLocalEuler));
        if (chairGo != null)
        {
            var spot = chairGo.AddComponent<InteriorHotspot>();
            spot.Configure("mayor_chair", request.GetLabel("mayor_chair", "Take Office"), true);
            hotspots.Add(spot);
        }

        viewConfig = new InteriorViewConfig
        {
            EyeLocal = new Vector3(-0.50f, 1.54f, -2.32f),
            LookAtLocal = new Vector3(0.06f, 1.28f, 1.20f),
            MaxYawDelta = 42f,
            MinPitch = -18f,
            MaxPitch = 28f,
            FieldOfView = 56f,
            NearClipPlane = 0.06f,
            HasWindow = windowed,
            WindowCenterLocal = new Vector3(0f, 1.85f, 3.1f),
            DefaultExitTransition = windowed ? "pullout_overlook" : "fade_to_default",
        };
    }

    public void UpdateRoom(InteriorUpdateRequest update)
    {
        if (update == null) return;
        string cityPng = update.GetString("nameplate_png_base64");
        if (!string.IsNullOrEmpty(cityPng))
        {
            ApplyPngToMaterial(cityPlaqueMaterial, ref cityPlaqueTexture, "CityWallPlaqueTexture", cityPng);
        }
        string mayorPng = update.GetString("mayor_nameplate_png_base64");
        if (!string.IsNullOrEmpty(mayorPng))
        {
            ApplyPngToMaterial(mayorNameplateMaterial, ref mayorNameplateTexture, "MayorDeskNameplateTexture", mayorPng);
        }
        string whiteboardPng = update.GetString("whiteboard_png_base64");
        if (!string.IsNullOrEmpty(whiteboardPng))
        {
            ApplyPngToMaterial(whiteboardMaterial, ref whiteboardTexture, "ScenarioWhiteboardTexture", whiteboardPng);
        }
    }

    public void Dispose()
    {
        DestroyRuntime(ref cityPlaqueTexture, ref cityPlaqueMaterial);
        DestroyRuntime(ref mayorNameplateTexture, ref mayorNameplateMaterial);
        DestroyRuntime(ref whiteboardTexture, ref whiteboardMaterial);
        if (lampGlowMaterial != null)
        {
            UnityEngine.Object.Destroy(lampGlowMaterial);
            lampGlowMaterial = null;
        }
    }

    /// <summary>
    /// Fixture-matched 4-light interior rig (stays within URP's 4-light per-object budget on all platforms):
    /// shadow-casting ceiling pendant key, shadow-casting angled window daylight key (or warm blind fill when windowless),
    /// warm banker's desk lamp pool, and a restrained bounce fill so shadows and recessed corners keep rich contrast.
    /// </summary>
    private static void BuildRoomLights(Transform root, bool windowed)
    {
        // 1. Overhead chandelier key (below brass finial at Y=2.61): tight frustum for crisp room-scale soft shadows.
        InteriorMode.CreateRoomSpotLight(
            root, "PendantKeyLight",
            new Vector3(0.45f, 2.58f, 0.45f),
            Quaternion.Euler(90f, 0f, 0f),
            new Color(1.00f, 0.87f, 0.68f),
            intensity: 9.2f,
            range: 7.2f,
            spotAngle: 124f,
            innerSpotAngle: 54f,
            castShadows: GraphicsConfig.SunShadows,
            shadowStrength: 0.82f,
            shadowBias: 0.32f,
            shadowNormalBias: 0.32f,
            shadowNearPlane: 0.15f);

        // 2. Banker's desk lamp (under green glass shade at 1.29, 1.085, 0.70): focused warm amber pool on the desk.
        InteriorMode.CreateRoomPointLight(
            root, "DeskLampLight",
            new Vector3(1.29f, 0.99f, 0.70f),
            new Color(1.00f, 0.74f, 0.36f),
            intensity: 0.85f,
            range: 2.6f);

        // 3. Angled window daylight key casting directional shadows across chair, desk, and right-wall moldings,
        //    or warm front fill for the closed-blind windowless office.
        if (windowed)
        {
            Vector3 windowPos = new Vector3(-0.35f, 2.42f, 2.75f);
            Vector3 windowTarget = new Vector3(0.45f, 0.50f, 0.10f);
            InteriorMode.CreateRoomSpotLight(
                root, "WindowDaylightKey",
                windowPos,
                Quaternion.LookRotation((windowTarget - windowPos).normalized, Vector3.up),
                new Color(0.76f, 0.88f, 1.00f),
                intensity: 7.8f,
                range: 8.5f,
                spotAngle: 114f,
                innerSpotAngle: 46f,
                castShadows: GraphicsConfig.SunShadows,
                shadowStrength: 0.76f,
                shadowBias: 0.32f,
                shadowNormalBias: 0.32f,
                shadowNearPlane: 0.20f);
        }
        else
        {
            Vector3 frontPos = new Vector3(0.0f, 2.45f, 1.85f);
            Vector3 frontTarget = new Vector3(0.35f, 0.70f, 0.0f);
            InteriorMode.CreateRoomSpotLight(
                root, "WindowlessFrontFill",
                frontPos,
                Quaternion.LookRotation((frontTarget - frontPos).normalized, Vector3.up),
                new Color(1.00f, 0.88f, 0.70f),
                intensity: 3.6f,
                range: 8.0f,
                spotAngle: 120f,
                innerSpotAngle: 50f,
                castShadows: false);
        }

        // 4. Restrained rear-side bounce keeping whiteboard, desk front moldings, and plaques readable without washing out shadows.
        InteriorMode.CreateRoomPointLight(
            root, "InteriorBounceFill",
            new Vector3(0.90f, 2.10f, -1.25f),
            new Color(1.00f, 0.92f, 0.80f),
            intensity: 1.75f,
            range: 8.5f);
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
