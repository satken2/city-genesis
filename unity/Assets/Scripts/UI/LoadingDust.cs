using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(CanvasRenderer))]
public sealed class LoadingDust : MaskableGraphic
{
    private const int ParticleCount = 84;
    private const float Diagonal = .7071068f;
    private static readonly Vector2[] Directions =
    {
        Vector2.right, new Vector2(Diagonal, Diagonal),
        Vector2.up, new Vector2(-Diagonal, Diagonal),
        Vector2.left, new Vector2(-Diagonal, -Diagonal),
        Vector2.down, new Vector2(Diagonal, -Diagonal)
    };

    private struct Particle
    {
        public float X;
        public float StartHeight;
        public float RiseDuration;
        public float Radius;
        public float Sway;
        public float Phase;
        public float TwinkleSpeed;
    }

    private readonly Particle[] _particles = new Particle[ParticleCount];

    public static LoadingDust Create(Transform parent)
    {
        var go = new GameObject("LoadingDust", typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        // Draw over the overlay's background, behind its logo and text.
        go.transform.SetAsFirstSibling();

        var dust = go.AddComponent<LoadingDust>();
        dust.raycastTarget = false;
        dust.rectTransform.anchorMin = Vector2.zero;
        dust.rectTransform.anchorMax = Vector2.one;
        dust.rectTransform.offsetMin = dust.rectTransform.offsetMax = Vector2.zero;
        return dust;
    }

    protected override void Awake()
    {
        base.Awake();
        // Stagger the particles so the full screen is populated as soon as the overlay appears.
        var random = new System.Random(57);
        for (int i = 0; i < _particles.Length; i++)
        {
            float size = (float)random.NextDouble();
            _particles[i] = new Particle
            {
                X = (float)random.NextDouble(),
                StartHeight = (i + (float)random.NextDouble()) / _particles.Length,
                RiseDuration = Mathf.Lerp(18f, 34f, (float)random.NextDouble()),
                Radius = Mathf.Lerp(1.6f, 4.0f, size * size),
                Sway = Mathf.Lerp(10f, 30f, (float)random.NextDouble()),
                Phase = (float)random.NextDouble() * 2f * Mathf.PI,
                TwinkleSpeed = Mathf.Lerp(1.5f, 4f, (float)random.NextDouble())
            };
        }
    }

    private void Update()
    {
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect rect = rectTransform.rect;
        float scale = Mathf.Clamp(rect.height / 1080f, .75f, 2f);
        float time = Time.unscaledTime;

        foreach (var particle in _particles)
        {
            float height = Mathf.Repeat(particle.StartHeight + time / particle.RiseDuration, 1f);
            float fade = Mathf.SmoothStep(0f, 1f, Mathf.Min(height, 1f - height) / .10f);
            float sway = Mathf.Sin(time * particle.TwinkleSpeed * .30f + particle.Phase);
            var center = new Vector2(rect.xMin + rect.width * particle.X + sway * particle.Sway * scale,
                                     rect.yMin + rect.height * height);

            float pulse = .5f + .5f * Mathf.Sin(time * particle.TwinkleSpeed + particle.Phase);
            float opacity = fade * Mathf.Lerp(.28f, .90f, pulse * pulse);
            float glint = Mathf.InverseLerp(.88f, 1f, pulse) * Mathf.InverseLerp(2.8f, 4f, particle.Radius);
            AddParticle(mesh, center, particle.Radius * scale, opacity, glint);
        }
    }

    private static void AddParticle(VertexHelper mesh, Vector2 center, float radius, float opacity, float glint)
    {
        int start = mesh.currentVertCount;
        mesh.AddVert(center, new Color(1f, .94f, .82f, opacity), Vector2.zero);

        Color edge = new Color(1f, .80f, .55f, 0f);
        for (int i = 0; i < Directions.Length; i++)
        {
            float reach = Mathf.Lerp(1f, i % 2 == 0 ? 1.9f : .55f, glint);
            mesh.AddVert(center + Directions[i] * (radius * reach), edge, Vector2.zero);
            mesh.AddTriangle(start, start + 1 + i, start + 1 + (i + 1) % Directions.Length);
        }
    }
}
