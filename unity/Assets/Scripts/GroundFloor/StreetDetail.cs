using System;
using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Paving laid over the sidewalks of a close-up street: blocks with a tactile strip, curb stones, and manhole covers in the roadway.
/// It is cut at the same points along the road as the sidewalk tiles below, so it can lie just above them without showing them through.
/// </summary>
internal static class StreetDetail
{
    private const float Lift = .006f;
    private const float KerbShare = .112f;                                     // Share of the sidewalk model's width taken by the curb.
    private const float KerbTopAt = .45f, WalkAt = -.3f;                       // Positions across the model, as fractions of its width from the center.
    private const float KerbLength = .6f, KerbSection = .5f;                   // Size of the kerb texture (m).
    private const float TactileInset = .32f, TactileWidth = .3f;               // From the building side.
    private const float ManholePitch = 42f, ManholeLane = 1.6f;                // ManholeLane is from the curb.
    private const float MaxGroundDifference = .45f;                            // Higher roads are bridges, which have no sewer.

    /// <param name="left">Ranges of the spline with a sidewalk on the left; right likewise.</param>
    internal static void Attach(GameObject body, SplineComputer spline, PathSummary path, float width, float sidewalkWidth,
        List<Vector2> left, List<Vector2> right, double from, double to)
    {
        string own = $"{PathParts.Folder(path)}/sidewalk", shared = $"Models/Paths/p{path.path_type}/sidewalk";
        if (AssetPackStore.UsesPack(own) || AssetPackStore.UsesPack(shared)) return;
        var prefab = PathDrawContext.ResolvePrefab(own, shared, out _);
        var model = prefab != null ? prefab.GetComponent<MeshFilter>()?.sharedMesh : null;
        if (model == null) return;

        float tile = Mathf.Min(model.bounds.size.z, PathDrawContext.AdaptiveTileLength > 0f ? PathDrawContext.AdaptiveTileLength : 1f);
        float walkHeight = RoadEquipmentGenerator.SurfaceHeightAt(model, WalkAt, out _) + Lift;
        float kerbHeight = RoadEquipmentGenerator.SurfaceHeightAt(model, KerbTopAt, out _) + Lift;
        float length = spline.CalculateLength();
        Matrix4x4 toLocal = body.transform.worldToLocalMatrix;
        var mesh = new GroundMesh(GroundModels.Street);
        foreach (int side in new[] { -1, 1 })
            foreach (var range in side < 0 ? left : right)
            {
                double a = Math.Max(from, range.x), b = Math.Min(to, range.y);
                if (b <= a) continue;
                int count = Mathf.Max(1, Mathf.RoundToInt(length * (float)(b - a) / tile));
                Sidewalk(mesh, spline, side, width * .5f - sidewalkWidth, sidewalkWidth, kerbHeight, walkHeight, a, b, count, toLocal);
            }
        Manholes(mesh, spline, path.path_id, width * .5f - sidewalkWidth - ManholeLane, length, from, to, toLocal);

        var view = GroundAssembly.Create(body.transform, "StreetDetail");
        mesh.Join();
        mesh.Create("Paving", view, false);
        view.gameObject.SetActive(true);
    }

    private static void Sidewalk(GroundMesh mesh, SplineComputer spline, int side, float curb, float width, float kerbHeight, float walkHeight,
        double from, double to, int count, Matrix4x4 toLocal)
    {
        float kerb = width * KerbShare, drop = kerbHeight - RoadPartHeights.BODY_ABOVE_SPLINE;
        float strip = width - TactileInset - TactileWidth;
        var kerbMaterial = GroundModels.Street(GroundModels.Surface("kerb").material);
        var paving = GroundModels.Surface("pavers");
        var tactile = GroundModels.Surface("tactile_bar");
        SplineSample last = default;
        float distance = 0f;
        for (int i = 0; i <= count; i++)
        {
            SplineSample sample = spline.Evaluate(from + (to - from) * i / count);
            if (i > 0)
            {
                float next = distance + Vector3.Distance(last.position, sample.position);
                // across is measured from the curb face toward the buildings, and texture coordinates from it and along the road.
                void Band(float inner, float outer, float innerHeight, float outerHeight, Func<float, float, Vector2> texture, Material material)
                {
                    Vector3 At(SplineSample at, float across, float height)
                        => toLocal.MultiplyPoint3x4(at.position + Vector3.Cross(Vector3.up, at.forward).normalized * (side * (curb + across)) + Vector3.up * height);
                    SplineSample near = side < 0 ? sample : last, far = side < 0 ? last : sample;
                    float nearAt = side < 0 ? next : distance, farAt = side < 0 ? distance : next;
                    mesh.Quad(At(far, inner, innerHeight), At(near, inner, innerHeight), At(near, outer, outerHeight), At(far, outer, outerHeight),
                        texture(farAt, inner), texture(nearAt, inner), texture(nearAt, outer), texture(farAt, outer), material);
                }
                Band(0f, kerb, kerbHeight, kerbHeight, (s, t) => new Vector2(s / KerbLength, 1f - (kerb - t) / KerbSection), kerbMaterial);
                Band(-Lift, -Lift + .001f, RoadPartHeights.BODY_ABOVE_SPLINE, kerbHeight,
                    (s, t) => new Vector2(s / KerbLength, t < -Lift + .0005f ? 1f - (kerb + drop) / KerbSection : 1f - kerb / KerbSection), kerbMaterial);
                Band(kerb, width, walkHeight, walkHeight, (s, t) => paving.origin + paving.right * s + paving.up * (width - t), GroundModels.Street(paving.material));
                if (strip > kerb)
                    Band(strip, strip + TactileWidth, walkHeight + Lift, walkHeight + Lift, (s, t) => tactile.origin + tactile.right * s + tactile.up * (t - strip),
                        GroundModels.Street(tactile.material));
                distance = next;
            }
            last = sample;
        }
    }

    private static void Manholes(GroundMesh mesh, SplineComputer spline, int seed, float lateral, float length, double from, double to, Matrix4x4 toLocal)
    {
        var cover = GroundModels.Part("item/manhole");
        for (int i = 0; ; i++)
        {
            // Spread within each interval by the golden ratio, different for every road.
            float at = (i + .2f + .6f * Mathf.Repeat((i + seed) * .618034f, 1f)) * ManholePitch;
            if (at >= length) return;
            double percent = at / length;
            if (percent < from || percent >= to) continue;
            SplineSample sample = spline.Evaluate(percent);
            float side = (i + seed) % 2 == 0 ? 1f : -1f;
            Vector3 position = sample.position + Vector3.Cross(Vector3.up, sample.forward).normalized * (side * lateral)
                + Vector3.up * RoadPartHeights.BODY_ABOVE_SPLINE;
            if (Mathf.Abs(position.y - Utils.GetGroundHeight(position)) > MaxGroundDifference) continue;
            mesh.Add(cover, toLocal * Matrix4x4.TRS(position, Quaternion.LookRotation(sample.forward), Vector3.one));
        }
    }
}
