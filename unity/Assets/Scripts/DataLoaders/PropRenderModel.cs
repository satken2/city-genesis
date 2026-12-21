using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>共有モデルから描画部品を取り出し、自前で生成したメッシュ、材質、テクスチャだけを所有する。</summary>
public sealed class PropRenderModel : IDisposable
{
    public sealed class Part
    {
        public Mesh mesh;
        public int submesh;
        public Material material;
        public Matrix4x4 local;
        public bool landingGear;
        public SignBoards.Kind sign; // Sign face whose image SignBoards replaces at close range, by the model's material name.
    }
    public readonly List<Part> normal = new List<Part>();
    private readonly List<Part> closeParts = new List<Part>();
    private string pendingClosePath;
    // 通常モデルは配置寸法と遠景の代替に必要。接写専用のメッシュと材質は初めて使うときにだけ解決する。
    public List<Part> close
    {
        get
        {
            if (pendingClosePath != null)
            {
                var prefab = ModelManager.Instance.GetModel(pendingClosePath, true);
                if (prefab != null) Extract(prefab, closeParts);
                pendingClosePath = null;
                dedicatedClose = closeParts.Count > 0;
                if (!dedicatedClose) closeParts.AddRange(normal);
            }
            return closeParts;
        }
    }
    public readonly List<Part> far = new List<Part>();
    public readonly List<Part> distant = new List<Part>();
    private List<Part> parkedNormal, parkedFar;

    // 遠くの駐車車両は車体・ガラス・タイヤなどの色を一枚に収め、車種と描画LODごとに一度で描く。
    // 元の部品は書き換えず、テクスチャや特殊なシェーダーを使うモデルもそのまま残す。
    internal List<Part> ParkedCar(bool useFar) => useFar
        ? parkedFar ??= PackColors(far)
        : parkedNormal ??= PackColors(normal);

    private List<Part> PackColors(List<Part> parts)
    {
        if (parts.Count < 2 || parts.Count > SystemInfo.maxTextureSize) return parts;
        foreach (var part in parts)
        {
            var mat = part.material;
            if (!part.mesh.isReadable || part.mesh.GetTopology(part.submesh) != MeshTopology.Triangles
                || part.local.determinant <= 0f || mat.shader.name != "Universal Render Pipeline/Lit"
                || mat.GetFloat("_Surface") != 0 || mat.GetFloat("_AlphaClip") != 0 || mat.IsKeywordEnabled("_EMISSION")
                || mat.GetTexture("_BaseMap") != null || mat.GetTexture("_BumpMap") != null
                || mat.GetTexture("_MetallicGlossMap") != null || mat.GetTexture("_OcclusionMap") != null
                || mat.GetTexture("_DetailAlbedoMap") != null || mat.GetTexture("_ParallaxMap") != null) return parts;
        }
        var colors = new Color[parts.Count];
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();
        var remap = new Dictionary<int, int>();
        Mesh source = null;
        Vector3[] positions = null, sourceNormals = null;
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            colors[i] = part.material.GetColor("_BaseColor");
            var uv = new Vector2((i + .5f) / parts.Count, .5f);
            // 同じ車両のサブメッシュごとに頂点配列全体を読み戻さずに済むようにする。
            if (source != part.mesh)
            {
                source = part.mesh;
                positions = source.vertices;
                sourceNormals = source.normals;
                if (sourceNormals.Length != positions.Length) return parts;
            }
            var normalMatrix = part.local.inverse.transpose;
            remap.Clear();
            foreach (int index in part.mesh.GetTriangles(part.submesh))
            {
                if (!remap.TryGetValue(index, out int target))
                {
                    target = vertices.Count;
                    remap.Add(index, target);
                    vertices.Add(part.local.MultiplyPoint3x4(positions[index]));
                    normals.Add(normalMatrix.MultiplyVector(sourceNormals[index]).normalized);
                    uvs.Add(uv);
                }
                indices.Add(target);
            }
        }
        if (vertices.Count == 0) return parts;
        var mesh = new Mesh { name = "ParkedCar" };
        if (vertices.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(indices, 0);
        mesh.UploadMeshData(true);
        var palette = new Texture2D(colors.Length, 1, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
        palette.SetPixels(colors);
        palette.Apply(false, true);
        var material = new Material(parts[0].material.shader) { name = "ParkedCar", enableInstancing = true };
        material.SetTexture("_BaseMap", palette);
        material.SetFloat("_Smoothness", .37f);
        owned.Add(mesh);
        owned.Add(material);
        owned.Add(palette);
        return new List<Part> { new Part { mesh = mesh, material = material, local = Matrix4x4.identity } };
    }
    /// <summary>Whether fixed-name loading found dedicated `{name}_close` / `{name}_far` models. If false, Close uses unsuffixed models and Far uses automatic aggregation.</summary>
    private bool dedicatedClose;
    public bool DedicatedClose { get { _ = close; return dedicatedClose; } }
    public bool DedicatedFar { get; private set; }
    public Bounds bounds;
    public float Radius => bounds.extents.magnitude;
    private bool? hasSignFace;
    public bool HasSignFace => hasSignFace ??= close.Exists(part => part.sign != SignBoards.Kind.None);
    /// <summary>
    /// Obstacle clearance for area scatter. Reduces canopies overlapping walls/roads when only trunks clear obstacles.
    /// Derived from bounding box half-width assuming the origin is centered in XZ.
    /// </summary>
    public const float ClearanceRatio = 0.8f;
    public float BaseClearance => Mathf.Max(bounds.extents.x, bounds.extents.z) * ClearanceRatio;
    public float Clearance(float scale) => Mathf.Min(8f, BaseClearance * scale);
    private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
    /// <summary>モデルの材質から、描画に使う共有プールの材質を引く。null のときは材質を写して所有する。</summary>
    private Func<Material, Material> pooledMaterial;

    public PropRenderModel(int type) : this(type.ToString(), type == 1 || type == 2) { }

    /// <summary>Pass models with resolved placement origins to static rendering without per-instance GameObjects.</summary>
    public PropRenderModel(GameObject root)
    {
        var lod = root.GetComponent<LODGroup>();
        if (lod == null) Extract(root, normal);
        else
        {
            foreach (var level in lod.GetLODs())
            {
                var target = level.screenRelativeTransitionHeight >= VehicleModelResolver.CloseScreenRatio ? close
                    : level.screenRelativeTransitionHeight > 0 ? normal : far;
                Extract(root, target, new HashSet<Renderer>(level.renderers));
            }
            if (normal.Count == 0) normal.AddRange(far);
        }
        if (close.Count == 0) close.AddRange(normal);
        if (far.Count == 0) far.AddRange(normal);
        CalculateBounds();
    }

    /// <summary>
    /// Load fixed-name models (such as Props/ambient_*) through the same extraction. distantTree selects the farthest forest canopy.
    /// Terrain prop models assume origins at ground contact (XZ bounding-box center); rotate/scale around the origin.
    /// `_close` / `_far` assume the same origin as Normal and use identical matrices.
    /// </summary>
    public PropRenderModel(string name, bool distantTree = false)
    {
        Load($"Models/Props/{name}");
        if (distantTree) CreateDistantTree();
    }

    /// <summary>
    /// Load a model by resource path with the same `_close` / `_far` rules (building scatter parts, roadside equipment).
    /// pooledMaterial を渡すと材質を写さず、共有プールの材質をそのまま使う(道路の部品。同名のアセットパックの材質や夜の発光を保つ)。
    /// </summary>
    public static PropRenderModel FromPath(string path, Func<Material, Material> pooledMaterial = null)
    {
        var model = new PropRenderModel { pooledMaterial = pooledMaterial };
        model.Load(path);
        return model;
    }

    private PropRenderModel() { }

    private void Load(string path)
    {
        var manager = ModelManager.Instance;
        if (manager == null) return;
        var prefab = manager.GetModel(path);
        if (prefab == null) return;
        Extract(prefab, normal);
        if (normal.Count == 0) return;
        CalculateBounds();
        pendingClosePath = $"{path}_close";
        var farPrefab = manager.GetModel($"{path}_far", true);
        if (farPrefab != null) Extract(farPrefab, far);
        DedicatedFar = far.Count > 0;
        if (far.Count == 0)
        {
            // Preserve already lightweight models. Spatially cluster vertices only in complex models,
            // reducing Far vertices without replacing each type's silhouette with different geometry.
            foreach (var part in normal)
            {
                var mesh = Simplify(part.mesh, part.submesh);
                if (mesh == null) { far.Add(part); continue; }
                owned.Add(mesh);
                far.Add(new Part { mesh = mesh, material = part.material, local = part.local });
            }
        }
    }

    private void CreateDistantTree()
    {
        if (far.Count == 0) return;
        var canopy = Utils.TransformBounds(far[0].mesh.bounds, far[0].local);
        foreach (var part in far) canopy.Encapsulate(Utils.TransformBounds(part.mesh.bounds, part.local));
        var a = canopy.min; var b = canopy.max;
        var mesh = new Mesh { name = "PropDistantCrown" };
        mesh.vertices = new[] {new Vector3(a.x,a.y,a.z), new Vector3(b.x,a.y,a.z),
            new Vector3(b.x,a.y,b.z), new Vector3(a.x,a.y,b.z),
            new Vector3(canopy.center.x,b.y,canopy.center.z)};
        mesh.triangles = new[] {0,1,2, 0,2,3, 0,4,1, 1,4,2, 2,4,3, 3,4,0};
        mesh.uv = new[] {Vector2.zero,Vector2.right,Vector2.one,Vector2.up,new Vector2(.5f,.5f)};
        // The foliage shader reads vertex color R as canopy shade; keep the crown's mean brightness.
        float shade = MeanShade(far);
        var color = new Color(shade, shade, shade);
        mesh.colors = new[] {color, color, color, color, color};
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        owned.Add(mesh);
        distant.Add(new Part {mesh=mesh, material=far[0].material, local=Matrix4x4.identity});
    }

    /// <summary>Mean vertex color R of parts (1 without colors). Foliage meshes bake canopy shade there.</summary>
    public static float MeanShade(List<Part> parts)
    {
        float sum = 0f; int count = 0;
        foreach (var part in parts)
        {
            if (!part.mesh.isReadable) continue;
            var colors = part.mesh.colors;
            foreach (var color in colors) sum += color.r;
            count += colors.Length;
        }
        return count > 0 ? sum / count : 1f;
    }

    private void CalculateBounds()
    {
        bool first = true;
        foreach (var part in normal)
        {
            var b = Utils.TransformBounds(part.mesh.bounds, part.local);
            if (first) { bounds = b; first = false; } else bounds.Encapsulate(b);
        }
    }

    private void Extract(GameObject prefab, List<Part> parts, HashSet<Renderer> selected = null)
    {
        var materials = new Dictionary<Material, Material>();
        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var renderer = filter.GetComponent<MeshRenderer>();
            if (renderer == null || filter.sharedMesh == null) continue;
            if (selected != null && !selected.Contains(renderer)) continue;
            var source = renderer.sharedMaterials;
            for (int i = 0; i < filter.sharedMesh.subMeshCount && i < source.Length; i++)
            {
                if (source[i] == null) continue;
                string materialName = source[i].name;
                if (!materials.TryGetValue(source[i], out var mat))
                {
                    // Instancing is enabled at runtime; keep GraphicsSettings Instancing Variants at Keep All
                    // (Strip Unused removes required shader variants in builds, preventing rendering).
                    // City flag and emblem faces share the city's insignia material, as in building meshes.
                    Material insignia = CityInsignia.MaterialFor(source[i]);
                    mat = insignia != null ? insignia : pooledMaterial != null ? pooledMaterial(source[i]) : new Material(source[i]);
                    mat.enableInstancing = true;
                    materials.Add(source[i], mat);
                    if (insignia == null && pooledMaterial == null)
                    {
                        owned.Add(mat);
                        // 操縦席や他の乗り物のガラスには客室の明かりを付けない。
                        if (materialName == "MAT_CABIN_WINDOW") NightLights.Adopt(mat, source[i]);
                    }
                }
                // Cancel root transforms and retain only child local transforms. The model origin becomes its placement point.
                parts.Add(new Part { mesh = filter.sharedMesh, submesh = i, material = mat,
                    landingGear = materialName.StartsWith("MAT_GEAR_", StringComparison.Ordinal),
                    local = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix, sign = SignBoards.KindOf(materialName) });
            }
        }
    }

    private static Mesh Simplify(Mesh source, int submesh)
    {
        if (!source.isReadable || source.GetTopology(submesh) != MeshTopology.Triangles) return null;
        var indices = source.GetTriangles(submesh);
        if (indices.Length <= 384) return null;
        var positions = source.vertices;
        var sourceUv = source.uv;
        var sourceColors = source.colors;
        var bounds = source.bounds;
        var size = bounds.size;
        var cells = new Dictionary<Vector3Int, int>();
        var vertices = new List<Vector3>(); var uvs = new List<Vector2>(); var colors = new List<Color>(); var counts = new List<int>();
        var mapping = new Dictionary<int, int>();
        foreach (int index in indices)
        {
            if (mapping.ContainsKey(index)) continue;
            Vector3 p = positions[index] - bounds.min;
            var key = new Vector3Int(
                Mathf.Clamp((int)(p.x / Mathf.Max(size.x, 1e-6f) * 4), 0, 3),
                Mathf.Clamp((int)(p.y / Mathf.Max(size.y, 1e-6f) * 8), 0, 7),
                Mathf.Clamp((int)(p.z / Mathf.Max(size.z, 1e-6f) * 4), 0, 3));
            if (!cells.TryGetValue(key, out int cluster))
            {
                cluster = vertices.Count; cells.Add(key, cluster);
                vertices.Add(Vector3.zero); uvs.Add(Vector2.zero); colors.Add(Color.clear); counts.Add(0);
            }
            mapping.Add(index, cluster);
            vertices[cluster] += positions[index]; counts[cluster]++;
            if (sourceUv.Length == positions.Length) uvs[cluster] += sourceUv[index];
            if (sourceColors.Length == positions.Length) colors[cluster] += sourceColors[index];
        }
        for (int i = 0; i < vertices.Count; i++) { vertices[i] /= counts[i]; uvs[i] /= counts[i]; colors[i] /= counts[i]; }
        // Flat shading: each triangle owns its vertices and face normal. Clustering collapses the front and back of thin
        // plates and opposite sides of cylinders onto the same vertices, so shared vertex normals cancel to zero and
        // become NaN in lighting (Bloom then spreads them into a white blob).
        var flatVertices = new List<Vector3>(); var flatUvs = new List<Vector2>(); var flatColors = new List<Color>(); var normals = new List<Vector3>();
        var seen = new HashSet<(int,int,int)>();
        for (int i = 0; i < indices.Length; i += 3)
        {
            int a = mapping[indices[i]], b = mapping[indices[i+1]], c = mapping[indices[i+2]];
            if (a == b || b == c || a == c) continue;
            var cross = Vector3.Cross(vertices[b]-vertices[a], vertices[c]-vertices[a]);
            if (cross.sqrMagnitude < 1e-12f) continue;
            var canonical = a < b && a < c ? (a,b,c) : b < c ? (b,c,a) : (c,a,b);
            if (!seen.Add(canonical)) continue;
            var normal = cross / cross.magnitude;
            foreach (int v in new[] { a, b, c })
            {
                flatVertices.Add(vertices[v]); flatUvs.Add(uvs[v]); flatColors.Add(colors[v]); normals.Add(normal);
            }
        }
        if (flatVertices.Count == 0 || flatVertices.Count >= indices.Length) return null;
        var triangles = new int[flatVertices.Count];
        for (int i = 0; i < triangles.Length; i++) triangles[i] = i;
        var mesh = new Mesh { name = "PropFarClustered" };
        mesh.SetVertices(flatVertices); mesh.SetNormals(normals); mesh.SetUVs(0,flatUvs); mesh.SetTriangles(triangles,0);
        if (sourceColors.Length == positions.Length) mesh.SetColors(flatColors);
        mesh.RecalculateBounds(); return mesh;
    }

    public void Dispose()
    {
        foreach (var obj in owned) if (obj != null)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
        pendingClosePath = null;
        owned.Clear();
    }
}
