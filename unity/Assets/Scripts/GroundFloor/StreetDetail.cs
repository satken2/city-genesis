using System;
using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// What a close-up road adds for a viewer at eye height. Paved streets get manhole covers, and grass on the lawns of their sidewalks; unpaved roads get loose stones,
/// and weeds between the wheel tracks and along the edges. The paving itself comes from the road models, which use the same materials at every distance.
/// </summary>
internal static class StreetDetail
{
    private const string Lawn = "BD_GRASS";
    private const float ManholePitch = 42f, ManholeLane = 1.6f;                // ManholeLane is from the curb.
    private const float MaxGroundDifference = .45f;                            // Higher roads are bridges, which have no sewer and no soil.
    private const float RowSpacing = .5f;
    private const float StonePatch = 2f;                                       // Length of the stones model.
    private const float WeedCenter = .34f, VergeFrom = 1.3f, VergeWidth = 1.2f; // Half width between the tracks; extent of the edges from the centerline of a 3 m road.

    /// <param name="left">Ranges of the spline with a sidewalk on the left; right likewise. Null without sidewalks.</param>
    internal static void Attach(GameObject body, SplineComputer spline, PathSummary path, float width, float sidewalkWidth, Material surface,
        List<Vector2> left, List<Vector2> right, double from, double to)
    {
        float length = spline.CalculateLength();
        if (RoadPath.HasDirtShoulder(surface))
        {
            Stones(body, spline, path, width, length, from, to);
            Weeds(body, spline, width, length, from, to);
        }
        if (sidewalkWidth <= 0f) return;
        Manholes(body, spline, path.path_id, width * .5f - sidewalkWidth - ManholeLane, length, from, to);
        foreach (var strip in RoadEquipmentGenerator.SidewalkStrips(path))
        {
            if (strip.Material == null || strip.Material.name != Lawn) continue;
            float curb = width * .5f - sidewalkWidth, inner = curb + sidewalkWidth * strip.From, outer = curb + sidewalkWidth * strip.To;
            var rows = new List<StreetGrass.Row>();
            foreach (int side in new[] { -1, 1 })
                foreach (var range in side < 0 ? left : right)
                    Rows(rows, spline, length, Math.Max(from, range.x), Math.Min(to, range.y), side * inner, side * outer, strip.Height);
            StreetGrass.Attach(body.transform, rows, Mown);
        }
    }

    /// <summary>A lawn cut to a few centimeters.</summary>
    private static float Mown(Vector3 point) => .15f + .08f * Mathf.PerlinNoise(point.x * .9f, point.z * .9f);

    /// <summary>Weeds stand in clumps.</summary>
    private static float Wild(Vector3 point)
    {
        float clump = Mathf.InverseLerp(.44f, .78f, Mathf.PerlinNoise(point.x * .42f + 17f, point.z * .42f) * .62f + Mathf.PerlinNoise(point.x * 2.1f, point.z * 2.1f + 5f) * .38f);
        return clump * .52f;
    }

    private static void Rows(List<StreetGrass.Row> rows, SplineComputer spline, float length, double from, double to, float inner, float outer, float height)
    {
        if (to <= from) return;
        int count = Mathf.Max(1, Mathf.CeilToInt((float)(to - from) * length / RowSpacing));
        bool joined = false;
        for (int i = 0; i <= count; i++)
        {
            var sample = spline.Evaluate(from + (to - from) * i / count);
            bool grounded = OnGround(sample.position);
            if (grounded) rows.Add(new StreetGrass.Row(At(sample, inner, height), At(sample, outer, height), !joined));
            joined = grounded;
        }
    }

    private static Vector3 At(SplineSample sample, float across, float height)
        => sample.position + Vector3.Cross(Vector3.up, sample.forward).normalized * across + Vector3.up * height;

    private static bool OnGround(Vector3 position)
        => Mathf.Abs(position.y + RoadPartHeights.BODY_ABOVE_SPLINE - Utils.GetGroundHeight(position)) <= MaxGroundDifference;

    private static void Weeds(GameObject body, SplineComputer spline, float width, float length, double from, double to)
    {
        float scale = width / 3f;
        void Strip(float inner, float outer, float innerHeight, float outerHeight)
        {
            var rows = new List<StreetGrass.Row>();
            int count = Mathf.Max(1, Mathf.CeilToInt((float)(to - from) * length / RowSpacing));
            for (int i = 0; i <= count; i++)
            {
                double percent = from + (to - from) * i / count;
                var sample = spline.Evaluate(percent);
                // The edges slope down to the ground beside the road.
                float drop = sample.position.y - Utils.GetGroundHeight(At(sample, outer, 0f));
                rows.Add(new StreetGrass.Row(At(sample, inner, innerHeight), At(sample, outer, outerHeight < 0f ? -drop : outerHeight), i == 0));
            }
            StreetGrass.Attach(body.transform, rows, Wild);
        }
        float top = RoadPartHeights.BODY_ABOVE_SPLINE;
        Strip(-WeedCenter * scale, WeedCenter * scale, top, top);
        Strip(-VergeFrom * scale, -(VergeFrom + VergeWidth) * scale, top, -1f);
        Strip(VergeFrom * scale, (VergeFrom + VergeWidth) * scale, top, -1f);
    }

    private static void Stones(GameObject body, SplineComputer spline, PathSummary path, float width, float length, double from, double to)
    {
        var part = GroundModels.Model($"{PathParts.Folder(path)}/stones");
        if (part == null) return;
        var mesh = new GroundMesh(RoadPath.GetOrCreateRoadMaterial);
        Matrix4x4 toLocal = body.transform.worldToLocalMatrix;
        int count = Mathf.Max(1, Mathf.RoundToInt((float)(to - from) * length / StonePatch));
        SplineSample end = spline.Evaluate(from);
        for (int i = 0; i < count; i++)
        {
            SplineSample start = end;
            end = spline.Evaluate(from + (to - from) * (i + 1) / count);
            Vector3 center = (start.position + end.position) * .5f, forward = Vector3.ProjectOnPlane(end.position - start.position, Vector3.up);
            if (!OnGround(center) || forward.sqrMagnitude < 1e-6f) continue;
            // Turned around at random, so the same stones do not line up.
            float turn = (StableSample<int>.Rank(center.x, center.z, path.path_id) & 1) == 0 ? 1f : -1f;
            Matrix4x4 place = Matrix4x4.TRS(center, Quaternion.LookRotation(forward * turn), Vector3.one);
            Matrix4x4 back = place.inverse;
            Vector3 a = start.position, b = end.position;
            Vector3 rightA = Vector3.Cross(Vector3.up, start.forward).normalized, rightB = Vector3.Cross(Vector3.up, end.forward).normalized;
            float first = (float)(from + (to - from) * i / count) * length, run = (float)(to - from) * length / count;
            mesh.Add(part, toLocal * place, v =>
            {
                float t = .5f + v.z * turn / StonePatch, across = v.x * turn;
                Vector3 point = Vector3.LerpUnclamped(a, b, t) + Vector3.LerpUnclamped(rightA, rightB, t) * across + Vector3.up * RoadPartHeights.BODY_ABOVE_SPLINE;
                float along = first + run * t, half = width * .5f;
                if (Mathf.Abs(across) <= half) point.y += DirtRoadRelief.Height(across, width, Mathf.Min(along, length - along), point);
                else point.y = Mathf.Lerp(point.y, Utils.GetGroundHeight(point), Mathf.Min(1f, (Mathf.Abs(across) - half) / (VergeWidth * width / 3f)));
                return back.MultiplyPoint3x4(point + Vector3.up * v.y);
            });
        }
        Finish(mesh, body, "Stones", true);
    }

    private static void Manholes(GameObject body, SplineComputer spline, int seed, float lateral, float length, double from, double to)
    {
        var cover = GroundModels.Part("item/manhole");
        var mesh = new GroundMesh(GroundModels.Street);
        Matrix4x4 toLocal = body.transform.worldToLocalMatrix;
        for (int i = 0; ; i++)
        {
            // Spread within each interval by the golden ratio, different for every road.
            float at = (i + .2f + .6f * Mathf.Repeat((i + seed) * .618034f, 1f)) * ManholePitch;
            if (at >= length) break;
            double percent = at / length;
            if (percent < from || percent >= to) continue;
            SplineSample sample = spline.Evaluate(percent);
            if (!OnGround(sample.position)) continue;
            float side = (i + seed) % 2 == 0 ? 1f : -1f;
            mesh.Add(cover, toLocal * Matrix4x4.TRS(At(sample, side * lateral, RoadPartHeights.BODY_ABOVE_SPLINE), Quaternion.LookRotation(sample.forward), Vector3.one));
        }
        Finish(mesh, body, "Manholes", false);
    }

    private static void Finish(GroundMesh mesh, GameObject body, string name, bool castShadows)
    {
        mesh.Join();
        if (mesh.Empty) return;
        var view = GroundAssembly.Create(body.transform, name);
        mesh.Create(name, view, castShadows);
        view.gameObject.SetActive(true);
    }
}
