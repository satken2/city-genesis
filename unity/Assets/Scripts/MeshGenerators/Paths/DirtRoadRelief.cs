using System.Collections.Generic;
using Dreamteck.Splines;
using UnityEngine;

/// <summary>
/// Shape of an unpaved road seen close up: wheel ruts worn into it, and a swell over the whole surface. The model is flat and finely divided; the shape is added here
/// because it has to run out toward the ends of the road, where the flat surface of the intersection begins.
/// </summary>
internal static class DirtRoadRelief
{
    private const float RutAt = .25f;                       // From the centerline, as a fraction of the road's width. Same as in PathDirt.hlsl.
    private const float RutDepth = .042f, RutWidth = .21f;
    private const float EndRun = 1.8f;                      // Same as the fade of the wheel tracks in PathDirt.hlsl.
    private const float Probe = .06f;

    /// <summary>Height added to the road surface (m).</summary>
    /// <param name="across">From the centerline, positive to the right (m).</param>
    /// <param name="fromEnd">Distance along the road to its nearer end (m).</param>
    internal static float Height(float across, float width, float fromEnd, Vector3 world)
    {
        float rim = 1f - Mathf.Abs(across) / (width * .5f);
        if (rim <= 0f) return 0f;
        float rut = (Mathf.Abs(across) - width * RutAt) / RutWidth;
        float track = Mathf.Exp(-rut * rut);
        float swell = (Mathf.PerlinNoise(world.x * .55f, world.z * .55f) - .5f) * .024f + (Mathf.PerlinNoise(world.x * 1.9f + 7f, world.z * 1.9f) - .5f) * .014f;
        float hole = Mathf.SmoothStep(0f, .028f, Mathf.InverseLerp(.6f, .8f, Mathf.PerlinNoise(world.x * .31f + 31f, world.z * .31f)));
        return Mathf.SmoothStep(0f, 1f, fromEnd / EndRun) * Mathf.SmoothStep(0f, 1f, rim / .14f) * (swell - track * (RutDepth + hole));
    }

    /// <summary>Shape a built close-up surface. Expects the vertex data RoadPath gives to surfaces with a dirt shoulder: R=position across, A=0 at the outer edge, UV=(length, percent).</summary>
    internal static void Apply(MeshFilter filter, SplineComputer spline, float width)
    {
        var mesh = filter != null ? filter.sharedMesh : null;
        if (mesh == null) return;
        var vertices = mesh.vertices;
        var normals = mesh.normals;
        var colors = mesh.colors32;
        var uv = mesh.uv;
        if (colors.Length != vertices.Length || uv.Length != vertices.Length || normals.Length != vertices.Length) return;
        var toWorld = filter.transform.localToWorldMatrix;
        var toLocal = filter.transform.worldToLocalMatrix;
        var frames = new Dictionary<float, (Vector3 right, Vector3 forward)>();     // One per row of vertices.
        for (int i = 0; i < vertices.Length; i++)
        {
            if (colors[i].a == 0) continue;
            float length = uv[i].x, percent = uv[i].y;
            if (!frames.TryGetValue(percent, out var frame))
            {
                Vector3 forward = spline.Evaluate(percent).forward;
                frames[percent] = frame = (Vector3.Cross(Vector3.up, forward).normalized, forward);
            }
            float across = (colors[i].r / 255f - .5f) * width, along = length * percent;
            Vector3 world = toWorld.MultiplyPoint3x4(vertices[i]);
            float At(float side, float ahead) => Height(across + side, width, Mathf.Min(along + ahead, length - along - ahead), world + frame.right * side + frame.forward * ahead);
            float height = At(0f, 0f);
            Vector3 normal = toWorld.MultiplyVector(normals[i]) - frame.right * ((At(Probe, 0f) - At(-Probe, 0f)) / (2f * Probe))
                - frame.forward * ((At(0f, Probe) - At(0f, -Probe)) / (2f * Probe));
            vertices[i] = toLocal.MultiplyPoint3x4(world + Vector3.up * height);
            normals[i] = toLocal.MultiplyVector(normal).normalized;
        }
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.RecalculateBounds();
    }
}
