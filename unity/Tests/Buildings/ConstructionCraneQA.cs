using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class ConstructionCraneQA
{
    static int checks;
    static void Require(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception(message);
    }

    [InitializeOnLoadMethod]
    static void Resume()
    {
        EditorApplication.delayCall += () => {
            if (SessionState.GetBool("ConstructionCraneQA.Pending", false) && EditorApplication.isPlaying)
            {
                SessionState.SetBool("ConstructionCraneQA.Pending", false);
                Run();
            }
        };
    }

    public static void Run()
    {
        if (!EditorApplication.isPlaying)
        {
            GraphicsSettings.defaultRenderPipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            QualitySettings.renderPipeline = GraphicsSettings.defaultRenderPipeline;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            SessionState.SetBool("ConstructionCraneQA.Pending", true);
            EditorApplication.EnterPlaymode();
            return;
        }
        string[] args = Environment.GetCommandLineArgs();
        string root = args[Array.IndexOf(args, "-sourceRoot") + 1];
        string report = root + "/Temp/ConstructionCraneQA/result.txt";
        try
        {
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
                foreach (string dir in new[] { "Temp/bin/Debug", "Library/ScriptAssemblies", "Assets/Plugins" })
                {
                    string file = Path.Combine(root, dir, new AssemblyName(e.Name).Name + ".dll");
                    if (File.Exists(file)) return Assembly.LoadFrom(file);
                }
                return null;
            };
            var assembly = Assembly.LoadFrom(root + "/Temp/bin/Debug/Assembly-CSharp.dll");
            Type animator = assembly.GetType("ConstructionCraneAnimator");
            var evaluate = (Func<int, double, float>)Delegate.CreateDelegate(typeof(Func<int, double, float>), animator.GetMethod("EvaluateYaw"));
            UnityEngine.Random.InitState(274);
            var randomBefore = UnityEngine.Random.state;
            float maxSpeed = 0;
            bool clockwise = false, counterclockwise = false, paused = false;
            foreach (int id in new[] { 1, 2, 91, 700, int.MaxValue })
            for (int i = 0; i < 12000; i++)
            {
                double time = i * .1;
                float delta = Mathf.DeltaAngle(evaluate(id, time), evaluate(id, time + .1));
                maxSpeed = Mathf.Max(maxSpeed, Mathf.Abs(delta) / .1f);
                Require(Mathf.Abs(delta) < .43f, "Angular jump or excessive speed");
                clockwise |= delta > .01f;
                counterclockwise |= delta < -.01f;
                paused |= delta == 0f;
            }
            Require(clockwise && counterclockwise && paused, "Missing turns or pauses");
            Require(randomBefore.Equals(UnityEngine.Random.state), "Global random state changed");
            Require(Mathf.Abs(Mathf.DeltaAngle(evaluate(1, 100), evaluate(2, 100))) > 1, "Cranes synchronized");
            Require(Mathf.Abs(Mathf.DeltaAngle(evaluate(91, 1e8), evaluate(91, 1e8 + .1))) < .43f,
                "Long-running clock loses smooth motion");

            Type managerType = assembly.GetType("ModelManager");
            var manager = new GameObject("Models").AddComponent(managerType);
            var cache = (IDictionary)managerType.GetField("_modelCache", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(manager);
            foreach (var (folder, prefix) in new[] { ("Crane", "common"), ("Tower", "a2012/0") })
            foreach (string file in Directory.GetFiles("Assets/" + folder, "*.fbx"))
            {
                string part = Path.GetFileNameWithoutExtension(file);
                string path = $"Assets/{folder}/{part}.fbx";
                var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                if (!importer.isReadable)
                {
                    importer.isReadable = true;
                    importer.SaveAndReimport();
                }
                cache[$"Models/Buildings/{prefix}/{part}"] = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }
            Type builderType = assembly.GetType("ConstructingBuildingMeshBuilder");
            MethodInfo add = builderType.GetMethod("AddCrane", BindingFlags.NonPublic | BindingFlags.Static);
            Type siteType = builderType.GetNestedType("Site", BindingFlags.NonPublic);
            Type placementType = animator.GetNestedType("Placement");
            MethodInfo stackedHeight = assembly.GetType("BuildingMeshUtils").GetMethod("StackedHeightByOrigin");
            GameObject Part(string name) => (GameObject)cache["Models/Buildings/common/" + name];
            float Height(string name) => (float)stackedHeight.Invoke(null, new object[] { Part(name) });
            var at = new Vector2(3, -2);
            var facing = Quaternion.Euler(0, 30, 0);
            foreach (int levels in new[] { 1, 7, 30 })
            {
                var temporary = new List<Mesh>();
                IList Make(bool moving, out List<CombineInstance> parts)
                {
                    object site = Activator.CreateInstance(siteType, true);
                    IList tops = moving ? (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(placementType)) : null;
                    siteType.GetField("CraneTops").SetValue(site, tops);
                    add.Invoke(null, new object[] { Part("crane-base"), Part("crane-mid"), Part("crane-top"), levels, 1f, at, 5f, facing, site, Array.Empty<Vector3>() });
                    parts = (List<CombineInstance>)siteType.GetField("Instances").GetValue(site);
                    temporary.AddRange((List<Mesh>)siteType.GetField("Temporary").GetValue(site));
                    return tops;
                }
                Require(Make(false, out List<CombineInstance> staticParts) == null, "Static path unexpectedly split");
                IList placements = Make(true, out List<CombineInstance> movingParts);
                Require(placements.Count == 1, "Missing animated top");
                object placement = placements[0];
                var type = placement.GetType();
                Vector3 position = (Vector3)type.GetField("Position").GetValue(placement);
                Quaternion rotation = (Quaternion)type.GetField("Rotation").GetValue(placement);
                Require(Mathf.Abs(position.y - (5f + Height("crane-base") + (levels - 1) * Height("crane-mid"))) < .001f, "Wrong connection height");
                Require(staticParts.Count > movingParts.Count, "Top remains in static body");

                var building = new GameObject("Building");
                animator.GetMethod("Attach").Invoke(null, new object[] { building, placements, 91 });
                Transform top = building.transform.GetChild(0);
                Mesh topMesh = top.GetComponent<MeshFilter>().sharedMesh;
                CombineInstance staticTop = staticParts[movingParts.Count];
                Vector3[] staticVertices = staticTop.mesh.vertices;
                Vector3[] localVertices = topMesh.vertices;
                Require(localVertices.Length == staticVertices.Length, "Top geometry changed");
                for (int i = 0; i < localVertices.Length; i++)
                    Require(Vector3.Distance(position + rotation * localVertices[i], staticTop.transform.MultiplyPoint3x4(staticVertices[i])) < .001f, "Pivot or scale changed");
                Require(top.GetComponent<Collider>() == null, "Unexpected crane collider");
                Require(top.GetComponent(assembly.GetType("RenderCacheIdentity")) == null, "Shared top mesh must not be owned by a building");
                Quaternion pose = top.localRotation;
                building.SetActive(false);
                building.SetActive(true);
                Require(Quaternion.Angle(pose, top.localRotation) < .001f, "Cache restore resets rotation");
                var rebuilt = new GameObject("Rebuilt");
                animator.GetMethod("Attach").Invoke(null, new object[] { rebuilt, placements, 91 });
                Require(Quaternion.Angle(pose, rebuilt.transform.GetChild(0).localRotation) < .001f, "Rebuild resets rotation");
                Require(rebuilt.transform.GetChild(0).GetComponent<MeshFilter>().sharedMesh == topMesh, "Top mesh not shared per prefab");
                UnityEngine.Object.DestroyImmediate(building);
                UnityEngine.Object.DestroyImmediate(rebuilt);
                foreach (Mesh mesh in temporary) UnityEngine.Object.DestroyImmediate(mesh);
            }
            CheckFarSites(assembly);
            File.WriteAllText(report, $"PASS: {checks} checks; real crane FBX, 3 heights, static/split geometry, far sites, tower floors and lighting, pose continuity, random isolation; maximum sampled speed {maxSpeed:F3} degrees/s");
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            File.WriteAllText(report, e.ToString());
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
    }

    static void CheckFarSites(Assembly assembly)
    {
        var masterType = assembly.GetType("MasterDataStore");
        var store = new GameObject("Master").AddComponent(masterType);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var masters = (IDictionary)masterType.GetField("agentMasterById", flags).GetValue(store);
        masterType.GetField("backendInitialized", flags).SetValue(store, true);
        var generate = assembly.GetType("BuildingMeshBuilder").GetMethod("GenerateFarBuilding");
        int Value(string name) => (int)assembly.GetType("Constants").GetField(name).GetValue(null);
        void Set(object item, string name, object value) => item.GetType().GetField(name).SetValue(item, value);
        void Check(string model, float progress, float width, string crane, bool scaffold)
        {
            var master = Activator.CreateInstance(masterType.GetNestedType("AgentMasterItem"));
            Set(master, "model_type", Value(model));
            Set(master, "height_per_floor", 4f);
            masters[0] = master;
            var data = Activator.CreateInstance(assembly.GetType("GeneratedModels.BuildingSummary"));
            Set(data, "status", Value("STATUS_CONSTRUCTING"));
            Set(data, "floors", 10);
            Set(data, "construction_progress", progress);
            Set(data, "center_point", new List<object> { 0f, 0f });
            float r = width / 2f;
            List<object> Point(float x, float z) => new List<object> { x, z };
            Set(data, "polygon", new List<object> { Point(-r, -r), Point(r, -r), Point(r, r), Point(-r, r) });
            var result = generate.Invoke(null, new object[] { data, false });
            var mesh = (Mesh)result.GetType().GetProperty("Mesh").GetValue(result);
            var materials = (Material[])result.GetType().GetProperty("Materials").GetValue(result);
            int Slot(string name) => Array.FindIndex(materials, m => m != null && m.name == name);
            int dirt = Slot("ConstructionDirt");
            Require(dirt >= 0 && materials.Length == mesh.subMeshCount && Array.TrueForAll(materials, m => m != null), model + " materials");
            Require(mesh.GetSubMesh(dirt).bounds.size.y < .01f && mesh.GetSubMesh(dirt).bounds.max.y < .1f, model + " dirt height");
            Require((Slot("MAT_SCAFFOLD_SHEET") >= 0) == scaffold && (Slot("MAT_SCAFFOLD_PIPE") >= 0) == scaffold, model + " scaffold");
            if (scaffold)
            {
                float top = mesh.GetSubMesh(Slot("MAT_SCAFFOLD_SHEET")).bounds.max.y;
                Require(top > 0f && Mathf.Abs(mesh.GetSubMesh(Slot(crane)).bounds.min.y - top) < .01f, "Crane above scaffolding");
                Require(mesh.GetSubMesh(Slot("BD_ORANGE_RUST")).bounds.max.y > top, "Missing steel frame");
            }
            Require(crane == null ? materials.Length == 1 : Slot(crane) >= 0, model + " crane");
            UnityEngine.Object.DestroyImmediate(mesh);
            UnityEngine.Object.DestroyImmediate((Mesh)result.GetType().GetProperty("ColliderMesh").GetValue(result));
        }
        Check("MODEL_MODULAR_FLAT", 5f, 24f, null, false);
        Check("MODEL_PORT", 55f, 80f, "BD_YELLOW", false);
        Check("MODEL_MODULAR_FLAT", 55f, 24f, "BD_RED", true);
        masters[2012] = masters[0];
        CheckTower(assembly);
    }

    static void CheckTower(Assembly assembly)
    {
        var builder = Activator.CreateInstance(assembly.GetType("BuildingMeshBuilder"));
        var generate = builder.GetType().GetMethods().Single(m => m.Name == "Generate" && m.GetParameters().Length == 5);
        var apply = assembly.GetType("BuildingManager").GetMethod("ApplyDepthOffsetShader", BindingFlags.Static | BindingFlags.NonPublic);
        int status = (int)assembly.GetType("Constants").GetField("STATUS_CONSTRUCTING").GetValue(null);
        object Point(float x, float z) => new List<object> { x, z };
        var rectangle = new List<object> { Point(-17, -13), Point(17, -13), Point(17, 13), Point(-17, 13) };
        var round = Enumerable.Range(0, 24).Select(i => Point(15 * Mathf.Cos(i * Mathf.PI / 12), 15 * Mathf.Sin(i * Mathf.PI / 12))).ToList();
        foreach (var (progress, finished, top, outline) in new[] { (31f, 0, 1, rectangle), (62f, 8, 20, rectangle),
                 (62f, 8, 20, round), (97f, 29, 30, rectangle), (100f, 30, 30, rectangle) })
        foreach (string level in new[] { "Normal", "Close", "Far" })
        {
            var data = Activator.CreateInstance(assembly.GetType("GeneratedModels.BuildingSummary"));
            void Set(string field, object value) => data.GetType().GetField(field).SetValue(data, value);
            Set("variant", 2012);
            Set("status", status);
            Set("floors", 30);
            Set("center_point", new List<object> { 0f, 0f });
            Set("polygon", outline);
            Set("construction_progress", progress);
            object lod = Enum.Parse(assembly.GetType("DrawLod"), level);
            object result = generate.Invoke(builder, new[] { data, false, lod, true, false });
            object Read(string name) => result.GetType().GetProperty(name).GetValue(result);
            var mesh = (Mesh)Read("Mesh");
            var materials = (Material[])Read("Materials");
            string label = $"Tower {progress}% {level} ({outline.Count} edges)";
            int Slot(string name) => Array.FindIndex(materials, m => m != null && m.name == name);
            Require(!materials.Any(m => m.name.Contains("SCAFFOLD")), label + " scaffold remaining");
            int net = Slot("TowerSafety");
            var poses = new List<Matrix4x4>();
            foreach (object item in (IEnumerable)Read("Scatter"))
            {
                if (item.GetType().GetField("lamp", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(item).ToString() != "DeckLight") continue;
                Require(!(bool)item.GetType().GetProperty("NeedsPower", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(item), label + " grid power");
                poses.Add((Matrix4x4)item.GetType().GetField("local").GetValue(item));
            }
            if (finished == top)
            {
                Require(net < 0 && poses.Count == 0 && Slot("BD_RED") < 0, label + " temporary works left");
            }
            else
            {
                Require(net >= 0 && Slot("COMMON_CONCRETE") >= 0 && Slot("BD_RED") >= 0, label + " " + string.Join(", ", materials.Select(m => m.name)));
                Vector3[] v = mesh.vertices;
                Vector2[] uv = mesh.uv;
                var netIndices = mesh.GetTriangles(net);
                Require(Mathf.Approximately(netIndices.Min(i => uv[i].y), -Math.Min(top - finished, 3)), label + " net extent");
                Require(Mathf.Approximately(netIndices.Where(i => uv[i].y < 0).Max(i => v[i].y), top * 4), label + " net position");
                Require((netIndices.Any(i => uv[i].y > 0)) == (level != "Far"), label + " rail LOD");
                string mast = level == "Far" ? "city-crane-mast_far" : "city-crane-mast";
                var model = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Crane/{mast}.fbx");
                var filter = model.GetComponentInChildren<MeshFilter>();
                var red = Array.FindIndex(filter.GetComponent<MeshRenderer>().sharedMaterials, m => m.name == "BD_RED");
                float baseY = mesh.GetSubMesh(Slot("BD_RED")).bounds.min.y;
                float origin = filter.sharedMesh.GetSubMesh(red).bounds.min.y;
                Require(Mathf.Abs(baseY - origin - top * 4) < .01f, $"{label} mast base {baseY}, red offset {origin}");
                var slabs = mesh.GetTriangles(Slot("COMMON_CONCRETE")).Select(i => v[i].y).ToHashSet();
                var rows = poses.GroupBy(p => p.m13).OrderBy(g => g.Key).ToArray();
                Require(rows.Length == top - finished, label + " lit levels");
                for (int i = 0; i < rows.Length; i++)
                {
                    float floor = (finished + i) * 4;
                    Require(slabs.Contains(floor + 4) && Mathf.Approximately(rows[i].Key, floor), label + " slab/lighting height");
                    Require(rows[i].Select(p => (p.m03, p.m23)).SequenceEqual(rows[0].Select(p => (p.m03, p.m23))), label + " shifted lamps");
                }
                if (progress == 62 && outline == rectangle)
                {
                    var go = new GameObject(label);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterials = materials;
                    apply.Invoke(null, new object[] { renderer, lod });
                    if (level == "Close") Require(renderer.sharedMaterials[Slot("COMMON_CONCRETE")].shader.name == "Custom/PathTriplanarLit", label + " concrete texture");
                    var shader = renderer.sharedMaterials[net].shader;
                    Require(shader.name == "CityGenesis/TowerSafety" && !ShaderUtil.ShaderHasError(shader),
                        label + " " + shader.name + " " + string.Join(" ", ShaderUtil.GetShaderMessages(shader).Select(m => m.message)));
                    Capture(assembly, level, poses);
                    UnityEngine.Object.DestroyImmediate(go);
                }
            }
            UnityEngine.Object.DestroyImmediate(mesh);
            UnityEngine.Object.DestroyImmediate((Mesh)Read("ColliderMesh"));
        }
    }

    static void Capture(Assembly assembly, string level, List<Matrix4x4> poses)
    {
        const int width = 1024, height = 1280;
        Directory.CreateDirectory("Captures");
        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.fieldOfView = 36f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        var target = new Vector3(0, level == "Normal" ? 73 : 68, 0);
        camera.transform.position = target + (level switch
        {
            "Close" => new Vector3(23, -11, -37),
            "Far" => new Vector3(121, 210, -219),
            _ => new Vector3(102, 39, -146),
        });
        camera.transform.LookAt(target);
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.transform.rotation = Quaternion.Euler(47, 24, 0);
        sun.shadows = LightShadows.Soft;
        RenderSettings.ambientMode = AmbientMode.Flat;
        var rt = new RenderTexture(width, height, 24);
        camera.targetTexture = rt;
        var image = new Texture2D(width, height, TextureFormat.RGB24, false);
        const int panelWidth = 580;
        var pair = level == "Normal" ? new Texture2D(panelWidth * 2, height, TextureFormat.RGB24, false) : null;
        var batchType = assembly.GetType("RoadLightBatch");
        var kind = Enum.Parse(batchType.GetNestedType("Kind", BindingFlags.NonPublic), "DeckLight");
        using var batch = (IDisposable)Activator.CreateInstance(batchType, kind);
        var night = assembly.GetType("NightLights").GetMethod("SetLevel");
        camera.Render();
        foreach (bool dark in new[] { false, true })
        {
            sun.intensity = dark ? .024f : 1.55f;
            RenderSettings.ambientLight = dark ? new Color(.09f,.11f,.16f) : new Color(.49f,.53f,.60f);
            camera.backgroundColor = dark ? new Color(.055f,.085f,.15f) : new Color(.52f,.68f,.83f);
            if (dark)
            {
                night.Invoke(null, new object[] { 1f });
                // 同一フレーム内の全カメラで描く光は、位置が同じなら一度だけ登録する。
                if (level == "Normal") batchType.GetMethod("Draw").Invoke(batch, new object[] { camera, poses });
            }
            camera.Render();
            RenderTexture.active = rt;
            image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            image.Apply();
            File.WriteAllBytes($"Captures/{level}-{(dark ? "night" : "day")}.png", image.EncodeToPNG());
            if (pair != null)
                pair.ReadPixels(new Rect((width - panelWidth) / 2, 0, panelWidth, height), dark ? panelWidth : 0, 0);
            RenderTexture.active = null;
        }
        // 太陽と空は夜のまま、仮設灯の点灯量だけを戻して光の描画を比較する。
        Color32[] lit = image.GetPixels32();
        night.Invoke(null, new object[] { 0f });
        camera.Render();
        RenderTexture.active = rt;
        image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        RenderTexture.active = null;
        Color32[] unlit = image.GetPixels32();
        int changed = 0;
        for (int i = 0; i < lit.Length; i++)
            if (lit[i].r > unlit[i].r + 20 && lit[i].g > unlit[i].g + 20 && lit[i].b > unlit[i].b + 20) changed++;
        Require(changed > 100, level + " work lights did not illuminate floors");
        if (pair != null)
        {
            pair.Apply();
            File.WriteAllBytes("Captures/Tower.png", pair.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(pair);
        }
        camera.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(image);
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(camera.gameObject);
        UnityEngine.Object.DestroyImmediate(sun.gameObject);
    }
}
