using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// Use the main DLL and the actual FBXs of the ferry pier (p702) in an isolated project to verify and render it on real Terrain:
// the path is level at the water surface whichever end is on land, the quay keeps to the right of the laying direction, the
// facilities stand on the deck only where it is clear of the ground, in order from the shore, without overlapping, and short
// piers drop what does not fit. Also reports the generation time.
[InitializeOnLoad]
public static class PierQA
{
    const int Variant = 702, PathFerry = 7;
    const float Width = 32f;
    static readonly string[] Parts = { "body", "far", "bollard", "light", "gate", "office", "parking", "shelter" };
    static Assembly runtime;
    static int checks;
    static string output;
    static readonly List<string> stats = new List<string>();

    static PierQA()
    {
        if (SessionState.GetBool("PierQA", false)) EditorApplication.delayCall += Start;
    }

    public static void Run()
    {
        ModelPrefabGenerator.SyncAll();
        AssetDatabase.SaveAssets();
        SessionState.SetBool("PierQA", true);
        EditorApplication.EnterPlaymode();
    }

    static Type T(string name) => runtime.GetType(name, true);
    static void Require(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }
    static void Set(object target, string name, object value) => target.GetType().GetField(name).SetValue(target, value);

    static void Start()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.delayCall += Start; return; }
        SessionState.SetBool("PierQA", false);
        var args = Environment.GetCommandLineArgs();
        string root = args[Array.IndexOf(args, "-sourceRoot") + 1];
        output = root + "/Temp/PierQA";
        if (Directory.Exists(output + "/Captures")) Directory.Delete(output + "/Captures", true);
        Directory.CreateDirectory(output + "/Captures");
        try
        {
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
            {
                foreach (string dir in new[] { "Temp/bin/Debug", "Library/ScriptAssemblies", "Assets/Plugins" })
                {
                    string file = Path.Combine(root, dir, new AssemblyName(e.Name).Name + ".dll");
                    if (File.Exists(file)) return Assembly.LoadFrom(file);
                }
                return null;
            };
            runtime = Assembly.LoadFrom(root + "/Temp/bin/Debug/Assembly-CSharp.dll");
            Suite();
            File.WriteAllText(output + "/result.txt", "PASS checks=" + checks + "\n" + string.Join("\n", stats));
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            File.WriteAllText(output + "/result.txt", "FAIL " + e + "\n" + string.Join("\n", stats));
            UnityEngine.Debug.LogException(e);
            EditorApplication.Exit(1);
        }
    }

    const int RES = 1025;
    const float SPAN = 1000f, TOP = 300f, BASE = -100f;
    // The shore runs along z=0 with the sea toward +z. A beach rising gently inland with a slight roll.
    static float Gentle(float x, float z) => -.12f * z + .25f * Mathf.Sin(x / 23f);
    // A steep bank dropping into deep water.
    static float Steep(float x, float z) => z < 0 ? Mathf.Min(14f, -.45f * z) : -.3f * z;
    // Low flat land that never reaches the deck.
    static float Low(float x, float z) => z < 0 ? 1.2f : Mathf.Max(-8f, 1.2f - .4f * z);

    sealed class Case
    {
        public string name; public Func<float, float, float> ground; public Vector2 land, water; public bool reversed;
        public int facilities;   // How many of gate, office, parking, shelter fit
    }

    static void Suite()
    {
        var manager = new GameObject("Models").AddComponent(T("ModelManager"));
        T("ModelManager").GetField("<Instance>k__BackingField", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, manager);
        var cache = (IDictionary)T("ModelManager").GetField("_modelCache", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(manager);
        var size = new Dictionary<string, Bounds>();
        foreach (string part in Parts)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Models/Paths/p{Variant}/{part}.fbx");
            Require(prefab != null, "FBX imported: " + part);
            var mesh = prefab.GetComponentInChildren<MeshFilter>().sharedMesh;
            Require(mesh.isReadable, "Readable: " + part);
            cache[$"Models/Paths/p{Variant}/{part}"] = prefab;
            size[part] = mesh.bounds;
            // Every part keeps to the quay on the right of the laying direction, inside the path's width.
            Require(mesh.bounds.min.x > 7.5f && mesh.bounds.max.x <= Width / 2 + .001f, $"{part} leaves the quay: x {mesh.bounds.min.x:F2}..{mesh.bounds.max.x:F2}");
        }
        float deck = size["body"].max.y;
        Require(Mathf.Abs(size["far"].max.y - deck) < .001f, "The distant model's deck differs from the body's");
        foreach (string part in Parts.Skip(2))
            Require(size[part].min.y >= deck - .001f, $"{part} sinks below the deck: {size[part].min.y:F3} < {deck:F3}");

        var store = new GameObject("QA_Master").AddComponent(T("MasterDataStore"));
        var masters = (IDictionary)T("MasterDataStore").GetField("pathMasterById", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(store);
        var master = Activator.CreateInstance(T("PathMasterItem"));
        Set(master, "width", Width); Set(master, "lanes", 1); Set(master, "model_type", "pier"); Set(master, "follow_terrain", false);
        masters[Variant] = master;
        T("MasterDataStore").GetField("<IsInitialized>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(store, true);

        var data = new TerrainData { heightmapResolution = RES, size = new Vector3(SPAN, TOP, SPAN) };
        var terrainObject = Terrain.CreateTerrainGameObject(data);
        terrainObject.transform.position = new Vector3(-SPAN / 2, BASE, -SPAN / 2);
        var terrain = terrainObject.GetComponent<Terrain>();
        terrain.drawInstanced = false;
        terrain.materialTemplate = new Material(Shader.Find("Standard")) { color = new Color(.36f, .46f, .26f) };
        var groundHeight = T("Utils").GetMethod("GetGroundHeight");
        float Ground(Vector3 p) => (float)groundHeight.Invoke(null, new object[] { p });

        var sea = GameObject.CreatePrimitive(PrimitiveType.Plane);
        sea.transform.localScale = new Vector3(100, 1, 100);
        sea.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(.06f, .22f, .32f) };
        GameObject ferry = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Vehicles/30/0.fbx");
        Require(ferry != null, "Ferry FBX imported");

        var cases = new[]
        {
            new Case { name = "gentle", ground = Gentle, land = new Vector2(0, -30), water = new Vector2(0, 90), facilities = 4 },
            new Case { name = "gentle-reversed", ground = Gentle, land = new Vector2(0, -30), water = new Vector2(0, 90), reversed = true, facilities = 4 },
            new Case { name = "steep-oblique", ground = Steep, land = new Vector2(-40, -25), water = new Vector2(30, 75), facilities = 4 },
            new Case { name = "low-long", ground = Low, land = new Vector2(60, -60), water = new Vector2(60, 180), facilities = 4 },
            new Case { name = "short", ground = Gentle, land = new Vector2(0, -12), water = new Vector2(0, 28), facilities = 3 },
            new Case { name = "tiny", ground = Steep, land = new Vector2(0, -6), water = new Vector2(0, 9), facilities = 1 },
        };
        var level = T("PathManager").GetMethod("LevelFerryPath");
        var generator = Activator.CreateInstance(T("PierPath"));
        var generate = T("PierPath").GetMethod("Generate");
        var setback = Activator.CreateInstance(T("SidewalkSetback"));
        var watch = new Stopwatch();
        var pathManager = new GameObject("QA_Paths").AddComponent(T("PathManager"));

        foreach (Case c in cases)
        {
            var heights = new float[RES, RES];
            float cell = SPAN / (RES - 1);
            for (int z = 0; z < RES; z++)
                for (int x = 0; x < RES; x++) heights[z, x] = (c.ground(x * cell - SPAN / 2, z * cell - SPAN / 2) - BASE) / TOP;
            data.SetHeights(0, 0, heights);
            Physics.SyncTransforms();
            T("Utils").GetMethod("InvalidateHeightCache").Invoke(null, null);

            // Stored heights: relative Y 0 on the terrain at the land end and on the water surface (0) at the water end.
            var landPoint = new Vector3(c.land.x, 0, c.land.y);
            landPoint.y = Ground(landPoint);
            var waterPoint = new Vector3(c.water.x, 0, c.water.y);
            Require(landPoint.y > 0 && Ground(waterPoint) < 0, $"{c.name}: the case's ends are not on land and water");
            var stored = c.reversed ? new List<Vector3> { waterPoint, landPoint } : new List<Vector3> { landPoint, waterPoint };
            var points = (List<Vector3>)level.Invoke(null, new object[] { PathFerry, stored });
            Require(points.All(p => p.y == 0f), $"{c.name}: the leveled path is not at the water surface");
            Require(stored[0].y != stored[1].y && ReferenceEquals(level.Invoke(null, new object[] { 1, stored }), stored), $"{c.name}: leveling touched the stored points or a road");

            var path = Activator.CreateInstance(T("GeneratedModels.PathSummary"));
            Set(path, "path_id", 1); Set(path, "path_variant", Variant); Set(path, "path_type", PathFerry); Set(path, "width", Width);
            Set(path, "start_node_id", 1); Set(path, "end_node_id", 2);
            Set(path, "status", T("Constants").GetField("STATUS_ACTIVE").GetValue(null));
            Set(path, "start_point", new List<object> { stored[0].x, 0f, stored[0].z });
            Set(path, "end_point", new List<object> { stored[1].x, 0f, stored[1].z });

            Vector3 forward = (points[1] - points[0]).normalized, right = Vector3.Cross(Vector3.up, forward);
            Vector3 seaward = new Vector3(c.water.x - c.land.x, 0, c.water.y - c.land.y).normalized;
            float length = Vector3.Distance(points[0], points[1]);
            float deckTop = .1f + deck;
            Vector3 Local(Vector3 world) => new Vector3(Vector3.Dot(world - points[0], right), world.y, Vector3.Dot(world - new Vector3(c.land.x, 0, c.land.y), seaward));

            // The path manager levels the same line for detailed and distant drawing. Without coastline data the isolated project
            // has no water surface, so the stored water end sits on the seabed there.
            float lowest = Ground(waterPoint) + (float)T("RoadPartHeights").GetField("ROAD_SPLINE_OFFSET").GetRawConstantValue();
            foreach (string method in new[] { "CalculatePathPoints", "CalculateFarPoints" })
            {
                var drawn = (List<Vector3>)T("PathManager").GetMethod(method).Invoke(pathManager, method == "CalculatePathPoints" ? new object[] { path, true } : new object[] { path });
                Require(drawn != null && drawn.Count >= 2 && drawn.All(p => Mathf.Abs(p.y - lowest) < .01f),
                    $"{c.name}: {method} is not level at the water end ({string.Join(" ", drawn?.Select(p => p.y.ToString("F2")) ?? new string[0])}, expected {lowest:F2})");
            }
            // The distant model keeps the quay on the same side at the same height.
            var farArgs = new object[] { Variant, 0, Width, points, null, null };
            var farMesh = (Mesh)T("PathFarModel").GetMethod("Build").Invoke(null, farArgs);
            Require(farMesh != null, $"{c.name}: no distant model");
            var farVertices = farMesh.vertices.Select(Local).ToList();
            Require(Mathf.Abs(farVertices.Max(v => v.y) - deck) < .01f && farVertices.All(v => v.x > 7.9f && v.x < 16.1f),
                $"{c.name}: distant quay top {farVertices.Max(v => v.y):F2}, x {farVertices.Min(v => v.x):F2}..{farVertices.Max(v => v.x):F2}");
            UnityEngine.Object.DestroyImmediate(farMesh);

            GameObject Build(string lod)
            {
                T("PathDrawContext").GetMethod("Begin").Invoke(null, new object[] { Enum.Parse(T("DrawLod"), lod), 0d, 1d });
                try
                {
                    object result = generate.Invoke(generator, new[] { path, points, setback, setback });
                    UnityEngine.Object.DestroyImmediate((Mesh)result.GetType().GetProperty("Mesh").GetValue(result));
                    return (GameObject)result.GetType().GetProperty("GeneratedObject").GetValue(result);
                }
                finally { T("PathDrawContext").GetMethod("End").Invoke(null, null); }
            }

            double best = double.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                watch.Restart();
                GameObject timed = Build("Normal");
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
                UnityEngine.Object.DestroyImmediate(timed);
            }
            UnityEngine.Object.DestroyImmediate(Build("Close"));
            GameObject pier = Build("Normal");

            // The quay is level and on the right of the laying direction.
            var bodyVertices = new List<Vector3>();
            Transform facilities = pier.transform.Find("PierFacilities");
            foreach (var filter in pier.GetComponentsInChildren<MeshFilter>())
            {
                if (facilities != null && filter.transform.IsChildOf(facilities)) continue;
                foreach (Vector3 v in filter.sharedMesh.vertices) bodyVertices.Add(Local(filter.transform.TransformPoint(v)));
            }
            Require(bodyVertices.Count > 0, $"{c.name}: no quay");
            Require(Mathf.Abs(bodyVertices.Max(v => v.y) - deckTop) < .01f, $"{c.name}: deck top {bodyVertices.Max(v => v.y):F3}, expected {deckTop:F3}");
            Require(bodyVertices.Where(v => v.y > deckTop - .01f).All(v => v.x > 7.9f && v.x < 16.1f), $"{c.name}: the deck is not on the right of the laying direction");
            Require(bodyVertices.Min(v => v.z) < .5f && bodyVertices.Max(v => v.z) > length - .5f, $"{c.name}: the quay does not run the whole path");

            // Facilities: on the deck, inside the quay, clear of the ground, in order from the shore, without overlapping.
            var placed = new List<(string part, float from, float to)>();
            int Count(string part) => placed.Count(p => p.part == part);
            if (facilities != null)
                foreach (Transform child in facilities)
                {
                    string part = child.name.Replace("(Clone)", "");
                    var corners = new List<Vector3>();
                    foreach (var filter in child.GetComponentsInChildren<MeshFilter>())
                        foreach (Vector3 v in filter.sharedMesh.vertices) corners.Add(filter.transform.TransformPoint(v));
                    var local = corners.Select(Local).ToList();
                    Require(Mathf.Abs(local.Min(v => v.y) - deckTop) < .06f, $"{c.name}: {part} does not stand on the deck ({local.Min(v => v.y):F3})");
                    Require(local.Min(v => v.x) > 7.9f && local.Max(v => v.x) < 16.1f, $"{c.name}: {part} leaves the quay ({local.Min(v => v.x):F2}..{local.Max(v => v.x):F2})");
                    Require(local.Min(v => v.z) > 0f && local.Max(v => v.z) < length + .01f, $"{c.name}: {part} leaves the path ({local.Min(v => v.z):F2}..{local.Max(v => v.z):F2} of {length:F1})");
                    Require(corners.All(v => Ground(v) < deckTop), $"{c.name}: {part} stands where the ground covers the deck");
                    placed.Add((part, local.Min(v => v.z), local.Max(v => v.z)));
                }
            string[] order = { "gate", "office", "parking", "shelter" };
            var big = placed.Where(p => order.Contains(p.part)).OrderBy(p => p.from).ToList();
            Require(big.Count == c.facilities, $"{c.name}: {big.Count} facilities ({string.Join(",", big.Select(p => p.part))}), expected {c.facilities}");
            var ranks = big.Select(p => Array.IndexOf(order, p.part)).ToList();
            Require(ranks.SequenceEqual(ranks.OrderBy(r => r).Distinct()), $"{c.name}: facilities out of order: {string.Join(",", big.Select(p => p.part))}");
            for (int i = 1; i < big.Count; i++)
                Require(big[i].from - big[i - 1].to > 1.5f, $"{c.name}: {big[i - 1].part} and {big[i].part} are {big[i].from - big[i - 1].to:F2}m apart");
            foreach (var lamp in placed.Where(p => p.part == "light"))
                Require(big.All(f => lamp.to < f.from || lamp.from > f.to), $"{c.name}: a lamp post stands inside a facility");
            float shore = placed.Count > 0 ? placed.Min(p => p.from) : length;
            if (c.facilities > 0) Require(Count("bollard") >= Mathf.FloorToInt((length - shore) / 12f), $"{c.name}: {Count("bollard")} bollards on {length - shore:F0}m of clear deck");

            stats.Add($"{c.name}: length {length:F0}m, clear deck from {shore:F1}m, {string.Join("+", big.Select(p => p.part))}, {Count("bollard")} bollards, {Count("light")} lamp posts, generation {best:F2}ms");

            // Colors only: the isolated project has neither the game's pipeline nor its shared materials.
            var shown = new List<GameObject> { pier };
            if (length > 80f)
            {
                var ship = UnityEngine.Object.Instantiate(ferry, Vector3.Lerp(points[0], points[1], c.reversed ? .38f : .62f) + Vector3.up * .1f, Quaternion.LookRotation(forward));
                shown.Add(ship);
            }
            foreach (var renderer in shown.SelectMany(go => go.GetComponentsInChildren<Renderer>()))
                renderer.sharedMaterials = renderer.sharedMaterials.Select(source => new Material(Shader.Find("Standard"))
                { color = source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") : source.color }).ToArray();
            Vector3 middle = new Vector3((c.land.x + c.water.x) / 2, 2, (c.land.y + c.water.y) / 2) + Vector3.Cross(Vector3.up, forward) * 12;
            float azimuth = Mathf.Atan2(seaward.x, seaward.z) * Mathf.Rad2Deg;
            Capture(c.name, middle, length * .5f, 38f, azimuth + (c.reversed ? -55f : 55f) + 180f);
            Capture(c.name + "-side", middle, length * .5f, 6f, azimuth + (c.reversed ? -90f : 90f));
            if (big.Count > 0)
            {
                Vector3 shoreAt = new Vector3(c.land.x, 0, c.land.y) + seaward * (shore + 14f) + Vector3.Cross(Vector3.up, forward) * 12 + Vector3.up * 3;
                Capture(c.name + "-shore", shoreAt, 18f, 22f, azimuth + (c.reversed ? -40f : 40f) + 180f);
            }
            foreach (GameObject go in shown) UnityEngine.Object.DestroyImmediate(go);
        }
    }

    static void Capture(string name, Vector3 target, float radius, float elevation, float azimuth)
    {
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional; sun.intensity = 1.3f; sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(48, -30, 0);
        RenderSettings.ambientLight = new Color(.55f, .58f, .62f);
        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.fieldOfView = 40f; camera.nearClipPlane = .3f; camera.farClipPlane = 4000f;
        camera.backgroundColor = new Color(.55f, .66f, .78f); camera.clearFlags = CameraClearFlags.SolidColor;
        float distance = radius / Mathf.Sin(20f * Mathf.Deg2Rad) * 1.05f;
        camera.transform.position = target + Quaternion.Euler(elevation, azimuth, 0) * Vector3.back * distance;
        camera.transform.LookAt(target);
        var rt = new RenderTexture(1600, 1000, 24);
        camera.targetTexture = rt; camera.Render();
        RenderTexture.active = rt;
        var image = new Texture2D(1600, 1000, TextureFormat.RGB24, false);
        image.ReadPixels(new UnityEngine.Rect(0, 0, 1600, 1000), 0, 0); image.Apply();
        File.WriteAllBytes(output + "/Captures/" + name + ".png", image.EncodeToPNG());
        RenderTexture.active = null; camera.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(image); UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(camera.gameObject); UnityEngine.Object.DestroyImmediate(sun.gameObject);
    }
}
