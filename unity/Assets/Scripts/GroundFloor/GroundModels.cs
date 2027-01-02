using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>A model of the ground-floor shops read into arrays, so that shops can be assembled off the main thread.</summary>
public sealed class GroundPart
{
    public Vector3[] vertices, normals;
    public Vector4[] tangents;
    public Vector2[] uv;
    public Color32[] colors;                                      // Empty unless the part has leaves, whose shade and cut-out are kept here.
    public int[][] triangles;
    public Material[] materials;
    public Bounds bounds;
    /// <summary>Empty children: the position, and the extents given by the scale.</summary>
    public readonly Dictionary<string, (Vector3 at, Vector3 size)> markers = new();

    public static GroundPart Read(GameObject prefab)
    {
        var filter = prefab.GetComponentInChildren<MeshFilter>(true);
        var mesh = filter.sharedMesh;
        var part = new GroundPart
        {
            vertices = mesh.vertices, normals = mesh.normals, tangents = mesh.tangents, uv = mesh.uv, colors = mesh.colors32, bounds = mesh.bounds,
            triangles = new int[mesh.subMeshCount][], materials = filter.GetComponent<MeshRenderer>().sharedMaterials,
        };
        for (int i = 0; i < part.triangles.Length; i++) part.triangles[i] = mesh.GetTriangles(i);
        foreach (Transform child in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (child.GetComponent<MeshFilter>() != null) continue;
            // The importer may turn the axes of an empty, so take the extents in the axes of the mesh.
            Matrix4x4 m = filter.transform.worldToLocalMatrix * child.localToWorldMatrix;
            // Blender adds the collection name after a dot to keep object names unique.
            part.markers[child.name.Split('.')[0]] = (m.GetColumn(3), new Vector3(
                Mathf.Abs(m.m00) + Mathf.Abs(m.m01) + Mathf.Abs(m.m02),
                Mathf.Abs(m.m10) + Mathf.Abs(m.m11) + Mathf.Abs(m.m12),
                Mathf.Abs(m.m20) + Mathf.Abs(m.m21) + Mathf.Abs(m.m22)));
        }
        return part;
    }
}

/// <summary>A material with its texture coordinates per meter, for faces made here instead of modeled.</summary>
public readonly struct GroundSurface
{
    public readonly Material material;
    public readonly Vector2 origin, right, up;

    /// <summary>Read from a 1 m square sample lying flat with its right edge at -X and its far edge at -Z.</summary>
    public GroundSurface(GroundPart sample)
    {
        material = sample.materials[0];
        Vector2 At(float x, float z)
        {
            int best = 0;
            for (int i = 1; i < sample.vertices.Length; i++)
                if ((sample.vertices[i] - new Vector3(x, 0f, z)).sqrMagnitude < (sample.vertices[best] - new Vector3(x, 0f, z)).sqrMagnitude) best = i;
            return sample.uv[best];
        }
        origin = At(0f, 0f);
        right = At(-1f, 0f) - origin;
        up = At(0f, -1f) - origin;
    }

    public GroundSurface(Material material)
    {
        this.material = material;
        origin = right = up = Vector2.zero;
    }
}

/// <summary>Models under Models/Ground and the materials they are drawn with indoors and on the street.</summary>
public static class GroundModels
{
    public const string Root = "Models/Ground/";
    private const string Prefix = "GL_";                          // Of the materials made for these models. The others are shared with buildings.
    private const string Palette = "GL_PALETTE", PaletteOutdoor = "GL_PALETTE_OUTDOOR", Sign = "GL_SIGN", Letters = "GL_LETTERS";
    private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");

    private static readonly Dictionary<string, GroundPart> parts = new();
    private static readonly Dictionary<string, GroundSurface> surfaces = new();
    private static readonly Dictionary<(Material source, Color light), Material> lit = new();
    private static readonly Dictionary<string, Material> named = new();

    // A mounted pack may replace the models, and its materials go away with it.
    static GroundModels() => AssetPackStore.CityChanging += Clear;

    private static void Clear()
    {
        parts.Clear();
        surfaces.Clear();
        named.Clear();
        foreach (var material in lit.Values) UnityEngine.Object.Destroy(material);
        lit.Clear();
    }

    /// <summary>The model, or null. A model named with the city language ("menu_hotpot_zh-Hant") comes before the one without it.</summary>
    public static GroundPart Part(string name, string language = null)
        => (language != null ? Model($"{Root}{name}_{language}") : null) ?? Model(Root + name);

    /// <summary>A model anywhere under Resources, or null.</summary>
    public static GroundPart Model(string path)
    {
        if (parts.TryGetValue(path, out var part)) return part;
        var prefab = ModelManager.Instance.GetModel(path, true);
        return parts[path] = prefab != null ? GroundPart.Read(prefab) : null;
    }

    public static GroundSurface Surface(string name)
    {
        if (!surfaces.TryGetValue(name, out var surface)) surfaces[name] = surface = new GroundSurface(Part("surface/" + name));
        return surface;
    }

    /// <summary>
    /// Under the light of a shop. There is no lamp in the scene: every face glows with its own color times the light, which stays visible from
    /// the street by day and lights the whole room at night.
    /// </summary>
    public static Material Indoor(Material source, Color light)
    {
        if (source == null || !source.IsKeywordEnabled("_EMISSION")) return source;
        if (lit.TryGetValue((source, light), out var material) && material != null) return material;
        material = new Material(source) { name = source.name };
        material.SetColor(EmissionColor, source.GetColor(EmissionColor) * light);
        return lit[(source, light)] = material;
    }

    /// <summary>On the street, where only the lamps themselves glow.</summary>
    public static Material Street(Material source)
    {
        if (source == null || !source.name.StartsWith(Prefix, StringComparison.Ordinal)) return source;
        return source.name == Palette ? Named(PaletteOutdoor) : Indoor(source, Color.black);
    }

    /// <summary>Base of the materials with a picture painted for one shop.</summary>
    public static Material SignBase => Named(Sign);

    /// <summary>The same for letters standing alone, whose picture is transparent around them.</summary>
    public static Material LetterBase => Named(Letters);

    private static Material Named(string name)
    {
        if (!named.TryGetValue(name, out var material)) named[name] = material = Resources.Load<Material>(Root + name);
        return material;
    }
}
