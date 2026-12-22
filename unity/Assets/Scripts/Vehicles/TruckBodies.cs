using System;
using System.Collections.Generic;
using GeneratedModels;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>
/// Which trucks serve which buildings. A road only knows how many trucks pass, not what they carry, so the building a truck leaves decides
/// its body from the goods the building ships and receives. Resources/Config/truck_bodies.json maps goods to truck appearances
/// (Models/Vehicles/11): goods it does not list travel in the "box" appearances, and "services" are master goods that no truck delivers.
/// </summary>
public static class TruckBodies
{
    private const string ResourcePath = "Config/truck_bodies";
    /// <summary>Stands for any of the box appearances in a building's bodies.</summary>
    private const int Box = -1;
    // Floors of a shared building whose tenants take deliveries. The tenants' own trades are not part of the building's record.
    private const int DeliveryFloors = Constants.SPACE_RETAIL | Constants.SPACE_FACTORY | Constants.SPACE_LODGING;
    private static readonly int[] boxOnly = { Box };
    private static Config config;

    private sealed class Config
    {
        public List<int> box = new();
        public Dictionary<int, int> bodies = new();
        public HashSet<int> services = new();
    }

    /// <summary>Bodies of the trucks that come to a building, one entry per kind of goods so that Pick follows the mix. Null if none come.</summary>
    public static int[] For(BuildingSummary building)
    {
        if (building == null || MasterDataStore.Instance == null
            || !MasterDataStore.Instance.GetAgentMasterDictionary().TryGetValue(building.variant, out var master)) return null;
        var bodies = new List<int>();
        void Add(int product)
        {
            if (MasterDataStore.Instance.GetProductMasterDictionary().TryGetValue(product.ToString(), out var goods)
                && goods.type == Constants.GOODS_MATERIAL && !Settings.services.Contains(product))
                bodies.Add(Settings.bodies.TryGetValue(product, out int body) ? body : Box);
        }
        if (master.supply.HasValue) Add(master.supply.Value);
        if (master.materials != null) foreach (int product in master.materials.Keys) Add(product);
        if (building.type == Constants.TYPE_TRADE)
        {
            foreach (int product in master.import_products ?? new List<int>()) Add(product);
            foreach (int product in master.export_products ?? new List<int>()) Add(product);
        }
        if (bodies.Count > 0) return bodies.ToArray();
        return (building.space_types & DeliveryFloors) != 0 ? boxOnly : null;
    }

    public static int Pick(int[] bodies)
    {
        int body = bodies[UnityEngine.Random.Range(0, bodies.Length)];
        return body != Box ? body : Settings.box.Count > 0 ? Settings.box[UnityEngine.Random.Range(0, Settings.box.Count)] : 0;
    }

    public static bool Accepts(int[] bodies, int appearance) =>
        bodies != null && Array.IndexOf(bodies, Settings.box.Contains(appearance) ? Box : appearance) >= 0;

    private static Config Settings
    {
        get
        {
            if (config != null) return config;
            var asset = Resources.Load<TextAsset>(ResourcePath);
            try
            {
                config = asset != null ? JsonConvert.DeserializeObject<Config>(asset.text) : null;
            }
            catch (Exception ex)
            {
                Debug.LogError($"TruckBodies: failed to parse {ResourcePath} ({ex.Message})");
            }
            return config ??= new Config();
        }
    }
}
