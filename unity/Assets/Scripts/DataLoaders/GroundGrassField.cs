using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

/// <summary>草の根元で読む小区画の地表。外周を生え際の幅だけ重ね、隣の区画の障害物も反映する。</summary>
internal sealed class GroundGrassField
{
    internal const int Size = GroundGrassMesh.Size * 4;
    const int Samples = 4;
    const int Border = 5;
    readonly int resolution;
    const float Margin = (Border + .5f) / Samples;
    internal readonly Rect area;
    internal readonly Vector3 center;
    internal Material material;
    internal Bounds bounds;
    internal Texture2D texture;
    internal int revision = -1;
    internal long surfaceRevision = -1;
    long terrainStamp;
    int obstacleStamp;
    bool ready;

    internal GroundGrassField(Vector2Int key)
        : this(new Vector3((key.x + .5f) * Size, 0, (key.y + .5f) * Size), Size) { }

    internal GroundGrassField(Vector3 center, float span)
    {
        this.center = center;
        resolution = CeilToInt(span * Samples) + 1 + Border * 2;
        float width = (float)resolution / Samples;
        area = new Rect(center.x - width * .5f, center.z - width * .5f, width, width);
    }

    internal void Invalidate()
    {
        revision = -1;
        ready = false;
    }

    internal void Refresh(TerrainManager terrain, CityDataCache cache, int cover, Shader shader)
    {
        if (!terrain.HasCurrentSurface(area)) return;
        long surface = terrain.GetTerrainSignature(area);
        var obstacles = cache.ObstaclesIn(area, forGrass: true);
        int stamp = 0;
        foreach (var obstacle in obstacles)
            stamp = unchecked(stamp * 31 + System.HashCode.Combine(obstacle.key, obstacle.signature));
        if (!ready || surface != terrainStamp || stamp != obstacleStamp)
        {
            if (!Bake(terrain, obstacles, cover, shader)) return;
            terrainStamp = surface;
            obstacleStamp = stamp;
            ready = true;
        }
        revision = cache.Revision;
        surfaceRevision = terrain.SignatureRevision;
    }

    internal bool BakeCrop(PropGeometry.Region crop, Shader shader)
        => Bake(null, null, 0, shader, crop);

    bool Bake(TerrainManager terrain, List<PropObstacleItem> obstacles, int cover, Shader shader, PropGeometry.Region crop = null)
    {
        var reference = crop == null ? new Vector3(Clamp(center.x, -terrain.GetMapWidth() * .5f + 1, terrain.GetMapWidth() * .5f - 1), 0,
            Clamp(center.z, -terrain.GetMapHeight() * .5f + 1, terrain.GetMapHeight() * .5f - 1)) :
            new Vector3(Clamp(center.x, crop.bounds.xMin, crop.bounds.xMax), 0, Clamp(center.z, crop.bounds.yMin, crop.bounds.yMax));
        if (!Utils.TryGetTerrainGrid(reference, out var origin, out var step)) return false;
        int x0 = FloorToInt((area.xMin - origin.x) / step.x);
        int z0 = FloorToInt((area.yMin - origin.y) / step.y);
        int nx = CeilToInt(area.width / step.x) + 3, nz = CeilToInt(area.height / step.y) + 3;
        var heights = new float[nx * nz];
        Utils.ReadGroundHeightGrid(reference, x0, z0, nx, nz, heights);
        var raster = new ForestOverview.Raster { bounds = area, width = resolution, height = resolution };
        var land = new bool[resolution * resolution];
        if (crop != null) ForestOverview.Fill(raster, crop, default, i => land[i] = true);
        else
        {
            System.Array.Fill(land, true);
            foreach (var obstacle in obstacles)
                if (obstacle.polygon != null && obstacle.polygon.Count >= 3)
                    ForestOverview.FillObstacle(raster, obstacle, default, i => land[i] = false);
            RoadEdgeSurface.ExcludeGrass(raster, i => land[i] = false);
        }

        // Strips of grass on top of close-up roads (StreetGrass) have their own height and length, in meters and as a multiple of wild grass.
        var raised = crop == null ? new Vector2[land.Length] : null;
        bool anyRaised = false;
        if (crop == null)
            StreetGrass.Paint(area, (point, amount) =>
            {
                int x = (int)((point.x - area.xMin) * Samples), z = (int)((point.z - area.yMin) * Samples);
                if (x < 0 || z < 0 || x >= resolution || z >= resolution) return;
                ref Vector2 cell = ref raised[z * resolution + x];
                if (amount > cell.y) cell = new Vector2(point.y, amount);
                anyRaised = true;
            });

        float baseHeight = Utils.GetGroundHeight(reference);
        float min = float.PositiveInfinity, max = float.NegativeInfinity;
        var pixels = new Color[land.Length];
        for (int z = 0; z < resolution; z++)
        for (int x = 0; x < resolution; x++)
        {
            int i = z * resolution + x;
            float wx = area.xMin + (x + .5f) / Samples, wz = area.yMin + (z + .5f) / Samples;
            float u = (wx - origin.x) / step.x - x0, v = (wz - origin.y) / step.y - z0;
            int k = (int)v * nx + (int)u;
            float a = heights[k], b = heights[k + 1], c = heights[k + nx], d = heights[k + nx + 1];
            u -= (int)u; v -= (int)v;
            // 沿面パネルと同じ対角線で補間する。標高は小区画の中心からの差にし、高地でも半精度で葉が浮かないようにする。
            bool lower = u + v <= 1;
            float h = lower ? a + (b - a) * u + (c - a) * v : d + (b - d) * (1 - v) + (c - d) * (1 - u);
            float slope = 0;
            if (crop == null)
            {
                // 根元が乗る三角形の勾配を使い、斜面の向きで草丈が変わらないようにする。
                float dx = (lower ? b - a : d - c) / step.x;
                float dz = (lower ? c - a : d - b) / step.y;
                slope = Sqrt(dx * dx + dz * dz);
                land[i] &= h > .05f && slope < 1.23f && Abs(wx) < terrain.GetMapWidth() * .5f && Abs(wz) < terrain.GetMapHeight() * .5f;
            }
            pixels[i].r = h - baseHeight;
            if (!land[i]) continue;
            min = Min(min, h); max = Max(max, h);
            float patch = PerlinNoise(wx * .47f + 121.71f, wz * .47f + 225.47f);
            float tuft = PerlinNoise(wx * 1.82f + 121.71f, wz * 1.82f + 225.47f);
            float clump = SmoothStep(0, 1, InverseLerp(.31f, .72f, patch * .75f + tuft * .25f));
            float amount = cover == Constants.GROUND_COVER_LUSH ? Lerp(.36f, 1.38f, clump)
                : cover == Constants.GROUND_COVER_SEMI_ARID ? Lerp(.04f, 1.12f, clump) : Lerp(.39f, 1.09f, clump);
            pixels[i].g = crop != null ? Lerp(.83f, 1.04f, clump) : amount * (1 - SmoothStep(0, 1, InverseLerp(.55f, 1.23f, slope)));
            pixels[i].b = PerlinNoise(wx * .176f + 7, wz * .176f + 13);
            pixels[i].a = tuft;
        }
        if (anyRaised)
            foreach (var cell in raised)
                if (cell.y > 0f) { min = Min(min, cell.x); max = Max(max, cell.x); }
        if (min > max)
        {
            Dispose();
            return true;
        }

        var weights = ForestOverview.EdgeWeights(raster, land, crop != null ? .67f : .85f, default);
        for (int i = 0; i < pixels.Length; i++)
            pixels[i].g *= crop != null ? InverseLerp(.18f, 1, weights[i]) : weights[i];
        if (anyRaised) Raise(pixels, raised, baseHeight);
        if (texture == null)
            texture = new Texture2D(resolution, resolution, TextureFormat.RGBAHalf, false, true)
                { name = "Grass field", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        texture.SetPixels(pixels);
        texture.Apply(false);
        if (material == null) material = new Material(shader) { enableInstancing = SystemInfo.supportsInstancing };
        material.SetTexture("_GrassField", texture);
        material.SetFloat("_Crop", crop == null ? 0 : 1);
        material.SetVector("_GrassArea", new Vector4(area.xMin, area.yMin, 1 / area.width, baseHeight));
        float span = area.width - 2 * Margin + 2;
        bounds = new Bounds(center + Vector3.up * ((min + max) * .5f), new Vector3(span, max - min + 3, span));
        return true;
    }

    // The field is read with interpolation, so cells around a strip take its height too and let only the length run out there.
    void Raise(Color[] pixels, Vector2[] raised, float baseHeight)
    {
        for (int z = 0; z < resolution; z++)
        for (int x = 0; x < resolution; x++)
        {
            int i = z * resolution + x;
            if (raised[i].y > 0f)
            {
                float wx = area.xMin + (x + .5f) / Samples, wz = area.yMin + (z + .5f) / Samples;
                pixels[i] = new Color(raised[i].x - baseHeight, raised[i].y, PerlinNoise(wx * .176f + 7, wz * .176f + 13), PerlinNoise(wx * 1.82f + 121.71f, wz * 1.82f + 225.47f));
                continue;
            }
            if (pixels[i].g > 0f) continue;
            float sum = 0f;
            int count = 0;
            for (int dz = Max(0, z - 1); dz <= Min(resolution - 1, z + 1); dz++)
            for (int dx = Max(0, x - 1); dx <= Min(resolution - 1, x + 1); dx++)
            {
                Vector2 near = raised[dz * resolution + dx];
                if (near.y <= 0f) continue;
                sum += near.x;
                count++;
            }
            if (count > 0) pixels[i].r = sum / count - baseHeight;
        }
    }

    internal void Dispose()
    {
        if (texture != null) Object.Destroy(texture);
        texture = null;
        if (material != null) Object.Destroy(material);
        material = null;
    }
}
