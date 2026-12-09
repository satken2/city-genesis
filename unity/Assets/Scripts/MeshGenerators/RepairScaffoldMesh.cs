using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Scaffolding around what is under repair (buildings, and the piers and girders of elevated paths).
/// Kept to what reads from the standard viewpoint tens of meters up: each standard is one prism over the whole height, and each
/// deck is one plate that passes through whatever stands inside it. Construction-site scaffolding parts are not tiled here,
/// because one part per span and level costs thousands of vertices on a structure that only needs to read as "under repair".
/// Submesh 0 is the pipes (standards, rails) and submesh 1 the decks; materials come from <see cref="TryGetMaterials"/>.
/// </summary>
public sealed class RepairScaffoldMesh
{
    /// <summary>How far the decks reach outside the structure (m).</summary>
    public const float Reach = 1.2f;
    /// <summary>How far the standards rise above the top of the structure (m).</summary>
    public const float Overrun = 1f;

    private const float StandardSpacing = 1.8f;
    private const float StandardSide = 0.1f;   // Thicker than a real pipe so the line survives from afar.
    private const float RailHeight = 1f;
    private const float RailBand = 0.1f;
    private const string MaterialPart = "scaffold-top-wall";

    private readonly List<Vector3> vertices = new List<Vector3>();
    private readonly List<Vector3> normals = new List<Vector3>();
    private readonly List<int> pipes = new List<int>();
    private readonly List<int> decks = new List<int>();

    public bool IsEmpty => vertices.Count == 0;

    /// <summary>
    /// Pipe and deck materials of the construction scaffolding's top ring, so both kinds of scaffolding share their look.
    /// False if the part is missing (callers skip the scaffolding, like other optional site parts).
    /// </summary>
    public static bool TryGetMaterials(out Material pipe, out Material deck)
    {
        pipe = deck = null;
        Material[] materials = BuildingMeshUtils.GetModuleMaterials(BuildingMeshUtils.GetCommonPart(MaterialPart));
        if (materials == null) return false;
        foreach (Material material in materials)
        {
            if (material == null) continue;
            if (material.name.Contains("PIPE")) pipe = material;
            else if (deck == null) deck = material;
        }
        pipe = pipe ?? deck;
        deck = deck ?? pipe;
        return pipe != null;
    }

    /// <summary>
    /// Scaffolding around a closed outline (XZ relative to origin; Y values are in origin's frame): standards along the outline
    /// from bottomY to topY, one deck per entry of deckYs filling the outline, and a rail above each deck edge if rails is set.
    /// Standards stand at the outline's vertices and along its edges no farther apart than standardSpacing.
    /// </summary>
    public void AddRing(Vector2[] outline, Vector3 origin, float bottomY, float topY, IReadOnlyList<float> deckYs, bool rails,
        float standardSpacing = StandardSpacing)
    {
        if (outline == null || outline.Length < 3 || topY <= bottomY) return;
        for (int i = 0; i < outline.Length; i++)
        {
            Vector2 a = outline[i], b = outline[(i + 1) % outline.Length];
            int spans = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / standardSpacing));
            for (int s = 0; s < spans; s++)
            {
                Vector2 p = Vector2.Lerp(a, b, (float)s / spans);
                AddStandard(origin + new Vector3(p.x, bottomY, p.y), origin.y + topY);
            }
        }
        if (deckYs == null) return;
        List<int> triangles = BuildingMeshBuilder.TriangulateOrFan(outline);
        foreach (float deckY in deckYs)
        {
            int first = vertices.Count;
            for (int face = 0; face < 2; face++)
            {
                foreach (Vector2 p in outline)
                {
                    vertices.Add(origin + new Vector3(p.x, deckY, p.y));
                    normals.Add(face == 0 ? Vector3.up : Vector3.down);
                }
            }
            for (int t = 0; t + 2 < triangles.Count; t += 3)
            {
                AddTriangle(decks, first + triangles[t], first + triangles[t + 1], first + triangles[t + 2], Vector3.up);
                AddTriangle(decks, first + outline.Length + triangles[t], first + outline.Length + triangles[t + 1],
                    first + outline.Length + triangles[t + 2], Vector3.down);
            }
            if (!rails) continue;
            for (int i = 0; i < outline.Length; i++)
            {
                Vector2 a = outline[i], b = outline[(i + 1) % outline.Length];
                AddRail(origin + new Vector3(a.x, deckY, a.y), origin + new Vector3(b.x, deckY, b.y));
            }
        }
    }

    /// <summary>
    /// A deck hung along a line: one plate between the left and right edges (matching points along the line), with a rail above
    /// each edge.
    /// </summary>
    public void AddHangingDeck(IReadOnlyList<Vector3> left, IReadOnlyList<Vector3> right)
    {
        if (left == null || right == null || left.Count != right.Count || left.Count < 2) return;
        int first = vertices.Count;
        for (int face = 0; face < 2; face++)
        {
            for (int i = 0; i < left.Count; i++)
            {
                vertices.Add(left[i]);
                vertices.Add(right[i]);
                normals.Add(face == 0 ? Vector3.up : Vector3.down);
                normals.Add(face == 0 ? Vector3.up : Vector3.down);
            }
        }
        int offset = left.Count * 2;
        for (int i = 0; i + 1 < left.Count; i++)
        {
            int a = first + i * 2;
            AddTriangle(decks, a, a + 1, a + 2, Vector3.up);
            AddTriangle(decks, a + 1, a + 3, a + 2, Vector3.up);
            AddTriangle(decks, offset + a, offset + a + 1, offset + a + 2, Vector3.down);
            AddTriangle(decks, offset + a + 1, offset + a + 3, offset + a + 2, Vector3.down);
            AddRail(left[i], left[i + 1]);
            AddRail(right[i], right[i + 1]);
        }
    }

    /// <summary>One standard: a square prism without caps from foot up to topY (same frame as foot).</summary>
    public void AddStandard(Vector3 foot, float topY)
    {
        if (topY <= foot.y) return;
        int first = vertices.Count;
        float half = StandardSide * 0.5f;
        for (int level = 0; level < 2; level++)
        {
            for (int corner = 0; corner < 4; corner++)
            {
                var direction = new Vector3(corner == 0 || corner == 3 ? -1f : 1f, 0f, corner < 2 ? -1f : 1f);
                vertices.Add(new Vector3(foot.x + direction.x * half, level == 0 ? foot.y : topY, foot.z + direction.z * half));
                normals.Add(direction.normalized);
            }
        }
        for (int corner = 0; corner < 4; corner++)
        {
            int next = (corner + 1) % 4;
            Vector3 outward = normals[first + corner] + normals[first + next];
            AddTriangle(pipes, first + corner, first + next, first + 4 + corner, outward);
            AddTriangle(pipes, first + next, first + 4 + next, first + 4 + corner, outward);
        }
    }

    /// <summary>
    /// One rail above a deck edge from a to b: a band visible from both sides. Its vertices are shared by both faces, which is
    /// enough for a band this thin.
    /// </summary>
    private void AddRail(Vector3 a, Vector3 b)
    {
        Vector3 along = b - a;
        Vector3 side = Vector3.Cross(Vector3.up, along);
        if (side.sqrMagnitude < 1e-8f) return;
        side.Normalize();
        int first = vertices.Count;
        vertices.Add(a + Vector3.up * RailHeight);
        vertices.Add(b + Vector3.up * RailHeight);
        vertices.Add(b + Vector3.up * (RailHeight + RailBand));
        vertices.Add(a + Vector3.up * (RailHeight + RailBand));
        for (int i = 0; i < 4; i++) normals.Add(side);
        foreach (Vector3 facing in new[] { side, -side })
        {
            AddTriangle(pipes, first, first + 1, first + 2, facing);
            AddTriangle(pipes, first, first + 2, first + 3, facing);
        }
    }

    /// <summary>Add a triangle wound so that its front faces along facing.</summary>
    private void AddTriangle(List<int> triangles, int a, int b, int c, Vector3 facing)
    {
        bool front = Vector3.Dot(Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]), facing) >= 0f;
        triangles.Add(a);
        triangles.Add(front ? b : c);
        triangles.Add(front ? c : b);
    }

    /// <summary>The mesh (owned by the caller): submesh 0 pipes, submesh 1 decks.</summary>
    public Mesh Build()
    {
        var mesh = new Mesh { name = "RepairScaffold", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, new Vector2[vertices.Count]);
        mesh.subMeshCount = 2;
        mesh.SetTriangles(pipes, 0);
        mesh.SetTriangles(decks, 1);
        mesh.RecalculateBounds();
        return mesh;
    }
}
