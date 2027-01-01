using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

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
        public readonly int[] slots;

        public Placement(GroundPart part, Matrix4x4 place, Func<Vector3, Vector3> fit, int[] slots)
        {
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

    /// <param name="resolve">Material drawn for a material of the parts and surfaces.</param>
    public GroundMesh(Func<Material, Material> resolve) => this.resolve = resolve;

    private int Slot(Material material)
    {
        if (slotOf.TryGetValue(material, out int slot)) return slot;
        slotOf[material] = slot = materials.Count;
        materials.Add(material);
        triangles.Add(new List<int>());
        return slot;
    }

    /// <param name="fit">Reshapes the part in its own coordinates before it is placed.</param>
    public void Add(GroundPart part, Matrix4x4 place, Func<Vector3, Vector3> fit = null)
    {
        if (part == null) return;
        var slots = new int[part.triangles.Length];
        for (int i = 0; i < slots.Length; i++) slots[i] = Slot(resolve(part.materials[Mathf.Min(i, part.materials.Length - 1)]));
        placements.Add(new Placement(part, place, fit, slots));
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
            for (int i = 0; i < p.slots.Length; i++)
            {
                var target = triangles[p.slots[i]];
                foreach (int index in part.triangles[i]) target.Add(first + index);
            }
        }
        placements.Clear();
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
