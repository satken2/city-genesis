using UnityEngine;

/// <summary>
/// Rendering time doubles as the epoch countdown: one cycle starts at the low morning sun, passes the sky the player chose
/// (TurnSky), and the next epoch starts at its end (the UI sets the cycle length, whether time is stopped, and the sky).
/// エポックの計算中は夜で止め、昼に始めた計算では先に日没させる。計算が終わっても夜のまま待ち、演出の終わりで翌朝へ昇る。
/// 夜景の表示指定はこの時計に影響しない。TurnSky.Daylight だけは夜にせず、昼のまま計算を終えて次の周期へ進む。
/// </summary>
public sealed class WeatherClock
{
    public const float DefaultCycleSeconds = 600f;
    public const float NoonPhase = 0.5f;          // Where the noon sky rests and an extension returns the sun.
    public const float MorningPhase = 0.046f;     // Start of a cycle: low morning sun (about 8 degrees) that already lights the city.
    public const float EveningPhase = 1f - MorningPhase; // End of the evening sky, as low as the morning sun. The night sky starts to darken here.
    public const float NightFraction = 0.8f;      // Share of the cycle the night sky takes to set the sun; the rest of the countdown waits at night.
    public const float SunsetSeconds = 1f;
    public const float SunriseSeconds = 1.5f;
    public const float MaxElevation = 55f;        // Noon sun elevation (degrees).
    public const float BelowHorizon = 0.02f;      // Below-horizon travel after sunset/before sunrise, as a fraction of daytime duration.
    public const float NightPhase = 1f + BelowHorizon; // Where the sun rests at night.
    public const float LowestElevation = -6f;     // Lowest below-horizon elevation (degrees).

    /// <summary>
    /// Day counts down under the player's sky. Dusk sets the sun for a running epoch and holds the night until the epoch completes.
    /// Night holds the completed epoch until the presentation ends, and Dawn raises the sun to the next morning.
    /// </summary>
    public enum Stage { Day, Dusk, Night, Dawn }

    /// <summary>
    /// The sky during the countdown. Noon rests the sun there, Evening ends the cycle at the low evening sun before it darkens,
    /// and Night sets the sun before the end and waits at night. Epoch presentations turn to night under these three.
    /// Daylight rests the sun at noon like Noon and stays there through the presentation.
    /// </summary>
    public enum TurnSky { Noon, Daylight, Evening, Night }

    public Stage Current { get; private set; } = Stage.Day;

    /// <summary>Sun-path position: 0=sunrise, 0.5=noon, 1=sunset; negative or above 1 means below the horizon.</summary>
    public float Phase { get; private set; } = MorningPhase;

    /// <summary>Ambient lighting: 0=day, 1=night.</summary>
    public float Darkness { get; private set; }

    public bool IsPresenting => Current != Stage.Day;
    public bool IsDarkening => Current == Stage.Dusk || Current == Stage.Night;

    /// <summary>Real seconds of one cycle. The countdown's speed follows it, so changing it keeps the current position.</summary>
    public float CycleSeconds { get; set; } = DefaultCycleSeconds;

    /// <summary>
    /// The player stopped time from the UI. Starts true so nothing runs before the UI says so.
    /// Separate from the world pause: animations and ambience keep running while only the countdown is stopped.
    /// </summary>
    public bool Stopped { get; set; } = true;

    /// <summary>Changing it keeps the remaining time and moves the sun to the new sky's position.</summary>
    public TurnSky Sky
    {
        get => sky;
        set
        {
            if (sky == value) return;
            sky = value;
            if (Current == Stage.Day) BeginGlide();
        }
    }

    /// <summary>Time freeze for capture. Holds the daytime; epoch presentations still run to the end.</summary>
    public bool Paused;

    /// <summary>World pause from the top-left pause button or system menu. Holds daytime independently of Stopped.</summary>
    public bool WorldPaused;

    private TurnSky sky = TurnSky.Evening;
    private float elapsed; // Countdown position within the cycle: 0=morning, 1=its end.
    private float glide = 1f; // Progress of the sun's move back to the countdown's position after an extension or a sky change; 1=there.
    private float progress, startPhase, startDarkness;
    private float sunsetLength; // The usual sunset takes SunsetSeconds; an already darker sky needs only the rest of it.
    private bool completed; // The running epoch has completed; a run ending without it returns to the countdown.
    private float stretch = 1f; // Today's pace after extensions, kept apart from CycleSeconds so a resent clock:set does not undo it.
    private bool dawnRequested;

    private float CountdownSeconds => Mathf.Max(1f, CycleSeconds) * stretch;

    // Where the sun ends the countdown, and the share of the cycle it takes to get there. The noon sky keeps the evening's scale.
    private float EndPhase => sky == TurnSky.Night ? NightPhase : EveningPhase;
    private float EndFraction => sky == TurnSky.Night ? NightFraction : 1f;
    private float ElapsedAt(float phase) => (phase - MorningPhase) / (EndPhase - MorningPhase) * EndFraction;
    private bool RestsAtNoon => sky == TurnSky.Noon || sky == TurnSky.Daylight;
    private float DayPhase => RestsAtNoon ? NoonPhase : Mathf.Lerp(MorningPhase, EndPhase, elapsed / EndFraction);

    /// <summary>Sun speed while the day counts down; 0 while the sun rests at noon.</summary>
    public float PhasePerSecond => RestsAtNoon ? 0f : (EndPhase - MorningPhase) / EndFraction / CountdownSeconds;

    /// <summary>The sun is moving to the countdown's position faster than the countdown itself.</summary>
    public bool Gliding => glide < 1f;

    /// <summary>Real seconds until the cycle's end; 0 outside the day.</summary>
    public float RemainingSeconds => Current == Stage.Day ? (1f - elapsed) * CountdownSeconds : 0f;

    /// <summary>Whether the countdown is decreasing now (the UI counts down locally only while this holds).</summary>
    public bool Running => Current == Stage.Day && !Stopped && !Paused && !WorldPaused && elapsed < 1f;

    /// <summary>The cycle has ended and its last sky waits for the next epoch.</summary>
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
    /// Returns true only as the next day begins (at sunrise, before the sky brightens): the boundary for switching weather.
    /// </summary>
    public bool Advance(float seconds, bool epochExecuting)
    {
        if (epochExecuting && Current == Stage.Day && sky != TurnSky.Daylight) BeginDusk();
        switch (Current)
        {
            case Stage.Day:
                if (dawnRequested)
                {
                    dawnRequested = completed = false;
                    elapsed = 0f;
                    ShowDay(seconds);
                    return true;
                }
                if (Running) elapsed = Mathf.Min(1f, elapsed + seconds / CountdownSeconds);
                ShowDay(seconds);
                break;
            case Stage.Dusk:
                // A run that failed before completing returns to the countdown where it was.
                if (!completed && !epochExecuting) { Current = Stage.Day; ShowDay(0f); break; }
                progress += seconds;
                float sunset = progress >= sunsetLength ? 1f : Mathf.SmoothStep(0f, 1f, progress / sunsetLength);
                Phase = Mathf.Lerp(startPhase, NightPhase, sunset);
                Darkness = Mathf.Lerp(startDarkness, 1f, sunset);
                if (completed && sunset >= 1f) Current = Stage.Night;
                break;
            case Stage.Night:
                if (!dawnRequested) break;
                dawnRequested = completed = false;
                Current = Stage.Dawn;
                progress = 0f;
                elapsed = 0f;
                Phase = -BelowHorizon;
                return true;
            case Stage.Dawn:
                progress += seconds;
                float sunrise = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress / SunriseSeconds));
                Phase = Mathf.Lerp(-BelowHorizon, DayPhase, sunrise);
                Darkness = 1f - sunrise;
                if (progress >= SunriseSeconds) { Current = Stage.Day; ShowDay(0f); }
                break;
        }
        return false;
    }

    /// <summary>
    /// Add seconds to the remaining time, also after it has run out. A sun past noon returns there so the player can go on
    /// working in daylight, and the rest of the day spreads over the new remaining time. The next day runs at the usual speed.
    /// </summary>
    public void Extend(float seconds)
    {
        if (Current != Stage.Day) return;
        float remaining = RemainingSeconds + seconds;
        float noon = ElapsedAt(NoonPhase);
        if (elapsed > noon)
        {
            elapsed = noon;
            BeginGlide();
        }
        stretch = remaining / ((1f - elapsed) * Mathf.Max(1f, CycleSeconds));
    }

    /// <summary>The epoch completed: once the sun has set, the night (or the daylight) waits for RequestDawn.</summary>
    public void CompleteEpoch()
    {
        dawnRequested = false;
        stretch = 1f;
        if (!IsDarkening && sky != TurnSky.Daylight) BeginDusk();
        completed = true;
    }

    public void RequestDawn()
    {
        if (completed) dawnRequested = true;
    }

    /// <summary>Set morning directly while the scene is hidden, at session start/end.</summary>
    public void StartMorning()
    {
        Current = Stage.Day;
        elapsed = 0f;
        glide = 1f;
        ShowDay(0f);
        dawnRequested = completed = false;
        stretch = 1f;
    }

    /// <summary>Move the countdown by daytime hours for capture, only during the day and within the cycle.</summary>
    public void Step(float hours)
    {
        if (Current != Stage.Day) return;
        elapsed = Mathf.Clamp01(elapsed + ElapsedAt(MorningPhase + hours / 12f));
        ShowDay(0f);
    }

    private void BeginDusk()
    {
        // A sun still below the horizon during sunrise moves to the west so the sunset does not cross the daytime sky.
        startPhase = Phase < 0f ? NightPhase : Phase;
        startDarkness = Darkness;
        sunsetLength = SunsetSeconds * (1f - Darkness);
        progress = 0f;
        glide = 1f;
        Current = Stage.Dusk;
    }

    private void BeginGlide()
    {
        startPhase = Phase;
        startDarkness = Darkness;
        glide = 0f;
    }

    private void ShowDay(float seconds)
    {
        Phase = DayPhase;
        // Only the night sky darkens: a trace of darkness at the evening sun would already turn on the city's lights.
        Darkness = sky == TurnSky.Night ? Mathf.InverseLerp(EveningPhase, NightPhase, Phase) : 0f;
        if (!Gliding) return;
        glide = Mathf.Min(1f, glide + seconds / SunriseSeconds);
        float moved = Mathf.SmoothStep(0f, 1f, glide);
        Phase = Mathf.Lerp(startPhase, Phase, moved);
        Darkness = Mathf.Lerp(startDarkness, Darkness, moved);
    }
}
