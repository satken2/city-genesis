using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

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

    private static void CheckWindowFire(Assembly source, Func<string, int> bit)
    {
        var host = new GameObject("WindowFireQA");
        var manager = host.AddComponent(source.GetType("FireEffectManager"));
        var alerts = manager.GetType().GetMethod("ApplyAlerts");
        var alertType = source.GetType("AlertItem");
        var item = Item(alertType, "id", 42, "center_point", new List<float> { 0, 0 },
            "alert", bit("ALERT_AGENT_ON_FIRE"), "status", bit("STATUS_ACTIVE"));
        var building = Item(source.GetType("GeneratedModels.BuildingSummary"), "agent_id", 42,
            "bd_type", bit("BUILDING_OFFICE"), "status", bit("STATUS_ACTIVE"));
        var glass = new Material(Shader.Find("Custom/FireParticle")) { name = "BD_WINDOW" };
        var mesh = new Mesh();
        mesh.vertices = new Vector3[] {
            new(0,1,2), new(2,1,2), new(2,3,2), new(0,3,2),
            new(3,1,2), new(5,1,2), new(5,3,2), new(3,3,2),
            new(0,0,6), new(8,0,6), new(8,8,6), new(0,8,6),
            new(0,9,0), new(2,9,0), new(1,9,1),
            new(0,1,1.985f), new(2,1,1.985f), new(2,3,1.985f), new(0,3,1.985f)
        };
        mesh.triangles = new[] { 15,17,16, 15,18,17, 0,1,2, 0,2,3, 4,5,6, 4,6,7, 8,9,10, 8,10,11, 12,13,14 };
        var result = Activator.CreateInstance(source.GetType("BuildingMeshResult"), new object[] { mesh, new[] { glass }, null });
        var prepare = source.GetType("BuildingWindowLights").GetMethod("Prepare");
        Mesh Prepare(bool far) => (Mesh)prepare.Invoke(null, new object[] { result, building, far });
        Check(Prepare(false) == null, "通常時は窓の炎のメッシュを持たない");
        alerts.Invoke(manager, new object[] { List(alertType, item) });
        Check(Prepare(true) == null, "遠景では窓の炎を省略");
        Mesh fire = Prepare(false);
        Check(fire != null && fire.vertexCount == 10 * 8, "単窓2枚と4列2階の全窓に炎。ガラスの裏面・対角線の重複と天窓を除外");
        var expected = new HashSet<Vector3Int> { new(1,2,2), new(4,2,2) };
        for (int x = 1; x < 8; x += 2)
        for (int y = 2; y < 8; y += 4) expected.Add(new Vector3Int(x, y, 6));
        var vertices = fire.vertices;
        for (int i = 0; i < vertices.Length; i += 8)
        {
            var p = vertices[i];
            Check(fire.normals[i].z > .99f && p.z > Mathf.Round(p.z), "窓の外向きに発生");
            Check(expected.Remove(new Vector3Int(Mathf.RoundToInt(p.x), Mathf.CeilToInt(p.y), Mathf.RoundToInt(p.z))), "各窓に一組だけ配置");
        }
        var owner = new GameObject("FireBuilding");
        var identity = owner.AddComponent(source.GetType("RenderCacheIdentity"));
        identity.GetType().GetField("windowFlames", Flags).SetValue(identity, fire);
        var effects = (IDictionary)manager.GetType().GetField("_effects", Flags).GetValue(manager);
        object effect = effects[42];
        var kind = effect.GetType().GetField("Kind").GetValue(effect);
        void Sync(GameObject model) => manager.GetType().GetMethod("SyncPlacement", Flags).Invoke(manager, new[] { effect, kind, model });
        GameObject Root() => (GameObject)effect.GetType().GetField("Root").GetValue(effect);
        Sync(owner);
        var root = Root();
        Check(root.GetComponentInChildren<MeshFilter>().sharedMesh == fire, "詳細化後は全窓を一棟のメッシュで描く");
        Check(root.GetComponentInChildren<MeshRenderer>().sharedMaterial.IsKeywordEnabled("WINDOW_FLAMES"), "窓用の炎を選択");
        foreach (string name in new[] { "Embers", "LocalSmoke" })
        {
            var ps = root.transform.Find(name).GetComponent<ParticleSystem>();
            Check(ps.shape.mesh == fire, "窓の頂点から放出 " + name);
            ps.Simulate(2, true, true, false);
            Check(ps.particleCount > 0, "窓から発生 " + name);
            var buffer = new ParticleSystem.Particle[ps.main.maxParticles];
            int count = ps.GetParticles(buffer);
            int outside = 0;
            for (int i = 0; i < count; i++) if (buffer[i].position.z > 1.5f) outside++;
            Check(outside > count / 2, "窓の外へ進む " + name);
        }
        Sync(owner);
        Check(Root() == root, "同じ形状では煙柱を維持");
        Sync(null);
        Check(Root().transform.Find("Flames") != null && !root.activeSelf, "退避では屋根の炎だけに切り替える");
        alertType.GetField("status").SetValue(item, bit("STATUS_COLLAPSED"));
        alerts.Invoke(manager, new object[] { List(alertType, item) });
        Check(Prepare(false) == null && Root().GetComponentsInChildren<ParticleSystem>().Length == 1, "倒壊後は白煙だけ");
        alerts.Invoke(manager, new object[] { List(alertType) });
        Check(effects.Count == 0, "消火時に炎を除去");
        UnityEngine.Object.DestroyImmediate(owner);
        UnityEngine.Object.DestroyImmediate(host);
        UnityEngine.Object.DestroyImmediate(mesh);
        UnityEngine.Object.DestroyImmediate(glass);
    }

    private static void CheckClustering(Assembly source, object manager, Type managerType, Type responseType, Type itemType, Type warningType, Func<string, int> bit)
    {
        var camGO = new GameObject("AlertClusterCameraQA") { tag = "MainCamera" };
        var cam = camGO.AddComponent<Camera>();
        cam.fieldOfView = 60f;
        cam.nearClipPlane = 0.3f;
        cam.farClipPlane = 5000f;

        var apply = managerType.GetMethod("ApplyAlerts", Flags);
        var lateUpdate = managerType.GetMethod("LateUpdate", Flags);
        var entries = (IDictionary)managerType.GetField("_entries", Flags).GetValue(manager);
        var badgePool = (IList)managerType.GetField("_badgePool", Flags).GetValue(manager);
        var activeClusters = (IList)managerType.GetField("_activeClusters", Flags).GetValue(manager);
        var screenDirtyField = managerType.GetField("_screenDirty", Flags);
        var alertIconSizeField = managerType.GetField("alertIconSize", Flags);
        var alertIconSpacingField = managerType.GetField("alertIconHorizontalSpacing", Flags);
        var useBobbingField = managerType.GetField("useBobbing", Flags);
        float origSize = (float)alertIconSizeField.GetValue(manager);
        float origSpacing = (float)alertIconSpacingField.GetValue(manager);
        bool origBobbing = (bool)useBobbingField.GetValue(manager);
        alertIconSizeField.SetValue(manager, 65f);
        alertIconSpacingField.SetValue(manager, 75f);
        useBobbingField.SetValue(manager, false);

        int sanitationBit = bit("ALERT_DISPLAY_SANITATION_WARNING");
        int crimeBit = bit("ALERT_AGENT_CRIME");
        int statusActive = bit("STATUS_ACTIVE");
        int statusCollapsed = bit("STATUS_COLLAPSED");

        void PlaceCamera(float height)
        {
            camGO.transform.position = new Vector3(0f, height, 0f);
            camGO.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            screenDirtyField.SetValue(manager, true);
            lateUpdate.Invoke(manager, null);
        }

        List<RectTransform> ActiveIcons()
        {
            var result = new List<RectTransform>();
            foreach (DictionaryEntry de in entries)
            {
                var icons = (IList)de.Value.GetType().GetField("icons").GetValue(de.Value);
                foreach (RectTransform rt in icons)
                {
                    if (rt != null && rt.gameObject.activeSelf) result.Add(rt);
                }
            }
            return result;
        }

        List<(RectTransform rect, string label)> ActiveBadges()
        {
            var result = new List<(RectTransform, string)>();
            foreach (object badge in badgePool)
            {
                var root = (GameObject)badge.GetType().GetField("root").GetValue(badge);
                if (root == null || !root.activeSelf) continue;
                var rect = (RectTransform)badge.GetType().GetField("rect").GetValue(badge);
                var text = (Text)badge.GetType().GetField("text").GetValue(badge);
                result.Add((rect, text.text));
            }
            return result;
        }

        // 1. Close camera shows each building/parcel separately with no badge; far camera merges nearby same-kind icons.
        var threeWarnings = List(warningType,
            Item(warningType, "entity_type", "parcel", "id", 10, "center_point", new List<float> { -10f, 0f }, "warning", sanitationBit),
            Item(warningType, "entity_type", "parcel", "id", 11, "center_point", new List<float> { 0f, 0f }, "warning", sanitationBit),
            Item(warningType, "entity_type", "parcel", "id", 12, "center_point", new List<float> { 10f, 0f }, "warning", sanitationBit));
        apply.Invoke(manager, new[] { Item(responseType, "agents", List(itemType), "paths", List(itemType), "warnings", threeWarnings) });

        PlaceCamera(25f);
        Check(ActiveIcons().Count == 3 && ActiveBadges().Count == 0, "近距離では同種アラートも個別表示され件数バッジは出ない");

        PlaceCamera(800f);
        var farIcons = ActiveIcons();
        var farBadges = ActiveBadges();
        Check(farIcons.Count == 1, "カメラを引くと重なる同種アラートが1つに統合される");
        Check(farBadges.Count == 1 && farBadges[0].label == "3", "統合アイコンに件数バッジ(3)が表示される");
        Vector3 expectedCenter = cam.WorldToScreenPoint(new Vector3(0f, 3f, 0f));
        Check(Vector2.Distance(farIcons[0].anchoredPosition, new Vector2(expectedCenter.x, expectedCenter.y)) < 1f, "統合アイコンはメンバの重心に表示される");
        Check(farBadges[0].rect.anchoredPosition.x > farIcons[0].anchoredPosition.x
            && farBadges[0].rect.anchoredPosition.y < farIcons[0].anchoredPosition.y, "件数バッジは代表アイコンの右下に配置される");

        // 2. Different alert kinds at the same spot stay separate; multi-bit entities keep their kinds fanned out when merged.
        var twoAgents = List(itemType,
            Item(itemType, "id", 101, "center_point", new List<float> { -5f, 0f }, "status", statusCollapsed, "alert", crimeBit),
            Item(itemType, "id", 102, "center_point", new List<float> { 5f, 0f }, "status", statusCollapsed, "alert", crimeBit));
        var twoSanitation = List(warningType,
            Item(warningType, "entity_type", "parcel", "id", 201, "center_point", new List<float> { -5f, 0f }, "warning", sanitationBit),
            Item(warningType, "entity_type", "parcel", "id", 202, "center_point", new List<float> { 5f, 0f }, "warning", sanitationBit));
        apply.Invoke(manager, new[] { Item(responseType, "agents", twoAgents, "paths", List(itemType), "warnings", twoSanitation) });
        PlaceCamera(800f);
        var mixedIcons = ActiveIcons();
        var mixedBadges = ActiveBadges();
        Check(mixedIcons.Count == 3 && mixedBadges.Count == 3, "異なる種類(廃墟・犯罪・衛生)は統合されず種類ごとに表示される");
        foreach (var b in mixedBadges) Check(b.label == "2", "各種類の件数バッジがそれぞれ2件になる");
        RectTransform ruinRep = null, crimeRep = null;
        foreach (var rt in mixedIcons)
        {
            if (rt.name.Contains("_collapsed")) ruinRep = rt;
            else if (rt.name.Contains("_bit" + crimeBit)) crimeRep = rt;
        }
        Check(ruinRep != null && crimeRep != null && Mathf.Abs(ruinRep.anchoredPosition.x - crimeRep.anchoredPosition.x) > 10f,
            "同一建物に複数種あるアラートは統合後も横並びオフセットで重ならない");

        // 3. A wide dense strip splits into multiple non-overlapping local clusters without collapsing into one.
        var strip = List(warningType);
        const int stripCount = 37;
        for (int i = 0; i < stripCount; i++)
        {
            float x = -360f + i * 20f;
            strip.Add(Item(warningType, "entity_type", "parcel", "id", 300 + i, "center_point", new List<float> { x, 0f }, "warning", sanitationBit));
        }
        apply.Invoke(manager, new[] { Item(responseType, "agents", List(itemType), "paths", List(itemType), "warnings", strip) });
        PlaceCamera(800f);
        var stripIcons = ActiveIcons();
        var stripBadges = ActiveBadges();
        Check(stripIcons.Count >= 2 && stripIcons.Count < stripCount, "広範囲の密集アラートは重ならない間隔で複数クラスタに分割される");
        int totalRepresented = 0;
        foreach (object c in activeClusters)
        {
            var badgeObj = c.GetType().GetField("badge").GetValue(c);
            if (badgeObj == null) totalRepresented += 1;
            else totalRepresented += (int)badgeObj.GetType().GetField("lastCount").GetValue(badgeObj);
        }
        Check(totalRepresented == stripCount, "分割されたクラスタの件数合計が元のアラート数と一致する");
        Check(stripBadges.Count >= 1, "複数件を含むクラスタに件数バッジが表示される");

        // 4. Clearing all alerts hides badges immediately.
        apply.Invoke(manager, new[] { Item(responseType, "agents", List(itemType), "paths", List(itemType), "warnings", List(warningType)) });
        Check(ActiveBadges().Count == 0, "アラート全解消で件数バッジも消える");

        // Restore manager settings and destroy QA camera.
        alertIconSizeField.SetValue(manager, origSize);
        alertIconSpacingField.SetValue(manager, origSpacing);
        useBobbingField.SetValue(manager, origBobbing);
        UnityEngine.Object.DestroyImmediate(camGO);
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
            int pausedBit = bit("ALERT_AGENT_PAUSED");
            int resourceShortageBit = bit("ALERT_AGENT_RESOURCE_SHORTAGE");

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
                ["agentPausedIcon"] = "paused",
                ["agentResourceShortageIcon"] = "resource-shortage",
                ["agentCollapsedStatusIcon"] = "rubble",
            };
            string scene = File.ReadAllText(Path.Combine(root, "Assets/Scenes/GameScene.unity"));
            foreach (var icon in icons)
            {
                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Images/" + icon.Value + ".png");
                Check(sprite != null, "アイコンのインポート: " + icon.Value);
                factoryType.GetField(icon.Key, Flags).SetValue(factory, sprite);
                if (icon.Key.EndsWith("WarningIcon", StringComparison.Ordinal) || icon.Key == "agentRoadFarIcon" || icon.Key == "agentPausedIcon" || icon.Key == "agentResourceShortageIcon")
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
            Check((full & pausedBit) == pausedBit, "停止中の公共施設のアラートは既定で表示");
            Check((full & resourceShortageBit) == resourceShortageBit, "天然資源不足の施設アラートは既定で表示");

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
            Check(Mathf.Approximately(world("agent:1").y, 10f), "建物の警告は地上10m");
            Check(Mathf.Approximately(world("parcel:1").y, 3f), "衛生警告は区画の高さ設定を維持");
            var vmoType = source.GetType("VisualModeObject");
            var plan = vmoType.GetMethod("BuildingPlanMaterial", BindingFlags.NonPublic | BindingFlags.Static);
            var planByType = vmoType.GetMethod("PlanMaterial", BindingFlags.NonPublic | BindingFlags.Static);
            var objTypes = source.GetType("InputObjectType");
            int objType(string name) => (int)objTypes.GetField(name).GetRawConstantValue();
            Material PlanMat(string status, bool suburb = false) => (Material)plan.Invoke(null, new object[] { bit(status), suburb });
            Material scheduledMat = PlanMat("STATUS_SCHEDULED_CONSTRUCTION");
            Material deferredMat = PlanMat("STATUS_PENDING");
            Material suburbMat = PlanMat("STATUS_SCHEDULED_CONSTRUCTION", true);
            Material suburbPathMat = (Material)planByType.Invoke(null, new object[] { objType("PATH"), bit("STATUS_SCHEDULED_CONSTRUCTION"), true });
            Color scheduled = scheduledMat.GetColor("_BaseColor"), deferred = deferredMat.GetColor("_BaseColor"), suburb = suburbMat.GetColor("_BaseColor");
            Check(scheduled.b > scheduled.r && scheduled.a > 0 && scheduled.a < 1, "着工予定は青の半透明");
            Check(deferred.r > deferred.b && deferred.a > 0 && deferred.a < scheduled.a, "着工保留は青より薄い赤の半透明");
            Check(suburb.r > 0.85f && Mathf.Approximately(suburb.r, suburb.g) && Mathf.Approximately(suburb.g, suburb.b)
                && suburb.a > 0 && suburb.a < 1, "未編入の郊外住宅地は白の半透明");
            Check(ReferenceEquals(suburbPathMat, suburbMat), "郊外住宅地の道路も建物と同じ白の半透明");
            var probeGO = new GameObject("PlanVisualProbeQA");
            var probeRenderer = probeGO.AddComponent<MeshRenderer>();
            var originalMat = new Material(scheduledMat);
            probeRenderer.sharedMaterial = originalMat;
            var probeVmo = probeGO.AddComponent(vmoType);
            vmoType.GetField("objectType").SetValue(probeVmo, objType("PATH"));
            vmoType.GetField("isSuburbMember").SetValue(probeVmo, true);
            vmoType.GetMethod("InitializeMaterials").Invoke(probeVmo, null);
            vmoType.GetMethod("SetStatus").Invoke(probeVmo, new object[] { bit("STATUS_SCHEDULED_CONSTRUCTION") });
            Check(ReferenceEquals(probeRenderer.sharedMaterial, suburbMat), "郊外住宅地の道路VisualModeObjectは白の半透明マテリアルを適用");
            vmoType.GetField("objectType").SetValue(probeVmo, objType("BUILDING"));
            vmoType.GetField("isSuburbMember").SetValue(probeVmo, false);
            vmoType.GetMethod("SetStatus").Invoke(probeVmo, new object[] { bit("STATUS_PENDING") });
            Check(ReferenceEquals(probeRenderer.sharedMaterial, deferredMat), "着工保留の建物VisualModeObjectは赤の半透明マテリアルを適用");
            UnityEngine.Object.DestroyImmediate(probeGO);
            UnityEngine.Object.DestroyImmediate(originalMat);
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
            applyResponse(Item(responseType, "agents", List(itemType, Item(itemType, "id", 3, "center_point", new List<float> { 90, 100 }, "status", bit("STATUS_PAUSED"), "alert", pausedBit)), "paths", List(itemType), "warnings", List(warningType)));
            Check(entries.Count == 1 && iconList("agent:3").Count == 1, "停止中の公共施設のアラートアイコンを表示");
            setMask(full & ~pausedBit);
            applyResponse(Item(responseType, "agents", List(itemType, Item(itemType, "id", 3, "center_point", new List<float> { 90, 100 }, "status", bit("STATUS_PAUSED"), "alert", pausedBit)), "paths", List(itemType), "warnings", List(warningType)));
            Check(entries.Count == 0, "停止中の公共施設の表示フィルター");
            setMask(full);
            applyResponse(Item(responseType, "agents", List(itemType, Item(itemType, "id", 4, "center_point", new List<float> { 110, 120 }, "status", bit("STATUS_ACTIVE"), "alert", resourceShortageBit)), "paths", List(itemType), "warnings", List(warningType)));
            Check(entries.Count == 1 && iconList("agent:4").Count == 1, "天然資源不足の施設アラートアイコンを表示");
            setMask(full & ~resourceShortageBit);
            applyResponse(Item(responseType, "agents", List(itemType, Item(itemType, "id", 4, "center_point", new List<float> { 110, 120 }, "status", bit("STATUS_ACTIVE"), "alert", resourceShortageBit)), "paths", List(itemType), "warnings", List(warningType)));
            Check(entries.Count == 0, "天然資源不足の施設表示フィルター");
            setMask(full);
            applyResponse(Item(responseType, "agents", List(itemType), "paths", List(itemType), "warnings", List(warningType)));
            Check(entries.Count == 0, "警告の解消でバブルを削除");
            CheckClustering(source, manager, managerType, responseType, itemType, warningType, bit);
            TrafficAccidentsQA.Run(source, Check);
            CheckWindowFire(source, bit);
            UnityEngine.Object.DestroyImmediate(managerGO);
            UnityEngine.Object.DestroyImmediate(factoryGO);
            File.WriteAllText("result.txt", "PASS: alerts, clustering, traffic accidents, placement, window fire, smoke, filters, lifecycle (" + checks + " checks)");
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
