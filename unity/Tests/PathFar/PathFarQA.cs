using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// パスの遠景(PathFarModel)を本編のコードと実FBXで組み、形・頂点数・生成時間と、高架の橋脚との重なりを確かめる。
/// 板との比較のため、遠景モデルを持たないバリアント 999(道路・幅20m)・998(線路・幅10m)・996(モノレール・幅6m)・995(索道・幅8m)・
/// 994(導水管・幅1.8m)を用意する。
/// </summary>
public static class PathFarQA
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const int PlateVariant = 999, RailPlate = 998, MonorailPlate = 996, RopewayPlate = 995, PipePlate = 994;
    /// <summary>width はマスターの幅、size は遠景モデルの横幅(ホーム・モノレールの桁は width と異なる)。</summary>
    static readonly (int variant, int type, float width, string part, int vertices, float size)[] Parts =
    {
        (100, 2, 7f, "far", 12, 7.135f), (101, 2, 14f, "far", 12, 14.27f), (102, 2, 5.5f, "far", 12, 5.606f), (103, 2, 7f, "far", 12, 7.135f),
        (104, 2, 20f, "far", 12, 20.385f), (252, 2, 12f, "far", 12, 12f), (254, 2, 22f, "far", 12, 22f), (256, 2, 32f, "far", 12, 32f),
        (302, 3, 4f, "far", 12, 4f),
        (221, 1, 12f, "far_elevated", 12, 12f), (222, 1, 24f, "far_elevated", 12, 24f), (231, 1, 24f, "far_elevated", 12, 24f),
        (241, 1, 32f, "far_elevated", 12, 32f), (242, 1, 32f, "far_elevated", 12, 32f),
        (411, 4, 5f, "far_elevated", 12, 5f), (414, 4, 10f, "far_elevated", 12, 10f), (421, 4, 10f, "far_elevated", 12, 10f),
        (425, 4, 10f, "far_elevated", 12, 10f), (431, 4, 7f, "far_elevated", 12, 7f), (461, 4, 5f, "far_elevated", 12, 5f),
        (462, 4, 10f, "far", 28, 16.26f), (462, 4, 10f, "far_elevated", 28, 16.26f), (463, 4, 5f, "far_elevated", 12, 5f),
        (464, 4, 5f, "far_elevated", 12, 5f), (465, 4, 5f, "far_elevated", 12, 5f),
        (471, 4, 10f, "far", 28, 16.2f), (471, 4, 10f, "far_elevated", 28, 16.2f),
        (472, 4, 16f, "far", 28, 16f), (472, 4, 16f, "far_elevated", 28, 16f),
        (501, 5, 6f, "far", 24, 3.86f), (502, 5, 6f, "far", 40, 12f), (503, 5, 6f, "far_elevated", 12, 6f),
        (601, 6, 8f, "far", 24, 4.28f), (602, 6, 8f, "far", 12, 8.488f),
        (1201, 12, 1.8f, "far", 24, 2.768f), (1202, 12, 1.8f, "far", 24, 2.768f), (1301, 13, 2.5f, "far", 12, 2.5f),
    };
    static readonly string[] Support =
    {
        "p2/body", "p241/body", "p421/body", "p4/body", "p104/pillar", "p104/pillar_cap",
        "p421/pillar", "p421/pillar_cap", "p471/pillar", "p471/pillar_cap", "p472/pillar", "p472/pillar_cap",
        "p501/pillar", "p501/pillar_cap", "p502/pillar", "p502/pillar_cap", "p601/pillar", "p601/pillar_cap",
        "p602/pillar", "p602/pillar_cap", "p12/pillar", "p12/pillar_cap",
    };

    static Assembly assembly;
    static Type pathType, farModel, rangeType;
    static object master, manager;
    static IDictionary pathMasters, modelCache;
    static readonly StringBuilder report = new StringBuilder();

    static void Set(object target, string field, object value) => target.GetType().GetField(field).SetValue(target, value);
    static object Call(string method, params object[] args) => manager.GetType().GetMethod(method, Private | BindingFlags.Public).Invoke(manager, args);
    static void Check(bool value, string label) { if (!value) throw new Exception(label); }

    public static void Run()
    {
        string result = PathName("result.txt");
        try
        {
            var args = Environment.GetCommandLineArgs();
            string source = args[Array.IndexOf(args, "-farSourceRoot") + 1];
            AppDomain.CurrentDomain.AssemblyResolve += (o, e) =>
            {
                foreach (string dir in new[] { "/Temp/bin/Debug", "/Library/ScriptAssemblies", "/Assets/Plugins" })
                {
                    string file = source + dir + "/" + new AssemblyName(e.Name).Name + ".dll";
                    if (File.Exists(file)) return Assembly.LoadFrom(file);
                }
                return null;
            };
            assembly = Assembly.LoadFrom(source + "/Temp/bin/Debug/Assembly-CSharp.dll");
            pathType = assembly.GetType("GeneratedModels.PathSummary");
            farModel = assembly.GetType("PathFarModel");
            rangeType = assembly.GetType("TrackCorridorInfo+PercentRange");
            Setup();
            CheckParts();
            CheckSpans();
            CheckFarSections();
            Measure();
            Compare("highway", 104, 2, 20f, PlateVariant, null);
            Compare("rail", 421, 4, 10f, RailPlate, WholeElevated());
            Compare("station", 471, 4, 10f, RailPlate, WholeElevated());
            Compare("island", 472, 4, 16f, RailPlate, WholeElevated());
            Compare("monorail", 501, 5, 6f, MonorailPlate, null);
            Compare("monorail-station", 502, 5, 6f, MonorailPlate, null);
            Compare("ropeway", 601, 6, 8f, RopewayPlate, null);
            Compare("ropeway-station", 602, 6, 8f, RopewayPlate, null);
            Compare("pipe", 1201, 12, 1.8f, PipePlate, null, 3f);
            RenderArterial();
            RenderCurve();
            File.WriteAllText(result, "PASS\n" + report);
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            File.WriteAllText(result, "FAIL\n" + report + e);
            EditorApplication.Exit(1);
        }
    }

    static void Setup()
    {
        var masterType = assembly.GetType("MasterDataStore");
        master = new GameObject("Master").AddComponent(masterType);
        masterType.GetField("<Instance>k__BackingField", Static).SetValue(null, master);
        masterType.GetProperty("IsInitialized").SetValue(master, true);
        pathMasters = (IDictionary)masterType.GetField("pathMasterById", Private).GetValue(master);
        foreach (var (variant, type, width, _, _, _) in Parts) AddMaster(variant, type, width);
        AddMaster(PlateVariant, 2, 20f);
        AddMaster(RailPlate, 4, 10f);
        AddMaster(MonorailPlate, 5, 6f);
        AddMaster(RopewayPlate, 6, 8f);
        AddMaster(PipePlate, 12, 1.8f);

        var models = new GameObject("Models").AddComponent(assembly.GetType("ModelManager"));
        models.GetType().GetField("<Instance>k__BackingField", Static).SetValue(null, models);
        modelCache = (IDictionary)models.GetType().GetField("_modelCache", Private).GetValue(models);
        AssetDatabase.Refresh();
        ModelPrefabGenerator.SyncAll();
        foreach (string entry in Parts.Select(p => $"p{p.variant}/{p.part}").Distinct().Concat(Support))
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Models/Paths/" + entry + ".prefab");
            Check(prefab != null, "Imported prefab " + entry);
            modelCache["Models/Paths/" + entry] = prefab;
        }
        manager = new GameObject("Paths").AddComponent(assembly.GetType("PathManager"));
        Call("Awake");
    }

    static void AddMaster(int variant, int type, float width)
    {
        var item = Activator.CreateInstance(assembly.GetType("PathMasterItem"));
        Set(item, "type", type); Set(item, "width", width); Set(item, "height", 7f);
        Set(item, "pillar_spacing", 40f); Set(item, "height_editable", true);
        Set(item, "model_type", "default");
        pathMasters[variant] = item;
    }

    /// <summary>どの遠景も面ごとに4頂点の四角形だけでできていて、横幅・長さ30m・厚みが著作どおり。</summary>
    static void CheckParts()
    {
        foreach (var (variant, _, _, part, vertices, size) in Parts)
        {
            var mesh = ((GameObject)modelCache[$"Models/Paths/p{variant}/{part}"]).GetComponentInChildren<MeshFilter>().sharedMesh;
            int triangles = Enumerable.Range(0, mesh.subMeshCount).Sum(s => mesh.GetTriangles(s).Length / 3);
            Check(mesh.vertexCount == vertices && triangles == vertices / 2, $"p{variant}/{part}: {mesh.vertexCount} vertices / {triangles} triangles");
            Check(Mathf.Abs(mesh.bounds.size.x - size) < .01f, $"p{variant}/{part}: width {mesh.bounds.size.x} != {size}");
            Check(Mathf.Abs(mesh.bounds.size.z - 30f) < .01f, $"p{variant}/{part}: tile length {mesh.bounds.size.z}");
            Check(mesh.bounds.size.y > .05f, $"p{variant}/{part}: thickness {mesh.bounds.min.y}..{mesh.bounds.max.y}");
        }
        report.AppendLine($"parts: {Parts.Length} far models, " + string.Join(", ", Parts.GroupBy(p => p.vertices).Select(g => $"{g.Count()} x {g.Key} vertices")));
    }

    /// <summary>far は地上・高架の両方に並び、far_elevated は高架区間だけに並んで地上区間は板のままになる。</summary>
    static void CheckSpans()
    {
        var line = Line(new Vector3(0, 10, 0), new Vector3(600, 10, 0), 15f);
        Check(!HasElevatedLook(104, 20f), "Highway uses one far for ground and elevated spans");
        Check(HasElevatedLook(241, 32f), "Arterial switches to far_elevated");
        var mixed = Build(241, 32f, line, Ranges((.25, .75)), out Material[] mixedMaterials);
        int plateVertices = 4 * Mathf.RoundToInt(150f / 15f) * 2;
        int farVertices = 12 * Mathf.RoundToInt(300f / 30f);
        Check(mixed.vertexCount == plateVertices + farVertices, $"Mixed arterial vertices {mixed.vertexCount} != {plateVertices}+{farVertices}");
        Check(mixedMaterials.Any(m => m.name.Contains("CONCRETE")), "Elevated span carries the girder material");
        var ground = Build(241, 32f, line, null, out Material[] groundMaterials);
        Check(ground.vertexCount == 4 * 40 && groundMaterials.All(m => !m.name.Contains("CONCRETE")), "Ground arterial stays a plate");
        var highway = Build(104, 20f, line, Ranges((.25, .75)), out _);
        Check(highway.vertexCount == 12 * 20, $"Highway tiles far everywhere: {highway.vertexCount}");
        report.AppendLine($"spans: 241 ground+elevated = {mixed.vertexCount} vertices ({string.Join(",", mixedMaterials.Select(m => m.name))}); 104 = {highway.vertexCount}");
        UnityEngine.Object.DestroyImmediate(mixed); UnityEngine.Object.DestroyImmediate(ground); UnityEngine.Object.DestroyImmediate(highway);

        Check(HasElevatedLook(421, 10f) && HasElevatedLook(471, 10f) && HasElevatedLook(472, 16f) && HasElevatedLook(503, 6f)
            && !HasElevatedLook(501, 6f) && !HasElevatedLook(502, 6f), "Rail elevated looks");
        var rail = Build(421, 10f, line, Ranges((.25, .75)), out _);
        Check(rail.vertexCount == plateVertices + farVertices, $"Mixed rail vertices {rail.vertexCount}");
        var station = Build(471, 10f, line, Ranges((.25, .75)), out Material[] stationMaterials);
        Check(station.vertexCount == 28 * 20 && stationMaterials.Any(m => m.name.Contains("ROADBED")) && stationMaterials.Any(m => m.name == "PATH_CONCRETE"),
            $"Station tiles far on the ground and far_elevated on the viaduct: {station.vertexCount}");
        var island = Build(472, 16f, line, Ranges((.25, .75)), out _);
        Check(island.vertexCount == 28 * 20, $"Island station tiles its platforms: {island.vertexCount}");
        var monorail = Build(501, 6f, line, null, out _);
        Check(monorail.vertexCount == 24 * 20, $"Monorail tiles its beams: {monorail.vertexCount}");
        var monorailStation = Build(502, 6f, line, null, out _);
        Check(monorailStation.vertexCount == 40 * 20, $"Monorail station tiles beams and platforms: {monorailStation.vertexCount}");
        report.AppendLine($"rails: 421 ground+elevated = {rail.vertexCount}; 471 = {station.vertexCount}; 472 = {island.vertexCount}; "
            + $"501 = {monorail.vertexCount}; 502 = {monorailStation.vertexCount} vertices per 600m");
        foreach (var mesh in new[] { rail, station, island, monorail, monorailStation }) UnityEngine.Object.DestroyImmediate(mesh);

        var ropeway = Build(601, 8f, line, null, out _);
        Check(ropeway.vertexCount == 24 * 20, $"Ropeway tiles its two cables: {ropeway.vertexCount}");
        var pipe = Build(1201, 1.8f, line, null, out _);
        Check(pipe.vertexCount == 24 * 20, $"Pipe tiles its two pipes: {pipe.vertexCount}");
        report.AppendLine($"others: 601 = {ropeway.vertexCount}; 1201 = {pipe.vertexCount} vertices per 600m");
        UnityEngine.Object.DestroyImmediate(ropeway); UnityEngine.Object.DestroyImmediate(pipe);
    }

    /// <summary>
    /// 道床を持たないモノレール(501)の長いパスは、本編の RoadPath.CreateFarSections が中心線に区間LODを置き、
    /// 遠い区間だけ遠景モデルを並べて近い区間には何も描かない。
    /// </summary>
    static void CheckFarSections()
    {
        var context = assembly.GetType("PathDrawContext");
        var road = assembly.GetType("RoadPath");
        var root = new GameObject("Monorail");
        var spline = road.GetMethod("BuildSpline").Invoke(null, new object[] { root, Line(new Vector3(0, 10, 0), new Vector3(600, 10, 0), 15f), false, null, null });
        context.GetProperty("PathVariant").SetValue(null, 501);
        context.GetProperty("PathWidth").SetValue(null, 6f);
        road.GetMethod("CreateFarSections").Invoke(null, new object[] { root, spline, 0.0, 1.0, false });
        context.GetProperty("PathVariant").SetValue(null, 0);
        context.GetProperty("PathWidth").SetValue(null, 0f);
        var sections = root.GetComponentInChildren(assembly.GetType("SplinePartLod"));
        Check(sections != null, "Bedless track gets far-only sections");
        int Shown(Vector3 camera)
        {
            var prepare = (IEnumerator)sections.GetType().GetMethod("PrepareAt", Private).Invoke(sections, new object[] { camera });
            while (prepare.MoveNext()) { }
            return root.GetComponentsInChildren<MeshFilter>().Sum(f => f.sharedMesh.vertexCount);
        }
        int far = Shown(new Vector3(300, 10, 20000)), near = Shown(new Vector3(300, 10, 0));
        Check(far > 0 && far % 24 == 0 && near == 0, $"Monorail sections: far {far} vertices, near {near}");
        report.AppendLine($"sections: 501 600m far = {far} vertices, near = {near}");
        UnityEngine.Object.DestroyImmediate(root);
    }

    /// <summary>1km の直線で、板・far・far_elevated の頂点数と生成時間を比べる。</summary>
    static void Measure()
    {
        var line = Line(Vector3.zero, new Vector3(1000, 0, 0), 15f);
        var cases = new (string label, int variant, float width, bool elevated)[]
        {
            ("plate (999, 20m)", PlateVariant, 20f, false), ("far (104, 20m)", 104, 20f, false), ("far_elevated (241, 32m)", 241, 32f, true),
            ("far_elevated (421, 10m)", 421, 10f, true), ("far_elevated (471, 10m)", 471, 10f, true), ("far_elevated (472, 16m)", 472, 16f, true),
            ("far (501, 6m)", 501, 6f, false), ("far (502, 6m)", 502, 6f, false), ("far (601, 8m)", 601, 8f, false),
            ("far (1201, 1.8m)", 1201, 1.8f, false),
        };
        foreach (var (label, variant, width, elevated) in cases)
        {
            var whole = elevated ? WholeElevated() : null;
            Build(variant, width, line, whole, out _);
            var watch = Stopwatch.StartNew();
            int vertices = 0;
            const int runs = 200;
            for (int i = 0; i < runs; i++)
            {
                var mesh = Build(variant, width, line, whole, out _);
                vertices = mesh.vertexCount;
                UnityEngine.Object.DestroyImmediate(mesh);
            }
            report.AppendLine($"1km {label}: {vertices} vertices, {watch.Elapsed.TotalMilliseconds / runs:F3} ms per build");
        }
    }

    /// <summary>
    /// 高さ height(既定は14mの高架)のパスを、遠景モデルを持たない板(左)と遠景モデル(右)で並べ、実FBXの橋脚の上に遠景がどう載るかを
    /// 遠く・横・斜め上から撮る。
    /// 橋脚は遠景モデルのバリアントのものを両方に置く。
    /// </summary>
    static void Compare(string name, int variant, int type, float width, int plate, object ranges, float height = 14f)
    {
        var scene = new GameObject(name);
        foreach (var (shown, x) in new[] { (plate, -220f), (variant, 220f) })
        {
            var spline = Line(new Vector3(x - 200, height, 0), new Vector3(x + 200, height, 0), 15f);
            Pillars(scene, spline, 900 + (int)x + variant, variant, type, width);
            AddFar(scene, shown, width, Lift(spline), ranges);
        }
        Ground(scene, 1600, 1200);
        float size = Mathf.Max(width, 10f);
        Shoot(scene, $"{name}-distant-plate.png", new Vector3(-370, 60, -470), new Vector3(-220, height - 4, 0), size * 1.25f, false);
        Shoot(scene, $"{name}-distant-far.png", new Vector3(70, 60, -470), new Vector3(220, height - 4, 0), size * 1.25f, false);
        Shoot(scene, $"{name}-side-plate.png", new Vector3(-220, height - 2, -400), new Vector3(-220, height - 2, 0), size * .5f, true);
        Shoot(scene, $"{name}-side-far.png", new Vector3(220, height - 2, -400), new Vector3(220, height - 2, 0), size * .5f, true);
        Shoot(scene, $"{name}-above-plate.png", new Vector3(-290, height + 46, -80), new Vector3(-210, height, 0), 40f, false);
        Shoot(scene, $"{name}-above-far.png", new Vector3(150, height + 46, -80), new Vector3(230, height, 0), 40f, false);
        UnityEngine.Object.DestroyImmediate(scene);
    }

    /// <summary>地上→高架→地上の6車線道路(241)。地上区間は板、高架区間は far_elevated。</summary>
    static void RenderArterial()
    {
        var scene = new GameObject("Arterial");
        var points = new List<Vector3>();
        for (float x = 0; x <= 600; x += 15)
        {
            float y = x < 150 || x > 450 ? .2f : x < 210 ? (x - 150) / 60 * 10 : x > 390 ? (450 - x) / 60 * 10 : 10;
            points.Add(new Vector3(x - 300, y, 0));
        }
        AddFar(scene, 241, 32f, points, Ranges((.3, .7)));
        Ground(scene, 1400, 1000);
        Shoot(scene, "arterial-distant.png", new Vector3(-420, 90, -460), new Vector3(0, 5, 0), 30f, false);
        UnityEngine.Object.DestroyImmediate(scene);
    }

    /// <summary>半径200mの4分円に並べ、30mのタイルがつながって曲がることを確かめる。</summary>
    static void RenderCurve()
    {
        var scene = new GameObject("Curve");
        var points = new List<Vector3>();
        for (int i = 0; i <= 21; i++)
        {
            float a = Mathf.PI / 2 * i / 21;
            points.Add(new Vector3(Mathf.Cos(a) * 200 - 100, 14, Mathf.Sin(a) * 200 - 100));
        }
        Pillars(scene, points, 1500, 104, 2, 20f);
        AddFar(scene, 104, 20f, Lift(points), null);
        Ground(scene, 1400, 1000);
        Shoot(scene, "curve-distant.png", new Vector3(-450, 260, -450), new Vector3(0, 10, 0), 24f, false);
        UnityEngine.Object.DestroyImmediate(scene);
    }

    static bool HasElevatedLook(int variant, float width)
        => (bool)farModel.GetMethod("HasElevatedLook").Invoke(null, new object[] { variant, 0, width });

    static Mesh Build(int variant, float width, List<Vector3> points, object ranges, out Material[] materials)
    {
        var args = new object[] { variant, 0, width, points, ranges, null };
        var mesh = (Mesh)farModel.GetMethod("Build").Invoke(null, args);
        materials = (Material[])args[5];
        Check(mesh != null, $"Build {variant}");
        return mesh;
    }

    static object Ranges(params (double from, double to)[] spans)
    {
        var array = Array.CreateInstance(rangeType, spans.Length);
        for (int i = 0; i < spans.Length; i++)
        {
            object range = Activator.CreateInstance(rangeType);
            rangeType.GetField("From").SetValue(range, spans[i].from);
            rangeType.GetField("To").SetValue(range, spans[i].to);
            array.SetValue(range, i);
        }
        return array;
    }

    static List<Vector3> Line(Vector3 a, Vector3 b, float step)
    {
        int count = Mathf.CeilToInt(Vector3.Distance(a, b) / step);
        return Enumerable.Range(0, count + 1).Select(i => Vector3.Lerp(a, b, (float)i / count)).ToList();
    }

    /// <summary>遠景の点列は路面(スプライン + BODY_ABOVE_SPLINE)。</summary>
    static List<Vector3> Lift(List<Vector3> spline) => spline.Select(p => p + Vector3.up * .1f).ToList();

    static object WholeElevated() => farModel.GetField("WholeElevated", Static).GetValue(null);

    static void Pillars(GameObject scene, List<Vector3> points, int id, int variant, int type, float width)
    {
        var path = Activator.CreateInstance(pathType);
        Set(path, "path_id", id); Set(path, "path_variant", variant); Set(path, "path_type", type);
        Set(path, "width", width); Set(path, "version", 1);
        Set(path, "start_point", new List<object> { points[0].x, points[0].y, points[0].z });
        Set(path, "end_point", new List<object> { points[points.Count - 1].x, points[points.Count - 1].y, points[points.Count - 1].z });
        Call("SavePathToCache", path);
        var root = new GameObject("Pillars");
        root.transform.SetParent(scene.transform);
        var road = assembly.GetType("RoadPath");
        var spline = road.GetMethod("BuildSpline").Invoke(null, new object[] { root, points, false, null, null });
        road.GetMethod("GeneratePillars").Invoke(null, new object[] { root, spline, 40f, 0f, path,
            $"Models/Paths/p{variant}", $"Models/Paths/p{type}", false, false });
        Check(root.GetComponentsInChildren<MeshFilter>().Length >= 8, "Real piers placed");
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>()) renderer.sharedMaterials = renderer.sharedMaterials.Select(Paint).ToArray();
    }

    static void AddFar(GameObject scene, int variant, float width, List<Vector3> points, object ranges)
    {
        var mesh = Build(variant, width, points, ranges, out Material[] materials);
        var go = new GameObject("Far" + variant);
        go.transform.SetParent(scene.transform);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = materials.Select(Paint).ToArray();
    }

    /// <summary>
    /// QA プロジェクトには本編の材質が無いので、材質名から色を決めて描く。
    /// 材質が無いのは道床を持たないモノレールの板で、本編ではアセットパックの道路の材質になるので舗装の色にする。
    /// </summary>
    static Material Paint(Material source)
    {
        string name = source != null ? source.name : "";
        Color color = name == "" || name.StartsWith("Road") || name.Contains("ASPHALT") ? new Color(.2f, .21f, .22f)
            : name == "BD_CONCRETE" || name == "BD_WHITE_WALL" ? new Color(.86f, .85f, .82f)
            : name.Contains("IRON") ? new Color(.42f, .3f, .24f)
            : name.Contains("WINDOW") ? new Color(.32f, .42f, .52f)
            : name.Contains("PIPELINE") ? new Color(.58f, .6f, .56f)
            : name.Contains("CONCRETE") ? new Color(.72f, .71f, .67f)
            : name.Contains("ROADBED") ? new Color(.48f, .43f, .38f)
            : name.Contains("PAINT") || name.Contains("METAL") ? new Color(.45f, .5f, .56f)
            : new Color(.9f, .2f, .6f);
        return new Material(Shader.Find("Standard")) { color = color, name = name };
    }

    static void Ground(GameObject scene, float x, float z)
    {
        var plane = GameObject.CreatePrimitive(PrimitiveType.Cube);
        UnityEngine.Object.DestroyImmediate(plane.GetComponent<Collider>());
        plane.transform.SetParent(scene.transform);
        plane.transform.position = new Vector3(0, -.5f, 0); plane.transform.localScale = new Vector3(x, 1, z);
        plane.GetComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(.38f, .48f, .25f) };
    }

    static void Shoot(GameObject scene, string file, Vector3 position, Vector3 target, float size, bool orthographic)
    {
        var light = new GameObject("Sun").AddComponent<Light>();
        light.type = LightType.Directional; light.intensity = 1.2f; light.transform.rotation = Quaternion.Euler(40, -35, 0);
        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.transform.position = position; camera.transform.LookAt(target);
        camera.orthographic = orthographic; camera.orthographicSize = size; camera.fieldOfView = size;
        camera.nearClipPlane = 1f; camera.farClipPlane = 5000f;
        camera.backgroundColor = new Color(.42f, .52f, .66f); camera.clearFlags = CameraClearFlags.SolidColor;
        var texture = new RenderTexture(1600, 800, 24) { antiAliasing = 4 };
        camera.targetTexture = texture; camera.Render();
        RenderTexture.active = texture;
        var image = new Texture2D(1600, 800, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, 1600, 800), 0, 0); image.Apply();
        File.WriteAllBytes(PathName(file), image.EncodeToPNG());
        RenderTexture.active = null; camera.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(image); UnityEngine.Object.DestroyImmediate(texture);
        UnityEngine.Object.DestroyImmediate(camera.gameObject); UnityEngine.Object.DestroyImmediate(light.gameObject);
    }

    static string PathName(string file) => Path.Combine(Path.GetDirectoryName(Application.dataPath), file);
}
