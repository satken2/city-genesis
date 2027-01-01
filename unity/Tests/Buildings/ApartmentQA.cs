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

    static void EntranceLots(Vector3 center, Func<Material, Material> offset, Material roadSurface, Material parking, Material grass, int buildingType)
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
        street.GetComponent<Renderer>().sharedMaterial = roadSurface;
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
        var buildings = buildingType == 4
            ? new[] { ("a2003",1,5,20), ("a2008",2,2,1), ("a2009",6,3,20), ("a2017",5,2,1) }
            : buildingType == 16
            ? new[] { ("a2002",2,5,5), ("a2010",6,3,1), ("a2011",10,2,3), ("a2012",10,2,5) }
            : new[] { ("a2001",5,2,20), ("a2006",5,3,20), ("a2007",10,2,4), ("a2019",5,2,4) };
        foreach (var (prefix,stories,shape,appearances) in buildings)
        for (int iAppearance = 0; iAppearance < appearances; iAppearance++)
        {
            int variant = int.Parse(prefix.Substring(1));
            var kind = layout.GetMethod("EntranceKind").Invoke(null,new object[]{buildingType,variant});
            float floorHeight = variant == 2008 ? 4f : buildingType == 1 || variant == 2017 ? 3f : 3.5f;
            float appearance = (iAppearance + .5f) / appearances;
            int n = (int)utils.GetMethod("ResolveModelId").Invoke(null,new object[]{prefix,appearance});
            utils.GetProperty("CurrentDrawLod").SetValue(null, Enum.Parse(assembly.GetType("DrawLod"),"Normal"));
            var ids = (IReadOnlyList<int>)utils.GetMethod("ModelIds").Invoke(null,new object[]{prefix});
            Require(ids.Count==appearances && ids[iAppearance]==n,prefix+"/"+n);
            if (variant == 2006)
            {
                var far = Resources.Load<GameObject>($"Models/Buildings/{prefix}/{n}/far");
                Require(far != null, prefix + "/" + n + " far prefab");
                var renderer = far.GetComponentInChildren<MeshRenderer>();
                var ceil = Resources.Load<GameObject>($"Models/Buildings/{prefix}/{n}/ceil").GetComponentInChildren<MeshRenderer>().sharedMaterial;
                int roof = Array.FindIndex(renderer.sharedMaterials, m => m == ceil);
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                Require(roof >= 0 && roof < mesh.subMeshCount && mesh.GetIndexCount(roof) >= 6, prefix + "/" + n + " far roof");
            }
            var parts = new Dictionary<string,GameObject>();
            builder.GetMethod("CollectParts",hidden).Invoke(null,new object[]{prefix,appearance,true,parts,false});
            foreach (var key in new[]{"site_asphalt","site_grass","site_curb","site_paving","site_stop","site_marking","site_tree1","site_car1","site_shrub1"})
                Require(parts.ContainsKey(key),prefix + "/" + n + ": " + key);
            var sizes = parts.ToDictionary(p=>p.Key,p=>Size(p.Value));
            Require(offset(parts["site_asphalt"].GetComponentInChildren<Renderer>().sharedMaterial) == parking, prefix + " site asphalt");
            Require(offset(parts["site_grass"].GetComponentInChildren<Renderer>().sharedMaterial) == grass, prefix + " site grass");
            var sites = variant == 2008 ? new (string name, Vector2[] lot, Vector2[] body, int minimum)[] {
                ("front", Box(-42,-46,84,92), Box(-34,-14,57,53), 40),
                ("compact", Box(-27,-27,54,54), Box(-24,-18,43,43), 8),
                ("tight", Box(-24,-24,48,48), Box(-23,-22,42,44), 0)
            } : cases;
            foreach (var c in sites)
            {
                // 十分な広さの高層棟と、同じ外観の低層棟を比較する。高層住宅は着陸面が収まらない寸法でも検査する。
                bool tower = c.name == "full" && variant is 2007 or 2010 or 2011 or 2012 or 2019;
                bool narrowTower = c.name == "rear" && variant == 2007;
                if ((prefix != buildings[0].Item1 || n != 0) && variant != 2008 && variant != 2017 && c.name != "front" && c.name != "rear" && !tower) continue;
                int floors = tower ? 20 : narrowTower ? 30 : prefix == "a2002" && c.name == "compact" ? 1 : stories;
                var name = $"{prefix}-{n}-{c.name}";
                street.transform.position = center + new Vector3(0,-.04f,c.lot[0].y-3.5f);
                var fit = modular.GetMethod("CreateLayout",hidden).Invoke(null,new object[]{c.body,floors,prefix,floorHeight,appearance,1,shape});
                // 小規模商店は扉が壁の一部で、独立した玄関を持たない外観がある。
                bool builtIn = variant == 2003 && Resources.Load<GameObject>($"Models/Buildings/{prefix}/{n}/entrance") == null;
                Require((fit != null && Field(fit,"Entrance") != null) != builtIn,name+" entrance");
                var facade = fit == null ? c.body : (Vector2[])Field(fit,"Body");
                float doorWidth = builtIn ? 0 : ((Bounds)Field(fit,"Entrance")).size.x;
                if (fit != null) fit.GetType().GetMethod("Release").Invoke(fit,null);
                var parcel = c.lot.Skip(2).Concat(c.lot.Take(2)).ToArray();
                var lot = (Vector2[])layout.GetMethod("LotFacingRoad").Invoke(null,new object[]{parcel,c.body});
                var owner = Activator.CreateInstance(assembly.GetType("GeneratedModels.BuildingSummary"));
                void Set(string key, object value) => owner.GetType().GetField(key).SetValue(owner,value);
                Set("agent_id",1);
                Set("parcel_id",1);
                Set("bd_type",buildingType);
                Set("variant",variant);
                Set("visual_variant",appearance);
                Set("visual_variant2",.23f);
                Set("center_point",new List<object>{0f,0f});
                Set("polygon",Points(c.body));
                land.GetType().GetField("polygon").SetValue(land,Points(parcel));
                Require(lot[0] == c.lot[0] && lot[1] == c.lot[1], name+" frontage");
                var create = layout.GetMethod("CreateEntranceLot");
                object Plan(float seed) => create.Invoke(null,new object[]{lot,c.body,facade,doorWidth,seed,sizes,kind});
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
                    var turned=create.Invoke(null,new object[]{Rotate(lot),Rotate(c.body),Rotate(facade),doorWidth,.23f,sizes,kind});
                    var count=((IEnumerable)Field(turned,"Props")).Cast<object>().Count(p=>Part(p)=="site_stop");
                    Require(count==stops.Count,name+" rotated "+count+" vs "+stops.Count);
                }
                int minimum = variant == 2017 && c.name == "compact" ? 1 : c.minimum;
                Require(stops.Count>=minimum && (minimum>0 || stops.Count==0),name+" stalls "+stops.Count);
                Require(surfaces.Count(p=>(string)Field(p,"Material")=="site_marking")==2*stops.Count,name+" lines");
                if(c.name=="rear") Require(stops.All(p=>Pos(p).y>6),name+" rear stalls");
                bool Asphalt(float x,float z) => surfaces.Any(s=>(string)Field(s,"Material")=="site_asphalt" &&
                    Inside((Vector2[])Field(s,"Polygon"),new Vector2(x,z)));
                if (c.name=="front" && variant!=2008 && variant!=2017)
                {
                    float side=Asphalt(13,-19)?1:-1;
                    Require(Asphalt(side*11,-19.95f) && !Asphalt(side*11,-19.1f),name+" rounded driveway");
                }
                if(variant==2008 && c.name=="front")
                {
                    Require(stops.Select(p=>Mathf.RoundToInt(Pos(p).y)).Distinct().Count()>=2,name+" multiple rows");
                    Require(Asphalt(29,10) && Asphalt(0,42),name+" ramp access");
                    Require(walks.Any(p=>Inside(p,new Vector2(25,10))),name+" garden shop");
                }
                if(variant==2017 && c.name=="front")
                    foreach(int side in new[]{-1,1})
                        Require(Asphalt(5.3f*side,-19) && Asphalt(5.3f*side,-4),name+" hotel drive");
                if(buildingType!=1 && (c.name=="rear" || c.name=="full"))
                {
                    Vector2 atShop = Vector2.Lerp(facade[0],facade[1],.2f) - Vector2.up*.15f;
                    Require(walks.Any(p=>Inside(p,atShop)),name+" pavement along facade");
                }
                if(c.name!="full")
                {
                    float x=(facade[0].x+facade[1].x)*.5f;
                    float doorZ = variant == 2017 ? facade[0].y : c.body[0].y;
                    for(float z=lot[0].y+.05f;z<doorZ;z+=.2f)
                        Require(walks.Any(p=>Inside(p,new Vector2(x,z))),name+" approach at "+z);
                    if (variant==2009 && n==0)
                        Require(walks.Any(p=>Inside(p,new Vector2(x+4,facade[0].y+.6f))),name+" inset storefront");
                }
                foreach(var p in all)
                {
                    Require(Inside(lot,Pos(p)) && !Inside(c.body,Pos(p)) && walks.All(w=>!Inside(w,Pos(p))),name+" "+Part(p)+" "+Pos(p));
                    float use=(float)Field(p,"Use");
                    Require(Part(p).StartsWith("site_car") ? use>0 && use<1 : use==0,name+" operation rate");
                }
                stats.Add($"{name} {stops.Count} stalls, {all.Count(p=>Part(p).StartsWith("site_tree"))} trees, {all.Count} props, {ms:F2} ms/plan");
                if (c.name=="rear" && n!=0 && !narrowTower) continue;
                foreach (string lod in new[]{"Normal","Close"})
                {
                    utils.GetProperty("CurrentDrawLod").SetValue(null, Enum.Parse(assembly.GetType("DrawLod"),lod));
                    var result = modular.GetMethod("GenerateInternal",hidden).Invoke(null,new object[]{c.body,floors,prefix,floorHeight,appearance,.23f,1,shape,parcel,center,false,true,null,null,null,int.MaxValue,true,owner});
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
                    bool dedicated = variant == 2012 && n <= 400;
                    bool framed = dedicated || (tower && variant != 2019) || narrowTower;
                    int track = Array.FindIndex(materials,m=>m.name=="MAT_ROOF_TRACK");
                    Require((track>=0)==framed,name+" roof selection");
                    if (variant is 2001 or 2006)
                    {
                        int sheet = Array.FindIndex(materials,m=>m.name=="MAT_ROOF_MEMBRANE");
                        Require(sheet>=0 && materials[sheet].mainTexture,name+" apartment waterproofing");
                        float height = floors*floorHeight;
                        var slab = mesh.GetSubMesh(sheet).bounds;
                        Require(slab.center.y>=height-.001f && slab.center.y<=height+.101f && slab.size.y<.01f,name+" apartment roof height");
                        int equipment = Array.FindIndex(materials,m=>m.name=="MAT_ROOF_EQUIPMENT");
                        if (equipment>=0)
                            Require(Mathf.Abs(mesh.GetSubMesh(equipment).bounds.min.y-slab.center.y)<.01f,name+" equipment on membrane");
                        Require(mesh.bounds.max.y>height+1f,name+" apartment rooftop equipment");
                        if (lod=="Close" && c.name=="front")
                            Capture(name+"-roof",center+slab.center,12.4f,49f,-28f);
                    }
                    if (framed)
                    {
                        bool largeRoof = tower && (!dedicated || n == 200);
                        int deck = Array.FindIndex(materials,m=>m.name=="MAT_ROOF_GRATING");
                        int access = Array.FindIndex(materials,m=>m.name=="MAT_ROOF_ACCESS");
                        int pad = Array.FindIndex(materials,m=>m.name=="MAT_ROOF_HELIPAD");
                        int units = Array.FindIndex(materials,m=>m.name=="MAT_ROOF_EQUIPMENT");
                        Require(track>=0 && materials[track].mainTexture && mesh.GetIndexCount(track)<=660,name+" frame and rails");
                        Require(deck>=0 && materials[deck].mainTexture && mesh.GetIndexCount(deck)<=18,name+" service landings");
                        Require(access>=0 && materials[access].mainTexture,name+" rooftop access");
                        Require(units>=0 && materials[units].mainTexture,name+" rooftop equipment");
                        Require((pad>=0)==largeRoof,name+" helipad fit");
                        var frame=mesh.GetSubMesh(track).bounds;
                        float level=mesh.GetSubMesh(deck).bounds.max.y;
                        float rim=floors*floorHeight+((variant,n) switch {
                            (2007,0)=>1.25f, (2007,250)=>.6f, (2007,500)=>.92f, (2007,750)=>2.5f,
                            (2010,0)=>1.1f, (2011,0)=>4.12f, (2011,300)=>1.3f, (2011,600)=>3.7f,
                            (2012,0)=>2.49f, (2012,200)=>3.5f, (2012,400)=>1.2f, (2012,600)=>.9f, (2012,800)=>1f,
                            _=>throw new Exception(name+" unknown parapet")
                        });
                        Require(Mathf.Abs(frame.min.y-floors*floorHeight)<.01f && frame.max.y>level && level>frame.min.y && frame.max.y<=rim,name+" frame inside parapet");
                        Require(Mathf.Abs(mesh.GetSubMesh(access).bounds.min.y-level)<.01f,name+" door on landing");
                        Require(Mathf.Abs(mesh.GetSubMesh(units).bounds.min.y-level)<.01f,name+" equipment on deck");
                        var points=mesh.vertices;
                        float surface=0;
                        foreach (int part in new[]{track,deck})
                        {
                            var idx=mesh.GetTriangles(part);
                            for(int j=0;j<idx.Length;j+=3)
                                surface+=Mathf.Abs(Vector3.Cross(points[idx[j+1]]-points[idx[j]],points[idx[j+2]]-points[idx[j]]).y)*.5f;
                        }
                        Require(surface<.7f*Vector2.Distance(facade[0],facade[1])*Vector2.Distance(facade[1],facade[2]),name+" open frame");
                        var roof=new Vector3(facade.Average(v=>v.x),level,facade.Average(v=>v.y));
                        if(!dedicated || n==200)
                        {
                            var bounds=mesh.GetSubMesh(largeRoof?pad:deck).bounds;
                            Require(Vector2.Distance(new Vector2(bounds.center.x,bounds.center.z),new Vector2(roof.x,roof.z))<.01f,name+" roof center");
                            if(largeRoof) Require(materials[pad].mainTexture && mesh.GetIndexCount(pad)==30 && Mathf.Abs(bounds.min.y-level)<.01f && bounds.max.y<=rim,name+" helipad inside parapet");
                        }
                        if(lod=="Close") Capture(name+"-roof",center+roof,tower?19f:13f,49f,-25f);
                    }
                    if (tower && variant == 2019)
                        Require(!materials.Any(m=>m.name.StartsWith("MAT_ROOF_")),name+" original condominium roof");
                    var target = center + new Vector3((facade[0].x+facade[1].x)*.5f,variant==2008?3.7f:buildingType==16?2.8f:1.7f,c.body[0].y);
                    Capture(name+"-"+lod,target,variant==2008?12f:6.5f,16f,18f);
                    if (name=="a2003-0-front" && lod=="Close")
                    {
                        float side = Asphalt(13,-19) ? 1 : -1;
                        var corner = center + new Vector3(side * 11.15f, .1f, -18.9f);
                        Capture(name+"-driveway",center + new Vector3(side * 6.8f, .85f, -14.4f),4.5f,21f,-28f*side);
                        Capture(name+"-curb",corner,2.7f,31f,-135f*side);
                        Capture(name+"-detail",corner,1.25f,38f,-125f*side);
                    }
                    if(lod=="Normal") Capture(name,center+Vector3.up*(floors*floorHeight*.32f),Mathf.Max(c.lot.Max(p=>p.magnitude)*.92f, floors*floorHeight*.9f),41f,c.name=="rear"?208f:23f);
                    UnityEngine.Object.DestroyImmediate(go);
                    UnityEngine.Object.DestroyImmediate(mesh);
                    UnityEngine.Object.DestroyImmediate((Mesh)Field(result,"ColliderMesh"));
                }
            }
        }
    }
}
