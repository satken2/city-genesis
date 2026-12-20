using System;
using System.Collections.Generic;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

[Serializable]
public sealed class ForestOverviewResponse
{
    public List<PropScatterItem> scatters;
    public List<PropObstacleItem> obstacles;
    public JObject coastline;
}

/// <summary>Share area coverage across the entire map without storing tree coordinates.</summary>
public sealed class ForestOverview : IDisposable
{
    public sealed class Raster
    {
        public Rect bounds;
        public int width, height;
        public Color32[] pixels;
        public ulong hash; // FNV-1a of dimensions, bounds, and pixels, avoiding full texture recreation when refetched contents match
    }
    private static ForestOverview bound;
    private Texture2D coverage, detail;
    private Vector4 coverageMapping, detailMapping;
    private int detailHash = int.MinValue;
    private ulong publishedHash;
    private bool disposed;
    public bool Ready => coverage != null;

    public static Raster Build(ForestOverviewResponse response, TerrainManager.BackgroundHeightSnapshot background, CancellationToken cancel)
    {
        var regions = new List<(PropGeometry.Region region, int type, float density, float fadeWidth, bool allowWater)>();
        Rect bounds = new Rect();
        foreach (var scatter in response.scatters ?? new List<PropScatterItem>())
        {
            if (scatter.prop_type != 1 && scatter.prop_type != 2) continue;
            foreach (var region in PropGeometry.Parse(scatter.region))
            {
                bounds = regions.Count == 0 ? region.bounds : Union(bounds, region.bounds);
                regions.Add((region, scatter.prop_type, scatter.density, scatter.edge_fade_width, scatter.allow_water));
            }
        }
        float margin = Mathf.Max(8f, PropGeometry.WaterFadeWidth);
        bounds = Rect.MinMaxRect(bounds.xMin - margin, bounds.yMin - margin, bounds.xMax + margin, bounds.yMax + margin);
        float step = Mathf.Max(4, Mathf.Max(bounds.width, bounds.height) / 2048);
        var raster = new Raster { bounds = bounds, width = Mathf.Max(1, Mathf.CeilToInt(bounds.width / step)), height = Mathf.Max(1, Mathf.CeilToInt(bounds.height / step)) };
        raster.pixels = new Color32[raster.width * raster.height];
        bool[] land = null;
        if (response.coastline != null)
        {
            land = new bool[raster.pixels.Length];
            var coordinates = response.coastline["coordinates"] as JArray;
            if ((string)response.coastline["type"] == "Polygon") coordinates = new JArray { coordinates };
            foreach (var region in PropGeometry.Parse(coordinates)) Fill(raster, region, cancel, index => land[index] = true);
            if (background.Valid)
            {
                // Outside the city rect, classify land from background heights (same bilinear surface as the 3D background mesh) so forests do not stop at the city border.
                float dx = bounds.width / raster.width, dz = bounds.height / raster.height;
                Rect city = background.cityRect;
                for (int y = 0; y < raster.height; y++)
                {
                    cancel.ThrowIfCancellationRequested();
                    float wz = bounds.yMin + (y + .5f) * dz;
                    bool zInCity = wz >= city.yMin && wz <= city.yMax;
                    int row = y * raster.width;
                    for (int x = 0; x < raster.width; x++)
                    {
                        float wx = bounds.xMin + (x + .5f) * dx;
                        if (zInCity && wx >= city.xMin && wx <= city.xMax) continue;
                        if (background.Sample(wx, wz, out float h) && h > 1e-3f) land[row + x] = true;
                    }
                }
            }
        }
        float[] waterWeights = land != null ? EdgeWeights(raster, land, PropGeometry.WaterFadeWidth, cancel) : null;
        foreach (var item in regions)
            Fill(raster, item.region, cancel, index => {
                if (!item.allowWater && land != null && !land[index]) return;
                var position = new Vector2(bounds.xMin + (index % raster.width + .5f) * bounds.width / raster.width,
                    bounds.yMin + (index / raster.width + .5f) * bounds.height / raster.height);
                float density = item.density * PropGeometry.EdgeWeight(position, item.region, item.fadeWidth);
                if (!item.allowWater && waterWeights != null) density *= waterWeights[index];
                // Estimate coverage from projected canopy area, reflecting sparse boundary forests in terrain rendering too.
                byte amount = (byte)Mathf.RoundToInt(255 * (1 - Mathf.Exp(-Mathf.Max(0, density) * (item.type == 1 ? 16 : 36) / 10000)));
                var p = raster.pixels[index];
                if (item.type == 1) p.r = (byte)(255 - (255 - p.r) * (255 - amount) / 255);
                else p.g = (byte)(255 - (255 - p.g) * (255 - amount) / 255);
                raster.pixels[index] = p;
            });
        foreach (var obstacle in response.obstacles ?? new List<PropObstacleItem>())
        {
            if (obstacle.polygon == null || obstacle.polygon.Count < 3) continue;
            FillObstacle(raster, obstacle, cancel, index => raster.pixels[index] = default);
        }
        cancel.ThrowIfCancellationRequested();
        raster.hash = Hash(raster);
        return raster;
    }

    internal static void FillObstacle(Raster raster, PropObstacleItem obstacle, CancellationToken cancel, Action<int> write)
    {
        var region = new PropGeometry.Region();
        region.rings.Add(obstacle.polygon.ConvertAll(p => new Vector2(p[0], p[1])).ToArray());
        region.bounds = PropGeometry.Bounds(region.rings[0]);
        if (obstacle.holes != null)
            foreach (var hole in obstacle.holes)
                if (hole.Count >= 3) region.rings.Add(hole.ConvertAll(p => new Vector2(p[0], p[1])).ToArray());
        Fill(raster, region, cancel, write);
    }

    // 同じ距離場を森林の水際と草の生え際に使う。幅はワールド座標のメートルで指定する。
    // 二方向の走査で求め、画素ごとに海岸線全体を調べる処理を避ける。
    internal static float[] EdgeWeights(Raster raster, bool[] land, float fadeWidth, CancellationToken cancel)
    {
        int width = raster.width, height = raster.height;
        float dx = raster.bounds.width / width, dz = raster.bounds.height / height;
        float diagonal = Mathf.Sqrt(dx * dx + dz * dz), halfPixel = Mathf.Min(dx, dz) * .5f;
        var distances = new float[land.Length];
        for (int i = 0; i < distances.Length; i++) distances[i] = land[i] ? fadeWidth + halfPixel : 0f;
        for (int pass = 0; pass < 2; pass++)
        {
            int step = pass == 0 ? 1 : -1;
            for (int y = pass == 0 ? 0 : height - 1; y >= 0 && y < height; y += step)
            {
                cancel.ThrowIfCancellationRequested();
                for (int x = pass == 0 ? 0 : width - 1; x >= 0 && x < width; x += step)
                {
                    int index = y * width + x;
                    float distance = distances[index];
                    if (x - step >= 0 && x - step < width) distance = Mathf.Min(distance, distances[index - step] + dx);
                    if (y - step >= 0 && y - step < height)
                    {
                        int previous = index - step * width;
                        distance = Mathf.Min(distance, distances[previous] + dz);
                        if (x > 0) distance = Mathf.Min(distance, distances[previous - 1] + diagonal);
                        if (x + 1 < width) distance = Mathf.Min(distance, distances[previous + 1] + diagonal);
                    }
                    distances[index] = distance;
                }
            }
        }
        for (int i = 0; i < distances.Length; i++)
        {
            float t = Mathf.Clamp01((distances[i] - halfPixel) / fadeWidth);
            distances[i] = t * t * (3 - 2 * t);
        }
        return distances;
    }

    private static ulong Hash(Raster raster)
    {
        const ulong prime = 1099511628211UL;
        ulong hash = 14695981039346656037UL;
        void Mix(uint value) { unchecked { hash = (hash ^ value) * prime; } }
        Mix((uint)raster.width); Mix((uint)raster.height);
        Mix((uint)BitConverter.SingleToInt32Bits(raster.bounds.xMin)); Mix((uint)BitConverter.SingleToInt32Bits(raster.bounds.yMin));
        Mix((uint)BitConverter.SingleToInt32Bits(raster.bounds.width)); Mix((uint)BitConverter.SingleToInt32Bits(raster.bounds.height));
        foreach (var p in raster.pixels) Mix(p.r | (uint)p.g << 8 | (uint)p.b << 16 | (uint)p.a << 24);
        return hash;
    }

    private static Rect Union(Rect a, Rect b) => Rect.MinMaxRect(Mathf.Min(a.xMin,b.xMin), Mathf.Min(a.yMin,b.yMin), Mathf.Max(a.xMax,b.xMax), Mathf.Max(a.yMax,b.yMax));

    // Pair scanline intersections to fill polygons including holes with cost independent of tree count.
    internal static void Fill(Raster r, PropGeometry.Region region, CancellationToken cancel, Action<int> write)
    {
        var intersections = new List<float>();
        float dx = r.bounds.width / r.width, dz = r.bounds.height / r.height;
        int first = Mathf.Max(0, Mathf.CeilToInt((region.bounds.yMin - r.bounds.yMin) / dz - .5f));
        int last = Mathf.Min(r.height - 1, Mathf.FloorToInt((region.bounds.yMax - r.bounds.yMin) / dz - .5f));
        for (int y = first; y <= last; y++)
        {
            cancel.ThrowIfCancellationRequested();
            float z = r.bounds.yMin + (y + .5f) * dz;
            intersections.Clear();
            foreach (var ring in region.rings)
                for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                {
                    var a = ring[j]; var b = ring[i];
                    if ((a.y > z) != (b.y > z)) intersections.Add(a.x + (b.x - a.x) * (z - a.y) / (b.y - a.y));
                }
            intersections.Sort();
            for (int i = 0; i + 1 < intersections.Count; i += 2)
            {
                int left = Mathf.Max(0, Mathf.CeilToInt((intersections[i] - r.bounds.xMin) / dx - .5f));
                int right = Mathf.Min(r.width - 1, Mathf.FloorToInt((intersections[i + 1] - r.bounds.xMin) / dx - .5f));
                for (int x = left; x <= right; x++) write(y * r.width + x);
            }
        }
    }

    private static Vector4 Mapping(Rect r) => new Vector4(r.xMin, r.yMin, 1 / r.width, 1 / r.height);
    private static Texture2D Texture(int width, int height) => new Texture2D(width, height, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "Forest coverage" };
    public void Publish(Raster raster)
    {
        if (coverage != null && raster.hash == publishedHash) return;
        var next = Texture(raster.width, raster.height);
        next.SetPixels32(raster.pixels); next.Apply(false, true);
        var previous = coverage; coverage = next;
        coverageMapping = Mapping(raster.bounds);
        Bind();
        if (previous != null) UnityEngine.Object.Destroy(previous);
        publishedHash = raster.hash;
    }

    private void Bind()
    {
        bound = this;
        Shader.SetGlobalTexture("_ForestCoverage", coverage);
        Shader.SetGlobalVector("_ForestCoverageRect", coverageMapping);
        Shader.SetGlobalFloat("_ForestOverviewEnabled", 1);
        Shader.SetGlobalTexture("_ForestDetail", detail != null ? detail : Texture2D.blackTexture);
        Shader.SetGlobalVector("_ForestDetailRect", detailMapping);
    }

    public void UpdateDetail(List<Rect> rects, float chunkSize)
    {
        int hash = rects.Count;
        unchecked { foreach (var rect in rects) hash += rect.GetHashCode() * 397; }
        if (hash == detailHash) return;
        detailHash = hash;
        Rect bounds = rects.Count == 0 ? new Rect(0, 0, chunkSize, chunkSize) : rects[0];
        foreach (var rect in rects) bounds = Union(bounds, rect);
        bounds = Rect.MinMaxRect(bounds.xMin - chunkSize, bounds.yMin - chunkSize, bounds.xMax + chunkSize, bounds.yMax + chunkSize);
        int width = Mathf.Clamp(Mathf.RoundToInt(bounds.width / chunkSize), 1, 512), height = Mathf.Clamp(Mathf.RoundToInt(bounds.height / chunkSize), 1, 512);
        var pixels = new Color32[width * height];
        foreach (var rect in rects)
        {
            int x = Mathf.Clamp(Mathf.FloorToInt((rect.center.x - bounds.xMin) / bounds.width * width), 0, width - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt((rect.center.y - bounds.yMin) / bounds.height * height), 0, height - 1);
            pixels[y * width + x] = new Color32(255,255,255,255);
        }
        // Bake distance to boundaries first so each tree vertex reads the texture only once.
        var ready = (Color32[])pixels.Clone();
        int radius = Mathf.CeilToInt(100 / chunkSize) + 1;
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            if (ready[y * width + x].r == 0) continue;
            float distance = 100;
            for (int dz = -radius; dz <= radius; dz++) for (int dx = -radius; dx <= radius; dx++)
            {
                int xx = x + dx, yy = y + dz;
                if (xx >= 0 && xx < width && yy >= 0 && yy < height && ready[yy * width + xx].r != 0) continue;
                distance = Mathf.Min(distance, Mathf.Max(0, Mathf.Sqrt(dx * dx + dz * dz) - .5f) * chunkSize);
            }
            byte weight = (byte)Mathf.RoundToInt(255 * distance / 100);
            pixels[y * width + x] = new Color32(weight,weight,weight,255);
        }
        // Rewrite the same texture when dimensions match. Retain CPU pixels for rewriting (at most 512², 1MB).
        if (detail == null || detail.width != width || detail.height != height)
        {
            if (detail != null) UnityEngine.Object.Destroy(detail);
            detail = Texture(width, height);
        }
        detail.SetPixels32(pixels); detail.Apply(false, false);
        detailMapping = Mapping(bounds);
        if (bound == this)
        {
            Shader.SetGlobalTexture("_ForestDetail", detail);
            Shader.SetGlobalVector("_ForestDetailRect", detailMapping);
        }
    }

    public void SetLeafColor(int type, PropRenderModel model)
    {
        if (model.far.Count == 0) return;
        var material = model.far[0].material;
        string prop = type == 1 ? "_ForestPineColor" : "_ForestLeafColor";
        var baseColor = (material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor").linear : Color.white)
            * PropRenderModel.MeanShade(model.far);
        // Set base color immediately so terrain does not render black before async GPU readback completes.
        Shader.SetGlobalVector(prop, (Vector4)baseColor);
        var map = material.HasProperty("_BaseMap") ? material.GetTexture("_BaseMap") : null;
        if (map == null || !SystemInfo.supportsAsyncGPUReadback) return;

        // WebGPU does not support synchronous ReadPixels; downsample into an sRGB RGBA8 target and read back asynchronously without format conversion.
        var descriptor = new RenderTextureDescriptor(16, 16, GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormat.None);
        var target = new RenderTexture(descriptor)
        {
            name = "ForestLeafSample"
        };
        if (!target.Create())
        {
            UnityEngine.Object.Destroy(target);
            return;
        }
        var previous = RenderTexture.active;
        try
        {
            Graphics.Blit(map, target);
        }
        finally
        {
            RenderTexture.active = previous;
        }
        try
        {
            AsyncGPUReadback.Request(target, 0, request =>
            {
                try
                {
                    if (disposed || request.hasError || (bound != null && bound != this)) return;
                    var data = request.GetData<Color32>();
                    if (data.Length == 0) return;
                    Color mean = Color.clear;
                    float inv = 1f / data.Length;
                    for (int i = 0; i < data.Length; i++) mean += ((Color)data[i]).linear * inv;
                    Shader.SetGlobalVector(prop, (Vector4)(baseColor * mean));
                }
                finally
                {
                    if (target != null)
                    {
                        target.Release();
                        UnityEngine.Object.Destroy(target);
                    }
                }
            });
        }
        catch
        {
            target.Release();
            UnityEngine.Object.Destroy(target);
            throw;
        }
    }

    public void Dispose()
    {
        disposed = true;
        if (bound == this)
        {
            bound = null;
            Shader.SetGlobalFloat("_ForestOverviewEnabled", 0);
            Shader.SetGlobalTexture("_ForestCoverage", Texture2D.blackTexture);
            Shader.SetGlobalTexture("_ForestDetail", Texture2D.blackTexture);
        }
        if (coverage != null) UnityEngine.Object.Destroy(coverage);
        if (detail != null) UnityEngine.Object.Destroy(detail);
        coverage = detail = null; detailHash = int.MinValue;
    }
}
