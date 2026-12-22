using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

public static partial class RoadsideStoreQA
{
    // 本編と同じ海岸線ストアと、外観表・プレハブからの解決を通す。試験用マスターは隔離したプロジェクト内だけに置く。
    static void Resorts()
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static;
        const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
        var master = new GameObject("MasterData").AddComponent(assembly.GetType("MasterDataStore"));
        var table = (IDictionary)master.GetType().GetField("agentMasterById", instance).GetValue(master);
        void Set(object obj, string key, object value) => obj.GetType().GetField(key).SetValue(obj, value);
        foreach (int id in new[] { 1102, 2022, 3004 })
        {
            object row = Activator.CreateInstance(assembly.GetType("MasterDataStore+AgentMasterItem"));
            Set(row, "model_type", id == 3004 ? 12 : id == 1102 ? 6 : 1);
            Set(row, "building_shape", id == 1102 ? 4 : 2);
            Set(row, "height_per_floor", id == 1102 ? 4f : 3f);
            Set(row, "bd_type", 4);
            Set(row, "draw_floor", true);
            table.Add(id, row);
        }
        master.GetType().GetField("backendInitialized", instance).SetValue(master, true);
        new GameObject("ModelManager").AddComponent(assembly.GetType("ModelManager"));
        var builder = Activator.CreateInstance(assembly.GetType("BuildingMeshBuilder"));
        var build = builder.GetType().GetMethods().Single(m => m.Name == "Generate" && m.GetParameters().Length == 5);
        var layout = assembly.GetType("OpenSpaceLayout");
        var shore = assembly.GetType("CoastlineStore").GetMethod("SetFromGeoJson");
        var resolve = assembly.GetType("BuildingManager").GetMethod("GetSharedDepthOffsetMaterials", hidden);
        var utils = assembly.GetType("BuildingMeshUtils");
        var siteBuilder = assembly.GetType("OpenSpaceBuildingMeshBuilder");
        object BeachPlan(int agentId)
        {
            var plans = (IDictionary)siteBuilder.GetField("sizedPlans", hidden).GetValue(null);
            var entry = Field(plans[agentId], "Value");
            return entry.GetType().GetField("Plan", instance).GetValue(entry);
        }
        var lights = assembly.GetType("BuildingWindowLights");
        var levelSetter = assembly.GetType("NightLights").GetMethod("SetLevel");
        void Night(bool on) => levelSetter.Invoke(null, new object[] { on ? 1f : 0f });
        void CheckWindows(object result, object data, bool far, string key)
        {
            lights.GetMethod("Prepare").Invoke(null, new[] { result, data, far });
            var mesh = (Mesh)Field(result,"Mesh");
            var uv = new List<Vector4>();
            mesh.GetUVs(4,uv);
            var glass = uv.Where(v=>v.z>0 && Mathf.Abs(v.w)>.5f).ToArray();
            Require(glass.Length>0 && glass.All(v=>Mathf.Abs(v.w)==5), key+" resort windows");
            Require(glass.Select(v=>v.x).Distinct().Count()>3, key+" room positions");
            var materials = (Material[])Field(result,"Materials");
            for (int sub=0; sub<materials.Length; sub++)
            {
                string name = materials[sub].name;
                if (name.Contains("WINDOW") || name.Contains("GLASS")) continue;
                Require(mesh.GetIndices(sub).All(i=>uv[i].z==0 || Mathf.Abs(uv[i].w)<.5f),key+" unexpected emission on "+name);
            }
            void CheckRate(bool power, float utilization)
            {
                Set(data,"has_power",power);
                Set(data,"utilization",new List<float> { utilization });
                lights.GetMethod("Refresh").Invoke(null,new[] { data });
                lights.GetMethod("Upload").Invoke(null,null);
                var rates = (Texture2D)Shader.GetGlobalTexture("_BuildingStates");
                int slot = (int)glass[0].z;
                float value = rates.GetPixel(slot%rates.width,slot/rates.width).r;
                Require(Mathf.Abs(value-(power ? utilization : 0)) < .005f,key+" window rate");
            }
            CheckRate(false,1);
            CheckRate(true,0);
            CheckRate(true,.35f);
            CheckRate(true,1);
        }
        var sizeByPath = new Dictionary<string, Vector2>();
        var body = assembly.GetType("ModularBuildingMeshBuilder").GetMethod("ResolveBodyOutline");
        Vector2[] Outline(object data,Vector2[] polygon)
            => (Vector2[])body.Invoke(null,new object[] { data,polygon });
        void CheckGround(object result, bool close)
        {
            var mesh = (Mesh)Field(result,"Mesh");
            var materials = (Material[])Field(result,"Materials");
            var uv = mesh.uv2;
            bool edge = false;
            for (int i=0; i<materials.Length; i++)
            {
                var mat = materials[i];
                if (!mat.HasProperty("_GardenPattern") || mat.GetFloat("_GardenPattern") <= 0) continue;
                Require(close && mat.GetTexture("_BaseMap") && mat.GetTexture("_BumpMap"),"ground maps");
                var weights = mesh.GetIndices(i).Select(index=>uv[index].x).ToArray();
                Require(weights.All(w=>w>=0 && w<=1),"ground edge UV");
                if (mat.renderQueue == 2503) edge = weights.Max()>.98f && weights.Min()<.02f;
            }
            Require(edge == close,"path margin");
        }
        var lod = assembly.GetType("DrawLod");
        var hutSite = Box(-44,-36,88,84);
        var hotel = Box(-38,-10,76,20);
        var json = shore.GetParameters()[0].ParameterType.GetMethod("FromObject", new[] { typeof(object) });
        void Coast(Vector2[] points) => shore.Invoke(null, new[] { json.Invoke(null, new object[] { points.Select(v => new[] { v.x, v.y }).ToArray() }), null });
        string Walls() => (string)layout.GetMethod("OceanWalls", hidden).Invoke(null, new object[] { hotel, Vector3.zero });
        Coast(Box(-2048,-2048,4096,2080));
        Require(Walls() == "1121", "north-facing rooms " + Walls());
        Coast(Box(-2048,-2048,2112,4096));
        Require(Walls() == "1211", "east-facing rooms " + Walls());
        Coast(Box(-2048,-64,4096,2112));
        Require(Walls() == "2111", "south-facing rooms " + Walls());
        Coast(Box(-64,-2048,2112,4096));
        Require(Walls() == "1112", "west-facing rooms " + Walls());
        Coast(Array.Empty<Vector2>());
        Require(Walls() == "2222", "glazed fallback");

        float Tide(float x) => 33+2.3f*Mathf.Sin(x*.114f)+.11f*x;
        var edge = Enumerable.Range(-100,201).Select(i => new Vector2(i*2,Tide(i*2))).ToArray();
        Coast(new[] { new Vector2(-2048,-2048), new Vector2(2048,-2048), new Vector2(2048,38) }
            .Concat(edge.Reverse()).Append(new Vector2(-2048,27)).ToArray());
        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.transform.position = new Vector3(0,-.53f,0);
        ground.transform.localScale = new Vector3(500,1,500);
        ground.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(.34f,.47f,.26f) };
        var sea = new GameObject("Ocean");
        var seaMesh = new Mesh();
        seaMesh.vertices = edge.SelectMany(p => new[] { new Vector3(p.x,0,p.y), new Vector3(p.x,0,300) }).ToArray();
        seaMesh.triangles = Enumerable.Range(0,edge.Length-1).SelectMany(i => new[] { 2*i,2*i+1,2*i+2,2*i+1,2*i+3,2*i+2 }).ToArray();
        seaMesh.RecalculateNormals();
        sea.AddComponent<MeshFilter>().sharedMesh = seaMesh;
        sea.AddComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(.05f,.54f,.62f) };
        Capture("warmup", Vector3.zero, 40, 45, 180);
        for (int style = 0; style < 3; style++)
        {
            float appearance = (style+.5f)/3;
            var pair = new List<GameObject>();
            Vector2 cafe = default;
            foreach (int id in new[] { 1102, 2022 })
            {
                int agentId = id + 10000*style;
                string prefix = "a" + id;
                int folder = (int)utils.GetMethod("ResolveModelId").Invoke(null, new object[] { prefix, appearance });
                Require(folder == style*300, "appearance " + prefix + "/" + folder);
                object Building(Vector2[] poly, int floors, float z = 0)
                {
                    object owner = Activator.CreateInstance(assembly.GetType("GeneratedModels.BuildingSummary"));
                    Set(owner, "agent_id", agentId);
                    Set(owner, "variant", id);
                    Set(owner, "bd_type", 4);
                    Set(owner, "status", 1);
                    Set(owner, "floors", floors);
                    Set(owner, "visual_variant", appearance);
                    Set(owner, "visual_variant2", .23f + .17f*style);
                    Set(owner, "visual_variant3", .62f);
                    Set(owner, "center_point", new List<object> { 0f,z });
                    Set(owner, "polygon", poly.Select(p => (object)new List<object> { p.x,p.y }).ToList());
                    return owner;
                }
                object Generate(object data, string level, bool separate = false)
                    => build.Invoke(builder, new[] { data, false, Enum.Parse(lod,level), separate, false });
                var owner = id == 1102 ? Building(hutSite,1) : Building(hotel,8,-50);
                var counts = new List<int>();
                foreach (string level in new[] { "Far","Normal","Close" })
                {
                    var result = Generate(owner,level);
                    if (level == "Normal" && id == 1102)
                    {
                        var snapshot = OpenSpaceQA.Export(BeachPlan(agentId), siteBuilder);
                        Require(snapshot.surfaces.Any(s=>s.material=="site_foam"), "breaking waves");
                        Require(snapshot.surfaces.Any(s=>s.material=="site_paving"), "boardwalks");
                        cafe = snapshot.props.Single(p=>p.part=="site_store").position;
                        System.IO.File.WriteAllText(output+"/a1102-"+folder+".json",JsonUtility.ToJson(snapshot));
                    }
                    var mesh = (Mesh)Field(result,"Mesh");
                    var materials = (Material[])Field(result,"Materials");
                    string key = prefix+"-"+folder+"-"+level;
                    Require(mesh != null && mesh.vertexCount > 100 && materials.All(m => m != null), key+" mesh");
                    counts.Add(mesh.vertexCount);
                    stats.Add(key+" vertices="+mesh.vertexCount);
                    if (id == 1102)
                    {
                        foreach (string name in new[] { "MAT_CORAL_SAND", "MAT_LAGOON", "MAT_PLAY_SAND" })
                            Require(materials.Any(m => m.name.StartsWith(name)), key+" "+name+" "+string.Join(",", materials.Select(m => m.name)));
                        Require(mesh.bounds.max.z < 40, key+" water");
                        Require(materials.Any(m=>m.name=="MAT_LAGOON" && m.mainTexture!=null), key+" pool tiles");
                        if (level != "Far")
                        {
                            CheckGround(result,level=="Close");
                            string roof = new[] { "MAT_ROOF_THATCH","MAT_ROOF_TERRACOTTA","MAT_ROOF_BLUE" }[style];
                            Require(materials.Any(m=>m.name==roof && m.mainTexture!=null),key+" "+roof);
                        }
                    }
                    else if (level != "Far")
                    {
                        Require(materials.Any(m => m.name == "BD_WINDOW"),key+" rooms");
                        string roof = new[] { "MAT_GRANITE_PAVER","MAT_ROOF_MEMBRANE","MAT_ZINC_ROOF" }[style];
                        Require(materials.Any(m=>m.name==roof && m.mainTexture!=null),key+" "+roof);
                        Require(mesh.bounds.max.z > 11 && mesh.bounds.min.z >= -10.02f, key+" balconies "+mesh.bounds);
                    }
                    var go = new GameObject(key);
                    // 本編では小物を別に描く。撮影用の一括メッシュにだけ窓が出ていないか確かめる。
                    var live = Generate(owner,level,true);
                    CheckWindows(live,owner,level=="Far",key);
                    lights.GetMethod("Prepare").Invoke(null,new[] { result,owner,level=="Far" });
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    go.AddComponent<MeshRenderer>().sharedMaterials = (Material[])resolve.Invoke(null,new object[] { materials });
                    Capture(key, Vector3.up*(id == 1102 ? 0 : 13), id == 1102 ? 38 : 26, id == 1102 ? 48 : 19, 160);
                    Night(true);
                    Capture(key+"-night", Vector3.up*(id == 1102 ? 2 : 13), id == 1102 ? 32 : 24, id == 1102 ? 26 : 11, 167, true);
                    Night(false);
                    if (level == "Close")
                    {
                        if (id == 2022)
                        {
                            Capture(key+"-rooms",new Vector3(0,10,style==0 ? 2 : style==2 ? 6 : 10),5.1f,12,148);
                            Capture(key+"-roof",Vector3.up*22,22,52,157);
                            Capture(key+"-road",Vector3.up*11,25,22,-23);
                            go.transform.position = Vector3.back*50;
                        }
                        pair.Add(go);
                        go.SetActive(false);
                    }
                    else UnityEngine.Object.DestroyImmediate(go);
                }
                Require(counts[2] > counts[1] && counts[1] > counts[0], prefix+" detail levels");
                if (id == 1102 && style == 0)
                {
                    var park = Building(Box(-20,-20,40,40),1);
                    Set(park,"agent_id",3004);
                    Set(park,"variant",3004);
                    foreach (string level in new[] { "Normal","Close" })
                    {
                        var result = Generate(park,level);
                        CheckGround(result,level=="Close");
                        var go = new GameObject("park");
                        go.AddComponent<MeshFilter>().sharedMesh = (Mesh)Field(result,"Mesh");
                        go.AddComponent<MeshRenderer>().sharedMaterials = (Material[])resolve.Invoke(null,new[] { Field(result,"Materials") });
                        Capture("park-"+level,new Vector3(0,0,-10),8.4f,55,160);
                        UnityEngine.Object.DestroyImmediate(go);
                    }
                }
                if (id == 2022)
                {
                    var outline = Outline(owner,hotel);
                    Require(outline.Length>4 && Mathf.Abs(outline[0].x+outline[1].x)<.01f,"curved lobby");
                    Require(outline.All(p=>Mathf.Abs(p.x)<38.01f && Mathf.Abs(p.y)<10.01f),"room bounds");
                    float SeaWall(float x) => outline.Where(p=>Mathf.Abs(p.x-x)<.01f).Max(p=>p.y);
                    float left = SeaWall(-38), right = SeaWall(38), mid = SeaWall(outline[0].x);
                    Require(style==0 ? Mathf.Min(left,right)>mid+3 : style==1 ? mid>Mathf.Max(left,right)+3
                        : Mathf.Abs(left-right)>3,"distinct hotel curves");
                    var thin = Box(-24,-5,48,10);
                    Require(Outline(Building(thin,3),thin).Length==4,"shallow hotel");
                    // 斜めの海岸では長辺と短辺の両方が海を向く。階数と幅が変わっても客室を保つ。
                    foreach (var (width, depth, floors) in new[] { (28,24,3), (20,60,12) })
                    {
                        Vector2[] rotated = Box(-width/2,-depth/2,width,depth)
                            .Select(v => new Vector2(v.x-v.y,v.x+v.y)*.70710678f).ToArray();
                        string sides = (string)layout.GetMethod("OceanWalls", hidden).Invoke(null, new object[] { rotated, Vector3.back*50 });
                        Require(sides == "1221", "diagonal rooms "+sides);
                        var data = Building(rotated,floors,-50);
                        var curve = Outline(data,rotated);
                        Require(curve.Length>4 && (bool)layout.GetMethod("ContainsPolygon").Invoke(null,new object[] { rotated,curve }),"rotated hotel bounds");
                        var result = Generate(data,"Normal");
                        Require(((Material[])Field(result,"Materials")).Any(m=>m.name=="BD_WINDOW"), "rotated rooms");
                        Require(((Mesh)Field(result,"Mesh")).bounds.max.y >= floors*3-.1f, "height");
                    }
                    continue;
                }
                var shapes = new[] { hutSite, Box(-20,-20,40,50), Box(-65,18,130,16),
                    new[] { new Vector2(-45,-30), new Vector2(4,-30), new Vector2(4,1), new Vector2(48,1), new Vector2(38,49), new Vector2(-37,44) },
                    new[] { new Vector2(-11,-36), new Vector2(18,-36), new Vector2(53,44), new Vector2(-40,44) } };
                for (int k = 0; k < shapes.Length; k++)
                {
                    var poly = shapes[k];
                    var result = Generate(Building(poly,1),k==0 ? "Close" : "Normal",true);
                    if (k==0) CheckGround(result,true);
                    var parts = ((IEnumerable)Field(result,"Scatter")).Cast<object>()
                        .Select(p => (path:(string)Field(p,"path"), local:(Matrix4x4)Field(p,"local"))).ToList();
                    string key = prefix+"-"+folder+"-shape"+k;
                    Require(!parts.Any(p=>p.path.EndsWith("site_store") || p.path.EndsWith("site_hut1")),key+" instanced glass");
                    foreach (var unit in ((IEnumerable)Field(BeachPlan(agentId),"Props")).Cast<object>().Where(p=>(bool)Field(p,"Unit")))
                    {
                        var pos = (Vector2)Field(unit,"Position");
                        var face = (Vector2)Field(unit,"Forward");
                        var rotation = Quaternion.LookRotation(new Vector3(face.x,0,face.y));
                        parts.Add(($"Models/Buildings/{prefix}/{folder}/{Field(unit,"Part")}",
                            Matrix4x4.TRS(new Vector3(pos.x,0,pos.y),rotation,(Vector3)Field(unit,"Scale"))));
                    }
                    var names = parts.Select(p => p.path).ToList();
                    stats.Add(key+" props="+names.Count+" huts="+names.Count(n=>n.EndsWith("site_hut1")));
                    Require(parts.Count > 0 && Field(result, "ColliderMesh") != null, key+" props or collider");
                    if (k != 2)
                        foreach (string part in new[] { "site_store", "site_hut1", "site_feature1" })
                            Require(names.Any(n=>n.EndsWith("/"+part)), key+" "+part);
                    foreach (var (path,matrix) in parts)
                    {
                        if (!sizeByPath.TryGetValue(path, out var size))
                        {
                            var model = (GameObject)utils.GetMethod("GetPartAtPath").Invoke(null, new object[] { path });
                            sizeByPath[path] = size = Size(model);
                        }
                        foreach (float x in new[] { -.5f,.5f })
                        foreach (float z in new[] { -.5f,.5f })
                        {
                            Vector3 pos = matrix.MultiplyPoint3x4(new Vector3(x*size.x,0,z*size.y));
                            Require(Inside(poly, new Vector2(pos.x,pos.z)) && pos.z < Tide(pos.x), key+" "+path+" outside "+pos);
                        }
                    }
                    if (k >= 3)
                    {
                        var actual = Generate(Building(poly,1),"Close");
                        var go = new GameObject(key);
                        go.AddComponent<MeshFilter>().sharedMesh = (Mesh)Field(actual,"Mesh");
                        go.AddComponent<MeshRenderer>().sharedMaterials = (Material[])resolve.Invoke(null,new[] { Field(actual,"Materials") });
                        Capture(key, Vector3.zero, 36, 55, 168);
                        UnityEngine.Object.DestroyImmediate(go);
                    }
                }
            }
            foreach (var go in pair) go.SetActive(true);
            Capture("cafe-"+style, new Vector3(cafe.x,2.25f,cafe.y), 6.1f, 16, 180);
            Capture("path-"+style, new Vector3(cafe.x,0,cafe.y+7), 5.9f, 55, 164);
            Capture("pool-"+style, new Vector3(0,0,0), 11, 57, 175);
            Capture("resorts-"+style, new Vector3(0,3,-11), 45, 32, 162);
            Night(true);
            Capture("resorts-"+style+"-night",new Vector3(0,4,-14),40,20,164,true);
            Capture("cafe-"+style+"-night",new Vector3(cafe.x,2.25f,cafe.y),6.1f,16,180,true);
            Night(false);
            foreach (var go in pair) UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
