using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class StationsQA
{
    const BindingFlags Fields = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static Assembly runtime;
    static string output;
    static int checks;
    static Type T(string type) => runtime.GetType(type, true);
    static object Field(object obj, string name) => obj.GetType().GetField(name, Fields).GetValue(obj);
    static void Set(object obj, string name, object value) => obj.GetType().GetField(name, Fields).SetValue(obj, value);
    static object Call(object obj, string name, params object[] args) => obj.GetType().GetMethod(name, Fields).Invoke(obj, args);
    static void Check(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }

    static StationsQA()
    {
        if (SessionState.GetBool("StationsQA", false)) EditorApplication.delayCall += Start;
    }

    public static void Run()
    {
        GraphicsSettings.defaultRenderPipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
        QualitySettings.renderPipeline = GraphicsSettings.defaultRenderPipeline;
        if (PlayerSettings.colorSpace != ColorSpace.Linear) PlayerSettings.colorSpace = ColorSpace.Linear;
        ModelPrefabGenerator.SyncAll();
        EditorApplication.delayCall += () =>
        {
            SessionState.SetBool("StationsQA", true);
            EditorApplication.EnterPlaymode();
        };
    }

    static void Start()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.delayCall += Start; return; }
        SessionState.SetBool("StationsQA", false);
        output = Directory.GetParent(Application.dataPath).FullName;
        string root = Path.GetFullPath(output + "/../..");
        try
        {
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
            {
                foreach (var dir in new[] { "Temp/bin/Debug", "Library/ScriptAssemblies", "Assets/Plugins" })
                {
                    var file = Path.Combine(root, dir, new AssemblyName(e.Name).Name + ".dll");
                    if (File.Exists(file)) return Assembly.LoadFrom(file);
                }
                return null;
            };
            runtime = Assembly.LoadFrom(root + "/Temp/bin/Debug/Assembly-CSharp.dll");
            var models = (MonoBehaviour)new GameObject("Models").AddComponent(T("ModelManager"));
            models.StartCoroutine(Guard(Suite()));
        }
        catch (Exception ex) { Finish(ex); }
    }

    static IEnumerator Guard(IEnumerator suite)
    {
        while (true)
        {
            try { if (!suite.MoveNext()) break; }
            catch (Exception ex) { Finish(ex); yield break; }
            yield return suite.Current;
        }
        Finish(null);
    }

    static void Finish(Exception ex)
    {
        File.WriteAllText(output + "/result.txt", ex == null ? "PASS checks=" + checks : "FAIL " + ex);
        EditorApplication.Exit(ex == null ? 0 : 1);
    }

    static GameObject Build(object path, float w, float depth, float shift, float turn = 0, string lod = "Normal")
    {
        var group = new GameObject("Station");
        var context = T("PathDrawContext");
        context.GetMethod("Begin").Invoke(null, new object[] {Enum.Parse(T("DrawLod"), lod), 0d, 1d});
        try
        {
            context.GetMethod("SetPath").Invoke(null, new[] {path, false});
            var rect = Activator.CreateInstance(T("StationHousePath+StationHouseFootprint"));
            var outward = Quaternion.Euler(0, turn, 0) * Vector3.forward;
            var dir = new Vector2(outward.x, outward.z);
            Set(rect, "width", w);
            Set(rect, "depth", depth);
            Set(rect, "rotationDeg", turn);
            Set(rect, "direction", dir);
            Set(rect, "center", dir * (.5f * depth) + new Vector2(dir.y, -dir.x) * shift);
            T("StationHousePath").GetMethod("CreateHouseObject", Fields).Invoke(null, new[] {group.transform, path, rect});
        }
        finally { context.GetMethod("End").Invoke(null, null); }
        return group;
    }

    // 路線の停留所を二つ同じ駅に所属させる。ホームのノードを描画範囲に入れず地上の人だけを検査する。
    static (Component manager, Component paths, IList stops) Transit()
    {
        var master = new GameObject("Master").AddComponent(T("MasterDataStore"));
        var general = Activator.CreateInstance(T("MasterDataStore+GeneralParamsItem"));
        Set(general,"PEDESTRIAN_SPEED",4.5f);
        Set(general,"PATH_ACTIVE_HOURS",15f);
        Set(master,"backendGeneralParams",general);
        var vehicles = (Behaviour)new GameObject("Transit").AddComponent(T("TransitVehicleManager"));
        vehicles.enabled = false;
        var store = T("TransitDataStore").GetMethod("Ensure").Invoke(null,null);
        var summary = Activator.CreateInstance(T("GeneratedModels.TransitLineSummary"));
        Set(summary,"line_agent_id",12);
        Set(summary,"length_per_vehicle",18f);
        var stops = (IList)Activator.CreateInstance(summary.GetType().GetField("stop_points").FieldType);
        for (int i=0; i<2; i++)
        {
            var stop = Activator.CreateInstance(T("GeneratedModels.TransitStopPoint"));
            Set(stop,"station_path_id",78);
            Set(stop,"fraction",.5f);
            Set(stop,"node_id",100+i);
            stops.Add(stop);
        }
        Set(summary,"stop_points",stops);
        ((IList)Field(store,"Lines")).Add(summary);
        var line = Activator.CreateInstance(T("TransitVehicleManager+Line"));
        Set(line,"data",summary);
        ((IDictionary)Field(vehicles,"lineById"))[12] = line;
        var hosts = new GameObject("Test paths");
        hosts.SetActive(false);
        var manager = hosts.AddComponent(T("PedestrianManager"));
        var paths = hosts.AddComponent(T("PathManager"));
        Set(manager,"pathManager",paths);
        var platform = Activator.CreateInstance(T("GeneratedModels.PathSummary"));
        Set(platform,"path_id",78);
        Set(platform,"status",1);
        Set(platform,"house_path_id",77);
        ((IDictionary)Field(paths,"pathDataCache"))[78] = platform;
        ((IDictionary)Field(paths,"pathIdsByCell"))[Vector2Int.zero] = new HashSet<int>{77,79};
        Check((bool)Call(manager,"EnsureFigures"),"Pedestrian models");
        Check(((IList)Field(Field(manager,"figures"),"models")).Count >= 6,"Pedestrian FBX unavailable");
        return (manager, paths, stops);
    }

    static void CheckStreet(Component manager, Component paths, int id, float depth, Action<float> scan)
    {
        bool side = id is 2002 or 2003;
        Vector3 center = side ? new Vector3(21,0,0) : new Vector3(0,0,depth+4);
        Vector3 extent = (side ? Vector3.forward : Vector3.right)*10;
        var road = Activator.CreateInstance(T("GeneratedModels.PathSummary"));
        var line = Activator.CreateInstance(T("VehiclePolyline"),new object[]{new[]{center-extent,center+extent}});
        Set(road,"path_id",79);
        ((IDictionary)Field(paths,"pathDataCache"))[79] = road;
        var walk = Activator.CreateInstance(T("PedestrianManager+Walk"));
        Set(walk,"line",line);
        Set(walk,"data",road);
        Set(walk,"intervals",new List<Vector2>{new Vector2(0,20)});
        Set(walk,"centered",true);
        ((IDictionary)Field(manager,"walks"))[79] = walk;
        scan(5400);
        var gate = ((IDictionary)Field(manager,"houseGates"))[154L];
        Check(gate!=null && Field(gate,"via")!=null,$"Missing street connection {id}");
        var via = (Vector3)Field(gate,"via");
        var door = (Vector3)Field(gate,"inside");
        var s = (float)Field(gate,"s");
        center += extent.normalized*(s-10f);
        Check(Mathf.Abs(Vector3.Dot(via-center,extent.normalized))<.001f,$"Sidewalk projection {id}");
        Check(side ? via.x>door.x && via.x>9.8f : via.z>door.z && via.z>depth*.7f,$"Reversed entrance {id} {via} {door}");
        var p = Activator.CreateInstance(T("Pedestrian"));
        Call(p,"SetPath",79,line,true,s);
        Set(p,"age",10f);
        Call(manager,"PassGate",p,79,s-1);
        Vector3[] Route(object person) => (Vector3[])Field(Field(person,"connector"),"points");
        Check(Route(p)[0]==center && Route(p)[1]==via && Route(p)[2]==door,$"Entering {id}");
        Set(gate,"next",0f);
        Call(manager,"UpdateTransit",0f);
        var active = (IList)Field(manager,"active");
        Check(active.Count==1 && Route(active[0])[0]==door && Route(active[0])[1]==via && Route(active[0])[2]==center,$"Leaving {id}");
        active.Clear();
        ((IDictionary)Field(manager,"walks")).Clear();
    }

    static IEnumerator Suite()
    {
        var cam = Camera.main ?? new GameObject("Main").AddComponent<Camera>();
        cam.tag = "MainCamera";
        cam.nearClipPlane = .1f;
        cam.farClipPlane = 500;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.fieldOfView = 32f;
        var sun = Object.FindAnyObjectByType<Light>() ?? new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.transform.rotation = Quaternion.Euler(42, 219, 0);
        sun.shadows = LightShadows.Soft;
        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.transform.position = Vector3.down * .52f;
        ground.transform.localScale = new Vector3(900,1,900);
        var surface = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(.355f,.41f,.408f) };
        surface.SetFloat("_Smoothness", 0);
        ground.GetComponent<Renderer>().sharedMaterial = surface;
        var enabled = T("GraphicsConfig").GetProperty("SignText");
        var night = T("NightLights").GetMethod("SetLevel");
        bool capture = Environment.GetCommandLineArgs().Contains("-captureStations");
        cam.targetTexture = new RenderTexture(1440,900,24) { antiAliasing = 4 };
        cam.aspect = 1.6f;
        var pixels = new Texture2D(1440,900,TextureFormat.RGB24,false);
        var city = T("CityDataCache").GetMethod("Ensure").Invoke(null, null);
        var paint = T("FacilityNameplate").GetMethod("Work", Fields).Invoke(null, new[] {city});
        T("RenderWorkScheduler").GetMethod("Start", Fields).Invoke(null, new object[]
        {
            city, paint, "Nameplates", (Func<bool>)(() => false), Enum.Parse(T("RenderWorkPriority"), "Low"), null
        });
        // 本編の通信路を開かず、UI 通知からパス詳細の読み直しまでを固定の応答で確認する。
        string api = Path.Combine(output, "responses");
        Directory.CreateDirectory(Path.Combine(api, "system"));
        Directory.CreateDirectory(Path.Combine(api, "paths"));
        File.WriteAllText(Path.Combine(api, "system/version"), "{\"core_version\":\"0.0.1\"}");
        T("ApiClient").GetField("BASE_URL").SetValue(null, new Uri(api).AbsoluteUri);
        yield return T("BackendCompatibility").GetMethod("Verify", Fields).Invoke(null,null);
        var messages = new GameObject("UI");
        messages.SetActive(false);
        var ipc = messages.AddComponent(T("IpcClient"));
        void Receive(string json) => T("IpcClient").GetMethod("HandleIncomingMessage",Fields).Invoke(ipc,new object[]{json});
        var contract = T("FrontendVersion").GetField("IpcContract").GetRawConstantValue();
        Receive("{\"event\":\"system:ready\",\"payload\":{\"accepted\":true,\"ipc_contract_version\":"+contract+"}}");
        string[] namesAfterEdit = {"松風駅","東野駅","市役所前駅","高砂駅","青葉中央駅","海浜公園駅","新都心駅"};
        var pathType = T("ConstructionPathSummary");
        var register = city.GetType().GetMethod("Register", new[] {pathType});
        var replace = city.GetType().GetMethod("ReplacePath");
        var (manager, paths, stops) = Transit();
        var figures = Field(manager,"figures");
        T("TrafficClock").GetMethod("SetPaused").Invoke(null,new object[]{true});
        void TimeAt(double time) => T("TrafficClock").GetField("pausedUnscaledAt",Fields).SetValue(null,time);
        void Scan(float daily)
        {
            foreach (var stop in stops) Set(stop,"ridership",daily/2);
            Call(manager,"ScanTransit",Vector3.zero);
        }
        object[] People()
        {
            Call(figures,"Begin");
            Call(manager,"AddTransitFigures");
            return ((IList)Field(figures,"models")).Cast<object>().SelectMany(m=>((IList)Field(m,"figures")).Cast<object>()).ToArray();
        }
        object Station(int variant, string name)
        {
            var data = Activator.CreateInstance(pathType);
            Set(data, "path_type", 20); Set(data, "path_id", 77); Set(data, "status", 1);
            Set(data, "start_point", new List<object>{0f,0f,0f});
            Set(data, "end_point", new List<object>{0f,0f,-50f});
            Set(data, "end_exit","none");
            Set(data, "path_variant", variant); Set(data, "name", name);
            return data;
        }
        var sites = new (float width, float depth, float shift, float mid)[]
        {
            (6,4,0,1.4f), (18,5,6,3.9f), (10,5,5,1.4f), (24,5.4f,0,1.9f),
            (40,25,0,5.2f), (40,16,0,4.4f), (40,16,0,3.8f)
        };
        for (int i=0; i<sites.Length; i++)
        {
            int id = 2001 + i;
            var (w, d, dx, mid) = sites[i];
            var path = Station(id, "試験駅");
            register.Invoke(city, new[] { path });
            var focus = new Vector3(dx,mid,d*.53f);
            var distance = Mathf.Max(w*1.14f + d*.53f,mid*4.8f);
            cam.transform.position = focus + Vector3.forward * distance;
            cam.transform.LookAt(focus);
            var station = Build(path, w,d,dx);
            var house = station.transform.Find("House");
            var floor = station.transform.Find("Floor").GetComponent<MeshRenderer>();
            Check(floor.sharedMaterial.name == "MAT_GRANITE_PAVER", $"Paving {id} {floor.sharedMaterial.name}");
            Check(Mathf.Abs(floor.bounds.size.x-w) < .002f && Mathf.Abs(floor.bounds.size.z-d) < .002f,
                $"Paving size {id}: {floor.bounds.size}");
            var mr = house.GetComponentInChildren<MeshRenderer>();
            Check(mr != null && house.GetComponent<BoxCollider>() != null, $"Missing house {id}");
            var bounds = mr.bounds;
            Check(bounds.min.x >= dx-w/2-.002f && bounds.max.x <= dx+w/2+.002f && bounds.min.z >= -.002f &&
                bounds.max.z <= d+.002f, $"Outside {id}: {bounds.min:F3} {bounds.max:F3}");
            var member = house.GetComponent(T("InstancedPartMember"));
            Check(member != null && ((IList)Field(member,"instances")).Count > 0, $"No lamps {id}");
            var mat = mr.sharedMaterials;
            var names = string.Join(", ", mat.Select(m => m.name));
            var mesh = mr.GetComponent<MeshFilter>().sharedMesh;
            if (id is 2006 or 2007)
            {
                var wood = mesh.GetTriangles(Array.FindIndex(mat, m => m.name == "MAT_SMOKED_WALNUT"));
                var points = mesh.vertices;
                foreach (int side in new[] {-1, 1})
                    Check(wood.Any(v => side*points[v].x > 12 && points[v].y < 1.1f && points[v].y > .4f),
                        $"Missing seating {id}, side {side}");
            }
            Debug.Log($"Station {id}: {mesh.vertexCount} verts, {mesh.triangles.Length/3} tris, {names}, {bounds}");
            Check(mat.Any(m => (m.name == "MAT_ZINC_ROOF" || m.name == "MAT_COPPER_PATINA") && m.mainTexture != null), $"Roof {id}: {names}");
            var sign = mr.GetComponent(T("FacilityNameplate"));
            Check(sign != null, $"No nameplate {id}: {names}");
            var plate = (Material)Field(sign, "plate");
            var glass = mat.First(m => m.name == "MAT_GLASS_CURTAIN");
            var light = mat.First(m => m.name == "MAT_COVE_LIGHT");
            var raw = plate.mainTexture;
            for (int frame = 0; frame < 20 && plate.mainTexture == raw; frame++) yield return null;
            Check(mr.isVisible, $"Station outside view {id}");
            var site = house.GetComponent(T("SiteCrowd"));
            Check(site != null, $"Missing crowd markers {id}");
            ((IDictionary)Field(paths,"pathDataCache"))[77] = path;
            ((IDictionary)Field(paths,"pathObjectsCache"))[77] = station;
            TimeAt(6.2);
            Scan(0);
            Check(People().Length==0,$"Unused station {id}");
            Scan(100);
            Check(People().Length==1,$"Light use {id}");
            Scan(2700);
            Check(People().Length==2,$"Quiet station {id}: {People().Length}");
            Scan(54000);
            var busy = People();
            bool Walking(object p) => ((Vector4)Field(p,"headingGait")).w > .5f;
            Vector3 Feet(object p) => (Vector4)Field(p,"positionScale");
            Check(busy.Length>2 && busy.Any(Walking) && busy.Any(p=>!Walking(p)), $"Walk and stand {id}");
            Check(busy.All(p=>Mathf.Abs(Feet(p).x-dx)<w/2 && Feet(p).z>0 && Feet(p).z<d && Feet(p).y>0 && Feet(p).y<.2f),$"Outside pavement {id}: {string.Join(", ",busy.Select(p=>Feet(p).ToString()))}");
            Check(People().Select(Feet).SequenceEqual(busy.Select(Feet)), $"Pause {id}");
            TimeAt(6.3);
            Check(!People().Select(Feet).SequenceEqual(busy.Select(Feet)), $"Walking {id}");
            T("GraphicsConfig").GetField("Pedestrians").SetValue(null,false);
            Check(People().Length==0,$"Pedestrians disabled {id}");
            T("GraphicsConfig").GetField("Pedestrians").SetValue(null,true);
            T("GraphicsConfig").GetField("BuildingAnimations").SetValue(null,false);
            yield return null;
            Check(People().Length==0,$"Animations disabled {id}");
            T("GraphicsConfig").GetField("BuildingAnimations").SetValue(null,true);
            yield return null;
            Set(path,"end_exit","house");
            Scan(5400);
            Check(People().Length==2,$"Ridership split {id}");
            Set(path,"end_exit","none");
            CheckStreet(manager,paths,id,d,Scan);
            Scan(0);
            Check(People().Length==0,$"Stale passengers {id}");
            Check(plate.mainTexture is RenderTexture, $"No label {id}, ticket {Field(sign, "ticket")}, name {Field(sign, "label")}");
            var first = plate.mainTexture;
            string name = namesAfterEdit[i];
            File.WriteAllText(Path.Combine(api,"paths/77"),"{\"path_id\":77,\"name\":\""+name+"\"}");
            Receive("{\"event\":\"ui:action\",\"payload\":{\"action\":\"station:renamed\",\"params\":{\"path_id\":77}}}");
            double timeout = EditorApplication.timeSinceStartup + 4;
            while ((plate.mainTexture==first || plate.mainTexture==raw) && EditorApplication.timeSinceStartup<timeout)
                yield return null;
            Check(plate.mainTexture is RenderTexture && plate.mainTexture != first && (string)Field(sign,"label")==name, $"IPC rename {id}");
            enabled.SetValue(null,false);
            Check(plate.mainTexture == raw, $"Disabled {id}");
            enabled.SetValue(null,true);
            for (int frame = 0; frame < 20 && plate.mainTexture == raw; frame++) yield return null;
            Check(plate.mainTexture is RenderTexture, $"Re-enable {id}");
            foreach (bool dark in new[] {false,true})
            {
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = dark ? new Color(.13f,.17f,.28f) : new Color(.64f,.69f,.76f);
                sun.intensity = dark ? .125f : 2.0f;
                sun.color = dark ? new Color(.56f,.68f,1) : new Color(1,.95f,.87f);
                cam.backgroundColor = dark ? new Color(.08f,.12f,.19f) : new Color(.72f,.8f,.89f);
                night.Invoke(null,new object[]{dark ? 1f : 0f});
                foreach (var lit in new[] {glass, light, plate})
                    Check(lit.IsKeywordEnabled("_EMISSION") && (lit.GetColor("_EmissionColor").maxColorComponent > 0) == dark, $"Emission {id} {lit.name} {dark} / {lit.shader.name}");
                Check(plate.GetTexture("_EmissionMap") == plate.mainTexture, $"Sign illumination {id}");
                Check(glass.GetTexture("_EmissionMap") == glass.mainTexture, $"Window texture {id}");
                if (!capture) continue;
                bool hasPlaza = id is 2006 or 2007;
                var views = dark ? (hasPlaza ? new[] {"night", "seating-night"} : new[] {"night"}) : hasPlaza
                    ? new[] {"day", "back", "roof", "seating", "quiet", "busy"} : new[] {"day", "back", "roof", "quiet", "busy"};
                foreach (string view in views)
                {
                    var angle = view=="roof" ? 62 : view=="back" ? 25 : dark ? 10 : 19;
                    var yaw = i is 1 or 2 ? 51 : -26;
                    if (view=="back") yaw+=180;
                    var aim = focus;
                    if (id == 2002 && view != "back") aim += new Vector3(1.4f,-.85f,0);
                    var zoom = id == 2002 ? 1.14f : w >= 40 && view != "roof" ? .93f : 1;
                    if (view=="roof" || id==2001 || id==2003) zoom *= 1.13f;
                    cam.transform.position = aim + Quaternion.Euler(-angle,yaw,0) * Vector3.forward * distance * zoom * (dark ? .95f : 1);
                    if (view is "seating" or "seating-night")
                    {
                        aim = new Vector3(-14.8f, .82f, 8.6f);
                        cam.transform.position = aim + new Vector3(5.4f, 5.8f, 11.4f);
                    }
                    cam.transform.LookAt(aim);
                    TimeAt(6.2);
                    Scan(view=="quiet" ? 2700 : view=="busy" ? 32400 : 0);
                    for (int j=0; j<6; j++)
                    {
                        Call(manager,"LateUpdate");
                        yield return null;
                    }
                    RenderTexture.active = cam.targetTexture;
                    pixels.ReadPixels(new Rect(0,0,1440,900),0,0);
                    pixels.Apply();
                    File.WriteAllBytes($"{output}/Captures/{id}-{view}.png",pixels.EncodeToPNG());
                    RenderTexture.active = null;
                }
            }
            var second = Build(path,w,d,dx,137,"Close");
            var rotated = second.GetComponentInChildren<BoxCollider>();
            Check(Vector3.Distance(rotated.size,house.GetComponent<BoxCollider>().size) < .001f, $"Rotated picking {id}");
            cam.transform.position = Vector3.up * 100;
            cam.transform.LookAt(Vector3.zero);
            var other = second.GetComponentInChildren(T("FacilityNameplate"));
            var otherPlate = (Material)Field(other,"plate");
            for (int frame = 0; frame < 20 && otherPlate.mainTexture == raw; frame++) yield return null;
            Check(plate.mainTexture is RenderTexture && otherPlate.mainTexture == plate.mainTexture, $"Shared name {id}");
            replace.Invoke(city, new[] {Station(id,"")});
            Check(plate.mainTexture == raw && otherPlate.mainTexture == raw, $"Unnamed {id}");
            replace.Invoke(city, new[] {Station(id,name)});
            for (int frame = 0; frame < 20 && (plate.mainTexture == raw || otherPlate.mainTexture == raw); frame++) yield return null;
            Check(plate.mainTexture is RenderTexture && otherPlate.mainTexture == plate.mainTexture, $"Both renamed {id}");
            Object.Destroy(second);
            Object.Destroy(station);
            yield return null;
        }
        Call(figures,"Dispose");
    }
}
