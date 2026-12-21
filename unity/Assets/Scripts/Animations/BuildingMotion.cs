using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Moves the model parts of a shown building by its operation rate (<see cref="BuildingMotionParts"/>). While the building is
/// active, rotors spin and smoke outlets emit in proportion to the latest epoch's utilization (0-1); otherwise both rest.
///
/// BuildingManager keeps a building's record while its version is unchanged, but utilization changes without a version bump,
/// so every refresh reads it from CityDataCache. The cache does not change while an epoch runs, so parts keep moving at the last rate meanwhile.
/// </summary>
public sealed class BuildingMotion : BuildingAnimation
{
    /// <summary>
    /// Full-operation speed (rpm). The model's 72 m rotor stands for a rotor of about 150 m at the game scale
    /// (large equipment at 0.4-0.5x), so this is the rated speed of that class (about 7-10 rpm).
    /// </summary>
    private const float RATED_RPM = 7.5f;

    private float fallbackRate;
    private float rpm;
    private float angle;
    private Transform[] rotors;
    private Quaternion[] rotorBases;
    private Renderer[] rotorRenderers;
    private ParticleSystem[] smoke;
    private float[] fullSmokeRates;

    public static void Attach(GameObject building, BuildingMotionParts parts, BuildingSummary record)
    {
        if (parts == null || record == null || (parts.Rotors.Count == 0 && parts.Outlets.Count == 0)) return;
        var motion = building.AddComponent<BuildingMotion>();
        motion.fallbackRate = OperationRate(record);
        // Start angle from the ID keeps neighbouring turbines out of step.
        motion.angle = Mathf.Abs(record.agent_id * 137.508f) % 360f;

        var rotors = new List<Transform>();
        var bases = new List<Quaternion>();
        var renderers = new List<Renderer>();
        foreach (BuildingMotionParts.Rotor rotor in parts.Rotors)
        {
            if (!SharedPartMesh.TryGet(rotor.Node, out Mesh mesh, out Material[] materials)) continue;
            var go = new GameObject("Rotor");
            go.layer = building.layer;
            go.transform.SetParent(building.transform, false);
            go.transform.localPosition = rotor.Position;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            rotors.Add(go.transform);
            bases.Add(rotor.Rotation);
            renderers.Add(renderer);
        }
        motion.rotors = rotors.ToArray();
        motion.rotorBases = bases.ToArray();
        motion.rotorRenderers = renderers.ToArray();

        motion.smoke = new ParticleSystem[parts.Outlets.Count];
        motion.fullSmokeRates = new float[parts.Outlets.Count];
        for (int i = 0; i < parts.Outlets.Count; i++)
        {
            BuildingMotionParts.Outlet outlet = parts.Outlets[i];
            motion.smoke[i] = FireEffectFactory.CreateChimneySmoke(building.transform, outlet.Position, outlet.Radius);
            motion.fullSmokeRates[i] = motion.smoke[i].emission.rateOverTime.constant;
            PauseableParticles.Register(motion.smoke[i]);
        }

        motion.ApplyPose(force: true);
        motion.Begin(record.agent_id);
    }

    /// <summary>
    /// Latest epoch's utilization while active, otherwise 0. For shared buildings (tenant floors) it is the occupancy.
    /// The city government (TYPE_CITY) neither produces nor lets floors, so the core leaves its utilization at 0; it counts as fully operating.
    /// </summary>
    internal static float OperationRate(BuildingSummary record)
    {
        if (record.status != Constants.STATUS_ACTIVE) return 0f;
        if (record.type == Constants.TYPE_CITY) return 1f;
        if (record.utilization == null || record.utilization.Count == 0) return 0f;
        return Mathf.Clamp01(record.utilization[0]);
    }

    protected override void Refresh()
    {
        float rate = 0f;
        if (Playing)
        {
            CityDataCache cache = CityDataCache.Instance;
            rate = cache != null && cache.TryGetBuilding(Seed, out BuildingSummary record) ? OperationRate(record) : fallbackRate;
        }
        rpm = RATED_RPM * rate;
        for (int i = 0; i < smoke.Length; i++)
        {
            ParticleSystem ps = smoke[i];
            if (ps == null) continue;
            var emission = ps.emission;
            emission.rateOverTime = fullSmokeRates[i] * rate;
            if (rate > 0f && !ps.isEmitting) PauseableParticles.Play(ps);
            else if (rate <= 0f && ps.isEmitting) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
    }

    protected override void Tick(double clock, float deltaTime)
    {
        if (rpm <= 0f || rotors.Length == 0) return;
        angle = Mathf.Repeat(angle + rpm * 6f * deltaTime, 360f);
        ApplyPose(force: false);
    }

    /// <summary>Clockwise seen from the nose: positive about the nose axis, which is local -X after import.</summary>
    private void ApplyPose(bool force)
    {
        Quaternion spin = Quaternion.AngleAxis(angle, Vector3.left);
        for (int i = 0; i < rotors.Length; i++)
        {
            if (!force && !rotorRenderers[i].isVisible) continue;
            rotors[i].localRotation = rotorBases[i] * spin;
        }
    }
}
