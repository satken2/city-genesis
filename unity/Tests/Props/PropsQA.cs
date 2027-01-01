using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;

// Verify the main assembly and actual FBXs in an isolated Unity project.
public static partial class PropsQA
{
    static Assembly asm;
    static Type managerType;
    static object manager;
    static string root, output;
    static Camera camera;
    static int checks;
    static readonly List<string> results = new List<string>();
    static BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static object Field(object o, string name) => o.GetType().GetField(name, flags).GetValue(o);
    static void Set(object o, string name, object value) => o.GetType().GetField(name, flags).SetValue(o, value);
    static void Check(bool condition, string message) { checks++; if (!condition) throw new Exception(message); }
    static void Drain(IEnumerator routine)
    {
        while (routine.MoveNext()) if (routine.Current is IEnumerator child) Drain(child);
    }
    static object Json(string text)
    {
        var json = asm.GetType("PropListResponse");
        var converter = AppDomain.CurrentDomain.GetAssemblies().First(a=>a.GetName().Name=="Newtonsoft.Json").GetType("Newtonsoft.Json.JsonConvert");
        return converter.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)}).Invoke(null,new object[]{text,json});
    }
    static List<Vector2Int> cells = new List<Vector2Int>{new Vector2Int(0,0)};
    static string Snapshot(int count, bool road, int version=0)
    {
        return "{\"scatters\":[{\"prop_scatter_id\":1,\"prop_type\":1,\"version\":"+version+",\"density\":"+(count/25f).ToString(System.Globalization.CultureInfo.InvariantCulture)+",\"seed\":7,\"region\":[[[[0,0],[500,0],[500,500],[0,500],[0,0]]]]}],\"instances\":[],\"obstacles\":"+
            (road?"[{\"key\":\"path:1\",\"signature\":\"road\",\"polygon\":[[220,0],[240,0],[240,500],[220,500]]}]":"[]")+"}";
    }
    static void Apply(string json, bool force=false)
    {
        Drain((IEnumerator)managerType.GetMethod("ApplySnapshot",flags).Invoke(manager,new[]{Json(json),cells,(object)force,0,null}));
    }
    static IDictionary Chunks => (IDictionary)Field(manager,"chunks");
    static Dictionary<Vector2, bool> Points()
    {
        var result = new Dictionary<Vector2,bool>();
        foreach(var chunk in Chunks.Values) foreach(var p in (Array)Field(chunk,"points"))
        {
            var pos=(Vector3)Field(p,"position");
            Check(!result.ContainsKey(new Vector2(pos.x,pos.z)),"duplicate boundary point");
            result.Add(new Vector2(pos.x,pos.z),(bool)Field(p,"visible"));
        }
        return result;
    }
    static void Build(bool far)
    {
        foreach(var chunk in Chunks.Values)
            Drain((IEnumerator)managerType.GetMethod("RebuildBatches",flags).Invoke(manager,new object[]{chunk,camera,far,camera.orthographic ? camera.orthographicSize : Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f)}));
    }
    public static void Run()
    {
        var args=Environment.GetCommandLineArgs(); root=args[Array.IndexOf(args,"-propsSourceRoot")+1];
        output=root+"/Temp/PropsUnityQA";
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            AppDomain.CurrentDomain.AssemblyResolve+=(o,e)=>{
                string name=new AssemblyName(e.Name).Name+".dll";
                foreach(string dir in new[]{"Temp/bin/Debug","Library/ScriptAssemblies","Assets/Plugins"})
                {string path=Path.Combine(root,dir,name);if(File.Exists(path))return Assembly.LoadFrom(path);}return null;
            };
            asm=Assembly.LoadFrom(root+"/Temp/bin/Debug/Assembly-CSharp.dll");
            var modelType=asm.GetType("ModelManager");
            var models=new GameObject("Models").AddComponent(modelType);
            modelType.GetField("<Instance>k__BackingField",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,models);
            var cache=(IDictionary)Field(models,"_modelCache");
            ModelImportSettings.EnableReadWriteAll();
            ModelPrefabGenerator.SyncAll();
            var rendererData=AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Settings/PC_Renderer.asset");
            Check(rendererData.renderingMode==RenderingMode.ForwardPlus,"QA must use the production Forward+ renderer");
            var pipeline=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            GraphicsSettings.defaultRenderPipeline=pipeline; QualitySettings.renderPipeline=pipeline;
            var previewSource = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            var preview = (Material)asm.GetType("PropPlacementManager").GetMethod("CreatePreviewMaterial", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[]{previewSource});
            Check(preview.enableInstancing && preview.GetFloat("_Surface") == 1f && preview.GetFloat("_ZWrite") == 0f && preview.renderQueue == 3000, "transparent instanced preview state");
            Check(File.ReadAllText(root + "/ProjectSettings/GraphicsSettings.asset").Contains("m_InstancingStripping: 2"), "player instancing variants retained");
            UnityEngine.Object.DestroyImmediate(preview); UnityEngine.Object.DestroyImmediate(previewSource);
            foreach(string id in new[]{"1","2","4","1_far","2_far","101","102","103","104"})
            {
                var model=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Props/"+id+".fbx");
                Check(model!=null,"missing FBX");
                Check(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Models/Props/"+id+".prefab")!=null,"missing generated wrapper "+id);
                var instance=UnityEngine.Object.Instantiate(model); instance.SetActive(false);
                foreach(var r in instance.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mats=r.sharedMaterials;
                    for(int i=0;i<mats.Length;i++)
                    {
                        var source=mats[i];
                        // 森と地表の色を比較するため、葉は本編の材質と陰影をそのまま使う。
                        if(source!=null && source.shader.name=="CityGenesis/Foliage")
                        {
                            Check(source.mainTexture!=null && source.GetFloat("_Smoothness")<=.15f, "foliage material: "+id);
                            continue;
                        }
                        var mat=new Material(Shader.Find("Universal Render Pipeline/Lit"));
                        if(source!=null && source.HasProperty("_Color")) mat.SetColor("_BaseColor",source.color);
                        if(source!=null)
                        {
                            mat.SetTexture("_BaseMap",source.mainTexture);
                            if(source.HasProperty("_Glossiness")) mat.SetFloat("_Smoothness",source.GetFloat("_Glossiness"));
                            if(source.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness",source.GetFloat("_Smoothness"));
                            if(source.HasProperty("_Metallic")) mat.SetFloat("_Metallic",source.GetFloat("_Metallic"));
                            if(source.name.StartsWith("PROP_PINE_GREEN") || source.name.StartsWith("PROP_LEAF_GREEN"))
                            {
                                Check(source.mainTexture!=null,"missing foliage color texture: "+id);
                                Check(mat.GetFloat("_Smoothness")<=.15f,"foliage too glossy: "+id);
                            }
                        }
                        mats[i]=mat;
                    }
                    r.sharedMaterials=mats;
                }
                cache["Models/Props/"+id]=instance;
            }
            camera=new GameObject("Camera").AddComponent<Camera>();camera.tag="MainCamera";
            camera.transform.position=new Vector3(250,380,-220);camera.transform.LookAt(new Vector3(250,0,250));
            camera.farClipPlane=3000; camera.fieldOfView=60; camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.45f,.6f,.75f);
            var sun=new GameObject("Sun").AddComponent<Light>();sun.type=LightType.Directional;sun.transform.rotation=Quaternion.Euler(50,-30,0);
            var ground=GameObject.CreatePrimitive(PrimitiveType.Plane);ground.transform.position=new Vector3(250,-.05f,250);ground.transform.localScale=Vector3.one*50;
            var groundMat=new Material(Shader.Find("Universal Render Pipeline/Lit"));groundMat.SetColor("_BaseColor",new Color(.29f,.35f,.18f));ground.GetComponent<Renderer>().sharedMaterial=groundMat;
            managerType=asm.GetType("PropManager");manager=new GameObject("Props").AddComponent(managerType);
            Set(manager,"useGpuForests",false);
            // In Edit mode, specify the load target explicitly instead of relying on Awake.
            var loaded=(HashSet<Vector2Int>)managerType.BaseType.GetField("loadedCells",flags).GetValue(manager);loaded.UnionWith(cells);
            var dense=GameObject.CreatePrimitive(PrimitiveType.Sphere);dense.SetActive(false);
            dense.GetComponent<Renderer>().sharedMaterial=new Material(Shader.Find("Universal Render Pipeline/Lit"));
            cache["Models/Props/991"]=dense;
            var modelClass = asm.GetType("PropRenderModel");
            using (var probe = (IDisposable)Activator.CreateInstance(modelClass, new object[]{991}))
            {
                Check(((IList)Field(probe,"normal")).Count > 0 && ((IList)Field(probe,"closeParts")).Count == 0, "Close loaded with Normal");
                cache["Models/Props/991_close"] = dense;
                var close = modelClass.GetProperty("close");
                var parts = (IList)close.GetValue(probe);
                Check(parts.Count > 0 && (bool)modelClass.GetProperty("DedicatedClose").GetValue(probe)
                    && ReferenceEquals(parts, close.GetValue(probe)), "Deferred Close asset was not resolved and reused");
                cache.Remove("Models/Props/991_close");
            }
            CheckGeometry();
            CheckManualPlacement();
            CheckGrass();
            foreach(int count in new[]{1000,10000,50000})
            {
                var watch=Stopwatch.StartNew();Apply(Snapshot(count,false,count),true);watch.Stop();
                var points=Points();Check(Math.Abs(points.Count-count)<count*.05f,"density count "+points.Count);
                double generate=watch.Elapsed.TotalMilliseconds;
                watch.Restart();Build(true);watch.Stop();
                int batchCount=Chunks.Values.Cast<object>().Sum(c=>((IList)Field(c,"batches")).Count);
                Check(batchCount>0,"no far batches");
                results.Add($"{count}: actual={points.Count}, generationCPUms={generate:F2}, farBatchCPUms={watch.Elapsed.TotalMilliseconds:F2}, batches={batchCount}");
            }
            var original=Points();
            int normalBudget = (int)Field(manager,"maxResidentCandidates");
            Set(manager,"maxResidentCandidates",20000);
            Apply(Snapshot(50000,false,50000));
            var limited = Points();
            Check(limited.Count <= 20000 && limited.Count > 19000, "resident candidate budget not enforced");
            Check(limited.Keys.All(original.ContainsKey), "budget changed scatter positions");
            Check(Chunks.Values.Cast<object>().All(c=>((Array)Field(c,"points")).Length>0), "budget dropped a whole forest chunk");
            Set(manager,"maxResidentCandidates",10000);
            Apply(Snapshot(50000,false,50000));
            Check(Points().Keys.All(limited.ContainsKey), "reduced budget was not a nested subset");
            Set(manager,"maxResidentCandidates",normalBudget);
            Apply(Snapshot(50000,false,50000));
            Apply(Snapshot(50000,false,50000));
            Check((int)managerType.GetProperty("LastRegeneratedChunks").GetValue(manager)==0,"unchanged snapshot regenerated");
            Apply(Snapshot(50000,true,50000));var blocked=Points();
            Check(original.Keys.All(blocked.ContainsKey),"obstacle moved candidates");
            Check(blocked.Values.Any(v=>!v),"road did not hide props");
            Check((int)managerType.GetProperty("LastRegeneratedChunks").GetValue(manager)==0,"road regenerated candidates");
            Check((int)managerType.GetProperty("LastExclusionUpdatedChunks").GetValue(manager)<Chunks.Count,"road updated whole forest");
            Apply(Snapshot(50000,false,50000));Check(Points().All(p=>p.Value),"removed road did not restore props");
            string waterSnapshot = Snapshot(50000,false,50000).Replace("\"obstacles\":[]",
                "\"obstacles\":[{\"key\":\"water:0\",\"signature\":\"coast\",\"polygon\":[[-8,-8],[508,-8],[508,508],[-8,508]],\"holes\":[[[100,100],[400,100],[400,400],[100,400]]]}]");
            Apply(waterSnapshot);
            var coastPoints = Points();
            Check(coastPoints.Where(p=>p.Key.x<90).All(p=>!p.Value), "ocean trees remained visible");
            Check(coastPoints.Where(p=>p.Key.x>115 && p.Key.x<385 && p.Key.y>115 && p.Key.y<385).All(p=>p.Value), "island trees disappeared");
            float ShoreDensity(float min, float max)
            {
                var band = coastPoints.Where(p => p.Key.x >= 100 + min && p.Key.x < 100 + max && p.Key.y > 140 && p.Key.y < 360).ToArray();
                return band.Count(p => p.Value) / (float)band.Length;
            }
            float shore = ShoreDensity(0, 5), middle = ShoreDensity(5, 10), inland = ShoreDensity(10, 15);
            Check(shore < .3f && middle > .3f && middle < .7f && inland > .7f && inland < 1f,
                $"shore density did not fade smoothly: {shore:F2}/{middle:F2}/{inland:F2}");
            var coastSample = asm.GetType("PropGeometry").GetMethod("Sample");
            float coastSpacing = Mathf.Sqrt(10000f / 2000f);
            foreach (var point in coastPoints.Where(p => p.Key.x > 100 && p.Key.x < 115 && p.Key.y > 140 && p.Key.y < 360))
            {
                var sampled = coastSample.Invoke(null, new object[] { Mathf.FloorToInt(point.Key.x / coastSpacing), Mathf.FloorToInt(point.Key.y / coastSpacing), coastSpacing, 7 });
                bool previewVisible = (bool)managerType.GetMethod("CanPreview").Invoke(manager,
                    new object[] { new Vector3(point.Key.x, 0, point.Key.y), 1, (float)Field(sampled, "scale"), (float)Field(sampled, "waterRank") });
                Check(previewVisible == point.Value, "shore preview disagreed with persistent scatter");
            }
            results.Add($"Shore density at 0-5/5-10/10-15m: {shore:P0}/{middle:P0}/{inland:P0}; preview agreement passed");
            Check((int)managerType.GetProperty("LastRegeneratedChunks").GetValue(manager)==0,"coast regenerated candidates");
            Apply(Snapshot(50000,false,50000));
            Check(Points().All(p=>p.Value),"coast removal did not restore trees");
            var geom=asm.GetType("PropGeometry");
            var sample=geom.GetMethod("Sample");
            Check(sample.Invoke(null,new object[]{-4,12,5f,7}).Equals(sample.Invoke(null,new object[]{-4,12,5f,7})),"unstable sample");
            var before=original.Keys.ToHashSet();
            managerType.GetMethod("ClearAllCells").Invoke(manager,null);loaded.UnionWith(cells);
            Set(manager,"generation",0);Set(manager,"subdivisions",4);
            Apply(Snapshot(50000,false,50000));Check(before.SetEquals(Points().Keys),"partition changed points");
            Set(manager,"subdivisions",8);
            managerType.GetMethod("ClearAllCells").Invoke(manager,null);Set(manager,"generation",0);loaded.UnionWith(cells);
            Apply(Snapshot(10000,true,1));Build(false);
            managerType.GetMethod("Model",flags).Invoke(manager,new object[]{2});
            managerType.GetMethod("Model",flags).Invoke(manager,new object[]{991});
            CheckModels();
            CheckForestLod();
            CheckDistanceHidden();
            var existing=Points();
            Drain((IEnumerator)managerType.GetMethod("ApplySnapshot",flags).Invoke(manager,new[]{Json(Snapshot(1000,false)),cells,(object)true,999,null}));
            Check(existing.Keys.ToHashSet().SetEquals(Points().Keys),"stale generation committed");
            var batchType=asm.GetType("LoadBatch");
            var canceled=Activator.CreateInstance(batchType,new object[]{Activator.CreateInstance(asm.GetType("LodCellSets")),false});
            batchType.GetMethod("Cancel").Invoke(canceled,null);
            Drain((IEnumerator)managerType.GetMethod("ApplySnapshot",flags).Invoke(manager,new[]{Json(Snapshot(1000,false)),cells,(object)true,0,canceled}));
            Check(existing.Keys.ToHashSet().SetEquals(Points().Keys),"canceled batch committed");
            var terrainData=new TerrainData { heightmapResolution=33, size=new Vector3(500,100,500) };
            var heights=new float[33,33];for(int y=0;y<33;y++)for(int x=0;x<33;x++)heights[y,x]=.2f;
            terrainData.SetHeights(0,0,heights);
            var terrain=Terrain.CreateTerrainGameObject(terrainData);
            Drain((IEnumerator)managerType.GetMethod("AdjustPropHeightsForCellsCoroutine").Invoke(manager,new object[]{cells}));
            foreach(var chunk in Chunks.Values) foreach(var point in (Array)Field(chunk,"points"))
                Check(Mathf.Abs(((Vector3)Field(point,"position")).y-20)<.01f,"terrain follow height");
            UnityEngine.Object.DestroyImmediate(terrain);UnityEngine.Object.DestroyImmediate(terrainData);
            Drain((IEnumerator)managerType.GetMethod("AdjustPropHeightsForCellsCoroutine").Invoke(manager,new object[]{cells}));
            // Spread rendering across Editor frames so draw registrations do not accumulate within a single frame.
            CheckForestObstacles();
            CheckGpuForest();
            if (args.Contains("-propsPlacementOnly"))
            {
                managerType.GetMethod("ClearAllCells").Invoke(manager, null);
                results.Add("PASS placement checks=" + checks + "; render-image comparisons excluded");
                File.WriteAllLines(output + "/result.txt", results);
                EditorApplication.Exit(0);
                return;
            }
            EditorApplication.update += RenderTick;
        }
        catch(Exception ex){File.WriteAllText(output+"/result.txt",ex.ToString());Debug.LogException(ex);EditorApplication.Exit(1);}
    }
    static void RefreshGrass()
    {
        foreach (var chunk in Chunks.Values)
        {
            bool wanted = (bool)managerType.GetMethod("DetailWanted", flags).Invoke(manager, new object[]{chunk, camera.transform.position});
            if (wanted != (bool)Field(chunk,"detailResident"))
                Drain((IEnumerator)managerType.GetMethod("RefreshDetail", flags).Invoke(manager, new object[]{chunk, wanted}));
        }
    }
    static void CheckGrass()
    {
        Vector3 originalCamera = camera.transform.position;
        string grass = Snapshot(100000, false, 1).Replace("\"prop_type\":1", "\"prop_type\":4");
        camera.transform.position = new Vector3(250, 2, 250);
        Apply(grass, true);
        Check(Points().Count == 0, "grass generated across resident cells before near streaming");
        camera.transform.position = new Vector3(250, 1000, 250);
        RefreshGrass();
        Check(Points().Count == 0, "high camera generated grass underneath");
        camera.transform.position = new Vector3(250, 2, 250);
        RefreshGrass(); Build(false);
        var original = Points();
        Check(original.Count > 0 && original.Count <= 65536, "grass resident budget");
        Check(Chunks.Values.Cast<object>().Any(c => ((Array)Field(c,"points")).Length == 0), "distant grass chunk generated");
        Check(Chunks.Values.Cast<object>().SelectMany(c=>((IList)Field(c,"batches")).Cast<object>()).All(b=>!(bool)Field(b,"shadows")), "grass cast shadows");
        var retained = Chunks.Values.Cast<object>().Select(c=>Field(c,"points")).ToArray();
        RefreshGrass();
        Check(retained.SequenceEqual(Chunks.Values.Cast<object>().Select(c=>Field(c,"points"))), "stationary grass regenerated");
        camera.transform.position = new Vector3(1200, 2, 250);
        RefreshGrass(); Build(false);
        Check(Points().Count == 0, "distant grass retained");
        camera.transform.position = new Vector3(250, 2, 250);
        RefreshGrass(); Build(false);
        Check(original.Keys.ToHashSet().SetEquals(Points().Keys), "grass moved after reentry");
        Apply(grass.Replace("\"obstacles\":[]", "\"obstacles\":[{\"key\":\"path:9\",\"signature\":\"road\",\"polygon\":[[220,0],[240,0],[240,500],[220,500]]}]"));
        RefreshGrass(); Build(false);
        Check(Points().Keys.ToHashSet().SetEquals(original.Keys), "road moved grass candidates");
        Check(Points().Any(p=>!p.Value), "road failed to exclude grass");
        Apply(grass); RefreshGrass(); Build(false);
        Check(Points().All(p=>p.Value), "grass failed to return after road removal");
        var model = managerType.GetMethod("Model", flags).Invoke(manager, new object[]{4});
        var parts = ((IList)Field(model,"normal")).Cast<object>().ToArray();
        Check(parts.Sum(p=>((Mesh)Field(p,"mesh")).GetTriangles((int)Field(p,"submesh")).Length / 3) == 108, "grass backfaces lost during FBX import");
        Check(((Bounds)Field(model,"bounds")).max.y < .5f, "grass model scale");
        camera.transform.position = new Vector3(250,1.6f,246);
        camera.transform.LookAt(new Vector3(250,.3f,255));
        Build(false);
        var rt = new RenderTexture(1000,650,24); camera.targetTexture = rt;
        managerType.GetMethod("LateUpdate",flags).Invoke(manager,null); camera.Render();
        RenderTexture.active = rt;
        var image = new Texture2D(1000,650,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,1000,650),0,0); image.Apply();
        File.WriteAllBytes(output+"/grass-near.png",image.EncodeToPNG());
        RenderTexture.active = null; camera.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(image); UnityEngine.Object.DestroyImmediate(rt);
        camera.transform.position = new Vector3(250,2,250);
        Apply(Snapshot(1000000,false,2).Replace("\"prop_type\":1", "\"prop_type\":4"), true);
        RefreshGrass();
        Check(Points().Count <= 65536, "dense grass exceeded resident budget");
        string mixed = grass.Replace("\"instances\":[]", "\"instances\":[{\"prop_instance_id\":99,\"prop_type\":1,\"x\":499,\"y\":0,\"z\":499,\"scale\":1}]");
        Apply(mixed,true); RefreshGrass();
        camera.transform.position = new Vector3(1200,2,250); RefreshGrass();
        Check(Points().Count == 1 && Points().ContainsKey(new Vector2(499,499)), "grass unloading removed another prop");
        Apply("{\"instances\":[{\"prop_instance_id\":4,\"prop_type\":4,\"x\":250,\"y\":0,\"z\":250,\"scale\":1}],\"scatters\":[],\"obstacles\":[]}", true);
        Func<int> batches = () => Chunks.Values.Cast<object>().Sum(c=>((IList)Field(c,"batches")).Count);
        camera.transform.position = new Vector3(250, 2, 155); Build(false);
        Check(batches() > 0, "near grass missing");
        camera.transform.position = new Vector3(250, 2, 140); Build(false);
        Check(batches() == 0, "grass drawn beyond 100m");
        camera.transform.position = new Vector3(250, 2, 155); Build(false);
        Check(batches() == 0, "grass hysteresis missing");
        camera.transform.position = new Vector3(250, 2, 165); Build(false);
        Check(batches() > 0, "grass failed to reappear within 90m");
        camera.orthographic = true; camera.orthographicSize = 500; Build(false);
        Check(batches() > 0, "orthographic grass incorrectly culled by projected size");
        camera.orthographic = false;
        camera.transform.position = originalCamera;
        results.Add("grass: near streaming/reentry, resident budget, road exclusion, 100m/90m hysteresis, orthographic projection and no shadows passed");
    }
    static void CheckForestObstacles()
    {
        var cacheType = asm.GetType("CityDataCache");
        var constants = asm.GetType("Constants");
        var parcelType = asm.GetType("GeneratedModels.ParcelSummary");
        int land = (int)constants.GetField("PARCEL_LAND").GetValue(null);
        int temporary = (int)constants.GetField("PARCEL_TEMPORARY").GetValue(null);
        int none = (int)constants.GetField("VALUE_NONE").GetValue(null);
        var cache = new GameObject("CityDataCache").AddComponent(cacheType);
        var register = cacheType.GetMethod("Register", new[] { parcelType });
        var propsIn = cacheType.GetMethod("PropsIn");
        var developed = cacheType.GetMethod("DevelopedObstacles");
        object MakeParcel(int id, int version, int kind, int usage, float x0)
        {
            var p = Activator.CreateInstance(parcelType);
            Set(p, "parcel_id", id);
            Set(p, "version", version);
            Set(p, "parcel_type", kind);
            Set(p, "usage_id", usage);
            Set(p, "polygon", new List<object> {
                new List<object> { x0, 0f }, new List<object> { x0 + 40f, 0f },
                new List<object> { x0 + 40f, 40f }, new List<object> { x0, 40f },
            });
            return p;
        }
        HashSet<string> Keys(IList items) => items.Cast<object>().Select(o => (string)Field(o, "key")).ToHashSet();
        try
        {
            register.Invoke(cache, new[] { MakeParcel(1, 1, land, none, 0f) });
            register.Invoke(cache, new[] { MakeParcel(2, 1, temporary, none, 60f) });
            register.Invoke(cache, new[] { MakeParcel(3, 1, temporary, 500, 120f) });
            var rect = new Rect(-10f, -10f, 200f, 80f);
            var near = Keys((IList)Field(propsIn.Invoke(cache, new object[] { rect, 0f }), "obstacles"));
            var far = Keys((IList)developed.Invoke(cache, null));
            Check(near.Contains("parcel:1") && far.Contains("parcel:1"), "normal land parcel must exclude forest");
            Check(!near.Contains("parcel:2") && !far.Contains("parcel:2"), "vacant temporary parcel must not exclude forest");
            Check(near.Contains("parcel:3") && far.Contains("parcel:3"), "occupied temporary parcel must exclude forest");
            // 建物が着工して usage_id が付いたら障害物へ入り、解体で戻ったら再び外れる。
            register.Invoke(cache, new[] { MakeParcel(2, 2, temporary, 501, 60f) });
            near = Keys((IList)Field(propsIn.Invoke(cache, new object[] { rect, 0f }), "obstacles"));
            far = Keys((IList)developed.Invoke(cache, null));
            Check(near.Contains("parcel:2") && far.Contains("parcel:2"), "temporary parcel did not exclude forest after building construction");
            register.Invoke(cache, new[] { MakeParcel(2, 3, temporary, none, 60f) });
            near = Keys((IList)Field(propsIn.Invoke(cache, new object[] { rect, 0f }), "obstacles"));
            far = Keys((IList)developed.Invoke(cache, null));
            Check(!near.Contains("parcel:2") && !far.Contains("parcel:2"), "temporary parcel did not restore forest after demolition");
            results.Add("temporary parcel forest exclusion: vacant kept, occupied excluded (near + overview)");

            int Constant(string name) => (int)constants.GetField(name).GetValue(null);
            var buildingType = asm.GetType("GeneratedModels.BuildingSummary");
            var pathType = asm.GetType("ConstructionPathSummary");
            var boundary = MakeParcel(4, 1, land, 600, 60f);
            Set(boundary, "status", Constant("STATUS_ACTIVE"));
            register.Invoke(cache, new[] { boundary });
            int version = 0;
            foreach (bool annexed in new[] { false, true, false })
            {
                int status = Constant(annexed ? "STATUS_ACTIVE" : "STATUS_SCHEDULED_CONSTRUCTION");
                var block = Activator.CreateInstance(buildingType);
                Set(block, "agent_id", 600);
                Set(block, "variant", Constant("VARIANT_SUBURB_BLOCK"));
                Set(block, "status", Constant(annexed ? "STATUS_ACTIVE" : "STATUS_PAUSED"));
                Set(block, "version", ++version);
                cacheType.GetMethod("Register", new[] { buildingType }).Invoke(cache, new[] { block });
                var lot = MakeParcel(5, version, land, 601, 60f);
                Set(lot, "suburb_block_id", 600);
                Set(lot, "status", status);
                register.Invoke(cache, new[] { lot });
                var street = Activator.CreateInstance(pathType);
                Set(street, "path_id", 7);
                Set(street, "path_type", Constant("PATH_STREET"));
                Set(street, "suburb_block_id", 600);
                Set(street, "polygon", Field(lot, "polygon"));
                Set(street, "status", status);
                Set(street, "version", version);
                cacheType.GetMethod("Register", new[] { pathType }).Invoke(cache, new[] { street });
                near = Keys((IList)Field(propsIn.Invoke(cache, new object[] { rect, 0f }), "obstacles"));
                far = Keys((IList)developed.Invoke(cache, null));
                var expected = new HashSet<string> { "parcel:1", "parcel:3" };
                if (annexed) expected.UnionWith(new[] { "parcel:5", "path:7" });
                Check(near.SetEquals(expected) && far.SetEquals(expected), $"suburb forest exclusion mismatch, annexed={annexed}");
            }
            results.Add("suburb forest exclusion: locked, annexed, locked again (near + overview)");
        }
        finally
        {
            cacheType.GetMethod("Clear").Invoke(cache, null);
            UnityEngine.Object.DestroyImmediate(cache.gameObject);
        }
    }
    static void CheckGeometry()
    {
        var g=asm.GetType("PropGeometry");var inRing=g.GetMethod("InRing");var blocked=g.GetMethod("Blocked");
        var ring=new Vector2[]{new Vector2(0,0),new Vector2(10,0),new Vector2(10,10),new Vector2(0,10)};
        Check((bool)inRing.Invoke(null,new object[]{new Vector2(0,5),ring}),"boundary not covered");
        Check((bool)blocked.Invoke(null,new object[]{new Vector2(-.5f,5),1f,ring,new Rect(0,0,10,10)}),"clearance missing");
        Check(!(bool)blocked.Invoke(null,new object[]{new Vector2(-2,5),1f,ring,new Rect(0,0,10,10)}),"clearance too wide");
        var withHoles = g.GetMethod("BlockedWithHoles");
        var holes = new List<Vector2[]> {new[]{new Vector2(2,2),new Vector2(8,2),new Vector2(8,8),new Vector2(2,8)}};
        Check(!(bool)withHoles.Invoke(null,new object[]{new Vector2(5,5),.5f,ring,new Rect(0,0,10,10),holes}),"island interior blocked");
        Check((bool)withHoles.Invoke(null,new object[]{new Vector2(2,5),.5f,ring,new Rect(0,0,10,10),holes}),"shore boundary allowed trees");
        Check((bool)withHoles.Invoke(null,new object[]{new Vector2(2.3f,5),.5f,ring,new Rect(0,0,10,10),holes}),"shore clearance missing");
        // Generate the same region, including holes and multiple parts, divided into different smaller parcels.
        var response=Json("{\"scatters\":[{\"region\":[[[[0,0],[20,0],[20,20],[0,20]],[[5,5],[15,5],[15,15],[5,15]]],[[[30,0],[40,0],[40,10],[30,10]]]]}]} ");
        var scatter=((IList)Field(response,"scatters"))[0];
        var regions=g.GetMethod("Parse").Invoke(null,new[]{Field(scatter,"region")});
        var values=(IEnumerable)g.GetMethod("Scatter").Invoke(null,new object[]{new Rect(0,0,40,20),regions,10000f,5,0f});
        int count=0;foreach(var p in values){var xy=(Vector2)Field(p,"position");Check(!(xy.x>5 && xy.x<15 && xy.y>5 && xy.y<15),"hole has tree");count++;}
        Check(count==400,"hole/multipolygon count="+count);
    }
    static void CheckModels()
    {
        var models=(IDictionary)Field(manager,"models");
        foreach(var m in models.Values)
        {
            var normal=(IList)Field(m,"normal");var far=(IList)Field(m,"far");Check(far.Count>0,"missing far representation");
            foreach(var p in far)
            {
                var mesh=(Mesh)Field(p,"mesh");
                // 自動簡略化は面ごとの法線のために頂点を分ける。格子の上限は異なる頂点位置の数に適用する。
                if (mesh.name == "PropFarClustered")
                    Check(mesh.vertices.Distinct().Count() <= 4*8*4, "cluster count exceeded the simplification grid");
                else
                    Check(mesh.vertexCount<=200 || normal.Cast<object>().Any(n=>ReferenceEquals(Field(n,"mesh"),mesh)),
                        $"far mesh not simplified: {mesh.name} ({mesh.vertexCount})");
                var b=mesh.bounds;Check(b.size.sqrMagnitude>0,"empty envelope");
                Check(((Material)Field(p,"material")).enableInstancing,"instancing disabled");
            }
            results.Add($"model normalParts={normal.Count}, normalVertices={normal.Cast<object>().Sum(p=>((Mesh)Field(p,"mesh")).vertexCount)}, farParts={far.Count}, farVertices={far.Cast<object>().Sum(p=>((Mesh)Field(p,"mesh")).vertexCount)}");
            long Indices(IList parts) => parts.Cast<object>().Sum(p => (long)((Mesh)Field(p,"mesh")).GetIndexCount((int)Field(p,"submesh")));
            Check(Indices(far) < Indices(normal), "far model did not reduce triangle count");
            if ((bool)m.GetType().GetProperty("DedicatedFar").GetValue(m))
                Check(far.Cast<object>().Sum(p=>((Mesh)Field(p,"mesh")).vertexCount) < normal.Cast<object>().Sum(p=>((Mesh)Field(p,"mesh")).vertexCount),
                    "dedicated far model did not reduce vertices");
        }
    }
    static int renderStage, renderFrame;
    // この森林は樹種1のみ。幹や葉のパーツ数がLODごとに違うため、各モデルの先頭パーツで本数を数える。
    static int DrawnTrees()
    {
        object tree = ((IDictionary)Field(manager,"models"))[1];
        var first = new HashSet<object>();
        foreach (string lod in new[]{"normal","far","distant"})
            first.Add(((IList)Field(tree,lod))[0]);
        return Chunks.Values.Cast<object>().SelectMany(c=>((IList)Field(c,"batches")).Cast<object>())
            .Where(b=>first.Contains(Field(b,"part"))).Sum(b=>{ var set=Field(b,"instances"); return (int)set.GetType().GetProperty("Count").GetValue(set); });
    }
    static void CheckForestLod()
    {
        int expected = Points().Count(p=>p.Value);
        camera.orthographic = true;
        foreach (float size in new[]{300f,1000f,100000f,300f})
        {
            camera.orthographicSize=size; Build(true);
            int actual=DrawnTrees();
            Check(actual==expected,"LOD thinned forest: "+size+" "+actual+"/"+expected);
            foreach(var c in Chunks.Values) foreach(var p in (Array)Field(c,"points"))
                if((bool)Field(p,"visible")) Check((bool)Field(p,"distant")== ((int)Field(p,"lod") == 1 && size>300f),"distant crown selection");
        }
        camera.orthographic=false;
    }
    // Verify that objects become Hidden at the actual distance from the camera and the same count is restored when returning. The point 1,800 m before the parcel (0–500 m) is farther than the 1,500 m entry threshold.
    static void CheckDistanceHidden()
    {
        int expected=DrawnTrees();
        Check(expected>0,"distance test needs drawn props");
        var savedPosition=camera.transform.position; var savedRotation=camera.transform.rotation;
        camera.transform.position=new Vector3(250,380,-1800);camera.transform.LookAt(new Vector3(250,0,250));
        Build(true);
        Check(DrawnTrees()==0,"props beyond hide distance still drawn");
        foreach(var c in Chunks.Values)
        {
            Check((bool)Field(c,"hidden"),"chunk beyond hide distance not flagged");
            foreach(var p in (Array)Field(c,"points"))
                if((bool)Field(p,"visible")) Check(Convert.ToInt32(Field(p,"lod"))==0,"prop beyond hide distance not Hidden");
        }
        camera.transform.position=savedPosition;camera.transform.rotation=savedRotation;
        Build(true);
        Check(DrawnTrees()==expected,"props not restored within hide distance");
        foreach(var c in Chunks.Values) Check(!(bool)Field(c,"hidden"),"chunk within hide distance still flagged");
    }
    static void CheckManualPlacement()
    {
        foreach(string key in new[]{"parcel:1","path:1","water:0"})
        {
            string json=Snapshot(1000,false).Replace("\"instances\":[]",
                "\"instances\":[{\"prop_instance_id\":1,\"prop_type\":1,\"x\":250,\"z\":250,\"scale\":1}]")
                .Replace("\"obstacles\":[]", "\"obstacles\":[{\"key\":\""+key+"\",\"signature\":\"blocked\",\"polygon\":[[-8,-8],[508,-8],[508,508],[-8,508]]}]");
            Apply(json,true);
            int manual=0, hidden=0;
            foreach(var c in Chunks.Values) foreach(var p in (Array)Field(c,"points"))
            {
                if((bool)Field(p,"explicitInstance")) {manual++;Check((bool)Field(p,"visible"),"manual tree hidden by "+key);}
                else {hidden++;Check(!(bool)Field(p,"visible"),"scatter ignored "+key);}
            }
            Check(manual==1 && hidden>900,"manual/scatter test missing candidates");
        }
        var placementType=asm.GetType("PropPlacementManager");
        var placement=new GameObject("ManualPreviewQA").AddComponent(placementType);
        Set(placement,"propType",1);
        Set(placement,"active",true);
        var ghost=(GameObject)placementType.GetMethod("InstantiateProp",flags).Invoke(placement,new object[]{new Vector3(250,0,250),0f,1f,true});
        Check(ghost!=null && ghost.activeSelf,"manual ghost hidden inside water");
        UnityEngine.Object.DestroyImmediate(ghost);
        var hover=placementType.GetMethod("OnTerrainHover");
        hover.Invoke(placement,new object[]{new Vector3(250,0,250)});
        ghost=(GameObject)Field(placement,"hoverGhost");
        ghost.SetActive(false);
        hover.Invoke(placement,new object[]{new Vector3(251,0,251)});
        Check(ghost.activeSelf,"moving manual ghost hidden inside water");
        placementType.GetMethod("OnChangeSettingsFromIpc").Invoke(placement,new object[]{new Dictionary<string,object>{{"height",5.5f}}});
        Check(Mathf.Abs(ghost.transform.position.y-5.5f)<.001f,"height setting did not move stationary ghost");
        placementType.GetMethod("OnTerrainLeftClick").Invoke(placement,new object[]{new Vector3(251,0,251)});
        var placed=(IList)Field(placement,"placedInstances");
        Check(Mathf.Abs((float)placed[0].GetType().GetField("Item3").GetValue(placed[0])-5.5f)<.001f,"placed height missing from payload");
        placementType.GetMethod("OnChangeSettingsFromIpc").Invoke(placement,new object[]{new Dictionary<string,object>{{"height",-2.25f}}});
        Check(Mathf.Abs(ghost.transform.position.y+2.25f)<.001f,"negative height not applied");
        Check(Mathf.Abs(((GameObject)((IList)Field(placement,"placedObjects"))[0]).transform.position.y-5.5f)<.001f,"setting moved previously placed instance");
        var initialize=placementType.GetMethod("InitializePlacement");
        var click=placementType.GetMethod("OnTerrainLeftClick");
        var original=(GameObject)((IList)Field(placement,"placedObjects"))[0];
        initialize.Invoke(placement,new object[]{"instance",2,45f,2f,400f,7,-2.25f,0f});
        Check(placed.Count==1 && original.activeSelf,"type change discarded manual placement");
        Check(Field(placement,"hoverGhost")==null,"type change retained previous ghost");
        hover.Invoke(placement,new object[]{new Vector3(260,0,260)});
        Check(!ReferenceEquals(ghost,Field(placement,"hoverGhost")),"type change did not replace ghost");
        click.Invoke(placement,new object[]{new Vector3(260,0,260)});
        Check(placed.Count==2,"mixed-type placement missing");
        Check((int)placed[0].GetType().GetField("Item1").GetValue(placed[0])==1
            && (int)placed[1].GetType().GetField("Item1").GetValue(placed[1])==2,"placed types were overwritten");
        Check(Mathf.Abs(original.transform.position.y-5.5f)<.001f,"type change moved existing placement");
        Check(Mathf.Abs((float)placed[1].GetType().GetField("Item5").GetValue(placed[1])-45f)<.001f
            && Mathf.Abs((float)placed[1].GetType().GetField("Item6").GetValue(placed[1])-2f)<.001f,"mixed placement lost settings");
        initialize.Invoke(placement,new object[]{"instance",1,0f,1f,400f,7,0f,0f});
        Check(placed.Count==2,"switching back discarded mixed placement");
        placementType.GetMethod("OnTerrainRightClick").Invoke(placement,new object[]{Vector3.zero});
        Check(placed.Count==1 && ReferenceEquals(original,((IList)Field(placement,"placedObjects"))[0]),"undo removed wrong type");
        placementType.GetMethod("ResetPlacement").Invoke(placement,null);
        Check(placed.Count==0 && ((IList)Field(placement,"placedObjects")).Count==0,"reset retained mixed placement");
        click.Invoke(placement,new object[]{new Vector3(270,0,270)});
        initialize.Invoke(placement,new object[]{"scatter",2,0f,1f,400f,7,0f,0f});
        Check(placed.Count==0,"mode change retained manual placement");
        initialize.Invoke(placement,new object[]{"instance",1,0f,1f,400f,7,0f,0f});
        click.Invoke(placement,new object[]{new Vector3(280,0,280)});
        placementType.GetMethod("FinishPlacement").Invoke(placement,null);
        Check(placed.Count==0 && !(bool)Field(placement,"active"),"finish retained placement session");
        foreach(GameObject go in (IList)Field(placement,"placedObjects")) UnityEngine.Object.DestroyImmediate(go);
        UnityEngine.Object.DestroyImmediate(ghost);
        UnityEngine.Object.DestroyImmediate(placement.gameObject);
        string elevated="{\"instances\":[{\"prop_instance_id\":9,\"prop_type\":1,\"x\":250,\"y\":5.5,\"z\":250,\"scale\":1,\"version\":0}],\"scatters\":[],\"obstacles\":[]}";
        Apply(elevated,true);
        foreach(var c in Chunks.Values) foreach(var p in (Array)Field(c,"points"))
            Check(Mathf.Abs(((Vector3)Field(p,"position")).y-5.5f)<.001f,"saved height lost");
        var terrainData=new TerrainData {heightmapResolution=33,size=new Vector3(500,100,500)};
        var heights=new float[33,33];for(int z=0;z<33;z++)for(int x=0;x<33;x++)heights[z,x]=.2f;
        terrainData.SetHeights(0,0,heights);
        var terrain=Terrain.CreateTerrainGameObject(terrainData);
        asm.GetType("Utils").GetMethod("InvalidateHeightCache").Invoke(null,null);
        Drain((IEnumerator)managerType.GetMethod("AdjustPropHeightsForCellsCoroutine").Invoke(manager,new object[]{cells}));
        foreach(var c in Chunks.Values) foreach(var p in (Array)Field(c,"points"))
            Check(Mathf.Abs(((Vector3)Field(p,"position")).y-25.5f)<.001f,"terrain edit discarded relative height");
        Apply(elevated.Replace("5.5","-2.25").Replace("\"version\":0","\"version\":1"));
        foreach(var c in Chunks.Values) foreach(var p in (Array)Field(c,"points"))
            Check(Mathf.Abs(((Vector3)Field(p,"position")).y-17.75f)<.001f,"height version update lost");
        UnityEngine.Object.DestroyImmediate(terrain);UnityEngine.Object.DestroyImmediate(terrainData);
        asm.GetType("Utils").GetMethod("InvalidateHeightCache").Invoke(null,null);

        // Normal play bulldozer ignores CPU-scattered props while still picking individual placements behind them.
        string mixedPick = "{\"scatters\":[{\"prop_scatter_id\":12,\"prop_type\":1,\"version\":0,\"density\":1000,\"seed\":7,\"region\":[[[[0,0],[500,0],[500,500],[0,500],[0,0]]]]}],\"instances\":[{\"prop_instance_id\":77,\"prop_type\":1,\"x\":250,\"y\":0,\"z\":250,\"scale\":1,\"version\":0}],\"obstacles\":[]}";
        Apply(mixedPick, true);
        Build(false);
        Vector3 scatterPos = Vector3.zero;
        foreach (var c in Chunks.Values) foreach (var p in (Array)Field(c, "points"))
            if (!(bool)Field(p, "explicitInstance") && (bool)Field(p, "visible"))
            {
                var pos = (Vector3)Field(p, "position");
                if (Vector3.Distance(pos, new Vector3(250f, 0f, 250f)) > 20f) { scatterPos = pos; break; }
            }
        Check(scatterPos != Vector3.zero, "scatter pick test missing visible scatter candidate");
        var tryPick = managerType.GetMethod("TryPick");
        var scatterRay = new Ray(scatterPos + Vector3.up * 30f, Vector3.down);
        var normalScatterArgs = new object[] { scatterRay, 100f, null, false };
        Check(!(bool)tryPick.Invoke(manager, normalScatterArgs), "normal pick must ignore CPU scatter");
        var scenarioScatterArgs = new object[] { scatterRay, 100f, null, true };
        Check((bool)tryPick.Invoke(manager, scenarioScatterArgs) && (bool)Field(scenarioScatterArgs[2], "scatter") && (int)Field(scenarioScatterArgs[2], "id") == 12,
            "scenario pick must still pick CPU scatter");
        var manualRay = new Ray(new Vector3(250f, 30f, 250f), Vector3.down);
        var manualArgs = new object[] { manualRay, 100f, null, false };
        Check((bool)tryPick.Invoke(manager, manualArgs) && !(bool)Field(manualArgs[2], "scatter") && (int)Field(manualArgs[2], "id") == 77,
            "normal pick must still pick individual placement");

        var propInstanceField = managerType.GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        propInstanceField.SetValue(null, manager);
        var removalType = asm.GetType("RemovalManager");
        var removal = new GameObject("RemovalQA").AddComponent(removalType);
        try
        {
            removalType.GetMethod("BeginRemovalMode").Invoke(removal, new object[] { false });
            removalType.GetMethod("UpdatePropHover").Invoke(removal, new object[] { scatterRay, 100f });
            Check(!(bool)Field(removal, "_hasHover"), "normal bulldozer must not hover scatter");
            Check(!(bool)removalType.GetMethod("TryRemovePropAt").Invoke(removal, new object[] { scatterRay, 100f }),
                "normal bulldozer must not consume scatter click");
            removalType.GetMethod("UpdatePropHover").Invoke(removal, new object[] { manualRay, 100f });
            Check((bool)Field(removal, "_hasHover") && !(bool)Field(Field(removal, "_hover"), "scatter"),
                "normal bulldozer must still hover individual placement");

            removalType.GetMethod("BeginRemovalMode").Invoke(removal, new object[] { true });
            removalType.GetMethod("UpdatePropHover").Invoke(removal, new object[] { scatterRay, 100f });
            Check((bool)Field(removal, "_hasHover") && (bool)Field(Field(removal, "_hover"), "scatter"),
                "scenario bulldozer must hover scatter");
            Check((bool)removalType.GetMethod("TryRemovePropAt").Invoke(removal, new object[] { scatterRay, 100f })
                && (string)Field(removal, "_pendingConfirmType") == "prop_scatter"
                && (int)Field(removal, "_pendingConfirmId") == 12,
                "scenario bulldozer must request confirmation for scatter");
            removalType.GetMethod("EndRemovalMode").Invoke(removal, null);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(removal.gameObject);
            propInstanceField.SetValue(null, null);
        }
    }
    static readonly Stopwatch renderTimer = new Stopwatch();
    static double cpuTotal;
    static bool fastForest;
    static int settledForestBatches;
    static int DetailedTreeCount() => Chunks.Values.Cast<object>().SelectMany(c => ((Array)Field(c,"points")).Cast<object>())
        .Count(p => (bool)Field(p,"visible") && (int)Field(p,"lod") >= 2);

    static void SimulateFastPan(float distance, int frames)
    {
        // 描画時の視点を揃え、カメラの移動履歴だけを変える。
        var lodCamera = asm.GetType("LodCamera");
        var sample = lodCamera.GetMethod("Sample");
        var position = camera.transform.position;
        lodCamera.GetMethod("Reset").Invoke(null,null);
        for (int i = 0; i <= frames; i++)
        {
            camera.transform.position = position - Vector3.right * (distance * (frames - i) / frames);
            sample.Invoke(null,new object[]{camera,i / 60d,1f / 60f,false});
        }
        Check((bool)lodCamera.GetProperty("Fast").GetValue(null), "Pan did not reach fast camera speed");
    }
    static void RenderTick()
    {
        try
        {
            if (renderFrame == 0)
            {
                if (renderStage < 2)
                {
                    camera.transform.position=new Vector3(250,24,160);
                    camera.transform.LookAt(new Vector3(250,0,250));
                    if (renderStage == 1)
                    {
                        // CPU 散布の再描画でも、表示済みの木と移動中に初めて描く木を区別する。
                        int existing = DetailedTreeCount();
                        SimulateFastPan(.5f, 1);
                        Build(false);
                        Check(existing > 0 && DetailedTreeCount() == existing, "CPU scatter lost detailed trees during a brief pan");
                        Apply(Snapshot(10000,true),true);
                    }
                    Build(renderStage==1);
                    if (renderStage == 1) Check(DetailedTreeCount() == 0, "New CPU scatter promoted trees during fast motion");
                }
                else if (renderStage == 2)
                {
                    camera.transform.position=new Vector3(250,380,-220);
                    camera.transform.LookAt(new Vector3(250,0,250));
                    Apply(Snapshot(50000,true,50000));Build(true);
                }
                else if (renderStage < 5)
                {
                    int treeType = renderStage == 3 ? 1 : 2;
                    string forest = "{\"scatters\":[{\"prop_scatter_id\":2,\"prop_type\":"+treeType+",\"version\":0,\"density\":400,\"seed\":7,\"region\":[[[[210,210],[290,210],[290,290],[210,290]]]]}],\"instances\":[],\"obstacles\":[{\"key\":\"parcel:1\",\"signature\":\"parcel\",\"polygon\":[[240,230],[260,230],[260,250],[240,250]],\"floor_variant\":0}]}";
                    Apply(forest, true);
                    var points = Points();
                    Check(points.Any(p=>!p.Value && p.Key.x>240 && p.Key.x<260 && p.Key.y>230 && p.Key.y<250), "parcel did not hide trees");
                    Check(points.Where(p=>p.Key.x>240 && p.Key.x<260 && p.Key.y>230 && p.Key.y<250).All(p=>!p.Value), "tree remained inside parcel");
                    camera.transform.position=new Vector3(310,65,165);
                    camera.transform.LookAt(new Vector3(250,0,250));
                    Build(false);
                }
                else if (renderStage == 5)
                {
                    Apply("{\"instances\":[{\"prop_instance_id\":101,\"prop_type\":101,\"x\":241,\"y\":1.5,\"z\":250,\"scale\":1},{\"prop_instance_id\":102,\"prop_type\":102,\"x\":246,\"y\":1.5,\"z\":250,\"scale\":1},{\"prop_instance_id\":103,\"prop_type\":103,\"x\":252,\"y\":1.5,\"z\":250,\"scale\":1},{\"prop_instance_id\":104,\"prop_type\":104,\"x\":258,\"y\":1.5,\"z\":250,\"scale\":1}],\"scatters\":[],\"obstacles\":[]}",true);
                    var slab=GameObject.CreatePrimitive(PrimitiveType.Cube);
                    foreach(int id in new[]{101,102,103,104})
                    {
                        var model=managerType.GetMethod("Model",flags).Invoke(manager,new object[]{id});
                        var bounds=(Bounds)Field(model,"bounds");
                        Check(Mathf.Abs(bounds.min.y)<.01f && Mathf.Abs(bounds.max.y-(id<103?6.52f:1.13f))<.01f,"stair prop height/origin mismatch "+id+": "+bounds);
                        results.Add("station prop "+id+" bounds="+bounds);
                    }
                    slab.transform.position=new Vector3(250,1.25f,250);slab.transform.localScale=new Vector3(26,.5f,12);
                    slab.GetComponent<Renderer>().sharedMaterial=new Material(Shader.Find("Universal Render Pipeline/Lit"));
                    camera.transform.position=new Vector3(267,17,268);camera.transform.LookAt(new Vector3(250,3,250));
                    Build(false);
                }
                else if (!fastForest) SetupGpuRender();
                if (renderStage == 10) SetupForestBoundaryRender();
                camera.targetTexture=new RenderTexture(1200,850,24);
                cpuTotal=0;
            }
            bool nearForest = renderStage == 6 && !fastForest;
            if (nearForest && renderFrame == 1) SimulateFastPan(.5f, 1);
            if (nearForest && renderFrame == 2) SimulateFastPan(500f, 30);
            if (nearForest && renderFrame == 3)
                asm.GetType("LodCamera").GetMethod("Sample").Invoke(null, new object[]{camera, .75d, 1f / 60f, false});
            if (fastForest)
            {
                // 75cm の往復を繰り返し、最終フレームは静止画と同一の視点で描く。
                if (renderFrame > 0 && renderFrame <= 28)
                    camera.transform.position += Vector3.right * (renderFrame % 2 == 1 ? .75f : -.75f);
                asm.GetType("LodCamera").GetMethod("Sample").Invoke(null, new object[]{camera, renderFrame / 60d, 1f / 60f, false});
            }
            bool shadowTest = renderStage == 7 || renderStage == 10;
            if (shadowTest && renderFrame < 4) PrepareForestShadowTest();
            renderTimer.Restart();
            managerType.GetMethod("LateUpdate",flags).Invoke(manager,null);camera.Render();
            renderTimer.Stop();
            if (renderStage >= 6 && renderFrame == 0)
            {
                int shadows = (int)managerType.GetProperty("SubmittedShadowInstances").GetValue(manager);
                if (renderStage == 6) Check(shadows > 0, "Nearby forest lost shadow casters");
                if (renderStage == 7 || renderStage == 10) Check(shadows == 0, "Distant forest submitted shadow casters");
            }
            if (shadowTest && (renderFrame == 1 || renderFrame == 2))
                CheckForestShadow(renderFrame == 2);
            if (nearForest && renderFrame <= 3)
            {
                int batches = (int)managerType.GetProperty("SubmittedForestBatches").GetValue(manager);
                if (renderFrame == 0) settledForestBatches = batches;
                else if (renderFrame == 2) Check(batches > 0 && batches < settledForestBatches, "Fast travel loaded new detailed trees");
                else Check(batches == settledForestBatches, $"Forest draws after pan or recovery: {settledForestBatches} -> {batches}");
            }
            if(renderFrame>=10)cpuTotal+=renderTimer.Elapsed.TotalMilliseconds;
            renderFrame++;
            if(renderFrame<30)return;
            string filename=renderStage==0?"preview-near.png":renderStage==1?"preview-far.png":renderStage==2?"preview-50000.png":renderStage==3?"forest-conifer.png":renderStage==4?"forest-broadleaf.png":renderStage==5?"station-stair-props.png":renderStage==6?"gpu-forest-near.png":renderStage==7?"gpu-forest-far.png":renderStage==8?"gpu-forest-mountain.png":"gpu-forest-mountain-no-cluster.png";
            if (renderStage == 10) filename="gpu-forest-overview-boundary.png";
            if (fastForest) filename="gpu-forest-fast.png";
            results.Add(filename+" warmed submit+Camera.Render CPUms/frame="+(cpuTotal/20).ToString("F2")+
                ", submittedBatches="+managerType.GetProperty("SubmittedBatchCount").GetValue(manager)+
                ", submeshInstances="+managerType.GetProperty("SubmittedInstanceCount").GetValue(manager)+
                ", forestBatches="+managerType.GetProperty("SubmittedForestBatches").GetValue(manager));
            Check((int)managerType.GetProperty(renderStage<6?"SubmittedBatchCount":"SubmittedForestBatches").GetValue(manager)>0,"no GPU submission");
            var rt=camera.targetTexture;RenderTexture.active=rt;
            var tex=new Texture2D(1200,850,TextureFormat.RGB24,false);tex.ReadPixels(new Rect(0,0,1200,850),0,0);tex.Apply();
            File.WriteAllBytes(output+"/"+filename,tex.EncodeToPNG());RenderTexture.active=null;camera.targetTexture=null;
            Check(tex.GetPixels32().Count(c=>c.r>230 && c.g<30 && c.b>230)<1000,"shader error pixels in "+filename);
            if (fastForest)
            {
                Check((bool)asm.GetType("LodCamera").GetProperty("Fast").GetValue(null), "Repeated pan did not reach fast camera speed");
                var reference = new Texture2D(2,2);
                reference.LoadImage(File.ReadAllBytes(output+"/gpu-forest-near.png"));
                var still = reference.GetPixels32();
                var moved = tex.GetPixels32();
                UnityEngine.Object.DestroyImmediate(reference);
                int changed = 0;
                for (int i = 0; i < still.Length; i++)
                    if (Math.Abs(still[i].g - moved[i].g) > 8) changed++;
                results.Add($"GPU forest after repeated pan: {changed}/{still.Length} changed pixels");
                Check(changed < still.Length / 1000, $"Repeated pan changed the forest at the same viewpoint: {changed}/{still.Length} pixels");
            }
            if(renderStage==9)CheckForestSunlight(tex);
            UnityEngine.Object.DestroyImmediate(tex);UnityEngine.Object.DestroyImmediate(rt);
            renderFrame=0;
            if (renderStage == 1 || fastForest) asm.GetType("LodCamera").GetMethod("Reset").Invoke(null,null);
            if (renderStage == 6)
            {
                int batches = (int)managerType.GetProperty("SubmittedForestBatches").GetValue(manager);
                if (!fastForest)
                {
                    asm.GetType("LodCamera").GetMethod("Reset").Invoke(null,null);
                    fastForest = true;
                    return;
                }
                Check(batches == settledForestBatches, "Repeated pan changed GPU forest draws");
                fastForest = false;
            }
            renderStage++;
            if(renderStage<11)return;
            EditorApplication.update-=RenderTick;
            var buffers=Chunks.Values.Cast<object>().SelectMany(c=>((IList)Field(c,"forests")).Cast<object>()).Select(p=>(GraphicsBuffer)Field(Field(p,"group"),"points")).Distinct().ToArray();
            managerType.GetMethod("ClearAllCells").Invoke(manager,null);
            Check(buffers.All(b=>!b.IsValid()),"session clear leaked GPU forest buffers");
            results.Add("PASS checks="+checks+"; actual FBX with URP Lit (fallback) / Forest.shader (GPU); CPU timings exclude GPU completion");
            File.WriteAllLines(output+"/result.txt",results);EditorApplication.Exit(0);
        }
        catch(Exception ex)
        {EditorApplication.update-=RenderTick;File.WriteAllText(output+"/result.txt",ex.ToString());Debug.LogException(ex);EditorApplication.Exit(1);}
    }
}
