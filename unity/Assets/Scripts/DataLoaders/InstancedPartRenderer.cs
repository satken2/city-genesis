using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 表示中の建物の散布パーツ(scatter1, 2, …)と道路の沿道設備を、1つずつのメッシュやオブジェクトにせず、共有モデルの GPU インスタンシングで描く。
/// 配置は持ち主が決める(建物は <see cref="ScatterLayout"/>、道路は <see cref="RoadEquipmentGenerator"/>)。ここでは持ち主をまたいで
/// 部品を空間でまとめ、部品ごとの描画LODを地形プロップの規則で選ぶ。接写の建物の部品だけは、建物に合わせて接写にする。
/// 部品は自分の材質のまま描くので、持ち主の色モードとハイライトは掛からない。
/// 建物の部品はほかの敷地装飾と同じく影を落とさない。道路の設備と、影を落とすと指定された建物の部品は、木とプロップの影の設定に従って落とす。
/// </summary>
[DefaultExecutionOrder(110)] // After StreetOcclusion.
public sealed class InstancedPartRenderer : MonoBehaviour
{
    /// <summary>
    /// One placed part. path is the part resource path without the LOD suffix; local is relative to the building object.
    /// use above 0 draws the part only while the owning building's operation rate (0-1) exceeds it (parked cars, port containers).
    /// shadows lets a building's part cast shadows like roadside equipment (things as large as the building's own parts).
    /// </summary>
    public struct Instance
    {
        public string path;
        public Matrix4x4 local;
        public float use;
        // 柵際の演出は区画ごとの固定のしきい値を持つ。0 は治安と無関係な部品。
        internal float minBlight;
        internal bool seated;
        public bool shadows;
        internal float lotSize;
        internal bool parkedCar;
        // 園内の灯具はモデルと光を一緒に扱う。光だけの部品は path を持たない。
        internal RoadLightBatch.Kind lamp;
        internal bool NeedsPower => lamp is RoadLightBatch.Kind.Park or RoadLightBatch.Kind.Floodlight
            or RoadLightBatch.Kind.Stadium or RoadLightBatch.Kind.Rooftop or RoadLightBatch.Kind.SiteLamp
            or RoadLightBatch.Kind.ApronCenter or RoadLightBatch.Kind.ApronEdge or RoadLightBatch.Kind.ApronStop
            or RoadLightBatch.Kind.WorksWhite or RoadLightBatch.Kind.WorksAmber or RoadLightBatch.Kind.WorksMast;
    }

    /// <summary>Shared part model. layout is the placement bounding box, measured as when combining into a building mesh. render is null without meshes.</summary>
    public sealed class Model
    {
        public PropRenderModel render;
        public Bounds layout;
    }

    /// <summary>
    /// Destination for scatter parts while generating a shown building. Null combines them into the generated mesh
    /// (plan previews and thumbnails, which have no building object lifetime).
    /// </summary>
    internal static List<Instance> Sink;

    /// <summary>
    /// 同じモデルの描画をまとめる範囲の一辺（m）。出入りや描画LODの変更時も、該当する範囲だけを組み直す。
    /// 部品は自分の位置のグループに入る。道路のように長い持ち主の部品は複数のグループに分かれる。
    /// </summary>
    private const float GroupSize = 256f;
    /// <summary>道路の設備を接写にする距離を決める大きさ(m)の下限。低い柵や植え込みも街路樹と同じ距離で接写にし、目の前で形が替わらないようにする。</summary>
    private const float RoadCloseRadius = 4f;
    private const int BatchSize = 511;

    internal static float LongestSide(Bounds bounds, Vector3 scale)
    {
        var size = Vector3.Scale(bounds.size, scale);
        return Mathf.Max(Mathf.Abs(size.x), Mathf.Max(Mathf.Abs(size.y), Mathf.Abs(size.z)));
    }

    internal enum Appearance : byte { Original, Palette, Omitted }

    // 画面高1080px換算で、1mが8px以上なら最小の装飾まで戻す。境界付近での往復には1pxの幅を持たせる。
    // 距離による既存のLODとは独立させ、敷地の小物を隠しても元のLODへの復帰条件を変えない。
    internal static Appearance SelectAppearance(Instance item, float span, Appearance current)
    {
        if (!item.parkedCar && item.lotSize <= 0f) return Appearance.Original;
        float pixelsPerMeter = 1080f / Mathf.Max(.01f, span);
        if (pixelsPerMeter >= (current == Appearance.Original ? 7f : 8f)) return Appearance.Original;
        if (item.lotSize > 0f && item.lotSize * pixelsPerMeter < (current == Appearance.Omitted ? 9f : 8f))
            return Appearance.Omitted;
        return item.parkedCar ? Appearance.Palette : Appearance.Original;
    }

    private sealed class Group
    {
        public readonly HashSet<InstancedPartMember> members = new HashSet<InstancedPartMember>();
        public readonly List<Batch> batches = new List<Batch>();
        public Dictionary<RoadLightBatch.Kind, List<Matrix4x4>> lamps;
        public Bounds lampBounds;
        public bool dirty;
        public Vector3 lastCamera = Vector3.positiveInfinity;
        public float lastProjection;
        public bool lastOrthographic;
        public int lastDistanceVersion;
    }

    private sealed class Batch
    {
        public PropRenderModel.Part part;
        public InstanceSet instances;
        public bool shadows;
    }

    private readonly Dictionary<RoadLightBatch.Kind, RoadLightBatch> lights = new();
    // 旋回部だけは静的なグループに入れず、描画時の姿勢を使う。旋回で周辺の配置を組み直さない。
    private readonly HashSet<InstancedPartMember> cranes = new();
    private readonly List<Matrix4x4> beaconPoses = new();
    private readonly RoadLightBatch beacons = new(RoadLightBatch.Kind.Crane);
    private static InstancedPartRenderer instance;
    private (bool details, bool pedestrians) fenceSettings;
    public static int SubmittedBatchCount { get; private set; }
    public static int SubmittedInstanceCount { get; private set; }
    public static int RebuiltGroupCount { get; private set; }
    public static int GroupCount => instance != null ? instance.groups.Count : 0;
    private static readonly Dictionary<(string, bool), Model> models = new Dictionary<(string, bool), Model>();
    private readonly Dictionary<Vector2Int, Group> groups = new Dictionary<Vector2Int, Group>();
    private readonly Dictionary<(PropRenderModel model, DrawLod lod, bool shadows, bool palette), List<Matrix4x4>> placements = new();
    private readonly Plane[] planes = new Plane[6];

    // Models resolve through ModelManager and may come from an asset pack. Reload them on city switches.
    static InstancedPartRenderer() => AssetPackStore.CityChanging += ForgetModels;

    /// <summary>Shared model of a part, or null if the part does not exist. road は道路の部品で、材質を道路の共有プールから引く。</summary>
    internal static Model GetModel(string path, bool road = false)
    {
        if (models.TryGetValue((path, road), out var model)) return model;
        var manager = ModelManager.Instance;
        if (manager == null) return null;
        var prefab = manager.GetModel(path, true);
        if (prefab != null)
        {
            model = new Model();
            Mesh mesh = road ? null : BuildingMeshUtils.CombineModuleMeshes(prefab, out _);
            if (road) model.render = PropRenderModel.FromPath(path, RoadPath.GetOrCreateRoadMaterial);
            else if (mesh != null)
            {
                model.layout = mesh.bounds;
                model.render = PropRenderModel.FromPath(path);
                Destroy(mesh);
            }
        }
        models[(path, road)] = model;
        return model;
    }

    private static void ForgetModels()
    {
        foreach (var model in models.Values) model?.render?.Dispose();
        models.Clear();
        if (instance == null) return;
        instance.placements.Clear();
        foreach (var group in instance.groups.Values)
        {
            foreach (var member in group.members) member.models = null;
            group.batches.Clear();
            group.dirty = true;
        }
    }

    internal static void Register(InstancedPartMember member)
    {
        if (instance == null)
        {
            instance = new GameObject("InstancedParts").AddComponent<InstancedPartRenderer>();
            RenderWorkScheduler.Start(instance, instance.Worker(), "InstancedParts", () => false);
        }
        if (member.craneLights != null)
        {
            instance.cranes.Add(member);
            return;
        }
        Resolve(member);
        var cam = Camera.main;
        foreach (var cell in member.cells)
        {
            if (cam != null) Evaluate(member, cell.Value, cam.transform.position, DrawLodEvaluator.GetTanHalfFov(cam), cam.orthographic);
            if (!instance.groups.TryGetValue(cell.Key, out var group)) instance.groups.Add(cell.Key, group = new Group());
            group.members.Add(member);
            group.dirty = true;
        }
    }

    /// <summary>Rebuild a registered member's groups before the next draw (its operation rate changed which parts show).</summary>
    internal static void MarkDirty(InstancedPartMember member)
    {
        if (instance == null || member.cells == null) return;
        foreach (var key in member.cells.Keys)
            if (instance.groups.TryGetValue(key, out var group)) group.dirty = true;
    }

    /// <summary>Rebuild the groups around center before the next draw (a gathering of emergency vehicles cleared its parked cars, or left).</summary>
    internal static void MarkDirty(Vector3 center, float radius)
    {
        if (instance == null) return;
        for (int x = Mathf.FloorToInt((center.x - radius) / GroupSize); x <= Mathf.FloorToInt((center.x + radius) / GroupSize); x++)
            for (int z = Mathf.FloorToInt((center.z - radius) / GroupSize); z <= Mathf.FloorToInt((center.z + radius) / GroupSize); z++)
                if (instance.groups.TryGetValue(new Vector2Int(x, z), out var group)) group.dirty = true;
    }

    /// <summary>Remove a member. Its groups are rebuilt before the next draw, so removed parts do not remain.</summary>
    internal static void Remove(InstancedPartMember member)
    {
        if (instance == null) return;
        if (member.craneLights != null) { instance.cranes.Remove(member); return; }
        if (member.cells == null) return;
        foreach (var key in member.cells.Keys)
        {
            if (!instance.groups.TryGetValue(key, out var group) || !group.members.Remove(member)) continue;
            if (group.members.Count == 0) instance.groups.Remove(key);
            else group.dirty = true;
        }
    }

    /// <summary>Resolve models and world placements from the owner's current transform.</summary>
    private static void Resolve(InstancedPartMember member)
    {
        int count = member.instances.Count;
        member.models = new Model[count];
        member.world = new Matrix4x4[count];
        member.centers = new Vector3[count];
        member.lods = new DrawLod[count];
        member.appearances = new Appearance[count];
        member.cells = new Dictionary<Vector2Int, List<int>>();
        Matrix4x4 owner = member.transform.localToWorldMatrix;
        for (int i = 0; i < count; i++)
        {
            var model = member.instances[i].path == null ? null : GetModel(member.instances[i].path, member.road);
            member.models[i] = model;
            member.world[i] = owner * member.instances[i].local;
            member.centers[i] = member.world[i].MultiplyPoint3x4(model?.render != null ? model.render.bounds.center : Vector3.zero);
            member.lods[i] = DrawLod.Normal;
            // モデルを読み直しても同じグループに残るよう、モデルの大きさによらない配置の原点で分ける。
            Vector3 origin = member.world[i].GetColumn(3);
            var key = new Vector2Int(Mathf.FloorToInt(origin.x / GroupSize), Mathf.FloorToInt(origin.z / GroupSize));
            if (!member.cells.TryGetValue(key, out var indices)) member.cells.Add(key, indices = new List<int>());
            indices.Add(i);
        }
    }

    /// <summary>
    /// Select the render LOD of the member's parts in one group (indices) with the terrain-prop rules. Return whether any part changed.
    /// Parts of an owner drawn at Close are Close whatever their own size, so they match what is combined into the owner's mesh.
    /// Roadside equipment all turns Close at the distance of a street tree (RoadCloseRadius).
    /// </summary>
    private static bool Evaluate(InstancedPartMember member, List<int> indices, Vector3 camera, float projection, bool orthographic)
    {
        bool changed = false;
        bool ownerClose = member.ownerLod != null && member.ownerLod.drawLod == DrawLod.Close;
        foreach (int i in indices)
        {
            // 航空障害灯と工場・港の灯りは持ち主が見えている限り、沿道の小物を省く距離を越えても描く。
            bool afar = RoadLightBatch.SeenFromAfar(member.instances[i].lamp);
            var render = member.models[i]?.render;
            if (afar && render == null) continue;
            if (render == null && member.instances[i].lamp == RoadLightBatch.Kind.None) continue;
            float distance = Vector3.Distance(member.centers[i], camera);
            DrawLod current = member.lods[i];
            DrawLod lod = ownerClose && DrawLodEvaluator.CanUseClose(current) ? DrawLod.Close
                : !afar && DrawLodEvaluator.PropHiddenByDistance(distance, current) ? DrawLod.Hidden
                : render == null ? DrawLod.Normal
                : DrawLodEvaluator.LimitDetail(DrawLodEvaluator.EvaluateBySize(
                    member.road ? Mathf.Max(render.Radius, RoadCloseRadius) : render.Radius, distance, projection, current, true, orthographic));
            var appearance = ownerClose || lod == DrawLod.Close ? Appearance.Original
                : SelectAppearance(member.instances[i], 2f * projection * (orthographic ? 1f : distance), member.appearances[i]);
            if (lod == current && member.appearances[i] == appearance) continue;
            member.appearances[i] = appearance;
            member.lods[i] = lod;
            changed = true;
        }
        return changed;
    }

    /// <summary>Resident worker reevaluating part LOD in groups the camera has moved relative to, or all groups after a distance setting change. Batches are rebuilt in LateUpdate.</summary>
    private IEnumerator Worker()
    {
        var keys = new List<Vector2Int>();
        while (true)
        {
            if (LodCamera.Fast) { yield return null; continue; }
            keys.Clear();
            keys.AddRange(groups.Keys);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            foreach (var key in keys)
            {
                var cam = Camera.main;
                if (cam == null || LodCamera.Fast) break;
                if (!groups.TryGetValue(key, out var group)) continue;
                Vector3 position = cam.transform.position;
                float projection = DrawLodEvaluator.GetTanHalfFov(cam);
                float move = DrawLodConfig.REEVALUATE_CAMERA_MOVE_DISTANCE;
                if ((position - group.lastCamera).sqrMagnitude < move * move && projection == group.lastProjection
                    && cam.orthographic == group.lastOrthographic && group.lastDistanceVersion == LodCamera.Version) continue;
                group.lastCamera = position;
                group.lastProjection = projection;
                group.lastOrthographic = cam.orthographic;
                group.lastDistanceVersion = LodCamera.Version;
                foreach (var member in group.members)
                {
                    if (member.models == null) Resolve(member);
                    if (member.cells.TryGetValue(key, out var indices) && Evaluate(member, indices, position, projection, cam.orthographic)) group.dirty = true;
                }
                if (timer.ElapsedMilliseconds > PerformanceConfig.SliceBudgetMs) { yield return RenderWorkScheduler.Continue; timer.Restart(); }
            }
            for (int i = 0; i < DrawLodConfig.REEVALUATE_INTERVAL_FRAMES; i++) yield return null;
        }
    }

    private void Rebuild(Vector2Int groupKey, Group group)
    {
        group.dirty = false;
        group.batches.Clear();
        if (group.lamps != null)
            foreach (var poses in group.lamps.Values) poses.Clear();
        bool hasLights = false;
        foreach (var list in placements.Values) list.Clear();
        foreach (var member in group.members)
        {
            if (member.models == null) Resolve(member);
            if (!member.cells.TryGetValue(groupKey, out var indices)) continue;
            foreach (int i in indices)
            {
                if (member.lods[i] == DrawLod.Hidden || member.appearances[i] == Appearance.Omitted || !member.Shows(i)) continue;
                var model = member.models[i];
                var render = model?.render;
                var item = member.instances[i];
                if (item.lamp != RoadLightBatch.Kind.None && (!item.NeedsPower || member.powered) && (item.path == null || render != null))
                {
                    var pose = member.world[i];
                    if (model != null) pose *= RoadLightBatch.LampPose(item.lamp, model.layout);
                    group.lamps ??= new();
                    if (!group.lamps.TryGetValue(item.lamp, out var poses)) group.lamps.Add(item.lamp, poses = new());
                    poses.Add(pose);
                    var bounds = Utils.TransformBounds(RoadLightBatch.BoundsFor(item.lamp), pose);
                    if (hasLights) group.lampBounds.Encapsulate(bounds); else group.lampBounds = bounds;
                    hasLights = true;
                }
                if (render == null) continue;
                var key = (render, member.lods[i], member.road || item.shadows, member.appearances[i] == Appearance.Palette);
                if (!placements.TryGetValue(key, out var list)) placements.Add(key, list = new List<Matrix4x4>());
                list.Add(member.world[i]);
            }
        }
        foreach (var entry in placements)
        {
            var transforms = entry.Value;
            if (transforms.Count == 0) continue;
            var (render, lod, shadows, palette) = entry.Key;
            var parts = palette ? render.ParkedCar(lod == DrawLod.Far)
                : lod == DrawLod.Close ? render.close : lod == DrawLod.Far ? render.far : render.normal;
            for (int start = 0; start < transforms.Count; start += BatchSize)
            {
                Batch previous = null;
                foreach (var part in parts)
                {
                    var batch = new Batch { part = part, shadows = shadows };
                    // 同じメッシュの材質ごとの描画では、配置行列とカリング範囲を共有できる。
                    if (previous != null && previous.part.mesh == part.mesh && previous.part.local.Equals(part.local))
                        batch.instances = previous.instances;
                    else
                    {
                        var matrices = new Matrix4x4[Mathf.Min(BatchSize, transforms.Count - start)];
                        for (int i = 0; i < matrices.Length; i++) matrices[i] = transforms[start + i] * part.local;
                        batch.instances = new InstanceSet(matrices, part.mesh.bounds);
                    }
                    group.batches.Add(batch);
                    previous = batch;
                }
            }
        }
    }

    private void LateUpdate()
    {
        SubmittedBatchCount = 0;
        SubmittedInstanceCount = 0;
        RebuiltGroupCount = 0;
        var cam = Camera.main;
        if (cam == null) return;
        var settings = (GraphicsConfig.DetailModels, GraphicsConfig.Pedestrians);
        if (settings != fenceSettings)
        {
            fenceSettings = settings;
            InstancedPartMember.RefreshFenceProps();
        }
        foreach (var entry in groups)
            if (entry.Value.dirty) { Rebuild(entry.Key, entry.Value); RebuiltGroupCount++; }
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        if (NightLights.Level > 0f && cranes.Count > 0)
        {
            beaconPoses.Clear();
            foreach (var crane in cranes)
            {
                if (!crane.source.isVisible) continue;
                var pose = crane.transform.localToWorldMatrix;
                foreach (var at in crane.craneLights)
                    beaconPoses.Add(RoadLightBatch.BlinkPose(pose.MultiplyPoint3x4(at), crane.craneBuilding));
            }
            beacons.Draw(cam, beaconPoses);
        }
        Vector3 position = cam.transform.position;
        // RenderTexture への撮影時にカメラを固定するとポールなどの部品だけが欠けるため、光点と同じくレイヤーで絞る。
        var drawCamera = cam.targetTexture == null ? cam : null;
        float shadowDistance = GraphicsConfig.PropShadows ? PropRenderPolicy.ShadowDistance : 0f;
        foreach (var group in groups.Values)
        {
            if (group.lamps != null && (NightLights.Level > 0f || group.lamps.ContainsKey(RoadLightBatch.Kind.ObstructionFlash))
                && GeometryUtility.TestPlanesAABB(planes, group.lampBounds))
            {
                foreach (var (kind, poses) in group.lamps)
                {
                    if (poses.Count == 0) continue;
                    if (!lights.TryGetValue(kind, out var batch)) lights.Add(kind, batch = new RoadLightBatch(kind));
                    batch.Draw(cam, poses);
                }
            }
            foreach (var batch in group.batches)
            {
                // 影を落とすバッチは視界の外でも出す(影は視界の中へ届く。視界の外の本体は Unity が worldBounds で省く)。
                Bounds bounds = batch.instances.bounds;
                bool shadows = batch.shadows && PropRenderPolicy.WithinShadowDistance(bounds, position, shadowDistance);
                bool inView = GeometryUtility.TestPlanesAABB(planes, bounds);
                if (!shadows && !inView) continue;
                var parameters = new RenderParams(UndergroundMaterials.ForSurface(batch.part.material))
                {
                    camera = drawCamera, worldBounds = bounds, receiveShadows = true,
                    shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off
                };
                var (calls, instances) = batch.instances.Draw(parameters, batch.part.mesh, batch.part.submesh, inView);
                SubmittedBatchCount += calls;
                SubmittedInstanceCount += instances;
            }
        }
    }

    private void OnDestroy()
    {
        beacons.Dispose();
        foreach (var batch in lights.Values) batch.Dispose();
        if (instance == this)
        {
            SubmittedBatchCount = 0;
            SubmittedInstanceCount = 0;
            RebuiltGroupCount = 0;
            instance = null;
        }
    }
}

/// <summary>
/// 持ち主1つぶんの部品を持ち、その寿命・表示・移動を <see cref="InstancedPartRenderer"/> へ伝える。
/// 建物の部品は建物自身のレンダラーが有効で差し替え待ち(<see cref="BuildingPresentation"/>)でない間、
/// 道路の部品は道路の表示(<see cref="VisualModeObject.IsVisualVisible"/>)が有効で差し替え待ち(<see cref="PathPresentation"/>)でない間だけ描く。
/// これらの状態や持ち主の Transform を変えるコードが RefreshObject を呼ぶ。毎フレームの監視はしない。
/// </summary>
public sealed class InstancedPartMember : MonoBehaviour
{
    internal readonly List<InstancedPartRenderer.Instance> instances = new List<InstancedPartRenderer.Instance>();
    internal InstancedPartRenderer.Model[] models;
    internal Matrix4x4[] world;
    internal Vector3[] centers;
    internal DrawLod[] lods;
    internal InstancedPartRenderer.Appearance[] appearances;
    /// <summary>グループの鍵から、そのグループに入る部品の番号。</summary>
    internal Dictionary<Vector2Int, List<int>> cells;
    /// <summary>道路の部品。材質を道路の共有プールから引き、影を落とし、表示を道路の表示状態に合わせる。</summary>
    internal bool road;
    /// <summary>持ち主の描画LOD。建物は自身が持ち、道路の部品の持ち主(パスの下のオブジェクト)は持たない(null)。</summary>
    internal DrawLodInfo ownerLod;
    internal MeshRenderer source;
    internal Vector3[] craneLights;
    internal int craneBuilding;
    private bool registered, wasVisible;
    private Matrix4x4 matrix;
    /// <summary>Operation rate (0-1) of the owning building. Read only by members holding parts with a use threshold.</summary>
    private float rate = 1f;
    // 玄関の前に置く演出は1棟につき最大1件。外構の仕事が後から部品を追加しても番号は変わらない。
    private int fenceProp = -1;
    private bool showFenceProp;
    // 完成した施設の灯具だけが受電を要する。道路と工事中の仮設灯は独立して点く。
    internal bool powered;
    private bool rated;
    private static readonly HashSet<InstancedPartMember> ratedMembers = new HashSet<InstancedPartMember>();

    /// <summary>Add parts placed for owner: a building object owning the MeshRenderer, or (road) an object under a path.</summary>
    public static void Add(GameObject owner, List<InstancedPartRenderer.Instance> items, bool road = false)
    {
        if (owner == null || items == null || items.Count == 0) return;
        if (!owner.TryGetComponent(out InstancedPartMember member))
        {
            member = owner.AddComponent<InstancedPartMember>();
            member.source = owner.GetComponent<MeshRenderer>();
            member.road = road;
            member.ownerLod = owner.GetComponent<DrawLodInfo>();
        }
        int fence = items.FindIndex(item => item.minBlight > 0f);
        if (fence >= 0) member.fenceProp = member.instances.Count + fence;
        member.instances.AddRange(items);
        if (fence >= 0 || (!member.rated && items.Exists(item => item.use > 0f || item.NeedsPower)))
        {
            member.rated = true;
            if (member.isActiveAndEnabled) ratedMembers.Add(member);
            member.ReadRate();
        }
        member.Reregister();
    }

    internal static void AddCraneLights(MeshRenderer top, Vector3[] positions, int buildingId)
    {
        var member = top.gameObject.AddComponent<InstancedPartMember>();
        member.source = top;
        member.craneLights = positions;
        member.craneBuilding = buildingId;
        member.Reregister();
    }

    /// <summary>Whether part i shows at the owner's current operation rate. Cars parked around emergency vehicles do not.</summary>
    internal bool Shows(int i) => (instances[i].use <= 0f || rate > instances[i].use)
        && (i != fenceProp || showFenceProp)
        && !(instances[i].parkedCar && IncidentSceneManager.Clears(world[i].GetColumn(3)));

    /// <summary>
    /// 稼働率・受電状態・治安は形状の版に関係なく変わるため、都市データの同期後に該当する建物だけを再確認する。
    /// </summary>
    public static void RefreshRates()
    {
        foreach (var member in ratedMembers)
            if (member.ReadRate() && member.registered) InstancedPartRenderer.MarkDirty(member);
    }

    // 初回は建物を読み終えてから治安の値が届くことがあり、エポック後の一括更新だけでは反映できない。
    internal static void RefreshFenceProps()
    {
        foreach (var member in ratedMembers)
            if (member.fenceProp >= 0 && member.ReadRate() && member.registered) InstancedPartRenderer.MarkDirty(member);
    }

    private bool ReadRate()
    {
        if (!TryGetComponent(out ObjectIdInfo info) || CityDataCache.Instance == null
            || !CityDataCache.Instance.TryGetBuilding(info.id, out var record)) return false;
        float next = BuildingMotion.OperationRate(record);
        bool show = false;
        if (fenceProp >= 0)
        {
            var item = instances[fenceProp];
            show = GraphicsConfig.DetailModels && (!item.seated || GraphicsConfig.Pedestrians)
                && CityDataCache.Instance.ParcelBlight(record.parcel_id) > item.minBlight;
        }
        if (next == rate && powered == record.has_power && show == showFenceProp) return false;
        showFenceProp = show;
        rate = next;
        powered = record.has_power;
        return true;
    }

    private bool Visible => isActiveAndEnabled && (craneLights != null || instances.Count > 0)
        && (road ? RoadShown(this) : source != null && source.enabled && !BuildingPresentation.IsPending(gameObject));

    /// <summary>表示管理や差し替え待ちは生成の後から道路に付くので、その都度親から探す。どちらも無い道路(プレビューなど)は描く。</summary>
    internal static bool RoadShown(Component owner)
    {
        var visual = owner.GetComponentInParent<VisualModeObject>();
        var presentation = owner.GetComponentInParent<PathPresentation>();
        return (visual == null || visual.IsVisualVisible) && (presentation == null || presentation.IsReady);
    }

    private void OnEnable()
    {
        if (rated) { ratedMembers.Add(this); ReadRate(); }
        Reregister();
    }

    private void OnDisable()
    {
        ratedMembers.Remove(this);
        if (registered) InstancedPartRenderer.Remove(this);
        registered = false;
    }

    private void Reregister()
    {
        if (registered) InstancedPartRenderer.Remove(this);
        registered = false;
        matrix = transform.localToWorldMatrix;
        wasVisible = Visible;
        if (!wasVisible) return;
        InstancedPartRenderer.Register(this);
        registered = true;
    }

    /// <summary>Reregister if the owner's visibility or Transform changed.</summary>
    public void Refresh()
    {
        if (wasVisible != Visible || matrix != transform.localToWorldMatrix) Reregister();
    }

    private static readonly List<InstancedPartMember> found = new List<InstancedPartMember>();

    /// <summary>Call Refresh on every InstancedPartMember on go (may be null or destroyed) and under it.</summary>
    public static void RefreshObject(GameObject go)
    {
        if (go == null) return;
        go.GetComponentsInChildren(true, found);
        foreach (var member in found) member.Refresh();
        found.Clear();
    }
}
