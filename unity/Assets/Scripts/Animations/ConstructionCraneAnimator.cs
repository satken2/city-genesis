using System.Collections.Generic;
using UnityEngine;

/// <summary>Rotate the crane top of a construction site around the connection point's Y axis.</summary>
public sealed class ConstructionCraneAnimator : BuildingAnimation
{
    public sealed class Placement
    {
        public readonly GameObject Prefab;
        public readonly Vector3 Position;
        public readonly Quaternion Rotation;
        public readonly float Scale;
        public readonly Vector3[] Beacons;

        public Placement(GameObject prefab, Vector3 position, Quaternion rotation, float scale, Vector3[] beacons)
        {
            Prefab = prefab;
            Position = position;
            Rotation = rotation;
            Scale = scale;
            Beacons = beacons;
        }
    }

    private Quaternion baseRotation;
    private MeshRenderer craneRenderer;

    public static void Attach(GameObject building, List<Placement> placements, int buildingId)
    {
        if (placements == null) return;
        // Each crane of a site turns on its own schedule.
        for (int i = 0; i < placements.Count; i++) Attach(building, placements[i], buildingId, buildingId + i * 7919);
    }

    private static void Attach(GameObject building, Placement placement, int buildingId, int seed)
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
        animator.craneRenderer = renderer;
        animator.Begin(seed);
        InstancedPartMember.AddCraneLights(renderer, placement.Beacons, buildingId);
    }

    // The heading comes from the clock alone, so a top shown again takes the current heading, and one at rest keeps its last.
    protected override void Refresh() => ApplyPose(Clock);

    protected override void Tick(double clock, float deltaTime)
    {
        if (craneRenderer.isVisible) ApplyPose(clock);
    }

    private void ApplyPose(double clock)
    {
        transform.localRotation = baseRotation * Quaternion.Euler(0f, EvaluateYaw(Seed, clock), 0f);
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
}
