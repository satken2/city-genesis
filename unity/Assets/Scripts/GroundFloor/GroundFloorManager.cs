using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Shows the ground floors of buildings around a camera near the ground: shops, factories, offices and homes. A building whose look has ground-floor parts gets them
/// while its front is within reach (<see cref="GroundFloorSite.InReach"/>), which happens only when walking or riding because other cameras stay higher.
/// They appear together with a mesh of the building that leaves them room (<see cref="BuildingManager.SetGroundFloorOpen"/>), so neither shows without the other.
/// </summary>
public sealed class GroundFloorManager : MonoBehaviour
{
    private const float ScanInterval = .25f, ScanRadius = 100f;

    private sealed class Front
    {
        public GroundAssembly view;
        public Coroutine worker;
        public long content;        // What the view, or the one being built, shows.
        public bool leaving;
    }

    private readonly Dictionary<int, Front> fronts = new();
    private readonly List<int> gone = new();
    private int session = -1;
    private float nextScan;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (FindAnyObjectByType<GroundFloorManager>() == null)
            new GameObject("GroundFloorManager").AddComponent<GroundFloorManager>();
    }

    private void Update()
    {
        int currentSession = TransitDataStore.Ensure().Session;
        if (session != currentSession) { Clear(); session = currentSession; }
        var buildings = BuildingManager.Instance;
        if (buildings == null || CityDataCache.Instance == null) return;
        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + ScanInterval;
            bool running = GraphicsConfig.DetailModels && GraphicsConfig.CloseModels
                && GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted();
            Scan(buildings, running ? Camera.main : null);
        }
        Present(buildings);
    }

    private void Scan(BuildingManager buildings, Camera camera)
    {
        foreach (var front in fronts.Values) front.leaving = true;
        if (camera != null)
        {
            // Before the camera gets down to the street, prepare the ground floors around where it will stand.
            Vector3 eye = CameraController.TryGetWalkCenter(out Vector3 feet) ? feet + Vector3.up * CameraController.EyeHeight : camera.transform.position;
            foreach (int id in buildings.QueryBuildingIdsInBounds(eye.x - ScanRadius, eye.z - ScanRadius, eye.x + ScanRadius, eye.z + ScanRadius))
            {
                var data = buildings.GetBuildingSummary(id);
                var shown = buildings.GetBuildingObject(id);
                if (data == null || shown == null) continue;
                fronts.TryGetValue(id, out var front);
                if (!GroundFloorSite.InReach(data, shown, eye, front != null)) continue;
                if (front == null) fronts[id] = front = new Front();
                front.leaving = false;
                long content = ContentOf(data, shown);
                if (front.worker != null || (front.content == content && (front.view == null || !front.view.Lost))) continue;
                front.content = content;
                front.worker = RenderWorkScheduler.Start(this, Build(id, front, data), "groundFloor", () => false);
            }
        }
        foreach (var (id, front) in fronts)
        {
            if (!front.leaving) continue;
            if (front.worker != null) RenderWorkScheduler.Stop(this, front.worker);
            buildings.SetGroundFloorOpen(id, false);
        }
    }

    private static long ContentOf(BuildingSummary data, GameObject shown)
    {
        unchecked
        {
            long hash = 17;
            void Mix(int value) => hash = hash * 1099511628211L + value;
            Mix(data.version);
            Mix(data.has_power ? 1 : 0);
            Mix(data.name?.GetHashCode() ?? 0);
            Mix(CityInfoStore.Language?.GetHashCode() ?? 0);
            Mix(GroundSiteParts.Names(data.agent_id, shown).Count);
            foreach (var tenant in Occupants(data))
            {
                Mix(tenant.id);
                Mix(tenant.variant);
                Mix(tenant.status);
                Mix(tenant.area.GetHashCode());
                Mix(tenant.name?.GetHashCode() ?? 0);
            }
            return hash;
        }
    }

    /// <summary>Who uses the building. A facility with a building of its own, such as a haulier, is its only occupant.</summary>
    private static IReadOnlyList<Tenant> Occupants(BuildingSummary data)
    {
        if (MasterDataStore.Instance?.GetAgentMaster(data.variant)?.type != Constants.TYPE_STANDARD) return CityDataCache.Instance.Tenants(data.agent_id);
        return new[] { new Tenant { id = data.agent_id, variant = data.variant, status = data.status, area = 1f, name = data.name } };
    }

    private IEnumerator Build(int id, Front front, BuildingSummary data)
    {
        GroundAssembly view = null;
        try
        {
            var site = GroundFloorSite.Create(data);
            if (site == null) yield break;
            view = GroundAssembly.Create(transform, $"GroundFloor_{id}");
            yield return GroundFrontBuilder.Create(site, data, Occupants(data), CityInfoStore.Language, view,
                BuildingManager.Instance?.GetBuildingObject(id)).Build();
            if (front.view != null) Destroy(front.view.gameObject);
            front.view = view;
            view = null;
            BuildingManager.Instance?.SetGroundFloorOpen(id, true);
        }
        finally
        {
            front.worker = null;
            if (view != null) Destroy(view.gameObject);
        }
    }

    /// <summary>Show a ground floor exactly while the displayed mesh of the building has the opening. Those out of reach stay until it is closed.</summary>
    private void Present(BuildingManager buildings)
    {
        gone.Clear();
        foreach (var (id, front) in fronts)
        {
            var shown = BuildingPresentation.Displayed(buildings.GetBuildingObject(id));
            bool open = shown != null && shown.activeInHierarchy && shown.TryGetComponent(out RenderCacheIdentity identity) && identity.groundOpen;
            if (front.leaving && !open) { gone.Add(id); continue; }
            if (front.view == null) continue;
            bool visible = open && !ObjectVisibilityFilter.IsHidden(InputObjectType.BUILDING, id) && !StreetOcclusion.IsHidden(shown);
            if (front.view.gameObject.activeSelf != visible) front.view.gameObject.SetActive(visible);
            if (visible) front.view.transform.position = shown.transform.position;
        }
        foreach (int id in gone) Remove(id);
    }

    private void Remove(int id)
    {
        if (fronts[id].view != null) Destroy(fronts[id].view.gameObject);
        fronts.Remove(id);
    }

    private void Clear()
    {
        RenderWorkScheduler.StopAll(this);
        foreach (var (id, front) in fronts)
        {
            BuildingManager.Instance?.SetGroundFloorOpen(id, false);
            if (front.view != null) Destroy(front.view.gameObject);
        }
        fronts.Clear();
        GroundSiteParts.Clear();
    }

    private void OnDestroy() => Clear();
}
