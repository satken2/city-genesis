using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// How high the buildings around an eye near the ground hide what stands behind them, for every horizontal direction.
/// Buildings are solid from the ground up, so a direction needs only the distance of a building and the slope up to its top:
/// everything farther away and below that slope is hidden. Turning the head changes nothing, so only moving the eye needs a new skyline.
/// Errs toward visible: a direction counts as hidden only where buildings cover the whole of its width.
/// </summary>
public sealed class Skyline
{
    private const int Directions = 1024;                  // A power of two. About 0.6m wide at 100m.
    private const int Steps = 8;                          // Ever higher buildings kept behind each other in one direction.
    private const float PerTurn = Directions / 4f;        // Turn() goes from 0 to 4.

    private static readonly Vector2[] edges = Edges();    // Rays between the directions: direction i lies between edge i and the next.

    private readonly float[] distances = new float[Directions * Steps], slopes = new float[Directions * Steps];
    private readonly int[] counts = new int[Directions];
    private Vector2 eye;
    private float eyeHeight;

    // Where the outline being added crosses each edge.
    private readonly float[] near = new float[Directions], far = new float[Directions];
    private readonly int[] owners = new int[Directions], crossings = new int[Directions];
    private readonly List<int> crossed = new();
    private int owner;

    public void Begin(Vector3 position)
    {
        eye = new Vector2(position.x, position.z);
        eyeHeight = position.y;
        Array.Clear(counts, 0, counts.Length);
    }

    /// <summary>Add a building by its outline (world XZ) and the height of its top. One around the eye hides nothing.</summary>
    public void Add(Vector2[] outline, float top)
    {
        owner++;
        crossed.Clear();
        for (int i = 0; i < outline.Length; i++)
        {
            Vector2 a = outline[i] - eye, b = outline[(i + 1) % outline.Length] - eye;
            float cross = a.x * b.y - a.y * b.x;
            if (Mathf.Abs(cross) < 1e-5f) continue;
            // Half-open, so that an edge through a corner of the outline crosses it once.
            int from = Mathf.CeilToInt(Turn(cross > 0f ? a : b) * PerTurn), to = Mathf.CeilToInt(Turn(cross > 0f ? b : a) * PerTurn);
            if (to < from) to += Directions;
            // A side never spans half a turn. Rounding makes one seen end-on look like a full turn.
            if (to - from > Directions / 2) continue;
            Vector2 side = b - a;
            for (int k = from; k < to; k++)
            {
                int edge = k & (Directions - 1);
                float distance = cross / (edges[edge].x * side.y - edges[edge].y * side.x);
                if (owners[edge] != owner)
                {
                    owners[edge] = owner;
                    crossings[edge] = 1;
                    near[edge] = far[edge] = distance;
                    crossed.Add(edge);
                    continue;
                }
                crossings[edge]++;
                near[edge] = Mathf.Min(near[edge], distance);
                far[edge] = Mathf.Max(far[edge], distance);
            }
        }
        foreach (int edge in crossed)
            if ((crossings[edge] & 1) != 0) return;

        float rise = top - eyeHeight;
        foreach (int edge in crossed)
        {
            int next = (edge + 1) & (Directions - 1);
            if (owners[next] != owner) continue;
            // The front wall stops a view rising to the top; one going down over a lower building has to clear its far side.
            if (rise > 0f)
            {
                float distance = Mathf.Max(near[edge], near[next]);
                Insert(edge, distance, rise / distance);
            }
            else Insert(edge, Mathf.Max(far[edge], far[next]), rise / Mathf.Min(far[edge], far[next]));
        }
    }

    /// <summary>Keep the steps of a direction rising with the distance. A lower building behind a higher one adds nothing.</summary>
    private void Insert(int direction, float distance, float slope)
    {
        int first = direction * Steps, count = counts[direction], at = 0;
        for (; at < count && distances[first + at] <= distance; at++)
            if (slopes[first + at] >= slope) return;
        int keep = at;
        while (keep < count && slopes[first + keep] <= slope) keep++;
        if (keep == at && count == Steps)
        {
            if (at == Steps) return;
            count--;
        }
        int moved = count - keep;
        Array.Copy(distances, first + keep, distances, first + at + 1, moved);
        Array.Copy(slopes, first + keep, slopes, first + at + 1, moved);
        distances[first + at] = distance;
        slopes[first + at] = slope;
        counts[direction] = at + 1 + moved;
    }

    /// <summary>Whether buildings hide all of an upright cylinder that reaches up to top.</summary>
    public bool Hides(float x, float z, float radius, float top)
    {
        float dx = x - eye.x, dz = z - eye.y, squared = dx * dx + dz * dz;
        if (squared <= radius * radius) return false;
        float distance = Mathf.Sqrt(squared), nearest = distance - radius, rise = top - eyeHeight;
        float slope = rise / (rise > 0f ? nearest : distance + radius);
        float sin = radius / distance, cos = Mathf.Sqrt(Mathf.Max(0f, 1f - sin * sin));
        int from = (int)(Turn(new Vector2(dx * cos + dz * sin, dz * cos - dx * sin)) * PerTurn);
        int to = (int)(Turn(new Vector2(dx * cos - dz * sin, dz * cos + dx * sin)) * PerTurn);
        if (to < from) to += Directions;
        for (int k = from; k <= to; k++)
        {
            int direction = k & (Directions - 1), first = direction * Steps, step = first + counts[direction] - 1;
            while (step >= first && distances[step] > nearest) step--;
            if (step < first || slopes[step] < slope) return false;
        }
        return true;
    }

    /// <summary>Direction as a number growing counterclockwise from 0 to 4, one per quadrant. Uneven within a quadrant, but without trigonometry.</summary>
    private static float Turn(Vector2 d)
    {
        if (d.y >= 0f) return d.x >= 0f ? d.y / (d.x + d.y) : 1f - d.x / (d.y - d.x);
        return d.x < 0f ? 2f + d.y / (d.x + d.y) : 3f + d.x / (d.x - d.y);
    }

    private static Vector2[] Edges()
    {
        var result = new Vector2[Directions];
        for (int i = 0; i < Directions; i++)
        {
            float turn = i / PerTurn, part = turn - (int)turn;
            result[i] = ((int)turn switch
            {
                0 => new Vector2(1f - part, part),
                1 => new Vector2(-part, 1f - part),
                2 => new Vector2(part - 1f, -part),
                _ => new Vector2(part, part - 1f),
            }).normalized;
        }
        return result;
    }
}
