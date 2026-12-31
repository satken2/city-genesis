using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public static partial class VehicleQA
{
    static void VehicleInstanceLods()
    {
        var camera = new GameObject("VehicleLodQA").AddComponent<Camera>();
        try
        {
            camera.fieldOfView = 90;
            var bounds = new Bounds(Vector3.zero, new Vector3(2, 1, 4));
            string Level(float distance)
            {
                var view = New("VehicleModelResolver+InstanceView", camera);
                return Call(view, "Select", bounds, Matrix4x4.Translate(Vector3.forward * distance)).ToString();
            }
            Check(Level(10) == "Close" && Level(30) == "Normal" && Level(100) == "Far", "Perspective vehicle LOD");
            camera.orthographic = true;
            camera.orthographicSize = 10;
            Check(Level(100) == "Close", "Orthographic close-up");
            camera.orthographicSize = 100;
            Check(Level(10) == "Far", "Orthographic distant view");
        }
        finally { UnityEngine.Object.DestroyImmediate(camera.gameObject); }
    }

    static void StreetParking()
    {
        VehicleInstanceLods();
        var owner = new GameObject("ParkingModelsQA").AddComponent(game.GetType("ModelManager"));
        game.GetType("ModelManager").GetProperty("Instance").SetValue(null, owner);
        var manager = new GameObject("ParkingQA").AddComponent(game.GetType("ParkedVehicleManager"));
        var layout = game.GetType("ParkedVehicleLayout");
        var catalog = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(game.GetType("ParkedVehicleLayout+Model")));
        var sources = new List<IDisposable>();
        var templates = new List<GameObject>();
        try
        {
            foreach (int type in new[] { 10, 13, 11 })
            {
                var variants = (IEnumerable)game.GetType("VehicleModelResolver").GetMethod("GetVariants").Invoke(null, new object[] { type });
                foreach (int variant in variants)
                {
                    var template = (GameObject)game.GetType("VehicleModelResolver").GetMethod("CreateInstance").Invoke(null, new object[] { type, variant, owner.transform });
                    templates.Add(template);
                    var render = New("PropRenderModel", template);
                    sources.Add((IDisposable)render);
                    var bounds = (Bounds)Get(render, "bounds");
                    Check(((IList)Get(render, "normal")).Count > 0, "Model extraction empty");
                    int VertexCount(IList parts) => ((Mesh)Get(parts[0], "mesh")).vertexCount;
                    int normal = VertexCount((IList)Get(render, "normal"));
                    int close = VertexCount((IList)render.GetType().GetProperty("close").GetValue(render));
                    int far = VertexCount((IList)Get(render, "far"));
                    Check(close > normal && normal > far, $"Parking LOD vertices {type}/{variant}: {close}, {normal}, {far}");
                    Check(template.transform.Find("VehicleBox_" + type) == null, "Parking uses fallback instead of existing FBX");
                    Near(bounds.center.x, 0, .01f, "Model not centered in width");
                    Near(bounds.center.z, 0, .01f, "Model not centered in length");
                    Near(bounds.min.y, 0, .01f, "Model not grounded");
                    Check(bounds.size.z > bounds.size.x && bounds.size.x > 1, "Model scale or forward axis invalid");
                    var model = New("ParkedVehicleLayout+Model");
                    Set(model, "type", type); Set(model, "variant", variant); Set(model, "size", bounds.size);
                    catalog.Add(model);
                }
            }
            Check(catalog.Count == 18, "Road parking model catalog must reuse all 18 existing car/van/truck variants");
            var count = layout.GetMethod("Count");
            Check((int)count.Invoke(null, new object[] { 0f, 20, 9 }) == 0, "Zero parking creates cars");
            Check((int)count.Invoke(null, new object[] { 7f, 20, 9 }) == 7, "Integer parking changed count");
            Check((int)count.Invoke(null, new object[] { 900f, 20, 9 }) == 20, "Overflow was not capped");
            int fractionSum = 0;
            var mix = new Dictionary<int, int> { {10,0}, {13,0}, {11,0} };
            for (int id = 0; id < 10000; id++)
            {
                fractionSum += (int)count.Invoke(null, new object[] { .25f, 20, id });
                int type = (int)layout.GetMethod("VehicleType").Invoke(null, new object[] { (uint)id });
                mix[type]++;
            }
            Near(fractionSum / 10000f, .25f, .015f, "Fractional roads accumulate a rounding bias");
            Near(mix[10] / 10000f, .6f, .02f, "Private car mix");
            Near(mix[13] / 10000f, .3f, .02f, "Commercial mix");
            Near(mix[11] / 10000f, .1f, .02f, "Truck mix");

            IList Build(object line, int direction = 0, int hand = 0, float width = 12, int lanes = 2, bool repair = false) =>
                (IList)layout.GetMethod("Build").Invoke(null, new object[] { line, 31, width, 2f, 0f, lanes, direction, hand, catalog, repair });
            var flat = Line(Vector3.zero, Vector3.forward * 150);
            var flatSlots = Build(flat);
            Check(flatSlots.Count >= 15, "Single curb has insufficient parking slots");
            var again = Build(flat);
            for (int i = 0; i < flatSlots.Count; i++)
            {
                Check((int)Get(flatSlots[i], "model") == (int)Get(again[i], "model"), "Model reshuffled");
                Near(Vector3.Distance((Vector3)Get(flatSlots[i], "position"), (Vector3)Get(again[i], "position")), 0, 0, "Position reshuffled");
            }
            foreach (int direction in new[] { 0, 1, 2 }) foreach (int hand in new[] { 0, 1 })
            {
                var slots = Build(flat, direction, hand);
                int expectedSide = (hand == 0 ? -1 : 1) * (direction == 2 ? -1 : 1);
                float occupied = 0;
                foreach (var p in slots)
                {
                    int side = (int)Get(p, "side");
                    Check(side == expectedSide, "Two-lane parking uses the opposite side");
                    var position = (Vector3)Get(p, "position");
                    var forward = (Quaternion)Get(p, "rotation") * Vector3.forward;
                    bool expected = direction == 1 || (direction == 0 && side == (hand == 0 ? -1 : 1));
                    Check((forward.z > 0) == expected, "Parking faces against traffic");
                    var size = (Vector3)Get(catalog[(int)Get(p, "model")], "size");
                    occupied = Mathf.Max(occupied, 4f - Mathf.Abs(position.x) + size.x * .5f);
                    Check(Mathf.Abs(position.x) + size.x * .5f <= 4.001f, "Car overlaps sidewalk");
                    Near(4f - Mathf.Abs(position.x) - size.x * .5f, .02f, .001f, "Parking is not at the carriageway edge");
                    Check(position.z - size.z * .5f >= 4.999f && position.z + size.z * .5f <= 145.001f, "Car intrudes into junction setback");
                    Near(position.y, .1f, .001f, "Parking does not use body surface height");
                }
                Check(occupied > 0, "Two-lane street has no parking");
                var lanes = New("RoadLaneLayout", 12f, 2f, .5f, 0f, 2, direction);
                foreach (int standing in new[] { 3, slots.Count })
                {
                    var obstacles = Obstacles(slots, catalog, standing);
                    for (int i = 0; i < 2; i++)
                    {
                        bool along = direction == 0 ? i == 0 : direction == 1;
                        float lane = (float)Call(lanes, "VehicleCenter", direction == 0 ? 0 : i, hand, 1, 1.075f) * (along ? 1 : -1);
                        bool kept = false;
                        for (float s = 0; s <= 150; s += .5f)
                        {
                            float lateral = (float)Call(obstacles, "Avoid", s, lane, 1.075f);
                            Check(Mathf.Abs(lateral) + 1.075f < 4f, "Moving car leaves the carriageway");
                            for (int k = 0; k < standing; k++)
                            {
                                var size = (Vector3)Get(catalog[(int)Get(slots[k], "model")], "size");
                                if (Mathf.Abs((float)Get(slots[k], "distance") - s) > size.z * .5f + 2.25f) continue;
                                Check(lateral * expectedSide + 1.075f < (float)Get(slots[k], "offset") - size.x * .5f - .29f, "Moving car meets parked vehicles");
                            }
                            kept |= Mathf.Abs(lateral - lane) < .001f;
                        }
                        Check(kept || standing > 3, "Traffic never keeps its lane beside parked vehicles");
                    }
                }
                foreach (int countLanes in new[] { 4, 6 })
                {
                    var sides = new HashSet<int>();
                    foreach (var p in Build(flat, direction, hand, lanes: countLanes)) sides.Add((int)Get(p, "side"));
                    Check(sides.Count == 2, "Multi-lane street lost a parking side");
                }
                var single = Build(flat, direction, hand, lanes: 1);
                Check(single.Count > 0, "Single-lane street has no parking");
                foreach (var p in single)
                    Check((int)Get(p, "side") == expectedSide, "Single-lane parking uses the opposite side");
            }
            Check(Build(Line(Vector3.zero, Vector3.forward * 9)).Count == 0, "Short path contains cars");
            Check(Build(flat, width: 5).Count == 0, "Narrow road spills into sidewalk");
            var curve = new Vector3[161];
            for (int i = 0; i < curve.Length; i++)
            {
                float angle = i / 160f * Mathf.PI * .8f;
                curve[i] = new Vector3(45 * Mathf.Cos(angle), i * .025f, 45 * Mathf.Sin(angle));
            }
            var curveLine = Line(curve);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var curveSlots = Build(curveLine);
            timer.Stop(); accessTimings.Add($"Curved road layout: {curveSlots.Count} slots in {timer.Elapsed.TotalMilliseconds:F2} ms");
            Check(curveSlots.Count > 10, "Curve lost all parking");
            for (int i = 0; i < curveSlots.Count; i++)
            {
                var a = curveSlots[i]; var aSize = (Vector3)Get(catalog[(int)Get(a,"model")],"size");
                Check(Mathf.Abs(((Quaternion)Get(a,"rotation") * Vector3.forward).y) > .001f, "Car ignores grade");
                for (int j = i + 1; j < curveSlots.Count; j++)
                {
                    var b = curveSlots[j]; var bSize = (Vector3)Get(catalog[(int)Get(b,"model")],"size");
                    Check(!(bool)layout.GetMethod("Overlaps").Invoke(null,new object[]{a,aSize,b,bSize}), "Cars overlap on inner curve");
                }
            }
            var data = New("GeneratedModels.PathSummary");
            Set(data,"path_type",2); Set(data,"status",2); Set(data,"parked_cars",10f); Set(data,"street_parking_capacity",20f);
            var constants = game.GetType("Constants");
            Set(data,"path_type",constants.GetField("PATH_STREET").GetRawConstantValue());
            Set(data,"status",constants.GetField("STATUS_ACTIVE").GetRawConstantValue());
            Check((bool)Call(manager,"Eligible",data),"Active street is excluded");
            Set(data,"street_parking_capacity",0f);
            Check(!(bool)Call(manager,"Eligible",data),"Zero-capacity road is included");
            Set(data,"street_parking_capacity",20f); Set(data,"parked_cars",0f);
            Check(!(bool)Call(manager,"Eligible",data),"Zero-demand road is included");
            Set(data,"parked_cars",10f); Set(data,"path_type",constants.GetField("PATH_MOTORWAY").GetRawConstantValue());
            Check(!(bool)Call(manager,"Eligible",data),"Motorway is included");
            Check(game.GetType("ConstructionPathSummary").GetField("parked_cars") != null, "Paged/individual path subtype loses parking data");
            Set(data,"path_type",constants.GetField("PATH_STREET").GetRawConstantValue()); Set(data,"parked_cars",0f); Set(data,"under_maintenance",1);
            Check((bool)Call(manager,"Eligible",data),"Street under repair without parked cars is excluded");

            // Roadworks of a street under repair take the same slots: the six models the manager loads, with its weights.
            int repairWork = (int)layout.GetField("RepairWork").GetRawConstantValue();
            foreach (var (name, weight) in new[] { ("construction_patch", 5), ("construction_cones", 3), ("construction_material", 2),
                ("construction_roller", 1), ("construction_excavator", 1), ("construction_paver", 1) })
            {
                var render = New("PropRenderModel", name, false);
                sources.Add((IDisposable)render);
                Check(((IList)Get(render, "normal")).Count > 0, "Roadworks model missing: " + name);
                var bounds = (Bounds)Get(render, "bounds");
                Near(bounds.center.x, 0, .05f, name + " not centered in width");
                Near(bounds.min.y, 0, .05f, name + " not grounded");
                var template = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("Models/Props/" + name), owner.transform);
                template.SetActive(false); templates.Add(template);
                var model = New("ParkedVehicleLayout+Model");
                Set(model, "type", repairWork); Set(model, "weight", weight); Set(model, "size", bounds.size);
                catalog.Add(model);
                accessTimings.Add($"Roadworks model {name}: {bounds.size.x:F2} x {bounds.size.z:F2} x {bounds.size.y:F2} m");
            }
            var afterCatalog = Build(flat);
            for (int i = 0; i < flatSlots.Count; i++)
                Check((int)Get(flatSlots[i], "model") == (int)Get(afterCatalog[i], "model"), "Roadworks models changed the parked vehicles");
            var repairSlots = Build(flat, repair: true);
            Check(repairSlots.Count > 20, "Street under repair has too few roadworks slots: " + repairSlots.Count);
            var used = new Dictionary<int, int>();
            foreach (var p in repairSlots)
            {
                int index = (int)Get(p, "model");
                Check((int)Get(catalog[index], "type") == repairWork, "Vehicle parked on a street under repair");
                var size = (Vector3)Get(catalog[index], "size");
                Check(Mathf.Abs(((Vector3)Get(p, "position")).x) + size.x * .5f <= 4.001f, "Roadworks overlap the sidewalk");
                used[index] = used.TryGetValue(index, out int n) ? n + 1 : 1;
            }
            Check(used.Count >= 4, "Roadworks show too few kinds of models");
            StreetParkingRefresh(manager, catalog, sources);
            Call(manager,"Clear");
            Check(((IDictionary)Get(manager,"roads")).Count==0 && ((IList)Get(manager,"batches")).Count==0,"Session clear retains cars");
            RenderParkingPreview(flatSlots, templates, "parking-preview.png", new Vector3(32,45,18), new Vector3(0,0,61), 36);
            // One car shown every 6 m on its way past a few parked vehicles, and one coming the other way.
            var traffic = new List<object>();
            for (int i = 0; i < 4; i++) traffic.Add(flatSlots[i]);
            var around = Obstacles(flatSlots, catalog, 4);
            foreach (bool along in new[] { true, false })
            {
                var v = New("Vehicle");
                Set(v, "vehicleType", 10); Set(v, "halfWidth", 1.075f); Set(v, "obstacles", around);
                Set(v, "laneOffset", (float)Call(New("RoadLaneLayout",12f,2f,.5f,0f,2,0), "VehicleCenter", 0, 0, 1, 1.075f));
                Call(v, "SetPath", 1, flat, along, 0f);
                for (float s = 6; s < 148; s += along ? 6 : 24)
                {
                    Set(v, "s", s);
                    object[] pose = { null, null };
                    Call(v, "Sample", pose);
                    var car = New("ParkedVehicleLayout+Placement");
                    Set(car, "position", (Vector3)pose[0] + Vector3.up * .1f);
                    Set(car, "rotation", Quaternion.LookRotation((Vector3)pose[1]));
                    Set(car, "model", along ? 1 : 4);
                    traffic.Add(car);
                }
            }
            RenderParkingPreview(traffic, templates, "parking-traffic.png", new Vector3(12,60,60), new Vector3(0,0,75), 45);
            var shown = new List<object>();
            float fill = (float)layout.GetField("RepairFill").GetRawConstantValue();
            for (int i = 0; i < Mathf.CeilToInt(repairSlots.Count * fill); i++) shown.Add(repairSlots[i]);
            RenderParkingPreview(shown, templates, "repair-preview.png", new Vector3(32,45,18), new Vector3(0,0,61), 36);
            RenderParkingPreview(shown, templates, "repair-preview-near.png", new Vector3(22,30,40), new Vector3(0,0,62), 14);
            accessTimings.Add($"Mix over 10,000 seeds: private={mix[10]}, commercial={mix[13]}, truck={mix[11]}");
        }
        finally
        {
            foreach (var model in sources) model.Dispose();
            UnityEngine.Object.DestroyImmediate(manager.gameObject);
            UnityEngine.Object.DestroyImmediate(owner.gameObject);
        }
    }

    /// <summary>What the first vehicles of a layout leave to passing traffic on a road whose carriageway reaches 4 m from the centreline.</summary>
    static object Obstacles(IList slots, IList catalog, int count)
    {
        var item = game.GetType("CurbsideObstacles+Standing");
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(item));
        for (int i = 0; i < count; i++)
        {
            var size = (Vector3)Get(catalog[(int)Get(slots[i], "model")], "size");
            float s = (float)Get(slots[i], "distance");
            list.Add(Activator.CreateInstance(item, (int)Get(slots[i], "side"), s - size.z * .5f, s + size.z * .5f, (float)Get(slots[i], "offset") - size.x * .5f));
        }
        return New("CurbsideObstacles", list, 4f, 0f);
    }

    static void StreetParkingRefresh(Component manager, IList catalog, List<IDisposable> sources)
    {
        var master=new GameObject("ParkingMasterQA").AddComponent(game.GetType("MasterDataStore"));
        game.GetType("MasterDataStore").GetProperty("Instance").SetValue(null, master);
        var paths=new GameObject("ParkingPathsQA").AddComponent(game.GetType("PathManager"));
        var pathObject=new GameObject("Path_7301");
        try
        {
            var item=New("PathMasterItem");Set(item,"width",12f);Set(item,"sidewalk_width",(float?)2f);Set(item,"lanes",2);
            ((IDictionary)Get(master,"pathMasterById"))[7301]=item;
            var data=New("ConstructionPathSummary");Set(data,"path_id",7301);Set(data,"path_variant",7301);Set(data,"version",7);
            Set(data,"width",Get(item,"width")); // Like the core, a path takes its variant's width when created.
            var constants=game.GetType("Constants");
            Set(data,"path_type",constants.GetField("PATH_STREET").GetRawConstantValue());
            Set(data,"status",constants.GetField("STATUS_ACTIVE").GetRawConstantValue());
            Set(data,"start_point",new List<object>{0f,0f,0f});Set(data,"end_point",new List<object>{0f,0f,150f});
            Set(data,"street_parking_capacity",50f);Set(data,"parked_cars",5f);
            ((IDictionary)Get(paths,"pathDataCache"))[7301]=data;
            ((IDictionary)Get(paths,"pathObjectsCache"))[7301]=pathObject;
            ((IDictionary)Get(paths,"pathIdsByCell"))[Vector2Int.zero]=new HashSet<int>{7301};
            Set(manager,"paths",paths);Set(manager,"modelsReady",true);
            Call(manager,"OnEnable");
            // Width from the curb that traffic is kept out of, at its widest.
            float Occupied()
            {
                var obstacles = Call(manager,"Obstacles",7301);
                float width = 0;
                if (obstacles != null) foreach (var row in (IList)Get(obstacles,"rows")) width = Mathf.Max(width, 4f - ((float)Get(row,"Inner") + .3f));
                return width;
            }
            var models=(IList)Get(manager,"models");var renderModels=(IList)Get(manager,"renderModels");
            foreach(var model in catalog)models.Add(model);
            foreach(var model in sources)renderModels.Add(model);
            void Refresh(Vector3 center)
            {
                var work=(IEnumerator)Call(manager,"Refresh",center);
                while(work.MoveNext()){}
            }
            Refresh(Vector3.zero);
            var roads=(IDictionary)Get(manager,"roads");
            Check(roads.Count==1,"Road cache did not receive eligible path");
            var road=roads[7301];var slots=Get(road,"slots");
            Check((int)Get(road,"count")==5 && ((IList)Get(manager,"batches")).Count>0,"Initial parking not drawn");
            float Widest(int count)
            {
                float width = 0;
                for (int i = 0; i < count; i++)
                {
                    var p = ((IList)Get(roads[7301],"slots"))[i];
                    width = Mathf.Max(width, 4f - (float)Get(p,"offset") + ((Vector3)Get(catalog[(int)Get(p,"model")],"size")).x * .5f);
                }
                return width;
            }
            Near(Occupied(), Widest(5), .001f, "Unused parking slots affect driving positions");
            var geometry = New("TransitRouteGeometry", paths);
            var pathList = Array.CreateInstance(game.GetType("GeneratedModels.PathSummary"), 1);
            pathList.SetValue(data, 0);
            Call(geometry, "Refresh", new HashSet<int> { 7301 }, pathList);
            var lanes = New("RoadLaneLayout", 12f, 2f, .5f, 0f, 2, 0);
            var cars = pathObject.AddComponent(game.GetType("VehicleManager"));
            var segment = New("VehicleManager+Road");
            Set(segment, "data", data); Set(segment, "lanes", lanes);
            foreach (bool forward in new[] { true, false })
            {
                var v = New("Vehicle");
                Set(v, "vehicleType", 10); Set(v, "forward", forward);
                Call(cars, "SetLane", v, segment, false);
                var route = ConsistRoute(150, !forward);
                Set(route, "VehicleType", 12);
                Set(((IList)Get(route,"runs"))[0], "path", 7301);
                Near((float)Get(v, "laneOffset"), -1.525f, .001f, "Parked vehicles change the lane of a car");
                Check(ReferenceEquals(Get(v, "obstacles"), Call(manager, "Obstacles", 7301)), "Car does not know the parked vehicles");
                bool kept = false;
                for (float s = 3; s < 147; s++)
                {
                    double at = forward ? s : 150 - s;
                    object[] pose = { route, at, at, forward, 10f, null, null };
                    Check((bool)Call(geometry, "SampleBus", pose), "Bus on street with parking disappeared");
                    float x = ((Vector3)pose[5]).x, lane = forward ? -1.525f : 1.525f;
                    kept |= Mathf.Abs(x - lane) < .001f;
                    for (int i = 0; i < 5; i++)
                    {
                        var p = ((IList)slots)[i];
                        var size = (Vector3)Get(catalog[(int)Get(p, "model")], "size");
                        if (Mathf.Abs((float)Get(p, "distance") - s) > size.z * .5f + 2f) continue;
                        Check((x + lane / 1.525f * 1.25f) * (int)Get(p, "side") < (float)Get(p, "offset") - size.x * .5f, $"Bus meets a parked vehicle at {s}: {x}");
                    }
                }
                Check(kept, "Bus never keeps its lane on a street with parking");
            }
            Near((float)Call(geometry, "GetOffset", 7301), 1.525f, .001f, "Bus turnaround radius includes parking");
            var unchangedBatches=Get(manager,"batches");
            Refresh(Vector3.zero);
            Check(ReferenceEquals(unchangedBatches,Get(manager,"batches")),"Unchanged parking rebuilds GPU batches");
            Set(data,"parked_cars",12f);Refresh(Vector3.zero);
            Check((int)Get(roads[7301],"count")==12,"Same-version epoch parking update ignored");
            Near(Occupied(), Widest(12), .001f, "Parking width did not follow the epoch count");
            Check(ReferenceEquals(slots,Get(roads[7301],"slots")),"Count-only change rebuilt placement");
            Set(item,"lanes",1);Refresh(Vector3.zero);
            Check(!ReferenceEquals(slots,Get(roads[7301],"slots")),"Lane count change retained the previous curb margin");
            Near(Occupied(), Widest(12), .001f, "Parked vehicles on a single-lane street are ignored");
            foreach(var p in (IList)Get(roads[7301],"slots"))
                Check((int)Get(p,"side")==-1,"Single-lane refresh retains parking on both sides");
            Set(item,"lanes",2);Refresh(Vector3.zero);
            Set(data,"parked_cars",0f);Refresh(Vector3.zero);
            Check(roads.Count==0 && ((IList)Get(manager,"batches")).Count==0,"Zero parking retains old vehicles");
            Near(Occupied(), 0, 0, "Zero parking retains a driving offset");
            Set(data,"parked_cars",8f);Refresh(Vector3.zero);
            Check(roads.Count==1,"Parking failed to reappear");
            Set(data,"under_maintenance",1);Set(data,"parked_cars",0f);Refresh(Vector3.zero);
            var works=(IList)Get(roads[7301],"slots");
            Near(Occupied(), 0, 0, "Roadworks are counted as parked vehicles");
            Check((bool)Get(roads[7301],"repair") && works.Count>0 && (int)Get(roads[7301],"count")==Mathf.CeilToInt(works.Count*.5f),"Street under repair does not show roadworks");
            foreach(var p in works)
                Check((int)Get(catalog[(int)Get(p,"model")],"type")==-1,"Vehicle parked on a street under repair");
            Set(data,"under_maintenance",0);Set(data,"parked_cars",8f);Refresh(Vector3.zero);
            Check(!(bool)Get(roads[7301],"repair") && (int)Get(roads[7301],"count")==8,"Parked vehicles did not return after the repair");
            ((IDictionary)Get(paths,"pathDataCache")).Clear();Refresh(Vector3.zero);
            Check(roads.Count==0 && ((IList)Get(manager,"batches")).Count==0,"Deleted road retains cars");
            ((IDictionary)Get(paths,"pathDataCache"))[7301]=data;Refresh(Vector3.zero);
            Call(manager,"Clear");
            Near(Occupied(), 0, 0, "Session clear retains a parking offset");
            Check(roads.Count==0 && ((IList)Get(manager,"batches")).Count==0,"Session clear retains populated batches");
            models.Clear();renderModels.Clear();
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(pathObject);
            UnityEngine.Object.DestroyImmediate(paths.gameObject);
            UnityEngine.Object.DestroyImmediate(master.gameObject);
        }
    }

    static void RenderParkingPreview(IList slots, List<GameObject> templates, string file, Vector3 eye, Vector3 lookAt, float size)
    {
        var root = new GameObject("ParkingPreview");
        var materials = new List<Material>();
        var standard = Shader.Find("Standard");
        Material Material(Color color) { var m = new Material(standard) { color=color }; materials.Add(m); return m; }
        void Box(string name, Vector3 position, Vector3 size, Color color)
        {
            var box=GameObject.CreatePrimitive(PrimitiveType.Cube);box.name=name;box.transform.SetParent(root.transform);
            box.transform.position=position;box.transform.localScale=size;box.GetComponent<Renderer>().sharedMaterial=Material(color);
        }
        Box("road",new Vector3(0,-.15f,75),new Vector3(12,.5f,150),new Color(.16f,.17f,.18f));
        foreach(float x in new[]{-5f,5f})Box("sidewalk",new Vector3(x,.2f,75),new Vector3(2,.2f,150),new Color(.58f,.58f,.55f));
        for(int z=5;z<150;z+=8)Box("line",new Vector3(0,.105f,z),new Vector3(.12f,.01f,3),Color.white);
        foreach(var p in slots)
        {
            var go=UnityEngine.Object.Instantiate(templates[(int)Get(p,"model")],root.transform);
            go.transform.SetPositionAndRotation((Vector3)Get(p,"position"),(Quaternion)Get(p,"rotation"));go.SetActive(true);
            foreach(var renderer in go.GetComponentsInChildren<Renderer>())
            {
                var sourceMaterials=renderer.sharedMaterials;
                for(int i=0;i<sourceMaterials.Length;i++)
                {
                    var sourceMaterial=sourceMaterials[i];
                    sourceMaterials[i]=Material(sourceMaterial.HasProperty("_BaseColor") ? sourceMaterial.GetColor("_BaseColor") : sourceMaterial.color);
                }
                renderer.sharedMaterials=sourceMaterials;
            }
        }
        var light=new GameObject("Light").AddComponent<Light>();light.transform.SetParent(root.transform);light.type=LightType.Directional;light.intensity=1.2f;light.transform.rotation=Quaternion.Euler(45,-30,0);
        var camera=new GameObject("Camera").AddComponent<Camera>();camera.transform.SetParent(root.transform);
        camera.transform.position=eye;camera.transform.LookAt(lookAt);camera.orthographic=true;camera.orthographicSize=size;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.16f,.23f,.19f);
        var target=new RenderTexture(1200,900,24);camera.targetTexture=target;camera.Render();
        var prior=RenderTexture.active;RenderTexture.active=target;
        var image=new Texture2D(1200,900,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1200,900),0,0);image.Apply();
        File.WriteAllBytes(Path.Combine(Directory.GetCurrentDirectory(),file),image.EncodeToPNG());
        RenderTexture.active=prior;camera.targetTexture=null;
        UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(root);
        foreach(var material in materials)UnityEngine.Object.DestroyImmediate(material);
    }
}
