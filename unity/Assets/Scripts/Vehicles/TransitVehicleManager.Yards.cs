using System;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Trains stabled in depots (MODEL_RAIL_YARD). A depot leases its vehicles to the lines that run on them, so its berths fill with the depot's
/// operation rate, and each train is one of a line using the depot's vehicle goods, drawn as that line's trains are: vehicle type,
/// appearance, line color, and cars per train as far as the berth takes them. Lines share the berths by their vehicle counts.
/// Rendering only: any line with the depot's vehicle goods counts, connected to this depot or not.
/// </summary>
public sealed partial class TransitVehicleManager
{
    /// <summary>Between two trains stabled on one track (m).</summary>
    private const float YardTrainGap = 2f;
    /// <summary>Distance from a car's center to the points its height and slope are read at, as a share of its length.</summary>
    private const float YardBogies = .35f;

    private sealed class Yard
    {
        public string key;       // Reuse key of the depot object the berths were planned for.
        public int lines = -1;   // TransitDataStore.Revision the trains were chosen at.
        public float rate = -1f;
        public Vector3 center;
        public float reach;
        public readonly List<YardTrain> trains = new();
    }

    private sealed class YardTrain
    {
        public int type;
        public float length;
        public Color32? livery;
        public YardCar[] cars;
    }

    private struct YardCar
    {
        public string key, modelKey;
        public VehicleModelConfig.TransitCarModel model;
        public Vector3 position;
        public Quaternion rotation;
    }

    private readonly Dictionary<int, Yard> yards = new();
    private readonly List<(BuildingSummary data, string key)> shownYards = new();
    private readonly HashSet<int> yardIds = new();
    private readonly List<int> goneYards = new();
    private BuildingManager buildings;

    private void ClearYards() => yards.Clear();

    /// <summary>Bring the depots near the center up to date with their tracks, the lines, and their operation rates.</summary>
    private void RefreshYards(Vector3 center)
    {
        if (buildings == null) buildings = FindAnyObjectByType<BuildingManager>();
        if (buildings == null || CityDataCache.Instance == null) return;
        buildings.GetShownRailYards(shownYards);
        int revision = TransitDataStore.Ensure().Revision;
        yardIds.Clear();
        foreach (var (data, key) in shownYards)
        {
            yardIds.Add(data.agent_id);
            float rate = CityDataCache.Instance.TryGetBuilding(data.agent_id, out var record) ? BuildingMotion.OperationRate(record) : 0f;
            if (!yards.TryGetValue(data.agent_id, out var yard)) yards[data.agent_id] = yard = new Yard();
            if (yard.key == key && yard.lines == revision && yard.rate == rate) continue;
            yard.key = key; yard.lines = revision; yard.rate = rate;
            PlanYard(yard, data);
        }
        goneYards.Clear();
        foreach (int id in yards.Keys) if (!yardIds.Contains(id)) goneYards.Add(id);
        foreach (int id in goneYards) yards.Remove(id);
    }

    private static void PlanYard(Yard yard, BuildingSummary data)
    {
        yard.trains.Clear();
        if (yard.rate <= 0f) return;
        RailYardBuildingMeshBuilder.Site site = RailYardBuildingMeshBuilder.ResolveSite(data);
        if (site == null || site.Layout.Berths.Count == 0) return;
        var sources = new List<TransitLineSummary>();
        float vehicles = 0f;
        foreach (var line in TransitDataStore.Ensure().Lines)
        {
            if (line.vehicle_count <= 0 || VehicleModelConfig.GetTransitMaster(line.path_variant) is not { } master || master.vehicle != site.Profile.Product) continue;
            sources.Add(line);
            vehicles += line.vehicle_count;
        }
        if (sources.Count == 0) return;
        sources.Sort((a, b) => a.line_agent_id.CompareTo(b.line_agent_id));

        yard.center = site.Center;
        yard.reach = 0f;
        foreach (Vector2 corner in site.Footprint) yard.reach = Mathf.Max(yard.reach, corner.magnitude);
        // Plan every berth full, then keep as many trains as the depot has leased, the ones at the buffer stops first.
        // Which trains those are does not depend on the rate, so trains only come and go as it changes.
        float railTop = RailYardBuildingMeshBuilder.TRACK_LIFT + RailYardBuildingMeshBuilder.RailTop(site.Profile);
        var planned = new List<(int order, float draw, YardTrain train)>();
        for (int track = 0; track < site.Layout.Berths.Count; track++)
        {
            RailYardLayout.Berth berth = site.Layout.Berths[track];
            float room = berth.Exit.x - berth.Stop.x, used = 0f;
            for (int order = 0; ; order++)
            {
                int seed = unchecked(data.agent_id * 397 + track * 31 + order);
                float pick = Draw(seed) * vehicles;
                int chosen = 0;
                while (chosen < sources.Count - 1 && (pick -= sources[chosen].vehicle_count) >= 0f) chosen++;
                TransitLineSummary line = sources[chosen];
                int type = VehicleModelConfig.GetTransitVehicleType(line.path_variant);
                float length = line.length_per_vehicle > 0 ? line.length_per_vehicle : VehicleModelResolver.GetVehicleLength(type);
                int cars = Mathf.Min(Math.Max(1, line.cars_per_train), Mathf.FloorToInt((room - used) / length));
                if (cars < 1) break;
                // A train in the shed stands at the doors with its nose out; the others back up to the buffer stops.
                float front = berth.Shed ? berth.Exit.x : berth.Stop.x + used + cars * length;
                planned.Add((order, Draw(seed ^ 0x5bd1e995), StableTrain(data.agent_id, track, order, line, type, length, cars, front, berth.Stop.y, site, railTop)));
                if (berth.Shed) break;
                used += cars * length + YardTrainGap;
            }
        }
        planned.Sort((a, b) => a.order != b.order ? a.order.CompareTo(b.order) : a.draw.CompareTo(b.draw));
        int shown = Mathf.CeilToInt(planned.Count * yard.rate - 1e-3f);
        for (int i = 0; i < shown; i++) yard.trains.Add(planned[i].train);
    }

    /// <summary>Uniform value in 0-1 fixed by the seed.</summary>
    private static float Draw(int seed)
    {
        uint h = unchecked((uint)seed * 0x9E3779B1u);
        h ^= h >> 15; h = unchecked(h * 0x85EBCA77u); h ^= h >> 13;
        return (h & 0xFFFFFF) / (float)0x1000000;
    }

    private static YardTrain StableTrain(int depot, int track, int order, TransitLineSummary line, int type, float length, int cars, float front, float v,
        RailYardBuildingMeshBuilder.Site site, float railTop)
    {
        int variant = VehicleModelResolver.PickTransitVariantId(type, line.vehicle_model, unchecked(depot * 397 + track * 31 + order));
        var train = new YardTrain { type = type, length = length, livery = TransitLivery.Parse(line.line_color), cars = new YardCar[cars] };
        Vector3 At(float u)
        {
            Vector2 local = site.Layout.ToLocal(new Vector2(u, v));
            var world = new Vector3(site.Center.x + local.x, 1000f, site.Center.z + local.y);
            return new Vector3(world.x, Utils.GetGroundHeight(world) + railTop, world.z);
        }
        for (int car = 0; car < cars; car++)
        {
            float center = front - (car + .5f) * length;
            Vector3 ahead = At(center + length * YardBogies), behind = At(center - length * YardBogies);
            var model = VehicleModelConfig.GetTransitCarModel(line.path_variant, variant, car, cars);
            string modelKey = type + ":" + model.Part;
            train.cars[car] = new YardCar
            {
                key = "yard" + depot + ":" + track + ":" + order + ":" + car + ":" + modelKey, modelKey = modelKey, model = model,
                position = (ahead + behind) * .5f, rotation = Quaternion.LookRotation(model.ReverseBody ? behind - ahead : ahead - behind, Vector3.up),
            };
        }
        return train;
    }

    /// <summary>
    /// Stand the stabled trains within the rendering radius, after the running trains and within the same limit of cars.
    /// Bodies come from the running trains' pool, with the same limit on creating them.
    /// </summary>
    private void DrawYards(Vector3 center)
    {
        if (!GraphicsConfig.Vehicles || (VisualModeHandler.Instance != null && VisualModeHandler.Instance.GetMode(InputObjectType.BUILDING) == VisualMode.MODE_HIDDEN)) return;
        if (creationFrame != Time.frameCount) { creationFrame = Time.frameCount; trainCreationsThisFrame = 0; }
        foreach (var yard in yards.Values)
        {
            float reach = renderRadius + yard.reach;
            if (yard.trains.Count == 0 || Utils.XZDistanceSquared(yard.center, center) > reach * reach) continue;
            foreach (var train in yard.trains)
            {
                if (used.Count + train.cars.Length > maxVisibleCars) return;
                bool near = false, needsCreation = false;
                foreach (var car in train.cars)
                {
                    near |= Utils.XZDistanceSquared(car.position, center) <= renderRadius * renderRadius;
                    needsCreation |= !visible.ContainsKey(car.key) && (!pool.TryGetValue(car.modelKey, out var stock) || stock.Count == 0);
                }
                if (!near || (needsCreation && trainCreationsThisFrame > 0)) continue;
                if (needsCreation) trainCreationsThisFrame++;
                foreach (var car in train.cars)
                {
                    used.Add(car.key);
                    if (!visible.TryGetValue(car.key, out var go))
                    {
                        if (pool.TryGetValue(car.modelKey, out var stack) && stack.Count > 0) go = stack.Pop();
                        else go = VehicleModelResolver.CreateTransitCar(train.type, car.model.Part, transform, car.model.LiveryVariant);
                        go.name = car.modelKey; visible[car.key] = go; go.SetActive(true);
                        // A body pooled from a running train must not answer clicks as that train.
                        trainByVehicle.Remove(go);
                    }
                    if (!nominalLengths.TryGetValue(go, out float fitted) || fitted != train.length)
                    { VehicleModelResolver.FitTransitLength(go, train.length); nominalLengths[go] = train.length; }
                    TransitLivery.Apply(go, train.livery);
                    go.transform.SetPositionAndRotation(car.position, car.rotation);
                }
            }
        }
    }
}
