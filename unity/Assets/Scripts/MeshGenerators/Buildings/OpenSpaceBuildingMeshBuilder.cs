using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using GeneratedModels;
using NetTopologySuite.Geometries;
using NetTopologySuite.Triangulate.Polygon;

/// <summary>Convert placement plans to terrain-following surfaces and actual-size FBXs. Do not alter pathfinding data.</summary>
public sealed class OpenSpaceBuildingMeshBuilder : IBuildingMeshGenerator
{
    static readonly string[] Parts={"floor","site_asphalt","site_paving","site_grass","site_marking","site_curb","site_yellow","site_tactile","site_gravel","site_sand",
        "site_stop","site_bench","site_tree","site_shelter","site_light","site_clock","site_taxi","site_bollard","site_planter","site_vending",
        "site_hedge","site_bin","site_drink","site_joint","site_flagpole",
        "site_diamond","site_track","site_pitch","site_court","site_backstop","site_goal","site_net","site_hoop","site_fence","site_floodlight","site_stand"};
    // 番号付きの部品。1から連番である分だけ使う。
    static readonly string[] Series={"site_tree","site_shrub","site_feature","site_play","site_flower"};
    static readonly string[] CampusSeries={"site_tree","site_shrub","site_flower"};
    static readonly string[] BeachParts = { "floor", "site_sand", "site_foam", "site_pool", "site_curb", "site_grass", "site_paving",
        "site_store", "site_hut1", "site_tree1", "site_feature1" };
    // 玄関から通路を引く建物は、通路・駐車場・庭に使う部品だけを解決する。
    static readonly string[] EntranceLotParts={"site_asphalt","site_paving","site_grass","site_curb","site_marking","site_stop"};
    static readonly string[] AirportParts={"floor","site_asphalt","site_paving","site_curb","site_marking","site_yellow","site_red",
        "site_tactile","site_shelter","site_bench","site_taxi","site_light","site_planter",
        "site_hedge","site_fence","site_shed","site_clutter1","site_floodlight"};
    static readonly string[] AirportSeries={"site_car"};
    static readonly string[] EntranceLotSeries={"site_car","site_shrub","site_tree"};
    // 同じ建物の通常表示と近景は、計算中の配置も共有する。参照順の更新はメインスレッドに限る。
    const int SizedPlanCacheSize = 1024;
    static readonly Dictionary<int, LinkedListNode<PlanEntry>> sizedPlans = new();
    static readonly LinkedList<PlanEntry> recentPlans = new();
    // 同じ外観の棟では、連番部品の探索結果を共有する。接写では差し替えるプレハブが異なる。
    static readonly Dictionary<(string prefix, int model, bool entrance, DrawLod lod),
        (Dictionary<string, GameObject> parts, Dictionary<string, string> paths)> lotParts = new();
    static OpenSpaceBuildingMeshBuilder() => AssetPackStore.CityChanging += ClearPlans;

    internal static void ClearPlans()
    {
        sizedPlans.Clear();
        recentPlans.Clear();
        lotParts.Clear();
    }

    internal sealed class PlanEntry
    {
        internal int Id;
        internal string Signature;
        internal Vector2[] Site;
        internal OpenSpaceLayout.Plan Plan;
        internal System.Func<OpenSpaceLayout.Plan> Calculate;
        Task<OpenSpaceLayout.Plan> task;

        // カメラが移動しても古い視野の計算を大量に積み残さない。未着手の敷地は表示中のものから選び直す。
        const int MaxWorkers = 4;
        static readonly List<Task> running = new();
        internal bool Ready => Plan != null || task is { IsCompleted: true };
        internal bool Waiting => task != null && !task.IsCompleted;
        internal void TryStart()
        {
            if (Plan != null || task != null) return;
            running.RemoveAll(t => t.IsCompleted);
            if (running.Count >= MaxWorkers) return;
            task = BackgroundWork.Run(Calculate);
            running.Add(task);
        }

        internal OpenSpaceLayout.Plan Resolve()
        {
            if (Plan != null) return Plan;
            // 同期プレビューは描画キューや別スレッドの完了を待たずに生成できる。
            try
            {
                Plan = task is { IsCompleted: true } ? task.GetAwaiter().GetResult() : Calculate();
                Calculate = null;
                return Plan;
            }
            finally { task = null; }
        }
    }

    internal enum LotPass { Paving, LargeProps, Details }

    internal sealed class DeferredLot
    {
        internal PlanEntry Entry;
        internal DrawLod Lod;
        internal LotPass Pass;
        internal System.Func<DeferredLot, BuildingMeshResult> Render;
        // 大物と小物の形状を揃えてから一度だけ当たり判定を焼く。退避中も Unity の一時メッシュは持たない。
        internal readonly List<(Vector2[] rect, float height, float y)> Hits = new();
    }
    const float SideStep=1.25f; // Maximum subdivision length for terrain-following curb sides (m).
    const float ClickTolerance=.25f; // Gap (m) allowed between the terrain and the surface to click on, made in place of the deferred ground panel.
    const float SideFooting=.05f; // Lower side bottoms below ground by this amount to hide slope gaps (m).
    public BuildingMeshResult Generate(BuildingSummary data,bool isDynamic=false)
    {
        BuildingMeshUtils.ResolveParcelContext(data,out _,out Vector3 center);
        var naming=BuildingMeshUtils.ResolveModelNaming(data);
        int modelType=MasterDataStore.Instance?.GetAgentMaster(data.variant)?.model_type??Constants.MODEL_PARKING;
        var parts=new Dictionary<string,GameObject>();
        bool beach = data.variant == OpenSpaceLayout.BeachResort;
        var paths = beach ? CollectFrom(naming.Prefix, data.visual_variant, parts, false, BeachParts, System.Array.Empty<string>())
            : CollectParts(naming.Prefix,data.visual_variant,OpenSpaceLayout.IsFacilityModel(modelType),parts,OpenSpaceLayout.OwnFolderParts(modelType));
        bool sized=beach || Sized(modelType);
        var plan=sized?SizedPlan(data,modelType,paths):BuildingRoadAccessIndex.GetOpenSpacePlan(data);
        if (beach && BuildingMeshUtils.CurrentDrawLod is DrawLod.Far or DrawLod.Hidden)
        {
            // 小物は個別に表示距離を判定する。撮影・プレビューの一括メッシュでは省く。
            if (InstancedPartRenderer.Sink == null)
            {
                parts.Remove("site_feature1");
                parts.Remove("site_tree1");
            }
            foreach (string name in new[] { "site_store", "site_hut1" })
                if (paths.TryGetValue(name, out string path) && BuildingMeshUtils.GetPartAtPath(path + "_far") is GameObject far)
                    parts[name] = far;
        }
        // Parks draw their thousands of trees and shrubs by instancing, plants their pipes and lights, open pits the machines in the pit. Parking lots and rotaries combine everything.
        return Build(plan,parts,center,true,BuildingMeshUtils.ResolveFloorMaterialFromMaster(data,naming.Prefix),sized?paths:null,naming.Prefix,owner:data);
    }
    /// <summary>Whether the plan is placed from the actual sizes of the parts (<see cref="SizedPlan"/>). Parking lots and rotaries are planned on a grid over the footprint.</summary>
    static bool Sized(int modelType)=>modelType==Constants.MODEL_PARK || modelType==Constants.MODEL_PLAZA || OpenSpaceLayout.IsFacilityModel(modelType);
    /// <summary>The site the plan covers, without placing the plan (for the distant mesh, which draws its ground).</summary>
    public static Vector2[] GroundSite(BuildingSummary data,int modelType)=>Sized(modelType)?Site(data,modelType,false):BuildingMeshUtils.GetFootprint(data);

    /// <summary>校庭とスタジアムの外構は運動公園の部品を共有する。選択には本体側の区画の押し出しを使う。</summary>
    internal static Vector2[] AppendGrounds(BuildingSummary data, int modelType, Vector3 center,
        List<CombineInstance> instances, List<Material> materials, List<Mesh> temporary)
    {
        var parts = new Dictionary<string, GameObject>();
        var paths = CollectFrom("a3008", data.visual_variant, parts, false, Parts, CampusSeries);
        var plan = SizedPlan(data, modelType, paths);
        var grounds = Build(plan, parts, center, true, paths: paths);
        if (grounds.ColliderMesh != null) temporary.Add(grounds.ColliderMesh);
        temporary.Add(grounds.Mesh);
        if (grounds.Mesh.vertexCount > 0)
            BuildingMeshUtils.AddSubMeshInstances(grounds.Mesh, Matrix4x4.identity, grounds.Materials,
                instances, materials, temporary);
        return plan.Polygon;
    }
    /// <summary>
    /// site_marking を持つモジュラー建物の外構。街の表示では敷地の当たり判定を返して配置を後回しにし、
    /// プレビューでは地面・区画線・植栽・車両や柵を本体と一緒に組み立てる。
    /// </summary>
    public static BuildingMeshResult BuildLot(BuildingSummary data,string prefix,Vector3 center,Material floorMaterial,ExteriorStairBuilder.Layout layout)
    {
        int model = BuildingMeshUtils.ResolveModelId(prefix, data.visual_variant);
        var master=MasterDataStore.Instance!=null && MasterDataStore.Instance.IsInitialized?MasterDataStore.Instance.GetAgentMaster(data.variant):null;
        int? type=master?.bd_type??data.bd_type;
        var kind=OpenSpaceLayout.EntranceKind(type,data.variant);
        if(kind==OpenSpaceLayout.EntranceSite.Shopfront && BuildingMeshUtils.FindPartSuffix(prefix,"site_sign",model)>=0
            && OpenSpaceLayout.FitsFrontParking(Site(data,Constants.MODEL_MODULAR_FLAT,true),BuildingMeshUtils.GetFootprint(data)))
            kind=OpenSpaceLayout.EntranceSite.None;
        bool entranceLot=kind!=OpenSpaceLayout.EntranceSite.None;
        var key = (prefix, model, entranceLot, BuildingMeshUtils.CurrentDrawLod);
        if (!lotParts.TryGetValue(key, out var modules))
        {
            if (BuildingMeshUtils.FindPartSuffix(prefix, "site_marking", model) >= 0)
            {
                modules.parts = new Dictionary<string, GameObject>();
                if (kind == OpenSpaceLayout.EntranceSite.Airport)
                {
                    modules.paths = CollectFrom(prefix, data.visual_variant, modules.parts, false, AirportParts, AirportSeries);
                    // 植樹ます付きの木は街路と共有し、生垣は空港の敷地部品を使う。
                    string path = PathParts.Folder(221, Constants.PATH_APPEARANCE_STANDARD) + "/tree";
                    var tree = BuildingMeshUtils.GetPartAtPath(path);
                    if (tree != null)
                    {
                        modules.parts["site_tree"] = tree;
                        modules.paths["site_tree"] = path;
                    }
                }
                else modules.paths = entranceLot
                    ? CollectFrom(prefix, data.visual_variant, modules.parts, false, EntranceLotParts, EntranceLotSeries)
                    : CollectParts(prefix, data.visual_variant, true, modules.parts);
            }
            lotParts.Add(key, modules);
        }
        var (parts, paths) = modules;
        if (parts == null) return null;
        var entry=PreparePlan(data,Constants.MODEL_MODULAR_FLAT,paths,true,layout,kind);
        // The plan may still be on its way from a worker, so the yard lights of a factory are switched on when it is read.
        OpenSpaceLayout.Plan Resolve()
        {
            var plan=entry.Resolve();
            if(WorksLights.IsWorks(data))plan.Lights??=new();
            return plan;
        }
        // 敷地の下地は、玄関へ通路を引く敷地では芝生、全体が駐車場の敷地ではアスファルト。部品の無い外観は floor の材質のまま。
        if(parts.TryGetValue(entranceLot?"site_grass":"site_asphalt",out var ground) && BuildingMeshUtils.GetModuleMaterials(ground) is {Length:>0} mats)
            floorMaterial=mats[0]??floorMaterial;
        if (BuildingExteriorRenderer.Capture is BuildingExteriorRenderer.Jobs jobs && BuildingExteriorRenderer.DeferSiteDecorations)
        {
            jobs.Lot = new DeferredLot
            {
                Entry = entry,
                Lod = BuildingMeshUtils.CurrentDrawLod,
                Render = work => BuildingColorSlots.Paint(BuildGeometry(Resolve(), parts, center, true, floorMaterial,
                    paths, prefix, null, null, work), data)
            };
            // 地面は配置に依存しない。外構が見える前から敷地を選択できるよう、本体の当たり判定に含める。
            var click = ModularBodyBuilder.GenerateTerrainConformingFloorMesh(entry.Site, center, ClickTolerance);
            if (click != null)
            {
                var vertices = click.vertices;
                for (int i = 0; i < vertices.Length; i++) vertices[i].y += 2f * ClickTolerance;
                click.vertices = vertices;
            }
            return new BuildingMeshResult(null, null, click);
        }
        return Build(Resolve(),parts,center,true,floorMaterial,paths,prefix);
    }
    /// <summary>
    /// Resolve the parts a plan uses from the selected model folder: those of plants and parking lots (facility), or of open spaces.
    /// A part missing there comes from the highest lower-numbered folder that has it, except with ownFolder
    /// (<see cref="OpenSpaceLayout.OwnFolderParts"/>). Returns their resource paths (before the render-LOD suffix).
    /// </summary>
    static Dictionary<string,string> CollectParts(string prefix,float visualVariant,bool facility,Dictionary<string,GameObject> parts,bool ownFolder=false)
        =>CollectFrom(prefix,visualVariant,parts,ownFolder,facility?OpenSpaceLayout.FacilityParts:Parts,facility?OpenSpaceLayout.FacilitySeries:Series);

    static Dictionary<string,string> CollectFrom(string prefix,float visualVariant,Dictionary<string,GameObject> parts,bool ownFolder,string[] names,string[] numbered)
    {
        var paths=new Dictionary<string,string>();
        int modelId=BuildingMeshUtils.ResolveModelId(prefix,visualVariant);
        bool Collect(string part)
        {
            int suffix=BuildingMeshUtils.FindPartSuffix(prefix,part,modelId);
            if(ownFolder && suffix!=modelId)return false;
            var prefab=suffix<0?null:BuildingMeshUtils.GetPartNoPosition(prefix,part,suffix,true);
            if(prefab==null)return false;
            if(parts!=null)parts[part]=prefab;
            paths[part]=BuildingMeshUtils.PartPath(prefix,part,suffix);
            return true;
        }
        foreach(string part in names)Collect(part);
        foreach(string series in numbered)for(int n=1;Collect(series+n);n++){}
        return paths;
    }
    /// <summary>Plan of a plant (<see cref="OpenSpaceLayout.IsFacilityModel"/>), as the detailed mesh places it. For the distant mesh.</summary>
    public static OpenSpaceLayout.Plan FacilityPlan(BuildingSummary data,int modelType)
    {
        return SizedPlan(data,modelType,CollectParts(BuildingMeshUtils.GetGlbPrefix1(data),data.visual_variant,true,null,OpenSpaceLayout.OwnFolderParts(modelType)));
    }
    /// <summary>The ground of a railway depot around its tracks (OpenSpaceLayout.RailYard), with what stands on it and the fence.</summary>
    internal static BuildingMeshResult BuildRailYard(BuildingSummary data,RailYardBuildingMeshBuilder.Site site,bool terrain)
    {
        var parts=new Dictionary<string,GameObject>();
        var plan=RailYardPlan(data,site,parts,out var paths);
        return Build(plan,parts,site.Center,terrain,BuildingMeshUtils.ResolveFloorMaterialFromMaster(data,site.Prefix,ownPartOnly:true),paths,site.Prefix,owner:data);
    }
    /// <summary>The same plan for the distant mesh. parts receives the prefabs of the plan's parts (may be null).</summary>
    internal static OpenSpaceLayout.Plan RailYardPlan(BuildingSummary data,RailYardBuildingMeshBuilder.Site site,Dictionary<string,GameObject> parts,out Dictionary<string,string> paths)
    {
        paths=CollectFrom(site.Prefix,data.visual_variant,parts,false,OpenSpaceLayout.RailYardParts,OpenSpaceLayout.RailYardSeries);
        return OpenSpaceLayout.RailYard(site.Ground,site.Layout,site.LeadOpening,data.visual_variant2,PartSizes(paths,null));
    }
    /// <summary>
    /// A facility part-built or part-demolished unit by unit (<see cref="Standing"/>), from the completed plan the detailed mesh places.
    /// unitRects receives the ground each standing unit covers (may be null).
    /// </summary>
    public static BuildingMeshResult BuildStanding(BuildingSummary data,int modelType,float share,Vector3 center,List<Vector2[]> unitRects=null)
    {
        var parts=new Dictionary<string,GameObject>();
        var plan=SizedPlan(data,modelType,CollectParts(BuildingMeshUtils.ResolveModelNaming(data).Prefix,data.visual_variant,true,parts,OpenSpaceLayout.OwnFolderParts(modelType)));
        return Build(Standing(plan,share),parts,center,true,unitRects:unitRects);
    }
    /// <summary>Units of the completed plan <see cref="BuildStanding"/> stands one by one.</summary>
    public static int UnitCount(BuildingSummary data,int modelType)
    {
        var plan=SizedPlan(data,modelType,CollectParts(BuildingMeshUtils.ResolveModelNaming(data).Prefix,data.visual_variant,true,null,OpenSpaceLayout.OwnFolderParts(modelType)));
        return plan.Props.FindAll(prop=>prop.Unit).Count;
    }
    /// <summary>
    /// What stands of a completed plan at a share (0-1) of the work: the first share of its units, in the plan's order, with its lanes.
    /// No ground and no decorations: the site draws its own dirt under them.
    /// </summary>
    public static OpenSpaceLayout.Plan Standing(OpenSpaceLayout.Plan plan,float share)
    {
        var units=plan.Props.FindAll(prop=>prop.Unit);
        var standing=new OpenSpaceLayout.Plan {Polygon=plan.Polygon,Bare=true,Waterside=plan.Waterside};
        standing.Props.AddRange(units.GetRange(0,ConstructionSiteStage.StandingCount(share,units.Count)));
        standing.Lanes.AddRange(plan.Lanes);
        return standing;
    }
    /// <summary>
    /// Site of a plan placed from part sizes: the footprint, or the parcel for model types whose plan covers it (<see cref="OpenSpaceLayout.CoversParcel"/>)
    /// and for the parking lot around a building (lot), which the footprint stands on.
    /// </summary>
    static Vector2[] Site(BuildingSummary data,int modelType,bool lot)
    {
        Vector2[] site=BuildingMeshUtils.GetFootprint(data);
        Vector2[] parcel=BuildingMeshUtils.ResolveParcelContext(data,out GeneratedModels.ParcelSummary summary,out Vector3 center);
        bool coversParcel=modelType is Constants.MODEL_MASHUP or Constants.MODEL_PREBUILT || lot || OpenSpaceLayout.CoversParcel(modelType);
        if(coversParcel)site=OpenSpaceLayout.LotFacingRoad(parcel,site);
        // 区画そのものを敷地にする計画と敷地いっぱいの形の建物は、整地した敷地では平らな地盤の上だけに置く。
        var master=MasterDataStore.Instance!=null && MasterDataStore.Instance.IsInitialized?MasterDataStore.Instance.GetAgentMaster(data.variant):null;
        Vector2[] flat=coversParcel || master?.building_shape==Constants.SHAPE_FULL?SiteGrading.Flat(data,summary,parcel,center):null;
        return flat!=null?SiteGrading.StartAlong(flat,site[0],site[1]):site;
    }
    /// <summary>
    /// Plan placed from the actual sizes of the parts in the selected model folder, so those sizes are inputs too. Its site is <see cref="Site"/>.
    /// </summary>
    static OpenSpaceLayout.Plan SizedPlan(BuildingSummary data,int modelType,Dictionary<string,string> paths)
        => PreparePlan(data, modelType, paths).Resolve();

    static PlanEntry PreparePlan(BuildingSummary data,int modelType,Dictionary<string,string> paths,bool lot=false,ExteriorStairBuilder.Layout layout=null,OpenSpaceLayout.EntranceSite kind=OpenSpaceLayout.EntranceSite.None)
    {
        var key=new System.Text.StringBuilder();
        void Add(float value)=>key.Append(value.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append(':');
        Add(modelType);Add(lot?1:0);Add(data.visual_variant2);Add(data.visual_variant3);
        bool emergency = modelType == Constants.MODEL_EMERGENCY_SERVICES;
        int appearance = emergency || data.variant == OpenSpaceLayout.BeachResort
            ? BuildingMeshUtils.ResolveModelId(BuildingMeshUtils.GetGlbPrefix1(data), data.visual_variant) : 0;
        float storey = emergency ? BuildingMeshUtils.GetFloorHeight(data) : 0;
        if (emergency) { Add(data.variant); Add(appearance); Add(data.floors ?? 1); Add(storey); }
        bool beach = data.variant == OpenSpaceLayout.BeachResort;
        Vector2[] footprint=BuildingMeshUtils.GetFootprint(data),site=beach ? footprint : Site(data,modelType,lot);
        bool campus=modelType==Constants.MODEL_MASHUP;
        bool stadium=data.variant==Constants.VARIANT_STADIUM;
        if (stadium && footprint.Length == 4 &&
            MasterDataStore.Instance?.GetAgentMaster(data.variant) is { default_width: float width, default_height: float depth })
        {
            // 直接配置のプレビューと旧セーブでは polygon が敷地を表す。本体の実寸で外構をくり抜く。
            Vector2 u = (footprint[1] - footprint[0]).normalized;
            Vector2 v = new Vector2(-u.y, u.x) * (depth * .5f);
            u *= width * .5f;
            footprint = new[] { -u-v, u-v, u+v, -u+v };
        }
        var wings = campus ? MashupBuildingMeshBuilder.CampusWings(data) : null;
        if (campus)
        {
            // 棟の追加・移動・回転で、同じ敷地・外観でも通路と校庭の位置が変わる。
            Add(data.variant);
            foreach (var wing in wings)
                foreach (Vector2 point in wing) { Add(point.x); Add(point.y); }
            key.Append('|');
        }
        bool entranceLot=kind!=OpenSpaceLayout.EntranceSite.None;
        var parcel = kind == OpenSpaceLayout.EntranceSite.Airport ? BuildingMeshUtils.ResolveParcelContext(data, out _, out _) : null;
        var frontage = parcel != null ? RunwayAccess.Frontage(data, parcel) : null;
        if (parcel != null) foreach (Vector2 p in parcel) { Add(p.x); Add(p.y); }
        if (frontage is { } edge) { Add(edge.a.x); Add(edge.a.y); Add(edge.b.x); Add(edge.b.y); }
        if(entranceLot)
        {
            key.Append("entrance:").Append((int)kind).Append(':');
            Add(layout?.Entrance?.size.x??0);
            if(layout!=null)foreach(Vector2 point in layout.Body){Add(point.x);Add(point.y);}
        }
        foreach(Vector2 point in site){Add(point.x);Add(point.y);}
        if(lot || stadium)foreach(Vector2 point in footprint){Add(point.x);Add(point.y);}
        // A waterside plan follows the shore, which moves when land is reclaimed.
        bool waterside=OpenSpaceLayout.IsWatersideModel(modelType);
        if (waterside || beach)
        {
            Add(CoastlineStore.Version);
            Add(ReclaimedLandStore.ContentVersion);
            if (data.berthLineArray != null) foreach (float value in data.berthLineArray) Add(value);
            if (data.centerPointArray is { Length: >= 2 }) { Add(data.centerPointArray[0]); Add(data.centerPointArray[1]); }
        }
        foreach(var pair in paths)key.Append(pair.Value).Append(':');
        string signature=key.ToString();
        if (sizedPlans.TryGetValue(data.agent_id, out var cached) && cached.Value.Signature == signature)
        {
            recentPlans.Remove(cached);
            recentPlans.AddFirst(cached);
            return cached.Value;
        }
        var heights=new Dictionary<string,float>();
        var sizes=PartSizes(paths,heights);
        var entry = new PlanEntry { Id = data.agent_id, Signature = signature, Site = parcel ?? site };
        if (lot)
            entry.Calculate = LotCalculation(site, footprint, layout?.Body, layout?.Entrance?.size.x ?? 0, data.visual_variant2, sizes, kind, frontage, parcel);
        else if (beach)
            entry.Plan = OpenSpaceLayout.Beach(site, appearance, data.visual_variant2, data.visual_variant3, sizes, ResolveShore(site, data, modelType));
        else entry.Plan=emergency?OpenSpaceLayout.EmergencyServices(site,data.visual_variant2,sizes,data.variant,appearance!=0,data.floors??1,storey)
            :stadium?OpenSpaceLayout.CreateStadium(site,footprint,data.visual_variant2,data.visual_variant3,sizes)
            :campus?OpenSpaceLayout.CreateCampus(site,wings,data.variant==Constants.VARIANT_ELEMENRATY_SCHOOL,data.visual_variant2,data.visual_variant3,sizes)
            :OpenSpaceLayout.Create(site,modelType,data.visual_variant2,data.visual_variant3,sizes,heights,waterside?ResolveShore(site,data,modelType):null);
        if (cached != null) recentPlans.Remove(cached);
        sizedPlans[entry.Id] = recentPlans.AddFirst(entry);
        if (recentPlans.Count > SizedPlanCacheSize)
        {
            sizedPlans.Remove(recentPlans.Last.Value.Id);
            recentPlans.RemoveLast();
        }
        return entry;
    }

    /// <summary>Horizontal sizes of parts by name. heights receives their heights above the origin (may be null).</summary>
    static Dictionary<string,Vector2> PartSizes(Dictionary<string,string> paths,Dictionary<string,float> heights)
    {
        var sizes=new Dictionary<string,Vector2>();
        foreach(var pair in paths)
        {
            var model=InstancedPartRenderer.GetModel(pair.Value);
            if(model?.render==null)continue;
            // Parts are authored with the origin at their horizontal center; measure the farthest reach from the origin so an off-center model still fits.
            Bounds b=model.layout;
            sizes[pair.Key]=new Vector2(2*Mathf.Max(-b.min.x,b.max.x),2*Mathf.Max(-b.min.z,b.max.z));
            if(heights!=null)heights[pair.Key]=b.max.y;
        }
        return sizes;
    }

    // ワーカーには座標と寸法だけを渡す。プレハブ・地形・都市キャッシュの参照はメインスレッドに閉じる。
    static System.Func<OpenSpaceLayout.Plan> LotCalculation(Vector2[] site, Vector2[] footprint, Vector2[] facade,
        float width, float seed, Dictionary<string, Vector2> sizes, OpenSpaceLayout.EntranceSite kind,
        (Vector2 a, Vector2 b)? frontage, Vector2[] parcel)
        => () =>
        {
            var plan = kind == OpenSpaceLayout.EntranceSite.None
                ? OpenSpaceLayout.CreateLot(site, footprint, seed, sizes)
                : OpenSpaceLayout.EntranceLot(site, footprint, facade, width, seed, sizes, kind, frontage, parcel);
            foreach (var surface in plan.Surfaces)
                Triangulate(surface, out surface.Points, out surface.Triangles);
            return plan;
        };
    const float ShoreReach=1f; // A coast within this of the site counts as its shore (m), so a coast that only touches the site's edge does too.
    /// <summary>
    /// The shore a waterside site lies on, from the coastline: the water's edge is the chord between the two farthest points of the
    /// coast at the site, and the site's land decides which side of it is inland. A tanker terminal takes the line ships berth along
    /// (<see cref="PortBuildingMeshBuilder.TryResolveBerth"/>) instead. Null where no coast passes the site.
    /// </summary>
    static OpenSpaceLayout.Shore ResolveShore(Vector2[] site,BuildingSummary data,int modelType)
    {
        if(!CoastlineStore.IsLoaded || !CoastlineStore.HasCoastline)return null;
        BuildingMeshUtils.ResolveParcelContext(data,out _,out Vector3 center);
        try
        {
            Geometry land=PortBuildingMeshBuilder.GetLandGeometry();
            if(land==null || land.IsEmpty)return null;
            var factory=new GeometryFactory();
            var ring=new Coordinate[site.Length+1];
            for(int i=0;i<site.Length;i++)ring[i]=new Coordinate(center.x+site[i].x,center.z+site[i].y);
            ring[site.Length]=ring[0].Copy();
            Geometry parcel=factory.CreatePolygon(ring).Buffer(0);
            Geometry shoreline = land.Boundary.Intersection(parcel.Buffer(ShoreReach));
            Coordinate[] coast=shoreline.Coordinates;
            int a=-1,b=-1;
            double farthest=1;
            for(int i=0;i<coast.Length;i++)for(int j=i+1;j<coast.Length;j++)
            {
                double distance=coast[i].Distance(coast[j]);
                if(distance>farthest){farthest=distance;a=i;b=j;}
            }
            if(a<0)return null;
            Vector2 Local(Coordinate c)=>new Vector2((float)c.X-center.x,(float)c.Y-center.z);
            var shore=new OpenSpaceLayout.Shore {A=Local(coast[a]),B=Local(coast[b])};
            if (data.variant == OpenSpaceLayout.BeachResort)
            {
                var lines = new List<Vector2[]>();
                for (int i = 0; i < shoreline.NumGeometries; i++)
                    if (shoreline.GetGeometryN(i) is LineString line && line.NumPoints >= 2)
                        lines.Add(System.Array.ConvertAll(line.Coordinates, Local));
                shore.Waterlines = lines.ToArray();
            }
            Geometry ground=parcel.Intersection(land);
            var outlines=new List<Vector2[]>();
            for(int i=0;i<ground.NumGeometries;i++)
            {
                if(!(ground.GetGeometryN(i) is Polygon piece) || piece.IsEmpty)continue;
                Coordinate[] outer=piece.ExteriorRing.Coordinates;
                var outline=new Vector2[outer.Length-1];
                for(int k=0;k<outline.Length;k++)outline[k]=Local(outer[k]);
                outlines.Add(outline);
            }
            shore.Land=outlines.ToArray();
            if(modelType==Constants.MODEL_TANKER_TERMINAL && PortBuildingMeshBuilder.TryResolveBerth(data,out PortLayout.Waterline berth))
            {
                var origin=new Vector2(center.x,center.z);
                Vector2 run=berth.Q-berth.P;
                bool seaOnLeft=run.x*berth.Normal.y-run.y*berth.Normal.x>0;
                shore.A=(seaOnLeft?berth.P:berth.Q)-origin;
                shore.B=(seaOnLeft?berth.Q:berth.P)-origin;
                return shore;
            }
            // The water is on the left of A→B: the site's land (or, on a site wholly in the water, the side away from the site) is on the right.
            Vector2 inland=Local((ground.IsEmpty?parcel:ground).Centroid.Coordinate)-(shore.A+shore.B)*.5f,along=shore.B-shore.A;
            bool onLeft=along.x*inland.y-along.y*inland.x>0;
            if(onLeft==!ground.IsEmpty){var swap=shore.A;shore.A=shore.B;shore.B=swap;}
            return shore;
        }
        catch(System.Exception){return null;}
    }
    /// <summary>
    /// Validation/exhibits use the same placement and actual FBXs as gameplay. flat is only for terrain-free exhibits.
    /// With paths (part resource paths), shown buildings (<see cref="InstancedPartRenderer.Sink"/> set) hand decorations to instancing instead of combining them;
    /// a plant's units are always combined. fencePrefix is the model prefix whose fence parts enclose a plan with a gate.
    /// While a shown building is generated (<see cref="BuildingExteriorRenderer.Capture"/> set), the ground (the panel and the surfaces
    /// flush with it) becomes deferred low-priority work like other buildings' ground panels, and only a coarse surface to click on is made now.
    /// A bare plan (<see cref="OpenSpaceLayout.Plan.Bare"/>) gets that surface to click on and no ground.
    /// unitRects receives the ground each placed unit covers (may be null).
    /// </summary>
    public static BuildingMeshResult Build(OpenSpaceLayout.Plan plan,Dictionary<string,GameObject> parts,Vector3 center,bool terrain,Material floorOverride=null,
        Dictionary<string,string> paths=null,string fencePrefix=null,List<Vector2[]> unitRects=null,BuildingSummary owner=null)
        => BuildGeometry(plan,parts,center,terrain,floorOverride,paths,fencePrefix,unitRects,owner,null);

    static BuildingMeshResult BuildGeometry(OpenSpaceLayout.Plan plan, Dictionary<string,GameObject> parts, Vector3 center, bool terrain,
        Material floorOverride, Dictionary<string,string> paths, string fencePrefix, List<Vector2[]> unitRects, BuildingSummary owner, DeferredLot lot)
    {
        bool propsOnly = lot != null && lot.Pass != LotPass.Paving;
        var instances=new List<CombineInstance>();var materials=new List<Material>();var owned=new List<Mesh>();
        var colliders=new List<CombineInstance>();
        var loaded=new Dictionary<string,Mesh>();var loadedMaterials=new Dictionary<string,Material[]>();
        bool closed=owner!=null && ClosedBuildingLook.IsClosed(owner);
        Material Resolve(string key)
        {
            if(closed && key=="site_crop")return AssetPackStore.LoadNamedMaterial(ClosedBuildingLook.FieldMaterial);
            if(parts.TryGetValue(key,out var prefab))
            {
                var mats=BuildingMeshUtils.GetModuleMaterials(prefab);
                // A depot's bed is the same ballast as the tracks laid on it, which have the shared path material.
                if(mats!=null && mats.Length>0)return key=="site_ballast"?RoadPath.GetOrCreateRoadMaterial(mats[0]):mats[0];
            }
            return floorOverride;
        }
        Mesh LoadPart(string key, GameObject prefab)
        {
            if (loaded.TryGetValue(key, out var mesh)) return mesh;
            mesh = BuildingMeshUtils.CombineModuleMeshes(prefab, out var mats);
            if (mesh == null) return null;
            owned.Add(mesh);
            loaded[key] = mesh;
            loadedMaterials[key] = mats;
            return mesh;
        }
        // 本棟の花壇は区画ごとに寸法が変わる。敷地部品の葉のUV・陰影を保ち、実寸に近い株数で埋める。
        void PlantBed(Vector3 centerPoint, Vector2 axis, Vector3 size)
        {
            const string key = "site_shrub1";
            if (!parts.TryGetValue(key, out var shrub) || size.x <= 0 || size.z <= 0) return;
            var mesh = LoadPart(key, shrub);
            if (mesh == null) return;
            var bounds = mesh.bounds;
            var unit = bounds.size;
            if (unit.x <= 0 || unit.y <= 0 || unit.z <= 0) return;
            int nx = Mathf.Max(1, Mathf.RoundToInt(size.x / unit.x));
            int nz = Mathf.Max(1, Mathf.RoundToInt(size.z / unit.z));
            var rotation = Quaternion.LookRotation(new Vector3(-axis.y, 0, axis.x));
            var step = new Vector3(size.x/nx, size.y, size.z/nz);
            var scale = new Vector3(step.x/unit.x, step.y/unit.y, step.z/unit.z);
            for (int x = 0; x < nx; x++)
            for (int z = 0; z < nz; z++)
            {
                var offset = new Vector3((x+.5f)*step.x-size.x*.5f, size.y*.5f, (z+.5f)*step.z-size.z*.5f);
                var matrix = Matrix4x4.TRS(centerPoint + rotation * offset, rotation, scale);
                Append(mesh, loadedMaterials[key], matrix * Matrix4x4.Translate(-bounds.center));
            }
        }
        void Append(Mesh mesh,Material[] mats,Matrix4x4 transform)
        {
            if(mesh==null || mats==null || mats.Length==0)return;
            for(int s=0;s<mesh.subMeshCount;s++)
            {
                instances.Add(new CombineInstance {mesh=mesh,subMeshIndex=s,transform=transform});
                materials.Add(mats[Mathf.Min(s,mats.Length-1)]);
            }
        }
        try
        {
            if(plan.Polygon==null || plan.Polygon.Length<3)return null;
            // Like other buildings' ground panels: coincident with the terrain at close-up, within GROUND_PANEL_TOLERANCE elsewhere.
            // Decided here because deferred jobs run with the Normal LOD set.
            float tolerance=BuildingMeshUtils.CurrentDrawLod==DrawLod.Close?ModularBodyBuilder.GROUND_PANEL_EXACT:ModularBodyBuilder.GROUND_PANEL_TOLERANCE;
            Material floorMaterial=floorOverride??Resolve("floor")??BuildingMeshBuilder.GetCommonConcreteMaterial();
            bool sportsPark = plan.IsPark && parts.ContainsKey("site_floodlight");
            bool detailed = BuildingMeshUtils.CurrentDrawLod == DrawLod.Close && (plan.IsPark || parts.ContainsKey("site_foam"));
            if (detailed && plan.IsPark && floorMaterial?.name == "BD_GRASS")
                floorMaterial = BuildingManager.GardenMaterial(floorMaterial,"floor");
            void Edge(Mesh mesh, OpenSpaceLayout.Surface layer, Material mat)
            {
                if (!detailed || mat == null || !mat.HasProperty("_GardenPattern")) return;
                // 結合時に欠けた第2UVが第1UVで埋まるため、縁のない面も明示的にゼロを渡す。
                var uv = new Vector2[mesh.vertexCount];
                if (layer?.Coverage != null)
                {
                    var vertices = mesh.vertices;
                    for (int i=0;i<vertices.Length;i++)
                        uv[i].x = 1-layer.Coverage(new Vector2(vertices[i].x,vertices[i].z));
                }
                mesh.uv2 = uv;
            }
            var flush=new List<(OpenSpaceLayout.Surface surface,Material material)>();
            if (!propsOnly) foreach(var surface in plan.Surfaces)
            {
                if(surface.Side!=null)continue;
                Material mat=Resolve(surface.Material);
                if (surface.FarmGround) mat = BuildingManager.FarmGroundMaterial(mat, surface.FarmYard);
                if (detailed && mat != null)
                {
                    // 園路の縁石の代わりに材質内で縁を表す。プールの縁と競技面は元の形を保つ。
                    if (plan.IsPark && surface.Material == "site_curb") continue;
                    if (surface.Material is "site_paving" or "site_gravel" or "site_grass" or "site_sand")
                    {
                        mat = BuildingManager.GardenMaterial(mat,surface.Material);
                        foreach (var layer in OpenSpaceLayout.SoftEdges(surface)) flush.Add((layer,mat));
                        continue;
                    }
                    if (surface.Material == "floor") mat = BuildingManager.GardenMaterial(mat,"floor");
                }
                if(mat!=null)flush.Add((surface,mat));
            }
            // The ground: the panel, and the surfaces flush with it laid on the panel's own triangles. Returns the panel.
            // As deferred work it is drawn apart from the building's mesh, which skips that mesh's material swap, so it takes the swapped materials itself.
            Mesh Ground(List<CombineInstance> meshes,List<Material> mats,List<Mesh> temporary,bool apart)
            {
                void Add(Mesh mesh,Material mat)
                {
                    // 外野やトラックの内側には下地の芝が見える。地形に沿わせた後の面にだけ明るさを持たせる。
                    if (sportsPark && owner != null) BuildingWindowLights.LightSportsGround(mesh, owner);
                    if(apart)mat=BuildingManager.GetSharedDepthOffsetMaterials(new[]{mat})[0];
                    temporary.Add(mesh);
                    for(int s=0;s<mesh.subMeshCount;s++){meshes.Add(new CombineInstance {mesh=mesh,subMeshIndex=s,transform=Matrix4x4.identity});mats.Add(mat);}
                }
                Mesh floor=terrain?ModularBodyBuilder.GenerateTerrainConformingFloorMesh(plan.Polygon,center,tolerance):BuildingMeshBuilder.GenerateHorizontalPolygonMesh(plan.Polygon,0f);
                if(floor==null)return null;
                Edge(floor,null,floorMaterial);
                Add(floor,floorMaterial);
                PanelIndex panel=terrain?new PanelIndex(floor):null;
                foreach(var (surface,mat) in flush)
                {
                    Triangulate(surface,out var points,out var triangles);
                    Mesh mesh=panel!=null?panel.Drape(points,triangles,surface.Lift):TriangleSurfaceMesh(points,triangles,center,terrain,surface.Lift);
                    if(mesh!=null){ Edge(mesh,surface,mat); Add(mesh,mat); }
                }
                return floor;
            }
            Mesh click;
            float clickLift=0f;
            if (propsOnly) click = null;
            else if(terrain && (plan.Bare || BuildingExteriorRenderer.Capture!=null))
            {
                if(!plan.Bare)BuildingExteriorRenderer.CaptureGround((meshes,mats,temporary)=>Ground(meshes,mats,temporary,true));
                click=lot!=null?null:ModularBodyBuilder.GenerateTerrainConformingFloorMesh(plan.Polygon,center,ClickTolerance);
                if(click!=null)owned.Add(click);
                // Raised by the most the coarse surface can dip (twice the tolerance, at its fans), so no part of it lies under the terrain.
                clickLift=2f*ClickTolerance;
            }
            else if(plan.Bare){click=BuildingMeshBuilder.GenerateHorizontalPolygonMesh(plan.Polygon,0f);if(click!=null)owned.Add(click);}
            else click=Ground(instances,materials,owned,false);
            if(click!=null)colliders.Add(new CombineInstance {mesh=click,transform=Matrix4x4.Translate(new Vector3(0,clickLift,0))});
            // A surface that follows the terrain itself, in as few triangles as the terrain allows where it has no holes.
            Mesh Follow(OpenSpaceLayout.Surface surface)
            {
                Mesh mesh=terrain && surface.Holes==null?BuildingMeshBuilder.GenerateAdaptiveTerrainSurfaceMesh(
                    Oriented(surface.Polygon,true),center,ModularBodyBuilder.GROUND_OFFSET+surface.Lift,tolerance,1f):null;
                if(mesh==null)
                {
                    Triangulate(surface,out var points,out var triangles);
                    mesh=TriangleSurfaceMesh(points,triangles,center,terrain,surface.Lift);
                }
                RowUvs(mesh,surface);
                return mesh;
            }
            // 農地や砂浜は敷地全体の下地がないため、それぞれの面を直接地形に沿わせる。
            if(plan.Bare)foreach(var (surface,mat) in flush)
            {
                Mesh mesh=Follow(surface);
                if(mesh==null)continue;
                Edge(mesh,surface,mat);
                owned.Add(mesh);Append(mesh,new[]{mat},Matrix4x4.identity);
                if(surface.CropHeight>0 && !closed && BuildingExteriorRenderer.Capture is BuildingExteriorRenderer.Jobs jobs)
                    jobs.Crops=(plan,mat);
            }
            // A raised surface meets its sides, which read the terrain, so it is cut by the terrain grid instead of lying on the panel.
            if (!propsOnly) foreach(var surface in plan.Surfaces)
            {
                if(surface.Side==null)continue;
                Material mat=Resolve(surface.Material);if(mat==null)continue;
                Triangulate(surface,out var points,out var triangles);
                Mesh mesh=TriangleSurfaceMesh(points,triangles,center,terrain,surface.Lift);
                if(mesh==null)continue;
                owned.Add(mesh);Append(mesh,new[]{mat},Matrix4x4.identity);
                Mesh side=SideMesh(surface,center,terrain);
                if(side==null)continue;
                owned.Add(side);Append(side,new[]{Resolve(surface.Side)??mat},Matrix4x4.identity);
            }
            var sink=paths!=null?InstancedPartRenderer.Sink:null;
            // Height a prop or a span's end stands at, relative to the building: the terrain, or for a waterside plan the water's surface over water.
            float HeightAt(Vector2 at)
            {
                if(!terrain)return 0f;
                var world=new Vector3(center.x+at.x,1000,center.z+at.y);
                return (plan.Waterside?Utils.GetPathSurfaceHeight(world):Utils.GetGroundHeight(world))-center.y;
            }
            // 外構を分割生成する場合も、地面に沿う光点と柵は舗装の段階で一度だけ登録する。
            if (!propsOnly && sink != null && plan.Lights != null)
                foreach (var (kind, at, height) in plan.Lights)
                {
                    var foot = new Vector3(at.x, HeightAt(at), at.y);
                    var pose = kind == RoadLightBatch.Kind.SiteLamp
                        ? RoadLightBatch.LampPose(kind, foot, height)
                        : Matrix4x4.Translate(foot + Vector3.up * height);
                    sink.Add(new InstancedPartRenderer.Instance { lamp = kind, local = pose });
                }
            var raised=new List<OpenSpaceLayout.Surface>();
            foreach(var surface in plan.Surfaces)if(surface.Side!=null)raised.Add(surface);
            var props=plan.Props;
            if(plan.Pit!=null){props=new List<OpenSpaceLayout.Prop>(plan.Props);AddPitCrews(plan,center,terrain,parts,props);}
            void AppendHit(Vector2[] rect, float height, float y)
            {
                var collider = BuildingMeshBuilder.GenerateColliderMesh(rect, height);
                if (collider == null) return;
                owned.Add(collider);
                colliders.Add(new CombineInstance { mesh = collider, transform = Matrix4x4.Translate(Vector3.up * y) });
            }
            if (lot?.Pass != LotPass.Paving) foreach(var prop in props)
            {
                if(closed && prop.Part.StartsWith("site_animal",System.StringComparison.Ordinal))continue;
                if(!parts.TryGetValue(prop.Part,out var prefab))continue;
                if (prop is OpenSpaceLayout.EmergencyBody body)
                {
                    float elevation = terrain ? Utils.GetGroundHeight(new Vector3(center.x + body.Position.x, 1000, center.z + body.Position.y)) - center.y : 0;
                    var geometry = new BuildingMeshParts();
                    EmergencyBuildingMesh.Append(body, prefab, BuildingMeshUtils.CurrentDrawLod, elevation + .02f, geometry, PlantBed);
                    Mesh shell = geometry.ToMesh();
                    owned.Add(shell);
                    Append(shell, geometry.materials.ToArray(), Matrix4x4.identity);
                    unitRects?.Add(body.GroundFloor);
                    void Hit(Vector2[] ring, float bottom, float height)
                    {
                        var hit = BuildingMeshBuilder.GenerateColliderMesh(ring, height);
                        if (hit == null) return;
                        owned.Add(hit);
                        colliders.Add(new CombineInstance { mesh = hit, transform = Matrix4x4.Translate(Vector3.up * (elevation + bottom)) });
                    }
                    Hit(body.GroundFloor, 0, body.FloorHeight);
                    if (body.Floors > 1) Hit(body.Upper, body.FloorHeight, (body.Floors - 1) * body.FloorHeight);
                    continue;
                }
                Bounds b;Mesh mesh=null;string path=null;
                if(sink!=null && !prop.Unit && paths.TryGetValue(prop.Part,out path))
                {
                    var model=InstancedPartRenderer.GetModel(path);
                    if(model?.render==null)continue;
                    b=model.layout;
                }
                else
                {
                    mesh = LoadPart(prop.Part, prefab);
                    if (mesh == null) continue;
                    b=mesh.bounds;
                }
                // 生成順は実寸で固定する。途中でズームしても重複・欠落せず、表示の要否だけを画面寸法で選び直せる。
                float size = propsOnly ? InstancedPartRenderer.LongestSide(b, prop.Scale) : 0f;
                if (propsOnly && (size >= 2f) != (lot.Pass == LotPass.LargeProps)) continue;
                // Props are authored at actual size with origin at horizontal contact-plane center and front toward local +Z (Blender −Y).
                Quaternion rotation=Quaternion.LookRotation(new Vector3(prop.Forward.x,0,prop.Forward.y));
                if(prop.Lean && terrain)rotation=LeanOn(HeightAt,prop.Position,prop.Forward,Vector2.Scale(new Vector2(b.extents.x,b.extents.z),new Vector2(prop.Scale.x,prop.Scale.z)))*rotation;
                var rect=new Vector2[4];
                for(int i=0;i<4;i++)
                {
                    var local=Vector3.Scale(new Vector3(i==0||i==3?b.min.x:b.max.x,0,i<2?b.min.z:b.max.z),prop.Scale);
                    var transformed=rotation*local;
                    rect[i]=prop.Position+new Vector2(transformed.x,transformed.z);
                }
                // Recheck actual FBX occupancy to prevent boundary protrusion when models are replaced.
                if(!prop.Fitted && !OpenSpaceLayout.ContainsPolygon(plan.Polygon,rect))continue;
                if(prop.Unit)unitRects?.Add(rect);
                Vector2 foot=prop.Ground??prop.Position;
                float y=HeightAt(foot);
                var position=new Vector3(prop.Position.x,y+.02f+PropLift(raised,prop.Position)+prop.Lift,prop.Position.y);
                var matrix=Matrix4x4.TRS(position,rotation,prop.Scale);
                if (mesh == null)
                {
                    var lamp = plan.IsPark || plan.Lights != null ? prop.Part switch
                    {
                        "site_light" => plan.IsPark ? RoadLightBatch.Kind.Park : RoadLightBatch.Kind.SiteLamp,
                        "site_floodlight" => RoadLightBatch.Kind.Floodlight,
                        _ => RoadLightBatch.Kind.None,
                    } : RoadLightBatch.Kind.None;
                    sink.Add(new InstancedPartRenderer.Instance
                    {
                        path = path, local = matrix, use = prop.Use, lamp = lamp,
                        lotSize = size,
                        shadows = prop.Part.StartsWith("site_tree", System.StringComparison.Ordinal),
                        parkedCar = prop.Part.StartsWith("site_car", System.StringComparison.Ordinal)
                    });
                }
                else
                {
                    Append(mesh,loadedMaterials[prop.Part],matrix);
                    if(prop.Unit)BuildingMotionParts.Collect(prefab,prefab.transform,matrix,rotation);
                }
                // A car that comes and goes is not part of what a click on the building hits.
                if(prop.Use>0f || prop.NoCollider)continue;
                float height = Mathf.Max(.1f, b.max.y * prop.Scale.y);
                if (propsOnly) lot.Hits.Add((rect, height, y + prop.Lift));
                else AppendHit(rect, height, y + prop.Lift);
            }
            if (lot?.Pass == LotPass.Details)
                foreach (var hit in lot.Hits) AppendHit(hit.rect, hit.height, hit.y);
            // Spans: pieces and legs go the way props do, combined for units and instanced for the rest. They take no collider; a click passes to the ground under them.
            float GroundAt(Vector2 at)=>HeightAt(at)+.02f;
            var pieces=new List<Matrix4x4>();var legs=new List<Matrix4x4>();
            if (!propsOnly) foreach(var span in plan.Spans)
            {
                // Returns the part's extent, or null when the model folder lacks it.
                Bounds? Extent(string part,out Mesh mesh,out string path)
                {
                    mesh=null;path=null;
                    if(part==null || !parts.TryGetValue(part,out var prefab))return null;
                    if(sink!=null && !span.Unit && paths.TryGetValue(part,out path))return InstancedPartRenderer.GetModel(path)?.render!=null?InstancedPartRenderer.GetModel(path).layout:(Bounds?)null;
                    mesh = LoadPart(part, prefab);
                    return mesh != null ? mesh.bounds : (Bounds?)null;
                }
                void Place(string part,Mesh mesh,string path,List<Matrix4x4> transforms)
                {
                    foreach(var matrix in transforms)
                    {
                        if(mesh==null)sink.Add(new InstancedPartRenderer.Instance {path=path,local=matrix});
                        else Append(mesh,loadedMaterials[part],matrix);
                    }
                }
                Bounds? body=Extent(span.Part,out Mesh bodyMesh,out string bodyPath);
                if(body==null)continue;
                Bounds? leg=Extent(span.Leg,out Mesh legMesh,out string legPath);
                pieces.Clear();legs.Clear();
                SpanTransforms(span,2*Mathf.Max(-body.Value.min.x,body.Value.max.x),leg?.max.y??0f,GroundAt,pieces,legs);
                Place(span.Part,bodyMesh,bodyPath,pieces);
                if(leg!=null)Place(span.Leg,legMesh,legPath,legs);
            }
            // Lanes follow the terrain like fences, deferred with the other site decorations while a shown building is generated.
            if(plan.Lanes.Count>0 && parts.TryGetValue("lane",out var lane))
            {
                void Lanes(List<CombineInstance> meshes,List<Material> mats,List<Mesh> temporary)
                {
                    foreach(var (a,b) in plan.Lanes)ModularBodyBuilder.AddPartRun(a,b,lane,center,terrain,meshes,mats,temporary);
                }
                if(BuildingExteriorRenderer.Capture!=null && BuildingExteriorRenderer.DeferSiteDecorations)BuildingExteriorRenderer.Capture.Add(Lanes);
                else Lanes(instances,materials,owned);
            }
            // The fence follows the site edge and opens at the gate, as the shared site decorations place it for other buildings.
            if(!propsOnly && fencePrefix!=null && (plan.Gate.HasValue || plan.TrackGate.HasValue))
                ModularBodyBuilder.GenerateSiteDecorations(fencePrefix,0,plan.Fence??plan.Polygon,null,null,null,center,terrain,instances,materials,owned,
                    plan.Gate,OpenSpaceLayout.FacilityGateWidth*.5f,secondOpening:plan.TrackGate);
            Mesh collision=null;
            if(colliders.Count>0)
            {
                collision=new Mesh {name="OpenSpaceCollider",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
                collision.CombineMeshes(colliders.ToArray(),true,true);collision.RecalculateBounds();
            }
            if (propsOnly && instances.Count == 0) return new BuildingMeshResult(null, null, collision);
            var result=new Mesh {name="OpenSpace",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            if(instances.Count>0)result.CombineMeshes(instances.ToArray(),false,true);
            result.RecalculateBounds();
            return BuildingMeshBuilder.MergeSubMeshes(new BuildingMeshResult(result,materials.ToArray(),collision));
        }
        finally {foreach(var mesh in owned)Object.Destroy(mesh);}
    }
    // 縁の草と土の境目を全距離で同じ幅にする。遠景では頂点の間隔が広いため、距離を途中で打ち切らない。
    internal static Vector2 FarmEdge(OpenSpaceLayout.Surface surface, Vector2 point)
    {
        float distance = float.MaxValue;
        void Measure(Vector2[] ring)
        {
            for (int a = 0, b = ring.Length - 1; a < ring.Length; b = a++)
                distance = Mathf.Min(distance, PolylineUtils.DistanceToSegmentSq(point, ring[a], ring[b]));
        }
        Measure(surface.Polygon);
        if (surface.Holes != null) foreach (var hole in surface.Holes) Measure(hole);
        return new Vector2(Mathf.Sqrt(distance), 0);
    }

    /// <summary>作付けは畝を基準にし、作業場は敷地の座標を保つ。縁までの距離はどちらも第2UVに持つ。</summary>
    public static void RowUvs(Mesh mesh,OpenSpaceLayout.Surface surface)
    {
        if(mesh==null || !surface.FarmGround)return;
        Vector2 along=surface.Rows??Vector2.up,across=new Vector2(along.y,-along.x);
        var uv=mesh.uv;
        var edge=new Vector2[uv.Length];
        for(int i=0;i<uv.Length;i++)
        {
            edge[i]=FarmEdge(surface,uv[i]);
            Vector2 offset=uv[i]-surface.RowOrigin;
            uv[i]=new Vector2(Vector2.Dot(offset,across),Vector2.Dot(offset,along));
        }
        mesh.uv=uv;
        mesh.uv2=edge;
    }
    /// <summary>
    /// Transforms, relative to the building, of a span's pieces and of the legs under its joints (see <see cref="OpenSpaceLayout.Span"/>).
    /// length is the part's authored length along X and legHeight the leg's authored height (0 stands no legs); ground reads the
    /// ground height at a point of the plan. A whole number of pieces fills the span, each stretched along X to its share and sheared
    /// to the rise between its two joints. A leg is stretched in height from the ground under its joint to the span's line.
    /// </summary>
    public static void SpanTransforms(OpenSpaceLayout.Span span,float length,float legHeight,System.Func<Vector2,float> ground,List<Matrix4x4> pieces,List<Matrix4x4> legs)
    {
        Vector2 along=span.B-span.A;
        float run=along.magnitude;
        if(run<.01f || length<.01f)return;
        along/=run;
        int count=Mathf.Max(1,Mathf.RoundToInt(run/length));
        float piece=run/count;
        // The model's +X runs from A to B.
        Quaternion rotation=Quaternion.LookRotation(new Vector3(-along.y,0,along.x));
        float startY=ground(span.GroundA??span.A)+span.LiftA,endY=ground(span.GroundB??span.B)+span.LiftB;
        float Joint(int i)=>span.Follow?ground(span.A+along*(piece*i))+span.LiftA:Mathf.Lerp(startY,endY,i/(float)count);
        for(int i=0;i<count;i++)
        {
            float y0=Joint(i),y1=Joint(i+1);
            Vector2 at=span.A+along*(piece*(i+.5f));
            Matrix4x4 shear=Matrix4x4.identity;
            shear.m10=(y1-y0)/piece;
            pieces.Add(Matrix4x4.TRS(new Vector3(at.x,(y0+y1)*.5f,at.y),rotation,Vector3.one)*shear*Matrix4x4.Scale(new Vector3(piece/length,1f,1f)));
            if(i==0 || legHeight<=0f || span.Follow)continue;
            Vector2 joint=span.A+along*(piece*i);
            float foot=ground(joint);
            if(y0-foot>.5f)legs.Add(Matrix4x4.TRS(new Vector3(joint.x,foot,joint.y),rotation,new Vector3(1f,(y0-foot)/legHeight,1f)));
        }
    }
    /// <summary>
    /// The ground panel's triangles, bucketed in plan for laying flat surfaces on them (<see cref="Drape"/>). A surface cut by the
    /// panel's own triangles stays parallel to the panel whatever tolerance the panel follows the terrain with, and its cost follows
    /// the panel's triangle count rather than the terrain grid.
    /// </summary>
    sealed class PanelIndex
    {
        readonly Vector3[] vertices,normals;
        readonly int[] triangles;
        readonly List<int>[] buckets;
        readonly int[] seen;
        readonly Vector2 origin;
        readonly float cell;
        readonly int width,height;
        int stamp;
        public PanelIndex(Mesh floor)
        {
            vertices=floor.vertices;normals=floor.normals;triangles=floor.triangles;
            if(normals.Length!=vertices.Length){normals=new Vector3[vertices.Length];for(int i=0;i<normals.Length;i++)normals[i]=Vector3.up;}
            Bounds b=floor.bounds;
            int count=triangles.Length/3;
            // About two triangles per bucket on an even panel.
            cell=Mathf.Clamp(Mathf.Sqrt(2f*b.size.x*b.size.z/Mathf.Max(1,count)),2f,64f);
            origin=new Vector2(b.min.x,b.min.z);
            width=Mathf.Max(1,Mathf.CeilToInt(b.size.x/cell));height=Mathf.Max(1,Mathf.CeilToInt(b.size.z/cell));
            buckets=new List<int>[width*height];
            seen=new int[count];
            for(int t=0;t<count;t++)
            {
                Vector3 p0=vertices[triangles[3*t]],p1=vertices[triangles[3*t+1]],p2=vertices[triangles[3*t+2]];
                Range(Mathf.Min(p0.x,p1.x,p2.x),Mathf.Min(p0.z,p1.z,p2.z),Mathf.Max(p0.x,p1.x,p2.x),Mathf.Max(p0.z,p1.z,p2.z),out int x0,out int z0,out int x1,out int z1);
                for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)(buckets[z*width+x]??=new List<int>()).Add(t);
            }
        }
        void Range(float minX,float minZ,float maxX,float maxZ,out int x0,out int z0,out int x1,out int z1)
        {
            x0=Mathf.Clamp(Mathf.FloorToInt((minX-origin.x)/cell),0,width-1);x1=Mathf.Clamp(Mathf.FloorToInt((maxX-origin.x)/cell),0,width-1);
            z0=Mathf.Clamp(Mathf.FloorToInt((minZ-origin.y)/cell),0,height-1);z1=Mathf.Clamp(Mathf.FloorToInt((maxZ-origin.y)/cell),0,height-1);
        }
        static float Cross(Vector2 a,Vector2 b,Vector2 c)=>(b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);
        /// <summary>Keep the part of a convex polygon to the left of a→b.</summary>
        static void Clip(List<Vector2> polygon,List<Vector2> scratch,Vector2 a,Vector2 b)
        {
            scratch.Clear();
            for(int i=0;i<polygon.Count;i++)
            {
                Vector2 p=polygon[i],q=polygon[(i+1)%polygon.Count];
                float dp=Cross(a,b,p),dq=Cross(a,b,q);
                if(dp>=0)scratch.Add(p);
                if((dp>0 && dq<0)||(dp<0 && dq>0))scratch.Add(p+(q-p)*(dp/(dp-dq)));
            }
            polygon.Clear();polygon.AddRange(scratch);
        }
        /// <summary>
        /// The surface (triangles counterclockwise in plan) cut by the panel's triangles and lifted by lift above them.
        /// UVs are local XZ (1m = 1), normals the panel's. Null where the surface misses the panel.
        /// </summary>
        public Mesh Drape(List<Vector2> points,List<int> source,float lift)
        {
            var outVertices=new List<Vector3>();var outNormals=new List<Vector3>();var outUv=new List<Vector2>();var indices=new List<int>();
            var polygon=new List<Vector2>(8);var scratch=new List<Vector2>(8);
            for(int k=0;k+2<source.Count;k+=3)
            {
                Vector2 a=points[source[k]],b=points[source[k+1]],c=points[source[k+2]];
                if(Cross(a,b,c)<0){var swap=b;b=c;c=swap;}
                Range(Mathf.Min(a.x,b.x,c.x),Mathf.Min(a.y,b.y,c.y),Mathf.Max(a.x,b.x,c.x),Mathf.Max(a.y,b.y,c.y),out int x0,out int z0,out int x1,out int z1);
                stamp++;
                for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)
                {
                    var bucket=buckets[z*width+x];if(bucket==null)continue;
                    foreach(int t in bucket)
                    {
                        if(seen[t]==stamp)continue;
                        seen[t]=stamp;
                        int i0=triangles[3*t],i1=triangles[3*t+1],i2=triangles[3*t+2];
                        Vector3 v0=vertices[i0],v1=vertices[i1],v2=vertices[i2];
                        Vector2 p0=new Vector2(v0.x,v0.z),p1=new Vector2(v1.x,v1.z),p2=new Vector2(v2.x,v2.z);
                        float area=Cross(p0,p1,p2);
                        if(Mathf.Abs(area)<1e-9f)continue;
                        polygon.Clear();polygon.Add(p0);
                        if(area>0){polygon.Add(p1);polygon.Add(p2);}else{polygon.Add(p2);polygon.Add(p1);}
                        Clip(polygon,scratch,a,b);Clip(polygon,scratch,b,c);Clip(polygon,scratch,c,a);
                        if(polygon.Count<3)continue;
                        int first=outVertices.Count;
                        foreach(Vector2 q in polygon)
                        {
                            float w0=Cross(q,p1,p2)/area,w1=Cross(p0,q,p2)/area,w2=1f-w0-w1;
                            outVertices.Add(new Vector3(q.x,w0*v0.y+w1*v1.y+w2*v2.y+lift,q.y));
                            outNormals.Add((w0*normals[i0]+w1*normals[i1]+w2*normals[i2]).normalized);
                            outUv.Add(q);
                        }
                        for(int i=1;i+1<polygon.Count;i++){indices.Add(first);indices.Add(first+i+1);indices.Add(first+i);}
                    }
                }
            }
            if(indices.Count==0)return null;
            var mesh=new Mesh {indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.SetVertices(outVertices);mesh.SetNormals(outNormals);mesh.SetUVs(0,outUv);mesh.SetTriangles(indices,0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
    const int PitSamples=12;        // Ground samples per side of the excavation's bounding rectangle when looking for its working level.
    const float PitCrewArea=10000f; // Excavation area per excavator and haul truck (m²).
    const float PitLevelStep=1f;    // Ground heights within this count as the same level (m).
    const float PitTruckReach=8f;   // From an excavator to the truck it loads (m).
    const float PitCrewSpacing=60f; // Least distance between crews (m), so the crews of a large excavation spread over the level being cut.
    /// <summary>
    /// Excavators and haul trucks at work in an excavation: one crew per PitCrewArea on the level being cut, each with the heap
    /// it is loading from behind the excavator; a drill rig stands by the first crew. The level being cut is the lowest ground of
    /// an open pit, where the crews gather toward the middle, and the floor of a quarry (the ground at Plan.PitFloor), where they
    /// work at the far end from the forecourt, under the face. The crews are placed from the current terrain rather than by the
    /// plan, so they follow the excavation as it advances. A coarse sample is enough: the level being cut is flat and wide.
    /// </summary>
    static void AddPitCrews(OpenSpaceLayout.Plan plan,Vector3 center,bool terrain,Dictionary<string,GameObject> parts,List<OpenSpaceLayout.Prop> props)
    {
        if(!parts.ContainsKey("site_excavator") && !parts.ContainsKey("site_truck"))return;
        Vector2[] pit=plan.Pit;
        float Ground(Vector2 p)=>terrain?Utils.GetGroundHeight(new Vector3(center.x+p.x,1000,center.z+p.y)):0f;
        Vector2 min=pit[0],max=pit[0],middle=Vector2.zero;
        foreach(var p in pit){min=Vector2.Min(min,p);max=Vector2.Max(max,p);middle+=p/pit.Length;}
        Vector2 step=(max-min)/PitSamples;
        var spots=new List<(int level,float distance,Vector2 point)>();
        for(int i=0;i<PitSamples*PitSamples;i++)
        {
            var p=min+new Vector2((i%PitSamples+.5f)*step.x,(i/PitSamples+.5f)*step.y);
            if(!PolygonUtils.Contains(pit,p))continue;
            spots.Add((Mathf.RoundToInt(Ground(p)/PitLevelStep),plan.PitFloor.HasValue?-(p-plan.PitFloor.Value).sqrMagnitude:(p-middle).sqrMagnitude,p));
        }
        if(spots.Count==0)return;
        int working=plan.PitFloor.HasValue?Mathf.RoundToInt(Ground(plan.PitFloor.Value)/PitLevelStep):int.MinValue;
        if(!plan.PitFloor.HasValue)foreach(var spot in spots)working=working==int.MinValue?spot.level:Mathf.Min(working,spot.level);
        spots.Sort((a,b)=>Mathf.Abs(a.level-working)!=Mathf.Abs(b.level-working)?Mathf.Abs(a.level-working).CompareTo(Mathf.Abs(b.level-working)):a.distance.CompareTo(b.distance));
        int crews=Mathf.Max(1,Mathf.RoundToInt(Mathf.Abs(PolygonUtils.SignedArea(pit))/PitCrewArea));
        var placed=new List<Vector2>();
        void Stand(string part,Vector2 position,Vector2 forward)
        {
            if(PolygonUtils.Contains(pit,position))props.Add(new OpenSpaceLayout.Prop {Part=part,Position=position,Forward=forward,Fitted=true});
        }
        for(int i=0;i<spots.Count && placed.Count<crews;i++)
        {
            bool crowded=false;
            foreach(var other in placed)crowded|=(other-spots[i].point).sqrMagnitude<PitCrewSpacing*PitCrewSpacing;
            if(crowded)continue;
            placed.Add(spots[i].point);
            // The excavator's boom (model +X, to the left of its front) reaches over the truck, which stands across it.
            float angle=CollapsedBuildingMeshBuilder.Hash01(i,Mathf.RoundToInt(spots[i].point.x),Mathf.RoundToInt(spots[i].point.y),40)*Mathf.PI*2f;
            var facing=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
            var boom=new Vector2(-facing.y,facing.x);
            Stand("site_excavator",spots[i].point,facing);
            Stand("site_truck",spots[i].point+boom*PitTruckReach,boom);
            Stand("site_heap1",spots[i].point-boom*PitTruckReach,facing);
            if(placed.Count==1)Stand("site_drill",spots[i].point-facing*PitTruckReach*2f,boom);
        }
    }
    /// <summary>The turn from upright to square on the ground, whose slope is read across the part's own width and depth (half sizes in reach).</summary>
    static Quaternion LeanOn(System.Func<Vector2,float> height,Vector2 at,Vector2 forward,Vector2 reach)
    {
        Vector2 ahead=forward.normalized*Mathf.Max(reach.y,.5f),aside=new Vector2(forward.y,-forward.x).normalized*Mathf.Max(reach.x,.5f);
        var along=new Vector3(2*ahead.x,height(at+ahead)-height(at-ahead),2*ahead.y);
        var across=new Vector3(2*aside.x,height(at+aside)-height(at-aside),2*aside.y);
        return Quaternion.FromToRotation(Vector3.up,Vector3.Cross(along,across));
    }
    /// <summary>Decorations rest on the curb-raised top (sidewalk/island) at their placement.</summary>
    static float PropLift(List<OpenSpaceLayout.Surface> raised,Vector2 position)
    {
        float lift=0;
        foreach(var surface in raised)
        {
            if(surface.Lift<=lift || !PolygonUtils.Contains(surface.Polygon,position))continue;
            bool inHole=false;
            if(surface.Holes!=null)foreach(var hole in surface.Holes)inHole|=PolygonUtils.Contains(hole,position);
            if(!inHole)lift=surface.Lift;
        }
        return lift;
    }
    /// <summary>
    /// 面を反時計回りに三角形分割する。穴がある面や曲がった縁石、耳切り法で分割できない細い帯には
    /// 制約付きドロネー分割を使う。
    /// Repairs float-rounded rings with Buffer(0) and drops degenerate surfaces that still fail triangulation.
    /// </summary>
    public static void Triangulate(OpenSpaceLayout.Surface surface,out List<Vector2> points,out List<int> triangles)
    {
        if (surface.Points != null)
        {
            points = surface.Points;
            triangles = surface.Triangles;
            return;
        }
        points=new List<Vector2>();triangles=new List<int>();
        if(surface.Polygon==null || surface.Polygon.Length<3)return;
        bool plain=surface.Holes==null || surface.Holes.Length==0;
        // 丸めた縁石を端から順に切ると、角の頂点ごとに敷地を横断する細長い三角形ができる。
        // 地形との交点が増えないよう、近い頂点同士を結ぶ制約付きドロネー分割に回す。
        bool lotEdge=surface.FarmGround || surface.Coverage!=null || surface.Material=="site_curb" || surface.Side=="site_curb";
        if(plain && (!lotEdge || surface.Polygon.Length<=4))
        {
            var outer=Oriented(surface.Polygon,true);
            var ears=BuildingMeshBuilder.TriangulateEarClip(outer);
            if(ears.Count>0){points.AddRange(outer);triangles.AddRange(ears);return;}
        }
        var factory=new GeometryFactory();
        LinearRing Ring(Vector2[] ring)
        {
            if(ring==null || ring.Length<3)return null;
            var coords=new List<Coordinate>(ring.Length+1);
            for(int i=0;i<ring.Length;i++)
            {
                var c=new Coordinate(ring[i].x,ring[i].y);
                if(coords.Count==0 || !coords[coords.Count-1].Equals2D(c,1e-6))coords.Add(c);
            }
            while(coords.Count>1 && coords[coords.Count-1].Equals2D(coords[0],1e-6))coords.RemoveAt(coords.Count-1);
            if(coords.Count<3)return null;
            coords.Add(coords[0].Copy());
            return factory.CreateLinearRing(coords.ToArray());
        }
        LinearRing shell=Ring(surface.Polygon);
        if(shell==null)return;
        var validHoles=new List<LinearRing>();
        if(!plain)
        {
            foreach(var hole in surface.Holes)
            {
                LinearRing h=Ring(hole);
                if(h!=null)validHoles.Add(h);
            }
        }
        Geometry result;
        try
        {
            // Float conversion from OpenSpaceLayout can introduce tiny self-intersections or collinear slivers that make NTS PolygonEarClipper throw.
            Geometry geom=factory.CreatePolygon(shell,validHoles.ToArray());
            if(!geom.IsValid)geom=geom.Buffer(0);
            if(geom.IsEmpty || geom.Area<1e-5)return;
            try{result=ConstrainedDelaunayTriangulator.Triangulate(geom);}
            catch(System.Exception)
            {
                geom=geom.Buffer(0);
                if(geom.IsEmpty || geom.Area<1e-5)return;
                result=ConstrainedDelaunayTriangulator.Triangulate(geom);
            }
        }
        catch(System.Exception){return;}
        var index=new Dictionary<Vector2,int>();
        for(int g=0;g<result.NumGeometries;g++)
        {
            var c=result.GetGeometryN(g).Coordinates;
            if(c.Length<4)continue;
            var tri=new[]{new Vector2((float)c[0].X,(float)c[0].Y),new Vector2((float)c[1].X,(float)c[1].Y),new Vector2((float)c[2].X,(float)c[2].Y)};
            // Normalize XZ winding to counterclockwise (terrain-grid clipping and upward normals assume this).
            if((tri[1].x-tri[0].x)*(tri[2].y-tri[0].y)-(tri[1].y-tri[0].y)*(tri[2].x-tri[0].x)<0){var swap=tri[1];tri[1]=tri[2];tri[2]=swap;}
            foreach(var v in tri)
            {
                if(!index.TryGetValue(v,out int i)){i=points.Count;index.Add(v,i);points.Add(v);}
                triangles.Add(i);
            }
        }
    }
    static Vector2[] Oriented(Vector2[] ring,bool counterClockwise)
    {
        var copy=(Vector2[])ring.Clone();
        if((PolygonUtils.SignedArea(copy)>0)!=counterClockwise)System.Array.Reverse(copy);
        return copy;
    }
    static Mesh SurfaceMesh(Vector2[] polygon,Vector3 center,bool terrain,float lift)
    {
        var outer=Oriented(polygon,true);
        return TriangleSurfaceMesh(new List<Vector2>(outer),BuildingMeshBuilder.TriangulateOrFan(outer),center,terrain,lift);
    }
    /// <summary>Surface from plan triangles, lifted above the ground. Also used for in-site roads of ports.</summary>
    public static Mesh TriangleSurfaceMesh(List<Vector2> points,List<int> triangles,Vector3 center,bool terrain,float lift)
    {
        if(triangles.Count<3)return null;
        if(terrain)
        {
            Mesh aligned=BuildingMeshBuilder.GenerateTerrainSurfaceMesh(points,triangles,center,ModularBodyBuilder.GROUND_OFFSET+lift,true);
            if(aligned!=null)return aligned;
        }
        var work=new List<Vector2>(points);
        var subdivided=BuildingMeshBuilder.SubdivideTrianglesByEdgeLength(work,triangles,2.5f);
        var vertices=new Vector3[work.Count];var uv=new Vector2[work.Count];
        for(int i=0;i<work.Count;i++)
        {
            Vector2 p=work[i];
            float y=terrain?Utils.GetGroundHeight(new Vector3(center.x+p.x,1000,center.z+p.y))-center.y:0;
            vertices[i]=new Vector3(p.x,y+ModularBodyBuilder.GROUND_OFFSET+lift,p.y);uv[i]=p;
        }
        var indices=new List<int>();
        foreach(var (a,b,c) in subdivided){indices.Add(a);indices.Add(c);indices.Add(b);}
        var mesh=new Mesh {indexFormat=UnityEngine.Rendering.IndexFormat.UInt32,vertices=vertices,uv=uv,triangles=indices.ToArray()};
        mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
    }
    /// <summary>Curb-raised surface sides. Extend from slightly underground to top, facing outward on the perimeter and into holes.</summary>
    static Mesh SideMesh(OpenSpaceLayout.Surface surface,Vector3 center,bool terrain)
    {
        var vertices=new List<Vector3>();var uv=new List<Vector2>();var indices=new List<int>();
        float top=ModularBodyBuilder.GROUND_OFFSET+surface.Lift;
        float Ground(Vector2 p)=>terrain?Utils.GetGroundHeight(new Vector3(center.x+p.x,1000,center.z+p.y))-center.y:0f;
        void Wall(Vector2[] ring)
        {
            float along=0;
            Vector2 previous=Vector2.zero;
            for(int i=0;i<ring.Length;i++)
            {
                Vector2 a=ring[i],b=ring[(i+1)%ring.Length];
                float length=Vector2.Distance(a,b);
                if(length<.00001f)continue;
                int steps=Mathf.Max(1,Mathf.CeilToInt(length/SideStep));
                // 建物への結合時に法線を再計算する。地形の分割点と緩い曲がりでは頂点を共有して
                // 側面の陰影をつなぎ、縁石の切り口や直角では頂点を分けて稜線を残す。
                Vector2 direction=(b-a)/length;
                bool join=Vector2.Dot(previous,direction)>.8f;
                for(int k=join?1:0;k<=steps;k++)
                {
                    Vector2 p=Vector2.Lerp(a,b,k/(float)steps);
                    float ground=Ground(p),u=along+length*k/steps;
                    int start=vertices.Count-2;
                    vertices.Add(new Vector3(p.x,ground-SideFooting,p.y));vertices.Add(new Vector3(p.x,ground+top,p.y));
                    uv.Add(new Vector2(u,0));uv.Add(new Vector2(u,top+SideFooting));
                    if(k==0)continue;
                    indices.Add(start);indices.Add(start+1);indices.Add(start+3);
                    indices.Add(start);indices.Add(start+3);indices.Add(start+2);
                }
                previous=direction;
                along+=length;
            }
        }
        Wall(Oriented(surface.Polygon,true));
        if(surface.Holes!=null)foreach(var hole in surface.Holes)Wall(Oriented(hole,false));
        if(indices.Count==0)return null;
        var mesh=new Mesh {indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
        mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetTriangles(indices,0);
        mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
    }
}
