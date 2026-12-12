using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Distant (Far) buildings. Draw one distant model per placement unit, stretched to the unit's height (no stacking).
/// Placement units are wings (BuildingSummary.sub_buildings) or a plant's units (<see cref="OpenSpaceLayout.Prop.Unit"/>);
/// buildings without either use the entire building as one unit.
/// - Whole building: fit `far` to the footprint bounding rectangle aligned to the front edge (vertex 0→1, same as prebuilt) × floors×floor height.
/// - Wing: draw `mashup-{model_prefix}-far` at its authored XZ size about its origin, as the normal assembly draws the wing's parts
///   (wings are authored smaller than their cells and the remainder is the gap between wings), × the wing's assembled height
///   (MashupBuildingMeshBuilder.WingHeight), where the normal assembly draws the wing (MashupBuildingMeshBuilder.ResolveDrawnPlacement).
///   Wings without distant models stretch a unit cube to the occupied cells (sub-building master width×height cells).
/// - A farm's crop: its top over the surface the plan gives it (<see cref="OpenSpaceLayout.Surface.Rows"/>), since the crop is what a field is from afar.
/// - Plant unit: draw `{part}_far` at its authored size, scaled as the plan scales the unit, where the plan places it. Units without distant models are left out.
///   A unit span (<see cref="OpenSpaceLayout.Span.Unit"/>) draws `{part}_far` and its legs' `{leg}_far` piece by piece as the detailed mesh lays them.
/// Resolve models by scanning exterior model-number folders.
/// Fit height above the model origin (contact plane), so underground/underwater geometry below origin scales identically.
/// Keep the model's materials and UVs; triangles sharing a material go into one submesh across wings.
/// Unit cubes have a null material, which the caller replaces with the default building material.
/// </summary>
public static class FarBuildingMeshBuilder
{
    private static Mesh unitBox;

    private sealed class CachedModelGeometry
    {
        public Vector3[] vertices;
        public Vector2[] uvs;
        public Bounds bounds;
        public int[][] subMeshTriangles;
        public Material[] materials;
    }

    private static readonly Dictionary<GameObject, CachedModelGeometry> modelGeometryCache = new Dictionary<GameObject, CachedModelGeometry>();

    static FarBuildingMeshBuilder() => AssetPackStore.CityChanging += ClearModelGeometryCache;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ClearModelGeometryCache() => modelGeometryCache.Clear();

    /// <summary>
    /// Cache extracted managed geometry per distant-part prefab so hundreds of far buildings do not repeatedly
    /// combine, copy vertex arrays from native Mesh memory, and destroy temporary meshes.
    /// </summary>
    private static CachedModelGeometry GetModelGeometry(GameObject model)
    {
        if (model == null) return null;
        if (modelGeometryCache.TryGetValue(model, out CachedModelGeometry cached)) return cached;
        Mesh combined = BuildingMeshUtils.CombineModuleMeshes(model, out Material[] materials);
        if (combined == null)
        {
            modelGeometryCache[model] = null;
            return null;
        }
        Vector2[] uv = combined.uv;
        int vertexCount = combined.vertexCount;
        var triangles = new int[combined.subMeshCount][];
        for (int s = 0; s < combined.subMeshCount; s++) triangles[s] = combined.GetTriangles(s);
        cached = new CachedModelGeometry
        {
            vertices = combined.vertices,
            uvs = uv.Length == vertexCount ? uv : new Vector2[vertexCount],
            bounds = combined.bounds,
            subMeshTriangles = triangles,
            materials = materials,
        };
        Object.Destroy(combined);
        modelGeometryCache[model] = cached;
        return cached;
    }

    /// <returns>Null for buildings without wings or distant models (caller uses an extruded footprint box).</returns>
    public static BuildingMeshResult Generate(BuildingSummary buildingData)
    {
        string prefix = BuildingMeshUtils.GetGlbPrefix1(buildingData);
        int variantNumber = BuildingMeshUtils.ResolveModelId(prefix, buildingData.visual_variant);
        float floorHeight = BuildingMeshUtils.GetFloorHeight(buildingData);
        var parts = new Parts();

        int modelType = BuildingMeshBuilder.GetModelType(buildingData);
        if (OpenSpaceLayout.IsFacilityModel(modelType))
        {
            BuildingMeshUtils.ResolveParcelContext(buildingData, out _, out Vector3 center);
            float Ground(Vector2 at) => Utils.GetGroundHeight(new Vector3(center.x + at.x, 1000f, center.z + at.y)) - center.y;
            OpenSpaceLayout.Plan plan = OpenSpaceBuildingMeshBuilder.FacilityPlan(buildingData, modelType);
            foreach (OpenSpaceLayout.Prop unit in plan.Props)
            {
                GameObject model = unit.Unit ? BuildingMeshUtils.GetPartBySuffixScan(prefix, unit.Part + "_far", variantNumber) : null;
                if (model == null) continue;
                AddStretched(model, null, 0f, Quaternion.LookRotation(new Vector3(unit.Forward.x, 0f, unit.Forward.y)),
                    new Vector3(unit.Position.x, Ground(unit.Ground ?? unit.Position) + unit.Lift, unit.Position.y), parts, unit.Scale);
            }
            var pieces = new List<Matrix4x4>();
            var legs = new List<Matrix4x4>();
            foreach (OpenSpaceLayout.Span span in plan.Spans)
            {
                GameObject model = span.Unit ? BuildingMeshUtils.GetPartBySuffixScan(prefix, span.Part + "_far", variantNumber) : null;
                if (model == null) continue;
                GameObject leg = span.Leg != null ? BuildingMeshUtils.GetPartBySuffixScan(prefix, span.Leg + "_far", variantNumber) : null;
                CachedModelGeometry body = GetModelGeometry(model);
                CachedModelGeometry support = leg != null ? GetModelGeometry(leg) : null;
                if (body == null) continue;
                pieces.Clear();
                legs.Clear();
                OpenSpaceBuildingMeshBuilder.SpanTransforms(span, 2f * Mathf.Max(-body.bounds.min.x, body.bounds.max.x), support != null ? support.bounds.max.y : 0f, Ground, pieces, legs);
                foreach (Matrix4x4 matrix in pieces) AddTransformed(body, matrix, parts);
                if (support != null) foreach (Matrix4x4 matrix in legs) AddTransformed(support, matrix, parts);
            }
            foreach (OpenSpaceLayout.Surface crop in plan.Surfaces)
            {
                if (crop.Rows.HasValue) AddCrop(crop, BuildingMeshUtils.GetPartBySuffixScan(prefix, crop.Material, variantNumber), Ground, parts);
            }
            // A site that keeps its terrain and has nothing to show from afar (a pasture) is the terrain itself, not a box.
            if (parts.triangles.Count == 0 && plan.Bare) return new BuildingMeshResult(new Mesh(), new Material[0]);
        }
        else if (buildingData.sub_buildings != null && buildingData.sub_buildings.Count > 0)
        {
            // Building GO is placed at center terrain elevation; rest wings on their own terrain-height difference (same as normal assembly).
            Vector2 center = buildingData.centerPointArray != null && buildingData.centerPointArray.Length >= 2
                ? new Vector2(buildingData.centerPointArray[0], buildingData.centerPointArray[1])
                : Vector2.zero;
            float centerY = Utils.GetGroundHeight(new Vector3(center.x, 1000f, center.y));
            foreach (SubBuildingPlacement placement in buildingData.sub_buildings)
            {
                if (placement?.position == null || placement.position.Length < 2 || string.IsNullOrEmpty(placement.model_prefix))
                {
                    continue;
                }
                var master = MasterDataStore.Instance?.GetSubBuildingMaster(placement.subbuilding_id);
                float halfWidth = (master?.width ?? 1f) * Constants.MASHUP_CELL_SIZE * 0.5f;
                float halfDepth = (master?.height ?? 1f) * Constants.MASHUP_CELL_SIZE * 0.5f;
                MashupBuildingMeshBuilder.ResolveDrawnPlacement(placement, buildingData.agent_id, out Vector2 offset, out float rotation);
                float baseY = Utils.GetGroundHeight(new Vector3(center.x + offset.x, 1000f, center.y + offset.y)) - centerY;
                GameObject model = BuildingMeshUtils.GetPartBySuffixScan(prefix, $"mashup-{placement.model_prefix}-far", variantNumber);
                AddStretched(model, model != null ? (Rect?)null : new Rect(-halfWidth, -halfDepth, halfWidth * 2f, halfDepth * 2f),
                    MashupBuildingMeshBuilder.WingHeight(placement, prefix, variantNumber, floorHeight), Quaternion.Euler(0f, -rotation + 180f, 0f),
                    new Vector3(offset.x, baseY, offset.y), parts);
            }
        }
        else
        {
            GameObject model = BuildingMeshUtils.GetPartBySuffixScan(prefix, "far", variantNumber);
            if (model == null || buildingData.polygonArray == null || buildingData.polygonArray.Length < 3)
            {
                return null;
            }
            Vector2[] footprint = BuildingMeshUtils.GetFootprint(buildingData);
            Quaternion rotation = BuildingRoadAccess.PrebuiltRotation(footprint);
            Quaternion inverse = Quaternion.Inverse(rotation);
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            foreach (Vector2 point in footprint)
            {
                Vector3 local = inverse * new Vector3(point.x, 0f, point.y);
                min = Vector2.Min(min, new Vector2(local.x, local.z));
                max = Vector2.Max(max, new Vector2(local.x, local.z));
            }
            // 整地した敷地の帯の内側へ収める既成建物は、詳細の形と同じだけ縮める。
            Vector3 planScale = SiteGrading.PrebuiltScale(buildingData, footprint);
            Vector2 middle = (min + max) * .5f, half = Vector2.Scale((max - min) * .5f, new Vector2(planScale.x, planScale.z));
            AddStretched(model, Rect.MinMaxRect(middle.x - half.x, middle.y - half.y, middle.x + half.x, middle.y + half.y),
                Mathf.Max(1, buildingData.floors ?? 1) * floorHeight, rotation, Vector3.zero, parts);
        }

        if (parts.triangles.Count == 0)
        {
            return null;
        }
        var mesh = new Mesh
        {
            indexFormat = parts.vertices.Count > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16,
        };
        mesh.SetVertices(parts.vertices);
        mesh.SetUVs(0, parts.uvs);
        mesh.subMeshCount = parts.triangles.Count;
        for (int i = 0; i < parts.triangles.Count; i++)
        {
            mesh.SetTriangles(parts.triangles[i], i);
        }
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return BuildingMeshBuilder.MergeSubMeshes(new BuildingMeshResult(mesh, parts.materials.ToArray()));
    }

    /// <summary>Accumulated stretched geometry. triangles[i] is the submesh drawn with materials[i].</summary>
    private sealed class Parts
    {
        public readonly List<Vector3> vertices = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<Material> materials = new List<Material>();
        public readonly List<List<int>> triangles = new List<List<int>>();

        public List<int> TrianglesFor(Material material)
        {
            int index = materials.IndexOf(material);
            if (index >= 0) return triangles[index];
            materials.Add(material);
            triangles.Add(new List<int>());
            return triangles[triangles.Count - 1];
        }
    }

    /// <summary>
    /// Stretch the model (or unit cube) in unrotated local space to rect in XZ and height vertically, then rotate/translate into place.
    /// A null rect keeps the authored XZ about the model origin; a height of 0 keeps the authored height. scale then applies along the model's axes.
    /// </summary>
    private static void AddStretched(GameObject model, Rect? rect, float height, Quaternion rotation, Vector3 offset, Parts parts, Vector3? scale = null)
    {
        CachedModelGeometry source = GetModelGeometry(model);
        Vector3[] vertices;
        Vector2[] uv;
        Bounds bounds;
        int[][] subMeshTriangles;
        Material[] materials;
        if (source != null)
        {
            vertices = source.vertices;
            uv = source.uvs;
            bounds = source.bounds;
            subMeshTriangles = source.subMeshTriangles;
            materials = source.materials;
        }
        else
        {
            Mesh box = UnitBox;
            vertices = box.vertices;
            Vector2[] boxUv = box.uv;
            uv = boxUv.Length == vertices.Length ? boxUv : new Vector2[vertices.Length];
            bounds = box.bounds;
            subMeshTriangles = new int[box.subMeshCount][];
            for (int s = 0; s < box.subMeshCount; s++) subMeshTriangles[s] = box.GetTriangles(s);
            materials = null;
        }
        float scaleY = height > 0f ? height / Mathf.Max(bounds.max.y, 0.01f) : 1f;
        Vector3 appliedScale = scale ?? Vector3.one;
        int first = parts.vertices.Count;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 v = vertices[i];
            var local = new Vector3(v.x, v.y * scaleY, v.z);
            if (rect is Rect fit)
            {
                local.x = fit.xMin + (v.x - bounds.min.x) * fit.width / Mathf.Max(bounds.size.x, 0.01f);
                local.z = fit.yMin + (v.z - bounds.min.z) * fit.height / Mathf.Max(bounds.size.z, 0.01f);
            }
            parts.vertices.Add(rotation * Vector3.Scale(local, appliedScale) + offset);
        }
        parts.uvs.AddRange(uv);
        for (int s = 0; s < subMeshTriangles.Length; s++)
        {
            Material material = materials != null && materials.Length > 0 ? materials[Mathf.Min(s, materials.Length - 1)] : null;
            List<int> triangles = parts.TrianglesFor(material);
            int[] indices = subMeshTriangles[s];
            for (int i = 0; i < indices.Length; i++)
            {
                triangles.Add(first + indices[i]);
            }
        }
    }

    private const float CropStep = 24f;  // Longest edge of a distant crop's triangles between two readings of the ground (m).

    /// <summary>
    /// A crop's top from afar: the surface's outline at its height above the ground read at each vertex, without the edge's side,
    /// drawn with the top material of the crop's part.
    /// </summary>
    private static void AddCrop(OpenSpaceLayout.Surface crop, GameObject part, System.Func<Vector2, float> ground, Parts parts)
    {
        Material[] materials = part != null ? BuildingMeshUtils.GetModuleMaterials(part) : null;
        if (materials == null || materials.Length == 0) return;
        OpenSpaceBuildingMeshBuilder.Triangulate(crop, out List<Vector2> points, out List<int> source);
        Vector2 along = crop.Rows.Value, across = new Vector2(along.y, -along.x);
        int first = parts.vertices.Count;
        List<int> triangles = parts.TrianglesFor(materials[0]);
        foreach (var (a, b, c) in BuildingMeshBuilder.SubdivideTrianglesByEdgeLength(points, source, CropStep))
        {
            // Plan triangles are counterclockwise in XZ, which faces down; reverse them to face up.
            triangles.Add(first + a);
            triangles.Add(first + c);
            triangles.Add(first + b);
        }
        foreach (Vector2 point in points)
        {
            parts.vertices.Add(new Vector3(point.x, ground(point) + crop.Lift, point.y));
            parts.uvs.Add(new Vector2(Vector2.Dot(point - crop.RowOrigin, across), Vector2.Dot(point - crop.RowOrigin, along)));
        }
    }

    /// <summary>Add cached model geometry through a transform relative to the building (a span's piece or leg, which is sheared or stretched).</summary>
    private static void AddTransformed(CachedModelGeometry source, Matrix4x4 matrix, Parts parts)
    {
        int first = parts.vertices.Count;
        Vector3[] vertices = source.vertices;
        for (int i = 0; i < vertices.Length; i++) parts.vertices.Add(matrix.MultiplyPoint3x4(vertices[i]));
        parts.uvs.AddRange(source.uvs);
        for (int s = 0; s < source.subMeshTriangles.Length; s++)
        {
            Material material = source.materials != null && source.materials.Length > 0 ? source.materials[Mathf.Min(s, source.materials.Length - 1)] : null;
            List<int> triangles = parts.TrianglesFor(material);
            int[] indices = source.subMeshTriangles[s];
            for (int i = 0; i < indices.Length; i++) triangles.Add(first + indices[i]);
        }
    }

    /// <summary>Unit-width/depth/height box with origin at bottom center (no bottom face).</summary>
    private static Mesh UnitBox
    {
        get
        {
            if (unitBox != null)
            {
                return unitBox;
            }
            var faces = new[]
            {
                new[] { new Vector3(-.5f, 1f, -.5f), new Vector3(-.5f, 1f, .5f), new Vector3(.5f, 1f, .5f), new Vector3(.5f, 1f, -.5f) },
                new[] { new Vector3(-.5f, 0f, -.5f), new Vector3(-.5f, 1f, -.5f), new Vector3(.5f, 1f, -.5f), new Vector3(.5f, 0f, -.5f) },
                new[] { new Vector3(.5f, 0f, .5f), new Vector3(.5f, 1f, .5f), new Vector3(-.5f, 1f, .5f), new Vector3(-.5f, 0f, .5f) },
                new[] { new Vector3(-.5f, 0f, .5f), new Vector3(-.5f, 1f, .5f), new Vector3(-.5f, 1f, -.5f), new Vector3(-.5f, 0f, -.5f) },
                new[] { new Vector3(.5f, 0f, -.5f), new Vector3(.5f, 1f, -.5f), new Vector3(.5f, 1f, .5f), new Vector3(.5f, 0f, .5f) },
            };
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            foreach (Vector3[] face in faces)
            {
                int first = vertices.Count;
                vertices.AddRange(face);
                triangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
            }
            unitBox = new Mesh { name = "FarUnitBox" };
            unitBox.SetVertices(vertices);
            unitBox.SetTriangles(triangles, 0);
            unitBox.RecalculateBounds();
            return unitBox;
        }
    }
}
