using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

public static class AlertsQA
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static int checks;

    private static void Check(bool result, string message)
    {
        checks++;
        if (!result) throw new Exception(message);
    }

    private static object Item(Type type, params object[] fields)
    {
        object value = Activator.CreateInstance(type);
        for (int i = 0; i < fields.Length; i += 2)
            type.GetField((string)fields[i]).SetValue(value, fields[i + 1]);
        return value;
    }

    private static IList List(Type type, params object[] items)
    {
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type));
        foreach (object value in items) list.Add(value);
        return list;
    }

    public static void Run()
    {
        if (!Application.isPlaying)
        {
            // Switch the isolated project to Play mode to verify normal disposal.
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.isPlaying = true;
            return;
        }
        try
        {
            var args = Environment.GetCommandLineArgs();
            string root = args[Array.IndexOf(args, "-sourceRoot") + 1];
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
            {
                string path = Path.Combine(root, "Library/ScriptAssemblies", new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(path) ? Assembly.LoadFrom(path) : null;
            };
            var source = Assembly.LoadFrom(Path.GetFullPath("Runtime/Assembly-CSharp.dll"));
            var constants = source.GetType("Constants", true);
            Func<string, int> bit = name => (int)constants.GetField(name).GetRawConstantValue();
            int resourceBit = bit("ALERT_DISPLAY_RESOURCE_WARNING");
            int facilityBit = bit("ALERT_DISPLAY_FACILITY_WARNING");
            int sanitationBit = bit("ALERT_DISPLAY_SANITATION_WARNING");
            int infraBit = bit("ALERT_DISPLAY_INFRA_WARNING");
            int ruinBit = bit("ALERT_DISPLAY_RUIN");
            int crimeBit = bit("ALERT_AGENT_CRIME");
            int roadFarBit = bit("ALERT_AGENT_ROAD_FAR");

            var factoryType = source.GetType("AlertIconFactory", true);
            var factoryGO = new GameObject("AlertIconFactoryQA");
            factoryGO.SetActive(false);
            var factory = factoryGO.AddComponent(factoryType);
            var icons = new Dictionary<string, string>
            {
                ["resourceWarningIcon"] = "sand-clock",
                ["facilityWarningIcon"] = "facility-inoperative",
                ["sanitationWarningIcon"] = "sanitation",
                ["infraWarningIcon"] = "electricity",
                ["agentCrimeIcon"] = "bribery",
                ["agentRoadFarIcon"] = "road-far",
                ["agentCollapsedStatusIcon"] = "rubble",
            };
            string scene = File.ReadAllText(Path.Combine(root, "Assets/Scenes/GameScene.unity"));
            foreach (var icon in icons)
            {
                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Images/" + icon.Value + ".png");
                Check(sprite != null, "アイコンのインポート: " + icon.Value);
                factoryType.GetField(icon.Key, Flags).SetValue(factory, sprite);
                if (icon.Key.EndsWith("WarningIcon", StringComparison.Ordinal) || icon.Key == "agentRoadFarIcon")
                {
                    string guid = AssetDatabase.AssetPathToGUID("Assets/Images/" + icon.Value + ".png");
                    Check(scene.Contains(icon.Key + ": {fileID: 21300000, guid: " + guid), "本編シーンのアイコン参照: " + icon.Key);
                }
            }
            factoryGO.SetActive(true);
            var managerType = source.GetType("AlertManager", true);
            var managerGO = new GameObject("AlertManagerQA");
            var manager = managerGO.AddComponent(managerType);
            managerType.GetMethod("Awake", Flags).Invoke(manager, null);
            var responseType = source.GetType("AlertsResponse", true);
            var warningType = source.GetType("SpatialWarningItem", true);
            var itemType = source.GetType("AlertItem", true);
            object resource = Item(warningType, "entity_type", "resource", "id", 1, "center_point", new List<float> { 10, 20 }, "warning", resourceBit);
            object parcel = Item(warningType, "entity_type", "parcel", "id", 1, "center_point", new List<float> { 30, 40 }, "warning", sanitationBit);
            object building = Item(warningType, "entity_type", "agent", "id", 1, "center_point", new List<float> { 50, 60 }, "warning", facilityBit | infraBit);
            object agent = Item(itemType, "id", 1, "center_point", new List<float> { 50, 60 }, "status", bit("STATUS_COLLAPSED"), "alert", crimeBit);
            object response = Item(responseType, "agents", List(itemType, agent), "paths", List(itemType), "warnings", List(warningType, resource, parcel, building));
            var apply = managerType.GetMethod("ApplyAlerts", Flags);
            Action<object> applyResponse = value => apply.Invoke(manager, new[] { value });
            var entries = (IDictionary)managerType.GetField("_entries", Flags).GetValue(manager);
            Func<string, IList> iconList = key => (IList)entries[key].GetType().GetField("icons").GetValue(entries[key]);
            Func<string, Vector3> world = key => (Vector3)entries[key].GetType().GetField("world").GetValue(entries[key]);
            Action<int> setMask = mask => managerType.GetField("_filterMask", Flags).SetValue(manager, mask);
            int full = (int)managerType.GetField("DefaultFilterMask").GetValue(null);
            Check((full & (resourceBit | facilityBit | sanitationBit | infraBit)) == (resourceBit | facilityBit | sanitationBit | infraBit), "新しい4種類は既定で表示");
            Check((full & roadFarBit) == roadFarBit, "道路から離れている建物のアラートは既定で表示");

            var viewType = source.GetType("IpcViewCoordinator", true);
            var viewGO = new GameObject("ViewCoordinatorQA");
            var view = viewGO.AddComponent(viewType);
            var viewChange = viewType.GetMethod("HandleViewChange", Flags);
            var syncView = viewType.GetMethod("SyncFromState");
            var applyView = viewType.GetMethod("ApplyAllLayerModes");
            var filterField = managerType.GetField("_filterMask", Flags);
            viewChange.Invoke(view, new object[] { "alert", "visible", "0", null });
            syncView.Invoke(view, new object[] { "STATE_EDIT_PARCEL", null });
            viewChange.Invoke(view, new object[] { "alert", "visible", resourceBit.ToString(), null });
            syncView.Invoke(view, new object[] { "STATE_NORMAL", null });
            applyView.Invoke(view, null);
            Check((int)filterField.GetValue(manager) == 0, "編集から戻ると通常表示の絞り込みを描画へ戻す");
            var visibleProperty = managerType.GetProperty("IsVisible");
            viewChange.Invoke(view, new object[] { "alert", "hidden", resourceBit.ToString(), null });
            Check(!(bool)visibleProperty.GetValue(manager) && (int)filterField.GetValue(manager) == resourceBit, "非表示モードは絞り込みを保ったままアラートを隠す");
            viewType.GetMethod("HandleGameLoading", Flags).Invoke(view, null);
            Check((int)filterField.GetValue(manager) == full, "都市の読み込みでは既定の絞り込みを使う");
            Check((bool)visibleProperty.GetValue(manager), "都市の読み込みでアラートを再表示");
            UnityEngine.Object.DestroyImmediate(viewGO);

            applyResponse(response);
            Check(entries.Count == 3, "資源・区画・建物の同一IDは独立");
            Check(iconList("resource:1").Count == 1, "資源描画オブジェクトがなくても警告を表示");
            Check(iconList("parcel:1").Count == 1, "区画描画オブジェクトがなくても衛生警告を表示");
            Check(iconList("agent:1").Count == 4, "廃墟・既存アラート・公共施設警告・インフラ警告は同じ列で共存");
            object resourceIcon = iconList("resource:1")[0];
            warningType.GetField("center_point").SetValue(resource, new List<float> { 100, 200 });
            applyResponse(response);
            Check(ReferenceEquals(resourceIcon, iconList("resource:1")[0]), "位置変更ではアイコンを再生成しない");
            Check(world("resource:1").x == 100 && world("resource:1").z == 200, "資源の位置変更を反映");
            foreach (int hidden in new[] { resourceBit, facilityBit, sanitationBit, infraBit })
            {
                setMask(full & ~hidden);
                applyResponse(response);
                Check(entries.Contains("resource:1") == (hidden != resourceBit), "資源の表示フィルター");
                Check(entries.Contains("parcel:1") == (hidden != sanitationBit), "衛生の表示フィルター");
                Check(iconList("agent:1").Count == (hidden == facilityBit || hidden == infraBit ? 3 : 4), "施設の表示フィルターは既存アイコンを維持");
            }
            setMask(0);
            applyResponse(response);
            Check(entries.Count == 0, "マスク0ですべて非表示");
            setMask(full);
            applyResponse(response);
            managerType.GetProperty("IsVisible").SetValue(manager, false);
            Check(!((GameObject)managerType.GetField("_uiCanvasRoot", Flags).GetValue(manager)).activeSelf, "アラート全体の非表示");
            managerType.GetProperty("IsVisible").SetValue(manager, true);
            Check(((GameObject)managerType.GetField("_uiCanvasRoot", Flags).GetValue(manager)).activeSelf, "アラート全体の再表示");

            var interiorType = source.GetType("InteriorMode", true);
            var interior = interiorType.GetMethod("Ensure").Invoke(null, null);
            var interiorActive = interiorType.GetField("active", Flags);
            var alertLateUpdate = managerType.GetMethod("LateUpdate", Flags);
            var screenDirtyField = managerType.GetField("_screenDirty", Flags);
            Func<GameObject> alertCanvas = () => (GameObject)managerType.GetField("_uiCanvasRoot", Flags).GetValue(manager);
            interiorActive.SetValue(interior, true);
            alertLateUpdate.Invoke(manager, null);
            Check(!alertCanvas().activeSelf, "室内モード中はアラートアイコンを非表示");
            Check((bool)managerType.GetProperty("IsVisible").GetValue(manager), "室内モード中でも全体表示設定は維持");
            applyResponse(response);
            Check(!alertCanvas().activeSelf, "室内モード中の再適用でもアイコンを出さない");
            UnityEngine.Object.DestroyImmediate(alertCanvas());
            managerType.GetField("_uiCanvasRoot", Flags).SetValue(manager, null);
            applyResponse(response);
            Check(!alertCanvas().activeSelf, "室内モード中のCanvas新規生成でも非表示のまま");
            var syncCanvasVisibility = managerType.GetMethod("SyncIconCanvasVisibility", Flags);
            screenDirtyField.SetValue(manager, false);
            interiorActive.SetValue(interior, false);
            syncCanvasVisibility.Invoke(manager, null);
            Check(alertCanvas().activeSelf, "退室後はアラートアイコンを再表示");
            Check((bool)screenDirtyField.GetValue(manager), "退室後の再表示でスクリーン座標を再計算対象にする");
            alertLateUpdate.Invoke(manager, null);
            Check(alertCanvas().activeSelf, "退室後のLateUpdateでも表示を維持");
            managerType.GetProperty("IsVisible").SetValue(manager, false);
            interiorActive.SetValue(interior, true);
            alertLateUpdate.Invoke(manager, null);
            interiorActive.SetValue(interior, false);
            alertLateUpdate.Invoke(manager, null);
            Check(!alertCanvas().activeSelf, "全体非表示のまま入退室しても勝手に再表示しない");
            managerType.GetProperty("IsVisible").SetValue(manager, true);
            UnityEngine.Object.DestroyImmediate(((Component)interior).gameObject);
            object oldResponse = Item(responseType, "agents", List(itemType, agent), "paths", List(itemType));
            applyResponse(oldResponse);
            Check(entries.Count == 1 && iconList("agent:1").Count == 2, "warningsのない応答は既存アラートだけ表示");
            applyResponse(response);
            managerType.GetMethod("ClearAll").Invoke(manager, null);
            Check(entries.Count == 0 && managerType.GetField("_lastResponse", Flags).GetValue(manager) == null, "セッション消去でバブルと応答を破棄");
            applyResponse(response);
            applyResponse(Item(responseType, "agents", List(itemType, Item(itemType, "id", 2, "center_point", new List<float> { 70, 80 }, "status", 1, "alert", roadFarBit)), "paths", List(itemType), "warnings", List(warningType)));
            Check(entries.Count == 1 && iconList("agent:2").Count == 1, "道路から離れている建物のアラートアイコンを表示");
            setMask(full & ~roadFarBit);
            applyResponse(Item(responseType, "agents", List(itemType, Item(itemType, "id", 2, "center_point", new List<float> { 70, 80 }, "status", 1, "alert", roadFarBit)), "paths", List(itemType), "warnings", List(warningType)));
            Check(entries.Count == 0, "道路から離れている建物の表示フィルター");
            setMask(full);
            applyResponse(Item(responseType, "agents", List(itemType), "paths", List(itemType), "warnings", List(warningType)));
            Check(entries.Count == 0, "警告の解消でバブルを削除");
            TrafficAccidentsQA.Run(source, Check);
            UnityEngine.Object.DestroyImmediate(managerGO);
            UnityEngine.Object.DestroyImmediate(factoryGO);
            File.WriteAllText("result.txt", "PASS: alerts, traffic accidents, placement, smoke, filters, lifecycle (" + checks + " checks)");
            EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            File.WriteAllText("result.txt", "FAIL: " + error);
            Debug.LogException(error);
            EditorApplication.Exit(1);
        }
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode) return;
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        Run();
    }
}
