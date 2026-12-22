using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>滑走路と接する空港ターミナルの間口。建物の表示LODや生成順序に依存しない。</summary>
internal static class RunwayAccess
{
    internal static List<RunwayLayout.Gate> Gates(PathSummary path)
    {
        var gates = new List<RunwayLayout.Gate>();
        var cache = CityDataCache.Instance;
        if (cache == null || !RunwayLayout.TryFrame(path, out var a, out var b)) return gates;
        var layout = new RunwayLayout(path.path_variant, path.width, Vector2.Distance(a, b));
        Vector2 axis = (b - a).normalized;
        float pad = layout.Half + Constants.RUNWAY_FACE_TOLERANCE;
        var bounds = Rect.MinMaxRect(Mathf.Min(a.x,b.x) - pad, Mathf.Min(a.y,b.y) - pad,
            Mathf.Max(a.x,b.x) + pad, Mathf.Max(a.y,b.y) + pad);
        foreach (var parcel in cache.ParcelsIn(bounds))
        {
            if (parcel.usage_id == Constants.VALUE_NONE || !cache.TryGetBuilding(parcel.usage_id, out var terminal)
                || terminal.variant != OpenSpaceLayout.AirportTerminal) continue;
            if (layout.Contact(parcel.GetPolygonArray(), a, axis, terminal.agent_id, out var gate)) gates.Add(gate);
        }
        gates.Sort((x, y) => x.From.CompareTo(y.From));
        return gates;
    }

    internal static string Key(PathSummary path)
    {
        var key = new System.Text.StringBuilder("|gates");
        foreach (var g in Gates(path))
            key.Append(':').Append(g.Agent).Append(':').Append(g.Side).Append(':').Append(g.From).Append(':').Append(g.To);
        return key.ToString();
    }

    // 建物の外構は中心からの相対座標で組み立てる。ワーカーへは接する辺だけを渡す。
    internal static (Vector2 a, Vector2 b)? Frontage(BuildingSummary terminal, Vector2[] site)
    {
        var cache = CityDataCache.Instance;
        if (cache == null || terminal.centerPointArray is not { Length: >= 2 } c || site.Length == 0) return null;
        Vector2 centre = new(c[0], c[1]), min = site[0], max = min;
        foreach (var p in site) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
        var bounds = Rect.MinMaxRect(centre.x + min.x - 5, centre.y + min.y - 5, centre.x + max.x + 5, centre.y + max.y + 5);
        (Vector2, Vector2)? frontage = null;
        float longest = 0;
        foreach (var path in cache.PathsIn(bounds))
        {
            if (path.path_type != Constants.PATH_RUNWAY || !RunwayLayout.TryFrame(path, out var a, out var b)) continue;
            float length = Vector2.Distance(a, b);
            if (length <= longest) continue;
            foreach (var gate in Gates(path))
            {
                if (gate.Agent != terminal.agent_id) continue;
                Vector2 u = (b - a).normalized;
                Vector2 edge = a - centre + new Vector2(u.y, -u.x) * (gate.Side * path.width * .5f);
                longest = length;
                frontage = (edge + u * gate.From, edge + u * gate.To);
                break;
            }
        }
        return frontage;
    }
}
