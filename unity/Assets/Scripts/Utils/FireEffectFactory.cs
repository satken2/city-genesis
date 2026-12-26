using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Factory procedurally building a complete 3D fire effect sized to a building's footprint radius and height.
///
/// Types
/// ----
/// - Blaze (burning building): flames + sparks + black smoke + flickering point light.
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
/// the same materials are reused.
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
    /// 焼け跡から出る白煙の大きさを決める倍率。
    /// </summary>
    private const float PLUME_RADIUS_RATIO = 13.5f;

    /// <summary>
    /// 焼け跡の白煙が水平面から立ち上がる角度。
    /// </summary>
    private const float PLUME_TILT_DEGREES = 15f;

    /// <summary>最後に出た煙が消えるまで、爆破の描画物を残す時間。</summary>
    public const float EXPLOSION_SECONDS = 5f;

    /// <summary>花火の長さ。最後の玉はこれより前に開き、火花が消えていく途中で終わる。</summary>
    public const float FIREWORKS_SECONDS = 5f;

    /// <summary>PlayFireworks の最後の火花が消えるまでの秒数。呼び出し側はこの後に破棄する。</summary>
    public const float FIREWORKS_LIFETIME_SECONDS = 6f;

    private const float FIREWORK_LAUNCH_SECONDS = 2.8f;
    private const int FIREWORK_SHELLS = 20;
    private const short FIREWORK_STARS = 110;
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
    private static Material _windowMaterial;
    private static Material _fireballMaterial;
    private static Material _blastCloudMaterial;
    private static Material _smokeMaterial;
    private static Material _sparkMaterial;

    /// <summary>
    /// Create the complete effect of the specified type and return its root GameObject.
    /// The root belongs at the building's base in world space; all internal heights are relative.
    /// </summary>
    public static GameObject Create(PlumeKind kind, in PlumeSpec spec, Transform parent, string name, Mesh windows = null)
    {
        EnsureMaterials();

        var root = new GameObject(name);
        root.transform.SetParent(parent, false);

        if (kind == PlumeKind.Blaze)
        {
            if (windows != null)
            {
                var flames = new GameObject("WindowFlames");
                flames.transform.SetParent(root.transform, false);
                flames.AddComponent<MeshFilter>().sharedMesh = windows;
                var renderer = flames.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = _windowMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                BuildLocalSmoke(root.transform, windows);
            }
            else BuildFlames(root.transform, Mathf.Clamp(spec.Radius * .32f, 1.3f, 5f), spec.Height);
            BuildEmbers(root.transform, spec, windows);
            BuildBlazeSmoke(root.transform, spec);
            BuildFireLight(root.transform, spec);
        }
        else
        {
            BuildSmolderSmoke(root.transform, spec);
        }

        PlayPlume(root);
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
        float r = Mathf.Clamp(radius, 2.5f, 35f);

        BuildBlastFlash(root.transform, r);
        BuildBlastFire(root.transform, r);
        BuildBlastSmoke(root.transform, r);
        BuildBlastColumn(root.transform, r);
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

    public static GameObject CreateVehicleFire(Transform parent, float width)
    {
        EnsureMaterials();
        var fire = new GameObject("AccidentFire");
        fire.transform.SetParent(parent, false);
        BuildFlames(fire.transform, Mathf.Clamp(width * .55f, .7f, 1.45f), 0);
        BuildLocalSmoke(fire.transform, null);
        return fire;
    }

    // 距離で非表示になった粒子は再表示時に予熱し、一時停止中にも煙の途中の姿を出す。
    public static void PlayPlume(GameObject root)
    {
        if (!root.activeInHierarchy) return;
        foreach (var ps in root.GetComponentsInChildren<ParticleSystem>())
            if (!ps.isPlaying) PauseableParticles.Play(ps);
    }

    private static void BuildLocalSmoke(Transform parent, Mesh windows)
    {
        ParticleSystem smoke = AddSystem(parent, "LocalSmoke", _smokeMaterial, windows == null ? 64 : 360);
        var main = smoke.main;
        main.duration = 5f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(.85f, 1.55f);
        main.startSize = new ParticleSystem.MinMaxCurve(.55f, .95f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
        main.gravityModifier = -.025f;
        var emission = smoke.emission;
        emission.rateOverTime = windows == null ? 11f : Mathf.Clamp(windows.vertexCount * .25f, 6f, 85f);
        if (windows == null) SetUpwardCone(smoke, 12f, .24f);
        else SetWindows(smoke, windows, 1.6f);
        SetColorOverLifetime(smoke,
            new[] { new GradientColorKey(new Color(.035f, .03f, .025f), 0f), new GradientColorKey(new Color(.22f, .22f, .22f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(.82f, .15f), new GradientAlphaKey(0f, 1f) });
        SetSizeOverLifetime(smoke, AnimationCurve.Linear(0f, .6f, 1f, 2.5f));
        SetPuffVariants(smoke);
        SetSwayNoise(smoke, .25f, .25f, .2f);
        SetRotationOverLifetime(smoke, 8f);
        SetRendererFloat(smoke, SoftFadeDistanceId, .6f);
    }

    private static void SetWindows(ParticleSystem ps, Mesh windows, float rise)
    {
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Mesh;
        shape.mesh = windows;
        shape.meshShapeType = ParticleSystemMeshShapeType.Vertex;
        SetRise(ps, rise);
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
    /// 画面中央の地面を原点に、中央のウィンドウを囲むように花火を開く。
    /// 打ち上げ開始時の画角で配置を決め、カメラを動かしても花火は街の同じ場所に残す。
    /// </summary>
    public static IEnumerator PlayFireworks(Camera view, Transform root, System.Action<float, float> scheduleBurst)
    {
        EnsureMaterials();
        float depth = Vector3.Distance(view.transform.position, root.position) * 0.55f;
        Vector3 middle = view.ViewportToWorldPoint(new Vector3(0.5f, 0.5f, depth));
        Vector3 right = view.ViewportToWorldPoint(new Vector3(1f, 0.5f, depth)) - middle;
        Vector3 up = view.ViewportToWorldPoint(new Vector3(0.5f, 1f, depth)) - middle;
        float height = 2f * up.magnitude;
        float gravity = height * 1.05f;
        Vector3 center = middle - root.position;

        var shells = AddFireworkSystem(root, "FireworkShells", FIREWORK_SHELLS);
        var main = shells.main;
        main.duration = FIREWORK_LAUNCH_SECONDS;
        main.startSize = height * 0.005f;
        main.gravityModifier = gravity / -Physics.gravity.y;
        var renderer = shells.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.06f;
        renderer.lengthScale = 1f;

        var subEmitters = shells.subEmitters;
        subEmitters.enabled = true;
        subEmitters.AddSubEmitter(BuildFireworkFlash(shells.transform, height), ParticleSystemSubEmitterType.Death, ParticleSystemSubEmitterProperties.InheritColor);
        subEmitters.AddSubEmitter(BuildFireworkStars(shells.transform, height), ParticleSystemSubEmitterType.Death, ParticleSystemSubEmitterProperties.InheritColor);
        shells.Play(true);

        // Unity 6000.6.5f1 の Windows 版が保持する Burst は最大 8 件で、大量に登録すると破棄時に落ちる。
        // 玉は実時間に合わせて直接放ち、閃光と火花だけを各 1 件の Burst で出す。
        var random = new System.Random();
        float angle = (float)random.NextDouble() * 2f * Mathf.PI;
        float start = Time.unscaledTime;
        for (int i = 0; i < FIREWORK_SHELLS; i++)
        {
            float launch = i * FIREWORK_LAUNCH_SECONDS / FIREWORK_SHELLS;
            while (Time.unscaledTime - start < launch) yield return null;

            // 黄金角ずつ進めて連続する玉を離し、浅い視点でも手前の玉が地面に埋まらない高さを取る。
            float radius = 0.88f + (float)random.NextDouble() * 0.22f;
            float pan = radius * 0.72f * Mathf.Cos(angle);
            Vector3 target = center + right * pan + up * (radius * 0.64f * Mathf.Sin(angle));
            angle += 137.5f * Mathf.Deg2Rad;
            float rise = Mathf.Max(target.y, height * 0.12f);
            float flight = Mathf.Sqrt(2f * rise / gravity);
            shells.Emit(new ParticleSystem.EmitParams
            {
                position = new Vector3(target.x, 0f, target.z),
                velocity = Vector3.up * (gravity * flight),
                startLifetime = flight,
                startColor = FireworkColors[random.Next(FireworkColors.Length)],
            }, 1);
            scheduleBurst(flight, pan);
        }
    }

    // ------------------------------------------------------------------
    // 花火の大きさは、玉が開く奥行きでの画面の高さを基準にする。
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

    /// <summary>玉が開いた瞬間の、玉の色の淡い光。</summary>
    private static ParticleSystem BuildFireworkFlash(Transform shells, float height)
    {
        var ps = AddFireworkSystem(shells, "FireworkFlash", FIREWORK_SHELLS);
        var main = ps.main;
        main.duration = 0.1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.2f, 0.3f);
        main.startSize = height * 0.4f;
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

    /// <summary>開いた玉から球状に飛び、すぐに減速して垂れながら消える火花。</summary>
    private static ParticleSystem BuildFireworkStars(Transform shells, float height)
    {
        var ps = AddFireworkSystem(shells, "FireworkStars", FIREWORK_SHELLS * FIREWORK_STARS);
        var main = ps.main;
        main.duration = 0.1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 1.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(height * 0.0035f, height * 0.005f);
        main.gravityModifier = height * 0.006f;
        ps.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, FIREWORK_STARS) });
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = height * 0.002f;
        SetBrake(ps, height * 0.32f, height * 0.38f, 3f);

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
    // 爆心からの移動量は建物の底面半径 r（m）に合わせる。炎が止まった後も煙と砂埃は広がる。
    // ------------------------------------------------------------------

    /// <summary>爆心から一度に放つ。後を引く煙柱だけは短時間にわたって供給する。</summary>
    private static ParticleSystem AddExplosionSystem(Transform root, string name, Material material, short count,
        float delay, float duration = 0f)
    {
        var ps = AddSystem(root, name, material, count);
        var main = ps.main;
        main.prewarm = false;
        main.loop = false;
        main.startDelay = delay;
        main.duration = Mathf.Max(0.1f, duration);
        main.useUnscaledTime = true;
        // Advance lifetime off-screen as well so the explosion does not resume when it returns into view.
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        var emission = ps.emission;
        emission.rateOverTime = duration > 0f ? count / duration : 0f;
        if (duration == 0f) emission.SetBursts(new[] { new ParticleSystem.Burst(0f, count) });
        return ps;
    }

    private static void BuildBlastFlash(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastFlash", _sparkMaterial, 1, 0f);
        ps.transform.localPosition = Vector3.up * (r * 0.2f);
        var main = ps.main;
        main.startLifetime = 0.11f;
        main.startSize = r * 1.8f;
        main.startSpeed = 0f;

        var shape = ps.shape;
        shape.enabled = false;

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
        SetRendererFloat(ps, SoftFadeDistanceId, r * 0.18f);
    }

    /// <summary>Fireball: glowing puffs thrown out of the building and braked at once, cooling from white to dark red.</summary>
    private static void BuildBlastFire(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastFire", _fireballMaterial, 44, 0f);
        ps.transform.localPosition = Vector3.up * (r * 0.12f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.52f, 0.88f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 1.25f, r * 2.1f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);

        SetDomeShape(ps, r * 0.06f);
        SetBrake(ps, r * 4.5f, r * 13.5f, 5.5f);
        SetPuffVariants(ps);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(1f, 0.82f, 0.44f), 0f),
                new GradientColorKey(new Color(1f, 0.52f, 0.14f), 0.24f),
                new GradientColorKey(new Color(0.85f, 0.36f, 0.055f), 0.52f),
                new GradientColorKey(new Color(0.18f, 0.02f, 0.005f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0.42f, 0f),
                new GradientAlphaKey(0.76f, 0.26f),
                new GradientAlphaKey(0.5f, 0.6f),
                new GradientAlphaKey(0f, 1f),
            });
        SetSizeOverLifetime(ps, new AnimationCurve(new Keyframe(0f, 0.1f, 3f, 3f), new Keyframe(0.36f, 1f), new Keyframe(1f, 1.3f)));
        SetRotationOverLifetime(ps, 40f);
        SetRendererFloat(ps, SoftFadeDistanceId, r * 0.08f);
    }

    /// <summary>先頭の煙は初速を揃え、真上に抜ける芯と斜めにせり出す縁で丸い傘を作る。</summary>
    private static void BuildBlastSmoke(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastSmoke", _blastCloudMaterial, 56, 0.025f);
        ps.transform.localPosition = Vector3.up * (r * 0.12f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(3.8f, 4.9f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 1.6f, r * 2.65f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);

        SetUpwardCone(ps, 46f, r * 0.1f);
        SetBrake(ps, r * 5.2f, r * 6.8f, 8f);
        SetPuffVariants(ps);
        SetBlastSmokeColor(ps);
        SetSizeOverLifetime(ps, new AnimationCurve(new Keyframe(0f, 0.12f, 6f, 6f),
            new Keyframe(0.17f, 1f, 2f, 2f), new Keyframe(0.4f, 1.35f, 1f, 1f), new Keyframe(1f, 1.8f)));
        SetSwayNoise(ps, r * 0.16f, 1.2f / r, 0.4f);
        SetRotationOverLifetime(ps, 36f);
        SetRendererFloat(ps, SoftFadeDistanceId, r * 0.2f);
    }

    /// <summary>上昇する傘と地面の間を、遅れて同じ爆心から巻き上がる細い煙でつなぐ。</summary>
    private static void BuildBlastColumn(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastColumn", _blastCloudMaterial, 36, 0.05f, duration: 1.1f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2f, 3.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 1f, r * 1.75f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
        SetUpwardCone(ps, 13f, r * 0.18f);
        SetBrake(ps, r * 1.4f, r * 4.8f, 4f);
        SetPuffVariants(ps);
        SetBlastSmokeColor(ps);
        SetSizeOverLifetime(ps, new AnimationCurve(new Keyframe(0f, 0.32f), new Keyframe(0.2f, 1f), new Keyframe(1f, 1.6f)));
        SetSwayNoise(ps, r * 0.12f, 1.5f / r, 0.55f);
        SetRotationOverLifetime(ps, 26f);
        SetRendererFloat(ps, SoftFadeDistanceId, r * 0.25f);
    }

    private static void SetBlastSmokeColor(ParticleSystem ps)
    {
        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(0.23f, 0.16f, 0.11f), 0f),
                new GradientColorKey(new Color(0.28f, 0.265f, 0.25f), 0.28f),
                new GradientColorKey(new Color(0.55f, 0.53f, 0.51f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.86f, 0.09f),
                new GradientAlphaKey(0.68f, 0.36f),
                new GradientAlphaKey(0.3f, 0.65f),
                new GradientAlphaKey(0f, 1f),
            });
    }

    /// <summary>Dust of the collapsing building: swept outward along the ground in every direction, then hanging low.</summary>
    private static void BuildBlastDust(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastDust", _blastCloudMaterial, 60, 0.02f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.8f, 3.4f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 1.05f, r * 1.55f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);

        // A Circle shape launches outward within its local XY plane, so lay that plane flat on the ground.
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = r * 0.12f;
        shape.rotation = new Vector3(-90f, 0f, 0f);
        shape.position = new Vector3(0f, r * 0.07f, 0f);

        SetBrake(ps, r * 6.5f, r * 12f, 15f);
        SetRise(ps, r * 0.24f);
        SetPuffVariants(ps);

        SetColorOverLifetime(ps,
            new[]
            {
                new GradientColorKey(new Color(0.54f, 0.47f, 0.39f), 0f),
                new GradientColorKey(new Color(0.67f, 0.63f, 0.57f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.64f, 0.05f),
                new GradientAlphaKey(0.33f, 0.4f),
                new GradientAlphaKey(0f, 1f),
            });
        SetSizeOverLifetime(ps, new AnimationCurve(new Keyframe(0f, 0.15f), new Keyframe(0.11f, 1f), new Keyframe(1f, 1.9f)));
        SetSwayNoise(ps, r * 0.045f, 1.8f / r, 0.26f);
        SetRotationOverLifetime(ps, 10f);
        // Dust is a haze from the start; eroding its half-transparent puffs would break it into separate lumps.
        SetRendererFloat(ps, ErosionId, 0.04f);
        SetRendererFloat(ps, SoftFadeDistanceId, r * 0.22f);
    }

    /// <summary>小さな火の粉は爆風に乗って火球を追い越し、急に減速して消える。</summary>
    private static void BuildBlastSparks(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastSparks", _sparkMaterial, 38, 0f);
        ps.transform.localPosition = Vector3.up * (r * 0.16f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.24f, 0.58f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 0.023f, r * 0.048f);

        SetDomeShape(ps, r * 0.08f);
        SetBrake(ps, r * 12f, r * 23f, 4f);
        SetRendererFloat(ps, SoftFadeDistanceId, r * 0.04f);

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

    /// <summary>重い破片は放物線を描く。飛んでいる時間が建物の大きさで変わらないよう、初速と重力を同じ比率で変える。</summary>
    private static void BuildBlastDebris(Transform root, float r)
    {
        var ps = AddExplosionSystem(root, "BlastDebris", _smokeMaterial, 36, 0.01f);
        ps.transform.localPosition = Vector3.up * (r * 0.12f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 0.96f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 0.07f, r * 0.14f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(r * 4.8f, r * 7.65f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
        main.gravityModifier = r * 1.6f;

        SetUpwardCone(ps, 60f, r * 0.08f);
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

    // ------------------------------------------------------------------
    // Particle-system construction.
    // ------------------------------------------------------------------

    // 車体と窓のない屋根は、火元の幅を基準に同じ小さな炎を使う。
    private static void BuildFlames(Transform root, float r, float height)
    {
        ParticleSystem ps = AddSystem(root, "Flames", _flameMaterial, 80);

        var main = ps.main;
        main.duration = 6f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.7f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(r * .55f, r * 1.25f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * .9f, r * 1.65f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-0.22f, 0.22f);
        main.gravityModifier = -0.04f;

        var emission = ps.emission;
        emission.rateOverTime = 16f;
        SetUpwardCone(ps, 12f, r * .4f);
        var shape = ps.shape;
        shape.position = Vector3.up * height;
        SetRendererFloat(ps, SoftFadeDistanceId, r * .22f);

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

    /// <summary>Sparks: small points of light rising from the flames.</summary>
    private static void BuildEmbers(Transform root, in PlumeSpec spec, Mesh windows)
    {
        float r = Mathf.Clamp(spec.Radius, 3, 10);
        ParticleSystem ps = AddSystem(root, "Embers", _sparkMaterial, 140);

        var main = ps.main;
        main.duration = 6f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 4.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(Mathf.Max(1.3f, r * 0.45f), Mathf.Max(2.6f, r * 0.9f));
        main.startSize = new ParticleSystem.MinMaxCurve(0.09f, 0.28f);
        main.gravityModifier = -0.1f;

        var emission = ps.emission;
        emission.rateOverTime = Mathf.Clamp(r * 1.2f, 4f, 20f);

        if (windows != null) SetWindows(ps, windows, 4f);
        else
        {
            SetUpwardCone(ps, 20f, r * .35f);
            var shape = ps.shape;
            shape.position = Vector3.up * spec.Height;
        }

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
    /// 煙柱は屋根から上へ伸ばし、見下ろしたときにも窓の火元が煙に隠れないようにする。
    /// </summary>
    private static void BuildBlazeSmoke(Transform root, in PlumeSpec spec)
    {
        float r = Mathf.Clamp(spec.Radius, 3f, 18f);
        var minSpeed = Mathf.Max(2f, r * .45f);
        var maxSpeed = Mathf.Max(4f, r * .8f);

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
        emission.rateOverTime = Mathf.Clamp(r * 1.5f, 12f, 24f);

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.rotation = new Vector3(-90f, 0f, 0f);
        shape.scale = new Vector3(r * .85f, r * .85f, .4f);
        shape.position = Vector3.up * spec.Height;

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
        SetSwayNoise(ps, strength: r * .18f, frequency: .12f, scrollSpeed: .16f);
        SetDrift(ps, spec.Drift, speed: 1.4f);
        SetRendererFloat(ps, SoftFadeDistanceId, r * .26f);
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

        FireEffectTextures.BuildPuffSheets(out Color32[] litPuffs, out Color32[] glowPuffs, out Color32[] blastClouds);
        int flameWidth = FireEffectTextures.FLAME_CELL * FireEffectTextures.FLAME_FRAMES;
        int flameHeight = FireEffectTextures.FLAME_CELL * FireEffectTextures.FLAME_VARIANTS;
        int puffSide = FireEffectTextures.PUFF_CELL * FireEffectTextures.PUFF_GRID;
        int sparkSize = FireEffectTextures.SPARK_SIZE;

        Texture2D flameTexture = CreateTexture(FireEffectTextures.BuildFlameSheet(), flameWidth, flameHeight, "FireFlameTexture", linear: false);
        Texture2D fireballTexture = CreateTexture(glowPuffs, puffSide, puffSide, "FireballTexture", linear: false);
        // Holds normals and shading rather than color, so it must not be gamma-decoded.
        Texture2D smokeTexture = CreateTexture(litPuffs, puffSide, puffSide, "FireSmokeTexture", linear: true);
        Texture2D blastCloudTexture = CreateTexture(blastClouds, puffSide, puffSide, "BlastCloudTexture", linear: true);
        Texture2D sparkTexture = CreateTexture(FireEffectTextures.BuildSpark(), sparkSize, sparkSize, "FireSparkTexture", linear: false);

        // Glowing materials are brighter than white so that they bloom; erosion is how far a fading particle is eaten
        // away from its thin parts instead of only turning transparent.
        _flameMaterial = CreateMaterial(shader, flameTexture, FLAME_RENDER_QUEUE, softFade: 2.5f, erosion: 0.5f, intensity: 1.7f);
        _windowMaterial = CreateMaterial(shader, flameTexture, FLAME_RENDER_QUEUE, softFade: .18f, erosion: .25f, intensity: 1.8f);
        _windowMaterial.EnableKeyword("WINDOW_FLAMES");
        _windowMaterial.SetVector("_FlameGrid", new Vector4(FireEffectTextures.FLAME_FRAMES, FireEffectTextures.FLAME_VARIANTS, 0, 0));
        _fireballMaterial = CreateMaterial(shader, fireballTexture, FLAME_RENDER_QUEUE, softFade: 4f, erosion: 0.48f, intensity: 1.8f);
        _blastCloudMaterial = CreateMaterial(shader, blastCloudTexture, SMOKE_RENDER_QUEUE, softFade: 1f, erosion: 0.16f, intensity: 0f);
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
