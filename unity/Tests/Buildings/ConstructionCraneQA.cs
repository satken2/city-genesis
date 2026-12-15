using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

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
            foreach (string file in Directory.GetFiles("Assets/Crane", "*.fbx"))
            {
                string part = Path.GetFileNameWithoutExtension(file);
                string path = "Assets/Crane/" + part + ".fbx";
                var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                importer.isReadable = true;
                importer.SaveAndReimport();
                cache["Models/Buildings/common/" + part] = AssetDatabase.LoadAssetAtPath<GameObject>(path);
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
                    add.Invoke(null, new object[] { Part("crane-base"), Part("crane-mid"), Part("crane-top"), levels, 1f, at, 5f, facing, site });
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
            File.WriteAllText(report, $"PASS: {checks} checks; real crane FBX, 3 heights, static/split geometry, far sites, pose continuity, random isolation; maximum sampled speed {maxSpeed:F3} degrees/s");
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
            var result = generate.Invoke(null, new[] { data });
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
    }
}
