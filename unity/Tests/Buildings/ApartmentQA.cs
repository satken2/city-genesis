using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using UnityEngine;

public static partial class RoadsideStoreQA
{
    static Vector2[] Box(float x, float z, float width, float depth) => new[] {
        new Vector2(x,z), new Vector2(x+width,z), new Vector2(x+width,z+depth), new Vector2(x,z+depth) };

    static void Apartments(Vector3 center, Func<Material, Material> offset)
    {
        var layout = assembly.GetType("OpenSpaceLayout");
        var builder = assembly.GetType("OpenSpaceBuildingMeshBuilder");
        var modular = assembly.GetType("ModularBuildingMeshBuilder");
        var utils = assembly.GetType("BuildingMeshUtils");
        const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
        var manager = new GameObject("ParcelManager").AddComponent(assembly.GetType("ParcelManager"));
        var cache = (IDictionary)manager.GetType().GetField("parcelCache", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(manager);
        var land = Activator.CreateInstance(assembly.GetType("GeneratedModels.ParcelSummary"));
        cache[1] = land;
        List<object> Points(Vector2[] ring) => ring.Select(p=>(object)new List<object>{p.x,p.y}).ToList();
        var road = Box(-15,-20,30,40);
        var street = GameObject.CreatePrimitive(PrimitiveType.Cube);
        UnityEngine.Object.DestroyImmediate(street.GetComponent<Collider>());
        street.transform.localScale = new Vector3(120, .1f, 7);
        street.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Custom/DepthOffsetLit")) { color = new Color(.36f,.37f,.39f) };
        var cases = new (string name, Vector2[] lot, Vector2[] body, int minimum)[] {
            ("front", road, Box(-10,-6,20,24), 5),
            ("rear", road, Box(-13,-18,20,24), 5),
            ("compact", Box(-10,-11,20,22), Box(-8.8f,-5.1f,17.6f,15), 3),
            ("side", Box(-20,-12,40,24), Box(-18,-9,24,19), 4),
            ("tight", Box(-8,-8,16,16), Box(-7,-7,14,14), 0),
            ("full", road, road, 0),
            ("trapezoid", new[]{new Vector2(-17,-18),new Vector2(17,-18),new Vector2(13,13),new Vector2(-12,18)},
                new[]{new Vector2(-10,-8),new Vector2(11,-8),new Vector2(7,11),new Vector2(-9,12)}, 3)
        };
        foreach (string prefix in new[] { "a2001", "a2006", "a2007", "a2019" })
        for (int n = 0; n < 1000; n += prefix == "a2001" ? 200 : 250)
        {
            float appearance = (n + 50) / 1000f;
            int floors = prefix == "a2007" ? 10 : 5;
            int shape = prefix == "a2006" ? 3 : 2;
            utils.GetProperty("CurrentDrawLod").SetValue(null, Enum.Parse(assembly.GetType("DrawLod"),"Normal"));
            Require((int)utils.GetMethod("ResolveModelId").Invoke(null,new object[]{prefix,appearance})==n,prefix+"/"+n);
            var parts = new Dictionary<string,GameObject>();
            builder.GetMethod("CollectParts",hidden).Invoke(null,new object[]{prefix,appearance,true,parts,false});
            foreach (var key in new[]{"site_asphalt","site_grass","site_curb","site_paving","site_stop","site_marking","site_tree1","site_car1","site_shrub1"})
                Require(parts.ContainsKey(key),prefix + "/" + n + ": " + key);
            var sizes = parts.ToDictionary(p=>p.Key,p=>Size(p.Value));
            foreach (var c in cases)
            {
                if ((prefix != "a2001" || n != 0) && c.name != "front" && c.name != "rear") continue;
                var name = $"{prefix}-{n}-{c.name}";
                street.transform.position = center + new Vector3(0,-.04f,c.lot[0].y-3.5f);
                var fit = modular.GetMethod("CreateLayout",hidden).Invoke(null,new object[]{c.body,floors,prefix,3f,appearance,1,shape});
                Require(fit != null && Field(fit,"Entrance") != null,name+" entrance");
                var facade = (Vector2[])Field(fit,"Body");
                var entrance = (Bounds)Field(fit,"Entrance");
                fit.GetType().GetMethod("Release").Invoke(fit,null);
                var parcel = c.lot.Skip(2).Concat(c.lot.Take(2)).ToArray();
                var lot = (Vector2[])layout.GetMethod("LotFacingRoad").Invoke(null,new object[]{parcel,c.body});
                var owner = Activator.CreateInstance(assembly.GetType("GeneratedModels.BuildingSummary"));
                void Set(string key, object value) => owner.GetType().GetField(key).SetValue(owner,value);
                Set("agent_id",1);
                Set("parcel_id",1);
                Set("bd_type",1);
                Set("variant",int.Parse(prefix.Substring(1)));
                Set("visual_variant",appearance);
                Set("visual_variant2",.23f);
                Set("center_point",new List<object>{0f,0f});
                Set("polygon",Points(c.body));
                land.GetType().GetField("polygon").SetValue(land,Points(parcel));
                Require(lot[0] == c.lot[0] && lot[1] == c.lot[1], name+" frontage");
                var create = layout.GetMethod("CreateApartmentLot");
                object Plan(float seed) => create.Invoke(null,new object[]{lot,c.body,facade,entrance.size.x,seed,sizes});
                object plan = Plan(.23f);
                var watch = Stopwatch.StartNew();
                for (int i=0; i<8; i++) Plan(.1f*i);
                double ms = watch.Elapsed.TotalMilliseconds / 8;
                var surfaces = ((IEnumerable)Field(plan,"Surfaces")).Cast<object>().ToList();
                var walks = surfaces.Where(x=>(string)Field(x,"Material")=="site_paving").Select(x=>(Vector2[])Field(x,"Polygon")).ToList();
                var all = ((IEnumerable)Field(plan,"Props")).Cast<object>().ToList();
                string Part(object p) => (string)Field(p,"Part");
                Vector2 Pos(object p) => (Vector2)Field(p,"Position");
                var stops = all.Where(p=>Part(p)=="site_stop").ToList();
                if (n==0)
                {
                    Vector2[] Rotate(Vector2[] ring) => ring.Select(p=>new Vector2(.8f*p.x-.6f*p.y,.6f*p.x+.8f*p.y)).ToArray();
                    var turned=create.Invoke(null,new object[]{Rotate(lot),Rotate(c.body),Rotate(facade),entrance.size.x,.23f,sizes});
                    var count=((IEnumerable)Field(turned,"Props")).Cast<object>().Count(p=>Part(p)=="site_stop");
                    Require(count==stops.Count,name+" rotated "+count+" vs "+stops.Count);
                }
                Require(stops.Count>=c.minimum && (c.minimum>0 || stops.Count==0),name+" stalls "+stops.Count);
                Require(surfaces.Count(p=>(string)Field(p,"Material")=="site_marking")==2*stops.Count,name+" lines");
                if(c.name=="rear") Require(stops.All(p=>Pos(p).y>6),name+" rear stalls");
                if(c.name!="full")
                {
                    float x=(facade[0].x+facade[1].x)*.5f;
                    for(float z=lot[0].y+.05f;z<c.body[0].y;z+=.2f)
                        Require(walks.Any(p=>Inside(p,new Vector2(x,z))),name+" approach at "+z);
                }
                foreach(var p in all)
                {
                    Require(Inside(lot,Pos(p)) && !Inside(c.body,Pos(p)) && walks.All(w=>!Inside(w,Pos(p))),name+" "+Part(p)+" "+Pos(p));
                    float use=(float)Field(p,"Use");
                    Require(Part(p).StartsWith("site_car") ? use>0 && use<1 : use==0,name+" operation rate");
                }
                stats.Add($"{name} {stops.Count} stalls, {all.Count(p=>Part(p).StartsWith("site_tree"))} trees, {all.Count} props, {ms:F2} ms/plan");
                if (c.name=="rear" && n!=0) continue;
                foreach (string lod in new[]{"Normal","Close"})
                {
                    utils.GetProperty("CurrentDrawLod").SetValue(null, Enum.Parse(assembly.GetType("DrawLod"),lod));
                    var result = modular.GetMethod("GenerateInternal",hidden).Invoke(null,new object[]{c.body,floors,prefix,3f,appearance,.23f,1,shape,parcel,center,false,true,null,null,null,int.MaxValue,true,owner});
                    var mesh = (Mesh)Field(result,"Mesh");
                    var materials = (Material[])Field(result,"Materials");
                    Require(mesh!=null && mesh.vertexCount>0,name+" "+lod+" mesh");
                    Require(Field(result,"ColliderMesh")!=null,name+" collider");
                    Require(materials.All(m=>m!=null),name+" "+lod+" materials "+string.Join(",",materials.Select(m=>m?.name??"NULL").Distinct()));
                    bool HasMaterial(string key)
                    {
                        var expected = parts[key].GetComponentInChildren<Renderer>().sharedMaterial;
                        return materials.Any(m=>m.name==expected.name && m.shader==expected.shader);
                    }
                    Require(HasMaterial("site_grass"),name+" grass");
                    if(stops.Count>0) Require(HasMaterial("site_asphalt"),name+" asphalt");
                    if(walks.Count>0) Require(HasMaterial("site_paving"),name+" paving");
                    var go=new GameObject(name);
                    go.transform.position=center;
                    go.AddComponent<MeshFilter>().sharedMesh=mesh;
                    go.AddComponent<MeshRenderer>().sharedMaterials=materials.Select(offset).ToArray();
                    var target = center + new Vector3((facade[0].x+facade[1].x)*.5f,1.7f,c.body[0].y);
                    Capture(name+"-"+lod,target,6.5f,16f,18f);
                    if(lod=="Normal") Capture(name,center+Vector3.up*(floors*.75f),Mathf.Max(c.lot.Max(p=>p.magnitude)*.92f, floors*2.6f),41f,c.name=="rear"?208f:23f);
                    UnityEngine.Object.DestroyImmediate(go);
                    UnityEngine.Object.DestroyImmediate(mesh);
                    UnityEngine.Object.DestroyImmediate((Mesh)Field(result,"ColliderMesh"));
                }
            }
        }
    }
}
