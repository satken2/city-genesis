using UnityEngine;

/// <summary>
/// Rendering time doubles as the epoch countdown: one cycle runs from the low morning sun over noon to sunset, waits at
/// night for its last part, and the next epoch starts at its end (the UI sets the cycle length and whether time is stopped).
/// エポックの計算中は夜で止め、昼に始めた計算では先に日没させる。計算が終わると暗転し、結果表示を待たずに翌朝へ移る。
/// 夜景の表示指定はこの時計に影響しない。
/// </summary>
public sealed class WeatherClock
{
    public const float DefaultCycleSeconds = 600f;
    public const float NoonPhase = 0.5f;          // Where a held day rests.
    public const float MorningPhase = 0.046f;     // Start of a cycle: low morning sun (about 8 degrees) that already lights the city.
    public const float EveningPhase = 1f - MorningPhase; // The evening starts to darken where the sun is as low as in the morning.
    public const float NightFraction = 0.8f;      // Share of the cycle the sun takes to set; the rest of the countdown waits at night.
    public const float SunsetSeconds = 1f;
    public const float SunriseSeconds = 1.5f;
    public const float FadeSeconds = 0.5f;
    public const float MaxElevation = 55f;        // Noon sun elevation (degrees).
    public const float BelowHorizon = 0.02f;      // Below-horizon travel after sunset/before sunrise, as a fraction of daytime duration.
    public const float NightPhase = 1f + BelowHorizon; // Where the sun rests at night.
    public const float LowestElevation = -6f;     // Lowest below-horizon elevation (degrees).

    /// <summary>
    /// Day counts down, ending at night. Dusk sets the sun for a running epoch and holds the night until the epoch completes
    /// and blacks out. Night holds the blackout until the presentation ends, and Dawn fades in to the next morning.
    /// </summary>
    public enum Stage { Day, Dusk, Night, Dawn }

    public Stage Current { get; private set; } = Stage.Day;

    /// <summary>Sun-path position: 0=sunrise, 0.5=noon, 1=sunset; negative or above 1 means below the horizon.</summary>
    public float Phase { get; private set; } = MorningPhase;

    /// <summary>Ambient lighting: 0=day, 1=night.</summary>
    public float Darkness { get; private set; }

    public float FadeAlpha { get; private set; }
    public bool IsPresenting => Current != Stage.Day;
    public bool IsDarkening => Current == Stage.Dusk || Current == Stage.Night;

    /// <summary>Real seconds of one cycle. The countdown's speed follows it, so changing it keeps the current position.</summary>
    public float CycleSeconds { get; set; } = DefaultCycleSeconds;

    /// <summary>
    /// The player stopped time from the UI. Starts true so nothing runs before the UI says so.
    /// Separate from the world pause: animations and ambience keep running while only the countdown is stopped.
    /// </summary>
    public bool Stopped { get; set; } = true;

    /// <summary>
    /// The day rests at noon instead of counting down (the UI sets it with Stopped while it fixes time). Epoch
    /// presentations still run: the sun sets for the calculation and the sunrise climbs back to noon.
    /// </summary>
    public bool HoldNoon { get; set; }

    /// <summary>Time freeze for capture. Holds the daytime; epoch presentations still run to the end.</summary>
    public bool Paused;

    /// <summary>World pause from the top-left pause button or system menu. Holds daytime independently of Stopped.</summary>
    public bool WorldPaused;

    private float elapsed; // Countdown position within the cycle: 0=morning, 1=its end.
    private float progress, startPhase, startDarkness, startFadeAlpha;
    private float sunsetLength; // The usual sunset takes SunsetSeconds; an already darker sky needs only the rest of it.
    private float fadeFrom = -1f; // Dusk progress at which the epoch completed; negative while it still runs.
    private float stretch = 1f; // Today's slowdown from extensions, kept apart from CycleSeconds so a resent clock:set does not undo it.
    private bool dawnRequested;

    private float CountdownSeconds => Mathf.Max(1f, CycleSeconds) * stretch;

    /// <summary>Sun speed while the day counts down toward sunset.</summary>
    public float PhasePerSecond => (NightPhase - MorningPhase) / NightFraction / CountdownSeconds;

    private float DayStartPhase => HoldNoon ? NoonPhase : MorningPhase;

    /// <summary>Real seconds until the cycle's end; 0 outside the day. Meaningless under HoldNoon.</summary>
    public float RemainingSeconds => Current == Stage.Day ? (1f - elapsed) * CountdownSeconds : 0f;

    /// <summary>Whether the countdown is decreasing now (the UI counts down locally only while this holds).</summary>
    public bool Running => Current == Stage.Day && !Stopped && !Paused && !WorldPaused && !HoldNoon && elapsed < 1f;

    /// <summary>The cycle has ended and the night waits for the next epoch.</summary>
    public bool CycleEnded => Current == Stage.Day && elapsed >= 1f;

    public float Elevation => ElevationAt(Phase);

    /// <summary>Sun bearing in clockwise degrees from north=0. Rises east, passes south, and sets west.</summary>
    public float Azimuth => AzimuthAt(Phase);

    /// <summary>Displayed time in hours, with sunrise at 6 and sunset at 18.</summary>
    public float Hours => 6f + 12f * Mathf.Clamp01(Phase);

    public static float AzimuthAt(float phase) => 90f + 180f * phase;

    public static float ElevationAt(float phase)
    {
        if (phase < 0f) return LowestElevation * Mathf.Min(1f, -phase / BelowHorizon);
        if (phase > 1f) return LowestElevation * Mathf.Min(1f, (phase - 1f) / BelowHorizon);
        return MaxElevation * Mathf.Sin(Mathf.PI * phase);
    }

    /// <summary>
    /// epochExecuting is true from the epoch's start until its presentation ends; the day turns to night for it.
    /// Returns true only as sunrise begins: the boundary for switching weather before the sky brightens.
    /// </summary>
    public bool Advance(float seconds, bool epochExecuting)
    {
        if (epochExecuting && Current == Stage.Day) BeginDusk();
        switch (Current)
        {
            case Stage.Day:
                if (Running) elapsed = Mathf.Min(1f, elapsed + seconds / CountdownSeconds);
                ShowDay();
                break;
            case Stage.Dusk:
                // A run that failed before completing returns to the countdown where it was.
                if (fadeFrom < 0f && !epochExecuting) { Current = Stage.Day; ShowDay(); break; }
                progress += seconds;
                float sunset = progress >= sunsetLength ? 1f : Mathf.SmoothStep(0f, 1f, progress / sunsetLength);
                Phase = Mathf.Lerp(startPhase, NightPhase, sunset);
                Darkness = Mathf.Lerp(startDarkness, 1f, sunset);
                if (fadeFrom < 0f) break;
                float fade = Mathf.Clamp01((progress - Mathf.Max(fadeFrom, sunsetLength)) / FadeSeconds);
                FadeAlpha = Mathf.Lerp(startFadeAlpha, 1f, Mathf.SmoothStep(0f, 1f, fade));
                if (fade >= 1f) { Current = Stage.Night; Phase = NightPhase; Darkness = FadeAlpha = 1f; }
                break;
            case Stage.Night:
                if (!dawnRequested) break;
                dawnRequested = false;
                Current = Stage.Dawn;
                progress = 0f;
                Phase = -BelowHorizon;
                return true;
            case Stage.Dawn:
                progress += seconds;
                FadeAlpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress / FadeSeconds));
                float sunrise = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress / SunriseSeconds));
                Phase = Mathf.Lerp(-BelowHorizon, DayStartPhase, sunrise);
                Darkness = 1f - sunrise;
                if (progress >= SunriseSeconds) { Current = Stage.Day; elapsed = 0f; ShowDay(); FadeAlpha = 0f; }
                break;
        }
        return false;
    }

    /// <summary>
    /// Add seconds to the remaining time by slowing the countdown for the rest of the day, so the sun never moves back. The
    /// next day runs at the usual speed. Nothing to stretch once the remaining time is zero.
    /// </summary>
    public void Extend(float seconds)
    {
        float remaining = RemainingSeconds;
        if (remaining <= 0f) return;
        stretch *= (remaining + seconds) / remaining;
    }

    /// <summary>The epoch completed: black out once the sun has set.</summary>
    public void BeginNight()
    {
        dawnRequested = false;
        stretch = 1f;
        if (!IsDarkening) BeginDusk();
        if (Current == Stage.Dusk && fadeFrom < 0f) fadeFrom = progress;
    }

    public void RequestDawn()
    {
        if (IsDarkening) dawnRequested = true;
    }

    /// <summary>Set morning directly while the scene is hidden, at session start/end.</summary>
    public void StartMorning()
    {
        Current = Stage.Day;
        elapsed = 0f;
        ShowDay();
        FadeAlpha = 0f;
        dawnRequested = false;
        stretch = 1f;
    }

    /// <summary>Move the countdown by daytime hours for capture, only during the day and within the cycle.</summary>
    public void Step(float hours)
    {
        if (Current != Stage.Day) return;
        elapsed = Mathf.Clamp01(elapsed + hours / 12f * NightFraction / (NightPhase - MorningPhase));
        ShowDay();
    }

    private void BeginDusk()
    {
        // A sun still below the horizon during sunrise moves to the west so the sunset does not cross the daytime sky.
        startPhase = Phase < 0f ? NightPhase : Phase;
        startDarkness = Darkness;
        startFadeAlpha = FadeAlpha;
        sunsetLength = SunsetSeconds * (1f - Darkness);
        progress = 0f;
        fadeFrom = -1f;
        Current = Stage.Dusk;
    }

    private void ShowDay()
    {
        Phase = HoldNoon ? NoonPhase : Mathf.Lerp(MorningPhase, NightPhase, elapsed / NightFraction);
        Darkness = Mathf.InverseLerp(EveningPhase, NightPhase, Phase);
    }
}
