using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What stands around a building, read from the parts its shown object draws by instancing: the boards a name can be written on, and the ground still free.
/// The site is placed after the building itself, so names found once are kept while the building is replaced.
/// </summary>
internal static class GroundSiteParts
{
    public enum Board { Gate, Sign }

    private sealed class Found
    {
        public int count = -1;
        public List<(Matrix4x4 place, Board board)> names = new();
    }

    private const float Footing = .8f;                            // Share of a part's extent that counts as taken; the rest is foliage and overhang.
    private static readonly Dictionary<int, Found> found = new();

    public static void Clear() => found.Clear();

    /// <summary>Boards on the site of a building, placed local to it with their fronts toward +Z.</summary>
    public static IReadOnlyList<(Matrix4x4 place, Board board)> Names(int id, GameObject shown)
    {
        if (!found.TryGetValue(id, out var entry)) found[id] = entry = new Found();
        int count = shown.TryGetComponent(out InstancedPartMember member) ? member.instances.Count : 0;
        if (count == entry.count) return entry.names;
        entry.count = count;
        List<(Matrix4x4, Board)> names = null;
        for (int i = 0; i < count; i++)
        {
            string path = member.instances[i].path;
            if (path == null) continue;
            Board board;
            if (path.EndsWith("/gate", StringComparison.Ordinal)) board = Board.Gate;
            else if (path.EndsWith("/site_sign", StringComparison.Ordinal)) board = Board.Sign;
            else continue;
            (names ??= new()).Add((member.instances[i].local, board));
        }
        if (names != null) entry.names = names;
        return entry.names;
    }

    /// <summary>Whether nothing stands within radius of a place local to the building.</summary>
    public static bool IsFree(GameObject shown, Vector3 at, float radius)
    {
        if (shown == null || !shown.TryGetComponent(out InstancedPartMember member)) return true;
        foreach (var item in member.instances)
        {
            if (item.path == null) continue;
            Vector3 offset = (Vector3)item.local.GetColumn(3) - at;
            offset.y = 0f;
            var model = InstancedPartRenderer.GetModel(item.path);
            float taken = model != null ? Mathf.Max(model.layout.extents.x, model.layout.extents.z) * item.local.lossyScale.x * Footing : 0f;
            if (offset.sqrMagnitude < (radius + taken) * (radius + taken)) return false;
        }
        return true;
    }
}
