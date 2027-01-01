using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Ground on top of a close-up road where grass grows: lawns beside a walk, weeds between wheel tracks. The grass around the camera (GroundGrassField) otherwise
/// keeps off roads; it reads these strips for the height to stand on. Lives as long as the close-up drawing of the road.
/// </summary>
internal sealed class StreetGrass : MonoBehaviour
{
    private const float Spacing = .12f;                 // Below the cell size of the field, so that no cell inside a strip is missed.
    private static readonly HashSet<StreetGrass> active = new();

    /// <summary>The grass over this area has to be laid out again.</summary>
    internal static event Action<Rect> Changed;

    /// <summary>One crossing of a strip, from edge to edge.</summary>
    internal readonly struct Row
    {
        public readonly Vector3 From, To;
        public readonly bool Starts;                    // Not joined to the row before it.

        public Row(Vector3 from, Vector3 to, bool starts)
        {
            From = from;
            To = to;
            Starts = starts;
        }
    }

    private List<Row> rows;
    private Func<Vector3, float> amount;
    private Rect area;

    /// <param name="amount">Height of the grass at a point, as a multiple of wild grass. 0 for none.</param>
    internal static void Attach(Transform parent, List<Row> rows, Func<Vector3, float> amount)
    {
        if (rows.Count < 2) return;
        var go = new GameObject("StreetGrass");
        go.SetActive(false);
        go.transform.SetParent(parent, false);
        var grass = go.AddComponent<StreetGrass>();
        grass.rows = rows;
        grass.amount = amount;
        Vector3 min = rows[0].From, max = min;
        foreach (var row in rows)
        {
            min = Vector3.Min(min, Vector3.Min(row.From, row.To));
            max = Vector3.Max(max, Vector3.Max(row.From, row.To));
        }
        grass.area = Rect.MinMaxRect(min.x, min.z, max.x, max.z);
        go.SetActive(true);
    }

    private void OnEnable()
    {
        active.Add(this);
        Changed?.Invoke(area);
    }

    private void OnDisable()
    {
        active.Remove(this);
        Changed?.Invoke(area);
    }

    /// <summary>Visit points over the strips inside bounds, several per cell of the field.</summary>
    internal static void Paint(Rect bounds, Action<Vector3, float> paint)
    {
        foreach (var grass in active)
        {
            if (!grass.area.Overlaps(bounds)) continue;
            for (int i = 1; i < grass.rows.Count; i++)
            {
                Row a = grass.rows[i - 1], b = grass.rows[i];
                if (b.Starts || !bounds.Contains(new Vector2(b.From.x, b.From.z)) && !bounds.Contains(new Vector2(b.To.x, b.To.z))) continue;
                int along = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a.From, b.From) / Spacing));
                int across = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(b.From, b.To) / Spacing));
                for (int s = 0; s < along; s++)
                    for (int t = 0; t <= across; t++)
                    {
                        float u = (float)s / along, v = (float)t / across;
                        Vector3 point = Vector3.Lerp(Vector3.Lerp(a.From, b.From, u), Vector3.Lerp(a.To, b.To, u), v);
                        float height = grass.amount(point);
                        if (height > 0f) paint(point, height);
                    }
            }
        }
    }
}
