using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class RunwayQA
{
    const BindingFlags Fields = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static Assembly runtime;
    static string output;
    static int checks;
    static Type T(string type) => runtime.GetType(type, true);
    static object Field(object obj, string name) => obj.GetType().GetField(name, Fields).GetValue(obj);
    static void Set(object obj, string name, object value) => obj.GetType().GetField(name, Fields).SetValue(obj, value);
    static void Check(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }

    static RunwayQA()
    {
        if (SessionState.GetBool("RunwayQA", false)) EditorApplication.delayCall += Start;
    }

    public static void Run()
    {
        GraphicsSettings.defaultRenderPipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
        QualitySettings.renderPipeline = GraphicsSettings.defaultRenderPipeline;
        PlayerSettings.colorSpace = ColorSpace.Linear;
        ModelPrefabGenerator.SyncAll();
        SessionState.SetBool("RunwayQA", true);
        EditorApplication.EnterPlaymode();
    }

    static void Start()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.delayCall += Start; return; }
        SessionState.SetBool("RunwayQA", false);
        output = Directory.GetParent(Application.dataPath).FullName;
        string root = Path.GetFullPath(output + "/../..");
        try
        {
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
            {
                foreach (var dir in new[] { "Temp/bin/Debug", "Library/ScriptAssemblies", "Assets/Plugins" })
                {
                    var file = Path.Combine(root, dir, new AssemblyName(e.Name).Name + ".dll");
                    if (File.Exists(file)) return Assembly.LoadFrom(file);
                }
                return null;
            };
            runtime = Assembly.LoadFrom(root + "/Temp/bin/Debug/Assembly-CSharp.dll");
            var models = (MonoBehaviour)new GameObject("Models").AddComponent(T("ModelManager"));
            models.StartCoroutine(Guard(Suite()));
        }
        catch (Exception ex) { Finish(ex); }
    }

    static IEnumerator Guard(IEnumerator suite)
    {
        while (true)
        {
            try { if (!suite.MoveNext()) break; }
            catch (Exception ex) { Finish(ex); yield break; }
            yield return suite.Current;
        }
        Finish(null);
    }

    static void Finish(Exception ex)
    {
        File.WriteAllText(output + "/result.txt", ex == null ? "PASS checks=" + checks : "FAIL " + ex);
        EditorApplication.Exit(ex == null ? 0 : 1);
    }

    static GameObject Build(object path, List<Vector3> points, bool far)
    {
        if (far)
        {
            var parent = new GameObject("Far");
            var ground = (Mesh)T("RunwayPath").GetMethod("GenerateFar").Invoke(null, new object[] { parent, points, path, null });
            Check(ground != null, "Far runway surface");
            Object.DestroyImmediate(ground);
            return parent;
        }
        var setback = Activator.CreateInstance(T("SidewalkSetback"));
        var result = T("RunwayPath").GetMethod("Generate").Invoke(Activator.CreateInstance(T("RunwayPath")),
            new[] { path, points, setback, setback });
        var collider = (Mesh)result.GetType().GetProperty("Mesh").GetValue(result);
        Vector3 axis = (points[^1] - points[0]).normalized;
        Check(collider.vertices.All(v => Vector3.Dot(v - points[0], axis) >= -.01f &&
            Vector3.Dot(v - points[^1], axis) <= .01f), "Collider exceeds the thresholds");
        Object.DestroyImmediate(collider);
        return (GameObject)result.GetType().GetProperty("GeneratedObject").GetValue(result);
    }

    static void Verify(GameObject runway, List<Vector3> points, bool parallel = false)
    {
        Vector3 along = (points[1] - points[0]).normalized;
        Vector3 across = Vector3.Cross(Vector3.up, along).normalized;
        var marks = runway.transform.Find("RunwayMarkings").GetComponent<MeshFilter>().sharedMesh.vertices;
        var rubber = runway.transform.Find("RunwayRubber").GetComponent<MeshFilter>().sharedMesh;
        Check(rubber.vertices.All(p => Mathf.Abs(Vector3.Dot(p - points[0], across)) < 15.01f), "Tire marks on runway axis");
        foreach (var end in points)
            Check(marks.Any(p => Mathf.Abs(Vector3.Dot(p - end, across)) < 10f &&
                Mathf.Abs(Vector3.Dot(p - end, along)) is > 48f and < 76f), "Runway number at both ends");

        var lights = runway.GetComponent(T("RunwayLights"));
        var local = (IDictionary)Field(lights, "local");
        List<Matrix4x4> Positions(string kind) => (List<Matrix4x4>)local[Enum.Parse(T("RoadLightBatch+Kind"), kind)];
        float Station(Matrix4x4 m) => Vector3.Dot((Vector3)m.GetColumn(3) - points[0], along);
        float Lateral(Matrix4x4 m) => Vector3.Dot((Vector3)m.GetColumn(3) - points[0], across);
        float Facing(Matrix4x4 m) => Vector3.Dot(m.MultiplyVector(Vector3.forward), along);
        var white = Positions("RunwayCenter");
        var red = Positions("RunwayEnd");
        Check(white.All(m => Mathf.Abs(Lateral(m)) < .05f), "Centerline on runway axis");
        foreach (int sign in new[] { 1, -1 })
        {
            float FromEnd(Matrix4x4 m) => sign > 0 ? Station(m) : 1800f - Station(m);
            Check(white.Any(m => Mathf.Abs(FromEnd(m) - 15) < .05f && Facing(m) * sign < -.99f) &&
                red.Any(m => Mathf.Abs(FromEnd(m) - 15) < .05f && Facing(m) * sign > .99f),
                "Centerline color by direction");
            var barsAtEnd = Positions("RunwayTouchdown").Where(m => Facing(m) * sign < -.99f).ToList();
            Check(barsAtEnd.Count == 29 * 6 && barsAtEnd.All(m => FromEnd(m) is > 29f and < 900f) &&
                barsAtEnd.Count(m => Lateral(m) > 0) == 29 * 3, "Paired touchdown lights");
        }
        Check(new[] { "TaxiwayCenter", "TaxiwayEdge" }.All(kind =>
            local.Contains(Enum.Parse(T("RoadLightBatch+Kind"), kind)) == parallel), "Taxiway lights match pavement");
        if (parallel)
        {
            Check(Positions("TaxiwayCenter").Any(m => Mathf.Abs(Lateral(m) - 110f) < .05f), "Parallel taxiway center");
            Check(Positions("TaxiwayEdge").All(m => Lateral(m) >= 29.95f), "Taxiway edge crosses runway");
        }
        var flashes = Positions("RunwayFlash");
        var parts = ((IList)Field(runway.GetComponent(T("InstancedPartMember")), "instances")).Cast<object>().ToArray();
        var bars = parts.Where(p => ((string)Field(p, "path")).EndsWith("/approach_bar")).ToArray();
        Check(bars.Length == 58 && flashes.Count == 58 && Positions("RunwayApproach").Count == 326, "Lamp count");
        Check(runway.GetComponentsInChildren<Collider>().Length == 0, "Equipment colliders");
        for (int i = 0; i < bars.Length; i++)
        {
            int end = i / 29;
            Vector3 heading = (points[end] - points[1 - end]).normalized;
            Matrix4x4 pose = (Matrix4x4)Field(bars[i], "local");
            var expected = points[end] + heading * (60 + i % 29 * 30);
            Check(Vector3.ProjectOnPlane(pose.MultiplyPoint3x4(Vector3.zero) - expected, Vector3.up).magnitude < .05f, "Spacing");
            Check(Vector3.Dot(pose.MultiplyVector(Vector3.forward), heading) > .999f, "Lens facing");
            Check(Vector3.Distance(flashes[i].GetColumn(3), pose.MultiplyPoint3x4(new Vector3(0, .83f, .225f))) < .001f, "Flash alignment");
        }
        foreach (var part in parts.Where(p => ((string)Field(p, "path")).EndsWith("/approach_pile")))
        {
            var foot = ((Matrix4x4)Field(part, "local")).MultiplyPoint3x4(Vector3.down);
            Check(foot.y < (float)T("Utils").GetMethod("GetGroundHeight").Invoke(null, new object[] { foot }), "Floating pile");
        }
    }

    static void CheckAirspace(Camera cam)
    {
        var editor = new GameObject("RunwayEditor");
        var manager = editor.AddComponent(T("RoadPlanManager"));
        var earthwork = editor.AddComponent(T("RoadEarthworkPreview"));
        Set(manager, "PathType", 8);
        Set(manager, "PathSubtype", 802);
        Set(manager, "phase", Enum.Parse(T("RoadEditorPhase"), "Editing"));
        Set(manager, "earthworkPreview", earthwork);
        var alignment = manager.GetType().GetField("authoritativeAlignments", Fields).FieldType.GetElementType();
        Set(manager, "authoritativeAlignments", Array.CreateInstance(alignment, 0));
        var points = (IList)Field(manager, "points");
        object Anchor(float z, string role) => Activator.CreateInstance(T("PathBuildPoint"),
            new Vector3(0, 10, z), Enum.Parse(T("PathPointRole"), role));
        points.Add(Anchor(-1500, "Start"));
        points.Add(Anchor(1500, "End"));

        // 不等間隔の設計縦断。中点の標高は16mで、離着陸軸は敷地中心の35m左。
        var profile = new List<Vector3> { new(0, 10, -1500), new(0, 12, -1000), new(0, 22, 1500) };
        earthwork.GetType().GetProperty("PathProfiles").SetValue(earthwork, new List<List<Vector3>> { profile });
        var update = manager.GetType().GetMethod("UpdateAirspaceOverlay", Fields);
        update.Invoke(manager, new object[] { cam });
        var overlay = (Component)Field(manager, "airspaceRenderer");
        var mesh = overlay.GetComponent<MeshFilter>().sharedMesh;
        var vertices = mesh.vertices;
        foreach (float x in new[] { -3035f, -35f, 2965f })
            Check(vertices.Any(v => Vector3.Distance(v, new Vector3(x, 76f, 0)) < .01f),
                "Incorrect runway horizontal surface at X=" + x);
        Set(manager, "PathType", 1);
        update.Invoke(manager, new object[] { cam });
        Check(mesh.vertexCount == 0 && !overlay.gameObject.activeSelf, "Runway airspace remained after switching tools");
        Object.DestroyImmediate(editor);
    }

    static void CheckGradeAndFrontage()
    {
        // カメラを中央から片端へ移して反対端の地形が遠景に切り替わっても、路面の勾配は変わらない。
        var path = Activator.CreateInstance(T("GeneratedModels.PathSummary"));
        Set(path, "path_type", 8); Set(path, "path_variant", 802); Set(path, "width", 270f);
        Set(path, "follow_terrain", -1);
        Set(path, "start_point", new List<object> { 0f, 0f, 0f });
        Set(path, "end_point", new List<object> { 3000f, 0f, 0f });
        Set(path, "station_grade_profile", new List<object> { new[] { 0f, 3f, 0f }, new[] { 3000f, 1.5f, 0f } });
        var manager = new GameObject("RunwayGrade").AddComponent(T("PathManager"));
        var type = manager.GetType();
        Check((bool)type.GetMethod("IsGroundedPath").Invoke(null, new[] { path }), "Runway requires grading");
        var terrain = new GameObject("RunwayTiles").AddComponent(T("TerrainManager"));
        var settings = Activator.CreateInstance(T("TerrainSettingsData"));
        Set(settings, "map_width", 10000); Set(settings, "map_height", 10000); Set(settings, "cell_size", 500);
        Set(terrain, "terrainSettings", settings);
        Set(terrain, "farTerrainHeights", new float[51, 51]);
        var tiles = (IDictionary)Field(terrain, "terrainTiles");
        var flat = new TerrainData { heightmapResolution = 33, size = new Vector3(500, 32, 500) };
        GameObject Tile(int x, float elevation)
        {
            var tile = Terrain.CreateTerrainGameObject(flat);
            tile.transform.position = new Vector3(x, elevation, 0);
            tiles[new Vector2Int(x / 500, 0)] = tile.GetComponent<Terrain>();
            return tile;
        }
        var start = Tile(0, 3f);
        var end = Tile(3000, 1.5f);
        float lift = (float)T("RoadPartHeights").GetField("ROAD_SPLINE_OFFSET").GetValue(null);
        List<Vector3> near = null;
        foreach (var hidden in new[] { null, start, end })
        {
            start.SetActive(hidden != start);
            end.SetActive(hidden != end);
            T("Utils").GetMethod("InvalidateHeightCache").Invoke(null, null);
            near = (List<Vector3>)type.GetMethod("CalculatePathPoints").Invoke(manager, new object[] { path, false });
            var far = (List<Vector3>)type.GetMethod("CalculateFarPoints").Invoke(manager, new[] { path });
            Check(near.Count > 2 && far.Count == 2 && near.Concat(far).All(p =>
                Mathf.Abs(p.y - (3f - p.x / 2000f + lift)) < .001f), "Runway design elevations across LODs");
        }
        Object.DestroyImmediate(start);
        Object.DestroyImmediate(end);
        Object.DestroyImmediate(flat);
        Object.DestroyImmediate(terrain.gameObject);
        T("Utils").GetMethod("InvalidateHeightCache").Invoke(null, null);
        var detailed = Build(path, near, false);
        var mesh = detailed.transform.Find("RunwayBody").GetComponent<MeshFilter>().sharedMesh;
        var vertices = mesh.vertices;
        var pavement = mesh.GetIndices(0).Select(i => vertices[i]).ToArray();
        Check(pavement.Any(v => v.z > 0) && pavement.Any(v => v.z < 0) &&
            pavement.All(v => v.y > 3f - v.x / 2000f), "Runway and taxiway above the graded surface");
        Object.DestroyImmediate(detailed);
        Object.DestroyImmediate(manager.gameObject);

        var layout = Activator.CreateInstance(T("RunwayLayout"), Fields, null, new object[] { 802, 270f, 3000f }, null);
        bool Contact(float length, float gap, float expected)
        {
            float[][] ring = { new[] { 0f, -135f }, new[] { length, -135f - gap }, new[] { length, -240f }, new[] { 0f, -240f } };
            object[] args = { ring, Vector2.zero, Vector2.right, 1, null };
            bool hit = (bool)layout.GetType().GetMethod("Contact", Fields).Invoke(layout, args);
            if (hit) Check(Mathf.Abs((float)Field(args[4], "To") - expected) < .01f, "Clipped gate end");
            return hit;
        }
        Check(Contact(292, 2.004f, 292 * 2 / 2.004f) && Contact(60, 4, 30) && !Contact(58, 4, 0),
            "Runway frontage within the tolerance band");
    }

    static void CheckFlightThrust()
    {
        // 誘導路の形状に依存せず、接地・減速・駐機前後・離陸滑走の各区間を再現する。
        var flight = Activator.CreateInstance(T("AmbientVehicleManager+Flight"));
        var vehicle = Activator.CreateInstance(T("AmbientVehicleManager+Vehicle"));
        Set(vehicle, "flight", flight);
        var along = new[] { 0f, 6000f, 7200f, 7300f, 7350f, 7400f, 7500f, 9000f, 15000f };
        Set(flight, "along", along);
        Set(flight, "points", along.Select(s => Vector3.forward * s).ToArray());
        Set(flight, "speeds", new[] { 75f, 70f, 12f, 8f, 2f, 8f, 2f, 75f, 95f });
        Set(flight, "parkIndex", 4);
        float stop = along[4];
        float ThrustAt(float s)
        {
            Set(flight, "s", s);
            Set(flight, "parkedUntil", s > stop ? 0f : -1f);
            T("AmbientVehicleManager").GetMethod("MoveFlight", Fields).Invoke(null, new[] { vehicle, 0f });
            return (float)Field(flight, "thrust");
        }
        float touchdown = ThrustAt(along[1]);
        float rollout = ThrustAt((along[1] + along[2]) / 2);
        Check(touchdown > 0.9f && rollout > 0 && rollout < touchdown, "Engine fades through landing rollout");
        Check(ThrustAt(stop - 1) == 0 && ThrustAt(stop + 1) == 0, "Idle thrust on taxi and pushback");
        Check(ThrustAt(along[^3]) == 1f && (float)Field(vehicle, "speed") < 10f, "Takeoff thrust before gaining speed");
    }

    static void CheckTerminal(Component master)
    {
        var row = Activator.CreateInstance(T("MasterDataStore+AgentMasterItem"));
        Set(row, "building_shape", 3);
        ((IDictionary)Field(master, "agentMasterById"))[1101] = row;
        var data = new TerrainData { heightmapResolution = 513, size = new Vector3(512, 32, 512) };
        var terrain = Terrain.CreateTerrainGameObject(data);
        terrain.transform.position = new Vector3(-256, 0, -256);
        Physics.SyncTransforms();
        void Refresh() => T("Utils").GetMethod("InvalidateHeightCache").Invoke(null, null);
        Refresh();
        var gate = Activator.CreateInstance(T("RunwayLayout+Gate"), Fields, null, new object[] { 7, 1, 1380f, 1620f }, null);
        var aircraft = new Bounds(Vector3.zero, new Vector3(37, 12, 38.2f));
        var manager = T("AmbientVehicleManager");
        foreach (bool rotated in new[] { false, true })
        {
            // 接道前に敷地中央に建った例と、道路沿いに建った例。頂点0→1が車寄せ側。
            Vector2 Point(float x, float z) => rotated ? new Vector2(-z, x) : new Vector2(x, z);
            Vector2[] Rect(float half, float front, float rear) =>
                new[] { Point(-half, front), Point(half, front), Point(half, rear), Point(-half, rear) };
            List<object> Ring(Vector2[] points) => points.Select(p => (object)new List<object> { p.x, p.y }).ToList();
            var lot = Rect(120, -80, 80);
            var shape = rotated ? Rect(109, -69, -7.35f) : Rect(71, -47, 47);
            var terminal = Activator.CreateInstance(T("GeneratedModels.BuildingSummary"));
            Set(terminal, "variant", 1101); Set(terminal, "center_point", new List<object> { 0f, 0f });
            Set(terminal, "polygon", Ring(shape));
            var parcel = Activator.CreateInstance(T("GeneratedModels.ParcelSummary"));
            Set(parcel, "polygon", Ring(lot)); Set(parcel, "site_strip_width", 9.8f); Set(parcel, "parcel_type", 1);
            Vector2[] Flat() => (Vector2[])T("SiteGrading").GetMethod("Flat").Invoke(null,
                new object[] { terminal, parcel, lot, Vector3.zero });
            Check(Flat().SequenceEqual(lot), "Level parcel without frontage");
            var layout = T("OpenSpaceLayout");
            Vector2[] Fit(Vector2[] outline, Vector2[] level, Vector2[] boundary) =>
                (Vector2[])layout.GetMethod("AirportFootprint", Fields).Invoke(null, new object[] { outline, level, boundary });
            var body = Fit(shape, lot, lot);
            Vector2 rear = Point(0, 1);
            Check(Mathf.Abs(Vector2.Dot(body[0] - lot[0], rear) - 14f) < .01f, "Terminal driveway depth");
            // 奥行き39mでは壁だけを後退させる余地がない。前後に整地帯がある場合も両端の車路だけが道路側の境界に届く。
            var shallow = Rect(109, -29, 10);
            var site = Rect(120, -30, 80);
            var outer = Rect(128, -38, 88);
            var terminalBounds = Fit(shallow, site, outer);
            var walls = (Vector2[])terminalBounds.Clone();
            walls[0] += rear * 7.99f;
            walls[1] += rear * 7.99f;
            walls[2] -= rear * 13;
            walls[3] -= rear * 13;
            var frontage = rotated ? (outer[2], outer[3]) : (outer[3], outer[2]);
            var plan = layout.GetMethod("EntranceLot", Fields).Invoke(null, new object[] { site, shallow, walls, 30f, .27f,
                new Dictionary<string, Vector2>(), Enum.Parse(T("OpenSpaceLayout+EntranceSite"), "Airport"), frontage, outer });
            IEnumerable<Vector2> Surface(string material) => ((IEnumerable)Field(plan, "Surfaces")).Cast<object>()
                .Where(s => (string)Field(s, "Material") == material).SelectMany(s => (Vector2[])Field(s, "Polygon"));
            var exits = Surface("site_asphalt").Where(v => Vector2.Dot(v, rear) < -37.99f)
                .Select(v => Vector2.Dot(v, Point(1, 0))).OrderBy(x => x).ToArray();
            Check((bool)Field(plan, "Bare") && exits.Length == 4 && exits[1] < -65 && exits[2] > 65 &&
                exits[1] - exits[0] > 7 && exits[3] - exits[2] > 7, "Driveway entry and exit");
            var link = Surface("floor").Where(v => Vector2.Dot(v, rear) > 80.01f).ToArray();
            Check(link.Length == 2 && link.All(v => Vector2.Dot(v, rear) > 87.99f) &&
                Mathf.Abs(Vector2.Distance(link[0], link[1]) - 30) < .01f, "Only the taxiway crosses the rear slope");
            Vector2[] Route(Vector2[] facade, Vector2[] apron, Vector2 exit) =>
                (Vector2[])layout.GetMethod("ParkingRoute", Fields).Invoke(null,
                    new object[] { terminalBounds, facade, apron, exit, aircraft });
            Check(Route(terminalBounds, Rect(120, -30, 55), Point(0, 55)) == null, "No parking where the tail would overhang");
            // 接続口の正面が沖止めでも、搭乗橋が使えれば前方扉を蛇腹に合わせる。
            foreach (var (exit, bridge) in new[] { (0, 54), (-80, 18) })
            {
                var route = Route(walls, site, Point(exit, 88));
                Check(route != null && Vector2.Distance(route[^1], Point(exit, 88)) < .01f, "Connected stand");
                Vector2 nose = route[0] - rear * aircraft.max.z;
                Vector2 door = nose + Point(2, 5.8f);
                Check(Vector2.Distance(door, terminalBounds[3] + Point(bridge - 3, -1.4f)) < .01f, "Front door at boarding bridge");
                Check(Vector2.Dot(nose - walls[3], rear) > 5.7f && Vector2.Dot((route[1] - route[0]).normalized, rear) > .999f,
                    "Straight final approach clear of the terminal");
            }
            var clipped = new[] { Point(-120,-30), Point(120,-30), Point(120,80), Point(-65,80), Point(-65,43), Point(-120,43) };
            var alternate = Route(walls, clipped, Point(-63, 88));
            Check(alternate != null && Mathf.Abs(Vector2.Dot(alternate[0] - terminalBounds[3], Point(1,0)) - 49) < .01f,
                "Other bridge when the nearest stand is too shallow");
            var path = Activator.CreateInstance(T("GeneratedModels.PathSummary"));
            Set(path, "path_type", 8); Set(path, "path_variant", 802); Set(path, "width", 270f);
            List<object> End(float x) => new() { Point(x, 215).x, 0f, Point(x, 215).y };
            Set(path, "start_point", End(-1500)); Set(path, "end_point", End(1500));
            foreach (bool reverse in new[] { false, true })
            {
                var flight = manager.GetMethod("PlanFlight", Fields).Invoke(null, new[] { path, gate, reverse, terminal, parcel, aircraft });
                Check(flight != null, "Terminal parking route");
                var vehicle = Activator.CreateInstance(T("AmbientVehicleManager+Vehicle"));
                Set(vehicle, "flight", flight);
                float stop = ((float[])Field(flight, "along"))[(int)Field(flight, "parkIndex")];
                foreach (int offset in new[] { -1, 0, 1 })
                {
                    Set(flight, "s", stop + offset);
                    manager.GetMethod("PlaceFlight", Fields).Invoke(null, new[] { vehicle, 0f, true });
                    var p = (Vector3)Field(vehicle, "position");
                    float distance = Vector2.Dot(new Vector2(p.x, p.z) - body[2], rear);
                    Check(Mathf.Abs(distance - aircraft.max.z - 8.3f - Math.Abs(offset)) < .01f, "Nose on stand stop line");
                    Check(Mathf.Abs(Mathf.DeltaAngle((float)Field(vehicle, "heading"), rotated ? 90 : 180)) < .1f, "Nose-in pushback");
                }
            }
            if (!rotated) continue;
            // 辺の両端だけが平らでも、途中に斜面があればその辺だけ帯を残す。
            var heights = new float[513, 513];
            for (int x = 210; x < 300; x++)
                for (int z = 367; z <= 376; z++) heights[z, x] = (z - 366) * .01f;
            data.SetHeights(0, 0, heights);
            Refresh();
            var flat = Flat();
            Check(Mathf.Abs(flat.Max(p => p.y) - 110.2f) < .01f && flat.Min(p => p.y) == -120 &&
                flat.Min(p => p.x) == -80 && flat.Max(p => p.x) == 80, "Only the sloping edge keeps the bank");
        }
        Object.DestroyImmediate(terrain);
        Object.DestroyImmediate(data);
        Refresh();
    }

    static IEnumerator Suite()
    {
        CheckFlightThrust();
        var master = new GameObject("Master").AddComponent(T("MasterDataStore"));
        var row = Activator.CreateInstance(T("PathMasterItem"));
        Set(row, "model_type", "runway"); Set(row, "body_material", "PATH_CONCRETE"); Set(row, "width", 60f);
        ((IDictionary)Field(master, "pathMasterById"))[801] = row;
        Set(master, "backendInitialized", true);
        CheckTerminal(master);
        var path = Activator.CreateInstance(T("GeneratedModels.PathSummary"));
        Set(path, "path_id", 1); Set(path, "path_variant", 801); Set(path, "path_type", 8); Set(path, "width", 60f);
        var points = new List<Vector3> { new Vector3(0, 4.1f, 0), new Vector3(0, 4.1f, 1800) };
        // 始端は平地、終端は海へ下る岸。地中に延びる杭の長さと通路の有無を同じ滑走路で検査する。
        var data = new TerrainData { heightmapResolution = 513, size = new Vector3(4096, 32, 4096) };
        var heights = new float[513, 513];
        for (int z = 0; z <= 512; z++)
            for (int x = 0; x <= 512; x++)
                heights[z, x] = Mathf.Lerp(12, 3, Mathf.InverseLerp(1860, 1880, z * 8 - 1024)) / 32;
        data.SetHeights(0, 0, heights);
        var terrain = Terrain.CreateTerrainGameObject(data);
        terrain.transform.position = new Vector3(-2048, -8, -1024);
        terrain.GetComponent<Terrain>().drawHeightmap = false;
        Set(path, "status", T("Constants").GetField("STATUS_CONSTRUCTING").GetValue(null));
        var construction = Build(path, points, false);
        Check(!construction.transform.Find("RunwayMarkings") && !construction.transform.Find("RunwayRubber"), "No markings during construction");
        Check(construction.GetComponent(T("RunwayLights")) == null && construction.GetComponent(T("InstancedPartMember")) == null, "Construction");
        Object.DestroyImmediate(construction);
        Set(path, "status", T("Constants").GetField("STATUS_ACTIVE").GetValue(null));
        var skew = points.Select(p => Quaternion.Euler(0, 38, 0) * p).Reverse().ToList();
        var far = Build(path, skew, true);
        Verify(far, skew);
        Object.DestroyImmediate(far);
        // 誘導路付きでは敷地の左へ寄せた離着陸軸に沿う。逆向きに引いた場合も同じ設備を共有する。
        var parallel = Activator.CreateInstance(T("PathMasterItem"));
        Set(parallel, "model_type", "runway"); Set(parallel, "body_material", "PATH_CONCRETE"); Set(parallel, "width", 200f);
        ((IDictionary)Field(master, "pathMasterById"))[802] = parallel;
        Set(parallel, "follow_terrain", false);
        CheckGradeAndFrontage();
        Set(path, "path_variant", 802); Set(path, "width", 200f);
        Vector3 left = Vector3.Cross((skew[1] - skew[0]).normalized, Vector3.up);
        float shift = (float)T("Constants").GetField("RUNWAY_AXIS_LEFT_M").GetValue(null);
        var offset = Build(path, skew, true);
        var shifted = skew.Select(p => p + left * shift).ToList();
        Verify(offset, shifted, true);
        Object.DestroyImmediate(offset);
        var detailed = Build(path, skew, false);
        Verify(detailed, shifted, true);
        var ground = detailed.transform.Find("RunwayBody").GetComponent<MeshFilter>().sharedMesh;
        int invalid = ground.normals.Count(n => !(n.sqrMagnitude > .99f && n.sqrMagnitude < 1.01f));
        Check(invalid == 0, $"Invalid runway surface and fence normals: {invalid}/{ground.vertexCount}");
        Object.DestroyImmediate(detailed);
        Set(path, "path_variant", 801); Set(path, "width", 60f);
        var cam = Camera.main ?? new GameObject("Main").AddComponent<Camera>();
        cam.tag = "MainCamera";
        CheckAirspace(cam);
        cam.transform.position = new Vector3(3, 2.8f, 2706);
        var runway = Build(path, points, false);
        Verify(runway, points);
        var items = ((IList)Field(runway.GetComponent(T("InstancedPartMember")), "instances")).Cast<object>();
        var walk = items.Where(p => ((string)Field(p, "path")).EndsWith("/approach_walk")).ToList();
        Check(walk.Count > 0 && walk.All(p => ((Matrix4x4)Field(p, "local")).m23 > 1800), "Shoreline spans");
        var index = T("RunwayLights").GetMethod("FlashIndex", Fields);
        for (int cycle = 0; cycle < 2; cycle++)
        {
            for (int i = 0; i < 29; i++)
                Check((int)index.Invoke(null, new object[] { cycle * .5f + (i + .5f) * .014f }) == 28 - i, "Flash order");
            Check((int)index.Invoke(null, new object[] { cycle * .5f + .46f }) < 0, "Dark gap");
        }
        var shader = Resources.Load<Shader>("Shaders/RoadLights");
        Check(shader != null && !ShaderUtil.ShaderHasError(shader), "Road lights shader");
        if (!Environment.GetCommandLineArgs().Contains("-captureRunway")) yield break;

        // 検証シーンの海面と敷地。滑走路の描画には本編の生成器と灯火のバッチをそのまま使う。
        void Surface(Vector3 center, Vector3 size, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.transform.position = center;
            go.transform.localScale = size;
            var surface = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = color };
            surface.SetFloat("_Smoothness", 0f);
            surface.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            go.GetComponent<Renderer>().sharedMaterial = surface;
        }
        Surface(new Vector3(0, 1.5f, 420), new Vector3(780, 5, 2880), new Color(.42f, .49f, .28f));
        Surface(new Vector3(0, -.5f, 0), new Vector3(12000, 1, 12000), new Color(.09f, .25f, .36f));
        var sun = Object.FindAnyObjectByType<Light>() ?? new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.transform.rotation = Quaternion.Euler(41, 210, 0);
        sun.shadows = LightShadows.Soft;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.fieldOfView = 39;
        cam.nearClipPlane = .15f;
        cam.farClipPlane = 8000;
        cam.targetTexture = new RenderTexture(1600, 900, 24);
        var pixels = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        T("TrafficClock").GetMethod("SetManualPaused").Invoke(null, new object[] { true });
        void View(Vector3 position, Vector3 focus, bool night)
        {
            cam.transform.position = position;
            cam.transform.LookAt(focus);
            cam.backgroundColor = night ? new Color(.025f,.045f,.095f) : new Color(.7f,.82f,.88f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = night ? new Color(.035f,.055f,.10f) : new Color(.38f,.42f,.49f);
            sun.intensity = night ? .035f : 1.15f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = cam.backgroundColor;
            RenderSettings.fogStartDistance = night ? 1050 : 60;
            RenderSettings.fogEndDistance = night ? 4500 : 1700;
            T("NightLights").GetMethod("SetLevel").Invoke(null, new object[] { night ? 1f : 0f });
        }
        void Save(string name)
        {
            RenderTexture.active = cam.targetTexture;
            pixels.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
            pixels.Apply();
            File.WriteAllBytes(output + "/Captures/" + name + ".png", pixels.EncodeToPNG());
            RenderTexture.active = null;
        }
        int settle = (int)T("DrawLodConfig").GetField("REEVALUATE_INTERVAL_FRAMES").GetValue(null) + 3;
        View(new Vector3(3, 6.5f, 2705), new Vector3(0, 5, 2700), false);
        for (int j = 0; j < settle; j++) yield return null;
        Save("day");
        View(new Vector3(19, 13, 2127), new Vector3(0, 5, 2100), false);
        for (int j = 0; j < settle; j++) yield return null;
        Save("crossbar");
        View(new Vector3(-3, 6.4f, -908), new Vector3(0, 5, -900), false);
        for (int j = 0; j < settle; j++) yield return null;
        Save("land");
        View(new Vector3(3, 6.5f, 2705), new Vector3(0, 5, 2700), true);
        for (int j = 0; j < settle; j++) yield return null;
        Save("lens");
        View(new Vector3(341, 232, 2972), new Vector3(0, 4, 2200), true);
        for (int j = 0; j < settle; j++) yield return null;
        var lights = runway.GetComponent(T("RunwayLights"));
        var selected = (List<Matrix4x4>)Field(lights, "flashes");
        for (int i = 0; i < 30; i++)
        {
            T("TrafficClock").GetField("pausedAt", Fields).SetValue(null, i / 60f);
            yield return null;
            if (i == 0 || i == 12 || i == 24)
            {
                int station = (int)index.Invoke(null, new object[] { i / 60f });
                float distance = 60 + station * 30 + .225f;
                Check(selected.Count == 2 && Mathf.Abs(selected[0].m23 + distance) < .002f
                    && Mathf.Abs(selected[1].m23 - 1800 - distance) < .002f, "Both ends in phase");
            }
            Save("night" + i.ToString("D2"));
        }

        // 夜間の霞の中で、閃光が消えている間も滑走路と平行誘導路をたどれるかを同じ構図で確認する。
        runway.SetActive(false);
        Set(path, "path_variant", 802); Set(path, "width", 200f);
        Build(path, new List<Vector3> { points[1], points[0] }, false);
        void NightView(Vector3 position, Vector3 focus)
        {
            View(position, focus, true);
            RenderSettings.fogStartDistance = 60f + position.y;
            RenderSettings.fogEndDistance = 2300f + position.y * 4f;
        }
        NightView(new Vector3(73, 49, -225), new Vector3(27, 1, 0));
        for (int j = 0; j < settle; j++) yield return null;
        Save("threshold");
        NightView(new Vector3(40, 39, -720), new Vector3(35, 4, 130));
        for (int j = 0; j < settle; j++) yield return null;
        Save("final");
        NightView(new Vector3(490, 495, -130), new Vector3(-10, 4, 650));
        for (int j = 0; j < settle; j++) yield return null;
        Save("field");
        Check(!ShaderUtil.ShaderHasError(shader), "Rendered shader");
    }
}
