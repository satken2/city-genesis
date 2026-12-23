using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// Verify the main placement plan and joined mesh made with actual FBXs in an isolated Unity project.
public static class RailYardQA
{
    static int checks;
    static readonly BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    static void Require(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }
    public static void Run()
    {
        string[] args = Environment.GetCommandLineArgs();
        string root = args[Array.IndexOf(args, "-intersectionSourceRoot") + 1];
        string report = root + "/Temp/IntersectionUnityQA/result.txt";
        try
        {
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
                foreach (string dir in new[] { "Temp/bin/Debug", "Library/ScriptAssemblies", "Assets/Plugins" }) {
                    string file = Path.Combine(root, dir, new AssemblyName(e.Name).Name + ".dll");
                    if (File.Exists(file)) return Assembly.LoadFrom(file);
                }
                return null;
            };
            var assembly = Assembly.LoadFrom(root + "/Temp/bin/Debug/Assembly-CSharp.dll");
            Type yard = assembly.GetType("RailYardBuildingMeshBuilder");
            Type layout = assembly.GetType("RailYardLayout");
            CheckPlan(layout);
            CheckSecondLead(layout);
            CheckTerminalFallback(layout);
            CheckYard(layout);
            Type modelType = assembly.GetType("ModelManager");
            var model = new GameObject("Models").AddComponent(modelType);
            modelType.GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, model);
            var cache = (IDictionary)modelType.GetField("_modelCache", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(model);
            CacheParts(cache, 1060, "Assets/Paths/p411/track.fbx");
            var summary = assembly.GetType("GeneratedModels.BuildingSummary");
            var building = Activator.CreateInstance(summary);
            summary.GetField("variant").SetValue(building, 1060);
            summary.GetField("_polygonArrayCache", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(building,
                new[] { new[] { 19f, 80f }, new[] { -19f, 80f }, new[] { -19f, -80f }, new[] { 19f, -80f } });
            object result = yard.GetMethod("Generate").Invoke(Activator.CreateInstance(yard), new[] { building, (object)false });
            var mesh = (Mesh)result.GetType().GetProperty("Mesh").GetValue(result);
            var materials = (Material[])result.GetType().GetProperty("Materials").GetValue(result);
            Require(mesh.vertexCount > 5000, "Yard fell back to a box");
            Require(mesh.vertices.All(v => !float.IsNaN(v.x) && !float.IsInfinity(v.z)), "Non-finite mesh");
            Require(mesh.vertices.Where(v=>Mathf.Abs(v.x)<1.6f && v.z>0f).Max(v=>v.z) <= 80.01f, "Lead extends beyond terminal");
            Require(mesh.vertices.Any(v=>Mathf.Abs(v.x)>18.8f && v.y>2.1f && v.y<2.3f), "Boundary fence missing");
            Require(!mesh.vertices.Any(v=>Mathf.Abs(v.x)<2.9f && v.z>79.7f && v.y>.9f && v.y<2.3f), "Fence blocks terminal opening");
            Require(Covers(mesh, new Vector2(0f, 77f), BallastLow, BallastHigh), "Missing terminal lead");
            CheckMovedMeshes(assembly,yard,summary,building,root,"rail-yard-edge",BallastLow,BallastHigh);
            Render(root, mesh, materials);
            CheckMonorail(root, yard, summary, building, cache);
            File.WriteAllText(report, $"PASS rail yard: {checks} checks; {mesh.vertexCount} vertices\n");
            EditorApplication.Exit(0);
        }
        catch (Exception e) { File.WriteAllText(report, "FAIL " + e); Debug.LogException(e); EditorApplication.Exit(1); }
    }

    // Heights of the ballast between the sleepers, and of a guideway beam's underside, relative to the site's center.
    const float BallastLow = .25f, BallastHigh = .45f, BeamLow = -.35f, BeamHigh = -.1f;

    // Without master data the generator takes building parts from b0 and track parts from the railway type folder (p4).
    static void CacheParts(IDictionary cache, int variant, string track)
    {
        foreach (string key in cache.Keys.Cast<string>().Where(k => k.StartsWith("Models/Buildings/b0/")).ToArray()) cache.Remove(key);
        GameObject Load(string asset)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(asset);
            importer.isReadable = true; importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<GameObject>(asset);
        }
        foreach (string file in Directory.GetFiles($"Assets/Buildings/a{variant}/0", "*.fbx"))
        {
            var prefab = Load(file.Replace('\\', '/'));
            string part = Path.GetFileNameWithoutExtension(file);
            cache[$"Models/Buildings/b0/0/{part}"] = prefab;
            cache[$"Models/Buildings/a{variant}/0/{part}"] = prefab;
        }
        cache["Models/Paths/p4/track"] = Load(track);
    }

    static void CheckMonorail(string root, Type yard, Type summary, object building, IDictionary cache)
    {
        CacheParts(cache, 1064, "Assets/Paths/p501/track.fbx");
        summary.GetField("variant").SetValue(building,1064);
        object result=yard.GetMethod("Generate").Invoke(Activator.CreateInstance(yard),new[] {building,(object)false});
        var mesh=(Mesh)result.GetType().GetProperty("Mesh").GetValue(result);
        var materials=(Material[])result.GetType().GetProperty("Materials").GetValue(result);
        Require(mesh.vertexCount>5000,"Monorail yard fell back to box");
        Require(Covers(mesh,new Vector2(0,79),BeamLow,BeamHigh),"Missing monorail lead");
        var polygon=new[] {new Vector2(-80,-19),new Vector2(80,-19),new Vector2(80,19),new Vector2(-80,19)};
        Type layout=yard.Assembly.GetType("RailYardLayout");
        var rows=((IEnumerable)layout.GetMethod("PlanRows",PrivateStatic).Invoke(null,new object[] {polygon,new Vector2(80,0),7})).Cast<object>();
        foreach(var row in rows)
        {
            var type=row.GetType();
            if((int)type.GetField("Side").GetValue(row)==0) continue;
            var p0=new Vector2((float)type.GetField("StraightEnd").GetValue(row),(float)type.GetField("V").GetValue(row));
            var p3=(Vector2)type.GetField("Target").GetValue(row);
            var direction=(Vector2)type.GetField("Direction").GetValue(row);
            var p1=p0+Vector2.right*((p3.x-p0.x)*.4f);
            float overlap=(float)layout.GetField("ENTRY_OVERLAP",PrivateStatic).GetRawConstantValue();
            var p2=p3-direction*overlap;
            for(int i=48;i<=96;i++)
            {
                float t=i/96f, a=1-t;
                var p=a*a*a*p0+3*a*a*t*p1+3*a*t*t*p2+t*t*t*p3;
                Require(Covers(mesh,new Vector2(-p.y,p.x),BeamLow,BeamHigh),"Gap in monorail merging guideway at "+p);
            }
        }
        var old=GameObject.Find("RailYard"); if(old!=null) UnityEngine.Object.DestroyImmediate(old);
        Render(root,mesh,materials,"monorail-yard");
        CheckMovedMeshes(yard.Assembly,yard,summary,building,root,"monorail-yard-edge",BeamLow,BeamHigh);
    }

    // The shed, the berths, and the washing machine keep clear of the tracks they do not belong to, and the shed stays off the trunk.
    static void CheckYard(Type layout)
    {
        Func<object,string,object> member=(o,name)=>o.GetType().GetProperty(name)?.GetValue(o)??o.GetType().GetField(name)?.GetValue(o);
        foreach (var (size,lead,front) in new[] { (new Vector2(180,40),0f,false),(new Vector2(90,30),0f,false),(new Vector2(30,110),1.75f,true) })
        {
            var site=new[] { new Vector2(-size.x/2,-size.y/2),new Vector2(size.x/2,-size.y/2),new Vector2(size.x/2,size.y/2),new Vector2(-size.x/2,size.y/2) };
            Vector2 terminal=front ? (site[0]+site[1])/2 : (site[1]+site[2])/2;
            object plan=layout.GetMethod("Create").Invoke(null,new object[] { site,terminal,terminal,lead,.3f,true });
            var rows=((IEnumerable)member(plan,"Rows")).Cast<object>().ToArray();
            Require(member(plan,"Shed")!=null&&member(plan,"Washer")!=null,"Standard yard lacks its shed or washing machine: "+size);
            Require(rows.Where(row=>(bool)member(row,"InShed")).All(row=>(int)member(row,"Side")!=0),"Shed covers the trunk: "+size);
            var axes=((IEnumerable)layout.GetMethod("LocalAxes").Invoke(plan,null)).Cast<Vector2[]>().ToArray();
            foreach (var berth in ((IEnumerable)member(plan,"Berths")).Cast<object>())
            {
                Vector2 stop=(Vector2)member(berth,"Stop"),exit=(Vector2)member(berth,"Exit");
                int own=Array.FindIndex(rows,row=>Mathf.Abs((float)member(row,"V")-stop.y)<.01f);
                Vector2 end=(Vector2)layout.GetMethod("ToLocal").Invoke(plan,new object[] { exit });
                for (int i=0;i<rows.Length;i++)
                    if (i!=own) for (int k=1;k<axes[i].Length;k++) Require(Distance(end,axes[i][k-1],axes[i][k])>3f,"Berth fouls a neighboring track: "+size);
            }
        }
    }

    static float Distance(Vector2 p,Vector2 a,Vector2 b)
        => Vector2.Distance(p,a+(b-a)*Mathf.Clamp01(Vector2.Dot(p-a,b-a)/Mathf.Max((b-a).sqrMagnitude,1e-6f)));

    static void CheckSecondLead(Type layout)
    {
        var polygon=new[] {new Vector2(-80,-19),new Vector2(80,-19),new Vector2(80,19),new Vector2(-80,19)};
        var node=new Vector2(80,0);
        var trunk=new Vector2(80,-1.75f);
        var rows=layout.GetMethod("PlanRows",PrivateStatic).Invoke(null,new object[] {polygon,trunk,7});
        var args=new object[] {polygon,rows,node,trunk,null,null};
        Require((bool)layout.GetMethod("TryPlanSecondLead",PrivateStatic).Invoke(null,args),"Second lead does not fit standard yard");
        Require(Vector2.Distance((Vector2)args[4],new Vector2(80,1.75f))<.001f,"Second lead does not start at terminal track end");
    }

    static void CheckPlan(Type layout)
    {
        var polygon = new[] { new Vector2(-80,-19),new Vector2(80,-19),new Vector2(80,19),new Vector2(-80,19) };
        foreach (float u in new[] { 20f,60f,79f,80f })
        foreach (float v in new[] { -19f,-17f,-8f,-.5f,0f,.5f,8f,17f,19f })
        {
            var node=new Vector2(u,v);
            var rows=((IEnumerable)layout.GetMethod("PlanRows",PrivateStatic).Invoke(null,new object[] { polygon,node,7 })).Cast<object>().ToArray();
            Require(rows.Length>0,"Terminal movement removed the whole yard: "+node);
            Func<object,string,float> scalar=(row,field)=>(float)row.GetType().GetField(field).GetValue(row);
            Func<object,int> side=row=>(int)row.GetType().GetField("Side").GetValue(row);
            var main=rows.Single(row=>side(row)==0);
            Require(Mathf.Abs(scalar(main,"V")-node.y)<.001f,"Central track misses terminal");
            Require(Mathf.Abs(scalar(main,"StraightEnd")-node.x)<.001f,"Central track does not reach terminal");
            if (v==0f) Require(rows.Any(row=>side(row)<0)&&rows.Any(row=>side(row)>0),"Centered terminal lacks two-sided collection");
            foreach (int direction in new[] { -1,1 })
            {
                var group=rows.Where(row=>side(row)==direction).ToArray();
                if (group.Length==0) continue;
                Require(group.Count(row=>(bool)row.GetType().GetField("IsSpine").GetValue(row))==1,"Collector has multiple owners");
                var first=(Vector2)group[0].GetType().GetField("Target").GetValue(group[0]);
                foreach (var row in group)
                {
                    var target=(Vector2)row.GetType().GetField("Target").GetValue(row);
                    var merge=(Vector2)row.GetType().GetField("MergePoint").GetValue(row);
                    var tangent=(Vector2)row.GetType().GetField("Direction").GetValue(row);
                    Require(Vector2.Distance(merge,node)<.001f,"Collector branches after a straight approach instead of at terminal");
                    var delta=target-first;
                    Require(Mathf.Abs(delta.x*tangent.y-delta.y*tangent.x)<.001f,"Merge points are off collector");
                    Require((scalar(row,"V")-node.y)*direction>=(target.y-node.y)*direction
                        && (target.y-node.y)*direction>0 && Mathf.Abs(merge.y-node.y)<.001f,"Collector crosses terminal axis and curves back");
                    Require(merge.x>target.x && target.x>scalar(row,"StraightEnd"),"Collector reverses longitudinal direction");
                }
            }
        }
    }

    // Initial position when the terminal has not loaded. For a rectangular site, use the midpoint of the shorter side (the one with the lower edge index), following the same rule as the backend.
    static void CheckTerminalFallback(Type layout)
    {
        var method=layout.GetMethod("TryGetRectangleShortSideMidpoint",PrivateStatic);
        Func<Vector2[],Vector2?> midpoint=ring=>{
            var args=new object[] { ring,null };
            return (bool)method.Invoke(null,args) ? (Vector2?)args[1] : null;
        };
        Require(midpoint(new[] { new Vector2(19,80),new Vector2(-19,80),new Vector2(-19,-80),new Vector2(19,-80) })==new Vector2(0,80),"Terminal is not on the first short side");
        Require(midpoint(new[] { new Vector2(0,0),new Vector2(60,0),new Vector2(60,40),new Vector2(0,40) })==new Vector2(60,20),"Terminal is not on the short side");
        Require(midpoint(new[] { new Vector2(0,0),new Vector2(30,0),new Vector2(30,30),new Vector2(0,30) })==new Vector2(15,0),"Square does not use side 0");
        Require(midpoint(new[] { new Vector2(0,0),new Vector2(30,0),new Vector2(60,0),new Vector2(60,40),new Vector2(0,40),new Vector2(0,0) })==new Vector2(60,20),"Mid-edge vertex is counted as a corner");
        Require(midpoint(new[] { new Vector2(0,0),new Vector2(60,0),new Vector2(62,40),new Vector2(2,40) })==null,"Parallelogram treated as rectangle");
        Require(midpoint(new[] { new Vector2(0,0),new Vector2(60,0),new Vector2(60,20),new Vector2(30,20),new Vector2(30,40),new Vector2(0,40) })==null,"L-shape treated as rectangle");
    }

    static void CheckMovedMeshes(Assembly assembly,Type yard,Type summary,object building,string root,string previewPrefix,float low,float high)
    {
        var managerType=assembly.GetType("PathManager");
        var go=new GameObject("TerminalMoveQA");
        var manager=go.AddComponent(managerType);
        var cache=(IDictionary)managerType.GetField("nodeDataCache",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(manager);
        var nodeType=assembly.GetType("NodeData");
        summary.GetField("depot_node_id").SetValue(building,1);
        foreach (var pos in new[] { new Vector3(.5f,0,80),new Vector3(-.5f,0,79),new Vector3(8,0,75),new Vector3(-17,0,70),new Vector3(0,0,-75),new Vector3(-17,0,80) })
        {
            var node=Activator.CreateInstance(nodeType);
            nodeType.GetField("node_id").SetValue(node,1);
            nodeType.GetField("position").SetValue(node,new[] {pos.x,pos.y,pos.z});
            cache[1]=node;
            var result=yard.GetMethod("Generate").Invoke(Activator.CreateInstance(yard),new[] { building,(object)false });
            var mesh=(Mesh)result.GetType().GetProperty("Mesh").GetValue(result);
            Require(mesh.vertexCount>5000,"Moved terminal produced a white box: "+pos);
            float direction=pos.z<0 ? -1f:1f;
            Require(Covers(mesh,new Vector2(pos.x,pos.z-direction*.05f),low,high),"Moved terminal has no track immediately inside entrance: "+pos);
            if (pos.x==-17f && pos.z==80f)
                Render(root,mesh,(Material[])result.GetType().GetProperty("Materials").GetValue(result),previewPrefix);
            UnityEngine.Object.DestroyImmediate(mesh);
            UnityEngine.Object.DestroyImmediate((Mesh)result.GetType().GetProperty("ColliderMesh").GetValue(result));
        }
        UnityEngine.Object.DestroyImmediate(go);
        summary.GetField("depot_node_id").SetValue(building,0);
    }

    // Whether a triangle lying wholly between the two heights covers the point in plan.
    static bool Covers(Mesh mesh, Vector2 p, float low, float high)
    {
        var v = mesh.vertices; var triangles = mesh.triangles;
        Func<Vector2, Vector2, float> cross = (a, b) => a.x*b.y-a.y*b.x;
        for (int i = 0; i < triangles.Length; i += 3) {
            Vector3 va=v[triangles[i]], vb=v[triangles[i+1]], vc=v[triangles[i+2]];
            if (Mathf.Max(va.y, Mathf.Max(vb.y, vc.y)) > high || Mathf.Min(va.y, Mathf.Min(vb.y, vc.y)) < low) continue;
            var a=new Vector2(va.x,va.z); var b=new Vector2(vb.x,vb.z); var c=new Vector2(vc.x,vc.z);
            if (Mathf.Abs(cross(b-a,c-a)) < .00001f) continue;
            float x=cross(b-a,p-a), y=cross(c-b,p-b), z=cross(a-c,p-c);
            if ((x>=0 && y>=0 && z>=0) || (x<=0 && y<=0 && z<=0)) return true;
        }
        return false;
    }

    static void Render(string root, Mesh mesh, Material[] source, string prefix = "rail-yard")
    {
        var go = new GameObject("RailYard"); go.AddComponent<MeshFilter>().sharedMesh=mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = source.Select(m => new Material(Shader.Find("Standard")) {
            color = m != null ? m.color : Color.gray }).ToArray();
        RenderSettings.ambientLight = new Color(.65f,.65f,.65f);
        var light=new GameObject("Sun").AddComponent<Light>(); light.type=LightType.Directional;
        light.transform.rotation=Quaternion.Euler(50,-30,0); light.intensity=1.3f;
        var camera=new GameObject("Camera").AddComponent<Camera>();
        camera.orthographic=true; camera.orthographicSize=90;
        camera.transform.position=new Vector3(90,145,155); camera.transform.LookAt(Vector3.zero);
        camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=new Color(.23f,.30f,.25f);
        Save(camera,root+"/Temp/IntersectionUnityQA/"+prefix+"-preview.png");
        camera.orthographicSize=40;
        camera.transform.position=new Vector3(45,80,110); camera.transform.LookAt(new Vector3(0,0,35));
        Save(camera,root+"/Temp/IntersectionUnityQA/"+prefix+"-throat.png");
        foreach (var material in go.GetComponent<MeshRenderer>().sharedMaterials) UnityEngine.Object.DestroyImmediate(material);
        UnityEngine.Object.DestroyImmediate(go);
        UnityEngine.Object.DestroyImmediate(light.gameObject);
        UnityEngine.Object.DestroyImmediate(camera.gameObject);
    }

    static void Save(Camera camera, string path)
    {
        var rt=new RenderTexture(1400,1100,24); camera.targetTexture=rt; camera.Render(); RenderTexture.active=rt;
        var tex=new Texture2D(1400,1100,TextureFormat.RGB24,false); tex.ReadPixels(new Rect(0,0,1400,1100),0,0); tex.Apply();
        File.WriteAllBytes(path,tex.EncodeToPNG()); RenderTexture.active=null; camera.targetTexture=null;
        UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(tex);
    }
}
