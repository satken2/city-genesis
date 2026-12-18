using System.Collections.Generic;
using UnityEngine;
using static IntersectionEquipmentMesh;

/// <summary>
/// Instantiate traffic signal placement (<see cref="TrafficSignalLayout"/>) as one mesh under intersection GO (NodeMesh_*) child "Signals".
/// Bake post/arm/head models (<see cref="TrafficSignalStyle"/>) into material submeshes, without per-signal GameObjects
/// or Colliders. IntersectionMeshOwner releases generated meshes.
/// </summary>
public static class TrafficSignalBuilder
{
    public const string ChildName = "Signals";

    private sealed class Model
    {
        public readonly List<Part> Pole = new List<Part>();
        public readonly List<Part> Arm = new List<Part>();
        public readonly List<Part> Head = new List<Part>();
        public float HeadHalfWidth;
        public float HeadHalfDepth;
    }

    private static readonly Dictionary<string, Model> Models = new Dictionary<string, Model>();
    private static readonly HashSet<string> MissingStyles = new HashSet<string>();

    // Signal models may come from asset packs; reload on city switches.
    static TrafficSignalBuilder() => AssetPackStore.CityChanging += () => { Models.Clear(); MissingStyles.Clear(); };

    /// <summary>Replace intersection-GO signals with placement. Empty placement only removes existing signals.</summary>
    public static void Apply(GameObject nodeMesh, List<TrafficSignalPlacement> placements)
    {
        for (int i = nodeMesh.transform.childCount - 1; i >= 0; i--)
        {
            Transform child = nodeMesh.transform.GetChild(i);
            if (child.name != ChildName) continue;
            // Destruction is end-of-frame; clear the name to avoid confusing newly created children in the same frame.
            child.name = ChildName + "(replaced)";
            Object.Destroy(child.gameObject);
        }
        if (placements == null || placements.Count == 0) return;
        Model model = Resolve(TrafficSignalStyle.Current);
        if (model == null) return;

        var batch = new IntersectionEquipmentMesh();
        Vector3 origin = nodeMesh.transform.position;
        foreach (var placement in placements)
        {
            Vector3 arm = new Vector3(placement.ArmDirection.x, 0f, placement.ArmDirection.y);
            Vector3 facing = new Vector3(placement.Facing.x, 0f, placement.Facing.y);
            Vector3 foot = placement.PoleBase - origin;
            Quaternion armRotation = Quaternion.LookRotation(arm);
            Quaternion headRotation = Quaternion.LookRotation(facing);
            // Extend arms past the head hanger by half head extent along the arm, aligning tips to head exterior.
            float across = Mathf.Abs(Vector3.Dot(arm, headRotation * Vector3.right));
            float tip = model.HeadHalfWidth * across + model.HeadHalfDepth * Mathf.Sqrt(Mathf.Max(0f, 1f - across * across));
            float length = placement.Reach + tip;
            // All three parts use origin at post ground-contact height, with mounting height in geometry. Post origin is at shaft foot; arm origin at center of a
            // unit-length beam (+Z toward tip); head origin below its hanger (display toward +Z). Scale only arm length.
            if (placement.OwnsPole) batch.Append(model.Pole, Matrix4x4.TRS(foot, armRotation, Vector3.one));
            batch.Append(model.Arm, Matrix4x4.TRS(foot + arm * (length * 0.5f), armRotation, new Vector3(1f, 1f, length)));
            batch.Append(model.Head, Matrix4x4.TRS(foot + arm * placement.Reach, headRotation, Vector3.one));
        }

        var renderer = batch.Create(nodeMesh.transform, ChildName);
        // Omit distant signals like road equipment, based on each intersection signal group's vertical screen fraction.
        var lod = renderer.gameObject.AddComponent<LODGroup>();
        lod.SetLODs(new[] { new LOD(0.03f, new Renderer[] { renderer }) });
        lod.RecalculateBounds();
    }

    /// <summary>Load style models, retaining pre-placement vertices. Null if any part is missing (omit signals).</summary>
    private static Model Resolve(TrafficSignalStyle style)
    {
        // Reload destroyed shared materials (e.g. repeated play without domain reload).
        if (Models.TryGetValue(style.Key, out Model cached) && cached.Pole[0].Materials[0] != null) return cached;
        if (MissingStyles.Contains(style.Key) || ModelManager.Instance == null) return null;
        var model = new Model();
        bool complete = Extract(style.ModelPath("pole"), model.Pole) && Extract(style.ModelPath("arm"), model.Arm)
            && Extract(style.ModelPath("head"), model.Head);
        if (!complete)
        {
            MissingStyles.Add(style.Key);
            Debug.LogWarning($"[TrafficSignalBuilder] 信号機のモデル(様式 {style.Key})が揃わないため描画しません。");
            return null;
        }
        var bounds = new Bounds();
        bool first = true;
        foreach (var part in model.Head)
            foreach (var vertex in part.Vertices)
            {
                if (first) { bounds = new Bounds(vertex, Vector3.zero); first = false; }
                else bounds.Encapsulate(vertex);
            }
        // Heads are symmetric about hanger origin; measure extent from origin.
        model.HeadHalfWidth = Mathf.Max(Mathf.Abs(bounds.min.x), Mathf.Abs(bounds.max.x));
        model.HeadHalfDepth = Mathf.Max(Mathf.Abs(bounds.min.z), Mathf.Abs(bounds.max.z));
        Models[style.Key] = model;
        return model;
    }
}
