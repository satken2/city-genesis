using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>常駐地形の近くでだけ共有の草を描く。都市のプロップ数や選択判定には含めない。</summary>
[RequireComponent(typeof(TerrainManager))]
public sealed class GroundGrassRenderer : MonoBehaviour
{
    const int Size = GroundGrassField.Size, Tile = GroundGrassMesh.Size;
    const int Levels = GroundGrassMesh.Levels;
    readonly Dictionary<Vector2Int, GroundGrassField> fields = new();
    readonly List<Vector2Int> expired = new();
    readonly List<GroundGrassField> pending = new();
    readonly Plane[] planes = new Plane[6];
    readonly GroundPlantPool pool = new();
    int used;
    TerrainManager terrain;
    GroundGrassMesh blades;
    GraphicsQuality quality;
    int cover, epoch;
    Shader shader;
    Coroutine worker;
    bool building;
    Vector3 focus;
    LodViewState view;
    int cityRevision;
    long surfaceRevision;
    bool shadowsEnabled;

    void Awake() => terrain = GetComponent<TerrainManager>();

    void OnEnable()
    {
        RoadEdgeSurface.CoverageChanged += OnCoverageChanged;
        StreetGrass.Changed += OnCoverageChanged;
    }

    void OnDisable()
    {
        RoadEdgeSurface.CoverageChanged -= OnCoverageChanged;
        StreetGrass.Changed -= OnCoverageChanged;
        Release();
    }

    // 接写への切り替えは都市や地形の版を進めない。補完面と道路の芝・雑草が掛かる小区画だけ草を焼き直す。
    void OnCoverageChanged(Rect area)
    {
        foreach (var field in fields.Values)
            if (field.area.Overlaps(area))
            {
                field.Invalidate();
                view = default;
            }
    }

    void Release()
    {
        if (worker != null) RenderWorkScheduler.Stop(this, worker);
        worker = null;
        building = false;
        pool.Clear();
        used = 0;
        foreach (var field in fields.Values) field.Dispose();
        fields.Clear();
        pending.Clear();
        if (blades != null)
            foreach (var mesh in blades.meshes) if (mesh != null) Destroy(mesh);
        blades = null;
    }

    void LateUpdate()
    {
        int last = used;
        used = 0;
        RenderGrass(last);
        pool.HideUnused(used, last);
    }

    void RenderGrass(int last)
    {
        var camera = Camera.main;
        var city = CityDataCache.Instance;
        if (!GraphicsConfig.Grass || !terrain.isActiveAndEnabled || !terrain.HasTerrainSettings ||
            city == null || !city.IsComplete || !terrain.ActiveGroundCover.HasGrass ||
            camera == null || !SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf))
        {
            if (blades != null) Release();
            return;
        }
        if (epoch != terrain.TerrainEpoch || cover != terrain.ActiveGroundCover.groundCover || quality != GraphicsConfig.Quality)
        {
            Release();
            epoch = terrain.TerrainEpoch;
            cover = terrain.ActiveGroundCover.groundCover;
            quality = GraphicsConfig.Quality;
        }
        if (UndergroundView.IsActive || InteriorMode.IsShowingRoom || (PropManager.Instance != null && !PropManager.Instance.IsVisible) ||
            (GameStateManager.Instance != null && !GameStateManager.Instance.IsWorldVisible)) return;

        var position = camera.transform.position;
        float height = position.y - Utils.GetGroundHeight(position);
        if (height > 120f || height < -8f)
        {
            if (blades != null) Release();
            return;
        }

        if (blades == null)
        {
            if (shader == null) shader = Resources.Load<Shader>("Shaders/GroundGrass");
            if (shader == null || !shader.isSupported) return;
            blades = new GroundGrassMesh(cover, quality);
            building = true;
            worker = RenderWorkScheduler.Start(this, Prepare(), "GroundGrass", () => false, RenderWorkPriority.Low);
        }

        // 静止中は前回の配置を残す。準備中の小区画が使えるようになったときだけ再判定する。
        bool shadows = GraphicsConfig.SunShadows && GraphicsConfig.PropShadows;
        if (!view.Update(camera, .12f) && last > 0 && pending.Count == 0 && !building &&
            cityRevision == city.Revision && surfaceRevision == terrain.SignatureRevision && shadowsEnabled == shadows)
        {
            used = last;
            return;
        }
        shadowsEnabled = shadows;
        cityRevision = city.Revision;
        surfaceRevision = terrain.SignatureRevision;
        focus = new Vector3(position.x, 0, position.z);
        GeometryUtility.CalculateFrustumPlanes(camera, planes);
        UpdateFields(city);
        if (blades.meshes[Levels - 1] == null) return;
        float projection = DrawLodEvaluator.GetTanHalfFov(camera) / Mathf.Tan(23 * Mathf.Deg2Rad);
        foreach (var field in fields.Values)
        {
            if (field.texture == null || field.bounds.SqrDistance(position) >= blades.distance * blades.distance) continue;
            var bounds = field.bounds;
            bounds.Expand(4);
            if (GeometryUtility.TestPlanesAABB(planes, bounds)) Draw(camera, position, projection, field);
        }
    }

    void UpdateFields(CityDataCache city)
    {
        // 退避側だけ一区画分の余裕を持たせ、境界付近の小さな移動で作り直さない。
        float range = blades.distance + Size * .72f;
        float retire = range + Size;
        expired.Clear();
        foreach (var pair in fields)
            if ((pair.Value.center - focus).sqrMagnitude > retire * retire) expired.Add(pair.Key);
        foreach (var key in expired)
        {
            fields[key].Dispose();
            fields.Remove(key);
        }

        pending.Clear();
        for (int z = Mathf.FloorToInt((focus.z - range) / Size); z <= Mathf.FloorToInt((focus.z + range) / Size); z++)
        for (int x = Mathf.FloorToInt((focus.x - range) / Size); x <= Mathf.FloorToInt((focus.x + range) / Size); x++)
        {
            var center = new Vector3((x + .5f) * Size, 0, (z + .5f) * Size);
            if ((center - focus).sqrMagnitude > range * range ||
                Mathf.Abs(center.x) > (terrain.GetMapWidth() + Size) * .5f ||
                Mathf.Abs(center.z) > (terrain.GetMapHeight() + Size) * .5f) continue;
            var key = new Vector2Int(x, z);
            if (!fields.TryGetValue(key, out var field)) fields.Add(key, field = new GroundGrassField(key));
            if (field.revision != city.Revision || field.surfaceRevision != terrain.SignatureRevision)
                pending.Add(field);
        }
        if (pending.Count > 1) pending.Sort(ByDistance);
    }

    int ByDistance(GroundGrassField a, GroundGrassField b)
        => (b.center - focus).sqrMagnitude.CompareTo((a.center - focus).sqrMagnitude);

    IEnumerator Prepare()
    {
        var build = blades.Build();
        while (true)
        {
            if (building)
            {
                building = build.MoveNext();
                view = default;
            }
            if (pending.Count == 0 && !building) { yield return null; continue; }
            if (pending.Count != 0 && CityDataCache.Instance != null && CityDataCache.Instance.IsSettled)
            {
                var field = pending[pending.Count - 1];
                pending.RemoveAt(pending.Count - 1);
                field.Refresh(terrain, CityDataCache.Instance, cover, shader);
                view = default;
            }
            else if (!building) { yield return null; continue; }
            yield return RenderWorkScheduler.Continue;
        }
    }

    void Draw(Camera camera, Vector3 position, float projection, GroundGrassField field)
    {
        field.material.SetVector("_GrassView", new Vector4(position.x, position.y, position.z, blades.distance));

        for (int z = 0; z < Size; z += Tile)
        for (int x = 0; x < Size; x += Tile)
        {
            var center = field.bounds.center + new Vector3(x - (Size - Tile) * .5f, 0, z - (Size - Tile) * .5f);
            float distance = (center - position).magnitude;
            if (distance >= blades.distance + Tile) continue;
            bool shadows = shadowsEnabled && distance < blades.shadowDistance;
            float width = Tile + (shadows ? 5 : 1);
            if (!GeometryUtility.TestPlanesAABB(planes, new Bounds(center, new Vector3(width, field.bounds.size.y, width)))) continue;
            int level = blades.Level(camera.orthographic ? 1 : distance, projection);
            while (blades.meshes[level] == null) level++;
            int turn = (int)(StableSample<int>.Rank(center.x, center.z, 17) & 3);
            pool.Draw(transform, used++, field, blades.meshes[level], center, Quaternion.Euler(0, turn * 90, 0),
                Vector3.one, Tile, shadows);
        }
    }
}

/// <summary>草と作物は視野に入った小区画の分だけ描画枠を使い回す。メッシュと材質は呼び出し側が持つ。</summary>
internal sealed class GroundPlantPool
{
    readonly List<(MeshFilter filter, MeshRenderer renderer)> pool = new();

    internal void Draw(Transform parent, int index, GroundGrassField field, Mesh mesh, Vector3 center, Quaternion rotation,
        Vector3 scale, float tile, bool shadows)
    {
        if (index == pool.Count)
        {
            var obj = new GameObject("Grass");
            obj.transform.SetParent(parent, false);
            pool.Add((obj.AddComponent<MeshFilter>(), obj.AddComponent<MeshRenderer>()));
        }
        var (filter, renderer) = pool[index];
        var t = filter.transform;
        if (t.position != center || t.rotation != rotation) t.SetPositionAndRotation(center, rotation);
        if (t.localScale != scale) t.localScale = scale;
        if (filter.sharedMesh != mesh) filter.sharedMesh = mesh;
        if (renderer.sharedMaterial != field.material) renderer.sharedMaterial = field.material;
        // 頂点で接地するため、高低差もカリング範囲に入れる。
        renderer.localBounds = new Bounds(Vector3.zero, new Vector3(tile + 2, field.bounds.size.y / scale.y, tile + 2));
        var mode = shadows ? ShadowCastingMode.TwoSided : ShadowCastingMode.Off;
        if (renderer.shadowCastingMode != mode) renderer.shadowCastingMode = mode;
        if (!renderer.enabled) renderer.enabled = true;
    }

    internal void HideUnused(int used, int last)
    {
        for (int i = used; i < last && i < pool.Count; i++) pool[i].renderer.enabled = false;
    }

    internal void Clear()
    {
        foreach (var part in pool)
        {
            if (part.renderer == null) continue;
            part.renderer.enabled = false;
            Object.Destroy(part.filter.gameObject);
        }
        pool.Clear();
    }
}
