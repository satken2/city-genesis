using UnityEngine;

/// <summary>
/// Rendering time doubles as the epoch countdown: one cycle runs from the low morning sun over noon down to an evening
/// sun of the same height, and the next epoch starts there (the UI sets the cycle length and whether time is stopped).
/// Night is never shown during play; the sun sets only after an epoch's calculation finishes, so the city stays
/// viewable while it runs: an epoch started before the cycle's end lowers the sun to the evening over the time the
/// previous epoch took, and the sun holds there, then sets, darkens, and rises into the next cycle's morning without
/// waiting for the results.
/// </summary>
public sealed class WeatherClock
{
    public const float DefaultCycleSeconds = 600f;
    public const float NoonPhase = 0.5f;          // Where a held day rests.
    public const float EveningPhase = 0.954f;     // End of a cycle, where a running epoch also holds: low evening sun (about 8 degrees) that still lights the city.
    public const float DefaultEpochSeconds = 1f;  // Processing time assumed per epoch until one has been measured since Unity started.
    public const float SunsetSeconds = 1f;
    public const float SunriseSeconds = 1.5f;
    public const float FadeSeconds = 0.5f;
    public const float DuskSeconds = SunsetSeconds + FadeSeconds;
    public const float MorningPhase = 0.046f;     // Start of a cycle: low morning sun (about 8 degrees), symmetric with EveningPhase.
    public const float MaxElevation = 55f;        // Noon sun elevation (degrees).
    public const float BelowHorizon = 0.02f;      // Below-horizon travel after sunset/before sunrise, as a fraction of daytime duration.
    public const float LowestElevation = -6f;     // Lowest below-horizon elevation (degrees).

    public enum Stage { Day, Dusk, Night, Dawn }

    public Stage Current { get; private set; } = Stage.Day;

    /// <summary>Sun-path position: 0=sunrise, 0.5=noon, 1=sunset; negative or above 1 means below the horizon.</summary>
    public float Phase { get; private set; } = MorningPhase;

    /// <summary>Ambient lighting: 0=day, 1=night.</summary>
    public float Darkness { get; private set; }

    public float FadeAlpha { get; private set; }
    public bool IsPresenting => Current == Stage.Dusk || Current == Stage.Night || Current == Stage.Dawn;
    public bool IsDarkening => Current == Stage.Dusk || Current == Stage.Night;

    /// <summary>Real seconds from morning to evening. The sun's speed follows it, so changing it keeps the current position.</summary>
    public float CycleSeconds { get; set; } = DefaultCycleSeconds;

    /// <summary>
    /// The player stopped time from the UI. Starts true so nothing runs before the UI says so.
    /// Separate from the world pause: animations and ambience keep running while only the countdown is stopped.
    /// </summary>
    public bool Stopped { get; set; } = true;

    /// <summary>
    /// The day rests at noon instead of counting down (the UI sets it with Stopped while it fixes time). Epoch
    /// presentations still run: the sun lowers from noon during the calculation and the sunrise climbs back to noon.
    /// </summary>
    public bool HoldNoon { get; set; }

    /// <summary>Time freeze for capture. Holds the daytime; epoch presentations still run to the end.</summary>
    public bool Paused;

    /// <summary>World pause from the top-left pause button or system menu. Holds daytime independently of Stopped.</summary>
    public bool WorldPaused;

    private float progress, startPhase, startDarkness, startFadeAlpha;
    private float stretch = 1f; // Today's slowdown from extensions, kept apart from CycleSeconds so a resent clock:set does not undo it.
    private bool dawnRequested, executing;

    // Measured from the epoch's start to its sunset request, which includes the city sync before the calculation.
    private float secondsPerEpoch = DefaultEpochSeconds, executionSeconds, expectedSeconds, preExecutionPhase = MorningPhase;
    private int executionCount = 1;
    private bool measuring;

    public float PhasePerSecond => (EveningPhase - MorningPhase) / Mathf.Max(1f, CycleSeconds) / stretch;

    private float DayStartPhase => HoldNoon ? NoonPhase : MorningPhase;

    /// <summary>Real seconds until the cycle's end; 0 outside the day or while the epoch runs. Meaningless under HoldNoon.</summary>
    public float RemainingSeconds => Current == Stage.Day && !executing ? Mathf.Max(0f, EveningPhase - Phase) / PhasePerSecond : 0f;

    /// <summary>Whether the countdown is decreasing now (the UI counts down locally only while this holds).</summary>
    public bool Running => Current == Stage.Day && !executing && !Stopped && !Paused && !WorldPaused && !HoldNoon && Phase < EveningPhase;

    /// <summary>The cycle has ended and the day waits in the evening for the next epoch.</summary>
    public bool CycleEnded => Current == Stage.Day && !executing && Phase >= EveningPhase;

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
    /// epochExecuting is true from the epoch's start until its presentation ends. The day then reaches the evening when the
    /// expected processing time runs out and holds there.
    /// Returns true only as sunrise begins: the boundary for switching weather before the sky brightens.
    /// </summary>
    public bool Advance(float seconds, bool epochExecuting)
    {
        executing = epochExecuting;
        float left = expectedSeconds - executionSeconds;
        if (executing) executionSeconds += seconds;
        switch (Current)
        {
            case Stage.Day:
                if (executing) Phase = left <= seconds ? EveningPhase : Mathf.Lerp(Phase, EveningPhase, seconds / left);
                else if (HoldNoon) Phase = NoonPhase;
                else if (!Stopped && !Paused && !WorldPaused && Phase < EveningPhase) Phase = Mathf.Min(EveningPhase, Phase + seconds * PhasePerSecond);
                break;
            case Stage.Dusk:
                progress += seconds;
                float sunset = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress / SunsetSeconds));
                Phase = Mathf.Lerp(startPhase, 1f + BelowHorizon, sunset);
                Darkness = Mathf.Lerp(startDarkness, 1f, sunset);
                FadeAlpha = Mathf.Lerp(startFadeAlpha, 1f,
                    Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((progress - SunsetSeconds) / FadeSeconds)));
                if (progress >= DuskSeconds) { Current = Stage.Night; Phase = 1f + BelowHorizon; Darkness = FadeAlpha = 1f; }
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
                if (progress >= SunriseSeconds) { Current = Stage.Day; Phase = DayStartPhase; Darkness = FadeAlpha = 0f; }
                break;
        }
        return false;
    }

    /// <summary>An epoch run of count epochs starts. The sun takes the previous run's time per epoch for each of them.</summary>
    public void BeginExecution(int count)
    {
        executionCount = Mathf.Max(1, count);
        executionSeconds = 0f;
        expectedSeconds = secondsPerEpoch * executionCount;
        preExecutionPhase = Mathf.Min(Phase, EveningPhase);
        measuring = true;
    }

    /// <summary>Restore the pre-execution daytime phase when an epoch run ends before sunset (for example, on core error).</summary>
    public void AbortExecution()
    {
        if (!measuring) return;
        measuring = false;
        if (Current == Stage.Day) Phase = preExecutionPhase;
    }

    /// <summary>
    /// Add seconds to the remaining time by slowing the sun for the rest of the day, so it never moves back. The next day
    /// runs at the usual speed. Nothing to stretch once the remaining time is zero.
    /// </summary>
    public void Extend(float seconds)
    {
        float remaining = RemainingSeconds;
        if (remaining <= 0f) return;
        stretch *= (remaining + seconds) / remaining;
    }

    public void BeginNight()
    {
        dawnRequested = false;
        stretch = 1f;
        if (measuring)
        {
            secondsPerEpoch = executionSeconds / executionCount;
            measuring = false;
        }
        if (IsDarkening) return;
        // A sun still below the horizon during sunrise moves to the west so the sunset does not cross the daytime sky.
        startPhase = Phase < 0f ? 1f + BelowHorizon : Phase;
        startDarkness = Darkness;
        startFadeAlpha = FadeAlpha;
        progress = 0f;
        Current = Stage.Dusk;
    }

    public void RequestDawn()
    {
        if (IsDarkening) dawnRequested = true;
    }

    /// <summary>Set morning directly while the scene is hidden, at session start/end.</summary>
    public void StartMorning()
    {
        Current = Stage.Day;
        Phase = MorningPhase;
        Darkness = 0f;
        FadeAlpha = 0f;
        dawnRequested = false;
        measuring = false;
        stretch = 1f;
    }

    /// <summary>Advance or rewind daytime for capture, only during the day and without passing the evening.</summary>
    public void Step(float hours)
    {
        if (Current != Stage.Day) return;
        Phase = Mathf.Clamp(Phase + hours / 12f, 0f, EveningPhase);
    }
}
