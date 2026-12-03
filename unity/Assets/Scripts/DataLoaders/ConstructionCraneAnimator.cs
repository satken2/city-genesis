using System.Collections.Generic;
using UnityEngine;

/// <summary>Rotate the crane top around the connection point's Y axis as a visual effect independent of simulation.</summary>
public sealed class ConstructionCraneAnimator : MonoBehaviour
{
    public sealed class Placement
    {
        public readonly GameObject Prefab;
        public readonly Vector3 Position;
        public readonly Quaternion Rotation;
        public readonly float Scale;

        public Placement(GameObject prefab, Vector3 position, Quaternion rotation, float scale)
        {
            Prefab = prefab;
            Position = position;
            Rotation = rotation;
            Scale = scale;
        }
    }

    private Quaternion baseRotation;
    private int seed;
    private MeshRenderer craneRenderer;

    public static void Attach(GameObject building, List<Placement> placements, int buildingId)
    {
        if (placements == null) return;
        // Each crane of a site turns on its own schedule.
        for (int i = 0; i < placements.Count; i++) Attach(building, placements[i], buildingId + i * 7919);
    }

    private static void Attach(GameObject building, Placement placement, int seed)
    {
        if (!SharedPartMesh.TryGet(placement.Prefab, out Mesh mesh, out Material[] materials)) return;

        var top = new GameObject("ConstructionCraneTop");
        top.layer = building.layer;
        top.transform.SetParent(building.transform, false);
        top.transform.localPosition = placement.Position;
        top.transform.localScale = Vector3.one * placement.Scale;
        top.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = top.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = materials;
        var animator = top.AddComponent<ConstructionCraneAnimator>();
        animator.baseRotation = placement.Rotation;
        animator.seed = seed;
        animator.craneRenderer = renderer;
        animator.ApplyPose();
    }

    private void OnEnable()
    {
        if (craneRenderer != null) ApplyPose();
    }

    private void Update()
    {
        // 映っていないクレーンは回さない。向きは時刻から決まるので、映れば今の向きになる。
        if (craneRenderer == null || !craneRenderer.isVisible) return;
        ApplyPose();
    }

    private void ApplyPose()
    {
        transform.localRotation = baseRotation * Quaternion.Euler(0f, EvaluateYaw(seed, Time.unscaledTimeAsDouble), 0f);
    }

    /// <summary>
    /// Calculate orientation from ID and shared time, preserving orientation at a given time through LOD switches and regeneration.
    /// Each segment starts at rest and interpolates toward a random heading with zero acceleration at both endpoints.
    /// </summary>
    public static float EvaluateYaw(int buildingId, double seconds)
    {
        double cycleSeconds = Mathf.Lerp(100f, 160f, Sample(buildingId, 0, 1));
        double time = seconds + Sample(buildingId, 0, 2) * cycleSeconds;
        long cycle = (long)System.Math.Floor(time / cycleSeconds);
        double phase = time - cycle * cycleSeconds;
        float pause = Mathf.Lerp(8f, 20f, Sample(buildingId, cycle, 3));
        float t = Mathf.Clamp01((float)((phase - pause) / (cycleSeconds - pause)));
        float eased = t * t * t * (t * (t * 6f - 15f) + 10f);
        float from = Sample(buildingId, cycle, 4) * 360f;
        float to = Sample(buildingId, cycle + 1, 4) * 360f;
        return from + Mathf.DeltaAngle(from, to) * eased;
    }

    private static float Sample(int buildingId, long cycle, uint salt)
    {
        // Do not alter UnityEngine.Random state, keeping this independent of other effects and generation order.
        unchecked
        {
            uint h = (uint)buildingId * 747796405u ^ (uint)cycle * 2891336453u ^ salt * 277803737u;
            h = (h ^ (h >> 16)) * 2246822519u;
            h = (h ^ (h >> 13)) * 3266489917u;
            h ^= h >> 16;
            return (h & 0x00ffffffu) / 16777216f;
        }
    }
}
