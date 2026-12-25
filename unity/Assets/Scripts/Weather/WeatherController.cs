using System.Collections;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.InputSystem;
#endif
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Manage Unity sky, lighting, fog, and precipitation from weather, time, and climate. Do not write to economics, master data, or saves.
/// Weather slowly transitions between neighboring states through WeatherChain, independently of epochs; WeatherClock advances time,
/// which is also the countdown to the next epoch (reported to the UI with clock:state, and epoch:due when the cycle ends).
/// Read climate name and monthly occurrence shares from climate and current_date in GET /api/v1/city.
/// </summary>
public sealed class WeatherController : MonoBehaviour
{
    public static WeatherController Instance { get; private set; }
    public int CurrentIndex { get; private set; }
    public bool Locked { get; private set; }
    public float TransitionSeconds = 45f;
    public string Climate { get; private set; } = "";
    public int Season { get; private set; } = WeatherClimate.Spring;
    public WeatherClock Clock { get; } = new WeatherClock();

    /// <summary>Current rainfall (0 to 3), including transitions, used for ambience rain intensity.</summary>
    public float RainAmount => Blended().Rain;

    private readonly System.Random random = new System.Random();
    private IpcClient ipc;
    private GameStateManager state;
    private Coroutine query;
    private bool pending, suspended, sessionStart = true;
    private bool awaitingDawn;
    private bool editing, connectorsOnly, windowEditing, dueSent;
    private bool publishedRunning, publishedWorldPaused, publishedEditing;
    private float publishedRemaining = -1f, publishedAt;
    private string presentationId, climateReadPresentationId;
    private float retryAt, dwellLeft, probeAt, cookieAt;
    private Material sky;
    private Light sun;
    private Texture2D cookie;
    private UniversalAdditionalLightData sunData;
    private Look fromLook, toLook;
    private float blend = 1f, blendSeconds = 1f;
    private float snowCover;
    private float cloudSeed, cookieCoverage = -1f, cookieThickness = -1f;
    private IReadOnlyList<int> weights = WeatherClimate.InitialWeights();
    private EnvironmentSnapshot original;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private bool panel;
    private GUIStyle panelStyle;
#endif
    private ReflectionProbe reflection;
    private ReflectionProbe glassProbe;
    private int glassRender = -1;
    private bool glassReady;
    private float glassUpdateAt;
    private static readonly int GlassCityId = Shader.PropertyToID("_GlassCity");
    private static readonly int GlassLightId = Shader.PropertyToID("_GlassLight");
    private WeatherPrecipitation precipitation;
    private bool aerialLook;
    // 夜景は時計とは独立した表示指定。
    private bool nightView;
    private float nightBlend;
    // 手動の夜景だけを調光する。4段目を基準に、暗い側では月明かりもほぼ消えるまで絞る。
    private static readonly float[] NightBrightnessScales = { 0.01f, 0.12f, 0.43f, 1f, 1.75f };
    private int nightBrightness = 4;
    private const float NightTransitionSeconds = 1.5f;

    public const float SunRotationIntervalSeconds = 5f;
    private const float ClockToleranceSeconds = 0.5f; // Drift from the UI's local countdown tolerated before resending clock:state.
    private const float GroundAlbedo = 0.2f; // Typical reflectance of streets and vegetation.
    private const float AdaptationExponent = 0.25f; // Share of the weather's light loss that the eye's adaptation recovers, in log scale.
    private static readonly float ClearIntensity = WeatherPreset.All[WeatherPreset.IndexOf("clear")].Intensity;
    private static readonly int SunScatterId = Shader.PropertyToID("_SunScatterFraction");
    private static readonly int RoadRainId = Shader.PropertyToID("_RoadRain");
    private static readonly int SnowCoverId = Shader.PropertyToID("_CitySnowCover");
    private static readonly Color LowSunZenith = Hex("696E9B"), LowSunHorizon = Hex("ECA68D"), LowSunLight = Hex("FFA477"), LowSunCloud = Hex("EDB7AB");
    private static readonly Color NightZenith = Hex("101C39"), NightHorizon = Hex("445779"), NightCloud = Hex("4C6082");
    private static readonly Color MoonLight = Hex("A6C7FF");
    private static readonly Quaternion MoonRotation = Quaternion.Euler(39f, 142f, 0f);

    private sealed class CityResponse { public CityState city; }
    private sealed class CityState { public int? epoch; public WeatherClimateSettings climate; public int? current_date; }

    /// <summary>Weather appearance, interpolated between adjacent states during transitions.</summary>
    private struct Look
    {
        public Color Zenith, Horizon, Sun, Cloud;
        public float Intensity, Coverage, Thickness, Haze, Shadow, Rain, Snow;

        public static Look Of(WeatherPreset p) => new Look
        {
            Zenith = p.Zenith, Horizon = p.Horizon, Sun = p.Sun, Cloud = p.Cloud, Intensity = p.Intensity,
            Coverage = p.Coverage, Thickness = p.Thickness, Haze = p.Haze, Shadow = p.Shadow, Rain = p.Rain, Snow = p.Snow,
        };

        public static Look Lerp(Look a, Look b, float t) => new Look
        {
            Zenith = Color.Lerp(a.Zenith, b.Zenith, t), Horizon = Color.Lerp(a.Horizon, b.Horizon, t),
            Sun = Color.Lerp(a.Sun, b.Sun, t), Cloud = Color.Lerp(a.Cloud, b.Cloud, t),
            Intensity = Mathf.Lerp(a.Intensity, b.Intensity, t), Coverage = Mathf.Lerp(a.Coverage, b.Coverage, t),
            Thickness = Mathf.Lerp(a.Thickness, b.Thickness, t), Haze = Mathf.Lerp(a.Haze, b.Haze, t),
            Shadow = Mathf.Lerp(a.Shadow, b.Shadow, t), Rain = Mathf.Lerp(a.Rain, b.Rain, t), Snow = Mathf.Lerp(a.Snow, b.Snow, t),
        };
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    private void Start()
    {
        var shader = Resources.Load<Shader>("Weather/Atmosphere");
        if (shader == null || !shader.isSupported)
        {
            Debug.LogError("Weather: 空のシェーダーを読み込めません。");
            enabled = false;
            return;
        }
        sun = RenderSettings.sun;
        if (sun == null)
        {
            foreach (var light in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (light.type == LightType.Directional && light.isActiveAndEnabled &&
                    (sun == null || light.intensity > sun.intensity)) sun = light;
        }
        if (sun == null)
        {
            Debug.LogError("Weather: シーンに有効なDirectional Lightがありません。");
            enabled = false;
            return;
        }
        sunData = sun.GetUniversalAdditionalLightData();
        original = new EnvironmentSnapshot(sun, sunData);
        sky = new Material(shader) { name = "Weather sky (runtime)" };
        cookie = new Texture2D(128, 128, TextureFormat.RGBA32, false, true)
            { name = "Weather cloud shadows", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
        RenderSettings.skybox = sky;
        RenderSettings.sun = sun;
        RenderSettings.ambientMode = AmbientMode.Custom;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        sun.useColorTemperature = false;
        sunData.lightCookieSize = new Vector2(2600, 2600);
        // If Realtime Reflection Probes is disabled in quality settings, this probe is unused,
        // and the scene's default environment reflection, the Editor's blue-sky skybox, appears regardless of weather.
        var reflectionObject = new GameObject("Weather sky reflection");
        reflectionObject.transform.SetParent(transform, false);
        reflection = reflectionObject.AddComponent<ReflectionProbe>();
        reflection.mode = ReflectionProbeMode.Realtime;
        reflection.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        reflection.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
        reflection.clearFlags = ReflectionProbeClearFlags.Skybox;
        reflection.cullingMask = 0;   // Render only the sky, without rerendering city meshes for reflections.
        reflection.resolution = 64;
        reflection.size = Vector3.one * 1000000f;
        reflection.importance = 0;    // Give scene-placed local reflection probes priority.
        precipitation = gameObject.AddComponent<WeatherPrecipitation>();
        cloudSeed = NewSeed();
        StartWeather(WeatherChain.Sample(random, weights));
        IpcStateCoordinator.OnStateApplied += StateApplied;
    }

    private void Update()
    {
        if (sky == null) return;
        BindEvents();
        if (pending && query == null && !suspended && Time.unscaledTime >= retryAt)
            query = StartCoroutine(ReadCity());
        float seconds = Time.unscaledDeltaTime;
        bool executing = ipc != null && ipc.EpochExecuting;
        Clock.WorldPaused = TrafficClock.Paused || InteriorMode.IsActive;
        // 新しい日は更新後の気候と日付で天気を選び直し、見えている天気から通常の速さで移り変わる。
        if (Clock.Advance(seconds, executing) && !Locked)
        {
            int next = WeatherChain.Sample(random, weights);
            dwellLeft = WeatherChain.Dwell(random, next) * (float)random.NextDouble();
            BeginTransition(next, TransitionSeconds);
        }
        UpdateEpochClock(executing);
        AdvanceWeather(seconds);
        float previous = nightBlend;
        nightBlend = Mathf.MoveTowards(nightBlend, nightView ? 1f : 0f, seconds / NightTransitionSeconds);
        ApplyEnvironment();
        if (previous != nightBlend && (nightBlend == 0f || nightBlend == 1f)) probeAt = 0f;
        RefreshSky(false);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        HandleKeys();
#endif
    }

    private void BindEvents()
    {
        if (ipc != IpcClient.Instance)
        {
            UnbindIpc();
            ipc = IpcClient.Instance;
            if (ipc != null)
            {
                ipc.OnSessionReload += RequestCity;
                ipc.OnSessionForceReload += RequestCity;
                ipc.OnWorldTurnPassed += RequestCity;
                ipc.OnSessionReset += Suspend;
                ipc.OnGameEnd += Suspend;
                ipc.OnGameStart += BeginSession;
                ipc.OnEpochCompleted += CompleteEpoch;
                ipc.OnEpochExecuting += SetEpochExecuting;
                ipc.OnWeatherQuery += PublishWeather;
                ipc.OnWeatherSet += SetWeatherFromUi;
                ipc.OnNightViewSet += SetNightView;
                ipc.OnClockSet += SetClock;
                ipc.OnClockExtend += ExtendClock;
                PublishWeather();
            }
        }
        if (state != GameStateManager.Instance)
        {
            if (state != null) state.OnStateChanged -= StateChanged;
            state = GameStateManager.Instance;
            if (state != null)
            {
                state.OnStateChanged += StateChanged;
                if (state.IsGameStarted()) BeginSession();
            }
        }
    }

    private void StateChanged(GameStateManager.GameState value)
    {
        if (value == GameStateManager.GameState.Game) BeginSession();
        else Suspend();
    }

    private void BeginSession()
    {
        CancelQuery();
        ResetPresentation();
        sessionStart = true;
        suspended = false;
        RequestCity();
    }

    private void Suspend()
    {
        CancelQuery();
        ResetPresentation();
        sessionStart = true;
        suspended = true;
        pending = false;
    }

    private void ResetPresentation()
    {
        presentationId = climateReadPresentationId = null;
        awaitingDawn = false;
        Clock.StartMorning();
        nightBlend = 0f;
        snowCover = 0f;
        if (nightView) SetNightView(false);
    }

    private void CancelQuery()
    {
        if (query != null) StopCoroutine(query);
        query = null;
    }

    private void RequestCity() { pending = true; retryAt = 0; }

    private void CompleteEpoch(string id)
    {
        if (suspended || string.IsNullOrEmpty(id) || presentationId == id) return;
        presentationId = id;
        awaitingDawn = false;
        Clock.CompleteEpoch();
    }

    private void SetEpochExecuting(bool executing)
    {
        if (executing || suspended) return;
        // A run that failed before completing has no presentation; the clock returns to the countdown by itself.
        if (presentationId == null) return;
        bool climateReady = climateReadPresentationId == presentationId && query == null && !pending;
        presentationId = climateReadPresentationId = null;
        if (climateReady)
        {
            Clock.RequestDawn();
            return;
        }
        awaitingDawn = true;
        RequestCity();
    }

    private IEnumerator ReadCity()
    {
        // Serialize concurrent requests, retaining reloads received during a fetch as the next request.
        pending = false;
        // 新しい日付を保証できるのは、エポックの計算完了の通知以降に始めた取得だけ。
        string requestedPresentationId = presentationId;
        bool received = false;
        yield return ApiClient.Get<CityResponse>("/city/", response =>
        {
            if (response?.city?.epoch == null) return;
            received = true;
            ApplyCity(response.city);
            climateReadPresentationId = requestedPresentationId;
        }, _ => { });
        query = null;
        if (!received) { pending = true; retryAt = Time.unscaledTime + 5f; }
        // 通信失敗でも日の出を止めず、割合の再取得は通常の再試行に任せる。
        if (awaitingDawn && (!received || !pending))
        {
            awaitingDawn = false;
            Clock.RequestDawn();
        }
    }

    private void ApplyCity(CityState city)
    {
        bool first = sessionStart;
        sessionStart = false;
        if (city.climate?.months?.Length != 12) return;
        Climate = city.climate.name;
        if (city.current_date.HasValue) Season = WeatherClimate.SeasonOf(city.current_date.Value);
        var next = WeatherClimate.Weights(city.climate, city.current_date ?? 0);
        bool changed = false;
        for (int i = 0; i < next.Count; i++) changed |= next[i] != weights[i];
        weights = next;
        bool published = false;
        if (first && !Clock.IsPresenting)
        {
            // Session start is hidden behind loading, so reselect weather for that city's climate/season and begin in the morning.
            if (!Locked) { cloudSeed = NewSeed(); StartWeather(WeatherChain.Sample(random, weights)); published = true; }
            Clock.StartMorning();
        }
        if (changed && !published) PublishWeather();
    }

    private void SetClock(float cycleSeconds, bool stopped, WeatherClock.TurnSky turnSky, bool editingInWindow)
    {
        windowEditing = editingInWindow;
        Clock.CycleSeconds = cycleSeconds > 0f ? cycleSeconds : WeatherClock.DefaultCycleSeconds;
        Clock.Stopped = stopped;
        Clock.Sky = turnSky;
        PublishClock(true);
    }

    private void ExtendClock(float seconds)
    {
        Clock.Extend(seconds);
        PublishClock(true);
    }

    /// <summary>
    /// Unity's input states other than STATE_NORMAL are all editing; the next epoch waits at the cycle's end until editing ends.
    /// Placing something new is not, since the core accepts it during the run. UI windows that edit without a state here report
    /// it with the clock settings (windowEditing).
    /// </summary>
    private void StateApplied(string value)
    {
        editing = value != "STATE_NORMAL" && !IpcStateCoordinator.PlacingNew;
        // A facility's detail panel shows its terminals in this state, and an epoch's start ends it (IpcStateCoordinator).
        connectorsOnly = value == "STATE_EDIT_CONNECTOR";
    }

    /// <summary>Report the cycle's end once each time it becomes due, and the countdown whenever it departs from the UI's local count.</summary>
    private void UpdateEpochClock(bool executing)
    {
        bool due = !suspended && !executing && !editing && !windowEditing && !Clock.Stopped && !Clock.Paused && !Clock.WorldPaused && Clock.CycleEnded;
        if (due && !dueSent) ipc?.EmitEpochDue();
        dueSent = due;
        PublishClock(false);
    }

    private void PublishClock(bool force)
    {
        if (ipc == null) return;
        bool running = Clock.Running;
        bool worldPaused = Clock.WorldPaused;
        bool blocksStart = windowEditing || (editing && !connectorsOnly);
        float remaining = Clock.RemainingSeconds;
        float expected = publishedRunning ? publishedRemaining - (Time.unscaledTime - publishedAt) : publishedRemaining;
        if (!force && running == publishedRunning && worldPaused == publishedWorldPaused && blocksStart == publishedEditing
            && Mathf.Abs(remaining - expected) < ClockToleranceSeconds) return;
        publishedRunning = running;
        publishedWorldPaused = worldPaused;
        publishedEditing = blocksStart;
        publishedRemaining = remaining;
        publishedAt = Time.unscaledTime;
        ipc.EmitClockState(remaining, running, worldPaused, blocksStart);
    }

    private void AdvanceWeather(float seconds)
    {
        if (Clock.IsPresenting || TrafficClock.Paused || InteriorMode.IsActive) return;
        if (blend < 1f) blend = Mathf.Min(1f, blend + seconds / blendSeconds);
        // 固定するのは天気の抽選だけ。撮影用の晴天や夜間の粒子数によって積雪を変えない。
        if (!suspended && !sessionStart)
        {
            Look look = Blended();
            snowCover = NextSnowCover(snowCover, look.Snow, look.Rain, look.Coverage, seconds);
        }
        if (Locked) return;
        dwellLeft -= seconds;
        if (dwellLeft > 0f) return;
        int next = WeatherChain.Step(random, CurrentIndex, weights);
        dwellLeft = WeatherChain.Dwell(random, next);
        if (next != CurrentIndex) BeginTransition(next, TransitionSeconds);
    }

    internal static float NextSnowCover(float cover, float snow, float rain, float cloud, float seconds)
    {
        // 小雪・雪・吹雪の上限まで約45秒。弱まっても降雪中は既に積もった分を残す。
        if (snow > 0f)
        {
            float limit = snow / 3f;
            return Mathf.MoveTowards(cover, Mathf.Max(cover, limit), seconds * limit / 45f);
        }
        // 晴れ間と雨で融雪が早まる。全面が白い状態から曇天で約3分、大雨で約45秒。
        return Mathf.MoveTowards(cover, 0f, seconds * (2f - cloud + rain) / 180f);
    }

    /// <summary>Switch immediately as if observing weather midway, choosing remaining duration from within one weather spell.</summary>
    private void StartWeather(int index)
    {
        dwellLeft = WeatherChain.Dwell(random, index) * (float)random.NextDouble();
        BeginTransition(index, 0f);
        ApplyEnvironment();
        RefreshSky(true);
        precipitation.ClearStopped();
    }

    private void BeginTransition(int index, float seconds)
    {
        fromLook = Blended();
        toLook = Look.Of(WeatherPreset.All[index]);
        CurrentIndex = index;
        blendSeconds = Mathf.Max(0.01f, seconds);
        blend = seconds > 0f ? 0f : 1f;
        PublishWeather();
    }

    private Look Blended() => Look.Lerp(fromLook, toLook, Mathf.SmoothStep(0f, 1f, blend));

    private Look Displayed() => aerialLook ? Look.Of(WeatherPreset.All[WeatherPreset.IndexOf("clear")]) : Blended();

    /// <summary>
    /// Draw clear noon while the aerial photo is captured so every tile shares one light. Only the drawing changes: the clock,
    /// the weather sequence, and what the UI shows keep running from where they were.
    /// </summary>
    public void SetAerialLook(bool value)
    {
        if (aerialLook == value || sky == null) return;
        aerialLook = value;
        ApplyEnvironment();
        // Render all six faces on the next frame during aerial capture so the first shot never samples pre-capture weather/time.
        reflection.timeSlicingMode = value ? ReflectionProbeTimeSlicingMode.NoTimeSlicing : ReflectionProbeTimeSlicingMode.IndividualFaces;
        RefreshSky(true);
    }

    /// <summary>Select and display weather. Default is immediate switching and locking for capture.</summary>
    public void SelectWeather(int index, bool lockWeather = true, bool immediate = true)
    {
        if (sky == null || index < 0 || index >= WeatherPreset.All.Count) return;
        Locked = lockWeather;
        dwellLeft = WeatherChain.Dwell(random, index);
        BeginTransition(index, immediate ? 0f : TransitionSeconds);
        if (!immediate) return;
        ApplyEnvironment();
        RefreshSky(true);
        precipitation.ClearStopped();
    }

    /// <summary>Toggle locking. Unlocking resumes natural transitions from the current weather.</summary>
    public void SetLocked(bool value)
    {
        Locked = value;
        if (!value) dwellLeft = WeatherChain.Dwell(random, CurrentIndex) * (float)random.NextDouble();
        PublishWeather();
    }

    public void SetWeatherFromUi(string id)
    {
        if (string.IsNullOrEmpty(id)) { SetLocked(false); return; }
        int index = WeatherPreset.IndexOf(id);
        if (index >= 0) SelectWeather(index);
        else PublishWeather();
    }

    public void SetNightView(bool enabled, int? brightness = null)
    {
        if (brightness.HasValue) nightBrightness = Mathf.Clamp(brightness.Value, 1, NightBrightnessScales.Length);
        nightView = enabled;
        PublishWeather();
    }

    public void PublishWeather()
    {
        if (sky == null || IpcClient.Instance == null) return;
        var options = new object[WeatherPreset.All.Count];
        for (int i = 0; i < options.Length; i++)
        {
            var preset = WeatherPreset.All[i];
            options[i] = new { id = preset.Id, weight = weights[i], rain = preset.Rain, snow = preset.Snow };
        }
        var current = WeatherPreset.All[CurrentIndex];
        IpcClient.Instance.EmitWeatherState(current.Id, Locked, current.Rain, current.Snow, options, nightView, nightBrightness);
    }

    private void ApplyEnvironment()
    {
        Look look = Displayed();
        float phase = aerialLook ? WeatherClock.NoonPhase : Clock.Phase;
        float elevation = WeatherClock.ElevationAt(phase);
        float preview = aerialLook ? 0f : Mathf.SmoothStep(0f, 1f, nightBlend);
        float darkness = aerialLook ? 0f : Mathf.Lerp(Clock.Darkness, 1f, preview);
        float nightScale = Mathf.Lerp(1f, NightBrightnessScales[nightBrightness - 1], preview);
        float skyScale = Mathf.Sqrt(nightScale);
        // Blend toward sunset colors as the sun lowers, and night colors during darkness/twilight. Thick cloud weakens sunset coloration.
        float golden = (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2f, 22f, elevation))) * (1f - 0.8f * look.Coverage);
        Color zenith = Color.Lerp(Color.Lerp(look.Zenith, LowSunZenith, golden), NightZenith * skyScale, darkness);
        Color horizon = Color.Lerp(Color.Lerp(look.Horizon, LowSunHorizon, golden), NightHorizon * skyScale, darkness);
        Color cloudColor = Color.Lerp(Color.Lerp(look.Cloud, LowSunCloud, golden), NightCloud * skyScale, darkness);
        Color sunlight = Color.Lerp(look.Sun, LowSunLight, golden);
        // 太陽が低くなると大気を通る距離が延び、地平線を越えるまでに直射日光が弱まる。
        float daylight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-3f, 5f, elevation)) * (1f - darkness);
        float lowSun = Mathf.Lerp(0.6f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 30f, elevation)));
        // Snap directional light rotation to discrete intervals during normal daytime to prevent continuous shadow-map texel swimming;
        // keep epoch sunset/sunrise transitions, the sun's quick return, and aerial captures exact.
        float lightPhase = Clock.IsPresenting || Clock.Gliding || aerialLook ? phase : SnapSunPhase(phase);
        // Bearing points toward the sun, whereas Light.forward follows the light, so reverse it. Do not illuminate from below the horizon.
        // 夕暮れの最後に同じ平行光を月明かりへ移す。空の太陽と影は日光とともに消す。
        var sunRotation = Quaternion.Euler(Mathf.Max(WeatherClock.ElevationAt(lightPhase), 2f), WeatherClock.AzimuthAt(lightPhase) + 180f, 0f);
        float moon = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.72f, 1f, darkness));
        sun.transform.rotation = Quaternion.Slerp(sunRotation, MoonRotation, moon);
        sun.color = Color.Lerp(sunlight, MoonLight, moon);
        // Exposure is fixed, so lift light falling on the city under cloud like the eye adapts; the sky keeps its own colors.
        float adaptation = Mathf.Pow(ClearIntensity / look.Intensity, AdaptationExponent);
        // 快晴の高い太陽だけを強める。順応と照り返しには元の光量を使い、日陰と曇天の色を保つ。
        float clearNoon = Mathf.InverseLerp(0.8f, 1f, look.Shadow) * daylight *
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(8f, 30f, elevation));
        float direct = Mathf.Lerp(look.Intensity * adaptation, 2.8f, clearNoon);
        sun.intensity = direct * lowSun * daylight + moon * nightScale * Mathf.Lerp(0.17f, 0.045f, look.Coverage);
        NightLights.SetLevel(darkness);
        var shadows = !GraphicsConfig.SunShadows ? LightShadows.None : GraphicsConfig.SoftShadows ? LightShadows.Soft : LightShadows.Hard;
        if (sun.shadows != shadows) sun.shadows = shadows;
        sun.shadowStrength = look.Shadow * daylight * (1f - moon);
        // Shadow strength is the fraction of sunlight arriving as a point source; clouds diffuse the rest, which water does not reflect sharply.
        Shader.SetGlobalFloat(SunScatterId, 1f - look.Shadow * (1f - moon));
        sky.SetColor("_Zenith", zenith);
        sky.SetColor("_Horizon", horizon);
        sky.SetColor("_SunColor", sunlight * (1f - darkness));
        sky.SetColor("_CloudColor", cloudColor);
        sky.SetVector("_SunDirection", SunDirection(elevation, WeatherClock.AzimuthAt(phase)));
        sky.SetFloat("_Coverage", look.Coverage);
        sky.SetFloat("_Thickness", look.Thickness);
        sky.SetFloat("_Seed", cloudSeed);
        RenderSettings.ambientSkyColor = Color.Lerp(zenith, horizon, 0.55f) * 0.75f;
        RenderSettings.ambientEquatorColor = horizon * 0.48f;
        RenderSettings.ambientGroundColor = horizon * 0.22f;
        // Explicitly provide SH for URP dynamic meshes to reflect overcast diffuse lighting without waiting for a sky rebake.
        // 空からの青い拡散光と、舗装や外壁が返す暖かい日差しを上下の半球に分ける。
        // 太陽が低いと地面の受ける光が減る。夜の月光は日中の照り返しに含めない。
        Color skylight = (horizon.linear * Mathf.Lerp(0.28f, 0.48f, look.Coverage) + zenith.linear * 0.12f) * adaptation;
        skylight *= 1f + daylight * Mathf.Lerp(0.85f, 0.32f, look.Coverage);
        // 夜空と環境光の明るさを分け、無灯火の土地でも斜面や日陰の壁を見分けられるようにする。
        skylight = Color.Lerp(skylight, new Color(0.128f, 0.178f, 0.276f) * nightScale, darkness);
        float irradiance = look.Intensity * adaptation * daylight * lowSun * Mathf.Max(0f, Mathf.Sin(elevation * Mathf.Deg2Rad));
        Color bounce = skylight * GroundAlbedo + sunlight.linear * new Color(0.38f, 0.32f, 0.26f) * irradiance;
        skylight *= 1f - 0.06f * clearNoon;
        bounce *= 1f - 0.35f * clearNoon;
        var ambient = new SphericalHarmonicsL2();
        for (int c = 0; c < 3; c++)
        {
            ambient[c, 0] = (skylight[c] + bounce[c]) * 0.5f;
            ambient[c, 1] = (skylight[c] - bounce[c]) * 0.5f;
        }
        RenderSettings.ambientProbe = ambient;
        UpdateWindowReflections(daylight * lowSun, skylight, bounce);
        // Scale visibility exponentially with haze and extend it with camera altitude so high views keep the ground clear while blending the horizon.
        float clearness = 1f - look.Haze;
        float altitude = Camera.main != null ? Mathf.Max(0f, Camera.main.transform.position.y) : 0f;
        float fogEnd = 1400f * Mathf.Pow(12f, clearness) + altitude * 4.5f * clearness;
        float fogStart = Mathf.Min(fogEnd * 0.15f + altitude * 1.5f * clearness, fogEnd * 0.7f);
        // 夜は近くから薄く霞ませ、手前の街並みと遠くの点灯を分ける。上空では地表までの距離を確保する。
        fogStart = Mathf.Lerp(fogStart, Mathf.Min(fogStart, 60f + altitude), darkness);
        fogEnd = Mathf.Lerp(fogEnd, Mathf.Min(fogEnd, 2300f + altitude * 4f), darkness);
        RenderSettings.fogColor = horizon;
        RenderSettings.fogStartDistance = fogStart;
        RenderSettings.fogEndDistance = fogEnd;
        // 路面は雨粒と同じ遷移に従う。夜の粒子数の補正は水たまりの面積に影響させない。
        Shader.SetGlobalFloat(RoadRainId, GraphicsConfig.DetailModels ? look.Rain / 3f : 0f);
        Shader.SetGlobalFloat(SnowCoverId, GraphicsConfig.DetailModels && !aerialLook ? snowCover : 0f);
        precipitation.SetLevels(look.Rain, look.Snow, Mathf.Lerp(1f, 0.42f, darkness));
    }

    private void CreateWindowProbe(int resolution, bool spreadFaces)
    {
        // 水面や一般の材質は空を参照し、街並みは窓だけが明示的に読む。
        var glassObject = new GameObject("Window reflections");
        glassObject.transform.SetParent(transform, false);
        glassProbe = glassObject.AddComponent<ReflectionProbe>();
        glassProbe.mode = ReflectionProbeMode.Realtime;
        glassProbe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        glassProbe.clearFlags = ReflectionProbeClearFlags.Skybox;
        glassProbe.cullingMask = LayerMask.GetMask("Default", "Ground", "Water");
        glassProbe.size = Vector3.zero;
        glassProbe.nearClipPlane = 1f;
        glassProbe.farClipPlane = 1200f;
        glassProbe.hdr = true;
        glassProbe.resolution = resolution;
        glassProbe.timeSlicingMode = spreadFaces ? ReflectionProbeTimeSlicingMode.IndividualFaces : ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
    }

    private void ReleaseWindowProbe()
    {
        Shader.SetGlobalVector(GlassLightId, Vector4.zero);
        Shader.SetGlobalTexture(GlassCityId, null);
        if (glassProbe != null) Destroy(glassProbe.gameObject);
        glassProbe = null;
        glassRender = -1;
        glassReady = false;
        glassUpdateAt = 0f;
    }

    private void UpdateWindowReflections(float daylight, Color skyLight, Color bounce)
    {
        var camera = Camera.main;
        var settings = GraphicsConfig.WindowReflections;
        bool visible = daylight > 0f && !aerialLook && !InteriorMode.IsActive && camera != null
            && (state == null || state.IsWorldVisible) && QualitySettings.realtimeReflectionProbes;
        int resolution = visible ? settings.resolution : 0;
        // Unity は撮影済みのプローブの解像度を変えても元の描画先を再利用する。サイズの切り替え時に作り直す。
        if (glassProbe != null && glassProbe.resolution != resolution) ReleaseWindowProbe();
        if (resolution == 0) return;
        if (glassProbe == null) CreateWindowProbe(resolution, settings.spreadFaces);
        if (glassRender >= 0 && glassProbe.IsFinishedRendering(glassRender))
        {
            Shader.SetGlobalTexture(GlassCityId, glassProbe.texture);
            glassReady = true;
            glassRender = -1;
        }
        // 直射の届かない窓でもカーテンには外の光が回り込む。初回の撮影中は元の窓材を見せる。
        Color room = (skyLight + bounce) * 0.5f;
        Shader.SetGlobalVector(GlassLightId, new Vector4(room.r, room.g, room.b, glassReady ? daylight : 0f));
        // 街全体で一組を共有する。標準では六面の撮影を別フレームに分散し、高品質では同じ瞬間の街を映す。
        if (glassRender >= 0 || Time.unscaledTime < glassUpdateAt) return;
        glassProbe.transform.position = camera.transform.position;
        glassRender = glassProbe.RenderProbe();
        glassUpdateAt = Time.unscaledTime + settings.interval;
    }

    /// <summary>Sky reflections and cloud shadows are expensive to rebuild, so update only after sufficient change and at fixed intervals.</summary>
    private void RefreshSky(bool force)
    {
        Look look = Displayed();
        float now = Time.unscaledTime;
        bool cloudsMoved = Mathf.Abs(look.Coverage - cookieCoverage) > 0.02f || Mathf.Abs(look.Thickness - cookieThickness) > 0.04f;
        if (force || (cloudsMoved && now >= cookieAt))
        {
            BuildCookie(look.Coverage, look.Thickness);
            cookieAt = now + 0.5f;
        }
        if (force || now >= probeAt)
        {
            reflection.RenderProbe();
            probeAt = now + 3f;
        }
    }

    private void BuildCookie(float coverage, float thickness)
    {
        cookieCoverage = coverage;
        cookieThickness = thickness;
        // Blend periodic boundaries to hide cloud-shadow tile seams over the city.
        var pixels = new Color[128 * 128];
        for (int y = 0; y < 128; y++)
        for (int x = 0; x < 128; x++)
        {
            float u = x / 128f, v = y / 128f;
            float Noise(float a, float b) => Mathf.PerlinNoise(a * 5 + cloudSeed, b * 5 + cloudSeed);
            float n = Mathf.Lerp(Mathf.Lerp(Noise(u,v), Noise(u-1,v), u),
                Mathf.Lerp(Noise(u,v-1), Noise(u-1,v-1), u), v);
            float shade = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(1-coverage, 1.25f-coverage, n));
            float value = 1 - shade * Mathf.Min(0.5f, thickness * 0.45f);
            pixels[y * 128 + x] = new Color(value, value, value, 1);
        }
        cookie.SetPixels(pixels);
        cookie.Apply(false, false);
        sun.cookie = cookie;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    // Debug panel and time/weather shortcuts (F9, F3-F7, F10-F11) are excluded from production builds.
    private void HandleKeys()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (keyboard.f9Key.wasPressedThisFrame) panel = !panel;
        if (!panel || Clock.IsPresenting) return;
        int count = WeatherPreset.All.Count;
        if (keyboard.f6Key.wasPressedThisFrame) SelectWeather((CurrentIndex + count - 1) % count);
        if (keyboard.f7Key.wasPressedThisFrame) SelectWeather((CurrentIndex + 1) % count);
        if (keyboard.f10Key.wasPressedThisFrame) SetLocked(!Locked);
        if (keyboard.f11Key.wasPressedThisFrame) { Locked = false; StartWeather(WeatherChain.Sample(random, weights)); }
        if (keyboard.f3Key.wasPressedThisFrame) Clock.Step(-1f);
        if (keyboard.f4Key.wasPressedThisFrame) Clock.Step(1f);
        if (keyboard.f5Key.wasPressedThisFrame) Clock.Paused = !Clock.Paused;
    }

    private void OnGUI()
    {
        if (!panel || sky == null || Clock.IsPresenting) return;
        if (panelStyle == null) panelStyle = new GUIStyle(GUI.skin.box)
            { font = UiFontProvider.GetFont(16), fontSize = 16, alignment = TextAnchor.UpperLeft, padding = new RectOffset(16,16,12,12) };
        float hours = Clock.Hours;
        int hour = Mathf.FloorToInt(hours), minute = Mathf.FloorToInt((hours - hour) * 60f);
        GUI.Box(new Rect(20, 70, 560, 176),
            $"天気 / Weather   {CurrentIndex + 1:00}/{WeatherPreset.All.Count}  {WeatherPreset.All[CurrentIndex].Name}   {(Locked ? "固定 / Locked" : "自動 / Auto")}\n" +
            $"気候 / Climate   {Climate}   {WeatherClimate.SeasonName(Season)}\n" +
            $"時刻 / Time   {hour:00}:{minute:00}{(Clock.Paused ? "   停止 / Paused" : "")}\n" +
            "F6/F7 天気   F10 固定   F11 再抽選\nF3/F4 時刻を1時間戻す/進める   F5 時刻の停止\nF9 パネルを閉じる（撮影前に非表示）", panelStyle);
    }
#endif

    private void UnbindIpc()
    {
        if (ipc == null) return;
        ipc.OnSessionReload -= RequestCity;
        ipc.OnSessionForceReload -= RequestCity;
        ipc.OnWorldTurnPassed -= RequestCity;
        ipc.OnSessionReset -= Suspend;
        ipc.OnGameEnd -= Suspend;
        ipc.OnGameStart -= BeginSession;
        ipc.OnEpochCompleted -= CompleteEpoch;
        ipc.OnEpochExecuting -= SetEpochExecuting;
        ipc.OnWeatherQuery -= PublishWeather;
        ipc.OnWeatherSet -= SetWeatherFromUi;
        ipc.OnNightViewSet -= SetNightView;
        ipc.OnClockSet -= SetClock;
        ipc.OnClockExtend -= ExtendClock;
    }

    private float NewSeed() => (float)(random.NextDouble() * 100.0);

    private float SnapSunPhase(float phase)
    {
        float step = SunRotationIntervalSeconds * Clock.PhasePerSecond;
        if (step <= 0f) return phase;
        return WeatherClock.MorningPhase + Mathf.Floor((phase - WeatherClock.MorningPhase) / step + 1e-4f) * step;
    }

    private static Vector3 SunDirection(float elevation, float azimuth)
    {
        float e = elevation * Mathf.Deg2Rad, a = azimuth * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(a) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(a) * Mathf.Cos(e));
    }

    private static Color Hex(string hex) { ColorUtility.TryParseHtmlString("#" + hex, out var c); return c; }

    private void OnDisable()
    {
        ResetPresentation();
        UnbindIpc(); ipc = null;
        if (state != null) state.OnStateChanged -= StateChanged;
        state = null;
        CancelQuery();
        if (original != null) original.Restore(sun, sunData);
        NightLights.SetLevel(0f);
        if (reflection != null) reflection.enabled = false;
        ReleaseWindowProbe();
        if (precipitation != null) precipitation.enabled = false;
    }

    private void OnEnable()
    {
        if (sky == null) return;
        RenderSettings.skybox = sky;
        RenderSettings.sun = sun;
        RenderSettings.ambientMode = AmbientMode.Custom;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        sun.useColorTemperature = false;
        sunData.lightCookieSize = new Vector2(2600, 2600);
        sun.cookie = cookie;
        reflection.enabled = true;
        if (precipitation != null) precipitation.enabled = true;
        ApplyEnvironment();
        RefreshSky(true);
    }

    private void OnDestroy()
    {
        IpcStateCoordinator.OnStateApplied -= StateApplied;
        if (Instance == this) Instance = null;
        if (sky != null) Destroy(sky);
        if (cookie != null) Destroy(cookie);
        if (reflection != null) Destroy(reflection.gameObject);
        if (precipitation != null) Destroy(precipitation);
    }

    private sealed class EnvironmentSnapshot
    {
        private readonly Material skybox = RenderSettings.skybox;
        private readonly Light originalSun = RenderSettings.sun;
        private readonly AmbientMode ambientMode = RenderSettings.ambientMode;
        private readonly SphericalHarmonicsL2 ambientProbe = RenderSettings.ambientProbe;
        private readonly Color ambientSky = RenderSettings.ambientSkyColor, equator = RenderSettings.ambientEquatorColor,
            ground = RenderSettings.ambientGroundColor, fogColor = RenderSettings.fogColor;
        private readonly bool fog = RenderSettings.fog;
        private readonly FogMode fogMode = RenderSettings.fogMode;
        private readonly float fogStart = RenderSettings.fogStartDistance, fogEnd = RenderSettings.fogEndDistance;
        private readonly float sunScatter = Shader.GetGlobalFloat(SunScatterId);
        private readonly float roadRain = Shader.GetGlobalFloat(RoadRainId);
        private readonly float originalSnowCover = Shader.GetGlobalFloat(SnowCoverId);
        private readonly Quaternion rotation;
        private readonly Color color;
        private readonly float intensity, strength;
        private readonly bool temperature;
        private readonly LightShadows shadows;
        private readonly Texture cookie;
        private readonly Vector2 cookieSize;
        public EnvironmentSnapshot(Light light, UniversalAdditionalLightData data)
        {
            rotation = light.transform.rotation; color = light.color; intensity = light.intensity;
            strength = light.shadowStrength; shadows = light.shadows; cookie = light.cookie;
            temperature = light.useColorTemperature; cookieSize = data.lightCookieSize;
        }
        public void Restore(Light light, UniversalAdditionalLightData data)
        {
            RenderSettings.skybox = skybox; RenderSettings.sun = originalSun; RenderSettings.ambientMode = ambientMode;
            RenderSettings.ambientSkyColor = ambientSky; RenderSettings.ambientEquatorColor = equator; RenderSettings.ambientGroundColor = ground;
            RenderSettings.ambientProbe = ambientProbe;
            RenderSettings.fog = fog; RenderSettings.fogMode = fogMode; RenderSettings.fogColor = fogColor;
            RenderSettings.fogStartDistance = fogStart; RenderSettings.fogEndDistance = fogEnd;
            Shader.SetGlobalFloat(SunScatterId, sunScatter);
            Shader.SetGlobalFloat(RoadRainId, roadRain);
            Shader.SetGlobalFloat(SnowCoverId, originalSnowCover);
            if (light == null) return;
            light.transform.rotation = rotation; light.color = color; light.intensity = intensity;
            light.shadowStrength = strength; light.shadows = shadows; light.cookie = cookie;
            light.useColorTemperature = temperature;
            if (data != null) data.lightCookieSize = cookieSize;
        }
    }
}
