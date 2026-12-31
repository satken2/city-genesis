using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class LodQA
{
    static Assembly source;
    static string root;
    static readonly List<string> results = new List<string>();
    static int checks;
    static LodQaHost host;
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static Type Type(string name) => source.GetType(name, true);
    static object Call(object target, string name, params object[] args) => Invoke(target.GetType().GetMethod(name, Instance), target, args);
    static object Static(string type, string name, params object[] args) => Invoke(Type(type).GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static), null, args);
    // Reflection does not supply optional arguments. As with a C# call, use the default value for trailing optional arguments that were not passed.
    static object Invoke(MethodInfo method, object target, object[] args)
    {
        var parameters = method.GetParameters();
        var filled = new List<object>(args);
        while (filled.Count < parameters.Length && parameters[filled.Count].IsOptional) filled.Add(parameters[filled.Count].DefaultValue);
        return method.Invoke(target, filled.ToArray());
    }
    static FieldInfo FindField(System.Type type, string name)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            var field = current.GetField(name, Instance | BindingFlags.DeclaredOnly);
            if (field != null) return field;
        }
        throw new MissingFieldException(type.FullName, name);
    }
    static object Field(object target, string name) => FindField(target.GetType(), name).GetValue(target);
    static void Set(object target, string name, object value) => FindField(target.GetType(), name).SetValue(target, value);
    static void Check(bool pass, string message) { checks++; if (!pass) throw new Exception(message); }
    static object Lod(int value) => Enum.ToObject(Type("DrawLod"), value);

    static LodQA()
    {
        if (SessionState.GetBool("LodQA.Pending", false)) EditorApplication.delayCall += Start;
    }
    public static void Run()
    {
        var args = Environment.GetCommandLineArgs();
        SessionState.SetString("LodQA.Root", args[Array.IndexOf(args, "-lodSourceRoot")+1]);
        SessionState.SetBool("LodQA.Pending", true);
        EditorApplication.EnterPlaymode();
    }
    static void Start()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.delayCall += Start; return; }
        SessionState.SetBool("LodQA.Pending", false);
        root = SessionState.GetString("LodQA.Root", "");
        AppDomain.CurrentDomain.AssemblyResolve += (o,e) => {
            string name = new AssemblyName(e.Name).Name + ".dll";
            foreach (var dir in new[] { "/Temp/bin/Debug", "/Library/ScriptAssemblies", "/Assets/Plugins" })
                if (File.Exists(root+dir+"/"+name)) return Assembly.LoadFrom(root+dir+"/"+name);
            return null;
        };
        source = Assembly.LoadFrom(root+"/Temp/bin/Debug/Assembly-CSharp.dll");
        host = new GameObject("LodQaHost").AddComponent<LodQaHost>();
        host.Run(Guard(Suite()));
    }
    static IEnumerator Guard(IEnumerator suite)
    {
        var stack = new Stack<IEnumerator>(); stack.Push(suite);
        Exception failure = null;
        while (stack.Count > 0)
        {
            object current = null;
            try
            {
                var top = stack.Peek();
                if (!top.MoveNext()) { stack.Pop(); (top as IDisposable)?.Dispose(); continue; }
                current = top.Current;
            }
            catch (Exception ex) { failure = ex; break; }
            if (current is IEnumerator child) stack.Push(child); else yield return current;
        }
        File.WriteAllText(root+"/Temp/LodRuntimeQA/result.txt", (failure == null ? "PASS" : "FAIL") + $" {checks} checks\n" + string.Join("\n", results) + (failure != null ? "\n"+failure : ""));
        EditorApplication.Exit(failure == null ? 0 : 1);
    }
    static IEnumerator Suite()
    {
        StableSelection();
        BuildingFetchRects();
        BuildingCellIntake();
        yield return BuildingLotCache();
        BuildingAppearance();
        ProjectionAndResidency();
        LargeMapCameraRange();
        yield return OverviewSessionSwitch();
        yield return CityOverviewInterruptedBuild();
        SitePrecomputation();
        yield return CacheLifetime();
        yield return BuildingCameraRoundTrip();
        yield return PendingRenderWork();
        yield return InterruptedPathResponse();
        yield return TerrainFollowReuse();
        yield return MeshBakeLifetime();
        var cameraObject = new GameObject("SchedulerCamera");
        var camera = cameraObject.AddComponent<Camera>();
        camera.orthographic = true;
        Static("LodCamera","Sample",camera,0d,.1f,false);
        camera.transform.position += Vector3.right * .1f;
        Static("LodCamera","Sample",camera,.1d,.1f,false);
        yield return Scheduler();
        yield return SchedulerThroughput();
        Static("LodCamera","Sample",camera,.6d,.1f,false);
        yield return SettledGeneration();
        GenerationBudget();
        Static("LodCamera","Reset");
        Object.Destroy(cameraObject);
        yield return AtomicTerrain();
        yield return BuildingBatches();
        yield return BuildingExterior();
        BuildingDetailRange();
        yield return ViewFirstGeneration();
        yield return RoadSegments();
        yield return RoadSegmentsCameraMoves();
        PathMaterials();
        yield return RoadPresentation();
        TerrainBenchmark();
    }
    static void LargeMapCameraRange()
    {
        string scene = File.ReadAllText(root + "/Assets/Scenes/GameScene.unity");
        Check(!scene.Contains("350f452c666648a438a4323f94d385c8") && !scene.Contains("357068000"),
            "Game scene still references the origin-shifting component");
        Check(source.GetType("FloatingOrigin") == null, "Origin shifting is still available in the runtime");
        var go = new GameObject("LargeMapTerrain"); go.SetActive(false);
        var manager = go.AddComponent(Type("TerrainManager"));
        var previousMainCamera = Camera.main;
        if (previousMainCamera != null) previousMainCamera.enabled = false;
        var cameraObject = new GameObject("LargeMapCamera") { tag = "MainCamera" };
        var camera = cameraObject.AddComponent<Camera>();
        camera.farClipPlane = 4500f;
        try
        {
            Check(Camera.main == camera, "Large map test camera is not the main camera");
            Call(manager, "UpdateCameraClipDistance");
            Check(camera.farClipPlane == 4500f, "Unloaded map changed the camera range");
            foreach (var size in new[] { new Vector2Int(2000, 2000), new Vector2Int(30000, 24000), new Vector2Int(8000, 60000) })
            {
                var settings = Activator.CreateInstance(Type("TerrainSettingsData"));
                Set(settings, "map_width", size.x); Set(settings, "map_height", size.y);
                Set(manager, "terrainSettings", settings);
                foreach (var position in new[] { new Vector3(0, 150, 0), new Vector3(size.x / 2f, 500, -size.y / 2f), new Vector3(-6000, 20000, 8000) })
                {
                    camera.transform.position = position;
                    float previous = camera.farClipPlane;
                    Call(manager, "UpdateCameraClipDistance");
                    Check(camera.transform.position == position, "Map range adjustment moved the camera");
                    Check(camera.farClipPlane >= previous, "Map range adjustment shrank the configured range");
                    foreach (float x in new[] { -size.x / 2f, size.x / 2f })
                    foreach (float z in new[] { -size.y / 2f, size.y / 2f })
                    foreach (float y in new[] { -200f, 1000f })
                        Check(Vector3.Distance(position, new Vector3(x, y, z)) < camera.farClipPlane,
                            $"Large map corner is outside the far clipping range: map={size}, camera={position}, far={camera.farClipPlane}");
                }
            }
        }
        finally
        {
            Object.DestroyImmediate(cameraObject); Object.DestroyImmediate(go);
            if (previousMainCamera != null) previousMainCamera.enabled = true;
        }
        results.Add("Large maps: fixed world coordinates and full terrain clipping range across map sizes, corners and altitude");
    }

    static IEnumerator OverviewSessionSwitch()
    {
        var go = new GameObject("OverviewSessionQA"); go.SetActive(false);
        var manager = go.AddComponent(Type("TerrainManager"));
        Set(manager, "ultraFarLandShader", Shader.Find("Universal Render Pipeline/Lit"));
        Set(manager, "ultraFarGridStep", 100f);
        object Batch() => Activator.CreateInstance(Type("LoadBatch"), Activator.CreateInstance(Type("LodCellSets")), false);
        void Receive(int width, int height, float value, long revision)
        {
            var settings = Activator.CreateInstance(Type("TerrainSettingsData"));
            Set(settings, "map_width", width); Set(settings, "map_height", height);
            Set(manager, "terrainSettings", settings);
            var heights = new float[5,5];
            for (int z=0;z<5;z++) for (int x=0;x<5;x++) heights[z,x] = value;
            Set(manager, "farTerrainHeights", heights); Set(manager, "overviewDataRevision", revision);
        }
        try
        {
            Receive(1000, 1000, .25f, 0);
            yield return Call(manager, "EnsureOverview", 0L, Batch());
            var first = (GameObject)Field(manager, "ultraFarLandObject");
            Check(first != null && (long)Field(manager, "overviewRevision") == 0, "Initial overview did not finish");
            Call(manager, "ClearAllCells");
            Check((long)Field(manager, "overviewRevision") == -1 && (long)Field(manager, "overviewDataRevision") == -1,
                "Session clear retained the previous map's overview revision");

            // Another map also starts at version 0 and is interrupted by camera movement after receiving completes but before the mesh is published.
            Receive(2400, 1600, .3f, 0);
            var batch = Batch();
            var interrupted = (IEnumerator)Call(manager, "EnsureOverview", 0L, batch);
            Check(interrupted.MoveNext(), "New map incorrectly reused the previous map's completed revision");
            var building = (IEnumerator)interrupted.Current;
            Check(building.MoveNext(), "Overview did not enter background generation");
            Call(batch, "Cancel");
            yield return building;
            (building as IDisposable)?.Dispose(); (interrupted as IDisposable)?.Dispose();
            Check(Field(manager, "ultraFarLandObject") == null && (long)Field(manager, "overviewRevision") == -1,
                "Canceled overview was published or marked complete");
            yield return Call(manager, "EnsureOverview", 0L, Batch());
            var second = (GameObject)Field(manager, "ultraFarLandObject");
            var mesh = (Mesh)Field(manager, "ultraFarLandMesh");
            Check(second != null && second.activeSelf && mesh.vertexCount > 0, "Interrupted new map overview did not recover");
            Check(Mathf.Abs(mesh.bounds.size.x - 2400f) < 1f && Mathf.Abs(mesh.bounds.size.z - 1600f) < 1f,
                "Overview recovered with the previous map's dimensions");
            yield return Call(manager, "EnsureOverview", 0L, Batch());
            Check(ReferenceEquals(second, Field(manager, "ultraFarLandObject")), "Completed overview regenerated without a revision change");

            // A tiny land area that contains no grid sample points completes as an empty mesh.
            Static("CoastlineStore", "SetFromGeoJson", Newtonsoft.Json.Linq.JToken.Parse("[[[1,1],[2,1],[2,2],[1,2],[1,1]]]"));
            Receive(2400, 1600, .3f, 1);
            yield return Call(manager, "EnsureOverview", 1L, Batch());
            Check(Field(manager, "ultraFarLandObject") == null && (long)Field(manager, "overviewRevision") == 1,
                "Empty overview retained old land or failed to complete");
            yield return null;
            Check(second == null && mesh == null && first == null, "Replaced overview objects or meshes leaked");
            Static("CoastlineStore", "Clear");

            Receive(1000, 1000, .25f, 2);
            var pending = (IEnumerator)Call(manager, "EnsureOverview", 2L, Batch());
            Check(pending.MoveNext(), "Updated overview did not start");
            building = (IEnumerator)pending.Current;
            Check(building.MoveNext(), "Updated overview did not start background work");
            Call(manager, "ClearAllCells");
            Static("CoastlineStore", "Clear");
            yield return building;
            (building as IDisposable)?.Dispose(); (pending as IDisposable)?.Dispose();
            Check(Field(manager, "ultraFarLandObject") == null && (long)Field(manager, "overviewRevision") == -1,
                "Previous session's background result reappeared after clear");
        }
        finally
        {
            Call(manager, "ClearAllCells");
            if (Field(manager, "ultraFarLandMat") is Material material) Object.Destroy(material);
            Object.Destroy(go);
        }
        results.Add("Overview: same-revision session switch, interrupted generation/resume, map dimensions, empty land and stale-result rejection");
    }

    static IEnumerator CityOverviewInterruptedBuild()
    {
        byte[] IntBytes(params int[] values)
        {
            var bytes = new byte[values.Length * 4];
            Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
            return bytes;
        }
        byte[] FloatBytes(params float[] values)
        {
            var bytes = new byte[values.Length * 4];
            Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
            return bytes;
        }
        object MakeSnapshot(params (int id, int variant, float cx, float cz)[] items)
        {
            int n = items.Length;
            int[] ids = new int[n], variants = new int[n], landmarks = new int[n], floors = new int[n], statuses = new int[n];
            int[] offsets = new int[n + 1];
            float[] centers = new float[n * 2], bases = new float[n], poly = new float[n * 8];
            for (int i = 0; i < n; i++)
            {
                ids[i] = items[i].id;
                variants[i] = items[i].variant;
                floors[i] = 2;
                statuses[i] = 1;
                centers[2 * i] = items[i].cx;
                centers[2 * i + 1] = items[i].cz;
                bases[i] = float.NaN;
                offsets[i + 1] = (i + 1) * 4;
                int p = i * 8;
                poly[p] = -20f; poly[p + 1] = -10f;
                poly[p + 2] = 20f; poly[p + 3] = -10f;
                poly[p + 4] = 20f; poly[p + 5] = 10f;
                poly[p + 6] = -20f; poly[p + 7] = 10f;
            }
            var buildings = Activator.CreateInstance(Type("BuildingOverviewResponse"));
            Set(buildings, "count", n);
            Set(buildings, "agent_id", IntBytes(ids));
            Set(buildings, "variant", IntBytes(variants));
            Set(buildings, "landmark", IntBytes(landmarks));
            Set(buildings, "floors", IntBytes(floors));
            Set(buildings, "status", IntBytes(statuses));
            Set(buildings, "center", FloatBytes(centers));
            Set(buildings, "base", FloatBytes(bases));
            Set(buildings, "polygon_offset", IntBytes(offsets));
            Set(buildings, "polygon", FloatBytes(poly));
            var paths = Activator.CreateInstance(Type("PathOverviewResponse"));
            Set(paths, "count", 0);
            Set(paths, "path_id", IntBytes());
            Set(paths, "path_variant", IntBytes());
            Set(paths, "point_offset", IntBytes(0));
            Set(paths, "points", FloatBytes());
            return Static("CityOverviewManager", "ParseSnapshot", buildings, paths, 1000f, 1L);
        }
        Stopwatch ExpiredWatch()
        {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalMilliseconds <= 1.0) { }
            return watch;
        }

        var go = new GameObject("CityOverviewQA");
        var manager = go.AddComponent(Type("CityOverviewManager"));
        var container = (Transform)Field(manager, "container");
        try
        {
            // セル内の建物が0になって削除された後に、中断中だった生成が再開しても孤児メッシュを作らない。
            Call(manager, "Apply", MakeSnapshot((100, 1101, 50f, 50f)));
            var chunk = Call(manager, "TakeNearestDirtyChunk");
            var building = (IEnumerator)Call(manager, "BuildBuildingChunk", chunk, ExpiredWatch());
            Check(building.MoveNext(), "CityOverview BuildBuildingChunk did not yield at slice budget");
            Call(manager, "Apply", MakeSnapshot());
            while (building.MoveNext()) { }
            (building as IDisposable)?.Dispose();
            Check(container.childCount == 0, "Removed overview cell published an orphaned box after resuming");

            // 一覧が差し替わった(同一ハッシュの)セルでは古い生成を捨てて再生成へ戻す。
            Call(manager, "Apply", MakeSnapshot((100, 1101, 50f, 50f)));
            chunk = Call(manager, "TakeNearestDirtyChunk");
            building = (IEnumerator)Call(manager, "BuildBuildingChunk", chunk, ExpiredWatch());
            Check(building.MoveNext(), "CityOverview BuildBuildingChunk did not yield before snapshot replacement");
            Call(manager, "Apply", MakeSnapshot((100, 1101, 50f, 50f)));
            while (building.MoveNext()) { }
            (building as IDisposable)?.Dispose();
            Check(container.childCount == 0, "Stale overview build published after snapshot replacement");
            Check(((IList)Field(manager, "dirtyChunks")).Count == 1,
                "Interrupted overview cell was not re-queued after snapshot replacement");

            // 生成開始前にセルが削除された場合も即座に打ち切る。
            chunk = Call(manager, "TakeNearestDirtyChunk");
            Call(manager, "Apply", MakeSnapshot());
            building = (IEnumerator)Call(manager, "BuildBuildingChunk", chunk, Stopwatch.StartNew());
            Check(!building.MoveNext(), "Removed overview chunk started building");
            (building as IDisposable)?.Dispose();
            Check(container.childCount == 0, "Removed overview chunk published before first yield");

            // Clear でワーカー停止と残存子の破棄が行われ、その後の再構築も動く。
            Call(manager, "Apply", MakeSnapshot((200, 1101, 50f, 50f)));
            Check(Field(manager, "buildWorker") != null, "Overview buildWorker did not start");
            yield return null;
            yield return null;
            Check(container.childCount == 1, "Overview buildWorker did not publish cell mesh");
            new GameObject("OrphanOverviewBox").transform.SetParent(container, false);
            Call(manager, "Clear");
            Check(Field(manager, "buildWorker") == null, "Clear did not stop overview buildWorker");
            yield return null;
            Check(container.childCount == 0, "Clear left children under CityOverview container");
            Call(manager, "Apply", MakeSnapshot((300, 1101, 50f, 50f)));
            yield return null;
            yield return null;
            Check(container.childCount == 1, "Overview did not rebuild after Clear");
        }
        finally
        {
            Call(manager, "Clear");
            Object.Destroy(go);
        }
        yield return null;
        results.Add("CityOverview: no orphan box on empty-cell sync, stale snapshot re-queue, Clear worker/container cleanup");
    }

    static Delegate SegmentFactory<T>(GameObject parent, Action built)
    {
        return new Func<T, double, double, GameObject>((lod, from, to) => {
            built();
            var go = new GameObject("QA Segment");
            go.AddComponent<MeshRenderer>();
            go.transform.SetParent(parent.transform, false);
            return go;
        });
    }
    static void PathMaterials()
    {
        var rootObject = new GameObject("MaterialRoad");
        var visual = rootObject.AddComponent(Type("VisualModeObject"));
        Set(visual, "objectType", Type("InputObjectType").GetField("PATH").GetValue(null));
        Set(visual, "useChildRenderers", true);
        Set(visual, "ignoreSelfRenderer", true);
        var shader = Shader.Find("Hidden/InternalErrorShader");
        var planned = new Material(shader);
        var original = new Material(shader);
        Set(visual, "plannedMaterial", planned);
        int plannedStatus = (int)Type("Constants").GetField("STATUS_SCHEDULED_CONSTRUCTION").GetValue(null);
        int activeStatus = (int)Type("Constants").GetField("STATUS_ACTIVE").GetValue(null);
        Call(visual, "SetStatus", plannedStatus);
        MeshRenderer AddPart()
        {
            var part = new GameObject("LatePart");
            part.transform.SetParent(rootObject.transform);
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { original, original };
            return renderer;
        }
        var first = AddPart();
        Call(visual, "RefreshMaterials");
        Check(Array.TrueForAll(first.sharedMaterials, mat => mat == planned), "First delayed part did not receive planned material immediately");
        var second = AddPart();
        Call(visual, "RefreshMaterials");
        Check(Array.TrueForAll(second.sharedMaterials, mat => mat == planned), "Additional part kept its original material");
        first.gameObject.SetActive(false);
        Call(visual, "RefreshMaterials");
        first.gameObject.SetActive(true);
        Call(visual, "SetStatus", activeStatus);
        Check(Array.TrueForAll(first.sharedMaterials, mat => mat == original)
            && Array.TrueForAll(second.sharedMaterials, mat => mat == original), "Planned material contaminated originals across refresh or cache reuse");
        Object.Destroy(rootObject); Object.Destroy(planned); Object.Destroy(original);
        results.Add("Path materials: delayed parts, multiple slots and inactive cache restore passed");
    }
    static IEnumerator RoadPresentation()
    {
        var camera = new GameObject("SwapCamera").AddComponent<Camera>(); camera.tag = "MainCamera";
        camera.transform.position = new Vector3(0,10,0);
        var cache = Activator.CreateInstance(Type("RenderObjectCache"), new object[] { 8L * 1024 * 1024 });
        GameObject Candidate(string name)
        {
            var rootObject = new GameObject(name);
            rootObject.AddComponent<MeshRenderer>();
            var identity = rootObject.AddComponent(Type("RenderCacheIdentity")); Set(identity,"key",name);
            object spline = Static("RoadPath", "BuildSpline", rootObject,
                new List<Vector3> { Vector3.zero, new Vector3(256,0,0), new Vector3(512,0,0) }, false);
            var part = rootObject.AddComponent(Type("SplinePartLod"));
            var factory = typeof(LodQA).GetMethod("SegmentFactory", BindingFlags.Static | BindingFlags.NonPublic)
                .MakeGenericMethod(Type("DrawLod")).Invoke(null, new object[] { rootObject, (Action)(() => {}) });
            Call(part,"Configure",spline,8f,0f,0f,false,0,0,8f,false,0d,1d,factory);
            return rootObject;
        }
        var old = new GameObject("VisibleRoad");
        Set(old.AddComponent(Type("RenderCacheIdentity")),"key","old");
        var next = Candidate("PendingRoad");
        Static("PathPresentation","Replace",next,old,cache);
        Check(old.activeSelf && next.GetComponent<MeshRenderer>().forceRenderingOff,"Pending road hid its predecessor or exposed overlapping renderers");
        var latest = Candidate("LatestRoad");
        Static("PathPresentation","Replace",latest,next,cache);
        Check(old.activeSelf && !next.activeSelf,"Repeated replacement lost visible fallback");
        var presentation = latest.GetComponent(Type("PathPresentation"));
        int steps=0;
        while ((bool)Field(presentation,"pending") && steps++<80)
        {
            Check(old.activeSelf && latest.GetComponent<MeshRenderer>().forceRenderingOff,"Road replacement exposed a blank or overlapping frame");
            foreach (var renderer in latest.GetComponentsInChildren<Renderer>())
                Check(renderer.forceRenderingOff,"Newly generated segment overlapped visible fallback");
            yield return null;
        }
        Check(!(bool)Field(presentation,"pending"),"Road replacement never committed");
        Check(!old.activeSelf && !latest.GetComponent<MeshRenderer>().forceRenderingOff,"Completed road failed atomic presentation swap");
        foreach (var renderer in latest.GetComponentsInChildren<Renderer>())
            Check(!renderer.forceRenderingOff,"Completed segment remained hidden");
        var canceled = Candidate("CanceledRoad");
        Static("PathPresentation","Replace",canceled,latest,cache);
        canceled.SetActive(false);
        Check(!latest.activeSelf,"Unloaded pending road left fallback visible");
        yield return null;
        Check(latest == null,"Unloaded pending road leaked fallback");
        Object.Destroy(canceled); Call(cache,"Clear"); Object.Destroy(camera.gameObject);
        yield return null;
        results.Add("Road presentation: old road retained during segmented generation; no overlap, repeated replacement and unload cleanup passed");
    }
    static IEnumerator RoadSegments()
    {
        foreach (var existing in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) Object.DestroyImmediate(existing.gameObject);
        var camera = new GameObject("RoadCamera").AddComponent<Camera>(); camera.tag = "MainCamera";
        camera.transform.position = new Vector3(0,10,0);
        var parent = new GameObject("RoadSections");
        object spline = Static("RoadPath", "BuildSpline", parent,
            new List<Vector3> { Vector3.zero, new Vector3(256,0,0), new Vector3(512,0,0) }, false);
        var component = parent.AddComponent(Type("SplinePartLod"));
        int builds = 0;
        var factory = typeof(LodQA).GetMethod("SegmentFactory", BindingFlags.Static | BindingFlags.NonPublic)
            .MakeGenericMethod(Type("DrawLod")).Invoke(null, new object[] { parent, (Action)(() => builds++) });
        Call(component, "Configure", spline, 8f, 0f, 0f, false, 0, 0, 8f, false, 0d, 1d, factory);
        var segments = (IList)Field(component, "segments");
        Check(segments.Count == 4, "512m road must have four fixed intervals");
        for (int i = 0; i < 24; i++) yield return null;
        var first = (GameObject)Field(segments[0], "shown");
        Check(first != null, "Near road interval was not generated");
        int initialBuilds = builds;
        for (int i = 0; i < 12; i++) yield return null;
        Check(builds == initialBuilds, "Stationary camera regenerated road intervals");
        parent.SetActive(false);
        camera.transform.position = new Vector3(0,5000,0);
        parent.SetActive(true);
        for (int i = 0; i < 24; i++) yield return null;
        Check(Field(segments[0], "shown") == null && !first.activeSelf, "Road worker failed to resume after parking");
        camera.transform.position = new Vector3(0,10,0);
        for (int i = 0; i < 24; i++) yield return null;
        Check(ReferenceEquals(first, Field(segments[0], "shown")), "Returning camera failed to reuse road interval");
        Check((double)Field(segments[0], "from") == 0d && (double)Field(segments[0], "to") == .25d,
            "Camera moved the road interval boundary");
        Object.Destroy(parent); Object.Destroy(camera.gameObject);
        yield return null;
        results.Add("Road intervals: fixed boundaries, stationary reuse, disable/resume and cache return");
    }
    static void StableSelection()
    {
        var type = Type("StableSample`1").MakeGenericType(typeof(int));
        int[] Select(int capacity, bool reverse) {
            object sample = Activator.CreateInstance(type, capacity);
            for (int i = 0; i < 10000; i++) { int value = reverse ? 9999-i : i; Call(sample, "Add", (ulong)((value*7919)%10000), value); }
            return (int[])Call(sample, "ToArray");
        }
        int[] a = Select(50,false), b = Select(50,true), c = Select(100,false);
        for (int i = 0; i < a.Length; i++) Check(a[i] == b[i] && a[i] == c[i], "Stable thinning changed with traversal order or budget");
        results.Add("Stable thinning: 10,000 candidates; order-independent and nested subsets");
    }
    static void BuildingFetchRects()
    {
        List<(Vector2Int min, Vector2Int max)> Split(List<Vector2Int> cells)
        {
            var list = new List<(Vector2Int min, Vector2Int max)>();
            foreach (var rect in (IEnumerable)Static("BuildingManager","SplitFetchRects",cells)) list.Add(((Vector2Int, Vector2Int))rect);
            return list;
        }
        void Exact(string name, List<Vector2Int> cells)
        {
            var rects = Split(cells);
            var wanted = new HashSet<Vector2Int>(cells);
            var covered = new HashSet<Vector2Int>();
            foreach (var (min, max) in rects)
                for (int z = min.y; z <= max.y; z++)
                    for (int x = min.x; x <= max.x; x++)
                    {
                        var cell = new Vector2Int(x, z);
                        Check(covered.Add(cell), $"{name}: fetch rectangles overlap at {cell}");
                        Check(wanted.Contains(cell), $"{name}: fetch rectangle includes unrequested cell {cell}");
                    }
            Check(covered.SetEquals(wanted), $"{name}: fetch rectangles miss requested cells");
        }
        var shapeL = new List<Vector2Int>();
        for (int i = 0; i < 6; i++) { shapeL.Add(new Vector2Int(i, 0)); shapeL.Add(new Vector2Int(0, i + 1)); }
        Exact("L shape", shapeL);
        var arc = new List<Vector2Int>();
        for (int z = 0; z < 5; z++) for (int x = z; x < z + 3; x++) arc.Add(new Vector2Int(x, z));
        Exact("arc", arc);
        Exact("islands", new List<Vector2Int> { new Vector2Int(0,0), new Vector2Int(1,0), new Vector2Int(5,0), new Vector2Int(0,3), new Vector2Int(1,3) });
        Exact("duplicates", new List<Vector2Int> { new Vector2Int(2,2), new Vector2Int(2,2), new Vector2Int(3,2), new Vector2Int(3,3), new Vector2Int(2,3), new Vector2Int(3,3) });
        Check(Split(new List<Vector2Int>()).Count == 0, "Empty fetch produced a rectangle");
        var scattered = new List<Vector2Int>();
        for (int i = 0; i < 13; i++) scattered.Add(new Vector2Int(i * 2, i % 2 * 2));
        var fallback = Split(scattered);
        Check(fallback.Count == 1 && fallback[0].min == new Vector2Int(0,0) && fallback[0].max == new Vector2Int(24,2),
            "Too many fetch rectangles did not fall back to the bounding rectangle");
        results.Add("Building fetch rectangles: L/arc/islands/duplicates covered exactly without overlap; >12 rectangles fall back to bounds");
    }
    static IEnumerator RoadSegmentsCameraMoves()
    {
        var camera = new GameObject("MovingRoadCamera").AddComponent<Camera>(); camera.tag = "MainCamera";
        camera.transform.position = new Vector3(0,10,0);
        var parent = new GameObject("MovingRoadSections");
        object spline = Static("RoadPath", "BuildSpline", parent,
            new List<Vector3> { Vector3.zero, new Vector3(256,0,0), new Vector3(512,0,0) }, false);
        var component = parent.AddComponent(Type("SplinePartLod"));
        int builds = 0;
        var factory = typeof(LodQA).GetMethod("SegmentFactory", BindingFlags.Static | BindingFlags.NonPublic)
            .MakeGenericMethod(Type("DrawLod")).Invoke(null, new object[] { parent, (Action)(() => {
                builds++;
                camera.transform.position = new Vector3(0,5000,0);
            }) });
        Call(component,"Configure",spline,8f,0f,0f,false,0,0,8f,false,0d,1d,factory);
        for (int i=0;i<30;i++) yield return null;
        Check(builds == 1,"Camera moved away during generation but obsolete detailed road intervals were still built");
        foreach (var segment in (IList)Field(component,"segments"))
            Check((int)Field(segment,"lod") == 1,"Road interval failed to converge to current camera LOD");
        Object.Destroy(parent); Object.Destroy(camera.gameObject);
        yield return null;
        results.Add("Moving road generation: pending intervals use current camera and avoid obsolete detail builds");
    }
    static void ProjectionAndResidency()
    {
        var camera = new GameObject("Camera").AddComponent<Camera>(); camera.tag = "MainCamera";
        camera.transform.position = new Vector3(0,600,-600); camera.transform.rotation = Quaternion.Euler(45,0,0);
        object state = Activator.CreateInstance(Type("LodViewState"));
        Check((bool)Call(state,"Update",camera,4f), "Initial view not evaluated");
        Check(!(bool)Call(state,"Update",camera,4f), "Stationary view evaluated repeatedly");
        camera.fieldOfView = 35;
        Check((bool)Call(state,"Update",camera,4f), "FOV-only change was ignored");
        object distanceState = Activator.CreateInstance(Type("LodViewState"));
        Check((bool)Call(distanceState,"UpdatePosition",camera,4f),"Initial distance LOD not evaluated");
        camera.transform.rotation = Quaternion.Euler(30,90,0); camera.fieldOfView = 45;
        Check(!(bool)Call(distanceState,"UpdatePosition",camera,4f),"Rotation/FOV triggered distance-only LOD scan");
        camera.transform.position += Vector3.right * 3f;
        Check(!(bool)Call(distanceState,"UpdatePosition",camera,4f),"Subthreshold movement triggered distance LOD scan");
        camera.transform.position += Vector3.right;
        Check((bool)Call(distanceState,"UpdatePosition",camera,4f),"Accumulated movement was ignored by distance LOD");
        camera.transform.rotation = Quaternion.Euler(45,0,0);
        int Level(float radius, float distance, int current = 1, bool ortho = false) =>
            (int)Static("DrawLodEvaluator","EvaluateBySize",radius,distance,ortho ? 50f : .5f,Lod(current),true,ortho);
        Check(Level(16, 120) == 3 && Level(10, 120) == 2, "Close should depend on projected size beyond 80m");
        Check(Level(100, 700) == 3 && Level(60, 700) == 1, "Distant projection promoted to the wrong level");
        Check(Level(10, 500, 1, true) == 1 && Level(13, 900, 1, true) == 3, "Orthographic level mixed projection and distance");
        Check(Level(.1f, 450) == 2 && Level(25, 451) == 1 && Level(.1f, 550, 2) == 2 && Level(.1f, 551, 2) == 1,
            "Normal LOD distance or hysteresis depends on object size");
        Check(Level(13, 120, 3) == 3 && Level(10, 120, 3) == 2, "Close hysteresis changed");
        camera.transform.SetPositionAndRotation(new Vector3(0,100,0), Quaternion.identity);
        camera.fieldOfView = 60;
        void Sample(double time) => Static("LodCamera","Sample",camera,time,.1f,false);
        int Road(int current = 1) => (int)Static("DrawLodEvaluator","EvaluatePath",40f,120f,Lod(current),true);
        try
        {
            Sample(0);
            Check(Road() == 3 && (int)Static("DrawLodEvaluator","EvaluatePath",8f,120f,Lod(1),true) == 2,"Path close did not use width");
            Check((bool)Static("LodCamera","InView",new Vector3(0,100,100),5f)
                && !(bool)Static("LodCamera","InView",new Vector3(0,100,-100),5f), "Front/back view rejection");
            camera.transform.position += Vector3.right * 25;
            Sample(.1);
            Check(Level(16,120) == 1 && Road() == 1, "Fast camera created detail");
            camera.transform.position += Vector3.right * .1f;
            Sample(.3);
            Check(Level(16,120) == 2 && Road() == 2, "Slow camera promoted a new object to Close");
            Call(state, "UpdateDetail", camera);
            Call(distanceState, "UpdateProjection", camera, 4f);
            Sample(.6);
            Check(Road() == 2 && !(bool)Call(state, "UpdateDetail", camera), "Premature promotion on brief pause");
            Sample(.71);
            Check(Road() == 3 && (bool)Call(state, "UpdateDetail", camera)
                && (bool)Call(distanceState, "UpdateProjection", camera, 4f), "Stationary view did not resume detail generation");
            camera.transform.position += Vector3.right * .1f;
            Sample(.81);
            Check(Level(16,120,3) == 3 && Road(3) == 3, "Small pan demoted existing Close models");
            Check(Level(13,120,3) == 3 && Level(10,120,3) == 2, "Moving view ignored the Close exit threshold");
            Check(Level(16,120,2) == 2 && Road(2) == 2, "Small pan started a new Close model");
            Check((int)Static("DrawLodEvaluator","EvaluateBySize",16f,120f,.5f,Lod(3),false) == 2,
                "Close retention bypassed the candidate limit");
            Sample(1.1);
            Check(Road(3) == 3 && Road(2) == 2, "Brief pause switched Close models");
            Sample(1.22);
            Check(Road(2) == 3, "Close promotion did not resume after the pan");
            camera.transform.rotation = Quaternion.Euler(0, 180, 0);
            Sample(1.32);
            Check(Road() == 1 && (bool)Static("LodCamera","InView",new Vector3(25,100,-100),5f), "Turn failed to refresh view and speed");
            camera.fieldOfView = 30;
            Sample(1.6);
            Check(Road() == 1, "Zoom did not suppress detail");
            float ForestDistance() => (float)Type("ForestRenderer").GetProperty("DetailDistance").GetValue(null);
            Vector3 FastStart() => (Vector3)Type("LodCamera").GetProperty("FastStartPosition").GetValue(null);
            Check(ForestDistance() > 0f && FastStart() == camera.transform.position, "Turn or zoom discarded the nearby forest");
            camera.transform.position += Vector3.right;
            Sample(1.8);
            var panStart = camera.transform.position;
            camera.transform.position += Vector3.right;
            Static("LodCamera","Sample",camera,1.82d,.02f,false);
            Check(Road() == 1 && FastStart() == panStart, "Pan reused the previous forest detail region");
        }
        finally { Static("LodCamera","Reset"); }
        camera.transform.position = new Vector3(0,600,-600); camera.transform.rotation = Quaternion.Euler(45,0,0);
        camera.fieldOfView = 45;
        object sets = Static("LodConfig","CalculateCellSets",Vector2Int.zero,Vector3.zero,camera.transform.position,camera.transform.forward,null,500f,100000,100000);
        var cells = (List<Vector2Int>)Field(sets,"farCells");
        Check(cells.Count > 0 && cells.Count <= 81,"Residency budget exceeded");
        Check(cells.Count == ((List<Vector2Int>)Field(sets,"dynamicCells")).Count,"Tier sets diverged from the single resident set");
        results.Add($"View: zoom-only and orthographic decisions passed; {cells.Count}/81 resident cells");
    }
    static IEnumerator CacheLifetime()
    {
        object cache = Activator.CreateInstance(Type("RenderObjectCache"), 16384L);
        GameObject Create(string key) {
            var go = new GameObject(key); var identity = go.AddComponent(Type("RenderCacheIdentity")); Set(identity,"key",key); return go;
        }
        var a = Create("a"); Call(cache,"Park",a);
        Check(ReferenceEquals(Call(cache,"Take","a"),a),"Cache failed to reuse exact object");
        Call(cache,"Park",a);
        for (int i = 0; i < 6; i++) Call(cache,"Park",Create("b"+i));
        yield return null;
        Check(a == null,"LRU did not destroy evicted object");
        Check((long)cache.GetType().GetProperty("Bytes").GetValue(cache) <= 16384,"Cache byte budget exceeded");
        Call(cache,"Clear"); yield return null;
        Check((long)Type("RenderObjectCache").GetProperty("TotalBytes").GetValue(null) == 0,"Global cache accounting leaked");
        results.Add("Cache: exact reuse, LRU eviction, destruction and global byte accounting passed");
    }
    static IEnumerator BuildingCameraRoundTrip()
    {
        foreach (var existing in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) Object.DestroyImmediate(existing.gameObject);
        var camera = new GameObject("BuildingReturnCamera").AddComponent<Camera>(); camera.tag = "MainCamera";
        camera.transform.position = new Vector3(250, 80, -200);
        var go = new GameObject("BuildingReturnQA"); go.SetActive(false);
        var city = Static("CityDataCache", "Ensure");
        var register = Type("CityDataCache").GetMethod("Register", new[] { Type("GeneratedModels.BuildingSummary") });
        var fade = Type("GraphicsConfig").GetField("BuildingFade");
        object previousFade = fade.GetValue(null);
        var manager = go.AddComponent(Type("BuildingManager"));
        var terrain = go.AddComponent(Type("TerrainManager"));
        Static("Utils", "RegisterTerrainManager", terrain);
        var terrainData = new TerrainData { heightmapResolution = 33, size = new Vector3(500, 100, 500) };
        var tileObject = Terrain.CreateTerrainGameObject(terrainData);
        var tile = tileObject.GetComponent<Terrain>();
        var tiles = (IDictionary)Field(terrain, "terrainTiles");
        var attached = (IDictionary)Field(terrain, "dynamicCellVersions");
        var versions = new Dictionary<Vector2Int, int> { [Vector2Int.zero] = 7 };
        Set(terrain, "cachedCellVersions", versions); Set(terrain, "cellVersionsDirty", false);
        tiles[Vector2Int.zero] = tile; attached[Vector2Int.zero] = 7;
        var loaded = (HashSet<Vector2Int>)Field(manager, "loadedCells");
        loaded.Add(Vector2Int.zero);
        var active = (IDictionary)Field(manager, "buildingObjectsCache");
        var pending = (IDictionary)Field(manager, "deferredDetailBuildings");
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        var summaries = new List<object>();
        var details = new List<GameObject>();
        var meshes = new List<Mesh>();
        object Summary(int id, int floors = 12, int version = 1)
        {
            var data = Activator.CreateInstance(Type("GeneratedModels.BuildingSummary"));
            Set(data, "agent_id", id); Set(data, "version", version); Set(data, "floors", floors); Set(data, "status", 1); Set(data, "variant", 2001);
            Set(data, "center_point", new List<object> { 120f + (id % 16) * 14f, 120f + (id % 8) * 14f });
            Set(data, "polygon", new List<object> { new List<object> { -12f,-12f }, new List<object> { 12f,-12f }, new List<object> { 12f,12f }, new List<object> { -12f,12f } });
            return data;
        }
        try
        {
            // 退避直後の再利用を検査するので、旧メッシュをフェード終了まで画面に残さない。
            fade.SetValue(null, false);
            for (int i = 0; i < 128; i++)
            {
                int id = 81000 + i;
                var data = Summary(id); summaries.Add(data);
                register.Invoke(city, new[] { data });
                Call(manager, "RegisterBuildingDataToCache", data);
                var detail = new GameObject("CachedDetail" + id); details.Add(detail);
                var cp = (List<object>)Field(data, "center_point");
                detail.transform.position = new Vector3((float)cp[0], .01f, (float)cp[1]);
                var mesh = new Mesh(); meshes.Add(mesh);
                mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
                mesh.triangles = new[] { 0,1,2 }; mesh.RecalculateNormals();
                detail.AddComponent<MeshFilter>().sharedMesh = mesh;
                detail.AddComponent<MeshRenderer>().sharedMaterial = material;
                var info = detail.AddComponent(Type("ObjectIdInfo")); Set(info, "id", id); Set(info, "status", 1);
                Set(Static("DrawLodInfo", "Ensure", detail), "drawLod", Lod(2));
                var identity = detail.AddComponent(Type("RenderCacheIdentity"));
                Set(identity, "key", Call(manager, "BuildingRenderKey", data, Lod(2))); Set(identity, "mesh", mesh);
                Call(manager, "RegisterBuildingCell", id, detail.transform.position);
                active[id] = detail;
                long before = (long)Static("RenderObjectCache", "EstimateMeshBytes", mesh);
                var result = Activator.CreateInstance(Type("BuildingMeshResult"), mesh, new[] { material }, null);
                Static("BuildingManager", "ReleaseBuildingCpuCopy", result);
                Check(!mesh.isReadable && (long)Static("RenderObjectCache", "EstimateMeshBytes", mesh) * 2 == before,
                    "Finished display mesh retained its CPU copy or became unaccountable");
            }
            try
            {
                camera.transform.rotation = Quaternion.Euler(0,180,0);
                Static("LodCamera","Sample",camera,0d,.1f,false);
                int Desired() => (int)Call(manager,"DetermineDesiredDrawLod",summaries[0],camera.transform.position,.58f,false);
                Check(Desired() == 1, "Building behind camera requested a new detail mesh");
                camera.transform.rotation = Quaternion.identity;
                Static("LodCamera","Sample",camera,.1d,.1f,false);
                Check(Desired() == 1, "Fast turn generated building details");
                Static("LodCamera","Sample",camera,.6d,.1f,false);
                Check(Desired() == 2, "Turn in place failed to restore building details");

                var previous = camera.transform.position;
                camera.transform.position = details[0].transform.position + new Vector3(0, 20, -100);
                Static("LodCamera","Sample",camera,.7d,.1f,false);
                Static("LodCamera","Sample",camera,1.2d,.1f,false);
                Check(Desired() == 3, "Close building setup failed");
                var info = details[0].GetComponent(Type("DrawLodInfo"));
                Set(info, "drawLod", Lod(3));
                yield return null; // 接写候補の距離順位はフレーム内で共有される。
                camera.transform.position += Vector3.right * .1f;
                Static("LodCamera","Sample",camera,1.3d,.1f,false);
                Call(manager,"ReevaluateBuildingDrawLod",81000,camera.transform.position,.58f,false);
                Check(pending.Count == 0 && ReferenceEquals(active[81000], details[0]) && Desired() == 3,
                    "Small pan queued a replacement for the displayed Close building");
                Set(info, "drawLod", Lod(2));
                camera.transform.position = previous;
            }
            finally { Static("LodCamera","Reset"); }
            string originalKey = (string)Call(manager, "BuildingRenderKey", summaries[0], Lod(2));
            for (int round = 0; round < 3; round++)
            {
                camera.transform.rotation = Quaternion.Euler(0, 180, 0);
                loaded.Remove(Vector2Int.zero); tiles.Remove(Vector2Int.zero); attached.Remove(Vector2Int.zero); tileObject.SetActive(false);
                Check((string)Call(manager, "BuildingRenderKey", summaries[0], Lod(2)) == originalKey,
                    "Unchanged terrain changed the building's content key on camera departure");
                Check((string)Call(manager, "BuildingGenerationKey", summaries[0], Lod(2), originalKey) != originalKey,
                    "Overview-sampled generation was registered as complete terrain geometry");
                Call(manager, "UnloadCell", Vector2Int.zero);
                Call(manager, "EvictDetailedBuilding", 81000);
                Check(active.Contains(81000) && (int)Static("DrawLodInfo", "GetDrawLod", (GameObject)active[81000], Lod(0)) == 1,
                    "Detail cap eviction during unload lost the nearby building preview");
                var worker = (Coroutine)Static("RenderWorkScheduler", "Start", host, Call(manager, "CellUnloadWorker"), "QA.BuildingReturn");
                for (int frame = 0; frame < 180 && ((IDictionary)Field(manager, "pendingUnloadCells")).Count > 0; frame++) yield return null;
                Static("RenderWorkScheduler", "Stop", host, worker);
                Check(active.Count == 128 && pending.Count == 0, "Departure lost known building representations");
                for (int i = 0; i < 128; i++)
                {
                    var preview = (GameObject)active[81000 + i];
                    Check(preview != null && preview.activeSelf && (int)Static("DrawLodInfo", "GetDrawLod", preview, Lod(0)) == 1,
                        "Building vanished instead of retaining a preview");
                }
                camera.transform.rotation = Quaternion.identity;
                Call(manager, "PrepareBuildingRepresentation", summaries[0], true, Lod(2));
                Check(ReferenceEquals(active[81000], details[0]) && Mathf.Abs(details[0].transform.position.y - .01f) < .0001f,
                    "Complete cached geometry was lost or moved to coarse height before terrain returned");
                tileObject.SetActive(true); tiles[Vector2Int.zero] = tile; attached[Vector2Int.zero] = 7; loaded.Add(Vector2Int.zero);
                Check((string)Call(manager, "BuildingGenerationKey", summaries[0], Lod(2), originalKey) == originalKey,
                    "Complete terrain did not use the reusable content key");
                var timer = Stopwatch.StartNew();
                for (int i = 0; i < 128; i++)
                {
                    Call(manager, "PrepareBuildingRepresentation", summaries[i], true, Lod(2));
                    Check(ReferenceEquals(active[81000 + i], details[i]) && details[i].GetComponent<MeshFilter>().sharedMesh == meshes[i],
                        "Return rebuilt or lost the already-generated detail");
                }
                Check(pending.Count == 0, "Cache return entered the heavy generation queue");
                results.Add($"Building return {round + 1}: 128 previews preserved; 128 exact mesh/object restores, 0 detailed rebuild requests; CPU={timer.Elapsed.TotalMilliseconds:F2}ms");
            }
            // 同じ遠景グループの10棟のうち、6棟は順に詳細へ移り、2棟は待機中に遠景へ戻る。
            for (int i = 8; i < 18; i++) Call(manager, "CreateFarBuildingObject", summaries[i]);
            for (int frame = 0; frame < 12; frame++) yield return null;
            MeshRenderer FarRenderer(int i) => ((GameObject)active[81000 + i]).GetComponent<MeshRenderer>();
            var neighbor = FarRenderer(17);
            Check(neighbor.forceRenderingOff, "Far neighbors were not batched before promotion");
            for (int i = 8; i < 16; i++)
                Call(manager, "ReevaluateBuildingDrawLod", 81000 + i, camera.transform.position, .58f, false);
            Check(pending.Count == 8, "Expected eight neighboring buildings to request detail");
            int dissolves = 0;
            for (int i = 8; i < 14; i++)
            {
                bool combined = neighbor.forceRenderingOff;
                Call(manager, "PrepareBuildingRepresentation", summaries[i], true, Lod(2));
                Check(ReferenceEquals(active[81000 + i], details[i]), "Cached promotion failed");
                if (combined && !neighbor.forceRenderingOff) dissolves++;
                for (int frame = 0; frame < 3; frame++) yield return null;
            }
            Check(dissolves <= 1, $"Six promotions dissolved the same neighbor's far batch {dissolves} times");
            Check(neighbor.forceRenderingOff, "Stable neighbors did not return to the far batch");
            for (int i = 14; i < 16; i++)
            {
                var waiting = FarRenderer(i);
                Check(!waiting.forceRenderingOff && waiting.enabled && waiting.gameObject.activeInHierarchy,
                    "Pending preview was rebatched or hidden");
                Check(waiting.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off,
                    "Individual far preview cast a shadow that the batch did not");
                Call(manager, "ReevaluateBuildingDrawLod", 81000 + i, new Vector3(0, 2000, 0), .58f, false);
                Check(ReferenceEquals(FarRenderer(i), waiting), "Canceling a promotion replaced its preview");
            }
            for (int frame = 0; frame < 12; frame++) yield return null;
            Check(pending.Count == 0 && FarRenderer(14).forceRenderingOff && FarRenderer(15).forceRenderingOff,
                "Canceled promotions left individual previews out of the batch");
            results.Add($"Six staggered promotions, neighboring far batch dissolution count = {dissolves}, canceled previews rebatched");
            object statisticsOnly = Summary(81000, 12, 99);
            Call(manager, "PrepareBuildingRepresentation", statisticsOnly, true, Lod(2));
            Check(ReferenceEquals(active[81000], details[0]) && pending.Count == 0, "Statistics-only version change rebuilt geometry");
            versions[Vector2Int.zero] = 8;
            Check((string)Call(manager, "BuildingRenderKey", statisticsOnly, Lod(2)) != originalKey, "Real terrain edit did not invalidate the key");
            Call(manager, "PrepareBuildingRepresentation", statisticsOnly, true, Lod(2));
            Check(ReferenceEquals(active[81000], details[0]) && pending.Contains(81000), "Terrain edit did not keep the shown detail until its queued rebuild");
            versions[Vector2Int.zero] = 7;
            object changedShape = Summary(81001, 13, 2);
            Call(manager, "PrepareBuildingRepresentation", changedShape, true, Lod(2));
            Check(ReferenceEquals(active[81001], details[1]) && pending.Count == 2 && (int)((IDictionary)Field(manager, "buildingVersionCache"))[81001] != 2,
                "Building shape change did not keep the shown detail until its queued rebuild, or recorded the version it does not draw");
            pending.Clear();
            Call(manager, "QueueDeferredDetail", 81002, summaries[2], true, Lod(3));
            var visible = (GameObject)active[81002];
            Call(manager, "CreateFarBuildingObject", summaries[2]);
            Call(manager, "QueueDeferredDetail", 81002, summaries[2], true, Lod(3));
            Call(manager, "PrepareBuildingRepresentation", summaries[2], true, Lod(3));
            Check(ReferenceEquals(active[81002], visible) && pending.Count == 1, "Missing close mesh failed to display cached normal detail first");
            Call(manager, "PrepareBuildingRepresentation", summaries[2], true, Lod(3));
            Check(ReferenceEquals(active[81002], visible) && pending.Count == 1, "Repeated close request replaced available normal detail with a box");
            var unrelated = Summary(81999);
            register.Invoke(city, new[] { unrelated });
            Call(manager, "PrepareBuildingRepresentation", unrelated, true, Lod(2));
            Check(active.Contains(81999) && pending.Contains(81999), "First visit did not show a preview while detail was queued");
            Call(manager, "CreateFarBuildingObject", summaries[3]);
            Call(manager, "QueueDeferredDetail", 81003, summaries[3], true, Lod(2));
            yield return Call(manager, "RestoreDeferredBuildingRepresentations");
            Check(ReferenceEquals(active[81003], details[3]) && !pending.Contains(81003) && pending.Contains(81999),
                "Cached detail waited behind a new building's generation");
            var physicsMesh = new Mesh(); physicsMesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }; physicsMesh.triangles = new[] { 0,1,2 };
            var physicsResult = Activator.CreateInstance(Type("BuildingMeshResult"), physicsMesh, new[] { material }, physicsMesh);
            Static("BuildingManager", "ReleaseBuildingCpuCopy", physicsResult);
            Check(physicsMesh.isReadable, "CPU-copy release broke a mesh used by physics");
            Object.Destroy(physicsMesh);
            camera.transform.position = new Vector3(20000, 80, 0); loaded.Remove(Vector2Int.zero);
            Call(manager, "ParkUnloadedBuilding", 81999, Vector2Int.zero);
            Check(!active.Contains(81999), "Preview outside its bounded radius remained active");
            results.Add("Building cache: tile residency independent key; real terrain/shape edits invalidate; statistics preserve geometry; normal detail before close; first-visit previews; bounded preview range and CPU-copy ownership passed");
        }
        finally
        {
            fade.SetValue(null, previousFade);
            Call(manager, "ClearAllCells");
            Call(city, "Clear");
            Static("Utils", "RegisterTerrainManager", (object)null);
            var batcher = (Component)Type("FarBuildingBatcher").GetField("instance", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            if (batcher != null) Object.Destroy(batcher.gameObject);
            Object.Destroy(tileObject); Object.Destroy(terrainData); Object.Destroy(go); Object.Destroy(camera.gameObject); Object.Destroy(material);
        }
        yield return null;
    }

    static void BuildingCellIntake()
    {
        var go = new GameObject("CellIntakeQA");
        go.SetActive(false);
        var manager = go.AddComponent(Type("BuildingManager"));
        var cache = (Component)Static("CityDataCache", "Ensure");
        var first = Vector2Int.right;
        var cells = new List<Vector2Int> { first, Vector2Int.zero };
        var tiers = Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(Vector2Int), Type("LodTier")));
        var batch = (IEnumerator)Call(manager, "LoadMergedBuildingsAndApplyCells", cells, new HashSet<Vector2Int>(cells),
            new HashSet<Vector2Int> { first }, new List<Vector2Int>(), tiers, new HashSet<Vector2Int>(), 0);
        object Add(int id, float x)
        {
            var data = Activator.CreateInstance(Type("GeneratedModels.BuildingSummary"));
            Set(data, "agent_id", id); Set(data, "center_point", new List<object> { x, 100f });
            Call(Field(cache, "buildings"), "Put", data);
            ((IDictionary)Field(manager, "buildingVersionCache"))[id] = Field(data, "version");
            return data;
        }
        try
        {
            cache.GetType().GetProperty("IsComplete").SetValue(cache, true);
            var near = Add(79001, 500f);
            var later = Add(79002, 100f);
            Add(79003, 1000f);
            var active = (IDictionary)Field(manager, "buildingObjectsCache");
            foreach (int id in new[] { 79001, 79003 })
            {
                var marker = new GameObject("Boundary");
                marker.transform.SetParent(go.transform);
                marker.SetActive(false);
                active[id] = marker;
            }
            Check(batch.MoveNext(), "Missing merged building load");
            var intake = (IEnumerator)batch.Current;
            Check(intake.MoveNext(), "Missing first cell");
            var page = (IEnumerator)intake.Current;
            while (page.MoveNext()) { }
            Check(((GameObject)active[79001]).activeSelf && !((GameObject)active[79003]).activeSelf,
                "Cell must accept only its own side of the shared boundary");
            Check(intake.MoveNext() && (bool)Call(manager, "IsDeferredCellReady", near)
                && (bool)Call(manager, "IsBuildingInDynamicCell", near) && !(bool)Call(manager, "IsDeferredCellReady", later),
                "Detailed generation waited for the entire load or ignored cell priority");
            ((IDisposable)batch).Dispose();
            Check(!(bool)Call(manager, "IsDeferredCellReady", near)
                && ((HashSet<Vector2Int>)Field(manager, "loadedCells")).Count == 0, "Canceled batch left a cell ready");
            results.Add("Building intake: priority, early detail and cancellation passed");
        }
        finally
        {
            ((IDisposable)batch).Dispose();
            Object.DestroyImmediate(cache.gameObject);
            Object.DestroyImmediate(go);
        }
    }

    static IEnumerator BuildingLotCache()
    {
        const string builder = "OpenSpaceBuildingMeshBuilder";
        var data = Activator.CreateInstance(Type("GeneratedModels.BuildingSummary"));
        Set(data, "polygon", new List<object> { new List<object>{0f,0f}, new List<object>{10f,0f},
            new List<object>{10f,10f}, new List<object>{0f,10f} });
        var paths = new Dictionary<string, string>();
        object Entry(int id)
        {
            Set(data, "agent_id", id);
            return Static(builder, "PreparePlan", data, 1, paths, true);
        }
        Static(builder, "ClearPlans");
        var first = Entry(1);
        var second = Entry(2);
        int capacity = (int)Type(builder).GetField("SizedPlanCacheSize", BindingFlags.Static | BindingFlags.NonPublic).GetRawConstantValue();
        for (int i = 3; i <= capacity; i++) Entry(i);
        Check(ReferenceEquals(first, Entry(1)), "Plan cache missed at capacity");
        Entry(capacity + 1);
        Check(ReferenceEquals(first, Entry(1)) && !ReferenceEquals(second, Entry(2)), "Plan cache did not evict only the least recently used entry");
        Call(first, "TryStart");
        Set(data, "visual_variant2", .5f);
        var changed = Entry(1);
        Check(!ReferenceEquals(first, changed), "Changed lot reused a plan with different inputs");
        int frames = 0;
        while (!(bool)first.GetType().GetProperty("Ready", Instance).GetValue(first) && frames++ < 180) yield return null;
        Check(frames < 180 && Call(first, "Resolve") != null && ReferenceEquals(changed, Entry(1)), "Late placement replaced a newer plan");
        Static(builder, "ClearPlans");
        Check(!ReferenceEquals(changed, Entry(1)), "Plan survived a city change");
        Static(builder, "ClearPlans");
        results.Add("Building lot: bounded LRU, worker completion, input change and reset passed");
    }

    static void BuildingAppearance()
    {
        const string renderer = "InstancedPartRenderer";
        var item = Activator.CreateInstance(Type(renderer + "+Instance"));
        var appearance = Type(renderer + "+Appearance");
        string Select(float span, string previous = "Original")
            => Static(renderer, "SelectAppearance", item, span, Enum.Parse(appearance, previous)).ToString();
        Check(Select(500) == "Original", "Non-lot equipment was simplified");
        Set(item, "lotSize", 1.5f);
        Check(Select(250) == "Omitted" && Select(200) == "Original" && Select(200, "Omitted") == "Omitted",
            "Projected size or hysteresis for small lot parts is wrong");
        Check(Select(100, "Omitted") == "Original", "Small lot parts did not return on approach");
        Set(item, "lotSize", 4f);
        Set(item, "parkedCar", true);
        Check(Select(350) == "Palette" && Select(100, "Palette") == "Original",
            "Parked car did not restore the original materials");
        Check(Select(600) == "Omitted" && Select(350, "Omitted") == "Palette",
            "Distant car did not return after zooming in");
        results.Add("Building appearance: size selection, hysteresis, parked car and full detail restoration passed");
    }

    static IEnumerator PendingRenderWork()
    {
        var go = new GameObject("PendingBuildingQA"); go.SetActive(false);
        var manager = go.AddComponent(Type("BuildingManager"));
        var data = Activator.CreateInstance(Type("GeneratedModels.BuildingSummary"));
        Set(data,"agent_id",71001); Set(data,"center_point",new List<object> { 100f,100f });
        var request = Activator.CreateInstance(Type("BuildingManager").GetNestedType("DeferredDetailRequest",BindingFlags.NonPublic),true);
        Set(request,"data",data); Set(request,"drawLod",Lod(2));
        var queue = (IDictionary)Field(manager,"deferredDetailBuildings"); queue[71001] = request;
        ((IDictionary)Field(manager,"buildingDataCache"))[71001] = data;
        var worker = (Coroutine)Static("RenderWorkScheduler","Start",host,Call(manager,"DetailGenerationWorker"),"QA.PendingBuilding");
        for(int i=0;i<10;i++) yield return null;
        Check(queue.Count == 1,"Building request lost before its cell finished loading");
        Check(!(bool)manager.GetType().GetProperty("HasPendingInitialDetails",Instance).GetValue(manager),"Unregistered-cell building request blocked initial load");
        Static("RenderWorkScheduler","Stop",host,worker);
        var outside = Activator.CreateInstance(Type("GeneratedModels.BuildingSummary"));
        Set(outside,"agent_id",71002); Set(outside,"center_point",new List<object> { 100000f,100000f });
        var outsideRequest = Activator.CreateInstance(request.GetType(),true);
        Set(outsideRequest,"data",outside); Set(outsideRequest,"drawLod",Lod(2));
        queue[71002] = outsideRequest;
        Call(manager,"ApplyLodCellChanges",new List<Vector2Int> { Vector2Int.zero },new List<Vector2Int>(),
            Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(Vector2Int),Type("LodTier"))),Field(manager,"staleMarkRevision"));
        Check(queue.Count == 1 && queue.Contains(71001),"Building request outside the registered cells remained queued");
        Check((bool)Call(manager,"IsDeferredCellReady",data),"Loaded cell did not release pending building");
        Check((bool)manager.GetType().GetProperty("HasPendingInitialDetails",Instance).GetValue(manager),"Registered-cell building request did not hold initial load");
        foreach (var existing in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) Object.DestroyImmediate(existing.gameObject);
        var camera = new GameObject("DeferredBuildingCamera").AddComponent<Camera>(); camera.tag = "MainCamera";
        camera.transform.position = new Vector3(0,5000,0);
        var latest = Activator.CreateInstance(Type("GeneratedModels.BuildingSummary"));
        Set(latest,"agent_id",71001); Set(latest,"center_point",new List<object> {100f,100f}); Set(latest,"version",2);
        ((IDictionary)Field(manager,"buildingDataCache"))[71001] = latest;
        var far = new GameObject("DeferredFarBuilding"); far.transform.position = new Vector3(100,0,100);
        Set(Static("DrawLodInfo","Ensure",far),"drawLod",Lod(1));
        Set(far.AddComponent(Type("RenderCacheIdentity")),"key",Call(manager,"BuildingRenderKey",latest,Lod(1)));
        ((IDictionary)Field(manager,"buildingObjectsCache"))[71001] = far;
        Set(manager,"maxDetailedBuildingObjects",0);
        worker = (Coroutine)Static("RenderWorkScheduler","Start",host,Call(manager,"DetailGenerationWorker"),"QA.StaleBuilding");
        for(int i=0;i<10;i++) yield return null;
        Check(queue.Count == 0,"Obsolete detail request remained queued after moving away");
        Check(ReferenceEquals(((IDictionary)Field(manager,"buildingObjectsCache"))[71001],far),"Obsolete detail request replaced an already-correct far object");
        Check((int)((IDictionary)Field(manager,"buildingVersionCache"))[71001] == 2,"Deferred generation used stale building data");
        Static("RenderWorkScheduler","Stop",host,worker);
        Object.Destroy(far); Object.Destroy(camera.gameObject);
        Object.Destroy(go);

        go = new GameObject("PendingPathQA"); go.SetActive(false);
        manager = go.AddComponent(Type("PathManager"));
        var path = Activator.CreateInstance(Type("GeneratedModels.PathSummary"));
        Set(path,"path_id",72001); Set(path,"version",3); Set(path,"follow_terrain",1);
        ((IDictionary)Field(manager,"pathVersionCache"))[72001] = 3;
        Check(!(bool)Call(manager,"HasPathRepresentation",path),"Received version hid a road with no generated object");
        var representation = new GameObject("Path_72001");
        ((IDictionary)Field(manager,"pathObjectsCache"))[72001] = representation;
        Check((bool)Call(manager,"HasPathRepresentation",path),"Completed road was not recognized");
        var emptyCells = new List<Vector2Int>(); var emptySet = new HashSet<Vector2Int>();
        var lodUpdates = Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(Vector2Int),Type("LodTier")));
        var batch = (IEnumerator)Call(manager,"LoadMergedPathsAndNodesAndApplyCells",emptyCells,emptySet,emptySet,emptyCells,lodUpdates,emptyCells,emptyCells);
        Check(batch.MoveNext() && (bool)Field(manager,"isLodPathBatchActive"),"Road batch did not enter its loading state");
        (batch as IDisposable)?.Dispose();
        Check(!(bool)Field(manager,"isLodPathBatchActive"),"Canceled road batch left terrain follow-up blocked");
        Object.Destroy(representation); Object.Destroy(go);
        yield return null;
        results.Add("Pending render work: unloaded-cell building request retained without blocking initial load; out-of-set request dropped on apply; received-only road version cannot skip rendering");
    }
    static IEnumerator InterruptedPathResponse()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        int status = (int)Type("Constants").GetField("STATUS_PENDING").GetRawConstantValue();
        string json = "{\"paths\":[{\"path_id\":73001,\"version\":4,\"status\":"+status+",\"follow_terrain\":1,\"start_point\":[10,0,10],\"end_point\":[30,0,10]}],\"next_cursor\":null}";
        var server = System.Threading.Tasks.Task.Run(async () => {
            for(int i=0;i<2;i++) using(var client = await listener.AcceptTcpClientAsync())
            {
                var stream = client.GetStream(); var buffer = new byte[4096]; string headers = "";
                while (!headers.Contains("\r\n\r\n")) {
                    int count = await stream.ReadAsync(buffer,0,buffer.Length);
                    if(count == 0) throw new Exception("QA client closed before request");
                    headers += System.Text.Encoding.ASCII.GetString(buffer,0,count);
                }
                var body = System.Text.Encoding.UTF8.GetBytes(json);
                var response = System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: "+body.Length+"\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(response,0,response.Length); await stream.WriteAsync(body,0,body.Length);
            }
        });
        var baseUrl = Type("ApiClient").GetField("BASE_URL"); var previous = baseUrl.GetValue(null);
        var go = new GameObject("InterruptedRoadQA"); go.SetActive(false);
        var manager = go.AddComponent(Type("PathManager"));
        baseUrl.SetValue(null,"http://127.0.0.1:"+port);
        try
        {
            for(int attempt=0;attempt<2;attempt++)
            {
                Set(manager,"isLodPathBatchActive",true);
                var cells = new List<Vector2Int> { Vector2Int.zero }; var set = new HashSet<Vector2Int>(cells);
                object response = null;
                yield return Call(manager, "FetchMergedPaths", cells, (Action<object>)(value => response = value));
                Check(response != null, "Road request failed");
                var load = (IEnumerator)Call(manager,"LoadMergedPaths",response,cells,set,set);
                try
                {
                    Check(load.MoveNext(),"Pending road was skipped on retry");
                    Check(((IDictionary)Field(manager,"pathDataCache")).Contains(73001),"Road response was not received");
                    Check(!((IDictionary)Field(manager,"pathVersionCache")).Contains(73001),"Road version committed before mesh generation");
                }
                finally { (load as IDisposable)?.Dispose(); }
            }
        }
        finally { baseUrl.SetValue(null,previous); listener.Stop(); Object.Destroy(go); }
        Check(server.IsCompleted && !server.IsFaulted,"Road fixture did not complete both requests");
        results.Add("Road HTTP regression: pending road received twice; interruption before generation leaves version uncommitted");
    }
    static IEnumerator TerrainFollowReuse()
    {
        foreach (var existing in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) Object.DestroyImmediate(existing.gameObject);
        var camera = new GameObject("FollowCamera").AddComponent<Camera>(); camera.tag = "MainCamera";
        camera.transform.position = new Vector3(0,5000,0);
        var go = new GameObject("FollowPaths"); go.SetActive(false);
        var manager = go.AddComponent(Type("PathManager"));
        var terrain = go.AddComponent(Type("TerrainManager"));
        Static("Utils","RegisterTerrainManager",terrain);
        object Path(int id, float x)
        {
            var p = Activator.CreateInstance(Type("GeneratedModels.PathSummary"));
            Set(p,"path_id",id); Set(p,"version",1); Set(p,"follow_terrain",1);
            Set(p,"start_node_id",id+1000);
            var node = Activator.CreateInstance(Type("NodeData"));
            Set(node,"node_id",id+1000); Set(node,"position",new float[] {x,0f,10f});
            Set(node,"type",1 << (int)Type("Constants").GetField("INFRA_BIT_BASE").GetRawConstantValue());
            ((IDictionary)Field(manager,"nodeDataCache"))[id+1000] = node;
            Set(p,"status",(int)Type("Constants").GetField("STATUS_ACTIVE").GetRawConstantValue());
            Set(p,"start_point",new List<object> {x,0f,10f});
            Set(p,"end_point",new List<object> {x+20f,0f,10f});
            Call(manager,"SavePathToCache",p); Call(manager,"RegisterPathCells",p);
            return p;
        }
        float size = (float)Type("TerrainManager").GetProperty("CellSize").GetValue(null);
        var firstPath = Path(74001,10f);
        var secondPath = Path(74002,size*10+10f);
        var cells = new List<Vector2Int> {Vector2Int.zero,new Vector2Int(10,0)};
        var tier = Enum.Parse(Type("LodTier"),"Dynamic");
        Call(manager,"TryRebuildPathOnce",firstPath,tier,false,true,"QA",false);
        Call(manager,"TryRebuildPathOnce",secondPath,tier,false,true,"QA",false);
        var revisions = (IDictionary)Field(manager,"geometryRevisions");
        var objects = (IDictionary)Field(manager,"pathObjectsCache");
        var first = objects[74001]; int revision = (int)revisions[74001];
        Check((bool)Call(manager,"IsTerrainCurrent",firstPath),"A road built on the current terrain was not current");
        ((GameObject)first).SetActive(false);
        Check((bool)Call(manager,"IsTerrainCurrent",firstPath),"Hiding a road on cell exit made re-entry rebuild it");

        var set = new HashSet<Vector2Int>(cells);
        yield return (IEnumerator)Call(manager,"RebuildCachedPathsForCells",cells,set,set,null);
        Check(ReferenceEquals(first,objects[74001]) && ((GameObject)first).activeSelf
            && (int)revisions[74001] == revision,"Cell re-entry invalidated an unchanged road's cached geometry");

        var queued = (HashSet<int>)Field(manager,"queuedTerrainFollowPathIds");
        var queuedNodes = (HashSet<int>)Field(manager,"queuedTerrainFollowNodeIds");
        Call(manager,"ClearTerrainFollowQueue");
        Call(manager,"OnTerrainTileReadyHandler",new Vector2Int(10,0),null);
        Check(queued.Contains(74002) && !queued.Contains(74001),"Terrain arrival queued an unrelated road or missed the affected far road");
        Check(queuedNodes.Contains(75002) && !queuedNodes.Contains(75001),"Terrain arrival did not queue only the affected road's intersections");
        Call(manager,"ClearTerrainFollowQueue");
        Call(manager,"ClearAllCells");
        Static("Utils","RegisterTerrainManager",(object)null);
        var tunnel = Path(74003,20f);
        Set(tunnel,"start_point",new List<object>{20f,-5f,10f});
        var portal = new GameObject("TunnelPortal");
        Set(Static("DrawLodInfo","Ensure",portal),"drawLod",Lod(2));
        Set(portal.AddComponent(Type("RenderCacheIdentity")),"key",Call(manager,"PathRenderKey",tunnel,Lod(2),false));
        Call(manager,"SetPathObject",74003,portal);
        ((HashSet<Vector2Int>)Field(manager,"cellsToKeepVisible")).Add(Vector2Int.zero);
        Call(manager,"CreateOrUpdateFarPath",tunnel);
        Check(!portal.activeSelf,"Tunnel should be hidden at Far");
        camera.transform.position = new Vector3(20,100,10);
        var scan = (IEnumerator)Call(manager,"PathDrawLodReevaluationWorker");
        for (int i=0; i<4 && !portal.activeSelf; i++) scan.MoveNext();
        (scan as IDisposable)?.Dispose();
        Check(portal.activeSelf && ReferenceEquals(objects[74003],portal), "Near tunnel did not recover its hidden portal after motion");
        Call(manager,"ClearAllCells");
        Object.Destroy(go); Object.Destroy(camera.gameObject);
        yield return null;
        results.Add("Terrain follow: hidden roads stay current on re-entry; tile arrival queues affected far roads and their intersections only");
    }

    static IEnumerator MeshBakeLifetime()
    {
        var primitive = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var mesh = Object.Instantiate(primitive.GetComponent<MeshFilter>().sharedMesh);
        Object.Destroy(primitive);
        var baked = (System.Threading.Tasks.Task)Static("MeshBakeService", "Bake", mesh);
        while (!baked.IsCompleted) yield return null;
        Check(!baked.IsFaulted, "Native mesh bake failed");
        var service = Type("MeshBakeService").GetField("instance", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        var tasks = (IDictionary)Field(service,"tasks");
        var pending = new System.Threading.Tasks.TaskCompletionSource<bool>();
        tasks[mesh] = pending.Task;
        Static("MeshBakeService","Release",mesh);
        yield return null; yield return null;
        Check(mesh != null,"Mesh was destroyed while a native operation still owned it");
        pending.SetResult(true);
        yield return null; yield return null;
        Check(mesh == null,"Retired mesh remained after native operation completed");
        results.Add("Mesh lifetime: native bake passed; pending work retains and then releases retired mesh");
    }
    static IEnumerator Scheduler()
    {
        Static("RenderWorkScheduler","Reset");
        int completed = 0; var frames = new HashSet<int>(); bool disposed = false;
        IEnumerator Job() {
            for (int i = 0; i < 4; i++) {
                frames.Add(Time.frameCount); var timer = Stopwatch.StartNew();
                while (timer.Elapsed.TotalMilliseconds < 1.1) { }
                yield return null;
            }
            completed++;
        }
        for (int i = 0; i < 8; i++) Static("RenderWorkScheduler","Start",host,Job(),"QA");
        float end = Time.realtimeSinceStartup+10;
        while (completed < 8 && Time.realtimeSinceStartup < end) yield return null;
        Check(completed == 8,"Global scheduler starved a worker");
        Check(frames.Count >= 8,"Scheduler failed to spread aggregate work");
        IEnumerator Cancelable() { try { while (true) yield return null; } finally { disposed = true; } }
        Coroutine running = (Coroutine)Static("RenderWorkScheduler","Start",host,Cancelable(),"QA");
        for (int i = 0; i < 4; i++) yield return null;
        Static("RenderWorkScheduler","Stop",host,running); yield return null;
        Check(disposed,"Cancellation did not dispose nested work");
        Check((int)Type("RenderWorkScheduler").GetProperty("WaitingCount").GetValue(null) == 0,"Canceled scheduler ticket leaked");
        results.Add($"Scheduler: 8 workers / 32 steps across {frames.Count} frames; cancellation passed");
    }
    static IEnumerator SchedulerThroughput()
    {
        Static("RenderWorkScheduler", "Reset");
        object resume = Type("RenderWorkScheduler").GetField("Continue").GetValue(null);
        int oldFps = Application.targetFrameRate;
        Application.targetFrameRate = 60;
        int completed = 0;
        var progress = new int[4];
        var frames = new HashSet<int>();
        var frameBudget = Type("PerformanceConfig").GetProperty("FrameBudgetMs");
        double maxWork = 0, maxOverrun = 0;
        float budget = 0;
        int previousFrame = -1;
        double frameWork = 0;
        IEnumerator Work(int worker)
        {
            for (int i = 0; i < 220; i++)
            {
                if (previousFrame != Time.frameCount)
                {
                    previousFrame = Time.frameCount;
                    frameWork = 0;
                    budget = (float)frameBudget.GetValue(null);
                }
                var watch = Stopwatch.StartNew();
                while (watch.Elapsed.TotalMilliseconds < .1) { }
                frameWork += watch.Elapsed.TotalMilliseconds;
                maxWork = Math.Max(maxWork, frameWork);
                maxOverrun = Math.Max(maxOverrun, frameWork - budget);
                frames.Add(Time.frameCount);
                progress[worker]++;
                yield return resume;
            }
            Check(Array.TrueForAll(progress, count => count > 0), "Ready worker starved behind cooperative work");
            completed++;
        }
        for (int i = 0; i < 4; i++) Static("RenderWorkScheduler", "Start", host, Work(i), "QA.Throughput");
        float deadline = Time.realtimeSinceStartup + 15;
        while (completed < 4 && Time.realtimeSinceStartup < deadline) yield return null;
        Check(completed == 4, "Cooperative work failed to finish");
        Check(frames.Count < 100, "Small items still pay one frame each");
        // 880件 × 0.1ms は静止時の最大枠でも9フレームを要する。各フレームでは実際の配分と照合する。
        Check(frames.Count >= 9, "Cooperative work ignored the shared frame budget");
        Check(maxOverrun < 1, "Small cooperative steps exceeded frame budget excessively");

        bool resumed = false, nestedDisposed = false;
        int startFrame = 0, afterNull = 0;
        IEnumerator NativeWait()
        {
            startFrame = Time.frameCount;
            yield return null;
            afterNull = Time.frameCount;
            yield return new WaitUntil(() => resumed);
            yield return new WaitForSecondsRealtime(.05f);
            completed++;
        }
        Static("RenderWorkScheduler", "Start", host, NativeWait(), "QA.NativeWait");
        for (int i = 0; i < 5; i++) yield return null;
        Check(afterNull > startFrame, "Null yield failed to wait for next frame");
        Check(completed == 4, "CustomYieldInstruction resumed before its condition");
        resumed = true;
        deadline = Time.realtimeSinceStartup + 2;
        while (completed < 5 && Time.realtimeSinceStartup < deadline) yield return null;
        Check(completed == 5, "Native wait failed to resume");

        IEnumerator Child()
        {
            try { yield return new WaitForSecondsRealtime(30); }
            finally { nestedDisposed = true; }
        }
        IEnumerator Parent() { yield return Child(); }
        var handle = (Coroutine)Static("RenderWorkScheduler", "Start", host, Parent(), "QA.NestedCancel");
        for (int i = 0; i < 3; i++) yield return null;
        Static("RenderWorkScheduler", "Stop", host, handle);
        Check(nestedDisposed, "Cancel during native wait leaked nested iterator");
        Check((int)Type("RenderWorkScheduler").GetProperty("WaitingCount").GetValue(null) == 0, "Native wait cancellation left queue entries");
        bool selfDisposed = false;
        Coroutine selfHandle = null;
        IEnumerator SelfCancel()
        {
            try
            {
                Static("RenderWorkScheduler", "Stop", host, selfHandle);
                yield return resume;
            }
            finally { selfDisposed = true; }
        }
        selfHandle = (Coroutine)Static("RenderWorkScheduler", "Start", host, SelfCancel(), "QA.SelfCancel");
        for (int i = 0; i < 3; i++) yield return null;
        Check(selfDisposed, "Self cancellation did not release the executing iterator");
        Check((int)Type("RenderWorkScheduler").GetProperty("WaitingCount").GetValue(null) == 0, "Self cancellation left queue entries");
        Application.targetFrameRate = oldFps;
        results.Add($"Scheduler throughput: 880 items in {frames.Count} frames, max synthetic CPU/frame={maxWork:F2}ms; fair progress, native waits and nested cancellation passed");
    }
    static IEnumerator AtomicTerrain()
    {
        var go = new GameObject("TerrainManager"); go.SetActive(false);
        var manager = go.AddComponent(Type("TerrainManager"));
        Set(manager,"terrainSize",new Vector3(500,1200,500));
        var requestType = Type("TerrainManager").GetNestedType("HeightStreamRequest",BindingFlags.NonPublic);
        var pending = (IDictionary)Field(manager,"pendingStreamRequests");
        var tiles = (IDictionary)Field(manager,"terrainTiles");
        object Request(float height) {
            var request = Activator.CreateInstance(requestType,true);
            var heights = new float[513,513];
            for (int z=0;z<513;z++) for(int x=0;x<513;x++) heights[z,x]=height;
            Set(request,"heights",heights); return request;
        }
        Coroutine worker = (Coroutine)Static("RenderWorkScheduler","Start",host,Call(manager,"HeightStreamWorker"),"QA.Terrain");
        object first = Request(.1f); pending[Vector2Int.zero] = first;
        int steps=0;
        while (!(bool)Field(first,"done") && steps++<180) yield return null;
        Check((bool)Field(first,"succeeded"),"Initial terrain did not commit");
        var old = (Terrain)tiles[Vector2Int.zero]; var oldData = old.terrainData;
        var oldLayer = oldData.terrainLayers[0];
        float oldHeight = oldData.GetHeight(0,0);
        object second = Request(.2f); pending[Vector2Int.zero] = second;
        steps=0;
        while (!(bool)Field(second,"done") && steps++<180)
        {
            Check(ReferenceEquals(((Terrain)tiles[Vector2Int.zero]).terrainData,oldData), "Partial terrain exposed before commit");
            Check(oldData.GetHeight(0,0) == oldHeight, "Staged update modified visible terrain heights");
            yield return null;
        }
        Check((bool)Field(second,"succeeded"),"Updated terrain did not commit");
        Check(((Terrain)tiles[Vector2Int.zero]).terrainData.GetHeight(0,0)>oldHeight,"Updated surface not visible");
        yield return null;
        Check(oldLayer == null, "Replaced tile leaked its generated TerrainLayer");
        object third=Request(.3f); pending[new Vector2Int(1,0)]=third;
        yield return null; yield return null;
        Call(manager,"ClearAllCells");
        for(int i=0;i<15;i++) yield return null;
        Check(tiles.Count==0,"Canceled terrain reappeared after session clear");
        Static("RenderWorkScheduler","Stop",host,worker); Object.Destroy(go);
        results.Add("Terrain: staged update stayed invisible, atomic commit and clear cancellation passed");
    }
    static IEnumerator BuildingBatches()
    {
        Check(ReferenceEquals(Static("BuildingManager","GetFarBuildingMaterial"), Static("BuildingManager","GetFarBuildingMaterial")),
            "Far material must be shared across building roots for batching");
        var objects = new List<GameObject>();
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        for(int i=0;i<10;i++) {
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube); go.transform.position=new Vector3(10+i*4,4,10); objects.Add(go);
            var renderer=go.GetComponent<MeshRenderer>(); renderer.sharedMaterial=material;
            var member=go.AddComponent(Type("FarBuildingMember")); Call(member,"Configure",renderer,go.GetComponent<MeshFilter>().sharedMesh);
        }
        for(int i=0;i<12;i++) yield return null;
        Check(objects[0].GetComponent<MeshRenderer>().forceRenderingOff,"Far buildings were not batched");
        objects[0].SetActive(false);
        Check(!objects[1].GetComponent<MeshRenderer>().forceRenderingOff,"Removing a member left stale combined geometry");
        for(int i=0;i<12;i++) yield return null;
        Check(objects[1].GetComponent<MeshRenderer>().forceRenderingOff,"Changed far batch did not rebuild");
        var changedRenderer = objects[1].GetComponent<MeshRenderer>();
        var block = new MaterialPropertyBlock(); block.SetColor("_BaseColor", Color.red);
        changedRenderer.SetPropertyBlock(block);
        Call(objects[1].GetComponent(Type("FarBuildingMember")), "Refresh");
        Check(!changedRenderer.forceRenderingOff, "Per-building display override left an incorrect summary");
        for(int i=0;i<12;i++) yield return null;
        Check(!changedRenderer.forceRenderingOff, "Property-block renderer was incorrectly batched");
        foreach(var go in objects) Object.Destroy(go); Object.Destroy(material);
        yield return null;
        results.Add("Building summary: 10 roots combined; removal falls back immediately and rebuilds");
    }
    static Material exteriorMaterial;
    static void ExteriorJob(List<CombineInstance> meshes, List<Material> materials, List<Mesh> temporary)
    {
        var mesh = new Mesh(); mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.forward }; mesh.triangles = new[] { 0,2,1 };
        temporary.Add(mesh);
        meshes.Add(new CombineInstance { mesh = mesh, transform = Matrix4x4.identity });
        meshes.Add(new CombineInstance { mesh = mesh, transform = Matrix4x4.Translate(Vector3.right*2) });
        materials.Add(exteriorMaterial); materials.Add(exteriorMaterial);
    }

    static void SitePrecomputation()
    {
        var city = Static("CityDataCache", "Ensure");
        var singleton = Type("MasterDataStore").GetProperty("Instance");
        var previous = singleton.GetValue(null);
        singleton.SetValue(null, null);
        var root = new GameObject("SitePrecomputationQA");
        var master = root.AddComponent(Type("MasterDataStore"));
        Set(master, "backendInitialized", true);
        ((IDictionary)Field(master, "agentMasterById"))[2001] = Activator.CreateInstance(Type("MasterDataStore+AgentMasterItem"));
        var building = Activator.CreateInstance(Type("GeneratedModels.BuildingSummary"));
        var parcel = Activator.CreateInstance(Type("GeneratedModels.ParcelSummary"));
        var sites = (IDictionary)Field(city, "PreparedSites");
        var pending = (Queue<int>)Field(city, "pendingSites");
        void Register(object value) => city.GetType().GetMethod("Register", new[] { value.GetType() }).Invoke(city, new[] { value });
        try
        {
            Call(city, "Clear");
            Set(building, "agent_id", 12);
            Set(building, "parcel_id", 34);
            Set(building, "variant", 2001);
            Set(building, "center_point", new List<object> { 0f, 0f });
            Set(parcel, "usage_id", 12);
            Set(parcel, "parcel_id", 34);
            Set(parcel, "parcel_type", 1);
            Set(parcel, "site_strip_width", 1f);
            Set(parcel, "polygon", new List<object> { new List<object> { -5f,-5f }, new List<object> { 5f,-5f },
                new List<object> { 5f,5f }, new List<object> { -5f,5f } });
            Register(building);
            Register(parcel);
            Check(pending.Count == 1, "Duplicate site precomputation");
            for (int i = 0; i < 20 && sites.Count == 0; i++) Call(city, "PrepareNextSite");
            Check(sites.Count == 1 && pending.Count == 0, "Site not prepared");
            var lot = (Vector2[])Static("BuildingMeshUtils", "LocalParcel", parcel, Vector3.zero);
            Vector2[] Flat(float height) => (Vector2[])Static("SiteGrading", "Flat", building, parcel, lot, Vector3.up * height);
            float y = (float)Static("Utils", "GetGroundHeight", Vector3.zero);
            Check(ReferenceEquals(Field(sites[12], "flat"), Flat(y)), "Prepared site not reused");
            // 先に読み込まれた区画と全市同期の区画は、同じ内容でも別のオブジェクトになり得る。
            var copy = Activator.CreateInstance(parcel.GetType());
            foreach (var name in new[] { "usage_id", "parcel_id", "parcel_type", "site_strip_width", "polygon" })
                Set(copy, name, Field(parcel, name));
            var cached = Field(sites[12], "flat");
            Check(ReferenceEquals(cached, Static("SiteGrading", "Flat", building, copy, lot, Vector3.up * y)), "Equivalent parcel missed cache");
            var preview = Activator.CreateInstance(building.GetType());
            foreach (var name in new[] { "agent_id", "parcel_id", "variant", "center_point" })
                Set(preview, name, Field(building, name));
            Set(preview, "polygon", new List<object> { new List<object> { -1f,-1f }, new List<object> { 1f,-1f },
                new List<object> { 1f,1f }, new List<object> { -1f,1f } });
            Static("SiteGrading", "Flat", preview, copy, lot, Vector3.up * (y + 10));
            Check(ReferenceEquals(cached, Field(sites[12], "flat")), "Preview replaced city site");
            var changed = Flat(y + 10);
            Check(Mathf.Abs(changed[0].x + 4) < .001f && Mathf.Abs(changed[0].y + 4) < .001f, "Terrain change reused stale site");
            Register(parcel);
            Check(sites.Count == 0 && pending.Count == 1, "Parcel change kept old site");
            Flat(y);
            Check(sites.Count == 1, "Display waited for idle work");
            Register(building);
            Check(sites.Count == 0 && pending.Count == 1, "Building change kept old site");
            Call(city, "Clear");
            Check(sites.Count == 0 && pending.Count == 0 && Field(city, "preparingSite") == null, "Site queue survived city switch");
            results.Add("Site precomputation passed");
        }
        finally
        {
            Call(city, "Clear");
            Object.DestroyImmediate(root);
            singleton.SetValue(null, previous);
        }
    }

    static void GenerationBudget()
    {
        float Budget(float used, float elapsed, bool settled = true) =>
            (float)Static("PerformanceConfig", "InteractiveBudget", 16f, 16f, elapsed, used, settled);
        Check(Budget(4f, 16f) > 4f && Budget(10f, 16f) < 10f, "Settled budget growth or cap failed");
        Check(Budget(9f, 25f) > 9f, "Settled camera did not use available generation time");
        Check(Budget(9f, 35f) < 9f && Budget(35f, 40f) == 4f, "Slow frames kept extra work");
        Check(Budget(9f, 16f, false) == 4f && Budget(0f, 16f) == 4f, "Motion or idle kept extra work");
    }
    static IEnumerator SettledGeneration()
    {
        int oldFps = Application.targetFrameRate;
        Application.targetFrameRate = 60;
        object resume = Type("RenderWorkScheduler").GetField("Continue").GetValue(null);
        int firstGround = -1, lastGround = -1;
        const int total = 600;
        var root = new GameObject("DenseSiteQA");
        var buildType = Type("BuildingExteriorRenderer").GetNestedType("Build");
        var job = Delegate.CreateDelegate(buildType, typeof(LodQA).GetMethod("ExteriorJob", BindingFlags.Static | BindingFlags.NonPublic));
        exteriorMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        var panels = new List<Component>();
        IEnumerator Bodies()
        {
            // 本体は一定時間の模擬負荷にし、地面は実際の生成・表示経路を使う。
            for (int i = 0; i < total; i++)
            {
                var timer = Stopwatch.StartNew();
                var go = new GameObject();
                go.transform.SetParent(root.transform, false);
                var component = go.AddComponent(Type("BuildingExteriorRenderer"));
                var jobs = (IList)Activator.CreateInstance(Type("BuildingExteriorRenderer+Jobs"));
                jobs.Add(job);
                Set(jobs, "GroundCount", 1);
                Set(component, "Area", new Rect(-1, 10, 2, 2)); // カメラの正面。視野外の敷地は後回しになる。
                Call(component, "Configure", jobs);
                panels.Add(component);
                while (timer.Elapsed.TotalMilliseconds < .5) { }
                yield return resume;
            }
        }
        var watch = Stopwatch.StartNew();
        int startFrame = Time.frameCount;
        Static("RenderWorkScheduler","Start",host,Bodies(),"QA.Bodies");
        while (watch.Elapsed.TotalSeconds < 12)
        {
            yield return null;
            if (panels.Count == 0) continue;
            if (firstGround < 0 && panels[0].transform.childCount > 0) firstGround = panels.Count;
            if (panels.Count == total && panels.TrueForAll(p => p.transform.childCount == 1))
            {
                lastGround = Time.frameCount - startFrame;
                break;
            }
        }
        results.Add($"Dense site: first panel at {firstGround}/{total} bodies, all panels in {lastGround} frames ({watch.ElapsedMilliseconds} ms)");
        Application.targetFrameRate = oldFps;
        Object.Destroy(root);
        Object.Destroy(exteriorMaterial);
        yield return null;
        Check(lastGround > 0, "Ground panels did not finish");
        Check(firstGround >= 0 && firstGround < total, "Ground panels starved behind generation");
    }
    static IEnumerator BuildingExterior()
    {
        var parent = new GameObject("ExteriorQA");
        var component = parent.AddComponent(Type("BuildingExteriorRenderer"));
        var buildType = Type("BuildingExteriorRenderer").GetNestedType("Build");
        var jobs = (IList)Activator.CreateInstance(Type("BuildingExteriorRenderer+Jobs"));
        var job = Delegate.CreateDelegate(buildType, typeof(LodQA).GetMethod("ExteriorJob", BindingFlags.Static | BindingFlags.NonPublic));
        jobs.Add(job); jobs.Add(job);
        Set(jobs, "GroundCount", 1);
        exteriorMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        Call(component, "Configure", jobs);
        bool Pending(string name) => (bool)Type("RenderWorkScheduler").GetProperty(name,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
        Check(Pending("HasPendingDisplayWork"), "Initial display skipped paving");
        int frames = 0;
        while ((int)Field(component,"completed") == 0 && frames++ < 60) yield return null;
        Check((int)Field(component,"completed") == 1, "Exterior jobs did not yield between buildings");
        Check(!Pending("HasPendingDisplayWork") && Pending("HasPendingInitialWork"),
            "Decoration must delay capture but not the initial display");
        parent.SetActive(false);
        for(int i=0;i<4;i++) yield return null;
        Check((int)Field(component,"completed") == 1,"Parked exterior continued generating");
        parent.SetActive(true);
        frames = 0;
        while ((int)Field(component,"completed") != 2 && frames++ < 60) yield return null;
        var parts = parent.GetComponentsInChildren<MeshFilter>();
        Check(parts.Length == 2 && parts[0].sharedMesh.subMeshCount == 1,"Exterior resume or material merge failed");
        var owned = parts[0].sharedMesh;
        Object.Destroy(parent); Object.Destroy(exteriorMaterial);
        yield return null; yield return null;
        Check(owned == null,"Exterior generated mesh leaked");
        results.Add("Building exterior: deferred jobs, material merge, park/resume and mesh release passed");
    }
    static void BuildingDetailRange()
    {
        var scale = Type("GraphicsConfig").GetField("FarDistanceScale");
        float previous = (float)scale.GetValue(null);
        int Level(float radius, float distance, int current = 1) =>
            (int)Static("DrawLodEvaluator", "EvaluateBuilding", radius, distance, Mathf.Tan(30 * Mathf.Deg2Rad), Lod(current), false, false);
        try
        {
            scale.SetValue(null, 1f);
            Check(Level(9.4f, 355) == 2 && Level(9.4f, 370) == 1, "Small building ignored its size on screen");
            Check(Level(9.4f, 530, 2) == 2 && Level(9.4f, 548, 2) == 1, "Small building lost its exit margin");
            Check(Level(60, 449) == 2 && Level(60, 451) == 1, "Large building exceeded the detail distance");
            scale.SetValue(null, 2f);
            Check(Level(9.4f, 710) == 2 && Level(9.4f, 740) == 1, "Distance setting did not scale the building size rule");
        }
        finally { scale.SetValue(null, previous); }
        results.Add("Building detail range: size on screen and distance limits passed");
    }

    // 視野外の外構を後回しにし、入れ替えを待たせている外構を本体と同じ列へ移すか。
    static IEnumerator ViewFirstGeneration()
    {
        var cameraObject = new GameObject("ViewFirstCamera") { tag = "MainCamera" };
        var camera = cameraObject.AddComponent<Camera>();
        camera.transform.position = new Vector3(0, 10, 0);
        Static("LodCamera", "Reset");
        Static("LodCamera", "Sample", camera, 0d, .1f, false);
        var type = Type("BuildingExteriorRenderer");
        var job = Delegate.CreateDelegate(type.GetNestedType("Build"), typeof(LodQA).GetMethod("ExteriorJob", BindingFlags.Static | BindingFlags.NonPublic));
        exteriorMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        var made = new List<GameObject>();
        Component Add(float z, int ground)
        {
            var go = new GameObject("ViewFirst" + z);
            go.transform.position = new Vector3(0, 0, z);
            made.Add(go);
            var component = go.AddComponent(type);
            Set(component, "Area", new Rect(-5, z - 5, 10, 10));
            var jobs = (IList)Activator.CreateInstance(Type("BuildingExteriorRenderer+Jobs"));
            jobs.Add(job);
            Set(jobs, "GroundCount", ground);
            Call(component, "Configure", jobs);
            return component;
        }
        object Queue(string name) => Field(type.GetField(name, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null), "pending");
        bool Waits(string name, Component item) => (bool)Queue(name).GetType().GetMethod("Contains").Invoke(Queue(name), new object[] { item });
        object First(params Component[] items)
        {
            var set = Activator.CreateInstance(typeof(HashSet<>).MakeGenericType(type));
            foreach (var item in items) set.GetType().GetMethod("Add").Invoke(set, new object[] { item });
            return Static("BuildingExteriorRenderer", "Nearest", set);
        }
        bool Done(Component item) => (bool)type.GetProperty("IsComplete").GetValue(item);

        // 優先度の低い画面内の仕事が予算を使い切っている間は、画面外の外構を始めない。
        object resume = Type("RenderWorkScheduler").GetField("Continue").GetValue(null);
        var low = Enum.ToObject(Type("RenderWorkPriority"), 2);
        bool busy = true;
        IEnumerator Visible()
        {
            while (busy)
            {
                var timer = Stopwatch.StartNew();
                while (timer.Elapsed.TotalMilliseconds < .5) { }
                yield return resume;
            }
        }
        Static("RenderWorkScheduler", "Start", host, Visible(), "QA", null, low);
        for (int i = 0; i < 4; i++) yield return null;

        Component behind = Add(-30, 1), details = Add(60, 0), paving = Add(200, 1), waiting = Add(40, 0);
        Check(ReferenceEquals(First(behind, details), details), "Out-of-view paving preceded visible details");
        Check(ReferenceEquals(First(behind, details, paving), paving), "Visible paving no longer precedes details");
        Check(Waits("decorations", waiting), "Details did not start in the leftover queue");
        Call(waiting, "Await");
        Check(Waits("ground", waiting) && !Waits("decorations", waiting), "Awaited exterior stayed in the leftover queue");
        Check(ReferenceEquals(First(details, paving, waiting), waiting), "Awaited exterior did not follow the camera distance");

        for (int i = 0; i < 60 && !(Done(details) && Done(paving) && Done(waiting)); i++) yield return null;
        Check(Done(details) && Done(paving) && Done(waiting) && !Done(behind), "Out-of-view exterior used the visible budget");
        busy = false;
        for (int i = 0; i < 60 && !Done(behind); i++) yield return null;
        Check(Done(behind), "Out-of-view exterior never finished");

        foreach (var go in made) Object.Destroy(go);
        Object.Destroy(cameraObject);
        Object.Destroy(exteriorMaterial);
        Static("LodCamera", "Reset");
        yield return null;
        results.Add("View-first generation: visible order, awaited exterior and spare-budget rule passed");
    }

    static void TerrainBenchmark()
    {
        var data=new TerrainData { heightmapResolution=513, size=new Vector3(500,1200,500), alphamapResolution=16 };
        var heights=new float[513,513];
        for(int z=0;z<513;z++) for(int x=0;x<513;x++) heights[z,x]=.2f+.03f*Mathf.Sin(x*.03f)*Mathf.Cos(z*.02f);
        var timer=Stopwatch.StartNew(); data.SetHeightsDelayLOD(0,0,heights); data.SyncHeightmap(); timer.Stop();
        double terrainMs=timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        var vertices=new Vector3[513*513]; var indices=new int[512*512*6];
        for(int z=0;z<513;z++) for(int x=0;x<513;x++) vertices[z*513+x]=new Vector3(x*500f/512,heights[z,x]*1200,z*500f/512);
        int at=0;
        for(int z=0;z<512;z++) for(int x=0;x<512;x++) { int i=z*513+x; indices[at++]=i; indices[at++]=i+513; indices[at++]=i+1; indices[at++]=i+1; indices[at++]=i+513; indices[at++]=i+514; }
        var mesh=new Mesh { indexFormat=UnityEngine.Rendering.IndexFormat.UInt32 }; mesh.vertices=vertices; mesh.triangles=indices; mesh.RecalculateNormals();
        timer.Stop();
        results.Add($"CPU prototype (single tile, no GPU FPS claim): native height upload+sync {terrainMs:F3}ms; full-grid custom mesh {timer.Elapsed.TotalMilliseconds:F3}ms, {mesh.vertexCount} vertices / {indices.Length/3} triangles");
        Object.Destroy(data); Object.Destroy(mesh);
    }
}
