using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The line traffic takes around what stands along the curbs of one road. Traffic keeps its lane elsewhere, moves out before the first
/// parked vehicle of a row, and returns after the last. Built only when what stands there changes and never modified afterwards;
/// cars, buses, and people walking on the carriageway share it. Distances and lateral positions follow the path geometry (start -> end, right positive).
/// </summary>
public sealed class CurbsideObstacles
{
    public const float Ramp = 10f;               // Distance traffic takes to move out before a row, and to return after it.
    private const float Reach = 2.5f;            // Half the length of a passing car, which must be clear of the row before its center is.
    private const float Clearance = .3f;
    private const float ShortestReturn = 4f;     // Rows with less open road than this between their ramps count as one, so traffic does not weave.

    public readonly struct Standing
    {
        public readonly int Side;
        public readonly float From, To, Inner;   // Inner: distance from the centerline to the side facing traffic.
        public Standing(int side, float from, float to, float inner) { Side = side; From = from; To = to; Inner = inner; }
    }

    private readonly List<Standing> rows = new();
    private readonly float outer, divider;
    public int Count => rows.Count;

    public CurbsideObstacles(List<Standing> vehicles, float outer, float divider)
    {
        this.outer = outer;
        this.divider = divider;
        vehicles.Sort((a, b) => a.Side != b.Side ? a.Side.CompareTo(b.Side) : a.From.CompareTo(b.From));
        foreach (var v in vehicles)
        {
            float from = v.From - Reach, to = v.To + Reach, inner = v.Inner - Clearance;
            var last = rows.Count > 0 ? rows[rows.Count - 1] : default;
            if (last.Side == v.Side && from - last.To < 2 * Ramp + ShortestReturn)
                rows[rows.Count - 1] = new Standing(v.Side, last.From, Mathf.Max(last.To, to), Mathf.Min(last.Inner, inner));
            else rows.Add(new Standing(v.Side, from, to, inner));
        }
    }

    /// <summary>Lateral position at distance s for a body that would otherwise run at lateral.</summary>
    public float Avoid(float s, float lateral, float halfWidth)
    {
        foreach (var row in rows)
        {
            float along = Mathf.Min(s - row.From, row.To - s) + Ramp;
            if (along <= 0) continue;
            // Never pushed off the far edge of the road or across a divider.
            float limit = Mathf.Max(row.Inner - halfWidth, divider > 0 ? divider * .5f + halfWidth : halfWidth - outer);
            if (lateral * row.Side > limit) lateral = Mathf.Lerp(lateral, limit * row.Side, Mathf.SmoothStep(0, 1, along / Ramp));
        }
        return lateral;
    }

    /// <summary>
    /// The next row whose stretch, including the ramps, the body has not left, in distances measured in its direction of travel. room is the width
    /// left for both directions, to which verge adds what a vehicle may use beyond the far edge.
    /// </summary>
    public bool TryAhead(float rear, float length, bool forward, float verge, out int index, out int side, out float enter, out float room)
    {
        index = -1; side = 0; enter = float.PositiveInfinity; room = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            float from = (forward ? row.From : length - row.To) - Ramp, to = (forward ? row.To : length - row.From) + Ramp;
            if (to <= rear || from >= enter) continue;
            index = i; side = row.Side; enter = from; room = row.Inner + outer + verge;
        }
        return index >= 0;
    }
}
