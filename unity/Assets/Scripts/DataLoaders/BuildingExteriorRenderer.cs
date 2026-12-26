using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using LotPass = OpenSpaceBuildingMeshBuilder.LotPass;

/// <summary>
/// 本体の後に、準備が済んだ地面・舗装、大型の配置物、細部の順に作る。同じ段階ではカメラに近い建物を優先する。
/// 通常の生成後に残った時間を全棟で共有し、退避中の建物は再表示時に未完了の仕事から再開する。
/// </summary>
public sealed class BuildingExteriorRenderer : MonoBehaviour
{
    public delegate void Build(List<CombineInstance> meshes, List<Material> materials, List<Mesh> temporary);
    internal sealed class Jobs : List<Build>
    {
        internal OpenSpaceBuildingMeshBuilder.DeferredLot Lot;
        internal (OpenSpaceLayout.Plan plan, Material material)? Crops;
        internal int SurfaceSlot, ParcelId;
        internal int GroundCount;
    }

    internal static void CaptureGround(Build build)
    {
        if (Capture is Jobs jobs) jobs.Insert(jobs.GroundCount++, build);
        else Capture.Add(build);
    }

    /// <summary>Destination for deferred jobs while a shown building is generated. Null builds everything immediately (plan previews and thumbnails).</summary>
    internal static List<Build> Capture;
    /// <summary>Whether site decorations other than the ground panel are deferred as well (set per model type by BuildingMeshBuilder). Ground panels are always deferred while Capture is set.</summary>
    internal static bool DeferSiteDecorations;
    /// <summary>Whether the building being generated has deferred jobs. Generators fall back to a white box only when there is nothing to draw now or later.</summary>
    internal static bool HasWork(List<Build> list) => list is { Count: > 0 } || list is Jobs { Lot: not null };
    internal static bool HasCapturedWork => HasWork(Capture);

    private static readonly StageMarker jobMarker = new StageMarker("Building.Exterior");
    private static readonly HashSet<BuildingExteriorRenderer> pending = new HashSet<BuildingExteriorRenderer>();
    private static ExteriorWorkHost host;
    private static Coroutine worker;
    private List<Build> jobs;
    private OpenSpaceBuildingMeshBuilder.DeferredLot lot;
    private int completed;
    private Vector3 position;
    /// <summary>すべての仕事が済んだか。建物の入れ替え(<see cref="BuildingPresentation"/>)はこれを待つ。</summary>
    public bool IsComplete => jobs == null;
    private bool HasGround => jobs is Jobs queue && completed < queue.GroundCount;
    private LotPass Stage => HasGround ? LotPass.Paving : lot?.Pass ?? LotPass.Details;

    /// <summary>Persistent host running site decoration jobs for all buildings. Recreated if destroyed.</summary>
    private static ExteriorWorkHost Host
    {
        get
        {
            if (host == null)
            {
                var go = new GameObject("BuildingExteriorWork");
                if (Application.isPlaying) DontDestroyOnLoad(go);
                host = go.AddComponent<ExteriorWorkHost>();
            }
            return host;
        }
    }

    public void Configure(List<Build> pendingJobs)
    {
        jobs = pendingJobs;
        lot = (jobs as Jobs)?.Lot;
        OnEnable();
    }

    private void OnEnable()
    {
        if (jobs == null || (lot == null && completed >= jobs.Count) || !isActiveAndEnabled) return;
        position = transform.position;
        if (BackgroundWork.SupportsThreads && !LodCamera.Fast) lot?.Entry.TryStart();
        pending.Add(this);
        // The worker stops together with a destroyed host, so a missing host means it must be restarted.
        if (worker == null || host == null)
            worker = RenderWorkScheduler.Start(Host, Work(), "BuildingExterior", () => pending.Count > 0,
                RenderWorkPriority.Low, HasPendingGround);
    }

    private static bool HasPendingGround()
    {
        foreach (var item in pending)
            if (item.Stage == LotPass.Paving) return true;
        return false;
    }

    private void OnDisable() => pending.Remove(this);

    private static IEnumerator Work()
    {
        try
        {
            while (pending.Count > 0)
            {
                if (LodCamera.Fast) { yield return null; continue; }
                var next = Nearest();
                if (next == null) { yield return null; continue; }
                next.BuildNext();
                yield return RenderWorkScheduler.Continue;
            }
        }
        finally
        {
            worker = null;
        }
    }

    private static BuildingExteriorRenderer Nearest()
    {
        Camera cam = Camera.main;
        Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
        BuildingExteriorRenderer best = null;
        BuildingExteriorRenderer start = null;
        float bestDistance = float.MaxValue;
        float startDistance = float.MaxValue;
        LotPass stage = LotPass.Details;
        foreach (var candidate in pending)
        {
            var candidateStage = candidate.Stage;
            if (candidateStage > stage) continue;
            float distance = (candidate.position - camPos).sqrMagnitude;
            if (candidate.lot != null && !candidate.lot.Entry.Ready)
            {
                if (!candidate.lot.Entry.Waiting && distance < startDistance)
                {
                    startDistance = distance;
                    start = candidate;
                }
                if (!candidate.HasGround) continue;
            }
            if (candidateStage < stage || distance < bestDistance)
            {
                stage = candidateStage;
                bestDistance = distance;
                best = candidate;
            }
        }
        if (start != null)
        {
            start.lot.Entry.TryStart();
            if (start.lot.Entry.Ready && (stage > LotPass.Paving || startDistance < bestDistance)) return start;
        }
        return best;
    }

    /// <summary>Run one job. A failing job is logged and skipped so the shared worker keeps serving other buildings.</summary>
    private void BuildNext()
    {
        using var scope = jobMarker.Auto();
        List<Mesh> temporary = null;
        var scatter = new List<InstancedPartRenderer.Instance>();
        Mesh mesh = null;
        DrawLod previous = BuildingMeshUtils.CurrentDrawLod;
        var previousSink = InstancedPartRenderer.Sink;
        var previousCapture = Capture;
        bool previousDefer = DeferSiteDecorations;
        try
        {
            InstancedPartRenderer.Sink = scatter;
            BuildingMeshResult result = null;
            bool drawLot = !HasGround && lot != null && lot.Entry.Ready;
            if (drawLot)
            {
                var work = lot;
                lot = null;
                BuildingMeshUtils.CurrentDrawLod = work.Lod;
                // 縁石などの立体だけが影を落とす。地面と区画線は他の地面パネルと同様に別の仕事に分ける。
                Capture = jobs;
                DeferSiteDecorations = true;
                result = work.Render(work);
                if (work.Pass != LotPass.Details && work.Entry.Plan.Props.Count > 0)
                {
                    work.Pass++;
                    lot = work;
                }
                mesh = result?.Mesh;
                if (result?.ColliderMesh != null) AddPropColliders(result.ColliderMesh);
            }
            else
            {
                BuildingMeshUtils.CurrentDrawLod = DrawLod.Normal;
                var parts = new List<CombineInstance>();
                var materials = new List<Material>();
                temporary = new List<Mesh>();
                jobs[completed++](parts, materials, temporary);
                if (parts.Count > 0)
                {
                    mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                    mesh.CombineMeshes(parts.ToArray(), false, true);
                    mesh.RecalculateBounds();
                    result = BuildingMeshBuilder.MergeSubMeshes(new BuildingMeshResult(mesh, materials.ToArray()));
                }
            }
            if (mesh != null && mesh.vertexCount > 0)
            {
                var go = new GameObject("BuildingExterior");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = result.Materials;
                if (drawLot) BuildingManager.ApplyDepthOffsetShader(renderer, BuildingMeshUtils.CurrentDrawLod);
                else renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                go.AddComponent<RenderCacheIdentity>().mesh = mesh;
                mesh = null;
                GetComponent<VisualModeObject>()?.RefreshMaterials();
                BuildingPresentation.ShowPart(go);
            }
            InstancedPartMember.Add(gameObject, scatter);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
        }
        finally
        {
            BuildingMeshUtils.CurrentDrawLod = previous;
            InstancedPartRenderer.Sink = previousSink;
            Capture = previousCapture;
            DeferSiteDecorations = previousDefer;
            if (temporary != null)
                foreach (var item in temporary) if (item != null) Destroy(item);
            if (mesh != null) Destroy(mesh);
        }
        if (completed >= jobs.Count && lot == null)
        {
            jobs = null;
            pending.Remove(this);
            BuildingPresentation.OnExteriorComplete(gameObject);
        }
    }

    // クリック先は本体のままにする。植栽などを追加した当たり判定の準備中も本体と敷地は選択できる。
    private void AddPropColliders(Mesh props)
    {
        try
        {
            if (!TryGetComponent(out RenderCacheIdentity owner) || owner.colliderMesh == null) return;
            var whole = ModularBuildingMeshBuilder.CombineColliders(owner.colliderMesh, props);
            RenderWorkScheduler.Start(Host, ReplaceCollider(owner, whole), "BuildingExterior",
                priority: RenderWorkPriority.Low, blocksDisplay: () => false);
        }
        finally { Destroy(props); }
    }

    private static IEnumerator ReplaceCollider(RenderCacheIdentity owner, Mesh whole)
    {
        try
        {
            var bake = MeshBakeService.Bake(whole);
            yield return Utils.WaitTask(bake);
            if (bake.IsFaulted || owner == null || !owner.TryGetComponent(out MeshCollider collider)) yield break;
            var previous = owner.colliderMesh;
            collider.sharedMesh = whole;
            owner.colliderMesh = whole;
            whole = null;
            if (previous != owner.mesh) MeshBakeService.Release(previous);
        }
        finally { if (whole != null) MeshBakeService.Release(whole); }
    }
}

/// <summary>Shared execution host for BuildingExteriorRenderer. Added through AddComponent at runtime; never placed in a scene.</summary>
internal sealed class ExteriorWorkHost : MonoBehaviour
{
}
