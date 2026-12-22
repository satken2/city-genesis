using System;
using System.Collections;
using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;
using UnityEngine;

/// <summary>接写の路面と同じ寿命で敷地までの補完面を持つ。退避中は草を隠さない。</summary>
internal sealed class RoadEdgeSurface : MonoBehaviour
{
    static readonly HashSet<RoadEdgeSurface> active = new();
    internal static event Action<Rect> CoverageChanged;

    SplineComputer spline;
    float halfWidth, surface;
    double from, to;
    List<Vector2> left, right;
    Rect area;
    MeshFilter filter;
    Mesh ownedMesh;
    readonly List<PropGeometry.Region> coverage = new();
    int revision = -1;
    int? parcelStamp;

    internal static void Attach(GameObject body, SplineComputer spline, PathSummary path, float width, bool sidewalk,
        Material bodyMaterial, List<Vector2> left, List<Vector2> right, double from, double to)
    {
        float surface = RoadPartHeights.BODY_ABOVE_SPLINE;
        Material material = null;
        if (sidewalk)
        {
            var prefab = PathDrawContext.ResolvePrefab($"{PathParts.Folder(path)}/sidewalk", $"Models/Paths/p{path.path_type}/sidewalk", out _);
            var mesh = prefab != null ? prefab.GetComponent<MeshFilter>()?.sharedMesh : null;
            if (mesh != null)
            {
                surface = RoadEquipmentGenerator.SurfaceHeightAt(mesh, -.49f, out int index);
                var materials = prefab.GetComponent<MeshRenderer>()?.sharedMaterials;
                if (materials != null && index < materials.Length)
                    material = RoadPath.GetOrCreatePartMaterial(materials[index], PathDrawContext.PaintColor);
            }
        }
        else if (bodyMaterial != null && (bodyMaterial.name == "PATH_SAND" || bodyMaterial.IsKeywordEnabled("_DIRT_WHEEL_TRACKS")))
            material = bodyMaterial;
        if (material == null) material = RoadPath.GetOrCreateRoadMaterialByName("PATH_CONCRETE");
        if (material == null) return;

        var bounds = body.GetComponent<MeshRenderer>().bounds;
        bounds.Expand(2 * RoadEdgeMesh.MaxGap);
        var go = new GameObject("RoadEdgeSurface");
        go.SetActive(false);
        go.transform.SetParent(body.transform, false);
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var filter = go.AddComponent<MeshFilter>();
        var edge = go.AddComponent<RoadEdgeSurface>();
        edge.filter = filter;
        edge.spline = spline;
        edge.halfWidth = width * .5f;
        edge.surface = surface;
        edge.from = from;
        edge.to = to;
        edge.left = left;
        edge.right = right;
        edge.area = Rect.MinMaxRect(bounds.min.x, bounds.min.z, bounds.max.x, bounds.max.z);
        go.SetActive(true);
    }

    void OnEnable()
    {
        active.Add(this);
        if (CityDataCache.Instance != null) Refresh(CityDataCache.Instance);
        if (coverage.Count != 0) CoverageChanged?.Invoke(area);
    }

    void OnDisable()
    {
        active.Remove(this);
        if (coverage.Count != 0) CoverageChanged?.Invoke(area);
    }

    void OnDestroy() => MeshBakeService.Release(ownedMesh);

    // 道路の版を変えずに建物が建つ・なくなる場合もある。同期後に表示中の接写区間だけ照合する。
    internal static IEnumerator RefreshActive(CityDataCache city)
    {
        var shown = new List<RoadEdgeSurface>(active);
        foreach (var edge in shown)
            if (edge != null && edge.isActiveAndEnabled && edge.Refresh(city))
            {
                CoverageChanged?.Invoke(edge.area);
                yield return RenderWorkScheduler.Continue;
            }
    }

    bool Refresh(CityDataCache city)
    {
        if (revision == city.Revision) return false;
        revision = city.Revision;
        var parcels = city.ParcelsIn(area);
        parcels.RemoveAll(p => p.parcel_type == Constants.PARCEL_WATER || p.usage_id == Constants.VALUE_NONE ||
            !city.TryGetBuilding(p.usage_id, out var building) || building.variant == Constants.VARIANT_SUBURB_BLOCK ||
            building.status is not (Constants.STATUS_ACTIVE or Constants.STATUS_PAUSED or Constants.STATUS_SCHEDULED_DEMOLITION));
        int stamp = 0;
        foreach (var parcel in parcels)
            stamp = HashCode.Combine(stamp, parcel.parcel_id, parcel.version, parcel.usage_id);
        if (parcelStamp == stamp) return false;
        parcelStamp = stamp;
        bool wasCovered = coverage.Count > 0;
        coverage.Clear();
        var old = ownedMesh;
        ownedMesh = parcels.Count == 0 ? null : RoadEdgeMesh.Build(spline, halfWidth, surface, from, to,
            left, right, parcels, transform.worldToLocalMatrix, coverage);
        filter.sharedMesh = ownedMesh;
        MeshBakeService.Release(old);
        return wasCovered || coverage.Count > 0;
    }

    internal static void ExcludeGrass(ForestOverview.Raster raster, Action<int> exclude)
    {
        foreach (var edge in active)
            if (edge.area.Overlaps(raster.bounds))
                foreach (var region in edge.coverage)
                    if (region.bounds.Overlaps(raster.bounds)) ForestOverview.Fill(raster, region, default, exclude);
    }
}
