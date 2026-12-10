using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Use the main DLL, the farms' actual FBXs, and the URP in an isolated project to verify and render every farm exterior (standing and
// cut grain, ridges, greenhouses, pasture, cattle barns) on sloped terrain at the normal and close-up levels: each exterior takes the
// parts of its own folder alone, the crop is a surface cut to the parcel, houses stand even on the smallest parcel, a close-up crop
// stands its ears, and the textured materials carry their images.
[InitializeOnLoad]
public static class FarmGroundQA
{
    const int MODEL_FARM = 27;
    static Assembly assembly;
    static int checks;
    static string output;
    static readonly List<string> stats = new List<string>();

    static FarmGroundQA()
    {
        if (SessionState.GetBool("FarmGroundQA", false)) EditorApplication.delayCall += Start;
    }

    public static void Run()
    {
        SessionState.SetBool("FarmGroundQA", true);
        GraphicsSettings.defaultRenderPipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
        QualitySettings.renderPipeline = GraphicsSettings.defaultRenderPipeline;
        PlayerSettings.colorSpace = ColorSpace.Linear;
        foreach (string path in Directory.GetFiles("Assets/Models/Buildings", "*.fbx", SearchOption.AllDirectories))
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(path.Replace('\\', '/'));
            if (!importer.isReadable) { importer.isReadable = true; importer.SaveAndReimport(); }
        }
        EditorApplication.EnterPlaymode();
    }

    static void Require(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }

    static void Start()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.delayCall += Start; return; }
        SessionState.SetBool("FarmGroundQA", false);
        var args = Environment.GetCommandLineArgs();
        string root = args[Array.IndexOf(args, "-sourceRoot") + 1];
        output = root + "/Temp/FarmGroundQA";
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
            assembly = Assembly.LoadFrom(root + "/Temp/bin/Debug/Assembly-CSharp.dll");
            Suite();
            File.WriteAllText(output + "/result.txt", "PASS checks=" + checks + "\n" + string.Join("\n", stats));
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            File.WriteAllText(output + "/result.txt", "FAIL " + e + "\n" + string.Join("\n", stats));
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
    }

    static object Field(object value, string name) => value.GetType().GetField(name)?.GetValue(value) ?? value.GetType().GetProperty(name)?.GetValue(value);

    // A part's extent about its origin, measured as the main assembly does.
    static Bounds Extent(GameObject model)
    {
        bool any = false; var bounds = new Bounds();
        foreach (var filter in model.GetComponentsInChildren<MeshFilter>())
            foreach (var v in filter.sharedMesh.vertices)
            { var w = filter.transform.TransformPoint(v); if (any) bounds.Encapsulate(w); else { bounds = new Bounds(w, Vector3.zero); any = true; } }
        return bounds;
    }

    static bool Inside(Vector2[] polygon, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            if ((polygon[i].y > p.y) != (polygon[j].y > p.y) && p.x < (polygon[j].x - polygon[i].x) * (p.y - polygon[i].y) / (polygon[j].y - polygon[i].y) + polygon[i].x) inside = !inside;
        return inside;
    }

    static Vector2[] Box(float width, float depth) => new[] { new Vector2(-width / 2, -depth / 2), new Vector2(width / 2, -depth / 2), new Vector2(width / 2, depth / 2), new Vector2(-width / 2, depth / 2) };

    static void Suite()
    {
        var lit = Shader.Find("Custom/DepthOffsetLit");
        var terrainShader = Shader.Find("Tests/DepthOffsetTerrainQA");
        Require(lit != null && terrainShader != null, "Missing depth-offset shaders");
        var converted = new Dictionary<Material, Material>();
        Material Offset(Material source)
        {
            if (source == null || source.shader == lit) return source;
            if (!converted.TryGetValue(source, out Material material)) converted[source] = material = new Material(source) { shader = lit };
            return material;
        }

        // Grassland rising 6% away from the road, with gentle swells.
        const int res = 1025;
        const float span = 1000f;
        var data = new TerrainData { heightmapResolution = res, size = new Vector3(span, 200, span) };
        var heights = new float[res, res];
        float cell = span / (res - 1);
        for (int z = 0; z < res; z++)
            for (int x = 0; x < res; x++)
            {
                float wx = x * cell, wz = z * cell;
                heights[z, x] = (60 + .06f * wz + 2f * Mathf.Sin(wx / 31f) * Mathf.Cos(wz / 43f)) / 200f;
            }
        data.SetHeights(0, 0, heights);
        var terrainObject = Terrain.CreateTerrainGameObject(data);
        terrainObject.transform.position = new Vector3(-span / 2, 0, -span / 2);
        var terrain = terrainObject.GetComponent<Terrain>();
        terrain.drawInstanced = false;
        terrain.heightmapPixelError = (float)assembly.GetType("LocalConstants").GetField("TERRAIN_HEIGHTMAP_PIXEL_ERROR").GetRawConstantValue();
        var grass = new Material(terrainShader);
        grass.SetColor("_BaseColor", new Color(.42f, .5f, .3f));
        grass.SetFloat("_Smoothness", .1f);
        terrain.materialTemplate = grass;
        Physics.SyncTransforms();
        assembly.GetType("Utils").GetMethod("InvalidateHeightCache").Invoke(null, null);
        Capture("warmup", Vector3.zero, 10f, 30f, 0f);

        // The game resolves the fence through ModelManager; give it the actual FBXs.
        var managerType = assembly.GetType("ModelManager");
        var manager = new GameObject("Models").AddComponent(managerType);
        var cache = (IDictionary)managerType.GetField("_modelCache", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(manager);
        foreach (string path in Directory.GetFiles("Assets/Models/Buildings", "*.fbx", SearchOption.AllDirectories))
        {
            string asset = path.Replace('\\', '/');
            if (asset.Contains("/Materials/") || asset.Contains("/Textures/")) continue;
            cache[asset.Substring("Assets/".Length, asset.Length - "Assets/".Length - 4)] = AssetDatabase.LoadAssetAtPath<GameObject>(asset);
        }

        var layout = assembly.GetType("OpenSpaceLayout");
        var builder = assembly.GetType("OpenSpaceBuildingMeshBuilder");
        var utils = assembly.GetType("BuildingMeshUtils");
        Type lodType = assembly.GetType("DrawLod");
        var ground = assembly.GetType("Utils").GetMethod("GetGroundHeight");
        float Ground(float x, float z) => (float)ground.Invoke(null, new object[] { new Vector3(x, 1000f, z) });
        Require((bool)layout.GetMethod("OwnFolderParts").Invoke(null, new object[] { MODEL_FARM }), "A farm does not take the parts of its own folder alone");

        Vector2[] wedge = { new Vector2(-45, -40), new Vector2(45, -40), new Vector2(25, 40), new Vector2(-40, 20) };
        // (name, exterior folder, parcel with the road-facing edge first, crop, least houses, least animals, least bales, fenced)
        var farms = new (string name, string folder, Vector2[] parcel, bool crop, int houses, int animals, int bales, bool fenced)[]
        {
            ("wheat", "a1000/0", wedge, true, 0, 0, 0, false),
            ("wheat-smallest", "a1000/0", Box(32, 32), true, 0, 0, 0, false),
            ("green-wheat", "a1000/300", Box(60, 50), true, 0, 0, 0, false),
            ("stubble", "a1000/600", Box(60, 50), true, 0, 0, 3, false),
            ("ridges", "a1002/0", wedge, true, 0, 0, 0, false),
            ("greenhouses", "a1002/500", wedge, false, 8, 0, 0, false),
            ("greenhouses-smallest", "a1002/500", Box(32, 32), false, 2, 0, 0, false),
            ("pasture", "a1003/0", Box(60, 50), false, 0, 4, 0, true),
            ("barns", "a1003/500", wedge, false, 3, 0, 0, false),
            ("barns-smallest", "a1003/500", Box(32, 32), false, 1, 0, 0, false),
            ("barns-narrow", "a1003/500", Box(14, 80), false, 1, 0, 0, false),
        };
        foreach (var farm in farms)
        {
            // Parts of the exterior's own folder: the standard models, with their close-up models apart.
            var parts = new Dictionary<string, GameObject>();
            var close = new Dictionary<string, GameObject>();
            var sizes = new Dictionary<string, Vector2>();
            var tops = new Dictionary<string, float>();
            foreach (string file in Directory.GetFiles("Assets/Models/Buildings/" + farm.folder, "*.fbx"))
            {
                string part = Path.GetFileNameWithoutExtension(file);
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(file.Replace('\\', '/'));
                Require(model != null, "Cannot load " + file);
                if (part.EndsWith("_far")) continue;
                if (part.EndsWith("_close")) { close[part.Substring(0, part.Length - "_close".Length)] = model; continue; }
                parts[part] = model;
                if (part.StartsWith("fence") || model.GetComponentsInChildren<MeshFilter>().Length == 0) continue;
                Bounds b = Extent(model);
                sizes[part] = new Vector2(2 * Mathf.Max(-b.min.x, b.max.x), 2 * Mathf.Max(-b.min.z, b.max.z));
                tops[part] = b.max.y;
            }
            foreach (var pair in parts)
                if (pair.Key.StartsWith("site_house") || pair.Key == "site_shed")
                    Require(File.Exists($"Assets/Models/Buildings/{farm.folder}/{pair.Key}_far.fbx"), $"{farm.name}: {pair.Key} has no distant model");

            object plan = layout.GetMethod("Create").Invoke(null, new object[] { farm.parcel, MODEL_FARM, .3f, .5f, sizes, tops });
            Require((bool)Field(plan, "Bare"), farm.name + ": a farm keeps its terrain");
            var props = ((IEnumerable)Field(plan, "Props")).Cast<object>().ToList();
            string Part(object prop) => (string)Field(prop, "Part");
            foreach (object prop in props) Require(Inside(farm.parcel, (Vector2)Field(prop, "Position")), $"{farm.name}: {Part(prop)} lies off the parcel");
            var surfaces = ((IEnumerable)Field(plan, "Surfaces")).Cast<object>().ToList();
            var crops = surfaces.Where(surface => Field(surface, "Rows") != null).ToList();
            var ears = (ICollection)Field(plan, "Ears");
            int houses = props.Count(p => Part(p).StartsWith("site_house")), animals = props.Count(p => Part(p).StartsWith("site_animal"));
            int bales = props.Count(p => Part(p).StartsWith("site_bale"));
            Require((crops.Count > 0) == farm.crop, $"{farm.name}: {crops.Count} crop surfaces");
            Require(houses >= farm.houses && animals >= farm.animals && bales >= farm.bales, $"{farm.name}: {houses} houses, {animals} animals, {bales} bales");
            Require((Field(plan, "Gate") != null) == farm.fenced, farm.name + ": gate");
            if (farm.crop)
            {
                // The crop covers the parcel up to its margin, and a crop with height has an edge and ears.
                float covered = crops.Sum(surface => Area((Vector2[])Field(surface, "Polygon")));
                Require(covered > .9f * Area(farm.parcel), $"{farm.name}: the crop covers {covered:F0} m2 of {Area(farm.parcel):F0} m2");
                bool raised = tops["site_crop"] >= .15f;
                Require(crops.All(surface => (Field(surface, "Side") != null) == raised), farm.name + ": crop edge");
                Require((ears.Count > 0) == parts.ContainsKey("site_ears"), $"{farm.name}: {ears.Count} runs of ears");
                var top = parts["site_crop"].GetComponentInChildren<Renderer>().sharedMaterial;
                Require(top.GetTexture("_BaseMap") != null, farm.name + ": the crop's material has no image");
                if (parts.TryGetValue("site_ears", out GameObject card))
                {
                    var cut = card.GetComponentInChildren<Renderer>().sharedMaterial;
                    Require(cut.shader == lit && cut.IsKeywordEnabled("_ALPHATEST_ON") && cut.GetFloat("_Cull") == 0f && cut.GetTexture("_BaseMap") != null,
                        farm.name + ": the ears' material does not cut its image out on both faces");
                }
            }

            var center = new Vector3(0, Ground(0, 0), 0);
            float radius = farm.parcel.Max(p => p.magnitude);
            Vector2 u = (farm.parcel[1] - farm.parcel[0]).normalized, v = new Vector2(-u.y, u.x);
            float inward = Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg;
            var counts = new Dictionary<string, int>();
            foreach (string level in new[] { "Normal", "Close" })
            {
                utils.GetProperty("CurrentDrawLod").SetValue(null, Enum.Parse(lodType, level));
                var used = new Dictionary<string, GameObject>(parts);
                if (level == "Close") foreach (var pair in close) used[pair.Key] = pair.Value;
                object result;
                try
                {
                    result = builder.GetMethod("Build").Invoke(null, new object[] { plan, used, center, true, null, null, farm.fenced ? farm.folder.Split('/')[0] : null, null });
                }
                finally { utils.GetProperty("CurrentDrawLod").SetValue(null, Enum.Parse(lodType, "Normal")); }
                var mesh = (Mesh)Field(result, "Mesh");
                var materials = (Material[])Field(result, "Materials");
                Require(mesh != null && mesh.vertexCount > 0 && materials.All(m => m != null), $"{farm.name} {level}: empty mesh or missing material");
                Require(Field(result, "ColliderMesh") != null, $"{farm.name} {level}: nothing to click on");
                counts[level] = mesh.vertexCount;
                var go = new GameObject("Farm");
                go.transform.position = center;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = materials.Select(Offset).ToArray();
                string tag = farm.name + (level == "Close" ? "-close" : "");
                Capture(tag, center, radius * .8f, 42f, inward + 25f);
                Capture(tag + "-low", center + new Vector3(u.x, 0, u.y) * 4f - new Vector3(v.x, 0, v.y) * (radius * .35f), Mathf.Min(radius * .35f, 14f), 13f, inward - 30f);
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate((Mesh)Field(result, "ColliderMesh"));
            }
            if (ears.Count > 0) Require(counts["Close"] > counts["Normal"], farm.name + ": the close-up crop stands no ears");
            stats.Add($"{farm.name}: {houses} houses, {animals} animals, {bales} bales, {props.Count} props, {crops.Count} crops, {ears.Count} runs of ears, "
                + $"vertices {counts["Normal"]} normal / {counts["Close"]} close");
        }
        UnityEngine.Object.DestroyImmediate(terrainObject);
    }

    static float Area(Vector2[] polygon)
    {
        float area = 0;
        for (int i = 0; i < polygon.Length; i++)
        {
            Vector2 a = polygon[i], b = polygon[(i + 1) % polygon.Length];
            area += a.x * b.y - b.x * a.y;
        }
        return Mathf.Abs(area) * .5f;
    }

    static void Capture(string name, Vector3 target, float radius, float elevation, float azimuth)
    {
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional; sun.intensity = 1.4f; sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(48, -30, 0);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.45f, 0.48f, 0.52f);
        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.fieldOfView = 40f; camera.nearClipPlane = 0.3f; camera.farClipPlane = 3000f;
        camera.backgroundColor = new Color(0.55f, 0.66f, 0.78f); camera.clearFlags = CameraClearFlags.SolidColor;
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
