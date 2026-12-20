using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// 本編のアセンブリと実FBXを隔離プロジェクトのPlayモードで組み合わせる。
[InitializeOnLoad]
public static class FacilityNameplateQA
{
    static Assembly runtime;
    static string output;
    static int checks;
    static readonly List<string> report = new();
    static MonoBehaviour cache;
    const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static FacilityNameplateQA()
    {
        if (SessionState.GetBool("NameplateQA", false)) EditorApplication.delayCall += Start;
    }

    public static void Run()
    {
        GraphicsSettings.defaultRenderPipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
        QualitySettings.renderPipeline = GraphicsSettings.defaultRenderPipeline;
        PlayerSettings.colorSpace = ColorSpace.Linear;
        SessionState.SetBool("NameplateQA", true);
        EditorApplication.EnterPlaymode();
    }

    static void Start()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.delayCall += Start; return; }
        SessionState.SetBool("NameplateQA", false);
        output = Directory.GetParent(Application.dataPath).FullName;
        string[] args = Environment.GetCommandLineArgs();
        string root = args[Array.IndexOf(args, "-sourceRoot") + 1];
        try
        {
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
                foreach (string dir in new[] { "Temp/bin/Debug", "Library/ScriptAssemblies", "Assets/Plugins" })
                {
                    string file = Path.Combine(root, dir, new AssemblyName(e.Name).Name + ".dll");
                    if (File.Exists(file)) return Assembly.LoadFrom(file);
                }
                return null;
            };
            runtime = Assembly.LoadFrom(root + "/Temp/bin/Debug/Assembly-CSharp.dll");
            cache = (MonoBehaviour)Call("CityDataCache", "Ensure");
            cache.StartCoroutine(Check());
        }
        catch (Exception ex) { Finish(ex); }
    }

    static object Call(string type, string method, params object[] args)
        => runtime.GetType(type, true).GetMethod(method, Static).Invoke(null, args);

    static void Finish(Exception error)
    {
        File.WriteAllText(output + "/result.txt", (error == null ? $"PASS {checks} checks" : "FAIL " + error) + "\n" + string.Join("\n", report));
        EditorApplication.Exit(error == null ? 0 : 1);
    }

    static IEnumerator Check()
    {
        var suite = Suite();
        while (true)
        {
            try { if (!suite.MoveNext()) { Finish(null); yield break; } }
            catch (Exception ex) { Finish(ex); yield break; }
            yield return suite.Current;
        }
    }

    static void Require(bool ok, string reason)
    {
        checks++;
        if (!ok) throw new Exception(reason);
    }

    static int Floors(int id) => id <= 2 ? 2 : id <= 4 ? 1 : 3;

    static object Register(int id, int variant, string name, bool power = true)
    {
        var t = runtime.GetType("GeneratedModels.BuildingSummary");
        var item = Activator.CreateInstance(t);
        void Set(string key, object value) => t.GetField(key).SetValue(item, value);
        Set("agent_id", id);
        Set("variant", variant);
        Set("name", name);
        Set("public_facility", true);
        Set("has_power", power);
        Set("floors", variant == 1101 ? Floors(id) : 1);
        Set("utilization", new List<float> { .65f });
        Set("status", runtime.GetType("Constants").GetField("STATUS_ACTIVE").GetRawConstantValue());
        cache.GetType().GetMethod("Register", new[] { t }).Invoke(cache, new[] { item });
        return item;
    }

    static void Save(RenderTexture target, string file)
    {
        var previous = RenderTexture.active;
        RenderTexture.active = target;
        var rgb = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        rgb.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
        File.WriteAllBytes(Path.Combine(output, file + ".png"), rgb.EncodeToPNG());
        UnityEngine.Object.Destroy(rgb);
        RenderTexture.active = previous;
    }

    static void Capture(Transform frame, string file, float night, float angle, float distance, float pitch = -5, float lower = 0)
    {
        Call("BuildingWindowLights", "Upload");
        Shader.SetGlobalFloat("_NightLightLevel", night);
        var light = new GameObject("Sun").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = frame.rotation * Quaternion.Euler(35,25,0);
        light.intensity = 1.15f * (1 - night);
        var cam = new GameObject("Camera").AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(.43f,.57f,.76f) * (1 - .9f*night);
        cam.fieldOfView = 24;
        cam.transform.rotation = frame.rotation * Quaternion.Euler(pitch, angle, 0);
        cam.transform.position = frame.position - Vector3.up * lower - cam.transform.forward * distance;
        Require(cam.transform.position.y>0, "Camera below ground " + file);
        cam.targetTexture = new RenderTexture(1440,660,24);
        cam.Render();
        Save(cam.targetTexture,file);
        cam.targetTexture.Release();
        UnityEngine.Object.Destroy(cam.targetTexture);
        cam.targetTexture = null;
        UnityEngine.Object.Destroy(cam.gameObject);
        UnityEngine.Object.Destroy(light.gameObject);
    }

    static IEnumerator Suite()
    {
        Type lod = runtime.GetType("DrawLod"), scheduler = runtime.GetType("RenderWorkScheduler");
        var work = (IEnumerator)Call("FacilityNameplate","Work",cache);
        Call("RenderWorkScheduler", "Start", cache, work, "Nameplates", (Func<bool>)(() => false),
            Enum.Parse(runtime.GetType("RenderWorkPriority"),"Low"), null);
        var setting = runtime.GetType("GraphicsConfig").GetProperty("SignText");
        // 通信先は試験用ファイルだけ。稼働中のゲームの通信路を開かずに UI の通知から単件取得までを通す。
        string api = Path.Combine(output, "responses");
        Directory.CreateDirectory(Path.Combine(api, "system"));
        Directory.CreateDirectory(Path.Combine(api, "buildings"));
        File.WriteAllText(Path.Combine(api, "system/version"), "{\"core_version\":\"0.0.1\"}");
        runtime.GetType("ApiClient").GetField("BASE_URL").SetValue(null,new Uri(api).AbsoluteUri);
        yield return Call("BackendCompatibility","Verify");
        var ipcObject = new GameObject("UI messages");
        ipcObject.SetActive(false);
        var ipc = ipcObject.AddComponent(runtime.GetType("IpcClient"));
        void Receive(string json) => ipc.GetType().GetMethod("HandleIncomingMessage", BindingFlags.Instance|BindingFlags.NonPublic)
            .Invoke(ipc, new object[] {json});
        var contract = runtime.GetType("FrontendVersion").GetField("IpcContract").GetRawConstantValue();
        Receive("{\"event\":\"system:ready\",\"payload\":{\"accepted\":true,\"ipc_contract_version\":"+contract+"}}");
        var atlas = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/Buildings/Materials/BD_LABEL_ATLAS.mat").mainTexture;
        Require(atlas != null, "Atlas missing");
        foreach (var (slot, facility) in new[] {(1,"青葉中央警察署"),(14,"青葉市立総合病院"),(15,"青葉中央消防署"),(19,"青葉中央消防署")})
        {
            var rt = (RenderTexture)Call("SignFacePainter","PaintPlate",atlas,slot,facility);
            Require(rt != null,"Missing sign " + slot);
            Save(rt,"slot" + slot);
            rt.Release();
            UnityEngine.Object.Destroy(rt);
        }
        double Cost(string category) => (double)Call("RenderWorkScheduler","GetCategoryMilliseconds",category);
        new GameObject("ModelManager").AddComponent(runtime.GetType("ModelManager"));
        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.transform.position = new Vector3(0,-.13f,0);
        ground.transform.localScale = new Vector3(480,.25f,480);
        ground.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(.48f,.5f,.52f) };
        runtime.GetType("BuildingMeshUtils").GetProperty("CurrentDrawLod").SetValue(null,Enum.Parse(lod,"Close"));
        var mt = runtime.GetType("MasterDataStore");
        var master = new GameObject("Master").AddComponent(mt);
        var entry = Activator.CreateInstance(mt.GetNestedType("AgentMasterItem"));
        entry.GetType().GetField("height_per_floor").SetValue(entry,7f);
        entry.GetType().GetField("bd_type").SetValue(entry,512);
        var hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        ((IDictionary)mt.GetField("agentMasterById",hidden).GetValue(master))[1101]=entry;
        mt.GetField("backendInitialized",hidden).SetValue(master,true);
        string[] terminals = Directory.GetFiles("Assets/Models/Buildings/a1101","entrance_close.fbx",SearchOption.AllDirectories).OrderBy(f=>f).ToArray();
        var others = Directory.GetFiles("Assets/Models/Buildings","*.fbx",SearchOption.AllDirectories).Where(f=>!f.Contains("a1101")).OrderBy(f=>f);
        int id = 0;
        foreach (string file in terminals.Concat(terminals).Concat(terminals).Concat(others))
        {
            var path = file.Replace('\\','/');
            int variant = int.Parse(path.Split('/')[3].Substring(1));
            bool airport = variant == 1101;
            mt.GetField("backendInitialized",hidden).SetValue(master,airport);
            string label = variant switch { 1101=>id is 0 or 3 ? "青葉国際空港" : "Bay City Airport",1103=>"青葉市総合体育館",200=>"中央小学校",_=>"Central City University" };
            var data = Register(++id,variant,label);
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var filter = source.GetComponentsInChildren<MeshFilter>().First(f=>f.GetComponent<MeshRenderer>().sharedMaterials.Any(m=>m!=null && m.name=="BD_LABEL_ATLAS"));
            object result;
            if (airport)
            {
                float w = Floors(id)==3 ? 48 : 54;
                Vector2[] outline = { new(-w,-32), new(w,-32), new(w,32), new(-w,32) };
                if (Floors(id)==3) outline = outline.Select(p=>new Vector2(.8f*p.x-.6f*p.y,.6f*p.x+.8f*p.y)).ToArray();
                float style = path.Contains("/500/") ? .82f : .15f;
                result = Call("ModularBuildingMeshBuilder","GenerateWithBuildingShape",outline,Floors(id),"a1101",7f,style,.2f,3);
            }
            else result = Activator.CreateInstance(runtime.GetType("BuildingMeshResult"),UnityEngine.Object.Instantiate(filter.sharedMesh),filter.GetComponent<MeshRenderer>().sharedMaterials,null);
            var mesh = (Mesh)result.GetType().GetProperty("Mesh").GetValue(result);
            var mats = (Material[])result.GetType().GetProperty("Materials").GetValue(result);
            var go = new GameObject("Facility");
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = mats;
            Call("BuildingWindowLights","Prepare",result,data,false);
            Call("BuildingManager","ApplyDepthOffsetShader",renderer,Enum.Parse(lod,"Close"));
            var sourceCount = mesh.triangles.Length;
            Call("FacilityNameplate","Attach",renderer,result,data);
            report.Add(path+" submeshes="+mesh.subMeshCount);
            Require(go.GetComponent(runtime.GetType("FacilityNameplate"))!=null,"No plate " + path);
            var board = go.transform.Find("Airport board")?.GetComponent<MeshFilter>();
            if (airport) Require(board != null, "Board still part of terminal " + path);
            Require(mesh.triangles.Length + (board == null ? 0 : (int)(board.sharedMesh.GetIndexCount(0)+board.sharedMesh.GetIndexCount(1))) == sourceCount, "Triangle loss");
            var signRenderer = airport ? board.GetComponent<MeshRenderer>() : renderer;
            Require(signRenderer.sharedMaterials.All(m=>m.mainTexture is not RenderTexture),"Immediate paint");
            mesh.UploadMeshData(true);
            int start = Time.frameCount;
            double startMs = EditorApplication.timeSinceStartup * 1000, before = Cost("Nameplates"), raise = Cost("AirportLetters");
            while (signRenderer.sharedMaterials.All(m=>m.mainTexture is not RenderTexture) && Time.frameCount-start<40) yield return null;
            report.Add($"paint scheduler ms={Cost("Nameplates")-before:F3}");
            var plate = signRenderer.sharedMaterials.Single(m=>m.mainTexture is RenderTexture);
            var painted = (RenderTexture)plate.mainTexture;
            Require(painted.width==512 && painted.height==128,"Resolution");
            if (airport)
            {
                Require(renderer.sharedMaterials.Any(m=>m!=null && m.mainTexture==atlas),"Other signs lost");
                var letters = go.transform.Find("Airport letters").GetComponent<MeshFilter>();
                double deadline = EditorApplication.timeSinceStartup + 8;
                while (letters.sharedMesh == null && EditorApplication.timeSinceStartup < deadline) yield return null;
                Require(letters.sharedMesh != null, "No raised letters");
                var raised = letters.sharedMesh;
                Require(raised.subMeshCount==2 && raised.bounds.size.z>.1f,"No sides");
                var extent = raised.bounds.size;
                float height = raised.bounds.max.y * 2;
                var frame = letters.transform;
                float y = frame.position.y;
                report.Add($"levels={Floors(id)} letters={raised.vertexCount} width={extent.x:F2} height={height:F3} mount={frame.position} elapsed ms={EditorApplication.timeSinceStartup*1000-startMs:F2} scheduler ms={Cost("AirportLetters")-raise:F3}");
                Require(board.sharedMesh==null && Mathf.Abs(height - (Floors(id)==1 ? 1.722f : 1.668f)) < .01f,"Letter height");
                Require(y - height*.5f > Floors(id)*7 && y+raised.bounds.min.y < y-height*.5f-.2f, "Roof and supports");
                string terminal = new[]{"airport","airport_en","single_en","single","third","third_alt"}[id-1];
                Require(Mathf.Abs(Vector3.Dot(frame.position,frame.right))<.01f && Vector3.Dot(frame.position,frame.forward)<-8,"Entrance alignment");
                float distance = Mathf.Max(38, y*3.05f);
                float pitch = Mathf.Asin((2.5f-y*.55f)/distance) * Mathf.Rad2Deg;
                Capture(frame,terminal+"_day",0,11,distance,pitch,y*.45f);
                yield return null;
                Capture(frame,terminal+"_night",1,-9,distance,pitch,y*.45f);
                yield return null;
                Capture(letters.transform,terminal+"_detail",0,34,22,6);
                yield return null;
                Capture(frame,terminal+"_wide",0,8,96,2,y*.45f);
                yield return null;
                Register(id,variant,label,false);
                Capture(frame,terminal+"_off",1,-9,distance,pitch,y*.45f);
                yield return null;
            }
            else Save(painted,variant+"-"+id);
            if (variant==1103)
            {
                var frame = new GameObject("Gym sign").transform;
                frame.SetParent(go.transform,false);
                var vertices = filter.sharedMesh.vertices;
                var indices = filter.sharedMesh.GetTriangles(Array.FindIndex(mats, m=>m.name=="BD_LABEL_ATLAS"));
                Vector3 center=Vector3.zero;
                foreach (int index in indices.Distinct()) center+=vertices[index]/indices.Distinct().Count();
                frame.localRotation=Quaternion.LookRotation(-filter.sharedMesh.normals[indices[0]]);
                frame.position=center-frame.up*1.4f;
                Capture(frame,"gym_"+id,0,12,21);
                yield return null;
            }
            go.SetActive(false);
            Require(plate.mainTexture == atlas, "Parked sign holds texture");
            if (airport) Require(board.sharedMesh!=null,"Missing fallback");
            go.SetActive(true);
            yield return null;
            yield return null;
            Require(plate.mainTexture==painted, "Cache miss on reactivation");
            if (variant == 1103)
            {
                File.WriteAllText(Path.Combine(api,"buildings/"+id),"{\"agent_id\":"+id+",\"name\":\"海浜公園スポーツセンター市民体育館\"}");
                Receive("{\"event\":\"ui:action\",\"payload\":{\"action\":\"building:renamed\",\"params\":{\"agent_id\":"+id+"}}}");
                double timeout = EditorApplication.timeSinceStartup + 4;
                while ((plate.mainTexture==painted || plate.mainTexture==atlas) && EditorApplication.timeSinceStartup<timeout) yield return null;
                Require(plate.mainTexture!=painted && plate.mainTexture is RenderTexture, "IPC rename");
                Save((RenderTexture)plate.mainTexture,"renamed-"+id);
            }
            Register(id,variant,"West End Sports Complex");
            Require(plate.mainTexture==atlas,"Stale name after rename");
            yield return null;
            yield return null;
            Require(plate.mainTexture is RenderTexture && plate.mainTexture!=painted,"Name not replaced");
            Register(id,variant,"青\uFFFF葉");
            yield return null;
            yield return null;
            Require(plate.mainTexture==atlas,"Missing glyph should retain atlas");
            if (airport) Require(board.sharedMesh!=null,"Original board required");
            setting.SetValue(null,false);
            Register(id,variant,label);
            yield return null;
            Require(plate.mainTexture==atlas,"Disabled sign");
            setting.SetValue(null,true);
            yield return null;
            yield return null;
            Require(plate.mainTexture is RenderTexture, "Re-enable");
            UnityEngine.Object.Destroy(go);
            UnityEngine.Object.Destroy(mesh);
            yield return null;
        }
        Require(id==11, "Missing models");
        // 共有する描画処理で道路看板と企業看板の寸法・欠字時の挙動を維持する。
        var content = runtime.GetType("SignBoards+Content");
        foreach (string kind in new[]{"GuideBlue", "GuideGreen", "Billboard"})
        {
            var sign = Activator.CreateInstance(content);
            content.GetField("kind").SetValue(sign, Enum.Parse(runtime.GetType("SignBoards+Kind"), kind));
            var names = (string[])content.GetField("arms").GetValue(sign);
            names[1] = "青葉";
            content.GetField("name").SetValue(sign, "青葉");
            var target = (RenderTexture)Call("SignFacePainter", "Paint", sign);
            Require(target!=null && target.width==1024 && target.height==512,kind);
            UnityEngine.Object.Destroy(target);
            names[1] = "\uFFFF";
            content.GetField("name").SetValue(sign, "\uFFFF");
            Require(Call("SignFacePainter", "Paint", sign)==null,kind + " missing glyph");
        }
        cache.GetType().GetMethod("Clear").Invoke(cache,null);
        Require(!(bool)scheduler.GetProperty("HasPendingInitialWork").GetValue(null),"Blocks loading");
    }
}
