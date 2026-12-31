using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Use the main DLL and the URP in an isolated project to build retaining walls on terrain graded by the core's site-grading rule
// (1m core grid, shown on a 1m and a 2m terrain grid): lots in rows on a hillside, edges diagonal to the grid, lots without a
// frontage (cut and fill along one edge), reflex and sharp corners, a large lot, and flat ground that must get no wall.
[InitializeOnLoad]
public static class RetainingWallQA
{
    const float Size = 512f, MinStrip = 1f, StripRatio = 0.05f;
    static Assembly assembly;
    static int checks;
    static string output;
    static readonly List<string> stats = new List<string>();

    sealed class Lot
    {
        public Vector2[] Ring;
        public int[] Flush = new int[0];
        public bool ExpectWall = true;
    }

    sealed class Scene
    {
        public string Name;
        public Vector2 Slope;
        public float Swell = 1.5f, Turn;
        public Lot[] Lots;
    }

    static RetainingWallQA()
    {
        if (SessionState.GetBool("RetainingWallQA", false)) EditorApplication.delayCall += Start;
    }

    public static void Run()
    {
        SessionState.SetBool("RetainingWallQA", true);
        GraphicsSettings.defaultRenderPipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
        QualitySettings.renderPipeline = GraphicsSettings.defaultRenderPipeline;
        PlayerSettings.colorSpace = ColorSpace.Linear;
        EditorApplication.EnterPlaymode();
    }

    static void Require(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }

    static void Start()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.delayCall += Start; return; }
        SessionState.SetBool("RetainingWallQA", false);
        var args = Environment.GetCommandLineArgs();
        string root = args[Array.IndexOf(args, "-sourceRoot") + 1];
        output = root + "/Temp/RetainingWallQA";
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

    static Vector2[] Box(float x0, float z0, float x1, float z1) =>
        new[] { new Vector2(x0, z0), new Vector2(x1, z0), new Vector2(x1, z1), new Vector2(x0, z1) };

    static void Suite()
    {
        var terrainShader = Shader.Find("Tests/DepthOffsetTerrainQA");
        var wall = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/RETAINING_WALL.mat");
        Require(terrainShader != null && wall != null && wall.GetTexture("_BaseMap") != null, "Missing terrain shader or wall material");
        Require(wall.IsKeywordEnabled("_RETAINING_WALL") && wall.GetTexture("_BumpMap") && wall.GetTexture("_MacroMap"),
            "Missing wall shader variant or concrete textures");
        Type builder = assembly.GetType("RetainingWallBuilder");
        builder.GetField("material", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, wall);

        // Two rows of lots stepping up a hillside: the lower row fronts a road below, the upper row a road above,
        // so the rows meet at a tall step and neighbors in a row at small ones.
        Lot[] Rows() => new[]
        {
            new Lot { Ring = Box(-26, -14, -9, 8), Flush = new[] { 0 } },
            new Lot { Ring = Box(-9, -14, 9, 8), Flush = new[] { 0 } },
            new Lot { Ring = Box(9, -14, 27, 8), Flush = new[] { 0 } },
            new Lot { Ring = Box(-26, 8, 0, 30), Flush = new[] { 2 } },
            new Lot { Ring = Box(0, 8, 27, 30), Flush = new[] { 2 } },
        };
        var scenes = new[]
        {
            new Scene { Name = "fill", Slope = new Vector2(0, -.15f), Swell = 0, Lots = new[]
            {
                new Lot { Ring = Box(-16, -16, 16, 16), Flush = new[] { 0 } },
            } },
            new Scene { Name = "cut", Slope = new Vector2(0, .15f), Swell = 0, Lots = new[]
            {
                new Lot { Ring = Box(-16, -16, 16, 16), Flush = new[] { 0 } },
            } },
            new Scene { Name = "rows", Slope = new Vector2(.04f, .25f), Lots = Rows() },
            new Scene { Name = "rows-diagonal", Slope = new Vector2(.04f, .25f), Turn = 27f, Lots = Rows() },
            new Scene { Name = "no-frontage", Slope = new Vector2(.15f, .2f), Turn = 13f, Lots = new[]
            {
                new Lot { Ring = new[] { new Vector2(-22, -16), new Vector2(4, -20), new Vector2(18, -4), new Vector2(10, 18), new Vector2(-18, 14) } },
            } },
            new Scene { Name = "corners", Slope = new Vector2(-.1f, .22f), Turn = 8f, Lots = new[]
            {
                new Lot { Ring = new[] { new Vector2(-30, -15), new Vector2(-4, -15), new Vector2(-4, 0), new Vector2(-16, 0), new Vector2(-16, 16), new Vector2(-30, 16) }, Flush = new[] { 0 } },
                new Lot { Ring = new[] { new Vector2(4, -15), new Vector2(34, -15), new Vector2(6, 6) }, Flush = new[] { 0 } },
            } },
            new Scene { Name = "large", Slope = new Vector2(.05f, .15f), Turn = 45f, Lots = new[]
            {
                new Lot { Ring = Box(-30, -25, 30, 25), Flush = new[] { 0 } },
            } },
            new Scene { Name = "flat", Slope = new Vector2(.004f, .006f), Swell = .2f, Turn = 20f, Lots = new[]
            {
                new Lot { Ring = Box(-15, -12, 15, 12), Flush = new[] { 0 }, ExpectWall = false },
            } },
        };
        Capture("warmup", Vector3.zero, 10f, 30f, 0f);
        RoadConcrete(terrainShader, wall);
        Require(wall.shader.isSupported && !ShaderUtil.ShaderHasError(wall.shader), "Wall shader failed to compile");
        foreach (int resolution in new[] { 513, 257 })
            foreach (Scene scene in scenes) Build(scene, resolution, builder, terrainShader, wall);
    }

    // 同じ切土面を同じ位置から撮り、画質変更時にメッシュの作り直しが要らないことを確認する。
    static void RoadConcrete(Shader terrainShader, Material wall)
    {
        var data = new TerrainData { heightmapResolution = 65, size = new Vector3(64, 16, 64) };
        var heights = new float[65, 65];
        for (int z = 0; z <= 64; z++)
            for (int x = 0; x <= 64; x++)
                heights[z, x] = (4 + Mathf.Clamp(z - 35, 0, 3)) / 16f;
        data.SetHeights(0, 0, heights);
        var ground = Terrain.CreateTerrainGameObject(data);
        ground.transform.position = new Vector3(-32, 0, -32);
        var grass = new Material(terrainShader);
        grass.SetColor("_BaseColor", new Color(.36f, .5f, .26f));
        ground.GetComponent<Terrain>().materialTemplate = grass;
        var road = new GameObject("Road");
        var points = new List<Vector3> { new Vector3(-12, 4, 0), new Vector3(12, 4, 0) };
        var spline = assembly.GetType("RoadPath").GetMethod("BuildSpline").Invoke(null, new object[] { road, points, false, null, null });
        var range = new List<Vector2> { new Vector2(0, 1) };
        var context = assembly.GetType("PathDrawContext");
        MeshRenderer Attach(string lod)
        {
            context.GetMethod("Begin").Invoke(null, new object[] { Enum.Parse(assembly.GetType("DrawLod"), lod), 0d, 1d });
            assembly.GetType("RoadRetainingWall").GetMethod("Attach", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { road, spline, 3f, range, range, 0d, 1d });
            context.GetMethod("End").Invoke(null, null);
            return road.GetComponentsInChildren<MeshRenderer>().Last();
        }
        var renderer = Attach("Close");
        Require(renderer && renderer.sharedMaterial == wall, "Road wall material mismatch");
        var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
        var corners = new List<Vector4>();
        mesh.GetUVs(2, corners);
        Require(corners.Count == mesh.vertexCount && corners.Any(c => c.w < 0f), "Missing close-up wall finish");
        var normals = mesh.normals;
        Require(normals.Any(n => n.y > .8f && n.y < .99f && n.z < -.1f), "Missing crest chamfer");
        Require(normals.Any(n => n.x > .3f && n.x < .99f) && normals.Any(n => n.x < -.3f && n.x > -.99f),
            "Missing chamfer at a wall end");
        var vertices = mesh.vertices;
        Require(vertices.Select((p, i) => p + (Vector3)corners[i]).Where(p => Mathf.Abs(p.x) > 11f)
            .All(p => Mathf.Abs(Mathf.Abs(p.x) - 12f) < .001f), "Low quality must restore the square ends");
        var normal = Attach("Normal");
        Require(normal != renderer && normal.sharedMaterial == wall, "Missing normal road wall");
        CheckUnbeveled(normal.GetComponent<MeshFilter>().sharedMesh, "road");
        var config = assembly.GetType("GraphicsConfig");
        var quality = config.GetField("Quality");
        foreach (string level in new[] { "Low", "High", "Standard" })
        {
            object value = Enum.Parse(quality.FieldType, level);
            quality.SetValue(null, value);
            config.GetMethod("ApplyQuality").Invoke(null, null);
            Require(Shader.GetGlobalFloat("_RetainingWallQuality") == (int)value, "Wall quality mismatch");
            renderer.enabled = false;
            normal.enabled = true;
            Capture("normal-" + level, new Vector3(0, 5, 3), 9f, 23f, 36f);
            normal.enabled = false;
            renderer.enabled = true;
            Capture("road-" + level, new Vector3(-9, 5.7f, 4.5f), 2.1f, 27f, 36f);
            Capture("edge-" + level, new Vector3(-11.45f, 7f, 5.45f), 1.24f, 29f, 42f);
        }
        foreach (var o in new UnityEngine.Object[] { road, ground, data, grass }) UnityEngine.Object.DestroyImmediate(o);
    }

    static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    static bool Inside(Vector2[] ring, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            if ((ring[i].y > p.y) != (ring[j].y > p.y) && p.x < (ring[j].x - ring[i].x) * (p.y - ring[i].y) / (ring[j].y - ring[i].y) + ring[i].x) inside = !inside;
        return inside;
    }

    static Vector2 Nearest(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 d = b - a;
        return a + d * Mathf.Clamp01(Vector2.Dot(p - a, d) / d.sqrMagnitude);
    }

    static float Bilinear(float[,] data, float x, float z)
    {
        int ix = Mathf.Clamp((int)x, 0, data.GetLength(1) - 2), iz = Mathf.Clamp((int)z, 0, data.GetLength(0) - 2);
        float fx = x - ix, fz = z - iz;
        return data[iz, ix] * (1 - fx) * (1 - fz) + data[iz, ix + 1] * fx * (1 - fz) + data[iz + 1, ix] * (1 - fx) * fz + data[iz + 1, ix + 1] * fx * fz;
    }

    // The core's rule (geo_site_grading.compute_site_heights) on its 1m grid: level beyond the strip, and inside the strip a blend
    // from the current height at the nearest point of the banked edges to the level height, by distance from them.
    // The level height is the mean along the flush edges (the road), or the mean of the level points when there is none.
    static void Grade(float[,] heights, Lot lot, float strip)
    {
        const int half = (int)(Size / 2);
        var original = (float[,])heights.Clone();
        int count = lot.Ring.Length;
        var bank = new List<(Vector2 a, Vector2 b)>();
        float target = 0f, weight = 0f;
        for (int i = 0; i < count; i++)
        {
            Vector2 a = lot.Ring[i], b = lot.Ring[(i + 1) % count];
            if (!lot.Flush.Contains(i)) { bank.Add((a, b)); continue; }
            for (int k = 0; k <= 8; k++)
            {
                Vector2 p = Vector2.Lerp(a, b, k / 8f);
                target += Bilinear(original, p.x + half, p.y + half); weight++;
            }
        }
        var inside = new List<(int x, int z, float distance, Vector2 near)>();
        float levelSum = 0f; int levelCount = 0;
        Vector2 min = lot.Ring.Aggregate(Vector2.Min), max = lot.Ring.Aggregate(Vector2.Max);
        for (int z = Mathf.FloorToInt(min.y); z <= Mathf.CeilToInt(max.y); z++)
            for (int x = Mathf.FloorToInt(min.x); x <= Mathf.CeilToInt(max.x); x++)
            {
                var p = new Vector2(x, z);
                if (!Inside(lot.Ring, p)) continue;
                float distance = float.MaxValue; Vector2 near = p;
                foreach (var (a, b) in bank)
                {
                    Vector2 candidate = Nearest(p, a, b);
                    if ((candidate - p).magnitude < distance) { distance = (candidate - p).magnitude; near = candidate; }
                }
                inside.Add((x, z, distance, near));
                if (distance >= strip) { levelSum += original[z + half, x + half]; levelCount++; }
            }
        target = weight > 0f ? target / weight : levelSum / levelCount;
        foreach (var (x, z, distance, near) in inside)
        {
            float t = Mathf.Clamp01(distance / strip);
            heights[z + half, x + half] = Mathf.Lerp(Bilinear(original, near.x + half, near.y + half), target, t);
        }
    }

    static void Build(Scene scene, int resolution, Type builder, Shader terrainShader, Material wall)
    {
        string name = scene.Name + (resolution == 513 ? "-1m" : "-2m");
        const int half = (int)(Size / 2), core = (int)Size + 1;
        var heights = new float[core, core];
        for (int z = 0; z < core; z++)
            for (int x = 0; x < core; x++)
            {
                float wx = x - half, wz = z - half;
                heights[z, x] = 80f + scene.Slope.x * wx + scene.Slope.y * wz + scene.Swell * Mathf.Sin(wx / 23f) * Mathf.Cos(wz / 31f);
            }
        Quaternion turn = Quaternion.Euler(0, 0, scene.Turn);
        var lots = scene.Lots.Select(lot => new Lot { Ring = lot.Ring.Select(p => (Vector2)(turn * p)).ToArray(), Flush = lot.Flush, ExpectWall = lot.ExpectWall }).ToArray();
        var strips = new float[lots.Length];
        for (int i = 0; i < lots.Length; i++)
        {
            float area = 0f;
            for (int k = 0; k < lots[i].Ring.Length; k++) area += Cross(lots[i].Ring[k], lots[i].Ring[(k + 1) % lots[i].Ring.Length]) * .5f;
            Require(area > 0f, name + ": lot ring is not counterclockwise");
            strips[i] = Mathf.Max(MinStrip, StripRatio * Mathf.Sqrt(area));
            Grade(heights, lots[i], strips[i]);
        }

        // The shown terrain is the core grid itself (1m) or every other point of it (2m).
        int step = (core - 1) / (resolution - 1);
        var shown = new float[resolution, resolution];
        for (int z = 0; z < resolution; z++)
            for (int x = 0; x < resolution; x++) shown[z, x] = heights[z * step, x * step] / 200f;
        var data = new TerrainData { heightmapResolution = resolution, size = new Vector3(Size, 200, Size) };
        data.SetHeights(0, 0, shown);
        var terrainObject = Terrain.CreateTerrainGameObject(data);
        terrainObject.transform.position = new Vector3(-half, 0, -half);
        var terrain = terrainObject.GetComponent<Terrain>();
        terrain.drawInstanced = false;
        terrain.heightmapPixelError = (float)assembly.GetType("LocalConstants").GetField("TERRAIN_HEIGHTMAP_PIXEL_ERROR").GetRawConstantValue();
        var grass = new Material(terrainShader);
        grass.SetColor("_BaseColor", new Color(.36f, .5f, .26f));
        grass.SetFloat("_Smoothness", .1f);
        terrain.materialTemplate = grass;
        Physics.SyncTransforms();
        assembly.GetType("Utils").GetMethod("InvalidateHeightCache").Invoke(null, null);
        var ground = assembly.GetType("Utils").GetMethod("GetGroundHeight");
        float Ground(float x, float z) => (float)ground.Invoke(null, new object[] { new Vector3(x, 1000f, z) });

        var append = builder.GetMethod("Append", BindingFlags.NonPublic | BindingFlags.Static);
        var objects = new List<UnityEngine.Object> { terrainObject, data, grass };
        var timer = new System.Diagnostics.Stopwatch();
        for (int i = 0; i < lots.Length; i++)
        {
            Lot lot = lots[i];
            // The building stands on the level ground: the vertex mean of these lots lies inside their strips' inner side.
            Vector2 mean = lot.Ring.Aggregate((a, b) => a + b) / lot.Ring.Length;
            if (lot.Ring.Length == 6) mean = (lot.Ring[0] + lot.Ring[5]) * .5f + (Vector2)(turn * new Vector2(7f, 0f));
            var center = new Vector3(mean.x, Ground(mean.x, mean.y), mean.y);
            Vector2[] local = lot.Ring.Select(p => p - mean).ToArray();
            bool[] banked = Enumerable.Range(0, local.Length).Select(k => !lot.Flush.Contains(k)).ToArray();
            var meshes = new List<CombineInstance>();
            var materials = new List<Material>();
            var temporary = new List<Mesh>();
            timer.Start();
            append.Invoke(null, new object[] { local, banked, strips[i], center, meshes, materials, temporary, resolution == 513 });
            timer.Stop();
            objects.AddRange(temporary);

            var house = GameObject.CreatePrimitive(PrimitiveType.Cube);
            house.transform.position = center + Vector3.up * 3f;
            house.transform.rotation = Quaternion.Euler(0, -scene.Turn, 0);
            house.transform.localScale = new Vector3(7f, 6f, 7f);
            objects.Add(house);

            Require(meshes.Count == (lot.ExpectWall ? 1 : 0), $"{name} lot {i}: {meshes.Count} wall meshes");
            if (meshes.Count == 0) { stats.Add($"{name} lot {i}: no wall"); continue; }
            Mesh mesh = meshes[0].mesh;
            Require(materials[0] == wall && mesh.uv.Length == mesh.vertexCount && mesh.normals.Length == mesh.vertexCount, $"{name} lot {i}: wall mesh incomplete");
            if (resolution == 513)
                Require(mesh.HasVertexAttribute(VertexAttribute.TexCoord2), $"{name} lot {i}: missing close-up finish");
            else CheckUnbeveled(mesh, $"{name} lot {i}");
            var go = new GameObject("Wall");
            go.transform.position = center;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = wall;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            objects.Add(go);
            if (scene.Name is "fill" or "cut") CheckProfile(mesh, resolution == 513, scene.Name == "cut");

            // Terrain showing through the faces that look up (wall faces and copings), sampled inside every triangle.
            Vector3[] vertices = mesh.vertices; int[] triangles = mesh.triangles; Vector3[] normals = mesh.normals;
            string where = ""; int samples = 0, through = 0; float worst = 0f, top = float.MinValue, bottom = float.MaxValue;
            for (int t = 0; t < triangles.Length; t += 3)
            {
                if (normals[triangles[t]].y < .05f) continue;
                Vector3 a = vertices[triangles[t]] + center, b = vertices[triangles[t + 1]] + center, c = vertices[triangles[t + 2]] + center;
                top = Mathf.Max(top, Mathf.Max(a.y, Mathf.Max(b.y, c.y))); bottom = Mathf.Min(bottom, Mathf.Min(a.y, Mathf.Min(b.y, c.y)));
                for (int u = 1; u < 8; u++)
                    for (int v = 1; u + v < 8; v++)
                    {
                        Vector3 p = a + (b - a) * (u / 8f) + (c - a) * (v / 8f);
                        float above = Ground(p.x, p.z) - p.y;
                        samples++;
                        if (above > .005f) through++;
                        if (above > worst) { worst = above; where = $"at ({p.x:F1},{p.z:F1}) tri ({a.x:F1},{a.y:F1},{a.z:F1})({b.x:F1},{b.y:F1},{b.z:F1})({c.x:F1},{c.y:F1},{c.z:F1})"; }
                    }
            }
            stats.Add($"{name} lot {i}: strip {strips[i]:F2}m, {triangles.Length / 3} triangles, height {top - bottom:F1}m, terrain through {100f * through / Mathf.Max(1, samples):F1}% of samples, worst {worst:F2}m {where}");
        }
        stats.Add($"{name}: {timer.Elapsed.TotalMilliseconds:F1}ms for {lots.Length} lots");

        Capture(name, new Vector3(0, Ground(0, 0), 0), 34f, 38f, 20f);
        Capture(name + "-side", new Vector3(0, Ground(0, 0), 0), 30f, 22f, 115f);
        Capture(name + "-low", new Vector3(0, Ground(0, 5), 5), 13f, 16f, -35f);
        Capture(name + "-top", new Vector3(0, Ground(0, 5), 5), 32f, 89f, 0f);
        Capture(name + "-back", new Vector3(0, Ground(0, 5), 5), 20f, 28f, 190f);
        if (scene.Name == "fill") Capture(name + "-corner", new Vector3(15, Ground(0, 0) - 1, 15), 4.2f, 26, 220);
        if (scene.Name == "cut") Capture(name + "-corner", new Vector3(14, Ground(0, 0) + 3.5f, 14), 4.2f, 26, 40);
        foreach (UnityEngine.Object o in objects) UnityEngine.Object.DestroyImmediate(o);
    }

    static void CheckUnbeveled(Mesh mesh, string name)
    {
        var offsets = new List<Vector4>();
        mesh.GetUVs(2, offsets);
        Require(offsets.Count == mesh.vertexCount && offsets.All(v => v == Vector4.zero),
            $"{name}: normal LOD needs an explicit zero offset for every vertex at low quality");
    }

    static void CheckProfile(Mesh mesh, bool close, bool cut)
    {
        var corners = new List<Vector4>();
        mesh.GetUVs(2, corners);
        var vertices = mesh.vertices;
        var normals = mesh.normals;
        var wall = mesh.GetIndices(0).Distinct().ToArray();
        Vector3 Sharp(int i) => vertices[i] + (close ? (Vector3)corners[i] : Vector3.zero);
        var middle = wall.Select(Sharp).Where(p => Mathf.Abs(p.x) < 2 && p.z > 0).ToArray();
        float crest = middle.Max(p => p.y);
        var top = middle.Where(p => p.y == crest).ToArray();
        int facing = cut ? -1 : 1;
        float front = top.Max(p=>p.z * facing), toe = middle.Max(p=>p.z * facing);
        Require(Mathf.Abs(front - top.Min(p=>p.z * facing) - .30f) < .002f, "Narrow coping on a wide grading strip");
        float back = cut ? -16f : 16f - 1.60f;
        Require(Mathf.Abs(front - back - .30f) < .002f, "Coping starts at the high edge of the strip");
        // 切土の裾は帯の外に続く急斜面が終わるまで、0.5m刻みで延びる。
        float width = cut ? 2.15f : 1.65f;
        Require(Mathf.Abs(toe - back - width) < .002f, $"Expected wall width {width}, got {toe - back}");
        if (close)
            Require(wall.Any(i=>normals[i].x*facing>.6f && normals[i].z*facing>.6f && corners[i].w<0 && Sharp(i).x>12 && Sharp(i).z>12),
                "Missing bevel where two wall panels turn a corner");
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
