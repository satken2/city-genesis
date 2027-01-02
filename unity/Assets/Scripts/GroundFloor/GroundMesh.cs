using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>A doorway left out of what is placed: everything between two positions along right from origin, up to a height.</summary>
public readonly struct GroundCut
{
    public readonly Vector3 origin, right;
    public readonly float from, to, top;

    public GroundCut(Vector3 origin, Vector3 right, float from, float to, float top)
    {
        this.origin = origin;
        this.right = right;
        this.from = from;
        this.to = to;
        this.top = top;
    }

    public float Along(Vector3 p) => Vector3.Dot(p - origin, right);
}

/// <summary>
/// Collects placed parts and flat faces and joins them into one mesh with a submesh per material. Adding and Create run on the main thread;
/// Join, which does the heavy part, touches no Unity object and may run on another.
/// </summary>
public sealed class GroundMesh
{
    private readonly struct Placement
    {
        public readonly GroundPart part;
        public readonly Matrix4x4 place;
        public readonly Func<Vector3, Vector3> fit;
        public readonly GroundCut? cut;
        public readonly int[] slots;

        public Placement(GroundPart part, Matrix4x4 place, Func<Vector3, Vector3> fit, GroundCut? cut, int[] slots)
        {
            this.cut = cut;
            this.part = part;
            this.place = place;
            this.fit = fit;
            this.slots = slots;
        }
    }

    private readonly Func<Material, Material> resolve;
    private readonly List<Placement> placements = new();
    private readonly List<Material> materials = new();
    private readonly List<List<int>> triangles = new();
    private readonly Dictionary<Material, int> slotOf = new();
    private readonly List<Vector3> vertices = new(), normals = new();
    private readonly List<Vector4> tangents = new();
    private readonly List<Vector2> uv = new();
    private readonly List<Color32> colors = new();                // Reaches as far as the last part that has colors; white from there on.

    /// <param name="resolve">Material drawn for a material of the parts and surfaces.</param>
    public GroundMesh(Func<Material, Material> resolve) => this.resolve = resolve;

    public Material Resolve(Material material) => resolve(material);

    private int Slot(Material material)
    {
        if (slotOf.TryGetValue(material, out int slot)) return slot;
        slotOf[material] = slot = materials.Count;
        materials.Add(material);
        triangles.Add(new List<int>());
        return slot;
    }

    /// <param name="fit">Reshapes the part in its own coordinates before it is placed.</param>
    /// <param name="cut">Doorway left out of the part once it is placed.</param>
    public void Add(GroundPart part, Matrix4x4 place, Func<Vector3, Vector3> fit = null, GroundCut? cut = null)
    {
        if (part == null) return;
        var slots = new int[part.triangles.Length];
        for (int i = 0; i < slots.Length; i++) slots[i] = Slot(resolve(part.materials[Mathf.Min(i, part.materials.Length - 1)]));
        placements.Add(new Placement(part, place, fit, cut, slots));
    }

    /// <summary>A rectangle seen with u to the right and v upward. Texture coordinates follow the surface at 1 m per unit.</summary>
    public void Face(Vector3 corner, Vector3 u, Vector3 v, GroundSurface surface)
        => Face(corner, u, v, resolve(surface.material), surface.origin, surface.right * u.magnitude, surface.up * v.magnitude);

    /// <summary>A rectangle showing the whole texture of material, which is used as it is.</summary>
    public void Picture(Vector3 corner, Vector3 u, Vector3 v, Material material) => Face(corner, u, v, material, Vector2.zero, Vector2.right, Vector2.up);

    private void Face(Vector3 corner, Vector3 u, Vector3 v, Material material, Vector2 at, Vector2 alongU, Vector2 alongV)
        => Quad(corner, corner + u, corner + u + v, corner + v, at, at + alongU, at + alongU + alongV, at + alongV, material);

    /// <summary>Four corners counterclockwise from the lower left as seen, with their texture coordinates.</summary>
    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD, Material material)
    {
        int first = vertices.Count;
        Vector3 normal = Vector3.Cross(d - a, b - a).normalized;
        Vector4 tangent = (b - a).normalized;
        tangent.w = -1f;
        vertices.Add(a); uv.Add(uvA);
        vertices.Add(d); uv.Add(uvD);
        vertices.Add(c); uv.Add(uvC);
        vertices.Add(b); uv.Add(uvB);
        for (int i = 0; i < 4; i++) { normals.Add(normal); tangents.Add(tangent); }
        triangles[Slot(material)].AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
    }

    /// <summary>A box with its center at the middle of the given half axes, which must be right-up-toward the viewer.</summary>
    public void Box(Vector3 center, Vector3 right, Vector3 up, Vector3 toward, GroundSurface surface)
    {
        Face(center - right - up + toward, right * 2f, up * 2f, surface);
        Face(center + right - up - toward, right * -2f, up * 2f, surface);
        Face(center - right - up - toward, toward * 2f, up * 2f, surface);
        Face(center + right - up + toward, toward * -2f, up * 2f, surface);
        Face(center - right + up + toward, right * 2f, toward * -2f, surface);
        Face(center - right - up - toward, right * 2f, toward * 2f, surface);
    }

    /// <summary>A square bar between two points.</summary>
    public void Bar(Vector3 a, Vector3 b, float half, GroundSurface surface)
    {
        Vector3 along = (b - a) * .5f, direction = along.normalized;
        Vector3 up = Mathf.Abs(direction.y) > .99f ? Vector3.right : Vector3.up;
        Vector3 toward = Vector3.Cross(up, direction).normalized;
        up = Vector3.Cross(direction, toward);
        Box((a + b) * .5f, along, up * half, toward * half, surface);
    }

    public void Join()
    {
        foreach (var p in placements)
        {
            int first = vertices.Count;
            Matrix4x4 normalMatrix = p.place.inverse.transpose;
            var part = p.part;
            bool hasTangents = part.tangents.Length == part.vertices.Length;
            for (int i = 0; i < part.vertices.Length; i++)
            {
                vertices.Add(p.place.MultiplyPoint3x4(p.fit != null ? p.fit(part.vertices[i]) : part.vertices[i]));
                normals.Add(normalMatrix.MultiplyVector(part.normals[i]).normalized);
                Vector4 tangent = hasTangents ? part.tangents[i] : new Vector4(1f, 0f, 0f, 1f);
                Vector4 turned = p.place.MultiplyVector(tangent).normalized;
                turned.w = tangent.w;
                tangents.Add(turned);
            }
            uv.AddRange(part.uv);
            if (part.colors.Length > 0)
            {
                Whiten(first);
                colors.AddRange(part.colors);
            }
            for (int i = 0; i < p.slots.Length; i++)
            {
                var target = triangles[p.slots[i]];
                int[] indices = part.triangles[i];
                for (int k = 0; k < indices.Length; k += 3)
                    if (p.cut is not GroundCut cut || !Divide(cut, first + indices[k], first + indices[k + 1], first + indices[k + 2], target))
                        for (int c = 0; c < 3; c++) target.Add(first + indices[k + c]);
            }
        }
        placements.Clear();
    }

    private void Whiten(int count)
    {
        while (colors.Count < count) colors.Add(new Color32(255, 255, 255, 255));
    }

    private readonly List<int> piece = new(), rest = new();

    /// <summary>Keep what of a triangle is beside or above the doorway. False when it does not reach into the doorway.</summary>
    private bool Divide(GroundCut cut, int a, int b, int c, List<int> target)
    {
        float xa = cut.Along(vertices[a]), xb = cut.Along(vertices[b]), xc = cut.Along(vertices[c]);
        if (Mathf.Max(xa, Mathf.Max(xb, xc)) <= cut.from || Mathf.Min(xa, Mathf.Min(xb, xc)) >= cut.to
            || Mathf.Min(vertices[a].y, Mathf.Min(vertices[b].y, vertices[c].y)) >= cut.top) return false;
        piece.Clear();
        piece.Add(a); piece.Add(b); piece.Add(c);
        Keep(v => cut.from - cut.Along(v), target);
        Keep(v => cut.Along(v) - cut.to, target);
        Keep(v => v.y - cut.top, target);
        return true;
    }

    /// <summary>Move the side of the remaining piece where the distance is positive into the mesh.</summary>
    private void Keep(Func<Vector3, float> distance, List<int> target)
    {
        rest.Clear();
        int first = -1, last = -1;
        for (int i = 0; i < piece.Count; i++)
        {
            int p = piece[i], q = piece[(i + 1) % piece.Count];
            float s = distance(vertices[p]), t = distance(vertices[q]);
            if (s >= 0f) Emit(p);
            if (s <= 0f) rest.Add(p);
            if ((s > 0f && t < 0f) || (s < 0f && t > 0f))
            {
                int between = Between(p, q, s / (s - t));
                Emit(between);
                rest.Add(between);
            }
        }
        piece.Clear();
        piece.AddRange(rest);

        void Emit(int vertex)
        {
            if (first < 0) first = vertex;
            else if (last < 0) last = vertex;
            else
            {
                target.Add(first); target.Add(last); target.Add(vertex);
                last = vertex;
            }
        }
    }

    private int Between(int a, int b, float t)
    {
        if (colors.Count > Mathf.Max(a, b))
        {
            Whiten(vertices.Count);
            colors.Add(Color32.Lerp(colors[a], colors[b], t));
        }
        vertices.Add(Vector3.Lerp(vertices[a], vertices[b], t));
        normals.Add(Vector3.Lerp(normals[a], normals[b], t).normalized);
        tangents.Add(Vector4.Lerp(tangents[a], tangents[b], t));
        uv.Add(Vector2.Lerp(uv[a], uv[b], t));
        return vertices.Count - 1;
    }

    /// <summary>Nothing to draw once joined.</summary>
    public bool Empty => vertices.Count == 0 && placements.Count == 0;

    /// <summary>The joined mesh in a child of parent, owned by view.</summary>
    public void Create(string name, GroundAssembly view, bool castShadows)
    {
        if (vertices.Count == 0) return;
        var mesh = new Mesh { name = name, indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        view.Own(mesh);
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTangents(tangents);
        mesh.SetUVs(0, uv);
        if (colors.Count > 0)
        {
            Whiten(vertices.Count);
            mesh.SetColors(colors);
        }
        mesh.subMeshCount = triangles.Count;
        for (int i = 0; i < triangles.Count; i++) mesh.SetTriangles(triangles[i], i, false);
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        var child = new GameObject(name);
        child.transform.SetParent(view.transform, false);
        child.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = child.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = materials.ToArray();
        renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
    }
}
