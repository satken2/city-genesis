using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Placements of one mesh drawn together by GPU instancing. They spread too far for buildings to hide them all at once, so each is judged by itself:
/// those hidden (<see cref="StreetOcclusion"/>) are kept at the end, where they still cast their shadows.
/// </summary>
public sealed class InstanceSet
{
    private readonly Matrix4x4[] matrices;
    private readonly Vector4[] footings;
    private int version = -1, seen;

    public readonly Bounds bounds;
    public int Count => matrices.Length;

    /// <param name="matrices">Owned by the set from here on, which reorders them.</param>
    public InstanceSet(Matrix4x4[] matrices, Bounds mesh)
    {
        this.matrices = matrices;
        footings = new Vector4[matrices.Length];
        for (int i = 0; i < matrices.Length; i++)
        {
            Bounds placed = Utils.TransformBounds(mesh, matrices[i]);
            footings[i] = StreetOcclusion.Footing(placed);
            if (i == 0) bounds = placed; else bounds.Encapsulate(placed);
        }
    }

    /// <summary>Submit the placements. Pass inView false when only their shadows reach into the view. Returns the number of draw calls and of submitted placements.</summary>
    public (int calls, int instances) Draw(RenderParams parameters, Mesh mesh, int submesh, bool inView)
    {
        int shown = inView ? CountSeen() : Count, hidden = Count - shown;
        bool shadows = parameters.shadowCastingMode != ShadowCastingMode.Off;
        StreetOcclusion.HiddenInstances += hidden;
        int calls = 0;
        if (shown > 0)
        {
            Graphics.RenderMeshInstanced(parameters, mesh, submesh, matrices, shown);
            calls++;
        }
        if (hidden > 0 && shadows)
        {
            parameters.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            Graphics.RenderMeshInstanced(parameters, mesh, submesh, matrices, hidden, shown);
            calls++;
        }
        return (calls, shadows ? Count : shown);
    }

    private int CountSeen()
    {
        if (version == StreetOcclusion.Version) return seen;
        version = StreetOcclusion.Version;
        seen = Count;
        if (!StreetOcclusion.Active) return seen;
        for (int i = 0; i < seen;)
        {
            if (!StreetOcclusion.Hides(footings[i])) { i++; continue; }
            seen--;
            (matrices[i], matrices[seen]) = (matrices[seen], matrices[i]);
            (footings[i], footings[seen]) = (footings[seen], footings[i]);
        }
        return seen;
    }
}
