using UnityEngine;

/// <summary>
/// Pixel generators for the particle textures of FireEffectFactory. Everything is computed from noise,
/// so the effects need no image assets. Row 0 is the bottom of the texture, as in Unity's UV space.
/// </summary>
public static class FireEffectTextures
{
    /// <summary>Flame flipbook: each row is one tongue of flame, its life running left to right.</summary>
    public const int FLAME_CELL = 64;
    public const int FLAME_FRAMES = 8;
    public const int FLAME_VARIANTS = 4;

    /// <summary>Puff sheet: a grid of differently shaped puffs, PUFF_GRID per side.</summary>
    public const int PUFF_CELL = 128;
    public const int PUFF_GRID = 2;

    public const int SPARK_SIZE = 32;

    /// <summary>Lumps making up one puff: one large mass plus smaller ones on and around it.</summary>
    private const int PUFF_LUMPS = 9;

    /// <summary>
    /// A tongue of flame with a rounded base and a tip bending sideways. Over its frames it grows, its ragged edge
    /// travels upward, then it lifts off its base and tears apart from the top, so a particle playing the row once
    /// over its lifetime licks upward instead of sliding as a fixed picture.
    /// </summary>
    public static Color32[] BuildFlameSheet()
    {
        int cell = FLAME_CELL;
        int width = cell * FLAME_FRAMES;
        var pixels = new Color32[width * cell * FLAME_VARIANTS];

        for (int row = 0; row < FLAME_VARIANTS; row++)
        {
            float seed = row * 11.7f;
            for (int frame = 0; frame < FLAME_FRAMES; frame++)
            {
                float t = frame / (float)(FLAME_FRAMES - 1);
                float scroll = t * 1.6f;
                float grow = Mathf.Lerp(0.62f, 1f, SmoothStep01(0f, 0.35f, t));
                float lift = t * t;
                float tear = SmoothStep01(0.35f, 1f, t);

                for (int y = 0; y < cell; y++)
                {
                    float v = (y + 0.5f) / cell;
                    // Height within the tongue; above 1 is past its tip.
                    float vv = Mathf.Min(v / grow, 1.5f);
                    float vc = Mathf.Min(vv, 1f);
                    float bend = (Fbm(vv * 1.6f + 1.3f + seed - scroll * 0.6f, 4.1f + seed, 2) - 0.5f) * 0.75f * Mathf.Pow(vc, 1.5f);
                    // Widest at about a fifth of the height, where vc^0.46 = 0.5.
                    float halfWidth = vv > 1f ? 0f : Mathf.Sin(Mathf.PI * Mathf.Pow(vc, 0.46f)) * 0.72f;
                    float verticalFade = (1f - SmoothStep01(0.7f, 1f, vv) * 0.5f)
                                         * SmoothStep01(lift * 0.45f, 0.14f + lift * 0.6f, vv)
                                         * (1f - SmoothStep01(0.92f, 1f, vv));
                    float rowTear = tear * (0.35f + 0.65f * vc);

                    for (int x = 0; x < cell; x++)
                    {
                        float u = (x + 0.5f) / cell;
                        float ax = Mathf.Abs(u - 0.5f - bend) * 2f;

                        float ragged = (Fbm(u * 5f + 3.1f + seed, v * 3.5f + 7.7f + seed - scroll, 3) - 0.5f) * (0.25f + 0.75f * vv);
                        float w = Mathf.Max(halfWidth + ragged, 0f);
                        float alpha = (1f - SmoothStep01(w * 0.2f, w, ax)) * verticalFade;

                        float holes = Fbm(u * 6f + 9.2f + seed, v * 5f + 2.4f + seed - scroll * 1.5f, 2);
                        alpha *= SmoothStep01(rowTear * 0.75f, rowTear * 0.75f + 0.2f, holes + (1f - rowTear) * 0.3f);
                        // Keep the cell's rim clear so neighboring frames never bleed in under filtering.
                        alpha *= SmoothStep01(0f, 0.06f, Mathf.Min(Mathf.Min(u, 1f - u), 1f - v));

                        float core = (1f - ax / Mathf.Max(w, 1e-3f)) * (1f - SmoothStep01(0.1f, 0.6f, vv)) * (1f - t * 0.7f);
                        Color rgb = Color.Lerp(new Color(1f, 0.78f, 0.45f), Color.white, Mathf.Clamp01(core));

                        pixels[(row * cell + y) * width + frame * cell + x] = new Color(rgb.r, rgb.g, rgb.b, Mathf.Clamp01(alpha));
                    }
                }
            }
        }

        return pixels;
    }

    /// <summary>
    /// Billowing puffs, each a cluster of rounded lumps melted into one mass like a head of cauliflower.
    /// lit: surface normal XY in RG (encoded 0..1, in the puff's own U and V axes), self-shading in B, alpha in A;
    /// read by the lit mode of Custom/FireParticle, so it must be a linear texture.
    /// 爆破の火球と粉塵には、同じ凹凸に細かな濃淡を重ねた発光用と受光用の画像を使う。
    /// </summary>
    public static void BuildPuffSheets(out Color32[] lit, out Color32[] glow, out Color32[] blastCloud)
    {
        int cell = PUFF_CELL;
        int side = cell * PUFF_GRID;
        lit = new Color32[side * side];
        glow = new Color32[side * side];
        blastCloud = new Color32[side * side];

        var height = new float[cell * cell];
        var smooth = new float[cell * cell];
        var density = new float[cell * cell];
        var lumpX = new float[PUFF_LUMPS];
        var lumpY = new float[PUFF_LUMPS];
        var lumpRadius = new float[PUFF_LUMPS];

        for (int variant = 0; variant < PUFF_GRID * PUFF_GRID; variant++)
        {
            // A dedicated generator keeps the shapes identical on every run without touching UnityEngine.Random.
            var random = new System.Random(100 + variant);
            lumpRadius[0] = 0.5f;
            for (int i = 1; i < PUFF_LUMPS; i++)
            {
                float angle = (float)random.NextDouble() * 2f * Mathf.PI;
                float distance = Mathf.Lerp(0.15f, 0.52f, (float)random.NextDouble());
                // Lumps stay inside the cell with a clear margin, so neighboring puffs never bleed in under filtering.
                lumpRadius[i] = Mathf.Min(Mathf.Lerp(0.2f, 0.4f, (float)random.NextDouble()), 0.9f - distance);
                lumpX[i] = Mathf.Cos(angle) * distance;
                lumpY[i] = Mathf.Sin(angle) * distance;
            }

            for (int y = 0; y < cell; y++)
            {
                float py = ((y + 0.5f) / cell - 0.5f) * 2f;
                for (int x = 0; x < cell; x++)
                {
                    float px = ((x + 0.5f) / cell - 0.5f) * 2f;
                    float sum = 0f;
                    float cap = 0f;
                    for (int i = 0; i < PUFF_LUMPS; i++)
                    {
                        float dx = px - lumpX[i];
                        float dy = py - lumpY[i];
                        float r = lumpRadius[i];
                        float f = Mathf.Max(1f - (dx * dx + dy * dy) / (r * r), 0f);
                        sum += f * f;
                        cap = Mathf.Max(cap, Mathf.Sqrt(f) * r);
                    }
                    density[y * cell + x] = sum;
                    // Sphere caps give the relief; the summed density fills the creases between them.
                    height[y * cell + x] = cap * 0.75f + 0.22f * (1f - Mathf.Exp(-1.5f * sum));
                }
            }

            // Blur the height so the remaining creases shade softly instead of drawing an outline around each lump.
            for (int y = 0; y < cell; y++)
            {
                for (int x = 0; x < cell; x++)
                {
                    float sum = 0f;
                    for (int oy = -2; oy <= 2; oy++)
                    {
                        int sy = Mathf.Clamp(y + oy, 0, cell - 1);
                        for (int ox = -2; ox <= 2; ox++)
                        {
                            sum += height[sy * cell + Mathf.Clamp(x + ox, 0, cell - 1)];
                        }
                    }
                    smooth[y * cell + x] = sum / 25f;
                }
            }

            int originX = variant % PUFF_GRID * cell;
            int originY = variant / PUFF_GRID * cell;
            // Height and XY share the half-cell as their unit; the factor below sets how deep the relief shades.
            float slopeScale = cell * 0.5f * 0.8f;

            for (int y = 0; y < cell; y++)
            {
                float v = (y + 0.5f) / cell;
                for (int x = 0; x < cell; x++)
                {
                    float u = (x + 0.5f) / cell;
                    float d = density[y * cell + x];
                    float wisp = Fbm(u * 6f + 13.7f + variant * 17.3f, v * 6f + 5.2f + variant * 9.1f, 3);
                    float alpha = SmoothStep01(0f, 0.5f, d * (0.45f + 1.1f * wisp));

                    float hx = (smooth[y * cell + Mathf.Min(x + 1, cell - 1)] - smooth[y * cell + Mathf.Max(x - 1, 0)]) * 0.5f;
                    float hy = (smooth[Mathf.Min(y + 1, cell - 1) * cell + x] - smooth[Mathf.Max(y - 1, 0) * cell + x]) * 0.5f;
                    var normal = new Vector3(-hx * slopeScale, -hy * slopeScale, 1f).normalized;

                    // The thin rim receives less light.
                    float shade = Mathf.Lerp(0.78f, 1f, SmoothStep01(0f, 0.6f, d)) * Mathf.Lerp(0.9f, 1f, wisp);
                    int index = (originY + y) * side + originX + x;
                    lit[index] = new Color(normal.x * 0.5f + 0.5f, normal.y * 0.5f + 0.5f, shade, alpha);

                    // 薄い所から崩れる輪郭と、厚い所だけが黄白色に光る芯を同じ密度から作る。
                    float grain = Fbm(u * 19f + variant * 5f, v * 19f, 3);
                    float mass = smooth[y * cell + x] * 1.35f + 1.5f * (wisp - 0.5f) + 0.9f * (grain - 0.5f);
                    float radiusSq = (u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f);
                    float opacity = SmoothStep01(-0.12f, 0.88f, mass) * (1f - SmoothStep01(0.04f, 0.24f, radiusSq));
                    float heat = SmoothStep01(0.25f, 0.95f, mass);
                    glow[index] = new Color(0.68f + 0.32f * heat, 0.36f + 0.64f * heat, heat, opacity);
                    blastCloud[index] = new Color(normal.x * 0.5f + 0.5f, normal.y * 0.5f + 0.5f, shade * (0.65f + 0.35f * heat), opacity);
                }
            }
        }
    }

    /// <summary>A tiny point of light with an overexposed white center.</summary>
    public static Color32[] BuildSpark()
    {
        int size = SPARK_SIZE;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            float v = (y + 0.5f) / size;
            for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size;
                float radius = new Vector2((u - 0.5f) * 2f, (v - 0.5f) * 2f).magnitude;
                float alpha = Mathf.Pow(Mathf.Clamp01(1f - radius), 3f);

                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        return pixels;
    }

    /// <summary>
    /// GLSL-style smoothstep. Mathf.SmoothStep interpolates from -> to and cannot be used for this.
    /// </summary>
    private static float SmoothStep01(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / Mathf.Max(edge1 - edge0, 1e-5f));
        return t * t * (3f - 2f * t);
    }

    private static float Fbm(float x, float y, int octaves)
    {
        float sum = 0f;
        float amplitude = 0.5f;
        float frequency = 1f;
        float normalizer = 0f;

        for (int i = 0; i < octaves; i++)
        {
            sum += Mathf.PerlinNoise(x * frequency, y * frequency) * amplitude;
            normalizer += amplitude;
            amplitude *= 0.5f;
            frequency *= 2.03f;
        }

        return sum / Mathf.Max(normalizer, 1e-5f);
    }
}
