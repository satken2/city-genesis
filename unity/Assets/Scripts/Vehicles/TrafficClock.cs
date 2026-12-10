using System;
using UnityEngine;

/// <summary>
/// Shared pause state and animation clocks for the 3D world: traffic, building motion, particles, water shaders,
/// weather transitions, daytime progression, and Unity audio.
/// Does not use Time.timeScale so camera inertia, dragging, selection, and HTTP retries keep running while paused.
/// Separates manual pause (top-left button) from system-menu pause so closing the menu preserves manual pause.
/// </summary>
public static class TrafficClock
{
    private static readonly int WorldAnimTimeId = Shader.PropertyToID("_WorldAnimTime");

    public static bool ManualPaused { get; private set; }
    public static bool MenuPaused { get; private set; }
    public static bool Paused => ManualPaused || MenuPaused;
    public static float Scale => Paused ? 0f : 1f;
    public static event Action<bool> PausedChanged;
    public static event Action<bool> ManualPausedChanged;

    private static float pausedAt, pausedTotal;
    private static double pausedUnscaledAt, pausedUnscaledTotal;

    /// <summary>Time.time that stops while paused, used for contrails, wakes, water shaders, flicker, and bobbing.</summary>
    public static float Time => (Paused ? pausedAt : UnityEngine.Time.time) - pausedTotal;

    /// <summary>Unscaled double clock that stops while paused, used by building animations.</summary>
    public static double UnscaledTimeAsDouble => (Paused ? pausedUnscaledAt : UnityEngine.Time.unscaledTimeAsDouble) - pausedUnscaledTotal;

    /// <summary>Set manual pause state. Kept under SetPaused for existing callers such as CitizenFollow.</summary>
    public static void SetPaused(bool paused) => SetManualPaused(paused);

    public static void SetManualPaused(bool paused) => Apply(paused, MenuPaused);

    public static void SetMenuPaused(bool paused) => Apply(ManualPaused, paused);

    public static void Toggle() => SetManualPaused(!ManualPaused);

    /// <summary>Clear both manual and menu pause states on session reset or game end.</summary>
    public static void ResetAll() => Apply(false, false);

    /// <summary>Publish the paused world clock to shaders (water, ship wakes, underground shore).</summary>
    public static void SyncShaderTime() => Shader.SetGlobalFloat(WorldAnimTimeId, Time);

    private static void Apply(bool nextManual, bool nextMenu)
    {
        bool manualChanged = ManualPaused != nextManual;
        bool wasPaused = Paused;
        bool nowPaused = nextManual || nextMenu;

        if (wasPaused != nowPaused)
        {
            if (nowPaused)
            {
                pausedAt = UnityEngine.Time.time;
                pausedUnscaledAt = UnityEngine.Time.unscaledTimeAsDouble;
            }
            else
            {
                pausedTotal += UnityEngine.Time.time - pausedAt;
                pausedUnscaledTotal += UnityEngine.Time.unscaledTimeAsDouble - pausedUnscaledAt;
            }
        }

        ManualPaused = nextManual;
        MenuPaused = nextMenu;

        if (manualChanged) ManualPausedChanged?.Invoke(nextManual);
        if (wasPaused != nowPaused) PausedChanged?.Invoke(nowPaused);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        ManualPaused = false;
        MenuPaused = false;
        PausedChanged = null;
        ManualPausedChanged = null;
        pausedAt = 0f;
        pausedTotal = 0f;
        pausedUnscaledAt = 0d;
        pausedUnscaledTotal = 0d;
    }
}
