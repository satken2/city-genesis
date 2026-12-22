#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GeneratedModels;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static UnityEngine.Mathf;

public sealed class GroundGrassQA : MonoBehaviour
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    TerrainManager terrain;
    Terrain tile;
    Camera cam;
    GroundGrassRenderer grass;
    CityDataCache city;
    static readonly List<string> log = new();

    public static void Run()
    {
        PlayerSettings.colorSpace = ColorSpace.Linear;
        SessionState.SetBool("GroundGrassQA", true);
        EditorApplication.EnterPlaymode();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Begin()
    {
        if (!SessionState.GetBool("GroundGrassQA", false)) return;
        SessionState.EraseBool("GroundGrassQA");
        new GameObject("QA").AddComponent<GroundGrassQA>();
    }

    static void Check(bool ok, string msg) { if (!ok) throw new Exception(msg); }
    static T Read<T>(object o, string name) => (T)o.GetType().GetField(name, Private).GetValue(o);
    static void Set(object o, string name, object value) => o.GetType().GetField(name, Private | BindingFlags.Public).SetValue(o, value);

    IEnumerator Start()
    {
        // 起動時の再コンパイルが遅れて完了すると、検証中にコルーチンが破棄されて結果を返せなくなる。
        EditorApplication.LockReloadAssemblies();
        var steps = Test();
        while (true)
        {
            try
            {
                if (!steps.MoveNext()) break;
            }
            catch (Exception e)
            {
                File.WriteAllText("result.txt", "FAIL " + e + "\n" + string.Join("\n", log));
                EditorApplication.UnlockReloadAssemblies();
                EditorApplication.Exit(1);
                yield break;
            }
            yield return steps.Current;
        }
        File.WriteAllText("result.txt", "PASS\n" + string.Join("\n", log));
        EditorApplication.UnlockReloadAssemblies();
        EditorApplication.Exit(0);
    }

    void Setup()
    {
        foreach (var other in FindObjectsByType<Camera>(FindObjectsSortMode.None)) other.enabled = false;
        foreach (var other in FindObjectsByType<Light>(FindObjectsSortMode.None)) other.enabled = false;
        ShaderUtil.allowAsyncCompilation = false;
        var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
        GraphicsSettings.defaultRenderPipeline = pipeline;
        QualitySettings.renderPipeline = pipeline;
        QualitySettings.vSyncCount = 0;
        pipeline.shadowDistance = 90;
        pipeline.msaaSampleCount = 4;
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional; sun.shadows = LightShadows.Soft;
        sun.color = new Color(1, .943f, .86f); sun.intensity = 2.65f;
        sun.transform.rotation = Quaternion.Euler(38, 63, 0);
        sun.shadowBias = .19f; sun.shadowNormalBias = .24f; sun.shadowStrength = .87f;
        RenderSettings.sun = sun;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(.56f, .66f, .79f);
        RenderSettings.ambientEquatorColor = new Color(.49f, .56f, .26f);
        RenderSettings.ambientGroundColor = new Color(.38f, .35f, .26f);
        cam = new GameObject("Camera").AddComponent<Camera>();
        cam.tag = "MainCamera";
        Check(Camera.main == cam, "main camera");
        cam.targetTexture = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        cam.nearClipPlane = .08f;
        cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        cam.GetUniversalAdditionalCameraData().antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        cam.transform.position = new Vector3(249, 11.75f, 240);
        cam.transform.LookAt(new Vector3(250, 10.22f, 246));
        cam.fieldOfView = 49;
        city = CityDataCache.Ensure();
        Set(city, "<IsComplete>k__BackingField", true);
        terrain = new GameObject("Land").AddComponent<TerrainManager>();
        grass = terrain.GetComponent<GroundGrassRenderer>();
        Set(terrain, "terrainSettings", new TerrainSettingsData { map_width = 1000, map_height = 1000, cell_size = 500, dynamic_map_spacing = 1 });
        Set(terrain, "cachedCellVersions", new Dictionary<Vector2Int,int>());
        Set(terrain, "cellVersionsDirty", false);
        var data = new TerrainData { heightmapResolution = 513, size = new Vector3(500, 64, 500) };
        var grid = new float[513,513];
        for (int j = 0; j <= 512; j++)
        for (int i = 0; i <= 512; i++)
        {
            float x = i * 500f / 512, z = j * 500f / 512;
            grid[j, i] = (10 + .17f * Sin(z * .32f) + SmoothStep(0, 1, InverseLerp(2, 18, Abs(x - Spine(z)))) *
                (2.7f * PerlinNoise(x * .062f, z * .062f) + .11f * PerlinNoise(x * .92f, z * .92f)) + Max(0, z - 260) * .09f) / 64;
        }
        data.SetHeights(0, 0, grid);
        tile = Terrain.CreateTerrainGameObject(data).GetComponent<Terrain>();
        tile.heightmapPixelError = 1;
        Read<Dictionary<Vector2Int, Terrain>>(terrain, "terrainTiles")[Vector2Int.zero] = tile;
        Read<Dictionary<Vector2Int, int>>(terrain, "dynamicCellVersions")[Vector2Int.zero] = 0;
        tile.materialTemplate = new Material(Resources.Load<Shader>("Shaders/DepthOffsetTerrainLit"));
        SetCover(Constants.GROUND_COVER_GRASSLAND);
        Road();
    }

    void SetCover(int cover)
    {
        Set(terrain, "cityGroundCover", cover);
        var profile = terrain.ActiveGroundCover;
        var layer = new TerrainLayer { diffuseTexture = Resources.Load<Texture2D>(profile.textureResource), tileSize = profile.textureTileSize };
        tile.terrainData.terrainLayers = new[] { layer };
        typeof(TerrainManager).GetMethod("ApplyTerrainMaterialSettings", Private).Invoke(terrain, new object[] { tile.materialTemplate });
    }

    static float Spine(float z) => 250 + 2.5f * Sin((z - 246) * .18f);
    void Road()
    {
        const string key = "Models/Paths/p201/body";
        var manager = new GameObject("Models").AddComponent<ModelManager>();
        var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/" + key + ".fbx");
        var prefab = new GameObject("Road template");
        prefab.SetActive(false);
        prefab.AddComponent<MeshFilter>().sharedMesh = model.GetComponentInChildren<MeshFilter>().sharedMesh;
        prefab.AddComponent<MeshRenderer>().sharedMaterial = Resources.Load<Material>("PATH_SAND");
        Read<Dictionary<string, GameObject>>(manager, "_modelCache")[key] = prefab;
        var points = new List<Vector3>();
        for (int j = 0; j <= 100; j++)
        {
            float z = 215 + j;
            var point = new Vector3(Spine(z), 0, z);
            point.y = Utils.GetGroundHeight(point) + RoadPartHeights.ROAD_SPLINE_OFFSET;
            points.Add(point);
        }
        var road = new GameObject("P201");
        var spline = RoadPath.BuildSpline(road, points, true);
        var body = RoadPath.CreateSplineMesh(road, spline, key, 3f, 0, RoadPartHeights.BODY_ABOVE_SPLINE);
        var filter = body.GetComponent<MeshFilter>();
        var mesh = filter.sharedMesh;
        var vertices = mesh.vertices;
        var colors = mesh.colors32;
        int fitted = 0;
        for (int i = 0; i < vertices.Length; i++)
        {
            if (colors[i].a != 0) continue;
            var p = filter.transform.TransformPoint(vertices[i]);
            float depth = Utils.GetGroundHeight(p) - p.y;
            if (depth > .013f && depth < .061f) fitted++;
        }
        Check(fitted >= points.Count, "road shoulder contact " + fitted);
        RoadPath.GroundDirtShoulder(filter);
        var refitted = mesh.vertices;
        for (int i = 0; i < vertices.Length; i++)
            if (colors[i].a != 0) Check(refitted[i] == vertices[i], "road surface moved");
        var polygon = new List<object>();
        for (int side = -1; side <= 1; side += 2)
            for (int j = 0; j <= 100; j++)
            {
                float z = side < 0 ? 215 + j : 315 - j;
                float dx = (Spine(z + .1f) - Spine(z - .1f)) / .2f;
                polygon.Add(new List<object> { Spine(z) + side * 1.5f * Sqrt(1 + dx * dx), z });
            }
        city.Register(new ConstructionPathSummary { path_id = 1, path_variant = 201, status = Constants.STATUS_ACTIVE, polygon = polygon });
    }

    Color32[] Capture(string name)
    {
        var previous = RenderTexture.active;
        RenderTexture.active = cam.targetTexture;
        var image = new Texture2D(cam.targetTexture.width, cam.targetTexture.height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, image.width, image.height), 0, 0);
        image.Apply();
        RenderTexture.active = previous;
        File.WriteAllBytes(name + ".png", image.EncodeToPNG());
        var pixels = image.GetPixels32();
        Destroy(image);
        return pixels;
    }

    // 同じカメラを連続描画し、各組の最後でGPUの完了まで待つ。フレーム全体の時間ではない。
    void Measure(string name)
    {
        var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
        void Finish()
        {
            var previous = RenderTexture.active;
            RenderTexture.active = cam.targetTexture;
            pixel.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            RenderTexture.active = previous;
        }
        var visible = new List<MeshRenderer>();
        foreach (var renderer in grass.GetComponentsInChildren<MeshRenderer>())
            if (renderer.name == "Grass" && renderer.enabled) visible.Add(renderer);
        Check(visible.Count > 0, name + " visible meshes");
        double Batch(bool draw)
        {
            foreach (var renderer in visible) renderer.enabled = draw;
            cam.Render(); cam.Render();
            Finish();
            const int frames = 16;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int n = 0; n < frames; n++) cam.Render();
            Finish();
            return watch.Elapsed.TotalMilliseconds / frames;
        }
        var on = new double[9];
        var off = new double[9];
        var delta = new double[9];
        for (int i = 0; i < on.Length; i++)
        {
            bool first = i % 2 == 0;
            double a = Batch(first), b = Batch(!first);
            on[i] = first ? a : b;
            off[i] = first ? b : a;
            delta[i] = on[i] - off[i];
        }
        foreach (var renderer in visible) renderer.enabled = true;
        Array.Sort(on); Array.Sort(off); Array.Sort(delta);
        log.Add($"{name} ms/render {on[4]:F3}, hidden {off[4]:F3}, paired delta {delta[4]:F3} (p25 {delta[2]:F3}, p75 {delta[6]:F3})");
        Destroy(pixel);
    }

    // 同じ区画の利用状態だけを切り替え、カメラを動かさずに生え際の更新を確認する。
    IEnumerator ParcelTest()
    {
        var masters = new GameObject("Masters").AddComponent<MasterDataStore>();
        Set(masters, "backendInitialized", true);
        var agents = Read<Dictionary<int, MasterDataStore.AgentMasterItem>>(masters, "agentMasterById");
        agents[1] = new MasterDataStore.AgentMasterItem { draw_floor = true };
        agents[2] = new MasterDataStore.AgentMasterItem { draw_floor = false };
        agents[3] = new MasterDataStore.AgentMasterItem { model_type = Constants.MODEL_FARM };
        agents[1002] = new MasterDataStore.AgentMasterItem { model_type = Constants.MODEL_FARM };
        Read<Dictionary<string, GameObject>>(ModelManager.Instance, "_modelCache")["Models/Buildings/a1002/0/site_crop"] = tile.gameObject;
        var polygon = new List<object> { new List<object> { 251.5f, 243 }, new List<object> { 263, 243 },
            new List<object> { 263, 249 }, new List<object> { 251.5f, 249 }, new List<object> { 251.5f, 243 } };
        var field = Read<Dictionary<Vector2Int, GroundGrassField>>(grass, "fields")[new Vector2Int(15, 15)];
        float Amount(float x) => field.texture.GetPixelBilinear((x - field.area.xMin) / field.area.width, (246 - field.area.yMin) / field.area.height).g;
        float original = Amount(253);
        Check(original > .05f, "parcel reference");
        int version = 0;
        void Occupy(int usage) => city.Register(new ParcelSummary { parcel_id = 7, parcel_type = Constants.PARCEL_LAND,
            status = Constants.STATUS_ACTIVE, version = ++version, polygon = polygon, usage_id = usage });
        foreach (var (name, variant, status, grows) in new[]
        {
            ("vacant", 0, 0, true),
            ("building", 2, Constants.STATUS_CONSTRUCTING, false),
            ("bare", 2, Constants.STATUS_ACTIVE, true),
            ("panel", 1, Constants.STATUS_ACTIVE, false),
            ("farm", 3, Constants.STATUS_ACTIVE, true),
            ("crop", 1002, Constants.STATUS_ACTIVE, false),
            ("paused", 3, Constants.STATUS_PAUSED, true),
            ("demolition", 3, Constants.STATUS_DEMOLISHING, false),
            ("cleared", 0, 0, true)
        })
        {
            if (variant == 0) Occupy(Constants.VALUE_NONE);
            else
            {
                if (!city.TryGetBuilding(12, out _)) Occupy(12);
                city.Register(new BuildingSummary { agent_id = 12, version = ++version, parcel_id = 7, variant = variant,
                    status = status, center_point = new List<object> { 258, 246 } });
            }
            for (int i = 0; i < 240 && field.revision != city.Revision; i++) yield return null;
            Check(field.revision == city.Revision, "parcel refresh " + name);
            Check(Amount(253) == (grows ? original : 0) && Amount(250) == 0, "grass and road " + name);
            Check(city.PropsIn(field.area, 0).obstacles.Exists(o => o.key == "parcel:7") &&
                city.DevelopedObstacles().Exists(o => o.key == "parcel:7"), "tree masks " + name);
        }
        log.Add("Parcel grass, road and tree masks passed through construction, floor changes and demolition");
    }

    IEnumerator RoadEdgeTest()
    {
        var masters = Read<Dictionary<int, PathMasterItem>>(MasterDataStore.Instance, "pathMasterById");
        var models = Read<Dictionary<string, GameObject>>(ModelManager.Instance, "_modelCache");
        foreach (string part in new[] { "body", "sidewalk" })
        {
            string key = "Models/Paths/p1/" + part;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/" + key + ".fbx");
            var template = new GameObject(part);
            template.SetActive(false);
            var mesh = model.GetComponentInChildren<MeshFilter>().sharedMesh;
            template.AddComponent<MeshFilter>().sharedMesh = mesh;
            var slots = new Material[mesh.subMeshCount];
            Array.Fill(slots, Resources.Load<Material>(part == "body" ? "PATH_ASPHALT" : "PATH_PAVING_STONE"));
            template.AddComponent<MeshRenderer>().sharedMaterials = slots;
            models[key] = template;
        }
        var field = Read<Dictionary<Vector2Int, GroundGrassField>>(grass, "fields")[new Vector2Int(15, 15)];
        float Amount() => field.texture.GetPixelBilinear((252.75f - field.area.xMin) / field.area.width, (246 - field.area.yMin) / field.area.height).g;
        int version = 0;
        void Lot(int id, float gap, bool occupied = true)
        {
            float a = 250 + id * (1.5f + gap), b = 250 + id * 10;
            float x = Min(a,b), y = Max(a,b);
            city.Register(new ParcelSummary { parcel_id = 20 + id, version = ++version, status = Constants.STATUS_ACTIVE,
                usage_id = occupied ? 12 : Constants.VALUE_NONE, parcel_type = Constants.PARCEL_LAND,
                polygon = new List<object> { new List<object>{x,241}, new List<object>{y,241}, new List<object>{y,251},
                    new List<object>{x,251}, new List<object>{x,241} } });
        }
        GameObject RoadAt(DrawLod lod, int variant, float walk = 0, float lift = 0, bool curved = false, int extra = 0)
        {
            masters[variant] = new PathMasterItem { width = 3, sidewalk_width = walk, side_width = 0, lanes = 1,
                body_material = variant == 201 ? "PATH_SAND" : "PATH_ASPHALT" };
            var path = new PathSummary { path_id = 11, path_type = Constants.PATH_STREET, path_variant = variant,
                width = 3, status = Constants.STATUS_ACTIVE, curved = curved,
                start_point = new List<object>{250,0,236-extra}, end_point = new List<object>{250,0,256+extra} };
            var points = new List<Vector3>();
            for (int i = -extra; i <= 20+extra; i++)
            {
                var p = new Vector3(250 + (curved ? .5f * Sin(i * PI / 20) : 0), 0, 236+i);
                p.y = Utils.GetGroundHeight(p) + RoadPartHeights.ROAD_SPLINE_OFFSET + lift;
                points.Add(p);
            }
            PathDrawContext.Begin(lod);
            PathDrawContext.SetPath(path);
            try { return new RoadPath().Generate(path, points).GeneratedObject; }
            finally { PathDrawContext.End(); }
        }
        MeshFilter Edge(GameObject road) => road.GetComponentInChildren<RoadEdgeSurface>().GetComponent<MeshFilter>();
        city.Register(new BuildingSummary { agent_id = 12, version = 100, variant = 1, status = Constants.STATUS_ACTIVE,
            center_point = new List<object>{258,246} });
        Lot(1, 2); Lot(-1, 2.01f);
        for (int i = 0; i < 240 && field.revision != city.Revision; i++) yield return null;
        float original = Amount();
        Check(original > 0, "missing grass in gap");
        var normal = RoadAt(DrawLod.Normal, 201);
        Check(normal.GetComponentInChildren<RoadEdgeSurface>() == null, "normal LOD has gap filler");
        Destroy(normal);
        var road = RoadAt(DrawLod.Close, 201);
        var edge = Edge(road);
        var dirt = edge.sharedMesh;
        Check(dirt != null && dirt.bounds.min.x > 251 && Abs(dirt.bounds.max.x - 253.5f) < .001f, "2m inclusive, 2.01m excluded");
        Check(edge.GetComponent<MeshRenderer>().sharedMaterial.name == "PATH_SAND" && edge.GetComponent<Collider>() == null, "dirt and no picking");
        Check(Array.TrueForAll(dirt.normals, n => n.y > 0), "dirt winding");
        for (int i = 0; i < 240 && field.revision != city.Revision; i++) yield return null;
        Check(Amount() == 0, "grass through filler");
        road.SetActive(false);
        for (int i = 0; i < 240 && field.revision != city.Revision; i++) yield return null;
        Check(Amount() == original, "parking did not restore grass");
        Lot(1, 2, false);
        road.SetActive(true);
        Check(edge.sharedMesh == null, "cached edge connects to vacant parcel");
        Lot(-1, 1);
        var refresh = RoadEdgeSurface.RefreshActive(city);
        while (refresh.MoveNext()) yield return null;
        Check(edge.sharedMesh != null && edge.sharedMesh.bounds.max.x < 249 &&
            Array.TrueForAll(edge.sharedMesh.normals, n => n.y > 0), "active refresh / left winding");
        road.SetActive(false);
        Destroy(road);
        Lot(1, 1.5f);
        foreach (var (walk, lift, material) in new[] { (0f,0f,"PATH_CONCRETE"), (.75f,0f,"PATH_PAVING_STONE"), (.75f,5f,""), (0f,-5f,"") })
        {
            var other = RoadAt(DrawLod.Close, 221, walk, lift, true);
            var part = Edge(other);
            if (lift != 0) Check(part.sharedMesh == null, "non-ground filler");
            else Check(part.sharedMesh != null && part.GetComponent<MeshRenderer>().sharedMaterial.name == material, material);
            if (walk > 0 && lift == 0)
                Check(part.GetComponent<MeshRenderer>().sharedMaterial.GetTexture("_BaseMap") != null, "missing sidewalk texture");
            other.SetActive(false);
            Destroy(other);
        }
        // 長い街路は親のLODが通常のまま。敷地の途中で表示区間を区切り、境界から先だけに面が出るか確かめる。
        var longRoad = RoadAt(DrawLod.Normal, 201, extra: 140);
        var section = Array.Find(longRoad.GetComponentsInChildren<SplinePartLod>(), s => s.IsBody);
        var build = Read<Func<DrawLod, double, double, GameObject>>(section, "build");
        Check(build(DrawLod.Normal, .5, .75).GetComponentInChildren<RoadEdgeSurface>() == null, "normal section");
        var detail = build(DrawLod.Close, .5, .75);
        var bounds = Edge(detail).GetComponent<MeshRenderer>().bounds;
        float start = detail.GetComponent<MeshRenderer>().bounds.min.z;
        Check(Abs(bounds.min.z - start) < .03f && Abs(bounds.max.z - 251) < .01f, "close section bounds " + bounds + " start " + start);
        longRoad.SetActive(false);
        Destroy(longRoad);
        Lot(-1, 2, false);
        city.Register(new ParcelSummary { parcel_id = 21, version = ++version, status = Constants.STATUS_ACTIVE,
            usage_id = 12, parcel_type = Constants.PARCEL_LAND, polygon = new List<object>
            {
                new List<object>{253,241}, new List<object>{260,241}, new List<object>{260,251},
                new List<object>{252,251}, new List<object>{253,247}, new List<object>{256,247},
                new List<object>{256,245}, new List<object>{253,245}, new List<object>{253,241}
            } });
        var concave = RoadAt(DrawLod.Close, 201);
        var frontage = Edge(concave).sharedMesh;
        var vertices = frontage.vertices;
        var triangles = frontage.triangles;
        Check(frontage.bounds.min.z < 242 && frontage.bounds.max.z > 250, "missing frontage");
        for (int i = 0; i < triangles.Length; i += 3)
        {
            float a = vertices[triangles[i]].z, b = vertices[triangles[i + 1]].z, c = vertices[triangles[i + 2]].z;
            Check(Max(a, b, c) <= 245.01f || Min(a, b, c) >= 246.99f, "filled the recess of a concave parcel");
        }
        concave.SetActive(false);
        Destroy(concave);
        Lot(1, 2, false);
        log.Add("Close road edges: materials, curves, 2m cutoff, grade, grass, cache, occupation, section LOD and concave parcel passed");
    }

    void CheckRunwayGrass()
    {
        var shader = Resources.Load<Shader>("Shaders/GroundGrass");
        float Amount(float x, float z)
        {
            var field = new GroundGrassField(new Vector3(x, 0, z), 8);
            field.Refresh(terrain, city, Constants.GROUND_COVER_GRASSLAND, shader);
            float amount = field.texture == null ? 0 : field.texture.GetPixelBilinear(.5f, .5f).g;
            field.Dispose();
            return amount;
        }
        List<object> Point(float x, float z) => new() { x, z };
        void Runway(int variant, float half, int version, int status = Constants.STATUS_ACTIVE)
        {
            city.Register(new ConstructionPathSummary {
                path_id = 8, version = version, path_type = Constants.PATH_RUNWAY, path_variant = variant,
                status = status, width = half * 2, start_point = new List<object> { 160f, 0f, -950f },
                end_point = new List<object> { 160f, 0f, 850f },
                polygon = new List<object> { Point(160-half,-950), Point(160+half,-950), Point(160+half,850), Point(160-half,850) }
            });
        }
        float verge = Amount(200, 100);
        Runway(Constants.RUNWAY_SIMPLE, 75, 1);
        Check(verge > .05f && Amount(200, 100) == verge && Amount(187, 100) == 0, "Runway verge and shoulder");
        Runway(Constants.RUNWAY_WITH_TAXIWAY, 135, 2, Constants.STATUS_CONSTRUCTING);
        Check(Amount(200, 100) == 0, "Runway earthworks");
        Runway(Constants.RUNWAY_WITH_TAXIWAY, 135, 3);
        Check(Amount(200, 100) == verge && Amount(260, 100) > .05f, "Runway infield and verge");
        Check(Amount(125, 100) == 0 && Amount(235, 100) == 0 && Amount(180, 212.5f) == 0, "Runway and taxiways");
        Check(city.DevelopedObstacles().Exists(o => o.key == "path:8" && o.polygon[0][0] == 25 && o.polygon[1][0] == 295),
            "Runway forest exclusion");
        float before = Amount(270, 350);
        city.Register(new BuildingSummary { agent_id = 13, variant = 1101, status = Constants.STATUS_ACTIVE,
            center_point = Point(350, 350), parcel_id = 8 });
        void Terminal(int usage, int version) => city.Register(new ParcelSummary { parcel_id = 8, usage_id = usage,
            version = version, polygon = new List<object> { Point(295,300), Point(295,400), Point(405,400), Point(405,300) } });
        Terminal(13, 1);
        Check(before > .05f && Amount(270, 350) == 0, "Apron connection");
        Terminal(Constants.VALUE_NONE, 2);
        Check(Amount(270, 350) == before, "Removed apron connection");
        log.Add("Runway grass, taxiways, apron and forest masks passed");
    }

    // 同じ位置の株を、傾斜角が同じで向きだけが異なる斜面に置いて比較する。
    void CheckGrassSlope()
    {
        var data = tile.terrainData;
        float Amount(Vector2 gradient)
        {
            var heights = new float[33, 33];
            for (int z = 0; z < 33; z++)
            for (int x = 0; x < 33; x++)
                heights[z, x] = .5f + ((x - 16) * gradient.x + (z - 16) * gradient.y) * data.heightmapScale.x / data.size.y;
            data.SetHeights(272, 240, heights);
            var field = new GroundGrassField(new Vector3(281.25f, 0, 250), 8);
            field.Refresh(terrain, city, Constants.GROUND_COVER_GRASSLAND, Resources.Load<Shader>("Shaders/GroundGrass"));
            float amount = field.texture == null ? 0 : field.texture.GetPixelBilinear(.5f, .5f).g;
            field.Dispose();
            return amount;
        }
        float axis = Amount(Vector2.right), diagonal = Amount(Vector2.one.normalized);
        Check(axis > .05f && Abs(axis - diagonal) < .01f, $"grass on 45° slopes {axis} / {diagonal}");
        Check(Amount(Vector2.right * 1.6f) == 0, "grass on cliff");
        log.Add($"Grass on 45° slopes, axis {axis:F3}, diagonal {diagonal:F3}");
    }

    IEnumerator Test()
    {
        // 設定保存の確認先は検証プロジェクト。本物のユーザー設定には触れない。
        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(UserDataDir).GetField("root", flags).SetValue(null, Directory.GetCurrentDirectory());
        typeof(UserDataDir).GetField("resolved", flags).SetValue(null, true);
        GraphicsConfig.Grass = false;
        GraphicsConfig.Quality = GraphicsQuality.Low;
        GraphicsConfig.Save();
        GraphicsConfig.Grass = true;
        GraphicsConfig.Quality = GraphicsQuality.High;
        GraphicsConfig.Load();
        Check(!GraphicsConfig.Grass && GraphicsConfig.Quality == GraphicsQuality.Low, "settings");
        Setup();
        yield return null; yield return null; yield return null;
        Check(Read<GroundGrassMesh>(grass, "blades") == null, "off generated grass");
        Color32[] before = Capture("off");
        log.Add($"{SystemInfo.graphicsDeviceName}, {cam.targetTexture.width}x{cam.targetTexture.height}, MSAA {cam.targetTexture.antiAliasing}x");
        int previous = 0;
        GraphicsConfig.Grass = true;
        foreach (var quality in new[] { GraphicsQuality.Low, GraphicsQuality.Standard, GraphicsQuality.High })
        {
            GraphicsConfig.Quality = quality;
            int frames = 0;
            do
            {
                yield return null;
                if (++frames > 450) throw new Exception("grass preparation timeout " + quality);
            } while (frames < 4 || Read<bool>(grass, "building") || Read<List<GroundGrassField>>(grass, "pending").Count > 0);
            yield return null;
            var library = Read<GroundGrassMesh>(grass, "blades");
            Check(library != null, "missing grass " + quality);
            int vertices = 0;
            foreach (Mesh m in library.meshes) vertices += m.vertexCount;
            Check(vertices > previous, "mesh budget " + quality);
            previous = vertices;
            var fields = Read<Dictionary<Vector2Int, GroundGrassField>>(grass, "fields");
            Check(fields.Count > 0 && fields.Count < 120, "resident range");
            var field = fields[new Vector2Int(15, 15)];
            float Amount(float x) => field.texture.GetPixelBilinear((x - field.area.xMin) / field.area.width, (246 - field.area.yMin) / field.area.height).g;
            Check(Amount(250) == 0 && Amount(253) > .05f, "road mask");
            var pixels = Capture(quality.ToString());
            int changed = 0;
            for (int i = 0; i < pixels.Length; i++) if (Abs(pixels[i].g - before[i].g) >= 8) changed++;
            Check(changed > 15000, "missing grass pixels " + quality);
            int submitted = 0;
            foreach (var filter in grass.GetComponentsInChildren<MeshFilter>())
                if (filter.name == "Grass" && filter.GetComponent<MeshRenderer>().enabled) submitted += filter.sharedMesh.vertexCount;
            log.Add($"{quality}: {vertices} shared vertices, {submitted} selected vertices, {fields.Count} fields, {frames} frames, {changed} changed pixels");
            Measure(quality.ToString());
        }
        var parcels = ParcelTest();
        while (parcels.MoveNext()) yield return parcels.Current;
        var edges = RoadEdgeTest();
        while (edges.MoveNext()) yield return edges.Current;
        GraphicsConfig.Grass = false;
        yield return null; yield return null;
        Check(Read<int>(grass, "used") == 0 && Read<GroundGrassMesh>(grass, "blades") == null, "toggle off");
        foreach (var filter in grass.GetComponentsInChildren<MeshFilter>()) Check(filter.name != "Grass", "orphaned grass");
        GraphicsConfig.Grass = true;
        cam.transform.position = new Vector3(256, 19, 238);
        cam.transform.LookAt(new Vector3(250, 10, 248));
        foreach (int cover in new[] { Constants.GROUND_COVER_LUSH, Constants.GROUND_COVER_SEMI_ARID, Constants.GROUND_COVER_SNOW })
        {
            SetCover(cover);
            for (int i = 0; i < 200; i++)
            {
                yield return null;
                if (i > 5 && !Read<bool>(grass, "building") && Read<List<GroundGrassField>>(grass, "pending").Count == 0) break;
            }
            Check((Read<GroundGrassMesh>(grass, "blades") != null) == terrain.ActiveGroundCover.HasGrass, "cover " + cover);
            Capture("cover" + cover);
        }
        GraphicsConfig.Grass = false;
        SetCover(Constants.GROUND_COVER_GRASSLAND);
        yield return null; yield return null;
        Check(Read<Dictionary<Vector2Int, GroundGrassField>>(grass, "fields").Count == 0, "release");
        CheckGrassSlope();
        CheckRunwayGrass();
        foreach (var name in new[] { "GroundGrass", "PathDirt", "DepthOffsetTerrainLit", "DepthOffsetSimpleLitFar" })
        {
            var shader = Resources.Load<Shader>("Shaders/" + name);
            Check(shader && shader.isSupported, name);
            foreach (var message in ShaderUtil.GetShaderMessages(shader))
                Check(message.severity.ToString() != "Error", name + ": " + message.message);
        }
    }
}
#endif
