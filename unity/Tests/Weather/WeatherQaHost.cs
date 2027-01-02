using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.Universal;

// A communication substitute used only in the isolated verification Unity project. It is not included in the main project.
public class IpcClient : MonoBehaviour
{
    public static IpcClient Instance { get; private set; }
    public event Action OnSessionReload, OnSessionForceReload, OnWorldTurnPassed, OnSessionReset, OnGameEnd, OnGameStart;
    public event Action OnWeatherQuery;
    public event Action<string> OnWeatherSet;
    public event Action<bool, int?> OnNightViewSet;
    public event Action<float> OnClockExtend;
    public void ExtendClock(float seconds) => OnClockExtend?.Invoke(seconds);
    public bool Night;
    public int NightBrightness;
    public void SetNight(bool value, int? brightness = null) => OnNightViewSet?.Invoke(value, brightness);
    public event Action<string> OnEpochPrepare;
    public event Action<string> OnEpochCompleted;
    public event Action<bool> OnEpochExecuting;
    public bool EpochExecuting;
    public void Prepare(string id) { EpochExecuting = true; OnEpochPrepare?.Invoke(id); }
    public event Action<float, bool, WeatherClock.TurnSky, bool> OnClockSet;
    public int ClockStates, Dues;
    public float ClockRemaining;
    public bool ClockRunning, ClockEditing;
    public void SetClock(float cycleSeconds, bool stopped, WeatherClock.TurnSky sky = WeatherClock.TurnSky.Evening, bool editing = false) => OnClockSet?.Invoke(cycleSeconds, stopped, sky, editing);
    public void EmitClockState(float remainingSeconds, bool running, bool worldPaused, bool editing) { ClockStates++; ClockRemaining = remainingSeconds; ClockRunning = running; ClockEditing = editing; }
    public void EmitEpochDue() => Dues++;
    public void Complete(string id) => OnEpochCompleted?.Invoke(id);
    public void FinishEpoch() => OnEpochExecuting?.Invoke(false);
    public int Publishes;
    public string WeatherId;
    public int Rain, Snow;
    public bool Locked;
    public object[] Presets;
    public event Action<float> OnAmbienceVolume;
    public void Volume(float value) => OnAmbienceVolume?.Invoke(value);
    public void EmitWeatherState(string id, bool locked, int rain, int snow, object[] presets, bool night, int nightBrightness)
    { Night = night; NightBrightness = nightBrightness; Publishes++; WeatherId = id; Locked = locked; Rain = rain; Snow = snow; Presets = presets; }
    public void QueryWeather() => OnWeatherQuery?.Invoke();
    public void SetWeather(string id) => OnWeatherSet?.Invoke(id);
    private void Awake() => Instance = this;
    public void Reload() => OnSessionReload?.Invoke();
    public void ResetSession() => OnSessionReset?.Invoke();
    public void Begin() => OnGameStart?.Invoke();
    public void End() => OnGameEnd?.Invoke();
    public void Force() => OnSessionForceReload?.Invoke();
}
public static class IpcStateCoordinator
{
    public static event Action<string> OnStateApplied;
    public static bool PlacingNew { get; private set; }
    public static void Apply(string state, bool placingNew = false) { PlacingNew = placingNew; OnStateApplied?.Invoke(state); }
}
public class GameStateManager : MonoBehaviour
{
    public enum GameState { Init, Menu, Game }
    public static GameStateManager Instance { get; private set; }
    public event Action<GameState> OnStateChanged;
    private void Awake() => Instance = this;
    public bool IsWorldVisible { get; set; } = true;
    public bool IsGameStarted() => true;
    public void Notify(GameState state) => OnStateChanged?.Invoke(state);
}
public static class ApiClient
{
    public static int Epoch, Reads, Date = 82530;
    public static bool Fail;
    public static WeatherClimateSettings Climate = Profile();
    public static WeatherClimateSettings Profile()
    {
        var months = new WeatherClimateMonth[12];
        for (int month = 0; month < 12; month++)
        {
            var weather = new System.Collections.Generic.Dictionary<string, int>();
            foreach (var preset in WeatherPreset.All) weather[preset.Id] = 0;
            weather[month == 0 ? "drizzle" : "clear"] = 50;
            weather["blizzard"] = 50;
            months[month] = new WeatherClimateMonth { weather = weather, temperature = month, precipitation = month * 10, sunlight = 50 };
        }
        return new WeatherClimateSettings { name = "検証用の気候", months = months };
    }
    public static IEnumerator Get<T>(string path, Action<T> success, Action<string> error)
    {
        Reads++;
        yield return null;
        if (Fail) { error("offline"); yield break; }
        success(Newtonsoft.Json.JsonConvert.DeserializeObject<T>(
            Newtonsoft.Json.JsonConvert.SerializeObject(new { city = new { epoch = Epoch, climate = Climate, current_date = Date } })));
    }
}
public static class Utils
{
    public static float GroundHeight;
    public static float GetGroundHeight(Vector3 position) => GroundHeight;
}
public static class InteriorMode
{
    public static bool IsActive, IsIsolatedStage, SuppressesWorldAudio;
    public static bool TryGetWindowOutward(out Vector3 origin, out Vector3 outward)
    { origin = outward = default; return false; }
}
public static class VehicleRide
{
    public static bool TryGetWindowOutward(out Vector3 origin, out Vector3 outward)
    { origin = outward = default; return false; }
}
public static class LodCamera
{
    public static bool Street;
}
public static class NightLights
{
    public static float Level = -1f;
    public static void SetLevel(float value)
    {
        Level = value;
        Shader.SetGlobalFloat("_NightLightLevel", value);
    }
}
public static class GraphicsConfig
{
    public static bool SunShadows = true, SoftShadows = true, DetailModels = true;
    public static (int resolution, float interval, bool spreadFaces) WindowReflections = (256, 1.5f, true);
}
public sealed class WeatherQaHost : MonoBehaviour
{
    private int checks;
    private string root;
    public void Run() { root = Path.GetDirectoryName(Application.dataPath); StartCoroutine(Guard(Suite())); }
    private void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    // Drive nested waits (IEnumerator) ourselves and write exceptions at any level as FAIL (when left to Unity, the parent remains stalled).
    private IEnumerator Guard(IEnumerator suite)
    {
        var stack = new System.Collections.Generic.Stack<IEnumerator>();
        stack.Push(suite);
        while (stack.Count > 0)
        {
            object value;
            try
            {
                if (!stack.Peek().MoveNext()) { stack.Pop(); continue; }
                value = stack.Peek().Current;
            }
            catch (Exception e)
            {
                File.WriteAllText(root + "/result.txt", "FAIL " + e);
                Debug.LogException(e); UnityEditor.EditorApplication.Exit(1); yield break;
            }
            if (value is IEnumerator nested) { stack.Push(nested); continue; }
            yield return value;
        }
        File.WriteAllText(root + "/result.txt", $"PASS {checks} checks; {WeatherPreset.All.Count} weather captures");
        UnityEditor.EditorApplication.Exit(0);
    }
    private static int Index(string id) => WeatherPreset.IndexOf(id);
    private static int Day(int month, int day) => 82440 + (month - 1) * 30 + (day - 1);
    private IEnumerator Frames(int count) { for (int i = 0; i < count; i++) yield return null; }
    private IEnumerator Until(Func<bool> condition, float seconds, string message)
    {
        float limit = Time.realtimeSinceStartup + seconds;
        while (!condition())
        {
            if (Time.realtimeSinceStartup > limit) throw new Exception("timeout: " + message);
            yield return null;
        }
    }
    private IEnumerator Suite()
    {
        // Monthly data and climate selection with adjacent routes disconnected at 0%.
        int presetCount = WeatherPreset.All.Count;
        var profile = ApiClient.Profile();
        Check(WeatherClimate.MonthOf(359) == 11 && WeatherClimate.MonthOf(360) == 0, "month wraps at the game year");
        var springWeights = WeatherClimate.Weights(profile, Day(4, 1));
        var desertSummer = WeatherClimate.Weights(profile, Day(7, 15));
        Check(springWeights[Index("clear")] == 50 && springWeights[Index("blizzard")] == 50, "Core weather identifiers map to render presets");
        Check(WeatherClimate.Weights(profile, Day(1, 1))[Index("drizzle")] == 50, "each month has its own probabilities");
        Check(WeatherClimate.SeasonOf(Day(4, 1)) == WeatherClimate.Spring && WeatherClimate.SeasonOf(Day(3, 1)) == WeatherClimate.Spring, "march to may is spring");
        Check(WeatherClimate.SeasonOf(Day(7, 15)) == WeatherClimate.Summer && WeatherClimate.SeasonOf(Day(10, 1)) == WeatherClimate.Autumn, "summer and autumn");
        Check(WeatherClimate.SeasonOf(Day(12, 30)) == WeatherClimate.Winter && WeatherClimate.SeasonOf(Day(2, 30)) == WeatherClimate.Winter, "december to february is winter");
        var random = new System.Random(412);
        double[] time = new double[presetCount];
        double total = 0;
        int current = WeatherChain.Sample(random, springWeights);
        for (int step = 0; step < 400000; step++)
        {
            Check(springWeights[current] > 0, "chain never enters zero probability weather");
            double dwell = WeatherChain.Dwell(random, current);
            time[current] += dwell; total += dwell;
            current = WeatherChain.Step(random, current, springWeights);
        }
        for (int i = 0; i < presetCount; i++)
            Check(Math.Abs(time[i] / total - springWeights[i] / 100.0) < 0.02, "disconnected weather still follows the monthly proportions");
        Check(desertSummer[WeatherChain.Step(random, Index("rain"), desertSummer)] > 0, "zero probability weather leaves at once");

        // Time
        var clock = new WeatherClock();
        Check(clock.Current == WeatherClock.Stage.Day && Mathf.Approximately(clock.Phase, WeatherClock.MorningPhase), "clock starts in the morning");
        Check(clock.Elevation > 3f && clock.Elevation < 10f, "a cycle starts with a low morning sun that still lights the city");
        clock.Advance(100f, false);
        Check(clock.Stopped && !clock.Running && Mathf.Approximately(clock.Phase, WeatherClock.MorningPhase), "time stays stopped until the UI starts it");
        Check(Mathf.Approximately(WeatherClock.ElevationAt(0.5f), WeatherClock.MaxElevation) && WeatherClock.ElevationAt(0f) == 0f, "noon is highest, sunrise on the horizon");
        clock.Stopped = false;
        Check(Mathf.Abs(clock.RemainingSeconds - clock.CycleSeconds) < 0.01f, "a cycle counts down its full length from the morning");
        clock.Advance(clock.CycleSeconds * 0.5f, false);
        Check(Mathf.Abs(clock.RemainingSeconds - clock.CycleSeconds * 0.5f) < 0.01f && clock.Elevation > 0f && clock.Darkness == 0f,
            "remaining seconds follow the countdown under the daytime sun");
        float phaseBefore = clock.Phase;
        clock.Paused = true; clock.Advance(100f, false);
        Check(clock.Phase == phaseBefore && !clock.Running, "paused clock holds the time");
        clock.Paused = false;
        clock.Stopped = true; clock.Advance(100f, false);
        Check(clock.Phase == phaseBefore && !clock.Running, "stopped time holds the sun");
        clock.Stopped = false;
        float remainingBefore = clock.RemainingSeconds;
        clock.CycleSeconds *= 2f;
        clock.Advance(0f, false);
        Check(clock.Phase == phaseBefore && Mathf.Abs(clock.RemainingSeconds - remainingBefore * 2f) < 0.01f, "changing the cycle keeps the sun and rescales the countdown");
        clock.Paused = true;
        float hoursBefore = clock.Hours;
        clock.Step(-3f); Check(Mathf.Abs(clock.Hours - (hoursBefore - 3f)) < 0.01f, "stepping moves by hours");
        clock.Paused = false;
        var evening = new WeatherClock { Sky = WeatherClock.TurnSky.Evening, Stopped = false };
        evening.Advance(evening.CycleSeconds + 1f, false);
        Check(evening.CycleEnded && Mathf.Approximately(evening.Phase, WeatherClock.EveningPhase) && evening.Elevation > 3f && evening.Darkness == 0f,
            "an evening sky ends the cycle under a low sun without darkening");
        evening.Advance(0f, true);
        evening.Advance(100f, true);
        Check(Mathf.Approximately(evening.Phase, WeatherClock.EveningPhase) && evening.Darkness == 0f && !evening.CycleEnded, "an evening sky holds the evening while the epoch runs");
        evening.CompleteEpoch();
        evening.Advance(0f, true);
        evening.RequestDawn();
        Check(evening.Current == WeatherClock.Stage.Waiting && evening.Advance(0f, false) && Mathf.Approximately(evening.Phase, WeatherClock.EveningPhase),
            "the weather boundary of an evening sky comes in the evening");
        evening.Advance(WeatherClock.SunriseSeconds * 0.5f, false);
        Check(evening.Darkness == 0f && evening.Elevation > WeatherClock.ElevationAt(WeatherClock.MorningPhase), "an evening sky returns to the morning without a night");
        evening.Advance(WeatherClock.SunriseSeconds, false);
        Check(evening.Current == WeatherClock.Stage.Day && Mathf.Approximately(evening.Phase, WeatherClock.MorningPhase), "the next day begins in the morning");
        var early = new WeatherClock { Stopped = false };
        early.Advance(early.CycleSeconds * 0.25f, false);
        early.Advance(WeatherClock.SunsetSeconds, true);
        Check(Mathf.Approximately(early.Phase, WeatherClock.EveningPhase) && early.Darkness == 0f, "an epoch started in the day moves an evening sky to the evening");
        var night = new WeatherClock { Sky = WeatherClock.TurnSky.Night, Stopped = false };
        night.Advance(night.CycleSeconds * (WeatherClock.NightFraction - 0.1f), false);
        Check(night.Elevation > 3f && night.Darkness == 0f, "the sun is still up shortly before night");
        night.Advance(night.CycleSeconds * 0.1f + 0.01f, false);
        Check(Mathf.Approximately(night.Phase, WeatherClock.NightPhase) && night.Darkness == 1f && night.Running && night.RemainingSeconds > 0f,
            "night falls before the cycle ends and the countdown goes on");
        night.Advance(night.CycleSeconds, false);
        Check(night.CycleEnded && night.Darkness == 1f && !night.Running && night.RemainingSeconds == 0f, "a cycle ends at night");
        night.Advance(100f, false);
        Check(night.CycleEnded && night.Darkness == 1f, "the night holds until the next epoch");
        night.Extend(60f);
        night.Advance(0f, false);
        Check(night.Running && Mathf.Abs(night.RemainingSeconds - 60f) < 0.01f && night.Darkness == 1f && night.Gliding, "an extension after the cycle's end restarts the countdown and the sun begins to return");
        night.Advance(WeatherClock.SunriseSeconds, false);
        Check(!night.Gliding && night.Darkness == 0f && Mathf.Abs(night.Phase - WeatherClock.NoonPhase) < 0.02f, "the extended day is back at noon");
        night.Advance(30f, false);
        Check(night.Darkness == 0f, "most of the extended time is in daylight");
        night.Advance(100f, false);
        Check(night.CycleEnded && night.Darkness == 1f, "the extended day ends at night again");
        night.Advance(0f, true);
        night.Advance(100f, true);
        Check(night.Current == WeatherClock.Stage.Dusk && night.Darkness == 1f && !night.CycleEnded,
            "an epoch started at night stays at night without becoming due again");
        night.CompleteEpoch();
        night.Advance(0f, true);
        Check(night.Current == WeatherClock.Stage.Waiting && night.Darkness == 1f, "an epoch started at night waits at night as soon as it completes");
        var rush = new WeatherClock { Sky = WeatherClock.TurnSky.Night, Stopped = false };
        rush.Advance(rush.CycleSeconds * 0.25f, false);
        rush.Advance(0f, true);
        Check(rush.Current == WeatherClock.Stage.Dusk && !rush.Running && rush.RemainingSeconds == 0f && rush.Elevation > 3f,
            "an epoch started in the day stops the countdown and begins the sunset");
        rush.Advance(WeatherClock.SunsetSeconds, true);
        Check(Mathf.Approximately(rush.Phase, WeatherClock.NightPhase) && rush.Darkness == 1f, "the sun sets for the epoch");
        rush.Advance(100f, true);
        Check(rush.Current == WeatherClock.Stage.Dusk && rush.Darkness == 1f, "the night holds while the epoch runs");
        var aborted = new WeatherClock { Stopped = false };
        aborted.Advance(aborted.CycleSeconds * 0.25f, false);
        float phaseBeforeAbort = aborted.Phase;
        aborted.Advance(WeatherClock.SunsetSeconds, true);
        aborted.Advance(0f, false);
        Check(Mathf.Approximately(aborted.Phase, phaseBeforeAbort) && aborted.Darkness == 0f && aborted.Running && aborted.RemainingSeconds > 0f,
            "a run that fails before completing returns to the countdown where it was");
        clock.Sky = WeatherClock.TurnSky.Night;
        clock.StartMorning();
        Check(clock.Current == WeatherClock.Stage.Day && Mathf.Approximately(clock.Phase, WeatherClock.MorningPhase) && clock.Darkness == 0f, "session start resets to the morning");

        // 停止中でも演出は進み、天気を切り替える境界は夜のまま一度だけ通知する。
        clock.Paused = true;
        clock.CompleteEpoch();
        Check(!clock.Advance(WeatherClock.SunsetSeconds / 2f, true) && clock.Current == WeatherClock.Stage.Dusk, "a completed epoch waits for the sunset, even while paused");
        clock.Advance(WeatherClock.SunsetSeconds / 2f, true);
        Check(clock.Current == WeatherClock.Stage.Waiting && clock.Elevation < 0f && clock.Darkness == 1f, "sunset ends at night");
        clock.Advance(100f, true);
        Check(clock.Current == WeatherClock.Stage.Waiting && clock.Darkness == 1f, "night holds until the presentation ends");
        clock.RequestDawn();
        clock.CompleteEpoch();
        Check(!clock.Advance(0f, true) && clock.Current == WeatherClock.Stage.Waiting, "new completed run cancels the previous pending dawn");
        clock.RequestDawn();
        Check(clock.Advance(0f, true) && clock.Phase < 0f && clock.Darkness == 1f, "weather boundary is still night and below the horizon");
        float earlyDawn = WeatherClock.SunriseSeconds / 3f;
        Check(!clock.Advance(earlyDawn, true), "dawn boundary is emitted only once");
        Check(clock.Phase > -WeatherClock.BelowHorizon && clock.Darkness > 0f && clock.Darkness < 1f, "the sun rises and the sky brightens");
        clock.Advance(WeatherClock.SunriseSeconds - earlyDawn, false);
        Check(clock.Current == WeatherClock.Stage.Day && clock.Darkness == 0f, "paused presentation reaches morning");
        float heldMorning = clock.Phase;
        clock.Advance(100f, false);
        Check(clock.Phase == heldMorning && clock.Paused, "normal clock remains paused after presentation");
        clock.Paused = false;
        clock.CompleteEpoch();
        clock.Advance(WeatherClock.SunsetSeconds, true);
        clock.RequestDawn();
        clock.Advance(0f, false);
        Check(clock.Current == WeatherClock.Stage.Dawn && clock.Phase < 0f, "dawn starts with the sun east below the horizon");
        clock.CompleteEpoch();
        clock.Advance(WeatherClock.SunsetSeconds / 2f, true);
        Check(clock.Elevation < 0f, "sunset during dawn does not cross daylight again");
        clock.StartMorning();
        clock.CompleteEpoch();
        clock.RequestDawn();
        Check(!clock.Advance(WeatherClock.SunsetSeconds / 2f, true) && clock.Current == WeatherClock.Stage.Dusk, "early close waits for the sunset");
        clock.Advance(WeatherClock.SunsetSeconds / 2f, true);
        Check(clock.Advance(0f, false), "early close starts dawn after the sunset");
        clock.StartMorning();
        Check(!clock.IsPresenting, "session reset clears the pending dawn");
        var extended = new WeatherClock { Sky = WeatherClock.TurnSky.Night, Stopped = false };
        extended.Advance(extended.CycleSeconds * 0.1f, false);
        float morningPhase = extended.Phase, morningRemaining = extended.RemainingSeconds;
        extended.Extend(60f);
        extended.Advance(0f, false);
        Check(extended.Phase == morningPhase && !extended.Gliding && Mathf.Abs(extended.RemainingSeconds - morningRemaining - 60f) < 0.01f, "an extension before noon only slows the countdown");
        extended.Stopped = true;
        extended.Advance(100f, false);
        Check(extended.Phase == morningPhase, "stopped time holds the extended day");
        extended.Stopped = false;
        extended.Advance(extended.RemainingSeconds * 0.9f, false);
        extended.Stopped = true;
        float lateRemaining = extended.RemainingSeconds;
        Check(extended.Darkness == 1f, "the last part of an extended day is still night");
        extended.Extend(60f);
        extended.Advance(WeatherClock.SunriseSeconds, false);
        Check(Mathf.Approximately(extended.Phase, WeatherClock.NoonPhase) && extended.Darkness == 0f && Mathf.Abs(extended.RemainingSeconds - lateRemaining - 60f) < 0.01f,
            "an extension brightens the city even while time is stopped");
        extended.Sky = WeatherClock.TurnSky.Evening;
        Check(extended.Gliding && Mathf.Abs(extended.RemainingSeconds - lateRemaining - 60f) < 0.01f, "changing the sky keeps the remaining time");
        extended.Stopped = false;
        extended.Advance(0f, true);
        extended.Extend(60f);
        Check(extended.RemainingSeconds == 0f, "a running epoch cannot be extended");
        extended.CompleteEpoch();
        extended.Advance(WeatherClock.SunsetSeconds, true);
        extended.RequestDawn();
        extended.Advance(0f, false);
        extended.Advance(WeatherClock.SunriseSeconds, false);
        Check(Mathf.Abs(extended.RemainingSeconds - extended.CycleSeconds) < 0.01f, "the next day runs at the usual speed");
        var noon = new WeatherClock { Sky = WeatherClock.TurnSky.Noon, Stopped = false };
        noon.Advance(noon.CycleSeconds * 0.9f, false);
        Check(noon.Running && noon.Phase == WeatherClock.NoonPhase && Mathf.Abs(noon.RemainingSeconds - noon.CycleSeconds * 0.1f) < 0.01f, "a noon sky rests the sun at noon while the countdown goes on");
        noon.Advance(0f, true);
        noon.Advance(100f, true);
        Check(noon.Current == WeatherClock.Stage.Dusk && noon.Phase == WeatherClock.NoonPhase && noon.Darkness == 0f && !noon.CycleEnded,
            "a noon sky stays at noon while the epoch runs without becoming due");
        noon.CompleteEpoch();
        noon.Advance(100f, true);
        Check(noon.Current == WeatherClock.Stage.Waiting && noon.Phase == WeatherClock.NoonPhase && noon.Darkness == 0f, "a completed epoch waits at noon");
        noon.RequestDawn();
        Check(noon.Advance(0f, false) && noon.Phase == WeatherClock.NoonPhase, "the weather boundary comes at noon");
        noon.Advance(WeatherClock.SunriseSeconds * 0.5f, false);
        Check(noon.Phase == WeatherClock.NoonPhase && noon.Darkness == 0f, "a noon sky stays at noon into the next day");
        noon.Advance(WeatherClock.SunriseSeconds, false);
        Check(noon.Current == WeatherClock.Stage.Day && Mathf.Abs(noon.RemainingSeconds - noon.CycleSeconds) < 0.01f, "the next day begins at noon with the full countdown");
        noon.Sky = WeatherClock.TurnSky.Night;
        noon.Advance(WeatherClock.SunriseSeconds, false);
        noon.Advance(0f, true);
        noon.Advance(WeatherClock.SunsetSeconds, true);
        noon.CompleteEpoch();
        noon.Advance(0f, true);
        noon.Sky = WeatherClock.TurnSky.Noon;
        noon.Advance(WeatherClock.SunsetSeconds * 0.5f, true);
        Check(noon.Darkness > 0f && noon.Darkness < 1f, "a sky changed during an epoch moves the sun gradually");
        noon.Advance(WeatherClock.SunsetSeconds * 0.5f, true);
        Check(noon.Current == WeatherClock.Stage.Waiting && Mathf.Approximately(noon.Phase, WeatherClock.NoonPhase) && noon.Darkness == 0f, "the changed sky waits for the presentation's end");
        noon.RequestDawn();
        Check(noon.Advance(0f, false), "a sky changed after completion still reaches the next day");

        // WeatherController and IPC
        var ipc = new GameObject("IPC").AddComponent<IpcClient>();
        new GameObject("State").AddComponent<GameStateManager>();
        var sun = new GameObject("Sun").AddComponent<Light>(); sun.type = LightType.Directional;
        sun.intensity = 1.1f;
        var originalSky = RenderSettings.skybox;
        float originalRain = Shader.GetGlobalFloat("_RoadRain");
        float originalSnow = Shader.GetGlobalFloat("_CitySnowCover");
        float lightSnow = WeatherController.NextSnowCover(0, 1, 0, 1, 120);
        float snow = WeatherController.NextSnowCover(0, 2, 0, 1, 120);
        float blizzard = WeatherController.NextSnowCover(0, 3, 0, 1, 120);
        Check(0 < lightSnow && lightSnow < snow && snow < blizzard && blizzard == 1, "降雪の強さに応じて積雪の上限が変わる");
        Check(WeatherController.NextSnowCover(blizzard, 1, 0, 1, 30) == blizzard, "小雪に弱まっても積雪は残る");
        float afterRain = WeatherController.NextSnowCover(snow, 0, 2, 1, 15);
        float afterSun = WeatherController.NextSnowCover(snow, 0, 0, 0, 15);
        Check(0 < afterRain && afterRain < afterSun && afterSun < snow, "晴天と雨で徐々に溶け、雨の方が速い");
        Check(WeatherController.NextSnowCover(afterSun, 0, 0, 1, 300) == 0, "雪がやめば最後は溶けきる");
        var controller = new GameObject("Weather").AddComponent<WeatherController>();
        controller.TransitionSeconds = 0.3f;
        yield return Frames(4);
        Check(ipc.Publishes > 0 && ipc.Presets.Length == presetCount, "complete authoritative options");
        ApiClient.Epoch = 5; ApiClient.Climate = profile; ApiClient.Date = Day(7, 15);
        ipc.Begin();
        yield return Until(() => controller.Climate == profile.name && controller.Season == WeatherClimate.Summer, 5f, "session start reads the climate and date");
        Check(controller.Season == WeatherClimate.Summer, "season from the city date");
        Check(desertSummer[controller.CurrentIndex] > 0, "session starts with weather possible in the climate");
        Check(controller.Clock.Current == WeatherClock.Stage.Day && controller.Clock.Phase < WeatherClock.MorningPhase + 0.01f, "session starts in the morning");

        ipc.SetClock(120f, false);
        yield return null;
        Check(controller.Clock.CycleSeconds == 120f && !controller.Clock.Stopped && ipc.ClockRunning, "clock settings from the UI apply and the countdown is acknowledged");
        int clockStates = ipc.ClockStates;
        yield return Frames(4);
        Check(ipc.ClockStates == clockStates, "a steady countdown sends nothing");
        IpcStateCoordinator.Apply("STATE_EDIT_PATH");
        controller.Clock.Step(24f);
        yield return Frames(2);
        Check(ipc.Dues == 0 && !ipc.ClockRunning && ipc.ClockRemaining == 0f, "the cycle's end waits while editing");
        ipc.ExtendClock(60f);
        yield return Frames(2);
        Check(ipc.Dues == 0 && ipc.ClockRunning && ipc.ClockRemaining > 59f, "an extension while editing restarts the countdown");
        yield return Until(() => !controller.Clock.Gliding, 5f, "the extended day returns to noon");
        controller.Clock.Step(24f);
        yield return Frames(2);
        IpcStateCoordinator.Apply("STATE_NORMAL");
        yield return Frames(2);
        Check(ipc.Dues == 1, "ending the edit makes the epoch due");
        IpcStateCoordinator.Apply("STATE_EDIT_PATH");
        yield return Frames(2);
        Check(ipc.ClockEditing, "an edit in progress is reported to the UI");
        IpcStateCoordinator.Apply("STATE_EDIT_CONNECTOR");
        yield return Frames(2);
        Check(!ipc.ClockEditing, "showing a facility's terminals is not an edit that blocks the start");
        IpcStateCoordinator.Apply("STATE_EDIT_PATH", placingNew: true);
        yield return Frames(2);
        Check(!ipc.ClockEditing && ipc.Dues == 2, "placing a new road does not hold the epoch back");
        IpcStateCoordinator.Apply("STATE_NORMAL");
        yield return Frames(2);
        Check(ipc.Dues == 2, "a due epoch is not reported again when the placement ends");
        yield return Frames(4);
        Check(ipc.Dues == 2, "a due epoch is reported once");
        ipc.SetClock(120f, true);
        yield return null;
        ipc.SetClock(120f, false);
        yield return Frames(2);
        Check(ipc.Dues == 3, "resuming at the cycle's end reports the epoch again");
        ipc.SetClock(120f, false, editing: true);
        yield return Frames(2);
        Check(ipc.Dues == 3 && ipc.ClockEditing, "an edit in a UI window holds the epoch back and is reported");
        ipc.SetClock(120f, false);
        yield return Frames(2);
        Check(ipc.Dues == 4 && !ipc.ClockEditing, "ending the window's edit makes the epoch due");
        controller.Clock.StartMorning();
        ipc.Prepare("early");
        yield return Frames(2);
        Check(ipc.Dues == 4 && !ipc.ClockRunning && controller.Clock.Current == WeatherClock.Stage.Dusk, "an epoch started early sets the sun without becoming due");
        ipc.EpochExecuting = false;
        controller.Clock.StartMorning();
        yield return Frames(2);
        Check(ipc.ClockRunning && Mathf.Abs(ipc.ClockRemaining - 120f) < 0.5f, "a new cycle sends the full countdown");
        ipc.SetClock(120f, true, WeatherClock.TurnSky.Noon);
        yield return Until(() => controller.Clock.Phase == WeatherClock.NoonPhase, 5f, "a noon sky moves the sun to noon");
        Check(ipc.Dues == 4 && !ipc.ClockRunning, "stopped time under a noon sky does not become due");
        ipc.SetClock(WeatherClock.DefaultCycleSeconds, true);
        controller.Clock.StartMorning();
        int reads = ApiClient.Reads;
        ipc.Reload();
        yield return Frames(4);
        Check(ApiClient.Reads > reads && controller.Clock.Current == WeatherClock.Stage.Day, "editing reload reads the city without changing the time");
        int beforeEdit = controller.CurrentIndex;
        ApiClient.Climate.name = "月別設定を編集";
        ApiClient.Climate.months[6].weather["clear"] = 70;
        ApiClient.Climate.months[6].weather["blizzard"] = 30;
        ipc.Reload(); yield return Frames(4);
        Check(controller.Climate == ApiClient.Climate.name && controller.CurrentIndex == beforeEdit && controller.Clock.Current == WeatherClock.Stage.Day, "climate edits refresh probabilities without advancing weather or time");

        float phaseBeforeEpoch = controller.Clock.Phase;
        ApiClient.Epoch = 6; ApiClient.Date = Day(1, 10);
        ipc.Reload();
        yield return Until(() => controller.Season == WeatherClimate.Winter, 5f, "epoch reload reads the new date");
        Check(controller.CurrentIndex == beforeEdit && controller.Clock.Current == WeatherClock.Stage.Day && controller.Clock.Phase >= phaseBeforeEpoch, "advanced epoch keeps the weather and time running");

        controller.Clock.Paused = true;
        TrafficClock.SetPaused(true);
        float heldPhase = controller.Clock.Phase;
        reads = ApiClient.Reads;
        ipc.FinishEpoch();
        yield return Frames(4);
        Check(controller.Clock.Phase == heldPhase && ApiClient.Reads == reads, "failed computation without completion does not change time or refetch weather");
        ipc.Complete("completed");
        yield return Until(() => controller.Clock.Current == WeatherClock.Stage.Waiting, 6f, "a completed epoch waits while both clocks are paused");
        Check(controller.CurrentIndex == beforeEdit, "weather stays unchanged until the presentation ends");
        yield return Frames(4);
        Check(controller.Clock.Current == WeatherClock.Stage.Waiting, "the sky holds until the presentation ends");
        foreach (var preset in WeatherPreset.All) ApiClient.Climate.months[0].weather[preset.Id] = 0;
        ApiClient.Climate.months[0].weather["drizzle"] = 100;
        ipc.Reload();
        yield return Frames(4);
        Check(controller.CurrentIndex == beforeEdit, "new climate proportions do not change weather during the presentation");
        reads = ApiClient.Reads;
        float rainBeforeDawn = controller.RainAmount;
        ipc.FinishEpoch();
        yield return Until(() => controller.Clock.Current == WeatherClock.Stage.Dawn, 5f, "the presentation's end starts dawn");
        Check(ApiClient.Reads == reads, "dawn reuses climate already refreshed during the presentation");
        Check(controller.CurrentIndex == Index("drizzle") && controller.RainAmount == rainBeforeDawn, "new month weather is chosen at dawn without switching at once");
        yield return Until(() => controller.Clock.Current == WeatherClock.Stage.Day, 5f, "dawn completes while paused");
        Check(controller.Clock.Paused && TrafficClock.Paused, "dawn preserves pause settings");

        ipc.SetWeather("blizzard");
        ipc.Complete("locked");
        yield return Until(() => controller.Clock.Current == WeatherClock.Stage.Waiting, 6f, "locked weather presentation");
        ApiClient.Fail = true;
        ipc.FinishEpoch();
        yield return Until(() => controller.Clock.Current == WeatherClock.Stage.Day, 6f, "failed climate request still reaches morning");
        Check(controller.CurrentIndex == Index("blizzard") && controller.Locked, "manual weather lock survives sunrise");
        ApiClient.Fail = false;
        TrafficClock.SetPaused(false);
        controller.Clock.Paused = false;

        ipc.SetWeather("blizzard");
        Check(ipc.WeatherId == "blizzard" && ipc.Snow == 3 && ipc.Rain == 0 && ipc.Locked, "manual weather acknowledged with snow level");
        ApiClient.Epoch = 8; ipc.Reload();
        yield return Frames(4);
        Check(controller.CurrentIndex == Index("blizzard"), "photo lock survives epoch");
        ipc.SetWeather("not_a_weather");
        Check(ipc.WeatherId == "blizzard", "unknown weather rejected");
        ipc.SetWeather(null);
        Check(!controller.Locked && !ipc.Locked, "automatic selection releases lock");

        controller.TransitionSeconds = 2f;
        controller.SelectWeather(Index("clear"));
        controller.SelectWeather(Index("heavy_rain"), true, false);
        yield return null;
        Check(controller.RainAmount > 0f && controller.RainAmount < 3f, "weather changes gradually");
        Check(Mathf.Approximately(Shader.GetGlobalFloat("_RoadRain"), controller.RainAmount / 3f), "路面と雨粒の強さが同期する");
        yield return new WaitForSecondsRealtime(2.5f);
        Check(Mathf.Approximately(controller.RainAmount, 3f), "transition completes");
        Check(Shader.GetGlobalFloat("_RoadRain") == 1f, "大雨で路面の雨量が最大になる");
        controller.SetAerialLook(true);
        Check(Shader.GetGlobalFloat("_RoadRain") == 0f, "航空写真では路面が乾く");
        controller.SetAerialLook(false);
        Check(Shader.GetGlobalFloat("_RoadRain") == 1f, "撮影後に大雨へ戻る");
        GraphicsConfig.DetailModels = false;
        yield return null;
        Check(Shader.GetGlobalFloat("_RoadRain") == 0f && controller.RainAmount == 3f, "詳細モデルを切っても雨は降る");
        GraphicsConfig.DetailModels = true;
        controller.SelectWeather(Index("snow"));
        Check(Shader.GetGlobalFloat("_RoadRain") == 0f, "雪では水たまりができない");
        float initialCover = Shader.GetGlobalFloat("_CitySnowCover");
        yield return Frames(5);
        float settled = Shader.GetGlobalFloat("_CitySnowCover");
        Check(settled > initialCover && settled < snow, "天気を固定しても雪が徐々に積もる");
        TrafficClock.SetPaused(true);
        controller.SelectWeather(Index("clear"));
        yield return Frames(3);
        Check(Shader.GetGlobalFloat("_CitySnowCover") == settled, "晴れに切り替えても一時停止中は積雪を維持する");
        GraphicsConfig.DetailModels = false;
        yield return null;
        Check(Shader.GetGlobalFloat("_CitySnowCover") == 0, "詳細モデルを切ると積雪を表示しない");
        GraphicsConfig.DetailModels = true;
        yield return null;
        Check(Shader.GetGlobalFloat("_CitySnowCover") == settled, "詳細モデルを戻すと同じ積雪が見える");
        controller.SetAerialLook(true);
        Check(Shader.GetGlobalFloat("_CitySnowCover") == 0, "航空写真には積雪を映さない");
        controller.SetAerialLook(false);
        Check(Shader.GetGlobalFloat("_CitySnowCover") == settled, "撮影前の積雪を復元する");
        TrafficClock.SetPaused(false);
        yield return null;
        Check(Shader.GetGlobalFloat("_CitySnowCover") < settled, "再開後は晴天で雪が溶ける");

        ipc.ResetSession();
        ApiClient.Epoch = 30; ApiClient.Climate = ApiClient.Profile(); ApiClient.Date = Day(4, 1);
        ipc.Begin();
        yield return Until(() => controller.Climate == ApiClient.Climate.name, 5f, "next session reads its climate");
        Check(Shader.GetGlobalFloat("_CitySnowCover") == 0f, "次の都市に積雪を持ち越さない");
        controller.enabled = false;
        Check(Shader.GetGlobalFloat("_CitySnowCover") == originalSnow, "無効化時に積雪を復元する");
        Check(Shader.GetGlobalFloat("_RoadRain") == originalRain, "無効化時に路面の雨量を復元する");
        Check(RenderSettings.skybox == originalSky && Mathf.Approximately(sun.intensity,1.1f), "environment restored on disable");
        controller.enabled = true;
        Check(RenderSettings.skybox != originalSky, "environment restored on enable");

        // Sun light rotation stays fixed within each update interval to avoid shadow shimmering, then steps once the interval elapses.
        controller.Clock.StartMorning();
        controller.Clock.Stopped = false;
        controller.Clock.Paused = true;
        yield return null;
        Quaternion initialSunRotation = sun.transform.rotation;
        controller.Clock.Paused = false;
        controller.Clock.Advance(WeatherController.SunRotationIntervalSeconds * 0.5f, false);
        controller.Clock.Paused = true;
        yield return null;
        Check(sun.transform.rotation == initialSunRotation, "sun light rotation holds within the update interval");
        controller.Clock.Paused = false;
        controller.Clock.Advance(WeatherController.SunRotationIntervalSeconds, false);
        controller.Clock.Paused = true;
        yield return null;
        Check(sun.transform.rotation != initialSunRotation, "sun light rotation steps after the update interval");
        controller.Clock.Paused = false;

        var camera = new GameObject("Camera").AddComponent<Camera>(); camera.tag = "MainCamera";
        camera.transform.position = new Vector3(220,95,-230); camera.transform.LookAt(new Vector3(0,28,70));
        camera.clearFlags = CameraClearFlags.Skybox; camera.farClipPlane = 8000;
        camera.gameObject.AddComponent<AudioListener>();
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-weather-only") >= 0)
        {
            yield return CaptureWeather(controller, sun, camera, ipc);
            yield break;
        }
        var ambience = new GameObject("Camera ambience").AddComponent<CameraAmbience>();
        Utils.GroundHeight = 85;
        yield return null;
        ipc.Volume(0.5f);
        yield return new WaitForSecondsRealtime(1.6f);
        var sounds = ambience.GetComponentsInChildren<AudioSource>();
        Check(sounds.Length == 5, "five Unity ambience channels");
        foreach (var sound in sounds)
        {
            Check(sound.clip != null && sound.clip.loadType == AudioClipLoadType.Streaming, "streaming clip imports");
            Check(sound.loop && sound.spatialBlend == 0f, "ambient bed is looping 2D audio");
        }
        Check(Mathf.Approximately(sounds[0].volume, 0.1f) && Mathf.Approximately(sounds[4].volume, 0.35f), "ten metres mixes near over base");
        Utils.GroundHeight = -5;
        yield return new WaitForSecondsRealtime(1.6f);
        Check(sounds[4].volume == 0 && Mathf.Approximately(sounds[0].volume, 0.25f), "one hundred metres is base only");
        Check(CameraAmbience.Proximity(55) == 0.5f, "fifty-five metres is halfway");
        Check(CameraAmbience.TargetGain(1, 0, 1f) == 0.4f && CameraAmbience.TargetGain(2, 0, 1f) == 0, "rain channels exclusive at whole levels");
        Check(Mathf.Approximately(CameraAmbience.TargetGain(1, 0, 1.5f), 0.2f) && Mathf.Approximately(CameraAmbience.TargetGain(2, 0, 1.5f), 0.3f), "rain channels crossfade between levels");
        Check(CameraAmbience.TargetGain(1, 0, 0f) == 0 && CameraAmbience.TargetGain(3, 0, 0f) == 0, "snow and dry weather are silent");
        Check(CameraAmbience.Proximity(float.NaN) == 0, "invalid height uses base");
        ipc.Volume(0);
        foreach (var sound in sounds) Check(sound.volume == 0, "mute immediate");
        ambience.enabled = false;
        foreach (var sound in sounds) Check(!sound.isPlaying, "disable stops sound");

        var construction = new GameObject("Construction ambience").AddComponent<ConstructionAmbience>();
        camera.transform.position = new Vector3(0, 60, 0);
        var road = new[] { new Vector3(-400, 0, 30), new Vector3(400, 0, 30) };
        Check(ConstructionAmbience.NearestPoint(road, new Vector3(0, 60, 0)) == new Vector3(0, 0, 30), "nearest point on polyline");
        Check(ConstructionAmbience.NearestPoint(road, new Vector3(900, 0, 0)) == new Vector3(400, 0, 30), "nearest point clamps to segment end");
        ConstructionAmbience.Register(ConstructionAmbience.Kind.Path, 1, road);
        for (int i = 0; i < 10; i++) ConstructionAmbience.Register(ConstructionAmbience.Kind.Building, 100 + i, new[] { new Vector3(20 * i, 0, -20) });
        ConstructionAmbience.Register(ConstructionAmbience.Kind.Building, 999, new[] { new Vector3(3000, 0, 0) });
        Check(ConstructionAmbience.SiteCount == 12, "construction sites registered");
        yield return null; // Send the volume after subscribing to volume IPC in the first Update (the main project catches up by resending every two seconds)
        ipc.Volume(0.5f);
        yield return new WaitForSecondsRealtime(1f);
        var voices = new System.Collections.Generic.List<AudioSource>();
        foreach (var source in FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
            if (source.gameObject.name.StartsWith("Construction voice")) voices.Add(source);
        Check(voices.Count == ConstructionAmbience.MaxVoices, "eight construction voices");
        Check(construction.PlayingCount == ConstructionAmbience.MaxVoices, "eight nearest sites play");
        bool roadHeard = false;
        foreach (var voice in voices)
        {
            Check(voice.clip != null && voice.clip.loadType == AudioClipLoadType.CompressedInMemory, "construction clip imports in memory");
            Check(voice.loop && voice.spatialBlend == 1f && voice.dopplerLevel == 0f, "construction voice is looping 3D audio without doppler");
            Check(voice.transform.position.x < 1000f, "far site not selected");
            Check(Mathf.Approximately(voice.volume, 0.5f * ConstructionAmbience.Gain), "construction voice faded in to settings volume times base gain");
            if (voice.clip.name == "construction-path") { roadHeard = true; Check(voice.transform.position == new Vector3(0, 0, 30), "road voice sits at nearest point"); }
        }
        Check(roadHeard, "road site plays with path clip");
        ConstructionAmbience.Register(ConstructionAmbience.Kind.Path, 1, road);
        yield return null;
        foreach (var voice in voices) Check(voice.isPlaying && Mathf.Approximately(voice.volume, 0.5f * ConstructionAmbience.Gain), "re-registering a site keeps its voice playing");
        Check(ConstructionAmbience.SiteCount == 12, "re-registration does not duplicate sites");
        ipc.Volume(0);
        foreach (var voice in voices) Check(voice.volume == 0, "construction mute immediate");
        ipc.Volume(0.5f);
        ConstructionAmbience.Unregister(ConstructionAmbience.Kind.Path, 1);
        yield return new WaitForSecondsRealtime(1f);
        foreach (var voice in voices) Check(!(voice.isPlaying && voice.clip.name == "construction-path"), "unregistered site stops after fade");
        Check(construction.PlayingCount == ConstructionAmbience.MaxVoices, "next nearest site fills the freed voice");
        ConstructionAmbience.Clear(ConstructionAmbience.Kind.Building);
        yield return new WaitForSecondsRealtime(1f);
        Check(ConstructionAmbience.SiteCount == 0 && construction.PlayingCount == 0, "cleared sites stop");
        construction.enabled = false;

        var vehicles = new GameObject("Vehicle ambience").AddComponent<VehicleAmbience>();
        Check(Mathf.Approximately(VehicleAmbience.CarPitch(0), 0.9f) && Mathf.Approximately(VehicleAmbience.CarPitch(30), 1.4f), "car pitch follows speed");
        Check(VehicleAmbience.TrainGain(0) == 0 && Mathf.Approximately(VehicleAmbience.TrainGain(10), 0.75f), "rolling sound is silent when stopped");
        yield return null;
        ipc.Volume(0.5f);
        float reportUntil = Time.unscaledTime + 1f;
        while (Time.unscaledTime < reportUntil)
        {
            for (int i = 0; i < 9; i++) VehicleAmbience.Report(VehicleAmbience.Kind.Car, i, new Vector3(10 * i, 0, 0), 20f);
            VehicleAmbience.Report(VehicleAmbience.Kind.Bus, 1, new Vector3(0, 0, 10), 0f);
            VehicleAmbience.Report(VehicleAmbience.Kind.Train, 1, new Vector3(0, 0, 100), 0f);
            VehicleAmbience.Report(VehicleAmbience.Kind.Train, 2, new Vector3(0, 0, 900), 10f);
            yield return null;
        }
        Check(VehicleAmbience.EmitterCount == 12, "vehicle emitters registered");
        var carVoices = new System.Collections.Generic.List<AudioSource>();
        var trainVoices = new System.Collections.Generic.List<AudioSource>();
        foreach (var source in FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
        {
            if (source.gameObject.name.StartsWith("Vehicle voice car")) carVoices.Add(source);
            if (source.gameObject.name.StartsWith("Vehicle voice train")) trainVoices.Add(source);
        }
        Check(carVoices.Count == VehicleAmbience.CarVoices && trainVoices.Count == VehicleAmbience.TrainVoices, "vehicle voice pools");
        Check(vehicles.PlayingCount == VehicleAmbience.CarVoices + 1, "six nearest cars and the near train play");
        bool busHeard = false;
        foreach (var voice in carVoices)
        {
            Check(voice.isPlaying && voice.clip.name == "vehicle-car" && voice.clip.loadType == AudioClipLoadType.CompressedInMemory, "car clip imports in memory");
            Check(voice.loop && voice.spatialBlend == 1f && voice.dopplerLevel == 0f, "car voice is looping 3D audio without doppler");
            Check(voice.transform.position.x <= 50f, "farthest cars not selected");
            Check(Mathf.Approximately(voice.volume, 0.5f), "car voice faded in to settings volume");
            if (voice.transform.position == new Vector3(0, 0, 10)) { busHeard = true; Check(Mathf.Approximately(voice.pitch, 0.9f), "stopped bus idles at low pitch"); }
            else Check(Mathf.Approximately(voice.pitch, 1.4f), "moving car pitch");
        }
        Check(busHeard, "bus reports share the car clip");
        int trainsPlaying = 0;
        foreach (var voice in trainVoices)
        {
            if (!voice.isPlaying) continue;
            trainsPlaying++;
            Check(voice.clip.name == "vehicle-train" && voice.transform.position == new Vector3(0, 0, 100), "near train plays with train clip");
            Check(voice.volume == 0, "stopped train has no rolling sound");
        }
        Check(trainsPlaying == 1, "far train not selected");
        ipc.Volume(0);
        foreach (var voice in carVoices) Check(voice.volume == 0, "vehicle mute immediate");
        ipc.Volume(0.5f);
        yield return new WaitForSecondsRealtime(1.6f);
        Check(VehicleAmbience.EmitterCount == 0 && vehicles.PlayingCount == 0, "unreported vehicles drop after a second");
        VehicleAmbience.Report(VehicleAmbience.Kind.Train, 3, new Vector3(0, 0, 50), 10f);
        VehicleAmbience.Clear(VehicleAmbience.Kind.Train);
        Check(VehicleAmbience.EmitterCount == 0, "clear removes kind");
        vehicles.enabled = false;

        yield return CaptureWeather(controller, sun, camera, ipc);
    }

    private IEnumerator CaptureWeather(WeatherController controller, Light sun, Camera camera, IpcClient ipc)
    {
        int presetCount = WeatherPreset.All.Count;
        // Capture all weather at the same viewpoint at noon, and capture sunrise, evening, twilight, and the epoch's night in clear weather
        camera.transform.position = new Vector3(220,95,-230); camera.transform.LookAt(new Vector3(0,28,70));
        Utils.GroundHeight = 0;
        camera.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        camera.targetTexture = new RenderTexture(1280,720,24,RenderTextureFormat.ARGB32);
        MakeBox(new Vector3(0,-3,0), new Vector3(2400,6,2400), new Color(0.32f,0.38f,0.28f));
        MakeBox(new Vector3(0,0.03f,0), new Vector3(18,0.1f,650), new Color(0.2f,0.22f,0.23f));
        MakeBox(new Vector3(0,0.05f,0), new Vector3(650,0.1f,18), new Color(0.2f,0.22f,0.23f));
        // テスト用の箱にも本体の超遠景と同じ窓を付け、結合前に割り当てた棟別の画素を検証する。
        var runtime = System.Reflection.Assembly.Load(File.ReadAllBytes(Path.Combine(root, "../bin/Debug/Assembly-CSharp.dll")));
        var lights = runtime.GetType("BuildingWindowLights");
        var recordType = runtime.GetType("GeneratedModels.BuildingSummary");
        int id = 0;
        var rng = new System.Random(47);
        for (int z=-3; z<7; z++) for (int x=-5; x<5; x++)
        {
            if (x == 0 || z == 0) continue;
            float h = 10 + (float)rng.NextDouble()*60;
            var box = MakeBox(new Vector3(x*38,h/2,z*38), new Vector3(22,h,24), Color.Lerp(new Color(0.45f,0.48f,0.51f), new Color(0.88f,0.84f,0.75f),(float)rng.NextDouble()));
            box.GetComponent<Renderer>().sharedMaterial.shader = Shader.Find("Custom/DepthOffsetLit");
            var mesh = box.GetComponent<MeshFilter>().mesh;
            var points = new List<Vector3>();
            mesh.GetVertices(points);
            for (int i = 0; i < points.Count; i++) points[i] = box.transform.TransformPoint(points[i]);
            var panes = new List<Vector4>();
            int type = x < 0 ? Constants.BUILDING_APARTMENT : x <= 2 ? Constants.BUILDING_OFFICE : Constants.BUILDING_RETAIL;
            lights.GetMethod("AppendOverview").Invoke(null, new object[] { ++id, type, 0, Constants.STATUS_ACTIVE,
                new Vector3(x*38,0,z*38), 4f, points, new List<int>(mesh.triangles), 0, panes });
            mesh.SetUVs(4, panes);
            var pane = panes.Find(p => p.z > 0 && p.w < 0);
            Check(pane.z == id && pane.w == (x < 0 ? -1 : x <= 2 ? -2 : -3), "overview window slot and pattern");
            var record = Activator.CreateInstance(recordType);
            recordType.GetField("agent_id").SetValue(record, id);
            recordType.GetField("status").SetValue(record, Constants.STATUS_ACTIVE);
            recordType.GetField("has_power").SetValue(record, true);
            var rates = new List<float> { 1f };
            recordType.GetField("utilization").SetValue(record, rates);
            if (id == 1)
            {
                foreach (var (rate, powered) in new[] { (0f, true), (0.5f, true), (1f, false), (1f, true) })
                {
                    recordType.GetField("has_power").SetValue(record, powered);
                    rates[0] = rate;
                    lights.GetMethod("Refresh").Invoke(null, new[] { record });
                    lights.GetMethod("Upload").Invoke(null, null);
                    var map = (Texture2D)Shader.GetGlobalTexture("_BuildingStates");
                    var pixel = map.GetPixel((int)pane.z, 0);
                    Check(Mathf.Abs(pixel.r - (powered ? rate : 0f)) < 0.005f && (pixel.g > 0) == powered, "window power and occupancy change in place");
                }
            }
            else lights.GetMethod("Refresh").Invoke(null, new[] { record });
        }
        lights.GetMethod("Upload").Invoke(null, null);
        controller.Clock.StartMorning();
        controller.Clock.Step(4.5f);
        controller.Clock.Paused = true;
        Check(!UnityEditor.ShaderUtil.ShaderHasError(Resources.Load<Shader>("Weather/RainStreak")), "rain shader compilation");
        Check(!UnityEditor.ShaderUtil.ShaderHasError(Resources.Load<Shader>("Weather/Snowflake")), "snow shader compilation");
        var noonLight = new Dictionary<string, float>();
        var shadowStrength = new Dictionary<string, float>();
        for (int i=0; i<presetCount; i++)
        {
            controller.SelectWeather(i, true, true);
            noonLight[WeatherPreset.All[i].Id] = sun.intensity;
            shadowStrength[WeatherPreset.All[i].Id] = sun.shadowStrength;
            if (i == Index("clear"))
                Check(Mathf.Approximately(sun.intensity, 2.8f), "clear midday sunlight");
            Vector3 expectedSun = new Vector3(Mathf.Sin(controller.Clock.Azimuth * Mathf.Deg2Rad), 0, Mathf.Cos(controller.Clock.Azimuth * Mathf.Deg2Rad));
            Vector3 actualSun = Vector3.ProjectOnPlane(-sun.transform.forward, Vector3.up).normalized;
            Check(Vector3.Dot(expectedSun, actualSun) > 0.999f, "sun position matches the time of day");
            yield return Frames(16);
            var preset = WeatherPreset.All[i];
            if (preset.Rain > 0 || preset.Snow > 0)
            {
                var particles = controller.transform.Find(preset.Snow > 0 ? "Camera snow" : "Camera rain").GetComponent<ParticleSystem>();
                particles.Simulate(3f, true, true);
                Check(particles.particleCount > 0, "precipitation particles emitted");
                yield return null;
            }
            Check(!UnityEditor.ShaderUtil.ShaderHasError(RenderSettings.skybox.shader), "sky shader compilation");
            Capture(camera, $"{i:00}");
        }
        Check(noonLight["fair"] < noonLight["clear"] && noonLight["fair"] > 0.9f * noonLight["clear"]
            && shadowStrength["fair"] > 0.9f, "晴れは快晴に近い日差しで影がくっきり出る");
        Check(noonLight["fair"] > noonLight["high_clouds"] && noonLight["high_clouds"] > noonLight["broken_clouds"],
            "晴れ、薄雲、晴れ間の順に日差しが弱くなる");
        Check(shadowStrength["overcast"] > shadowStrength["fog"], "曇りは霧よりも影が見える");
        controller.SelectWeather(Index("clear"), true, true);
        // 本体の画質設定を順に読み、プローブの設定値だけでなく窓が実際に受け取る画像の大きさを確かめる。
        var config = runtime.GetType("GraphicsConfig");
        var quality = config.GetField("Quality");
        var detail = runtime.GetType("ForestRenderer").GetProperty("DetailDistance");
        var savedQuality = quality.GetValue(null);
        bool savedProbes = QualitySettings.realtimeReflectionProbes;
        QualitySettings.realtimeReflectionProbes = true;
        foreach (var (level, trees, size) in new[] { ("Standard", 100f, 256), ("High", 200f, 512), ("Low", 50f, 0), ("Standard", 100f, 256) })
        {
            quality.SetValue(null, Enum.Parse(quality.FieldType, level));
            Check((float)detail.GetValue(null) == trees, $"tree detail distance at {level}");
            GraphicsConfig.WindowReflections = ((int, float, bool))config.GetProperty("WindowReflections").GetValue(null);
            yield return Until(() => (Shader.GetGlobalTexture("_GlassCity")?.width ?? 0) == size, 10f, $"window reflection at {level}");
            Check((Shader.GetGlobalVector("_GlassLight").w > 0f) == (size > 0), $"window shading at {level}");
            Check(Mathf.Approximately(sun.intensity, 2.8f), $"clear midday sunlight at {level}");
        }
        quality.SetValue(null, savedQuality);
        QualitySettings.realtimeReflectionProbes = savedProbes;
        controller.Clock.StartMorning();
        yield return Frames(8);
        Check(sun.intensity > 0f && sun.intensity < WeatherPreset.All[Index("clear")].Intensity, "low morning sun is weaker");
        Capture(camera, "t_cycle_start");
        float phase = controller.Clock.Phase;
        float timeLeft = controller.Clock.RemainingSeconds;
        ipc.SetNight(true);
        yield return Until(() => NightLights.Level == 1f, 4f, "night preview");
        Check(ipc.Night && controller.Clock.Phase == phase && controller.Clock.RemainingSeconds == timeLeft
            && controller.Clock.Current == WeatherClock.Stage.Day, "night preview leaves the paused clock alone");
        Check(sun.intensity > 0f && sun.shadowStrength == 0f, "moonlight without solar shadows");
        yield return Frames(16);
        Capture(camera, "t_night");
        Check(ipc.NightBrightness == 4, "night defaults to level 4");
        float defaultAmbient = RenderSettings.ambientProbe[1, 0], defaultMoon = sun.intensity;
        float previousAmbient = 0f, previousMoon = 0f;
        for (int level = 1; level <= 5; level++)
        {
            ipc.SetNight(true, level);
            yield return Frames(3);
            float ambient = RenderSettings.ambientProbe[1, 0];
            Check(ipc.NightBrightness == level && NightLights.Level == 1f, "brightness leaves city lights on");
            Check(ambient > previousAmbient && sun.intensity > previousMoon, "night levels are increasing");
            if (level == 1) Check(ambient < defaultAmbient * 0.02f, "darkest night has minimal ambient light");
            if (level == 4) Check(Mathf.Abs(ambient - defaultAmbient) < 0.00001f
                && Mathf.Approximately(sun.intensity, defaultMoon), $"level 4 preserves the original night ({ambient} vs {defaultAmbient}, {sun.intensity} vs {defaultMoon})");
            previousAmbient = ambient;
            previousMoon = sun.intensity;
            Capture(camera, $"t_night_{level}");
        }
        ipc.SetNight(true, 4);
        yield return Frames(3);
        yield return CheckRoadLights(camera, runtime);
        CheckRooftopLights(runtime);
        yield return CheckNightSky(camera, controller);
        Check(!UnityEditor.ShaderUtil.ShaderHasError(Shader.Find("Custom/DepthOffsetLit")), "window shader compilation");
        ipc.SetWeather("heavy_rain");
        yield return Frames(4);
        Check(controller.transform.Find("Camera rain").GetComponent<ParticleSystem>().emission.rateOverTime.constant > 0f
            && ipc.Night && ipc.Rain == 3, "rain still visible at night");
        controller.SetAerialLook(true);
        Check(NightLights.Level == 0f, "aerial capture stays at noon");
        controller.SetAerialLook(false);
        Check(NightLights.Level == 1f, "aerial capture returns to night");
        ipc.SetWeather("clear");
        ipc.SetNight(false);
        yield return Until(() => NightLights.Level == 0f, 4f, "return to daytime");
        Check(!ipc.Night && controller.Clock.Phase == phase, "night toggle restores the clock's view");
        controller.Clock.Step(-1.4f);
        yield return Frames(8);
        Capture(camera, "t_sunrise");
        controller.Clock.Step(11f);
        yield return Frames(8);
        Check(sun.intensity > 0f && sun.intensity < WeatherPreset.All[Index("clear")].Intensity, "low evening sun is weaker");
        Capture(camera, "t_evening");
        controller.Clock.Paused = false;
        controller.Clock.Stopped = false;
        controller.Clock.Sky = WeatherClock.TurnSky.Night;
        ipc.Prepare("capture");
        yield return Until(() => controller.Clock.Darkness == 1f, 5f, "a running epoch turns to night under the night sky");
        yield return Frames(8);
        Check(NightLights.Level == 1f, "the city lights up at night while the epoch runs");
        Capture(camera, "t_epoch_night");
        ipc.Complete("capture");
        yield return Until(() => controller.Clock.Current == WeatherClock.Stage.Waiting, 6f, "capture night after completion");
        Check(NightLights.Level == 1f && sun.shadowStrength == 0f, "the completed epoch waits at night");
        ipc.SetNight(true);
        ipc.ResetSession();
        lights.GetMethod("Clear").Invoke(null, null);
        Check(!ipc.Night && !controller.Clock.IsPresenting, "session switch returns to the morning");
    }

    private IEnumerator CheckNightSky(Camera camera, WeatherController controller)
    {
        // 街の灯りが混ざらないよう空だけを描き、夜の雲より明るい画素を同じ方角で比べる。
        var rotation = camera.transform.rotation;
        int mask = camera.cullingMask;
        camera.cullingMask = 0;
        camera.transform.rotation = Quaternion.Euler(-45f, 0, 0);
        var target = camera.targetTexture;
        var sample = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        int clearPixels = 0;
        foreach (string weather in new[] { "clear", "broken_clouds", "overcast" })
        {
            controller.SelectWeather(Index(weather));
            RenderSettings.skybox.SetFloat("_Seed", 18.32f);
            yield return null;
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            sample.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            RenderTexture.active = previous;
            int bright = 0;
            foreach (var pixel in sample.GetPixels32()) if (pixel.r > 128) bright++;
            if (weather == "clear") clearPixels = bright;
            if (weather == "broken_clouds") Check(bright > 0 && bright < clearPixels, "stars visible through cloud gaps");
            if (weather == "overcast") Check(bright == 0, "overcast sky hides all stars");
        }
        Destroy(sample);
        camera.cullingMask = mask;
        camera.transform.rotation = rotation;
        controller.SelectWeather(Index("clear"));
    }

    // 同じ視点で路面と灯具を読み、描画呼び出しだけが成功する退行も検出する。
    private void CheckRooftopLights(System.Reflection.Assembly runtime)
    {
        var recordType = runtime.GetType("GeneratedModels.BuildingSummary");
        var resultType = runtime.GetType("BuildingMeshResult");
        var prepare = runtime.GetType("BuildingWindowLights").GetMethod("Prepare");
        var building = Activator.CreateInstance(recordType);
        var mesh = new Mesh();
        // 検証シーンの階高は 4m。幅の広い低層部と中央の高い設備を避け、屋上の輪郭を拾う。
        IList Lights(int floors, int status, float width)
        {
            recordType.GetField("status").SetValue(building, status);
            recordType.GetField("floors").SetValue(building, floors);
            float y = floors * 4f;
            mesh.vertices = new[] {
                new Vector3(-20, y-4, -20), new Vector3(20, y-4, 20), new Vector3(0, y+10, 0),
                new Vector3(-width, y, -6), new Vector3(width, y, -6), new Vector3(width, y, 6), new Vector3(-width, y, 6)
            };
            mesh.RecalculateBounds();
            var result = Activator.CreateInstance(resultType, new object[] { mesh, null, null });
            prepare.Invoke(null, new object[] { result, building, false });
            return (IList)resultType.GetProperty("Scatter").GetValue(result);
        }
        Check((Lights(14, Constants.STATUS_ACTIVE, 8)?.Count ?? 0) == 0, "roof equipment alone does not qualify");
        Check((Lights(15, Constants.STATUS_CONSTRUCTING, 8)?.Count ?? 0) == 0, "no rooftop lamps during construction");
        Check(Lights(15, Constants.STATUS_ACTIVE, 1)?.Count == 2, "merge adjacent rooftop lamps");
        var lamps = Lights(15, Constants.STATUS_ACTIVE, 8);
        Check(lamps?.Count == 4, "four rooftop lamps at 60 m");
        foreach (var lamp in lamps)
        {
            var local = (Matrix4x4)lamp.GetType().GetField("local").GetValue(lamp);
            Check(Mathf.Abs(local.m03) == 8 && Mathf.Abs(local.m23) == 6 && local.m13 > 60 && local.m13 < 61,
                "lamps follow the recessed roof corners");
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            Check((bool)lamp.GetType().GetProperty("NeedsPower", flags).GetValue(lamp), "rooftop lamp requires building power");
        }
        var settings = runtime.GetType("CityInfoStore");
        var setHeight = settings.GetMethod("SetObstructionLightHeight", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        try
        {
            setHeight.Invoke(null, new object[] { 61 });
            Check((Lights(15, Constants.STATUS_ACTIVE, 8)?.Count ?? 0) == 0, "raising the threshold excludes a 60 m roof");
            setHeight.Invoke(null, new object[] { 56 });
            Check(Lights(14, Constants.STATUS_ACTIVE, 8)?.Count == 4, "lowering the threshold includes a 56 m roof");
            setHeight.Invoke(null, new object[] { 0 });
            Check((Lights(1, Constants.STATUS_ACTIVE, 8)?.Count ?? 0) == 0, "single-storey equipment remains excluded");
            Check(Lights(2, Constants.STATUS_ACTIVE, 8)?.Count == 4, "zero allows all multi-storey buildings");
        }
        finally
        {
            setHeight.Invoke(null, new object[] { 60 });
            Destroy(mesh);
        }
    }

    private IEnumerator CheckRoadLights(Camera camera, System.Reflection.Assembly runtime)
    {
        var previous = new Pose(camera.transform.position, camera.transform.rotation);
        camera.transform.position = new Vector3(0,6,-14);
        camera.transform.LookAt(Vector3.up);
        var setLevel = runtime.GetType("NightLights").GetMethod("SetLevel");
        setLevel.Invoke(null, new object[] { 1f });
        var lampKind = runtime.GetType("RoadLightBatch+Kind");
        object Lamp(string kind) => Activator.CreateInstance(runtime.GetType("RoadLightBatch"), new[] { Enum.Parse(lampKind, kind) });
        var batch = Lamp("Street");
        var draw = batch.GetType().GetMethod("Draw");
        var lamps = new List<Matrix4x4> { Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(6,6,8)) };
        var car = new GameObject("Test car");
        car.transform.rotation = Quaternion.Euler(0,180,0);
        var lens = MakeBox(Vector3.zero, new Vector3(2,.15f,.2f), Color.black);
        lens.transform.SetParent(car.transform, false);
        lens.transform.localPosition = new Vector3(0,1,2);
        lens.GetComponent<Renderer>().sharedMaterial.name = "PROP_Headlight";
        var headlights = Activator.CreateInstance(runtime.GetType("VehicleHeadlights"));
        var place = headlights.GetType().GetMethod("Place");
        var drawCars = headlights.GetType().GetMethod("Draw");
        var sample = new Texture2D(5,5,TextureFormat.RGB24,false);
        Color Peak(Vector3 world)
        {
            Vector3 p = camera.WorldToScreenPoint(world);
            var target = RenderTexture.active;
            RenderTexture.active = camera.targetTexture;
            sample.ReadPixels(new Rect(Mathf.Round(p.x)-2, Mathf.Round(p.y)-2, 5,5),0,0);
            RenderTexture.active = target;
            Color peak = Color.black;
            foreach (var color in sample.GetPixels()) if (color.r > peak.r) peak = color;
            return peak;
        }
        float Brightness(Vector3 world) => Peak(world).r;
        Vector3 road = new Vector3(-2,.1f,-4);
        Vector3 front = new Vector3(.8f,1,-2.1f);
        yield return Frames(4);
        float unlit = Brightness(road), parked = Brightness(front);
        for (int i = 0; i < 8; i++) { draw.Invoke(batch, new object[] {camera, lamps}); yield return null; }
        Check(Brightness(road) > unlit + .05f, "streetlight illuminates the road");
        // 同じ壁の手前と奥に街灯を置く。路面の光の範囲内でも、背を向けた面には光を返さない。
        var wall = MakeBox(new Vector3(-1.5f, 1.5f, 2.1f), new Vector3(3, 3, .2f), Color.gray);
        Vector3 foot = new Vector3(-1.5f, .5f, 2), upper = new Vector3(-1.5f, 2.5f, 2);
        yield return Frames(2);
        float lowDark = Brightness(foot), highDark = Brightness(upper);
        draw.Invoke(batch, new object[] {camera, lamps});
        yield return null;
        Check(Brightness(foot) > lowDark + .02f, "streetlight reaches the facing wall at ground level");
        Check(Mathf.Abs(Brightness(upper) - highDark) < .02f, "streetlight fades above the ground");
        lamps[0] = Matrix4x4.Translate(Vector3.forward * 4) * lamps[0];
        draw.Invoke(batch, new object[] {camera, lamps});
        yield return null;
        Check(Mathf.Abs(Brightness(foot) - lowDark) < .02f, "streetlight behind the wall leaves it dark");
        Destroy(wall);
        place.Invoke(headlights, new object[] {car, true});
        for (int i = 0; i < 8; i++) { drawCars.Invoke(headlights, null); yield return null; }
        Check(Brightness(front) > parked + .2f, "moving car headlights");
        Check(Mathf.Abs(Brightness(road) - unlit) < .02f, "headlights leave road dark");
        place.Invoke(headlights, new object[] {car, false});
        for (int i = 0; i < 4; i++) { drawCars.Invoke(headlights, null); yield return null; }
        Check(Mathf.Abs(Brightness(front) - parked) < .02f, "stopped car headlights off");
        // 地表の同じ場所を園灯と投光器で照らし、光の色と、光点だけの照明との差を確かめる。
        lamps[0] = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, 180, 0), new Vector3(8, 4, 12));
        using (var park = (IDisposable)Lamp("Park"))
        {
            draw.Invoke(park, new object[] {camera, lamps});
            yield return null;
            var orange = Peak(road);
            Check(orange.r > unlit + .08f && orange.r > orange.b + .05f, "orange park light");
        }
        using (var flood = (IDisposable)Lamp("Floodlight"))
        {
            draw.Invoke(flood, new object[] {camera, lamps});
            yield return null;
            var white = Peak(road);
            Check(white.r > unlit + .08f && Mathf.Abs(white.r - white.b) < .09f, "white sports lighting");
        }
        using (var stadium = (IDisposable)Lamp("Stadium"))
        {
            Vector3 rim = Vector3.up * 3;
            lamps[0] = Matrix4x4.Translate(rim);
            draw.Invoke(stadium, new object[] {camera, lamps});
            yield return null;
            var light = Peak(rim);
            Check(light.r > .75f && light.b > .75f && Mathf.Abs(Brightness(road) - unlit) < .02f, "white stadium lamp without road projection");
        }
        // 芝と競技面で異なるシェーダーを通る。面に照明の情報を付けたときだけ明るくなることを確かめる。
        var lights = runtime.GetType("BuildingWindowLights");
        var recordType = runtime.GetType("GeneratedModels.BuildingSummary");
        var parkRecord = Activator.CreateInstance(recordType);
        recordType.GetField("agent_id").SetValue(parkRecord, 1001);
        recordType.GetField("status").SetValue(parkRecord, Constants.STATUS_ACTIVE);
        void Power(bool powered)
        {
            recordType.GetField("has_power").SetValue(parkRecord, powered);
            lights.GetMethod("Refresh").Invoke(null, new[] { parkRecord });
            lights.GetMethod("Upload").Invoke(null, null);
        }
        foreach (string shader in new[] { "Custom/PathTriplanarLit", "Custom/DepthOffsetLit" })
        {
            var field = MakeBox(road + Vector3.up * .1f, new Vector3(3, .1f, 3), Color.gray);
            field.GetComponent<Renderer>().sharedMaterial.shader = Shader.Find(shader);
            yield return Frames(2);
            float dark = Brightness(road);
            var mesh = field.GetComponent<MeshFilter>().mesh;
            lights.GetMethod("LightSportsGround").Invoke(null, new object[] { mesh, parkRecord });
            Power(true);
            yield return Frames(2);
            Check(Brightness(road) > dark + .06f, shader + " sports ground lighting");
            Power(false);
            yield return Frames(2);
            Check(Mathf.Abs(Brightness(road) - dark) < .02f, shader + " outage");
            Power(true);
            yield return Frames(2);
            Check(Brightness(road) > dark + .06f, shader + " restored power");
            Destroy(field);
            Destroy(mesh);
        }
        using (var work = (IDisposable)Lamp("WorkLight"))
        using (var crane = (IDisposable)Lamp("Crane"))
        {
            var beacons = new List<Matrix4x4> { Matrix4x4.Translate(new Vector3(2, 3, 0)) };
            lamps[0] = Matrix4x4.TRS(new Vector3(-2, 0, -1), Quaternion.Euler(0, 180, 0), new Vector3(8, 3.6f, 12));
            draw.Invoke(work, new object[] {camera, lamps});
            draw.Invoke(crane, new object[] {camera, beacons});
            yield return null;
            Color white = Peak(new Vector3(-2, 3.6f, -1));
            Color red = Peak(new Vector3(2, 3, 0));
            Check(white.r > .65f && white.g > .65f && white.b > .65f, "white work light");
            Color dirt = Peak(road);
            Check(dirt.r > unlit + .08f && dirt.r > dirt.b + .04f, "white work light preserves the soil colour");
            var material = (Material)work.GetType().GetField("material",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(work);
            Check(material.GetTexture("_DirtDetailMap") != null, "work light has soil slopes and tone");
            Check(red.r > red.g + .18f && red.r > red.b + .18f, "red crane beacon");
        }
        ((IDisposable)headlights).Dispose();
        ((IDisposable)batch).Dispose();
        Destroy(sample);
        Destroy(car);
        camera.transform.SetPositionAndRotation(previous.position, previous.rotation);
        setLevel.Invoke(null, new object[] { 0f });
        NightLights.SetLevel(1f);
    }

    private void Capture(Camera camera, string name)
    {
        RenderTexture.active = camera.targetTexture;
        var pixels = new Texture2D(1280,720,TextureFormat.RGB24,false);
        pixels.ReadPixels(new Rect(0,0,1280,720),0,0); pixels.Apply();
        File.WriteAllBytes(root + $"/Captures/{name}.png", pixels.EncodeToPNG());
        Destroy(pixels); RenderTexture.active = null;
    }
    private GameObject MakeBox(Vector3 position, Vector3 scale, Color color)
    {
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.transform.position = position; box.transform.localScale = scale;
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.color = color; material.SetFloat("_Smoothness",0.25f);
        box.GetComponent<Renderer>().sharedMaterial = material;
        return box;
    }
}
