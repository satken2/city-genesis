using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

public static partial class TrafficSignalsQA
{
    static object Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, Any).Invoke(target,args);
    static object Make(string name, params object[] args) => Activator.CreateInstance(asm.GetType(name),args);
    static IList ListOf(string name) => (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(asm.GetType(name)));

    // 踏切を中央に置き、運行時計と車列の両方を進める。列車とバスは分速ではなく秒単位の走行プロファイルを渡す。
    static void ExerciseTraffic(GameObject scene, IList paths, object result, object layout)
    {
        Component Manager(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(scene.transform,false);
            var type = asm.GetType(name);
            var component = go.AddComponent(type);
            type.GetProperty("Instance",Any)?.SetValue(null,component);
            return component;
        }
        var pathManager = Manager("PathManager");
        var cars = Manager("VehicleManager");
        var walkers = Manager("PedestrianManager");
        var transit = Manager("TransitVehicleManager");
        Set(cars,"pathManager",pathManager);
        Set(walkers,"pathManager",pathManager);
        Set(transit,"paths",pathManager);
        var node = scene.transform.Find("NodeMesh_1").gameObject;
        ((IDictionary)Get(pathManager,"nodeIntersectionMeshes"))[Node] = node;
        var owner = node.AddComponent(asm.GetType("IntersectionMeshOwner"));
        Set(owner,"LevelCrossing",layout);
        var geo = Make("TransitRouteGeometry",pathManager);
        Set(transit,"routeGeometry",geo);
        var cuts = (IDictionary)Get(result,"ConnectionPoints");
        object Line(Vector3 a,Vector3 b) => Make("VehiclePolyline", new object[]{new[]{a,b}});
        foreach (var path in paths)
        {
            int id = (int)Get(path,"path_id");
            Set(path,"path_traffic",new Dictionary<string,float>{{"10",100}});
            Call(pathManager,"SavePathToCache",path);
            var g = Activator.CreateInstance(geo.GetType().GetNestedType("Geometry",Any));
            var cut = (Vector3)cuts[id];
            bool reverse = id==2;
            float length = id >= 3 ? 400 : 200;
            var center = Vector3.up*.1f;
            var outer = center + (cut-center).normalized*length;
            var trimmed = reverse ? Line(outer,cut) : Line(cut,outer);
            var lane = Make("RoadLaneLayout",12f,2.5f,.5f,0f,2,0);
            Set(g,"data",path); Set(g,"rail",id>=3);
            Set(g,"full",reverse ? Line(outer,center) : Line(center,outer));
            Set(g,"trimmed",trimmed); Set(g,"lanes",lane);
            Set(g,"trimStart",reverse ? 0f : (cut-center).magnitude);
            Set(g,"trimEnd",reverse ? length-(cut-center).magnitude : length);
            ((IDictionary)Get(geo,"geometry"))[id]=g;
            if (id>=3) continue;
            var road = Activator.CreateInstance(cars.GetType().GetNestedType("Road",Any));
            Set(road,"data",path); Set(road,"line",trimmed); Set(road,"lanes",lane);
            ((IDictionary)Get(cars,"roads"))[id]=road;
            var walk = Activator.CreateInstance(walkers.GetType().GetNestedType("Walk",Any));
            Set(walk,"data",path); Set(walk,"line",trimmed); Set(walk,"inner",4f); Set(walk,"outer",5f); Set(walk,"surface",.27f);
            ((IDictionary)Get(walkers,"walks"))[id]=walk;
            Set(g,"offset",1.625f);
        }
        Call(geo,"ReadRailConnectors",Node);
        var store = asm.GetType("MasterDataStore").GetProperty("Instance").GetValue(null);
        var routes = ListOf("GeneratedModels.TransitLineSummary");
        foreach (bool rail in new[]{true,false})
        {
            int variant=rail ? 1002 : 1001;
            var master=Make("MasterDataStore+TransitMasterItem");
            Set(master,"vehicle_type",rail?20:12); Set(master,"transit_path_id",variant);
            ((IDictionary)Get(store,"transitMasterById"))[variant]=master;
            var line=Make("GeneratedModels.TransitLineSummary");
            Set(line,"path_variant",variant); Set(line,"line_agent_id",variant); Set(line,"status",1);
            Set(line,"length_per_vehicle",rail?20f:10f);
            Set(line,"cars_per_train",rail?2:1); Set(line,"vehicle_count",rail?2:1);
            Set(line,"vehicle_model",0);
            var journey=Make("GeneratedModels.TransitJourney");
            var steps=ListOf("GeneratedModels.TransitMotionStep");
            foreach (int path in rail?new[]{3,4}:new[]{1,2})
            {
                var step=Make("GeneratedModels.TransitMotionStep");
                Set(step,"path_id",path); Set(step,"from_fraction",1f); Set(step,"to_fraction",0f);
                if (path==4) { Set(step,"from_fraction",0f); Set(step,"to_fraction",1f); }
                Set(step,"length_m",rail?400f:200f);
                Set(step,"start_speed_mps",rail?10f:6f); Set(step,"end_speed_mps",rail?10f:6f);
                Set(step,"duration_seconds",rail?40d:200d/6);
                steps.Add(step);
            }
            Set(journey,"steps",steps); Set(journey,"turnback",true);
            var journeys=ListOf("GeneratedModels.TransitJourney"); journeys.Add(journey);
            Set(line,"journeys",journeys); routes.Add(line);
        }
        Call(transit,"RebuildLines",routes);
        Call(transit,"RefreshCrossings");
        var lines=(IList)Get(transit,"lines");
        var gate=((IDictionary)Get(transit,"crossings"))[Node];
        Check(gate != null && lines.Count==2, "crossing route index");
        CheckCycle(gate);
        var roadIn=((IDictionary)Get(cars,"roads"))[1];
        var lineIn=Get(roadIn,"line");
        var actors=(IList)Get(cars,"active");
        object Car(float s)
        {
            var car=Make("Vehicle");
            var go=(GameObject)asm.GetType("VehicleModelResolver").GetMethod("CreateInstance").Invoke(null,new object[]{10,0,scene.transform});
            go.SetActive(true);
            Set(car,"go",go); Set(car,"vehicleType",10); Set(car,"speed",8f); Set(car,"age",120f);
            Call(car,"SetPath",1,lineIn,false,s);
            Call(cars,"SetLane",car,roadIn,false); Call(cars,"SetMotion",car,0f);
            actors.Add(car);
            return car;
        }
        var first=Car(45f);
        var last=Car(85f);
        // 警報がない通常の渋滞でも、停止車の後ろで車間を保つ。前車だけを固定してバスの時計を進める。
        Call(gate,"Begin"); Call(gate,"Apply",0d);
        for (int i=1; i<=240; i++)
        {
            Set(transit,"clock",20+i/30d); Set(transit,"driveDelta",1f/30f);
            Call(transit,"UpdateBuses");
        }
        var queued=((IList)Get(transit,"Buses"))[0];
        float headroom=(float)Get(queued,"Remaining")-(float)Get(first,"s")-7.25f;
        Check(!(bool)Get(gate,"Blocked") && Mathf.Abs(headroom-2f)<.02f && (bool)Get(queued,"Waiting"),
            "bus overtook a stopped car on an open road " + headroom);
        Set(lines[1],"buses",null);
        var person=Make("Pedestrian");
        Call(person,"SetPath",1,lineIn,false,10f); Set(person,"speed",1.15f);
        Set(person,"lateral",-4.4f); Set(person,"side",-1); Set(person,"surface",.27f);
        ((IList)Get(walkers,"active")).Add(person);
        var figure=Object.Instantiate(Resources.Load<GameObject>("Models/Props/pedestrian_0"),scene.transform);
        var bus=(GameObject)asm.GetType("VehicleModelResolver").GetMethod("CreateInstance").Invoke(null,new object[]{12,0,scene.transform});
        bus.SetActive(true);
        asm.GetType("VehicleModelResolver").GetMethod("FitTransitLength").Invoke(null,new object[]{bus,10f});
        var sun=new GameObject("Light").AddComponent<Light>(); sun.transform.SetParent(scene.transform);
        sun.type=LightType.Directional; sun.shadows=LightShadows.Soft; sun.transform.rotation=Quaternion.Euler(40,150,0);
        var cam=new GameObject("Camera").AddComponent<Camera>(); cam.transform.SetParent(scene.transform);
        cam.clearFlags=CameraClearFlags.SolidColor; cam.backgroundColor=new Color(.55f,.66f,.8f); cam.fieldOfView=40;
        cam.transform.position=new Vector3(-29,17,32); cam.transform.LookAt(new Vector3(0,1,14));
        var texture=new RenderTexture(1280,720,24){antiAliasing=4}; cam.targetTexture=texture;
        var pixels=new Texture2D(1280,720,TextureFormat.RGB24,false);
        bool record=Environment.GetEnvironmentVariable("GENESIS_CROSSING_FRAMES")=="1";
        if(record) Directory.CreateDirectory(output+"/frames");
        const int hz=30;
        double held=0;
        for(int tick=0;tick<=50*hz;tick++)
        {
            double now=20+tick/(double)hz;
            Set(transit,"clock",now); Set(transit,"driveDelta",1f/hz);
            Call(transit,"UpdateCrossings"); Call(transit,"UpdateBuses");
            Call(cars,"MoveVehicles",1f/hz,Vector3.zero); Call(walkers,"MovePedestrians",1f/hz,Vector3.zero);
            var motion=((IList)Get(transit,"Buses"))[0];
            float front=(float)Get(first,"s");
            float gap=(float)Get(Get(motion,"Body"),"Gap");
            if(now>=31 && now<43)
            {
                Check(actors.Count==2 && !(bool)Get(first,"fading") && !(bool)Get(last,"fading"),"queue removed " + now);
                Check((bool)Get(gate,"Blocked") && front>3.85f && front<4.05f,"failed car stop " + now+" "+front);
                Check((float)Get(person,"s")>1.6f && !(bool)Get(person,"moving"),"pedestrian crossed barrier " + now);
                Check(gap>1.98f && gap<2.2f && (float)Get(Get(last,"queue"),"Gap")>1.98f,"bus and car order " + now+" "+gap);
                held=(double)Get(motion,"Delay");
            }
            if(tick%2!=0 || (!record && tick!=20*hz)) continue;
            var phase=new List<double>();
            object[] query={1001,phase,0d};
            Call(transit,"TryGetTrainPhases",query);
            Check(Math.Abs(phase[0]-(now-(double)Get(motion,"Delay")))<.001,"passenger clock");
            object[] sample={phase[0],0d,false};
            Call(Get(lines[1],"motion"),"AtTime",sample);
            object[] pose={lines[1],sample[1],sample[1],false,10f,null,null};
            Check((bool)Call(geo,"SampleBus",pose),"bus sample");
            bus.transform.SetPositionAndRotation((Vector3)pose[5],Quaternion.LookRotation((Vector3)pose[6]));
            object[] walkPose={null,null}; Call(person,"Sample",walkPose);
            figure.transform.SetPositionAndRotation((Vector3)walkPose[0],Quaternion.LookRotation((Vector3)walkPose[1]));
            Call(Get(transit,"used"),"Clear"); Call(transit,"DrawLine",lines[0],Vector3.zero); Call(transit,"HideUnused",false);
            if(tick==20*hz) Check(((IDictionary)Get(transit,"visible")).Count==2,"train is missing");
            cam.Render(); RenderTexture.active=texture;
            pixels.ReadPixels(new Rect(0,0,1280,720),0,0); pixels.Apply(); RenderTexture.active=null;
            var png=pixels.EncodeToPNG();
            if(tick==20*hz) File.WriteAllBytes(output+"/level-queue.png",png);
            if(record) File.WriteAllBytes(output+"/frames/"+(tick/2).ToString("D4")+".png",png);
        }
        Check(held>8 && !(bool)Get(gate,"Blocked") && (int)Get(first,"pathId")==2 && (bool)Get(person,"moving"),"reopen and restart " + held);
        var released=((IList)Get(transit,"Buses"))[0];
        Check((int)Get(Get(released,"Lane"),"Path")==2,"bus failed to resume " + Get(released,"Remaining") + " delay=" + Get(released,"Delay"));
        Check((int)Get(last,"pathId")==2 && !(bool)Get(last,"fading"), "car behind bus failed to resume");
        report.Add("bus wait="+held.ToString("F1")+"s");
        cam.targetTexture=null;
        Object.DestroyImmediate(pixels); Object.DestroyImmediate(texture);
        foreach (var m in new[]{cars,transit}) m.GetType().GetProperty("Instance",Any).SetValue(null,null);
    }

    static void CheckCycle(object gate)
    {
        void At(double t,float expected,bool block)
        {
            Call(gate,"Begin"); Call(gate,"Include",t,100d,30d,35d,20d); Call(gate,"Apply",t);
            Check((bool)Get(gate,"Blocked")==block && Mathf.Abs((float)Get(gate,"Closed")-expected)<.001f,"crossing time " + t);
        }
        At(9,0,false); At(11,0,true); At(17.5,.5f,true); At(20,1,true); At(35,1,true); At(37.5,.5f,true); At(40,0,false);
        At(110,0,true);
        foreach (double arrival in new[]{54d,58d})
        for (double t=34; t<arrival; t+=.25)
        {
            Call(gate,"Begin"); Call(gate,"Include",t,100d,30d,35d,20d);
            Call(gate,"Include",t,100d,arrival,arrival+5,20d); Call(gate,"Apply",t);
            Check((float)Get(gate,"Closed")==1f,"second train " + t);
        }
        var layout=Get(gate,"Layout");
        Set(layout,"WalkClearAt",18d);
        At(17,0,true); At(20.5,.5f,true); At(23,1,true);
        Set(layout,"WalkClearAt",double.NegativeInfinity);
        Call(gate,"Begin"); Call(gate,"Include",2d,100d,98d,103d,20d); Call(gate,"Apply",2d);
        Check((float)Get(gate,"Closed")==1f,"tail across period");
    }
}
