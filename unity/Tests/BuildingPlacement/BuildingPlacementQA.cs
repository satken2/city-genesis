using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// Load the main components in an isolated Unity project and verify state transitions for modes and IPC diffs.
[InitializeOnLoad]
public static class BuildingPlacementQA
{
    static Assembly source;
    static int checks;
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static BuildingPlacementQA()
    {
        if (SessionState.GetBool("BuildingPlacementQA.Pending", false)) EditorApplication.delayCall += Run;
    }
    static object Get(object o, string key) => o.GetType().GetField(key, Flags).GetValue(o);
    static void Set(object o, string key, object value) => o.GetType().GetField(key, Flags).SetValue(o, value);
    static object Property(object o, string key) => o.GetType().GetProperty(key).GetValue(o);
    static object Call(object o, string name, params object[] args) => o.GetType().GetMethod(name, Flags).Invoke(o, args);
    static void Check(bool pass, string message) { checks++; if (!pass) throw new Exception(message); }
    static Component Add(string name)
    {
        var component = new GameObject(name).AddComponent(source.GetType(name));
        if (component is Behaviour behaviour) behaviour.enabled = false;
        return component;
    }
    static void Mode(object manager, string name) => Call(manager, "SetPlacementMode", Enum.Parse(source.GetType("BuildingPlacementMode"), name));
    static void Command(object manager, string json)
    {
        var jsonType = Assembly.Load("Newtonsoft.Json").GetType("Newtonsoft.Json.Linq.JObject");
        var token = jsonType.GetMethod("Parse", new[] { typeof(string) }).Invoke(null, new object[] { json });
        Call(manager, "OnPlacementCommand", token);
    }

    static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < .001f;
    static bool SameAngle(float a, float b) => Mathf.Abs(Mathf.DeltaAngle(a, b)) < .01f;

    static void CheckCityHallOwnership(Component manager, IDictionary agentMaster)
    {
        var constants = source.GetType("Constants");
        var cityVariant = (int)constants.GetField("VARIANT_CITY").GetValue(null);
        var buildingType = (int)constants.GetField("BUILDING_PUBLIC").GetValue(null);
        var landType = (int)constants.GetField("PARCEL_LAND").GetValue(null);
        var cityHall = Activator.CreateInstance(source.GetType("MasterDataStore+AgentMasterItem"));
        Set(cityHall, "bd_type", (int?)buildingType);
        Set(cityHall, "parcel_type", (int?)landType);
        agentMaster[cityVariant] = cityHall;
        var cityAgent = source.GetType("CityInfoStore").GetProperty("CityAgentId");
        cityAgent.GetSetMethod(true).Invoke(null, new object[] { 77 });
        Call(manager, "SetBuildingVariant", cityVariant);
        var parcel = Activator.CreateInstance(source.GetType("GeneratedModels.ParcelSummary"));
        Set(parcel, "parcel_type", landType);
        Set(parcel, "allowed_bd_mask", buildingType);
        var parcels = Add("ParcelManager");
        var stats = Add("VisualParcelStats");
        int mode = (int)source.GetType("VisualModeParcel").GetField("FILTER_OTHER").GetValue(null);

        Set(parcel, "owner_agent_id", (int?)78);
        Call(stats, "InitFrom", parcel);
        Check(Call(parcels, "ResolveDataVisColor", mode, stats, null, 42) == null, "private land is not highlighted for city hall");
        Set(manager, "selectedParcelId", -1);
        Call(manager, "OnParcelClick", 42, Vector3.zero, parcel);
        Check((int)Get(manager, "selectedParcelId") == -1, "city hall does not select a private parcel");

        Set(parcel, "owner_agent_id", (int?)77);
        Call(stats, "InitFrom", parcel);
        Check(Call(parcels, "ResolveDataVisColor", mode, stats, null, 42) != null, "city-owned land is highlighted for city hall");
        Call(manager, "OnParcelClick", 42, Vector3.zero, parcel);
        Check((int)Get(manager, "selectedParcelId") == 42, "city hall selects a city-owned parcel");
        cityAgent.GetSetMethod(true).Invoke(null, new object[] { null });
    }

    static void CheckTemporaryParcelHidden(Component manager, IDictionary agentMaster)
    {
        var constants = source.GetType("Constants");
        var farmType = (int)constants.GetField("BUILDING_FARM").GetValue(null);
        var landType = (int)constants.GetField("PARCEL_LAND").GetValue(null);
        var tempType = (int)constants.GetField("PARCEL_TEMPORARY").GetValue(null);
        var valueNone = (int)constants.GetField("VALUE_NONE").GetValue(null);
        var farm = Activator.CreateInstance(source.GetType("MasterDataStore+AgentMasterItem"));
        Set(farm, "bd_type", (int?)farmType);
        Set(farm, "parcel_type", (int?)tempType);
        agentMaster[99997] = farm;
        Call(manager, "SetBuildingVariant", 99997);

        var parcels = Add("ParcelManager");
        var tempParcel = Activator.CreateInstance(source.GetType("GeneratedModels.ParcelSummary"));
        Set(tempParcel, "parcel_id", 501);
        Set(tempParcel, "parcel_type", tempType);
        Set(tempParcel, "allowed_bd_mask", farmType);
        Set(tempParcel, "usage_id", valueNone);
        Set(tempParcel, "land_price", 10000f);
        Set(tempParcel, "center_point", new System.Collections.Generic.List<object> { 10f, 10f });
        Set(tempParcel, "polygon", new System.Collections.Generic.List<object>
        {
            new System.Collections.Generic.List<object> { 0f, 0f },
            new System.Collections.Generic.List<object> { 20f, 0f },
            new System.Collections.Generic.List<object> { 20f, 20f },
            new System.Collections.Generic.List<object> { 0f, 20f },
        });
        Call(parcels, "CreateOrUpdateParcelObject", tempParcel);
        Check(Call(parcels, "GetParcelObject", 501) == null, "temporary parcel creates no selectable GameObject");
        Check(((IList)Get(parcels, "outlines")).Count == 0, "temporary parcel creates no outline");
        Check(Call(parcels, "GetParcelSummary", 501) != null, "temporary parcel retains cached summary");
        Check((int)Call(parcels, "GetParcelIdAtPoint", new Vector3(10f, 0f, 10f)) == 501,
            "temporary parcel retains spatial lookup for buildings and traffic");

        var stats = Add("VisualParcelStats");
        var parcelVisualMode = source.GetType("VisualModeParcel");
        int filterFarm = (int)parcelVisualMode.GetField("FILTER_FARM").GetValue(null);
        int landPriceMode = (int)parcelVisualMode.GetField("LAND_PRICE").GetValue(null);
        Call(stats, "InitFrom", tempParcel);
        Check(Call(parcels, "ResolveDataVisColor", filterFarm, stats, null, 501) == null,
            "temporary parcel is not highlighted in buildable farm filter");
        Check(Call(parcels, "ResolveDataVisColor", landPriceMode, stats, null, 501) == null,
            "temporary parcel is excluded from data visualization");

        var landParcel = Activator.CreateInstance(source.GetType("GeneratedModels.ParcelSummary"));
        Set(landParcel, "parcel_id", 502);
        Set(landParcel, "parcel_type", landType);
        Set(landParcel, "allowed_bd_mask", farmType);
        Call(stats, "InitFrom", landParcel);
        Check(Call(parcels, "ResolveDataVisColor", filterFarm, stats, null, 502) != null,
            "regular land parcel remains highlighted for farms");

        var removal = Add("RemovalManager");
        Set(removal, "_parcelManager", parcels);
        int parcelObjType = (int)source.GetType("InputObjectType").GetField("PARCEL").GetValue(null);
        Check(!(bool)Call(removal, "IsRemovable", parcelObjType, 501),
            "temporary parcel is not removable as a parcel");

        UnityEngine.Object.DestroyImmediate(removal.gameObject);
        UnityEngine.Object.DestroyImmediate(stats.gameObject);
        UnityEngine.Object.DestroyImmediate(parcels.gameObject);
    }

    static void CheckScenarioRemovalConfirmation()
    {
        var constants = source.GetType("Constants");
        var inputObjType = source.GetType("InputObjectType");
        int buildingObjType = (int)inputObjType.GetField("BUILDING").GetValue(null);
        int pathObjType = (int)inputObjType.GetField("PATH").GetValue(null);
        int statusPending = (int)constants.GetField("STATUS_PENDING").GetValue(null);
        int statusScheduled = (int)constants.GetField("STATUS_SCHEDULED_CONSTRUCTION").GetValue(null);
        int statusConstructing = (int)constants.GetField("STATUS_CONSTRUCTING").GetValue(null);
        int statusActive = (int)constants.GetField("STATUS_ACTIVE").GetValue(null);
        int typeBuilding = (int)constants.GetField("TYPE_BUILDING").GetValue(null);
        int typeCity = (int)constants.GetField("TYPE_CITY").GetValue(null);
        int pathStreet = (int)constants.GetField("PATH_STREET").GetValue(null);
        int pathTransport = (int)constants.GetField("PATH_TRANSPORT").GetValue(null);

        var buildings = Add("BuildingManager");
        var paths = Add("PathManager");
        var removal = Add("RemovalManager");
        var bmInstance = buildings.GetType().GetProperty("Instance").GetSetMethod(true);
        bmInstance.Invoke(null, new object[] { buildings });
        Set(removal, "_pathManager", paths);
        try
        {
            var bCache = (IDictionary)Get(buildings, "buildingDataCache");
            object MakeBuilding(int id, int type, int status, string name)
            {
                var b = Activator.CreateInstance(source.GetType("GeneratedModels.BuildingSummary"));
                Set(b, "agent_id", id);
                Set(b, "type", type);
                Set(b, "variant", 101);
                Set(b, "status", status);
                Set(b, "name", name);
                return b;
            }
            bCache[601] = MakeBuilding(601, typeBuilding, statusActive, "Active Tower");
            bCache[602] = MakeBuilding(602, typeBuilding, statusConstructing, "Building Site");
            bCache[603] = MakeBuilding(603, typeBuilding, statusPending, "Planned House");
            bCache[604] = MakeBuilding(604, typeCity, statusActive, "City Hall");

            var pCache = (IDictionary)Get(paths, "pathDataCache");
            object MakePath(int id, int pathType, int status, string name)
            {
                var p = Activator.CreateInstance(source.GetType("GeneratedModels.PathSummary"));
                Set(p, "path_id", id);
                Set(p, "path_type", pathType);
                Set(p, "path_variant", 201);
                Set(p, "status", status);
                Set(p, "name", name);
                return p;
            }
            pCache[701] = MakePath(701, pathStreet, statusActive, "");
            pCache[702] = MakePath(702, pathStreet, statusScheduled, "");
            pCache[703] = MakePath(703, pathTransport, statusActive, "");

            // Normal mode: only planned buildings/paths are removable.
            Call(removal, "BeginRemovalMode", false);
            Check(!(bool)Call(removal, "IsRemovable", buildingObjType, 601), "normal bulldozer rejects active building");
            Check(!(bool)Call(removal, "IsRemovable", buildingObjType, 602), "normal bulldozer rejects constructing building");
            Check((bool)Call(removal, "IsRemovable", buildingObjType, 603), "normal bulldozer allows planned building");
            Check(!(bool)Call(removal, "IsRemovable", pathObjType, 701), "normal bulldozer rejects active road");
            Check((bool)Call(removal, "IsRemovable", pathObjType, 702), "normal bulldozer allows planned road");

            // Scenario mode: started/completed buildings and paths become removable, but require confirmation first.
            Call(removal, "BeginRemovalMode", true);
            Check((bool)Call(removal, "IsRemovable", buildingObjType, 601), "scenario bulldozer allows active building");
            Check((bool)Call(removal, "IsRemovable", buildingObjType, 602), "scenario bulldozer allows constructing building");
            Check(!(bool)Call(removal, "IsRemovable", buildingObjType, 604), "scenario bulldozer protects city hall");
            Check((bool)Call(removal, "IsRemovable", pathObjType, 701), "scenario bulldozer allows active road");
            Check(!(bool)Call(removal, "IsRemovable", pathObjType, 703), "scenario bulldozer protects transit segment");

            Call(removal, "TryRemove", buildingObjType, 601);
            Check((string)Get(removal, "_pendingConfirmType") == "building" && (int)Get(removal, "_pendingConfirmId") == 601,
                "active building requests confirmation instead of immediate delete");
            Check((int)Get(removal, "_processed").GetType().GetProperty("Count").GetValue(Get(removal, "_processed")) == 0,
                "pending confirmation does not mark building as processed");

            // Clicking another target while awaiting confirmation must not overwrite pending state.
            Call(removal, "TryRemove", pathObjType, 701);
            Check((string)Get(removal, "_pendingConfirmType") == "building" && (int)Get(removal, "_pendingConfirmId") == 601,
                "clicks while awaiting confirmation do not overwrite pending target");

            // Mismatched confirmation reply is ignored; cancellation clears pending state without deleting.
            Call(removal, "OnConfirmResult", "path", 701, false);
            Check((int)Get(removal, "_pendingConfirmId") == 601, "mismatched confirm reply is ignored");
            Call(removal, "OnConfirmResult", "building", 601, false);
            Check(Get(removal, "_pendingConfirmType") == null && (int)Get(removal, "_pendingConfirmId") == 0,
                "cancelling confirmation clears pending target");

            // Under-construction building also requests confirmation.
            Call(removal, "TryRemove", buildingObjType, 602);
            Check((string)Get(removal, "_pendingConfirmType") == "building" && (int)Get(removal, "_pendingConfirmId") == 602,
                "constructing building also requests confirmation");
            Call(removal, "OnConfirmResult", "building", 602, false);

            // Active road requests confirmation and clears on cancel.
            Call(removal, "TryRemove", pathObjType, 701);
            Check((string)Get(removal, "_pendingConfirmType") == "path" && (int)Get(removal, "_pendingConfirmId") == 701,
                "active road requests confirmation instead of immediate delete");
            Call(removal, "EndRemovalMode");
            Check(Get(removal, "_pendingConfirmType") == null && (int)Get(removal, "_pendingConfirmId") == 0,
                "exiting removal mode clears pending confirmation");
        }
        finally
        {
            bmInstance.Invoke(null, new object[] { null });
            UnityEngine.Object.DestroyImmediate(removal.gameObject);
            UnityEngine.Object.DestroyImmediate(paths.gameObject);
            UnityEngine.Object.DestroyImmediate(buildings.gameObject);
        }
    }

    // Of the cursor's terrain-hover handling (OnTerrainHoverDirect), resolve only the position and snapping, excluding preview-mesh generation.
    static void Hover(object manager, Vector3 cursor)
    {
        Set(manager, "directCenter", new Vector3(cursor.x, 0, cursor.z));
        Call(manager, "ResolveRoadPlacement", cursor);
    }

    // Free placement snaps to the road shoulder only when the cursor is placed on a 12 m-wide east-west street (centerline z=0).
    static void CheckFreeRoadSnap(Component manager)
    {
        var paths = Add("PathManager");
        var road = Activator.CreateInstance(source.GetType("GeneratedModels.PathSummary"));
        Set(road, "path_id", 777);
        Set(road, "path_variant", 88888);
        Set(road, "follow_terrain", -1);
        // Like the core, a path takes its variant's width when created.
        var masters = (IDictionary)Get(source.GetType("MasterDataStore").GetProperty("Instance").GetValue(null), "pathMasterById");
        Set(road, "width", Get(masters[88888], "width"));
        Call(paths, "RegisterPathSegments", road, new System.Collections.Generic.List<Vector3> { new Vector3(0, 0, 0), new Vector3(200, 0, 0) });
        Set(manager, "placementPaths", paths);
        float depth = (float)Property(manager, "PlacementDepth");

        Command(manager, "{\"variant\":99999,\"angle\":30}");
        Hover(manager, new Vector3(100, 0, -20));
        Check(!(bool)Property(manager, "HasRoadAnchor") && SameAngle((float)Property(manager, "PlacementAngle"), 30),
            "free placement off the road follows the cursor with the manual angle");
        Hover(manager, new Vector3(100, 0, -2));
        Check((bool)Property(manager, "HasRoadAnchor"), "cursor on the road surface snaps to it");
        Check(Near((Vector3)Property(manager, "PlacementCenter"), new Vector3(100, 0, -(6.05f + depth * 0.5f))),
            "front edge sits on the road edge on the cursor side");
        Check(SameAngle((float)Property(manager, "PlacementAngle"), 180), "building faces the road");
        Hover(manager, new Vector3(100, 0, 2));
        Check(Near((Vector3)Property(manager, "PlacementCenter"), new Vector3(100, 0, 6.05f + depth * 0.5f)) &&
            SameAngle((float)Property(manager, "PlacementAngle"), 0), "crossing the center line switches the roadside");
        Command(manager, "{\"variant\":99999,\"angle\":45}");
        Check((bool)Property(manager, "HasRoadAnchor") && SameAngle((float)Property(manager, "PlacementAngle"), 0),
            "manual rotation while snapped keeps the road orientation");
        Hover(manager, new Vector3(100, 0, 30));
        Check(!(bool)Property(manager, "HasRoadAnchor") && SameAngle((float)Property(manager, "PlacementAngle"), 45) &&
            Near((Vector3)Property(manager, "PlacementCenter"), new Vector3(100, 0, 30)), "leaving the road restores the remembered angle");
        Hover(manager, new Vector3(100, 0, 2));
        Set(manager, "directCommitted", true);
        Command(manager, "{\"variant\":99999,\"angle\":60}");
        Check(!(bool)Property(manager, "HasRoadAnchor") && SameAngle((float)Property(manager, "PlacementAngle"), 60),
            "rotating a fixed position releases the road anchor");
        Command(manager, "{\"variant\":99999,\"angle\":0}");
        Set(manager, "directCommitted", false);
        Set(manager, "placementPaths", null);
        UnityEngine.Object.DestroyImmediate(paths.gameObject);
    }

    static void CheckGuideCoordinates(Component manager)
    {
        var camera = new GameObject("GuideTestCamera").AddComponent<Camera>();
        camera.tag = "MainCamera";
        camera.transform.position = new Vector3(30, 80, -60);
        camera.transform.LookAt(new Vector3(30, 0, 20));
        var menu = manager.GetComponent(source.GetType("BuildingEditControlMenu"));
        ((Behaviour)menu).enabled = false;
        Set(manager, "directPreviewVisible", true);
        Set(manager, "directCenter", new Vector3(30, 0, 20));
        Set(manager, "directWidth", 24f);
        Set(manager, "directDepth", 18f);
        manager.transform.SetPositionAndRotation(new Vector3(120, 250, -90), Quaternion.Euler(20, 45, 10));
        manager.transform.localScale = new Vector3(2, .7f, 1.3f);
        Call(menu, "LateUpdate");
        var overlay = (Component)Get(menu, "overlay");
        var vertices = overlay.GetComponent<MeshFilter>().sharedMesh.vertices;
        Check(vertices.Length > 0, "placement guide generates geometry");
        bool worldCoordinatesMatch = true;
        foreach (var vertex in vertices)
            worldCoordinatesMatch &= Vector3.Distance(overlay.transform.TransformPoint(vertex), vertex) < .001f;
        Check(worldCoordinatesMatch, "guide world vertices do not receive editor translation, rotation or scale");

        manager.transform.SetPositionAndRotation(new Vector3(-300, 500, 100), Quaternion.Euler(40, 100, -15));
        manager.transform.localScale = new Vector3(.5f, 3, 2);
        Call(menu, "LateUpdate");
        var movedVertices = overlay.GetComponent<MeshFilter>().sharedMesh.vertices;
        bool stable = movedVertices.Length == vertices.Length;
        for (int i = 0; stable && i < vertices.Length; i++)
            stable &= Vector3.Distance(overlay.transform.TransformPoint(movedVertices[i]), vertices[i]) < .001f;
        Check(stable, "moving editor leaves guide at the placement position");
        Call(menu, "OnDisable");
        Check(!overlay.gameObject.activeSelf, "disabled controls hide standalone guide");
    }

    public static void Run()
    {
        if (!EditorApplication.isPlaying)
        {
            SessionState.SetBool("BuildingPlacementQA.Pending", true);
            EditorApplication.EnterPlaymode();
            return;
        }
        SessionState.SetBool("BuildingPlacementQA.Pending", false);
        string[] args = Environment.GetCommandLineArgs();
        string root = args[Array.IndexOf(args, "-sourceRoot") + 1];
        string report = root + "/Temp/BuildingPlacementQA/result.txt";
        try
        {
            AppDomain.CurrentDomain.AssemblyResolve += (o, e) => {
                foreach (string dir in new[] { "Temp/bin/Debug", "Library/ScriptAssemblies", "Assets/Plugins" })
                {
                    string path = Path.Combine(root, dir, new AssemblyName(e.Name).Name + ".dll");
                    if (File.Exists(path)) return Assembly.LoadFrom(path);
                }
                return null;
            };
            source = Assembly.LoadFrom(root + "/Temp/bin/Debug/Assembly-CSharp.dll");
            var input = Add("InputHandler");
            Call(input, "SetModePreset", 3);
            var system = Add("InputSystemManager");
            Set(system, "inputHandler", input);
            var master = Add("MasterDataStore");
            var agent = Activator.CreateInstance(source.GetType("MasterDataStore+AgentMasterItem"));
            Set(agent, "default_width", (float?)24f);
            Set(agent, "default_height", (float?)18f);
            Set(agent, "resizable", (bool?)true);
            Set(agent, "type", (int?)1);
            Set(agent, "min_floors", (int?)1);
            ((IDictionary)Get(master, "agentMasterById"))[99999] = agent;
            var street = Activator.CreateInstance(source.GetType("PathMasterItem"));
            Set(street, "type", source.GetType("Constants").GetField("PATH_STREET").GetValue(null));
            Set(street, "width", 12f);
            Set(street, "frontage_allowed", true);
            ((IDictionary)Get(master, "pathMasterById"))[88888] = street;
            Set(master, "backendInitialized", true);
            var manager = Add("BuildingPlanManager");
            Call(manager, "SetBuildingVariant", 99999);
            Call(manager, "SetNewBuildingMode");
            Call(manager, "SetBuildingMode", true);
            Check((float)Property(manager, "PlacementWidth") == 24 && (float)Property(manager, "PlacementDepth") == 18,
                "master dimensions initialize before a placement is picked");
            Check(Property(manager, "PlacementMode").ToString() == "Parcel", "starts with explicit parcel selection");
            Mode(manager, "Free");
            Check((bool)Property(manager, "IsDirectPlacement"), "free mode activates direct placement");
            int parcelType = (int)source.GetType("InputObjectType").GetField("PARCEL").GetValue(null);
            Check((int)Call(input, "GetMode", parcelType) == 0, "direct placement passes through parcel colliders");
            Command(manager, "{\"variant\":99999,\"width\":31}");
            Check((float)Property(manager, "PlacementWidth") == 31 && (float)Property(manager, "PlacementDepth") == 18,
                "partial width command preserves depth");
            Command(manager, "{\"variant\":99998,\"depth\":55}");
            Check((float)Property(manager, "PlacementDepth") == 18, "old variant command is ignored");
            CheckFreeRoadSnap(manager);
            Mode(manager, "Roadside");
            Set(manager, "directCommitted", true);
            Set(manager, "roadAnchorActive", true);
            Set(manager, "roadFront", new Vector3(30, 0, 6));
            Set(manager, "roadOutward", Vector3.forward);
            Set(manager, "directCenter", new Vector3(30, 0, 15));
            Command(manager, "{\"variant\":99999,\"depth\":28,\"angle\":45}");
            Check(((Vector3)Property(manager, "PlacementCenter") - new Vector3(30, 0, 20)).sqrMagnitude < .001f,
                "panel resizing retains roadside front anchor");
            Check((float)Property(manager, "PlacementAngle") == 0, "roadside ignores manual rotation");
            int revision = (int)Get(manager, "placementRevision");
            Call(manager, "OnUpdateShapeFromIpc", null, 999, new float[] { 888, 888 }, 0f, revision - 1, null);
            Check((int)Get(manager, "currentFloors") == 1, "old preview is rejected before mutating state");
            Mode(manager, "Free");
            Check((bool)Get(manager, "directCommitted") && !(bool)Property(manager, "HasRoadAnchor"),
                "mode switch keeps fixed position but removes road constraint");
            Call(manager, "ResetPlacementSelection", true);
            Check(!(bool)Get(manager, "directCommitted") && (float)Property(manager, "PlacementDepth") == 28,
                "reposition preserves dimensions");
            Command(manager, "{\"variant\":99999,\"width\":1000,\"depth\":-4}");
            Check((float)Property(manager, "PlacementWidth") == 500 && (float)Property(manager, "PlacementDepth") == 1,
                "dimension limits match panel");
            Set(agent, "resizable", (bool?)false);
            Command(manager, "{\"variant\":99999,\"width\":20}");
            Check((float)Property(manager, "PlacementWidth") == 500, "fixed model ignores resize commands");
            CheckGuideCoordinates(manager);
            Mode(manager, "Parcel");
            Check((int)Call(input, "GetMode", parcelType) == 3, "parcel mode restores parcel selection");
            manager.GetType().GetProperty("DirectAllowed").SetValue(manager, false);
            Mode(manager, "Free");
            Check(Property(manager, "PlacementMode").ToString() == "Parcel", "copy placement cannot leave parcel mode");
            CheckCityHallOwnership(manager, (IDictionary)Get(master, "agentMasterById"));
            CheckTemporaryParcelHidden(manager, (IDictionary)Get(master, "agentMasterById"));
            CheckScenarioRemovalConfirmation();
            Call(manager, "SetBuildingMode", false);
            Check(!(bool)Property(manager, "PlacementActive"), "ending construction disables placement controls");
            File.WriteAllText(report, $"PASS: {checks} Unity building placement state checks");
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            File.WriteAllText(report, e.ToString());
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
    }
}
