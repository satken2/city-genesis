using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Factory procedurally building a complete 3D fire effect sized to a building's footprint radius and height.
///
/// Types
/// ----
/// - Blaze (burning building): flames + glare + sparks + black smoke + flickering point light.
/// - Smolder (burned rubble): thin white smoke only, without flames or lights.
/// - Chimney (outlet of an operating building): a light plume bent by the prevailing wind; the caller sets its emission.
/// - Explosion (blasting a building): a one-shot flash, fireball, smoke, ground dust, and flying fragments.
/// - Fireworks (achievements unlocked by an epoch): colored shells rising around the view and bursting into sparks.
/// - Water jet (fire engines): a stream arcing from a nozzle to a burning building, with spray where it lands.
///
/// Asset independence
/// --------------
/// Generate the particle textures once at startup (FireEffectTextures) and share them statically with materials.
/// Designed to work without additional art assets. Even as particle counts increase,
/// only four materials exist, allowing draw-call batching.
/// Rendered with Custom/FireParticle (premultiplied alpha and soft particles).
///
/// Smoke is lit
/// --------------
/// Smoke and dust take the sun and sky light, so the colors given to them are albedo, not the color seen on screen:
/// a sunlit puff shows about 1.5 times its albedo, and at night it goes dark instead of glowing gray.
///
/// Use local-space particle simulation (ParticleSystemSimulationSpace.Local).
/// Source buildings do not move, so world space offers no benefit. Local space applies parent scale
/// to the entire smoke column and prevents smoke trails at old positions after FloatingOrigin shifts.
/// </summary>
public static class FireEffectFactory
{
    /// <summary>Effect type.</summary>
    public enum PlumeKind
    {
        Blaze,
        Smolder,
    }

    /// <summary>Effect dimensions for one building.</summary>
    public readonly struct PlumeSpec
    {
        /// <summary>Building footprint circumradius (m), governing the scale of flames, sparks, smoke, and light.</summary>
        public readonly float Radius;

        /// <summary>Building height (m), governing flame outlets and smoke emission height.</summary>
        public readonly float Height;

        /// <summary>Horizontal smoke drift direction (unit vector). Varies by building to avoid uniform smoke columns.</summary>
        public readonly Vector2 Drift;

        public PlumeSpec(float radius, float height, Vector2 drift)
        {
            Radius = Mathf.Clamp(radius, 2.5f, 45f);
            Height = Mathf.Clamp(height, 3f, 220f);
            Drift = drift.sqrMagnitude > 1e-4f ? drift.normalized : Vector2.right;
        }
    }

    /// <summary>
    /// Ratio of the radius sizing sparks and all smoke to the footprint radius. Even a small fire puts out far more smoke
    /// than its flames suggest, so their size and speed are those of a footprint this many times wider.
    /// They still leave from the building itself and widen downwind, so the plume reads as coming from that building.
    /// </summary>
    private const float PLUME_RADIUS_RATIO = 13.5f;

    /// <summary>
    /// Upward tilt (degrees) of sparks and smoke. They stream out along the box's +Z like a plume leaning in the wind,
    /// rising slightly instead of spreading flat over neighboring buildings.
    /// </summary>
    private const float PLUME_TILT_DEGREES = 15f;

    /// <summary>Ratio of the blast's flame and smoke radius to the footprint radius. A blast throws fire and dust far beyond the building.</summary>
    private const float BLAST_RADIUS_RATIO = 10.5f;

    /// <summary>Seconds until the last particle of CreateExplosion has died. The caller destroys the effect after this.</summary>
    public const float EXPLOSION_SECONDS = 9f;

    /// <summary>花火の長さ。最後の玉はこれより前に開き、火花が消えていく途中で終わる。</summary>
    public const float FIREWORKS_SECONDS = 5f;

    /// <summary>CreateFireworks の最後の火花が消えるまでの秒数。呼び出し側はこの後に破棄する。</summary>
    public const float FIREWORKS_LIFETIME_SECONDS = 6f;

    private const float FIREWORK_LAUNCH_SECONDS = 2.6f;
    private const short FIREWORK_SHELLS = 14;
    private const short FIREWORK_STARS = 90;
    private static readonly Color[] FireworkColors =
    {
        new Color(1f, 0.3f, 0.25f), new Color(1f, 0.72f, 0.3f), new Color(0.4f, 1f, 0.45f),
        new Color(0.35f, 0.6f, 1f), new Color(0.85f, 0.4f, 1f), new Color(1f, 0.95f, 0.85f),
    };

    /// <summary>Share of its peak speed that a braked particle keeps to the end, so settled smoke still drifts apart.</summary>
    private const float BRAKE_FLOOR = 0.025f;

    // Smoke uses normal blending; flames and sparks use additive blending queued later to appear over smoke.
    private const int SMOKE_RENDER_QUEUE = 3000;
    private const int FLAME_RENDER_QUEUE = 3010;
    private const int SPARK_RENDER_QUEUE = 3020;

    private static readonly int SoftFadeDistanceId = Shader.PropertyToID("_SoftFadeDistance");
    private static readonly int ErosionId = Shader.PropertyToID("_Erosion");

    private static MaterialPropertyBlock _propertyBlock;
    private static Material _flameMaterial;
    private static Material _fireballMaterial;
    private static Material _smokeMaterial;
    private static Material _sparkMaterial;

    /// <summary>
    /// Create the complete effect of the specified type and return its root GameObject.
    /// The root belongs at the building's base in world space; all internal heights are relative.
    /// </summary>
    public static GameObject Create(PlumeKind kind, in PlumeSpec spec, Transform parent, string name)
    {
        EnsureMaterials();

        var root = new GameObject(name);
        root.transform.SetParent(parent, false);

        if (kind == PlumeKind.Blaze)
        {
            BuildFlames(root.transform, spec);
            BuildFireGlow(root.transform, spec);
            BuildEmbers(root.transform, spec);
            BuildBlazeSmoke(root.transform, spec);
            BuildFireLight(root.transform, spec);
        }
        else
        {
            BuildSmolderSmoke(root.transform, spec);
        }

        foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
        {
            ps.Play();
            PauseableParticles.Register(ps);
        }
        return root;
    }

    /// <summary>
    /// One-shot blast of a building of the given footprint radius (m): a flash, a fireball that turns into rolling
    /// black smoke, dust swept outward along the ground, and burning and dark fragments on ballistic arcs.
    /// Everything has died by EXPLOSION_SECONDS; no continuously burning smoke column remains.
    /// </summary>
    public static GameObject CreateExplosion(float radius, Transform parent)
    {
        EnsureMaterials();
        var root = new GameObject("BuildingExplosion");
        root.transform.SetParent(parent, false);
        float r = Mathf.Clamp(radius, 2.5f, 35f) * BLAST_RADIUS_RATIO;

        BuildBlastFlash(root.transform, r);
        BuildBlastFire(root.transform, r);
        BuildBlastSmoke(root.transform, r);
        BuildBlastDust(root.transform, r);
        BuildBlastSparks(root.transform, r);
        BuildBlastDebris(root.transform, r);

        foreach (var ps in root.GetComponentsInChildren<ParticleSystem>())
        {
            ps.Play();
            PauseableParticles.Register(ps);
        }
        return root;
    }

    /// <summary>
    /// Plume rising from a smoke outlet of the given radius at localPosition under parent, not yet playing.
    /// Its emission rate is the full-operation rate; the caller scales it by the operation rate and starts playback.
    /// </summary>
    public static ParticleSystem CreateChimneySmoke(Transform parent, Vector3 localPosition, float radius)
    {
        EnsureMaterials();
        float r = Mathf.Clamp(radius, 0.3f, 20f);
        ParticleSystem ps = AddSystem(parent, "ChimneySmoke", _smokeMaterial, 160);
        ps.transform.localPosition = localPosition;

        var main = ps.main;
        main.duration = 12f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(8f, 12f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(Mathf.Max(1.2f, r * 1.6f), Mathf.Max(2f, r * 2.4f));
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
        main.gravityModifier = -0.01f;

        var emission = ps.emission;
        emission.rateOverTime = Mathf.Clamp(3f + r * 3f, 3f, 12f);

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 8f;
        shape.radius = r * 0.6f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(0.52f, 0.52f, 0.51f), 0.00f),
                new GradientColorKey(new Color(0.58f, 0.58f, 0.57f), 1.00f),
            },
            new[]
            {
                new GradientAlphaKey(0.00f, 0.00f),
                new GradientAlphaKey(0.45f, 0.12f),
                new GradientAlphaKey(0.25f, 0.60f),
                new GradientAlphaKey(0.00f, 1.00f),
            });

        SetSizeOverLifetime(ps, new AnimationCurve(
            new Keyframe(0f, 0.50f),
            new Keyframe(0.40f, 1.60f),
            new Keyframe(1f, 3.00f)));

        SetPuffVariants(ps);
        SetRotationOverLifetime(ps, degreesPerSecond: 6f);
        SetSwayNoise(ps, strength: Mathf.Max(0.3f, r * 0.3f), frequency: 0.15f, scrollSpeed: 0.15f);
        Vector3 wind = WeatherPrecipitation.WindDirection;
        SetDrift(ps, new Vector2(wind.x, wind.z), speed: 2.2f);
        return ps;
    }

    /// <summary>建物用の寸法下限を使わず、事故車の周囲から細く立ち上る煙を作る。</summary>
    public static GameObject CreateVehicleSmoke(Transform parent)
    {
        EnsureMaterials();
        ParticleSystem smoke = AddSystem(parent, "AccidentSmoke", _smokeMaterial, 45);
        var main = smoke.main;
        main.duration = 5f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(.6f, 1.1f);
        main.startSize = new ParticleSystem.MinMaxCurve(.22f, .45f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
        main.gravityModifier = -.025f;
        var emission = smoke.emission;
        emission.rateOverTime = 7f;
        var shape = smoke.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 12f;
        shape.rotation = new Vector3(-90f, 0, 0);
        shape.radius = .15f;
        SetColorOverLifetime(smoke,
            new[] { new GradientColorKey(new Color(.16f, .16f, .16f), 0f), new GradientColorKey(new Color(.42f, .42f, .42f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(.5f, .15f), new GradientAlphaKey(0f, 1f) });
        SetSizeOverLifetime(smoke, AnimationCurve.Linear(0f, .6f, 1f, 2.5f));
        SetPuffVariants(smoke);
        SetSwayNoise(smoke, .25f, .25f, .2f);
        SetRotationOverLifetime(smoke, 8f);
        SetRendererFloat(smoke, SoftFadeDistanceId, .6f);
        smoke.Play();
        PauseableParticles.Register(smoke);
        return smoke.gameObject;
    }

    /// <summary>
    /// Stream of water thrown from a nozzle to a point on a burning building (world positions), falling under real gravity,
    /// and the spray bursting there. Not yet playing; the caller starts each system through PauseableParticles.
    /// </summary>
    public static GameObject CreateWaterJet(Vector3 from, Vector3 to, Transform parent)
    {
        EnsureMaterials();
        var root = new GameObject("WaterJet");
        root.transform.SetParent(parent, false);
        root.transform.position = from;
        Vector3 path = to - from;
        float flight = Mathf.Clamp(new Vector2(path.x, path.z).magnitude / 17f, 0.9f, 2.6f);
        Vector3 launch = path / flight - Physics.gravity * (flight * 0.5f);

        ParticleSystem jet = AddSystem(root.transform, "Jet", _smokeMaterial, 340);
        var main = jet.main;
        main.duration = 5f;
        main.startLifetime = flight;
        main.startSpeed = new ParticleSystem.MinMaxCurve(launch.magnitude * 0.985f, launch.magnitude * 1.015f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.24f, 0.4f);
        main.gravityModifier = 1f;
        var emission = jet.emission;
        emission.rateOverTime = 120f;
        var shape = jet.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 1.1f;
        shape.radius = 0.04f;
        shape.rotation = Quaternion.LookRotation(launch).eulerAngles;
        SetColorOverLifetime(jet,
            new[] { new GradientColorKey(new Color(0.72f, 0.82f, 0.9f), 0f), new GradientColorKey(new Color(0.86f, 0.9f, 0.93f), 1f) },
            new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.7f, 0.6f), new GradientAlphaKey(0.4f, 1f) });
        SetSizeOverLifetime(jet, AnimationCurve.Linear(0f, 0.6f, 1f, 3f));
        SetPuffVariants(jet);
        SetRendererFloat(jet, SoftFadeDistanceId, 0.4f);
        var streaks = jet.GetComponent<ParticleSystemRenderer>();
        streaks.renderMode = ParticleSystemRenderMode.Stretch;
        streaks.velocityScale = 0.05f;
        streaks.lengthScale = 1.5f;

        ParticleSystem spray = AddSystem(root.transform, "Spray", _smokeMaterial, 45);
        spray.transform.localPosition = path;
        main = spray.main;
        main.duration = 3f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 3.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.9f, 1.8f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
        main.gravityModifier = 0.25f;
        emission = spray.emission;
        emission.rateOverTime = 22f;
        SetDomeShape(spray, 0.6f);
        SetColorOverLifetime(spray,
            new[] { new GradientColorKey(new Color(0.8f, 0.86f, 0.9f), 0f), new GradientColorKey(new Color(0.88f, 0.9f, 0.92f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.45f, 0.15f), new GradientAlphaKey(0f, 1f) });
        SetSizeOverLifetime(spray, AnimationCurve.Linear(0f, 0.6f, 1f, 2f));
        SetPuffVariants(spray);
        SetRendererFloat(spray, SoftFadeDistanceId, 1f);
        return root;
    }

    /// <summary>
    /// 画面中央の地面(カメラから viewDistance m)を中心に、周りのランダムな地点から玉が上がって色とりどりに開く花火。
    /// 大きさを視点の距離に比例させ、どの高さから見ても画面に収まるようにする。時間や画面の一時停止で止めない。
    /// </summary>
    public static GameObject CreateFireworks(float viewDistance, Transform parent)
    {
        EnsureMaterials();
        var root = new GameObject("Fireworks");
        root.transform.SetParent(parent, false);
        float d = Mathf.Max(viewDistance, 20f);

        ParticleSystem shells = BuildFireworkShells(root.transform, d);
        var subEmitters = shells.subEmitters;
        subEmitters.enabled = true;
        subEmitters.AddSubEmitter(BuildFireworkFlash(shells.transform, d), ParticleSystemSubEmitterType.Death, ParticleSystemSubEmitterProperties.InheritColor);
        subEmitters.AddSubEmitter(BuildFireworkStars(shells.transform, d), ParticleSystemSubEmitterType.Death, ParticleSystemSubEmitterProperties.InheritColor);
        shells.Play(true);
        return root;
    }

    // ------------------------------------------------------------------
    // Fireworks construction. d is the distance from the camera to the center of the show (m).
    // ------------------------------------------------------------------

    /// <summary>加算合成で1回だけ放つ系。画面外でも進め、視点を振り戻したときに打ち直さない。</summary>
    private static ParticleSystem AddFireworkSystem(Transform parent, string name, int maxParticles)
    {
        var ps = AddSystem(parent, name, _sparkMaterial, maxParticles);
        var main = ps.main;
        main.loop = false;
        main.prewarm = false;
        main.useUnscaledTime = true;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        var emission = ps.emission;
        emission.rateOverTime = 0f;
        return ps;
    }

    /// <summary>
    /// 打ち上げる玉。発射の時刻と地点をランダムにし、重力で減速して頂点の近く(高さ約0.28d)で寿命を迎え、そこで開く。
    /// 色は開いた火花へ引き継ぐ。
    /// </summary>
    private static ParticleSystem BuildFireworkShells(Transform root, float d)
    {
        var ps = AddFireworkSystem(root, "FireworkShells", FIREWORK_SHELLS);
        var main = ps.main;
        main.duration = FIREWORK_LAUNCH_SECONDS;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1f, 1.3f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(d * 0.46f, d * 0.56f);
        main.startSize = d * 0.004f;
        main.gravityModifier = d * 0.046f;

        var palette = new Gradient { mode = GradientMode.Fixed };
        var colorKeys = new GradientColorKey[FireworkColors.Length];
        for (int i = 0; i < colorKeys.Length; i++) colorKeys[i] = new GradientColorKey(FireworkColors[i], (i + 1f) / colorKeys.Length);
        palette.SetKeys(colorKeys, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        main.startColor = new ParticleSystem.MinMaxGradient(palette) { mode = ParticleSystemGradientMode.RandomColor };

        var random = new System.Random();
        var bursts = new ParticleSystem.Burst[FIREWORK_SHELLS];
        for (int i = 0; i < bursts.Length; i++) bursts[i] = new ParticleSystem.Burst((float)random.NextDouble() * FIREWORK_LAUNCH_SECONDS, (short)1);
        System.Array.Sort(bursts, (a, b) => a.time.CompareTo(b.time));
        ps.emission.SetBursts(bursts);

        SetUpwardCone(ps, 3f, d * 0.4f);

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.06f;
        renderer.lengthScale = 1f;
        return ps;
    }

    /// <summary>玉が開いた瞬間の、玉の色の淡い光。</summary>
    private static ParticleSystem BuildFireworkFlash(Transform shells, float d)
    {
        var ps = AddFireworkSystem(shells, "FireworkFlash", FIREWORK_SHELLS);
        var main = ps.main;
        main.duration = 0.1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.2f, 0.3f);
        main.startSize = d * 0.3f;
        main.startSpeed = 0f;
        ps.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)1) });
        var shape = ps.shape;
        shape.enabled = false;

        SetColorOverLifetime(ps,
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0.35f, 0f), new GradientAlphaKey(0f, 1f) });
        SetSizeOverLifetime(ps, AnimationCurve.Linear(0f, 0.6f, 1f, 1f));
        return ps;
    }

    /// <summary>開いた玉から球状に飛び、すぐに減速して垂れながら消える火花(半径約0.12d)。</summary>
    private static ParticleSystem BuildFireworkStars(Transform shells, float d)
    {
        var ps = AddFireworkSystem(shells, "FireworkStars", FIREWORK_SHELLS * FIREWORK_STARS);
        var main = ps.main;
        main.duration = 0.1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 1.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(d * 0.0025f, d * 0.004f);
        main.gravityModifier = d * 0.006f;
        ps.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, FIREWORK_STARS) });
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = d * 0.002f;
        SetBrake(ps, d * 0.22f, d * 0.27f, 3f);

        SetColorOverLifetime(ps,
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.5f), new GradientAlphaKey(0f, 1f) });

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.12f;
        renderer.lengthScale = 1f;
        return ps;
    }

    // ------------------------------------------------------------------
    // Explosion construction. r is the blast radius (m): the footprint radius times BLAST_RADIUS_RATIO.
    // ------------------------------------------------------------------

    /// <summary>One-shot system releasing count particles at once, delay seconds after the blast.</summary>
    private static ParticleSystem AddExplosionSystem(Transform root, string name, Material material, short count, float delay)
    {
        var ps = AddSystem(root, name, material, count);
        var main = ps.main;
        main.prewarm = false;
        main.loop = false;
        main.duration = delay + 0.1f;
        main.useUnscaledTime = true;
        // Advance lifetime off-screen as well so the explosion does not resume when it returns into view.
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(delay, count) });
        return ps;
    }

    /// <summary>The instant of detonation: a white glare over the whole blast, gone within a quarter of a second.</summary>
    private static void BuildBlastFlash(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastFlash", _sparkMaterial, 2, 0f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.22f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 1.6f, r * 2f);
        main.startSpeed = 0f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = r * 0.02f;
        shape.position = new Vector3(0f, r * 0.15f, 0f);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(1f, 0.95f, 0.8f), 0f),
                new GradientColorKey(new Color(1f, 0.6f, 0.25f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.7f, 0.3f),
                new GradientAlphaKey(0f, 1f),
            });
        SetSizeOverLifetime(ps, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(0.3f, 1f), new Keyframe(1f, 1.2f)));
        // The glare is far larger than the building, so fade it over a long depth instead of cutting it at the ground.
        SetRendererFloat(ps, SoftFadeDistanceId, r * 0.5f);
    }

    /// <summary>Fireball: glowing puffs thrown out of the building and braked at once, cooling from white to dark red.</summary>
    private static void BuildBlastFire(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastFire", _fireballMaterial, 26, 0f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 0.32f, r * 0.55f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);

        SetDomeShape(ps, r * 0.12f);
        SetBrake(ps, r * 0.9f, r * 2.6f, 3.8f);
        SetRise(ps, r * 0.16f);
        SetPuffVariants(ps);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(1f, 0.93f, 0.7f), 0f),
                new GradientColorKey(new Color(1f, 0.66f, 0.22f), 0.15f),
                new GradientColorKey(new Color(0.95f, 0.3f, 0.06f), 0.45f),
                new GradientColorKey(new Color(0.3f, 0.04f, 0.01f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 0.25f),
                new GradientAlphaKey(0.75f, 0.6f),
                new GradientAlphaKey(0f, 1f),
            });
        SetSizeOverLifetime(ps, new AnimationCurve(new Keyframe(0f, 0.35f), new Keyframe(0.2f, 1f), new Keyframe(1f, 1.35f)));
        SetRotationOverLifetime(ps, 40f);
        SetRendererFloat(ps, SoftFadeDistanceId, r * 0.08f);
    }

    /// <summary>Black smoke the fireball turns into: thrown out with it, then rising slowly as one rolling mass.</summary>
    private static void BuildBlastSmoke(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastSmoke", _smokeMaterial, 40, 0.05f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(4.5f, 7.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 0.4f, r * 0.68f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);

        SetDomeShape(ps, r * 0.15f);
        SetBrake(ps, r * 0.6f, r * 2f, 17f);
        SetRise(ps, r * 0.11f);
        SetPuffVariants(ps);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(0.02f, 0.018f, 0.016f), 0f),
                new GradientColorKey(new Color(0.05f, 0.046f, 0.043f), 0.4f),
                new GradientColorKey(new Color(0.15f, 0.14f, 0.135f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.04f),
                new GradientAlphaKey(0.9f, 0.45f),
                new GradientAlphaKey(0f, 1f),
            });
        SetSizeOverLifetime(ps, new AnimationCurve(new Keyframe(0f, 0.35f), new Keyframe(0.12f, 1f), new Keyframe(1f, 1.8f)));
        SetSwayNoise(ps, Mathf.Max(0.3f, r * 0.08f), 0.35f, 0.5f);
        SetRotationOverLifetime(ps, 14f);
        SetRendererFloat(ps, SoftFadeDistanceId, r * 0.1f);
    }

    /// <summary>Dust of the collapsing building: swept outward along the ground in every direction, then hanging low.</summary>
    private static void BuildBlastDust(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastDust", _smokeMaterial, 48, 0.1f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(4.5f, 8f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 0.36f, r * 0.6f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);

        // A Circle shape launches outward within its local XY plane, so lay that plane flat on the ground.
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = r * 0.12f;
        shape.rotation = new Vector3(-90f, 0f, 0f);
        shape.position = new Vector3(0f, r * 0.07f, 0f);

        SetBrake(ps, r * 1.2f, r * 3.2f, 19f);
        SetRise(ps, r * 0.02f);
        SetPuffVariants(ps);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(0.2f, 0.175f, 0.15f), 0f),
                new GradientColorKey(new Color(0.3f, 0.28f, 0.25f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.62f, 0.05f),
                new GradientAlphaKey(0.45f, 0.4f),
                new GradientAlphaKey(0f, 1f),
            });
        SetSizeOverLifetime(ps, new AnimationCurve(new Keyframe(0f, 0.35f), new Keyframe(0.15f, 1f), new Keyframe(1f, 2f)));
        SetSwayNoise(ps, Mathf.Max(0.3f, r * 0.05f), 0.35f, 0.5f);
        SetRotationOverLifetime(ps, 10f);
        // Dust is a haze from the start; eroding its half-transparent puffs would break it into separate lumps.
        SetRendererFloat(ps, ErosionId, 0.1f);
        SetRendererFloat(ps, SoftFadeDistanceId, r * 0.1f);
    }

    /// <summary>Burning fragments thrown up and falling back on arcs.</summary>
    private static void BuildBlastSparks(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastSparks", _sparkMaterial, 60, 0f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1f, 2.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 0.012f, r * 0.028f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(r * 1f, r * 2.4f);
        main.gravityModifier = BlastGravity(r);

        SetUpwardCone(ps, 62f, r * 0.08f);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(1f, 0.9f, 0.6f), 0f),
                new GradientColorKey(new Color(1f, 0.5f, 0.12f), 0.5f),
                new GradientColorKey(new Color(0.6f, 0.1f, 0.02f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.8f, 0.7f),
                new GradientAlphaKey(0f, 1f),
            });

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.035f;
        renderer.lengthScale = 2f;
    }

    /// <summary>Dark chunks of the building, tumbling on the same arcs as the sparks.</summary>
    private static void BuildBlastDebris(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastDebris", _smokeMaterial, 36, 0f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 0.02f, r * 0.045f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(r * 0.8f, r * 2f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
        main.gravityModifier = BlastGravity(r);

        SetUpwardCone(ps, 58f, r * 0.08f);
        SetPuffVariants(ps);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(0.1f, 0.09f, 0.08f), 0f),
                new GradientColorKey(new Color(0.16f, 0.15f, 0.14f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 0.8f),
                new GradientAlphaKey(0f, 1f),
            });
        SetRotationOverLifetime(ps, 200f);
        SetRendererFloat(ps, SoftFadeDistanceId, r * 0.01f);
    }

    /// <summary>
    /// Gravity multiplier for fragments. The blast is drawn far larger than life, so real gravity would leave
    /// fragments hanging in the air; scale it with the blast so the arcs close in about two seconds at any size.
    /// </summary>
    private static float BlastGravity(float r)
    {
        return r * 0.22f;
    }

    // ------------------------------------------------------------------
    // Particle-system construction.
    // ------------------------------------------------------------------

    /// <summary>Main flames, rising from a box-shaped region near the building top.</summary>
    private static void BuildFlames(Transform root, in PlumeSpec spec)
    {
        float r = spec.Radius;
        float h = spec.Height;

        ParticleSystem ps = AddSystem(root, "Flames", _flameMaterial, 220);

        var main = ps.main;
        main.duration = 6f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.7f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(Mathf.Max(1f, r * 0.26f), Mathf.Max(1.9f, r * 0.55f));
        main.startSize = new ParticleSystem.MinMaxCurve(Mathf.Max(1.3f, r * 0.5f), Mathf.Max(2.4f, r * 0.95f));
        main.startRotation = new ParticleSystem.MinMaxCurve(-0.22f, 0.22f);
        main.gravityModifier = -0.04f;

        var emission = ps.emission;
        emission.rateOverTime = Mathf.Clamp(r * r * 0.85f, 24f, 150f);

        // Use a box with depth around the upper building so flames appear to emerge
        // from upper-floor openings as well as the roof. Keep its XZ extent inside the footprint;
        // covering the full footprint would make flames appear larger than the building.
        // A Box shape launches along its local +Z, so turn that axis upward; the Z scale then becomes the height.
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.rotation = new Vector3(-90f, 0f, 0f);
        shape.scale = new Vector3(r * 0.85f, r * 0.85f, h * 0.3f);
        shape.position = new Vector3(0f, h * 0.8f, 0f);

        // The flipbook already tears each tongue apart at the end of its life, so keep it bright until late.
        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(1.00f, 0.90f, 0.62f), 0.00f),
                new GradientColorKey(new Color(1.00f, 0.68f, 0.25f), 0.25f),
                new GradientColorKey(new Color(1.00f, 0.40f, 0.08f), 0.55f),
                new GradientColorKey(new Color(0.70f, 0.14f, 0.03f), 0.85f),
                new GradientColorKey(new Color(0.30f, 0.05f, 0.01f), 1.00f),
            },
            new[]
            {
                new GradientAlphaKey(0.00f, 0.00f),
                new GradientAlphaKey(1.00f, 0.08f),
                new GradientAlphaKey(0.90f, 0.60f),
                new GradientAlphaKey(0.00f, 1.00f),
            });

        SetSizeOverLifetime(ps, new AnimationCurve(
            new Keyframe(0f, 0.50f),
            new Keyframe(0.30f, 1.00f),
            new Keyframe(1f, 0.75f)));

        SetNoise(ps, strength: Mathf.Max(0.4f, r * 0.18f), frequency: 0.4f, scrollSpeed: 0.55f, octaves: 2);

        // Each particle plays one randomly chosen tongue from birth to breakup.
        var sheet = ps.textureSheetAnimation;
        sheet.enabled = true;
        sheet.mode = ParticleSystemAnimationMode.Grid;
        sheet.numTilesX = FireEffectTextures.FLAME_FRAMES;
        sheet.numTilesY = FireEffectTextures.FLAME_VARIANTS;
        sheet.animation = ParticleSystemAnimationType.SingleRow;
        sheet.rowMode = ParticleSystemAnimationRowMode.Random;
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0f, 1f, 0.999f));
        sheet.cycleCount = 1;

        // Mirror half the tongues so the texture's bend does not lean every flame the same way.
        ps.GetComponent<ParticleSystemRenderer>().flip = new Vector3(0.5f, 0f, 0f);
    }

    /// <summary>
    /// Glare around the flames: a few large, faint lights breathing in and out.
    /// It also keeps a fire readable from far away, where the flames themselves are a few pixels.
    /// </summary>
    private static void BuildFireGlow(Transform root, in PlumeSpec spec)
    {
        float r = spec.Radius;
        float h = spec.Height;

        ParticleSystem ps = AddSystem(root, "Glow", _sparkMaterial, 10);

        var main = ps.main;
        main.duration = 4f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(r * 3.2f, r * 4.4f);

        var emission = ps.emission;
        emission.rateOverTime = 2.5f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(r * 0.5f, h * 0.2f, r * 0.5f);
        shape.position = new Vector3(0f, h * 0.9f, 0f);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(1.00f, 0.50f, 0.14f), 0.00f),
                new GradientColorKey(new Color(1.00f, 0.40f, 0.10f), 1.00f),
            },
            new[]
            {
                new GradientAlphaKey(0.00f, 0.00f),
                new GradientAlphaKey(0.28f, 0.30f),
                new GradientAlphaKey(0.22f, 0.70f),
                new GradientAlphaKey(0.00f, 1.00f),
            });

        // The glare is wider than the building, so fade it over a long depth instead of cutting it at walls and ground.
        SetRendererFloat(ps, SoftFadeDistanceId, r * 1.5f);
    }

    /// <summary>Sparks: small points of light rising from the flames.</summary>
    private static void BuildEmbers(Transform root, in PlumeSpec spec)
    {
        float r = spec.Radius * PLUME_RADIUS_RATIO;
        float h = spec.Height;

        ParticleSystem ps = AddSystem(root, "Embers", _sparkMaterial, 140);

        var main = ps.main;
        main.duration = 6f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 4.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(Mathf.Max(1.3f, r * 0.45f), Mathf.Max(2.6f, r * 0.9f));
        main.startSize = new ParticleSystem.MinMaxCurve(0.09f, 0.28f);
        main.gravityModifier = -0.1f;

        var emission = ps.emission;
        emission.rateOverTime = Mathf.Clamp(r * 1.2f, 4f, 20f);

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.rotation = new Vector3(-PLUME_TILT_DEGREES, 0f, 0f);
        shape.scale = new Vector3(spec.Radius * 1.2f, h * 0.24f, spec.Radius * 1.2f);
        shape.position = new Vector3(0f, h * 0.84f, 0f);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(1.00f, 0.93f, 0.62f), 0.00f),
                new GradientColorKey(new Color(1.00f, 0.58f, 0.16f), 0.45f),
                new GradientColorKey(new Color(0.65f, 0.12f, 0.02f), 1.00f),
            },
            new[]
            {
                new GradientAlphaKey(0.00f, 0.00f),
                new GradientAlphaKey(1.00f, 0.12f),
                new GradientAlphaKey(0.55f, 0.65f),
                new GradientAlphaKey(0.00f, 1.00f),
            });

        SetNoise(ps, strength: Mathf.Max(0.45f, r * 0.45f), frequency: 0.22f, scrollSpeed: 0.8f, octaves: 2);

        // Upward trails make them look like flying sparks instead of static dots.
        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.06f;
        renderer.lengthScale = 2.2f;
    }

    /// <summary>
    /// Black fire smoke: leaves the roof as dense, small puffs, then widens and thins to gray downwind.
    /// Its first stretch above the flames carries their red glow.
    /// </summary>
    private static void BuildBlazeSmoke(Transform root, in PlumeSpec spec)
    {
        float r = spec.Radius * PLUME_RADIUS_RATIO;
        float h = spec.Height;
        var minSpeed = Mathf.Max(1.1f, r * 0.24f);
        var maxSpeed = Mathf.Max(2f, r * 0.45f);
        var outlet = new Vector3(spec.Radius * 1.2f, h * 0.06f, spec.Radius * 1.2f);

        ParticleSystem ps = AddSystem(root, "Smoke", _smokeMaterial, 180);

        var main = ps.main;
        // prewarm simulates only duration seconds, so match it to the maximum lifetime
        // or the smoke column will not reach its full height when first displayed.
        main.duration = 11f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(6f, 11f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(minSpeed, maxSpeed);
        main.startSize = new ParticleSystem.MinMaxCurve(Mathf.Max(1.6f, r * 0.5f), Mathf.Max(2.8f, r * 0.85f));
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
        main.gravityModifier = -0.03f;

        var emission = ps.emission;
        emission.rateOverTime = Mathf.Clamp(r * 0.9f, 5f, 26f);

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.rotation = new Vector3(-PLUME_TILT_DEGREES, 0f, 0f);
        shape.scale = outlet;
        shape.position = new Vector3(0f, h * 1.0f, 0f);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(0.020f, 0.018f, 0.016f), 0.00f),
                new GradientColorKey(new Color(0.045f, 0.042f, 0.040f), 0.30f),
                new GradientColorKey(new Color(0.100f, 0.095f, 0.090f), 0.70f),
                new GradientColorKey(new Color(0.170f, 0.165f, 0.160f), 1.00f),
            },
            new[]
            {
                new GradientAlphaKey(0.00f, 0.00f),
                new GradientAlphaKey(1.00f, 0.04f),
                new GradientAlphaKey(0.85f, 0.50f),
                new GradientAlphaKey(0.00f, 1.00f),
            });

        SetSizeOverLifetime(ps, new AnimationCurve(
            new Keyframe(0f, 0.10f),
            new Keyframe(0.12f, 0.45f),
            new Keyframe(0.5f, 1.00f),
            new Keyframe(1f, 1.60f)));

        SetPuffVariants(ps);
        SetRotationOverLifetime(ps, degreesPerSecond: 8f);
        SetSwayNoise(ps, strength: Mathf.Max(0.6f, r * 0.35f), frequency: 0.12f, scrollSpeed: 0.16f);
        SetDrift(ps, spec.Drift, speed: 0.6f);
        // The puffs grow far larger than the building, so fade them over a depth in proportion.
        SetRendererFloat(ps, SoftFadeDistanceId, Mathf.Max(6f, r * 0.12f));

        // Glowing puffs riding the same stream for its first second or two.
        ParticleSystem glow = AddSystem(root, "SmokeGlow", _fireballMaterial, 16);

        main = glow.main;
        main.duration = 4f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1f, 1.8f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(minSpeed, maxSpeed);
        main.startSize = new ParticleSystem.MinMaxCurve(Mathf.Max(0.8f, r * 0.16f), Mathf.Max(1.4f, r * 0.26f));
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);

        emission = glow.emission;
        emission.rateOverTime = 8f;

        shape = glow.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.rotation = new Vector3(-PLUME_TILT_DEGREES, 0f, 0f);
        shape.scale = outlet;
        shape.position = new Vector3(0f, h * 1.0f, 0f);

        SetColorOverLifetime(glow,
            new[]
            {
                new GradientColorKey(new Color(0.80f, 0.25f, 0.05f), 0.00f),
                new GradientColorKey(new Color(0.40f, 0.07f, 0.02f), 1.00f),
            },
            new[]
            {
                new GradientAlphaKey(0.00f, 0.00f),
                new GradientAlphaKey(0.30f, 0.20f),
                new GradientAlphaKey(0.00f, 1.00f),
            });

        SetSizeOverLifetime(glow, AnimationCurve.Linear(0f, 0.5f, 1f, 1.2f));
        SetPuffVariants(glow);
        SetRotationOverLifetime(glow, degreesPerSecond: 8f);
        SetRendererFloat(glow, SoftFadeDistanceId, Mathf.Max(3f, r * 0.04f));
    }

    /// <summary>White smoke after the fire goes out, rising in a thin column without flames.</summary>
    private static void BuildSmolderSmoke(Transform root, in PlumeSpec spec)
    {
        float r = spec.Radius * PLUME_RADIUS_RATIO;
        float h = spec.Height;

        ParticleSystem ps = AddSystem(root, "Smoke", _smokeMaterial, 90);

        var main = ps.main;
        main.duration = 9f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(5f, 9f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 1.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(Mathf.Max(0.8f, r * 0.26f), Mathf.Max(1.4f, r * 0.45f));
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
        main.gravityModifier = -0.02f;

        var emission = ps.emission;
        emission.rateOverTime = Mathf.Clamp(r * 0.5f, 2.5f, 12f);

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.rotation = new Vector3(-PLUME_TILT_DEGREES, 0f, 0f);
        shape.scale = new Vector3(spec.Radius * 1.2f, h * 0.04f, spec.Radius * 1.2f);
        shape.position = new Vector3(0f, h * 0.98f, 0f);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(0.40f, 0.40f, 0.39f), 0.00f),
                new GradientColorKey(new Color(0.52f, 0.51f, 0.50f), 1.00f),
            },
            new[]
            {
                new GradientAlphaKey(0.00f, 0.00f),
                new GradientAlphaKey(0.42f, 0.20f),
                new GradientAlphaKey(0.28f, 0.60f),
                new GradientAlphaKey(0.00f, 1.00f),
            });

        SetSizeOverLifetime(ps, new AnimationCurve(
            new Keyframe(0f, 0.15f),
            new Keyframe(0.5f, 1.00f),
            new Keyframe(1f, 1.60f)));

        SetPuffVariants(ps);
        SetRotationOverLifetime(ps, degreesPerSecond: 6f);
        SetSwayNoise(ps, strength: Mathf.Max(0.35f, r * 0.2f), frequency: 0.13f, scrollSpeed: 0.14f);
        SetDrift(ps, spec.Drift, speed: 0.4f);
        SetRendererFloat(ps, SoftFadeDistanceId, Mathf.Max(6f, r * 0.08f));
    }

    /// <summary>
    /// Point light for reflected fire glow, showing nearby surfaces that flames emit light at night or in shade.
    /// FireEffectManager handles flicker and limits active lights, so create it disabled here.
    /// </summary>
    private static void BuildFireLight(Transform root, in PlumeSpec spec)
    {
        var go = new GameObject("FireLight");
        go.transform.SetParent(root, false);
        go.transform.localPosition = new Vector3(0f, spec.Height * 0.7f, 0f);

        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.62f, 0.28f);
        light.range = Mathf.Clamp(spec.Radius * 7f, 25f, 140f);
        light.intensity = Mathf.Clamp(spec.Radius * 0.55f, 2.5f, 10f);
        light.shadows = LightShadows.None;
        go.SetActive(false);
    }

    // ------------------------------------------------------------------
    // Particle-module configuration helpers.
    // ------------------------------------------------------------------

    private static ParticleSystem AddSystem(Transform parent, string name, Material material, int maxParticles)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);

        var ps = go.AddComponent<ParticleSystem>();
        // Immediately after AddComponent, playOnAwake has already started playback. duration and prewarm
        // can only change while stopped, so always stop before editing modules; Create starts playback at the end.
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        // Prevent smoke columns from regrowing from the base when effects are recreated as the camera crosses cells.
        main.prewarm = true;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.maxParticles = maxParticles;
        main.cullingMode = ParticleSystemCullingMode.Pause;

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortMode = ParticleSystemSortMode.Distance;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        // Lit smoke reads the scene's ambient probe, which Unity supplies to renderers without light probes.
        renderer.lightProbeUsage = LightProbeUsage.Off;
        // Keep flames upright even when the camera rolls.
        renderer.allowRoll = false;

        return ps;
    }

    private static void SetColorOverLifetime(ParticleSystem ps, GradientColorKey[] colorKeys, GradientAlphaKey[] alphaKeys)
    {
        var gradient = new Gradient();
        gradient.SetKeys(colorKeys, alphaKeys);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(gradient);
    }

    private static void SetSizeOverLifetime(ParticleSystem ps, AnimationCurve curve)
    {
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, curve);
    }

    /// <summary>
    /// Set rotation speed, converting degrees to radians for the scripting API;
    /// the Inspector displays degrees, a known Unity API asymmetry.
    /// </summary>
    private static void SetRotationOverLifetime(ParticleSystem ps, float degreesPerSecond)
    {
        float rad = degreesPerSecond * Mathf.Deg2Rad;

        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-rad, rad);
    }

    private static void SetNoise(ParticleSystem ps, float strength, float frequency, float scrollSpeed, int octaves)
    {
        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = strength;
        noise.frequency = frequency;
        noise.scrollSpeed = scrollSpeed;
        noise.octaveCount = octaves;
        // Reduce strength according to frequency so fine fluctuations do not become excessive.
        noise.damping = true;
    }

    /// <summary>
    /// Configure noise so smoke sways gently as it rises.
    ///
    /// Disable damping, which scales strength by frequency, to obtain broad, slow motion
    /// at low frequency and scroll speed; leaving damping enabled nearly removes low-frequency sway.
    /// Separate axes to make horizontal sway stronger. Equal strength on Y
    /// would make ascent speed oscillate, producing vertical twitching instead of gentle swaying.
    /// </summary>
    private static void SetSwayNoise(ParticleSystem ps, float strength, float frequency, float scrollSpeed)
    {
        var noise = ps.noise;
        noise.enabled = true;
        noise.frequency = frequency;
        noise.scrollSpeed = scrollSpeed;
        noise.octaveCount = 1;
        noise.damping = false;
        noise.separateAxes = true;
        noise.strengthX = strength;
        noise.strengthY = strength * 0.2f;
        noise.strengthZ = strength;
    }

    private static void SetDrift(ParticleSystem ps, Vector2 drift, float speed)
    {
        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.Local;
        vel.x = new ParticleSystem.MinMaxCurve(drift.x * speed);
        vel.z = new ParticleSystem.MinMaxCurve(drift.y * speed);
    }

    private static void SetRise(ParticleSystem ps, float speed)
    {
        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.Local;
        vel.y = new ParticleSystem.MinMaxCurve(speed);
    }

    /// <summary>Give each particle one randomly chosen puff of the sheet for its whole life.</summary>
    private static void SetPuffVariants(ParticleSystem ps)
    {
        var sheet = ps.textureSheetAnimation;
        sheet.enabled = true;
        sheet.mode = ParticleSystemAnimationMode.Grid;
        sheet.numTilesX = FireEffectTextures.PUFF_GRID;
        sheet.numTilesY = FireEffectTextures.PUFF_GRID;
        sheet.animation = ParticleSystemAnimationType.WholeSheet;
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
        // Frames are given as a fraction of the sheet.
        sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.999f);
        sheet.cycleCount = 1;
    }

    /// <summary>Launch outward in every direction above the ground from a dome of the given radius.</summary>
    private static void SetDomeShape(ParticleSystem ps, float radius)
    {
        // A Hemisphere shape bulges toward its local +Z, so turn that axis upward.
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = radius;
        shape.rotation = new Vector3(-90f, 0f, 0f);
    }

    private static void SetUpwardCone(ParticleSystem ps, float angle, float radius)
    {
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = angle;
        shape.radius = radius;
        shape.rotation = new Vector3(-90f, 0f, 0f);
    }

    /// <summary>
    /// Throw particles out fast and brake them at once, as a blast does: each particle's speed follows
    /// peak * e^(-rate * lifetime fraction), its peak chosen at random between minPeak and maxPeak (m/s).
    /// Done with the speed limit, whose value is the same on every frame rate; the launch speed only has to exceed it.
    /// </summary>
    private static void SetBrake(ParticleSystem ps, float minPeak, float maxPeak, float rate)
    {
        var main = ps.main;
        main.startSpeed = maxPeak;

        var limit = ps.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.dampen = 1f;
        limit.limit = new ParticleSystem.MinMaxCurve(maxPeak, BrakeCurve(rate, minPeak / maxPeak), BrakeCurve(rate, 1f));
    }

    private static AnimationCurve BrakeCurve(float rate, float scale)
    {
        const int keyCount = 9;
        var keys = new Keyframe[keyCount];
        for (int i = 0; i < keyCount; i++)
        {
            // Square the spacing to put more keys near the start, where the speed falls fastest.
            float t = (float)i / (keyCount - 1);
            t *= t;
            float decay = (1f - BRAKE_FLOOR) * Mathf.Exp(-rate * t);
            float slope = -rate * decay * scale;
            keys[i] = new Keyframe(t, (BRAKE_FLOOR + decay) * scale, slope, slope);
        }
        return new AnimationCurve(keys);
    }

    /// <summary>Override one float of the shared material for this system only.</summary>
    private static void SetRendererFloat(ParticleSystem ps, int propertyId, float value)
    {
        _propertyBlock ??= new MaterialPropertyBlock();
        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.GetPropertyBlock(_propertyBlock);
        _propertyBlock.SetFloat(propertyId, value);
        renderer.SetPropertyBlock(_propertyBlock);
    }

    // ------------------------------------------------------------------
    // Material and texture generation, shared by all effects.
    // ------------------------------------------------------------------

    private static void EnsureMaterials()
    {
        if (_flameMaterial != null) return;

        Shader shader = Shader.Find("Custom/FireParticle");
        if (shader == null)
        {
            Debug.LogWarning("FireEffectFactory: Custom/FireParticle が見つからないため Sprites/Default にフォールバックします。");
            shader = Shader.Find("Sprites/Default");
        }

        FireEffectTextures.BuildPuffSheets(out Color32[] litPuffs, out Color32[] glowPuffs);
        int flameWidth = FireEffectTextures.FLAME_CELL * FireEffectTextures.FLAME_FRAMES;
        int flameHeight = FireEffectTextures.FLAME_CELL * FireEffectTextures.FLAME_VARIANTS;
        int puffSide = FireEffectTextures.PUFF_CELL * FireEffectTextures.PUFF_GRID;
        int sparkSize = FireEffectTextures.SPARK_SIZE;

        Texture2D flameTexture = CreateTexture(FireEffectTextures.BuildFlameSheet(), flameWidth, flameHeight, "FireFlameTexture", linear: false);
        Texture2D fireballTexture = CreateTexture(glowPuffs, puffSide, puffSide, "FireballTexture", linear: false);
        // Holds normals and shading rather than color, so it must not be gamma-decoded.
        Texture2D smokeTexture = CreateTexture(litPuffs, puffSide, puffSide, "FireSmokeTexture", linear: true);
        Texture2D sparkTexture = CreateTexture(FireEffectTextures.BuildSpark(), sparkSize, sparkSize, "FireSparkTexture", linear: false);

        // Glowing materials are brighter than white so that they bloom; erosion is how far a fading particle is eaten
        // away from its thin parts instead of only turning transparent.
        _flameMaterial = CreateMaterial(shader, flameTexture, FLAME_RENDER_QUEUE, softFade: 2.5f, erosion: 0.5f, intensity: 1.7f);
        _fireballMaterial = CreateMaterial(shader, fireballTexture, FLAME_RENDER_QUEUE, softFade: 4f, erosion: 0.8f, intensity: 2.2f);
        _sparkMaterial = CreateMaterial(shader, sparkTexture, SPARK_RENDER_QUEUE, softFade: 1.5f, erosion: 0f, intensity: 2f);
        _smokeMaterial = CreateMaterial(shader, smokeTexture, SMOKE_RENDER_QUEUE, softFade: 6f, erosion: 0.35f, intensity: 0f);
    }

    /// <summary>intensity above 0 makes a glowing, additive material; 0 makes a lit, alpha-blended one for smoke.</summary>
    private static Material CreateMaterial(Shader shader, Texture2D texture, int renderQueue, float softFade, float erosion, float intensity)
    {
        bool additive = intensity > 0f;
        var mat = new Material(shader)
        {
            name = additive ? "FireParticleAdditive" : "FireParticleAlpha",
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = renderQueue,
        };

        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", texture);
        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", texture);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
        if (mat.HasProperty("_SoftFadeDistance")) mat.SetFloat("_SoftFadeDistance", softFade);
        if (mat.HasProperty("_Erosion")) mat.SetFloat("_Erosion", erosion);
        if (mat.HasProperty("_Intensity")) mat.SetFloat("_Intensity", intensity);
        if (mat.HasProperty("_Lit")) mat.SetFloat("_Lit", additive ? 0f : 1f);

        return mat;
    }

    private static Texture2D CreateTexture(Color32[] pixels, int width, int height, string name, bool linear)
    {
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: true, linear: linear)
        {
            name = name,
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        tex.SetPixels32(pixels);
        tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        return tex;
    }
}
