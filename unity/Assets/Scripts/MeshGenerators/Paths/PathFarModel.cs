using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Distant (Far) paths. Tile one distant model (`far` in the path's part folder, PathParts) along points.
/// Count = rounded total length / model local-Z length (at least 1); stretch each lengthwise into equal-length sections.
/// Width/height stay actual size. Map vertices onto points with local X horizontal-right and Y vertical,
/// keeping posts/towers upright while road surfaces follow grade. Section-boundary vertices coincide, preventing seams.
/// Model origin lies on the rendered centerline (ground for base_height paths); author distant models around that origin.
/// Elevated spans tile `far_elevated` when the variant has it, as detailed paths switch to `body_elevated`; otherwise they tile `far`.
/// Variants without distant models tile plates of the path's width using the same rules.
/// Plates stand in for a physical body, so paths without one (model_type="outline", such as ferry lanes) draw nothing at a distance.
/// Elevated spans of those plates use the `body_elevated` material when the variant has that part, as detailed tracks do.
/// Use DepthOffsetLit variants of model materials (road material for plates) to prevent burial in coarse distant terrain.
/// </summary>
public static class PathFarModel
{
    /// <summary>Plate length for variants without distant models (m).</summary>
    private const float PLATE_LENGTH = 15f;

    /// <summary>Elevated range covering the whole polyline, for callers drawing a single elevated part.</summary>
    public static readonly IReadOnlyList<TrackCorridorInfo.PercentRange> WholeElevated =
        new[] { new TrackCorridorInfo.PercentRange { From = 0.0, To = 1.0 } };

    private sealed class Tile
    {
        public Vector3[] vertices;
        public Vector2[] uv;
        public Vector4[] lines; // LineCoordinates
        public int[][] triangles;
        public Material[] materials;
        public float minZ, length;
    }

    // Models per variant, appearance, path width (plates take it), and elevation; null for variants with nothing to draw. Elevated entries
    // share the ground tile when elevated spans look the same. Prefabs (asset packs) and masters may differ by city, so discard on city switches.
    private static readonly Dictionary<(int variant, int appearance, float width, bool elevated), Tile> tiles = new Dictionary<(int variant, int appearance, float width, bool elevated), Tile>();

    static PathFarModel() => AssetPackStore.CityChanging += tiles.Clear;

    /// <summary>Whether elevated spans of the variant draw differently from ground spans.</summary>
    public static bool HasElevatedLook(int variant, int appearance, float width) => GetTile(variant, appearance, width, true) != GetTile(variant, appearance, width, false);

    public static Mesh BuildPowerLine(GeneratedModels.PathSummary path, List<Vector3> points, out Material[] materials)
    {
        var builder = new Builder();
        var supports = PowerLinePath.Plan(path, points);
        if (supports.Count >= 2)
            builder.Append(path.path_variant, path.appearance, path.width, false, points, 0, 1, supports);
        return builder.ToMesh(out materials);
    }

    /// <summary>
    /// Mesh tiled along points. Null if nothing to draw. Caller releases returned meshes.
    /// elevated holds sorted, nonoverlapping length-fraction ranges drawn with the elevated tile; null for none.
    /// Each span is tiled separately, with one submesh per material.
    /// </summary>
    public static Mesh Build(int variant, int appearance, float width, List<Vector3> points, IReadOnlyList<TrackCorridorInfo.PercentRange> elevated, out Material[] materials)
    {
        materials = null;
        if (points == null || points.Count < 2)
        {
            return null;
        }
        var master = MasterDataStore.Instance?.GetPathMaster(variant);
        if (master?.model_type == "pipe")
            return PipePath.BuildFar(variant, master.type, width, points, out materials);
        var builder = new Builder();
        double cursor = 0.0;
        if (elevated != null)
        {
            foreach (var range in elevated)
            {
                builder.Append(variant, appearance, width, false, points, cursor, range.From);
                builder.Append(variant, appearance, width, true, points, range.From, range.To);
                cursor = range.To;
            }
        }
        builder.Append(variant, appearance, width, false, points, cursor, 1.0);
        return builder.ToMesh(out materials);
    }

    private sealed class Builder
    {
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector2> uv = new List<Vector2>();
        private readonly List<Vector4> lines = new List<Vector4>();
        private readonly List<Material> materials = new List<Material>();
        private readonly List<List<int>> triangles = new List<List<int>>();
        private bool hasUv, hasLines;

        public void Append(int variant, int appearance, float width, bool elevated, List<Vector3> points, double from, double to,
            List<PowerLinePath.Support> supports = null)
        {
            if (to - from <= 1e-6)
            {
                return;
            }
            Tile tile = GetTile(variant, appearance, width, elevated);
            if (tile == null)
            {
                return;
            }
            List<Vector3> span = from <= 0.0 && to >= 1.0 ? points : PathDrawContext.SlicePolylineByFraction(points, from, to);
            if (span.Count < 2)
            {
                return;
            }
            var cumulative = new float[span.Count];
            for (int i = 1; i < span.Count; i++)
            {
                cumulative[i] = cumulative[i - 1] + Vector3.Distance(span[i - 1], span[i]);
            }
            float total = cumulative[span.Count - 1];
            if (total < 0.01f)
            {
                return;
            }

            var slots = new List<int>[tile.triangles.Length];
            for (int s = 0; s < slots.Length; s++)
            {
                Material material = tile.materials[s];
                int slot = materials.IndexOf(material);
                if (slot < 0)
                {
                    slot = materials.Count;
                    materials.Add(material);
                    triangles.Add(new List<int>());
                }
                slots[s] = triangles[slot];
            }
            hasUv |= tile.uv != null;
            Vector2[] tileUv = tile.uv ?? new Vector2[tile.vertices.Length];
            hasLines |= tile.lines != null;
            Vector4[] tileLines = tile.lines ?? new Vector4[tile.vertices.Length];
            int count = supports != null ? supports.Count - 1 : Mathf.Max(1, Mathf.RoundToInt(total / tile.length));
            float step = total / count;
            for (int i = 0; i < count; i++)
            {
                int first = vertices.Count;
                if (supports != null)
                    AppendPowerSpan(tile, supports[i], supports[i + 1]);
                else
                {
                    foreach (Vector3 v in tile.vertices)
                    {
                        Sample(span, cumulative, (i + (v.z - tile.minZ) / tile.length) * step, out Vector3 position, out Vector3 right);
                        vertices.Add(position + right * v.x + Vector3.up * v.y);
                    }
                }
                uv.AddRange(tileUv);
                lines.AddRange(tileLines);
                for (int s = 0; s < slots.Length; s++)
                {
                    foreach (int index in tile.triangles[s])
                    {
                        slots[s].Add(first + index);
                    }
                }
            }
        }

        // 遠景部品は原点の鉄塔と次の鉄塔までの電線で一組。脚の奥行きを径間に含めない。
        void AppendPowerSpan(Tile tile, PowerLinePath.Support a, PowerLinePath.Support b)
        {
            var right = Vector3.Cross(Vector3.up, b.position - a.position).normalized;
            var forward = Vector3.Cross(right, Vector3.up);
            // FBX の座標変換で電線が -Z 側へ延びる場合も、原点から遠い端を次の支柱に合わせる。
            float maxZ = tile.minZ + tile.length;
            float sign = -tile.minZ > maxZ ? -1 : 1;
            float length = Mathf.Max(-tile.minZ, maxZ);
            float halfDepth = Mathf.Min(-tile.minZ, maxZ);
            foreach (var v in tile.vertices)
            {
                float z = sign * v.z;
                var p = z <= halfDepth + .01f ? a.position + forward * z : Vector3.Lerp(a.position, b.position, z / length);
                vertices.Add(p + right * v.x + Vector3.up * v.y);
            }
        }

        public Mesh ToMesh(out Material[] result)
        {
            result = null;
            if (vertices.Count == 0)
            {
                return null;
            }
            var mesh = new Mesh
            {
                name = "PathFar",
                indexFormat = vertices.Count > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16,
            };
            mesh.SetVertices(vertices);
            if (hasUv)
            {
                mesh.SetUVs(0, uv);
            }
            if (hasLines)
            {
                mesh.SetUVs(3, lines);
            }
            mesh.subMeshCount = triangles.Count;
            for (int s = 0; s < triangles.Count; s++)
            {
                mesh.SetTriangles(triangles[s], s);
            }
            mesh.RecalculateNormals();
            if (hasUv)
            {
                mesh.RecalculateTangents();
            }
            mesh.RecalculateBounds();
            result = materials.ToArray();
            return mesh;
        }
    }

    /// <summary>Create a tiled distant child object under parent. Null if nothing to draw.</summary>
    public static GameObject Create(GameObject parent, string name, int variant, int appearance, float width, List<Vector3> points,
        IReadOnlyList<TrackCorridorInfo.PercentRange> elevated = null, int roadSlot = 0)
    {
        Mesh mesh = Build(variant, appearance, width, points, elevated, out Material[] materials);
        if (mesh == null)
        {
            return null;
        }
        RoadCondition.Stamp(mesh, roadSlot);
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.AddComponent<RenderCacheIdentity>().mesh = mesh;
        return go;
    }

    /// <summary>Position at arc length s and horizontal right direction there.</summary>
    private static void Sample(List<Vector3> points, float[] cumulative, float s, out Vector3 position, out Vector3 right)
    {
        int last = points.Count - 2;
        int k = System.Array.BinarySearch(cumulative, s);
        k = k >= 0 ? k : ~k - 1;
        k = Mathf.Clamp(k, 0, last);
        float length = cumulative[k + 1] - cumulative[k];
        position = Vector3.Lerp(points[k], points[k + 1], length > 1e-6f ? (s - cumulative[k]) / length : 0f);
        Vector3 direction = points[k + 1] - points[k];
        direction.y = 0f;
        right = direction.sqrMagnitude > 1e-8f ? Vector3.Cross(Vector3.up, direction).normalized : Vector3.right;
    }

    private static Tile GetTile(int variant, int appearance, float width, bool elevated)
    {
        if (tiles.TryGetValue((variant, appearance, width, elevated), out Tile cached))
        {
            return cached;
        }
        string folder = PathParts.Folder(variant, appearance);
        Tile tile;
        if (!elevated)
        {
            GameObject prefab = FarPrefab(folder, "far");
            tile = prefab != null ? ModelTile(prefab) : PlateTile(variant, appearance, width, null);
        }
        else if (FarPrefab(folder, "far_elevated") is GameObject elevatedPrefab)
        {
            tile = ModelTile(elevatedPrefab);
        }
        else
        {
            // Without far_elevated, elevated spans draw as ground spans; only plates take the elevated part's material.
            Material elevatedMaterial = FarPrefab(folder, "far") == null ? ElevatedBodyMaterial(folder) : null;
            tile = elevatedMaterial != null ? PlateTile(variant, appearance, width, elevatedMaterial) : GetTile(variant, appearance, width, false);
        }
        if (tile != null) tile.lines = LineCoordinates(variant, width, tile.vertices);
        // Caching results before models/masters are ready would leave that variant permanently absent in distant rendering.
        if (ModelManager.Instance != null && MasterDataStore.Instance != null && MasterDataStore.Instance.IsInitialized)
        {
            tiles[(variant, appearance, width, elevated)] = tile;
        }
        return tile;
    }

    /// <summary>
    /// UV3 from which the road surface shader draws distant lane lines: line spacing (m), lateral offset (m), 1 as on painted surfaces
    /// of detailed roads, and distance from the centerline to the first line (m). Null for paths without lane lines.
    /// Travel direction is ignored: it only shifts lines by about half a median.
    /// </summary>
    private static Vector4[] LineCoordinates(int variant, float width, Vector3[] vertices)
    {
        PathMasterItem master = MasterDataStore.Instance?.GetPathMaster(variant);
        if (master == null || !(master.type is Constants.PATH_STREET or Constants.PATH_MOTORWAY) || !(master.side_width > 0f))
        {
            return null;
        }
        var layout = new RoadLaneLayout(width, master.sidewalk_width ?? 0f, master.side_width.Value, master.center_width ?? 0f,
            master.lanes ?? Mathf.RoundToInt(width / 3.5f), Constants.DIR_BOTH);
        var (first, spacing) = layout.EvenLines;
        return System.Array.ConvertAll(vertices, v => new Vector4(spacing, v.x, 1f, first));
    }

    private static GameObject FarPrefab(string folder, string part)
        => ModelManager.Instance != null ? ModelManager.Instance.GetModel($"{folder}/{part}", true) : null;

    /// <summary>Material of the folder's `body_elevated`, which detailed tracks lay above terrain. Null without that part.</summary>
    private static Material ElevatedBodyMaterial(string folder)
    {
        GameObject prefab = ModelManager.Instance != null ? ModelManager.Instance.GetModel($"{folder}/body_elevated", true) : null;
        Material source = prefab != null ? prefab.GetComponent<MeshRenderer>()?.sharedMaterial : null;
        return source != null ? RoadPath.GetOrCreateRoadMaterial(source) : null;
    }

    private static Tile ModelTile(GameObject prefab)
    {
        Mesh mesh = BuildingMeshUtils.CombineModuleMeshes(prefab, out Material[] sourceMaterials);
        if (mesh == null)
        {
            return null;
        }
        var tile = new Tile
        {
            vertices = mesh.vertices,
            uv = mesh.uv.Length == mesh.vertexCount ? mesh.uv : null,
            triangles = new int[mesh.subMeshCount][],
            materials = new Material[mesh.subMeshCount],
            minZ = mesh.bounds.min.z,
            length = Mathf.Max(mesh.bounds.size.z, 0.1f),
        };
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            tile.triangles[s] = mesh.GetTriangles(s);
            Material source = sourceMaterials != null && sourceMaterials.Length > 0 ? sourceMaterials[Mathf.Min(s, sourceMaterials.Length - 1)] : null;
            tile.materials[s] = RoadPath.GetOrCreateRoadMaterial(source);
        }
        tile.materials = BuildingManager.GetSharedDepthOffsetMaterials(tile.materials);
        Object.Destroy(mesh);
        return tile;
    }

    /// <param name="material">Plate material; null resolves the variant's body material.</param>
    private static Tile PlateTile(int variant, int appearance, float width, Material material)
    {
        PathMasterItem master = MasterDataStore.Instance?.GetPathMaster(variant);
        if (master == null || width <= 0f || master.model_type == "outline")
        {
            return null;
        }
        float half = width * 0.5f;
        material ??= RoadPath.ResolveBodyMaterial(variant, appearance, master.type) ?? AssetPackStore.LoadNamedMaterial("Road");
        return new Tile
        {
            vertices = new[] { new Vector3(-half, 0f, 0f), new Vector3(-half, 0f, PLATE_LENGTH), new Vector3(half, 0f, PLATE_LENGTH), new Vector3(half, 0f, 0f) },
            uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) },
            triangles = new[] { new[] { 0, 1, 2, 0, 2, 3 } },
            materials = BuildingManager.GetSharedDepthOffsetMaterials(new[] { material }),
            minZ = 0f,
            length = PLATE_LENGTH,
        };
    }
}
