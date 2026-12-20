using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;
using Kind = FarmCropMesh.Kind;

/// <summary>敷地の表示と寿命には建物を使い、株は畝に沿った小区画ごとに距離と投影サイズで描き分ける。</summary>
public sealed class FarmCropRenderer : MonoBehaviour
{
    const float Tile = FarmCropMesh.Size;
    const int Tiles = 3;
    const int Last = FarmCropMesh.Levels - 1;

    internal sealed class Patch
    {
        internal MeshRenderer owner;
        internal Material original;
        internal PropGeometry.Region region;
        internal Kind kind;
        internal bool close, wasVisible;
        internal float span;
        internal Quaternion rotation;
        internal Vector3 center, scale;
        internal GroundGrassField field;
        internal float distance;

        // ホバーは地表の強調だけなので株を残す。ヒートマップなどで敷地を塗り替えたときは株で覆わない。
        internal bool Visible => owner != null && owner.enabled && !owner.forceRenderingOff
            && HoverMaterials.IsOriginalOrHover(original, owner.sharedMaterial);
    }

    readonly SpatialHash<Patch> index = new(32);
    readonly Dictionary<Kind, FarmCropMesh> models = new();
    readonly Dictionary<(Material source, float pitch), Material> soils = new();
    readonly List<IEnumerator> builds = new();
    readonly HashSet<Patch> resident = new();
    readonly List<Patch> pending = new(), expired = new();
    readonly GroundPlantPool pool = new();
    readonly Plane[] planes = new Plane[6];
    List<Patch> candidates = new();
    Vector3 lastQuery;
    LodViewState view;
    (GraphicsQuality quality, bool close, bool shadows) settings;
    bool dirty = true;
    int used;
    Shader shader;
    Coroutine worker;

    void Awake() => AssetPackStore.CityChanging += ClearSoils;
    void OnDestroy()
    {
        AssetPackStore.CityChanging -= ClearSoils;
        ClearSoils();
    }

    void ClearSoils()
    {
        foreach (var soil in soils.Values)
        {
            HoverMaterials.Release(soil);
            Destroy(soil);
        }
        soils.Clear();
    }

    void SetRange(float range)
    {
        foreach (var soil in soils.Values)
        {
            if (soil.GetFloat("_Range") == range) continue;
            soil.SetFloat("_Range", range);
            HoverMaterials.Refresh(soil);
        }
    }

    internal void Attach(MeshRenderer owner, OpenSpaceLayout.Plan plan, Material crop, Material[] sources, DrawLod lod)
    {
        // 作付けの材質は外観の選択結果。未知の品種はパックの地表の絵をそのまま見せる。
        Kind kind;
        switch (crop.name)
        {
            case "MAT_WHEAT_GOLD": kind = Kind.Wheat; break;
            case "MAT_WHEAT_GREEN": kind = Kind.GreenWheat; break;
            case "MAT_FIELD_RIDGE": kind = Kind.Vegetable; break;
            default: return;
        }
        if (!SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf)) return;
        shader ??= Resources.Load<Shader>("Shaders/GroundGrass");
        if (shader == null || !shader.isSupported) return;
        var member = owner.gameObject.AddComponent<FarmCropMember>();
        var materials = owner.sharedMaterials;
        Vector3 position = owner.transform.position;
        Vector2 origin = new(position.x, position.z);
        foreach (var surface in plan.Surfaces)
        {
            if (surface.Rows is not Vector2 along || surface.CropHeight <= 0 || surface.RowPitch <= 0) continue;
            float sx = surface.RowPitch * (kind == Kind.Vegetable ? 4 : 8) / Tile;
            // 標準の株を極端に伸縮する寸法の部品は地表の絵を使う。
            if (sx < .5f || sx > 2) continue;
            if (!soils.TryGetValue((crop, surface.RowPitch), out var soil))
            {
                var ground = Resources.Load<Shader>("Shaders/FarmGround");
                if (ground != null && ground.isSupported)
                {
                    soil = new Material(crop) { shader = ground };
                    soil.SetFloat("_Pitch", surface.RowPitch);
                    soil.SetTexture("_DirtDetailMap", Resources.Load<Texture2D>("Textures/path-dirt-detail"));
                    soils.Add((crop, surface.RowPitch), soil);
                }
            }
            if (soil != null)
                for (int i = 0; i < sources.Length; i++)
                    if (sources[i] != null && sources[i].name == crop.name && sources[i].shader == crop.shader) materials[i] = soil;
            Vector2 across = new(along.y, -along.x);
            Vector2 anchor = origin + surface.RowOrigin;
            var region = new PropGeometry.Region();
            void Ring(Vector2[] ring) => region.rings.Add(System.Array.ConvertAll(ring, p => p + origin));
            Ring(surface.Polygon);
            if (surface.Holes != null) foreach (var hole in surface.Holes) Ring(hole);
            region.bounds = PropGeometry.Bounds(region.rings[0]);
            var rows = PropGeometry.Bounds(System.Array.ConvertAll(region.rings[0], p =>
                new Vector2(Vector2.Dot(p - anchor, across), Vector2.Dot(p - anchor, along))));
            float width = Tile * Tiles * sx, depth = Tile * Tiles;
            float span = Sqrt(width * width + depth * depth);
            for (int z = FloorToInt(rows.yMin / depth); z < CeilToInt(rows.yMax / depth); z++)
            for (int x = FloorToInt(rows.xMin / width); x < CeilToInt(rows.xMax / width); x++)
            {
                Vector2 center = anchor + across * ((x + .5f) * width) + along * ((z + .5f) * depth);
                member.patches.Add(new Patch {
                    owner = owner, original = materials[0], kind = kind, region = region, close = lod == DrawLod.Close,
                    span = span, rotation = Quaternion.LookRotation(new Vector3(along.x, 0, along.y)),
                    center = new Vector3(center.x, 0, center.y), scale = new Vector3(sx, surface.CropHeight, 1)
                });
            }
        }
        owner.sharedMaterials = materials;
        member.Register(this);
    }

    internal void SetActive(List<Patch> patches, bool active)
    {
        dirty = true;
        foreach (var p in patches)
        {
            if (active) index.Add(p, p.center);
            else
            {
                index.Remove(p, p.center);
                Release(p);
            }
        }
    }

    void Release(Patch p)
    {
        resident.Remove(p);
        p.field?.Dispose();
        p.field = null;
    }

    void OnDisable()
    {
        SetRange(0);
        if (worker != null) RenderWorkScheduler.Stop(this, worker);
        worker = null;
        pool.Clear();
        used = 0;
        foreach (var p in resident) { p.field?.Dispose(); p.field = null; }
        resident.Clear();
        pending.Clear();
        builds.Clear();
        foreach (var model in models.Values)
            foreach (var mesh in model.meshes) if (mesh != null) Destroy(mesh);
        models.Clear();
        candidates.Clear();
        dirty = true;
    }

    void LateUpdate() => Render(Camera.main);

    void Render(Camera camera)
    {
        bool active = camera != null && GraphicsConfig.DetailModels && !UndergroundView.IsActive && !InteriorMode.IsShowingRoom
            && (GameStateManager.Instance == null || GameStateManager.Instance.IsWorldVisible);
        var next = (GraphicsConfig.Quality, GraphicsConfig.CloseModels, GraphicsConfig.SunShadows && GraphicsConfig.PropShadows);
        // 静止中も建物だけが非表示に切り替わることがある。変化がなければ描画中の株をそのまま残す。
        if (active && !view.Update(camera, .12f) && !dirty && settings == next && pending.Count == 0 && builds.Count == 0)
        {
            bool changed = false;
            foreach (var p in candidates)
                if (p.wasVisible != p.Visible) { changed = true; break; }
            if (!changed) return;
        }
        settings = next;
        int last = used;
        used = 0;
        pending.Clear();
        if (active) Draw(camera);
        else
        {
            view = default;
            SetRange(0);
        }
        pool.HideUnused(used, last);
    }

    void Draw(Camera camera)
    {
        var eye = camera.transform.position;
        var focus = new Vector3(eye.x, 0, eye.z);
        (float range, float detail, float shadow) = GraphicsConfig.Quality switch
        {
            GraphicsQuality.High => (85f, 1.35f, 29f),
            GraphicsQuality.Low => (48f, .6f, 10f),
            _ => (66f, 1f, 18f)
        };
        if (dirty || (focus - lastQuery).sqrMagnitude > 16f)
        {
            candidates = index.Query(focus, 110f);
            lastQuery = focus;
            dirty = false;
        }
        expired.Clear();
        foreach (var p in resident)
            if ((p.center - focus).sqrMagnitude > (range + 28) * (range + 28) ||
                p.owner.bounds.SqrDistance(eye) > (range + 20) * (range + 20)) expired.Add(p);
        foreach (var p in expired) Release(p);
        if (candidates.Count == 0) return;
        SetRange(range);
        GeometryUtility.CalculateFrustumPlanes(camera, planes);
        float projection = DrawLodEvaluator.GetTanHalfFov(camera) / (Tan(23 * Deg2Rad) * detail);
        foreach (var p in candidates)
        {
            p.wasVisible = p.Visible;
            if (!p.wasVisible) continue;
            var bounds = p.owner.bounds;
            if (bounds.SqrDistance(eye) > range * range) continue;
            p.distance = (p.center - focus).sqrMagnitude;
            float reach = range + p.span * .5f + 2;
            if (p.distance > reach * reach) continue;
            if (p.field == null)
            {
                var box = new Bounds(p.center + Vector3.up * bounds.center.y, new Vector3(p.span + 2, bounds.size.y + 4, p.span + 2));
                if (GeometryUtility.TestPlanesAABB(planes, box)) pending.Add(p);
                continue;
            }
            var field = p.field;
            if (field.texture == null || !GeometryUtility.TestPlanesAABB(planes, field.bounds)) continue;
            var meshes = models[p.kind].meshes;
            if (meshes[Last] == null) continue;
            field.material.SetVector("_GrassView", new Vector4(eye.x, eye.y, eye.z, range));
            for (int z = 0; z < Tiles; z++)
            for (int x = 0; x < Tiles; x++)
            {
                Vector3 center = field.bounds.center + p.rotation * new Vector3((x - 1) * Tile * p.scale.x, 0, (z - 1) * Tile);
                float distance = (center - eye).magnitude;
                if (distance > range + Tile) continue;
                bool shadows = settings.shadows && distance < shadow;
                float width = p.span / Tiles + (shadows ? 5 : 1);
                if (!GeometryUtility.TestPlanesAABB(planes, new Bounds(center, new Vector3(width, field.bounds.size.y, width)))) continue;
                float d = (camera.orthographic ? 1 : distance) * projection;
                int level = d < 6 ? 0 : d < 12 ? 1 : d < 22 ? 2 : d < 36 ? 3 : Last;
                if (!p.close || !settings.close) level = Max(2, level);
                if (settings.quality == GraphicsQuality.Low) level = Max(1, level);
                while (meshes[level] == null) level++;
                pool.Draw(transform, used++, field, meshes[level], center, p.rotation, p.scale, Tile, shadows);
            }
        }
        if (pending.Count > 1) pending.Sort((a, b) => b.distance.CompareTo(a.distance));
        if (pending.Count > 0 && worker == null)
            worker = RenderWorkScheduler.Start(this, Prepare(), "FarmCrop", () => false, RenderWorkPriority.Low);
    }

    IEnumerator Prepare()
    {
        while (true)
        {
            if (pending.Count == 0 && builds.Count == 0) { yield return null; continue; }
            view = default;
            if (pending.Count > 0)
            {
                var p = pending[pending.Count - 1];
                pending.RemoveAt(pending.Count - 1);
                if (p.Visible && p.owner.gameObject.activeInHierarchy)
                {
                    // 畝が斜めでも四隅を覆う。隣接区画の分まで同じ輪郭を使い、内部の継ぎ目では株を低くしない。
                    var field = new GroundGrassField(p.center, p.span);
                    if (field.BakeCrop(p.region, shader))
                    {
                        p.field = field;
                        resident.Add(p);
                        if (field.texture != null && !models.ContainsKey(p.kind))
                        {
                            var model = new FarmCropMesh();
                            models.Add(p.kind, model);
                            builds.Add(model.Build(p.kind));
                        }
                    }
                }
            }
            if (builds.Count > 0 && !builds[0].MoveNext()) builds.RemoveAt(0);
            yield return RenderWorkScheduler.Continue;
        }
    }
}

/// <summary>建物の退避・復元に合わせて作付けの範囲だけを登録し直す。</summary>
internal sealed class FarmCropMember : MonoBehaviour
{
    internal readonly List<FarmCropRenderer.Patch> patches = new();
    FarmCropRenderer host;

    internal void Register(FarmCropRenderer renderer)
    {
        host = renderer;
        if (isActiveAndEnabled) OnEnable();
    }

    void OnEnable() { if (host != null) host.SetActive(patches, true); }
    void OnDisable() { if (host != null) host.SetActive(patches, false); }
}
