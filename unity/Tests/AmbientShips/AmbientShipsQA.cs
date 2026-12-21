using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 本編のシーンを変更せずに、船と旅客機の実際のFBX・別名・描画処理を組み合わせて検証する。
public static class AmbientShipsQA
{
    const string Airliner = "ambient_airliner";
    const string SimplePlane = "ambient_propeller";
    static readonly string[] Ships = { "ambient_container_ship", "ambient_tanker", "ambient_bulk_carrier", "ambient_cruise_ship", "ambient_fishing_boat" };
    static readonly Dictionary<string, string> Aliases = new Dictionary<string, string>
    {
        { "301", Airliner }, { "304", "ambient_container_ship" }, { "305", "ambient_tanker" }, { "306", "ambient_cruise_ship" }, { "307", "ambient_fishing_boat" },
    };
    static readonly string[] Lods = { "", "_close", "_far" };
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    const float TanHalfFov = 0.57735f;   // Main camera's 60-degree vertical field of view
    static int checks;
    static readonly List<string> report = new List<string>();

    static void Check(bool valid, string message)
    {
        checks++;
        if (!valid) throw new Exception(message);
    }

    static GameObject Asset(string name) => AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Models/Props/{name}.fbx");

    static Mesh LoadMesh(string name)
    {
        var model = Asset(name);
        Check(model != null, "missing FBX " + name);
        var filters = model.GetComponentsInChildren<MeshFilter>();
        Check(filters.Length == 1, "expected one mesh: " + name);
        Check(model.GetComponentsInChildren<MeshRenderer>().All(r => r.sharedMaterials.Length > 0 && r.sharedMaterials.All(m => m != null)), "missing material: " + name);
        return filters[0].sharedMesh;
    }

    static int Triangles(Mesh mesh) => Enumerable.Range(0, mesh.subMeshCount).Sum(i => (int)mesh.GetIndexCount(i)) / 3;

    public static void Run()
    {
        var args = Environment.GetCommandLineArgs();
        string root = args[Array.IndexOf(args, "-shipsSourceRoot") + 1];
        string output = Path.GetFullPath(".");
        try
        {
            AssetDatabase.Refresh();
            ModelImportSettings.EnableReadWriteAll();
            ModelPrefabGenerator.SyncAll();
            var meshes = new Dictionary<string, Mesh>();
            foreach (var name in Ships.Append(Airliner).Concat(Aliases.Keys))
                foreach (var suffix in Lods)
                    meshes[name + suffix] = LoadMesh(name + suffix);
            foreach (var name in Ships.Append(Airliner)) CheckModel(name, meshes);
            foreach (var pair in Aliases)
                foreach (var suffix in Lods)
                {
                    var alias = meshes[pair.Key + suffix];
                    var source = meshes[pair.Value + suffix];
                    Check(alias.vertexCount == source.vertexCount && Triangles(alias) == Triangles(source), $"alias {pair.Key}{suffix} differs from {pair.Value}{suffix}");
                    Check((alias.bounds.min - source.bounds.min).magnitude < .01f && (alias.bounds.max - source.bounds.max).magnitude < .01f, $"alias bounds {pair.Key}{suffix}");
                }
            CheckLodSelection(root);
            Render(output);
            File.WriteAllText(output + "/result.txt", $"PASS ambient ships: {checks} checks\n" + string.Join("\n", report));
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            File.WriteAllText(output + "/result.txt", "FAIL " + e + "\n" + string.Join("\n", report));
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
    }

    /// <summary>接地面または喫水線が原点で、機首・船首が Unity +Z を向き、LOD を変えても配置がずれないことを確かめる。</summary>
    static void CheckModel(string name, Dictionary<string, Mesh> meshes)
    {
        var normal = meshes[name];
        var close = meshes[name + "_close"];
        var far = meshes[name + "_far"];
        Bounds b = normal.bounds;
        Check(Mathf.Abs(b.center.x) < .25f && Mathf.Abs(b.center.z) < .25f, name + " horizontal center");

        for (int axis = 0; axis < 3; axis++)
        {
            Check(Mathf.Abs(close.bounds.min[axis] - b.min[axis]) < .05f && Mathf.Abs(close.bounds.max[axis] - b.max[axis]) < .05f, $"{name}_close bounds axis {axis}");
        }
        foreach (int axis in new[] { 0, 2 })
            Check(Mathf.Abs(far.bounds.min[axis] - b.min[axis]) < .3f && Mathf.Abs(far.bounds.max[axis] - b.max[axis]) < .3f, $"{name}_far horizontal bounds axis {axis}");
        Check(Mathf.Abs(far.bounds.max.y - b.max.y) < .3f, name + "_far top");
        Check(Triangles(far) < Triangles(normal) && Triangles(normal) < Triangles(close), name + " triangle order far < normal < close");
        if (name == Airliner)
        {
            foreach (var mesh in new[] { normal, close, far })
            {
                Check(Mathf.Abs(mesh.bounds.min.y) < .01f, "airliner ground contact");
                Check(mesh.vertices.Any(v => v.z < -12f && v.y > 10f), "tail faces Unity -Z");
                foreach (int side in new[] { -1, 1 })
                    Check(mesh.vertices.Any(v => Vector3.Distance(v, new Vector3(side * 18.5f, 5.74f, -6.35f)) < .05f), "wingtip flash");
            }
            report.Add($"{name}: size {b.size}, triangles far/normal/close {Triangles(far)}/{Triangles(normal)}/{Triangles(close)}, vertices {far.vertexCount}/{normal.vertexCount}/{close.vertexCount}");
            return;
        }
        Check(b.min.y < -1f && b.max.y > 5f, name + " waterline origin (hull below, superstructure above)");
        // The bow (+Z) is pointed, while the stern (-Z) is wide because of the transom.
        var verts = normal.vertices;
        float slice = b.size.z * .02f;
        float bow = verts.Where(v => v.z > b.max.z - slice && v.y > .5f).Select(v => Mathf.Abs(v.x)).DefaultIfEmpty(0).Max();
        float stern = verts.Where(v => v.z < b.min.z + slice && v.y > .5f).Select(v => Mathf.Abs(v.x)).DefaultIfEmpty(0).Max();
        Check(bow < stern * .5f, $"{name} bow must face Unity +Z (bow half width {bow:0.0} / stern {stern:0.0})");
        report.Add($"{name}: size {b.size.x:0.0} x {b.size.z:0.0} m, waterline {b.min.y:0.0}..{b.max.y:0.0} m, triangles far/normal/close {Triangles(far)}/{Triangles(normal)}/{Triangles(close)}, vertices {far.vertexCount}/{normal.vertexCount}/{close.vertexCount}");
    }

    /// <summary>Measure the switching distances while approaching and moving away using the main assembly's PropRenderModel and AmbientVehicleManager.SelectLod.</summary>
    static void CheckLodSelection(string root)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (o, e) =>
        {
            string file = new AssemblyName(e.Name).Name + ".dll";
            foreach (string dir in new[] { "Temp/bin/Debug", "Library/ScriptAssemblies", "Assets/Plugins" })
            {
                string path = Path.Combine(root, dir, file);
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        var asm = Assembly.LoadFrom(root + "/Temp/bin/Debug/Assembly-CSharp.dll");
        var modelManagerType = asm.GetType("ModelManager");
        var manager = new GameObject("Models").AddComponent(modelManagerType);
        modelManagerType.GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, manager);
        var propModelType = asm.GetType("PropRenderModel");
        var ambientType = asm.GetType("AmbientVehicleManager");
        var vehicleType = ambientType.GetNestedType("Vehicle", Any);
        var select = ambientType.GetMethod("SelectLod", Any);
        var drawLod = asm.GetType("DrawLod");
        Check(vehicleType != null && select != null && drawLod != null, "AmbientVehicleManager.SelectLod not found");
        object Lod(string n) => Enum.Parse(drawLod, n);

        foreach (var name in Ships.Append(Airliner).Append(SimplePlane))
        {
            var model = Activator.CreateInstance(propModelType, new object[] { name, false });
            bool dedicatedClose = (bool)propModelType.GetProperty("DedicatedClose").GetValue(model);
            bool dedicatedFar = (bool)propModelType.GetProperty("DedicatedFar").GetValue(model);
            bool dedicated = name != SimplePlane;
            Check(dedicatedClose == dedicated && dedicatedFar == dedicated, $"{name} dedicated LOD flags {dedicatedClose}/{dedicatedFar}");
            var levels = new[] { (IList)propModelType.GetField("normal").GetValue(model),
                (IList)propModelType.GetProperty("close").GetValue(model), (IList)propModelType.GetField("far").GetValue(model) };
            Check(levels.All(parts => parts.Count > 0), $"{name} LOD parts");
            if (name == Airliner) CheckNight(asm, levels);
            var vehicle = Activator.CreateInstance(vehicleType, true);
            vehicleType.GetField("model", Any).SetValue(vehicle, model);

            // The camera approaches from 8 km away and then recedes. Carry the previous frame's LOD forward at each distance to measure the difference between the promotion and demotion thresholds.
            var entered = new Dictionary<string, float>();
            var left = new Dictionary<string, float>();
            string previous = dedicated ? "Far" : "Normal";
            vehicleType.GetField("lod", Any).SetValue(vehicle, Lod(previous));
            for (float d = 8000f; d >= 20f; d -= 2f) previous = Step(select, vehicle, vehicleType, d, previous, entered);
            for (float d = 20f; d <= 8000f; d += 2f) previous = Step(select, vehicle, vehicleType, d, previous, left);
            if (!dedicated)
            {
                Check(entered.Count == 0 && left.Count == 0 && previous == "Normal", "aircraft without dedicated LOD must stay Normal");
                report.Add($"{name}: no dedicated LOD, always Normal");
                continue;
            }
            // 大型船は通常距離の境界より手前で、遠景から直接接写へ昇格する場合がある。
            float radius = (float)propModelType.GetProperty("Radius").GetValue(model);
            float ratio = (float)asm.GetType("DrawLodConfig").GetField("CLOSE_ENTER_RATIO").GetRawConstantValue();
            Check(entered.ContainsKey("Close") && left.ContainsKey("Far"), $"{name} LOD endpoints");
            Check(Mathf.Abs(entered["Close"] - radius / (ratio * TanHalfFov)) <= 2f, $"{name} close projection");
            if (name == Airliner)
                Check(entered.ContainsKey("Normal") && left.ContainsKey("Normal"), "airliner must show all three LODs");
            Check(left.GetValueOrDefault("Normal", left["Far"]) > entered["Close"] &&
                left["Far"] > entered.GetValueOrDefault("Normal", entered["Close"]), $"{name} hysteresis");
            report.Add($"{name}: approach {string.Join(", ", entered)}, leave {string.Join(", ", left)}");
        }
    }

    static void CheckNight(Assembly asm, IList[] levels)
    {
        var set = asm.GetType("NightLights").GetMethod("SetLevel", Any);
        foreach (float brightness in new[] { 1f, .5f, 0f })
        {
            set.Invoke(null, new object[] { brightness });
            foreach (var parts in levels)
            {
                var materials = parts.Cast<object>().Select(p => (Material)p.GetType().GetField("material").GetValue(p)).ToArray();
                var glass = materials.Single(mat => mat.name.StartsWith("MAT_CABIN_WINDOW"));
                Check(glass.IsKeywordEnabled("_EMISSION") && Mathf.Abs(glass.GetColor("_EmissionColor").r - brightness) < .01f,
                    $"cabin emission at {brightness}");
                foreach (var mat in materials.Where(mat => mat != glass))
                    Check(!mat.IsKeywordEnabled("_EMISSION") || mat.GetColor("_EmissionColor").maxColorComponent < .001f,
                        $"unexpected emission {mat.name} {mat.GetColor("_EmissionColor")}");
            }
        }
    }

    static string Step(MethodInfo select, object vehicle, Type vehicleType, float distance, string previous, Dictionary<string, float> changes)
    {
        var lod = select.Invoke(null, new object[] { vehicle, distance, TanHalfFov, false });
        vehicleType.GetField("lod", Any).SetValue(vehicle, lod);
        string now = lod.ToString();
        if (now != previous && !changes.ContainsKey(now)) changes[now] = distance;
        return now;
    }

    /// <summary>Arrange the normal, close-up, and far-distance models side by side, add an opaque sea surface (a panel at Y=0), and capture them from above at an angle. Also check that no shader-error purple is visible.</summary>
    static void Render(string output)
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 1.1f;
        sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(48, -35, 0);
        RenderSettings.ambientLight = new Color(.55f, .6f, .68f);
        var sea = GameObject.CreatePrimitive(PrimitiveType.Plane);
        sea.transform.localScale = Vector3.one * 400;
        var seaMat = new Material(Shader.Find("Standard")) { color = new Color(.05f, .16f, .26f) };
        seaMat.SetFloat("_Glossiness", .7f);
        sea.GetComponent<Renderer>().sharedMaterial = seaMat;
        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.62f, .72f, .83f);
        camera.fieldOfView = 60;
        camera.farClipPlane = 5000;
        foreach (var name in Ships)
        {
            var placed = new List<GameObject>();
            float x = 0;
            foreach (var suffix in Lods)
            {
                var instance = (GameObject)UnityEngine.Object.Instantiate(Asset(name + suffix));
                var size = instance.GetComponentInChildren<MeshFilter>().sharedMesh.bounds.size;
                instance.transform.position = new Vector3(x, 0, 0);
                x += size.x * 1.8f;
                placed.Add(instance);
            }
            var bounds = new Bounds(placed[1].transform.position, Vector3.zero);
            foreach (var r in placed.SelectMany(p => p.GetComponentsInChildren<Renderer>())) bounds.Encapsulate(r.bounds);
            float radius = bounds.extents.magnitude;
            Shoot(camera, output + $"/{name}_lods.png", bounds.center + new Vector3(1.0f, .8f, 1.15f).normalized * radius * 1.9f, bounds.center);
            var closeBounds = placed[1].GetComponentInChildren<Renderer>().bounds;
            var bowTarget = new Vector3(closeBounds.center.x, closeBounds.max.y * .3f, closeBounds.max.z - closeBounds.size.z * .12f);
            Shoot(camera, output + $"/{name}_close_bow.png", bowTarget + new Vector3(1.0f, .55f, .9f).normalized * closeBounds.size.z * .3f, bowTarget);
            var aftTarget = new Vector3(closeBounds.center.x, closeBounds.max.y * .45f, closeBounds.min.z + closeBounds.size.z * .22f);
            Shoot(camera, output + $"/{name}_close_aft.png", aftTarget + new Vector3(1.0f, .45f, .7f).normalized * closeBounds.size.z * .32f, aftTarget);
            foreach (var p in placed) UnityEngine.Object.DestroyImmediate(p);
        }
    }

    static void Shoot(Camera camera, string path, Vector3 position, Vector3 target)
    {
        camera.transform.position = position;
        camera.transform.LookAt(target);
        var rt = new RenderTexture(1600, 900, 24);
        camera.targetTexture = rt;
        camera.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        int magenta = tex.GetPixels32().Count(c => c.r > 230 && c.g < 30 && c.b > 230);
        Check(magenta == 0, $"shader error pixels in {Path.GetFileName(path)}: {magenta}");
        File.WriteAllBytes(path, tex.EncodeToPNG());
        RenderTexture.active = null;
        camera.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(tex);
    }
}
