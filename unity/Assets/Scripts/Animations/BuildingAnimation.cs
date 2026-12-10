using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Base of every animation of a shown building. An animation is a visual effect: it reads the core's results and writes nothing back.
/// One subclass holds the logic of one kind of motion. <see cref="BuildingAnimations"/> lists the kinds and attaches them to
/// buildings drawn in detail, so an animation lives and dies with that building object.
///
/// The base decides whether the animation is on (the player's graphics setting, <see cref="MovingSize"/> and <see cref="Chance"/>);
/// a subclass only applies that state (<see cref="Refresh"/>) and advances the motion (<see cref="Tick"/>).
/// Subclasses must not define Update, OnEnable or OnDisable, which would hide the ones here.
/// </summary>
public abstract class BuildingAnimation : MonoBehaviour
{
    private static readonly HashSet<BuildingAnimation> shown = new HashSet<BuildingAnimation>();
    private const uint CHANCE_SALT = 0x9E3779B9u;   // Kept apart from the salts subclasses pass to Sample.

    /// <summary>
    /// Fraction of the screen height that a moving thing must cover to start moving, and below which it stops.
    /// The gap keeps an animation from switching back and forth at the boundary.
    /// </summary>
    private const float SHOW_RATIO = 0.004f;
    private const float HIDE_RATIO = 0.003f;

    // Camera values fetched once per frame for all animations.
    private static int cameraFrame = -1;
    private static bool cameraKnown, cameraOrthographic;
    private static Vector3 cameraPosition;
    private static float cameraTanHalfFov;

    /// <summary>Seconds on the clock shared by all building animations. Stops with the world pause.</summary>
    public static double Clock => TrafficClock.UnscaledTimeAsDouble;

    /// <summary>The city's current turn (epoch number). Pass it to <see cref="Sample"/> as the cycle for values that last one turn.</summary>
    protected static int Turn => CityInfoStore.Epoch;

    /// <summary>Value that tells this animation from the same kind on other buildings, normally derived from the building ID.</summary>
    protected int Seed { get; private set; }

    /// <summary>Whether the animation is on now. While false the subclass shows its resting state and Tick is not called.</summary>
    protected bool Playing { get; private set; }

    private bool begun;
    private bool seen;
    private Renderer site;

    /// <summary>
    /// Size (m) of what moves, for small things such as people and site vehicles: the animation is on only while something of this size
    /// is large enough on screen, so the range follows the content and the zoom. 0 is motion seen from as far as the building is drawn in detail.
    /// It is independent of the close-up model, whose range is kept small by its assembly cost.
    /// </summary>
    protected virtual float MovingSize => 0f;

    /// <summary>
    /// Probability (0-1) that the animation happens in a turn, for motion that happens only now and then (a match, a rally).
    /// Each turn is drawn from the seed and the turn number, so the answer survives LOD switches, regeneration and reloading the save
    /// without being stored, and never reaches the core. The chance may follow the core's record.
    /// </summary>
    protected virtual float Chance => 1f;

    /// <summary>
    /// Apply everything that does not advance with time: the playing or resting state, and values read from the core's record.
    /// Called when the building is shown (creation, restore from the parked cache), after every synchronization with the core,
    /// and when <see cref="Playing"/> changes.
    /// </summary>
    protected virtual void Refresh() { }

    /// <summary>Advance the motion. Called every frame while playing; skip parts that are off screen.</summary>
    protected abstract void Tick(double clock, float deltaTime);

    /// <summary>
    /// Start the animation. AddComponent enables the component before its fields are set, so call this last when attaching.
    /// The state is applied here even on an inactive object, so the parts are posed from the moment they exist.
    /// </summary>
    protected void Begin(int seed)
    {
        Seed = seed;
        begun = true;
        Apply();
        if (isActiveAndEnabled) shown.Add(this);
    }

    /// <summary>Refresh every shown animation. Call after the city cache synchronizes with the core.</summary>
    public static void RefreshAll()
    {
        foreach (BuildingAnimation animation in shown) animation.Refresh();
    }

    /// <summary>
    /// Random value in [0, 1) fixed by the seed, a cycle number and a salt. Animations draw from this instead of UnityEngine.Random,
    /// so regeneration and LOD switches show the same motion, nothing needs storing, and other effects' random sequences are untouched.
    /// </summary>
    public static float Sample(int seed, long cycle, uint salt)
    {
        unchecked
        {
            uint h = (uint)seed * 747796405u ^ (uint)cycle * 2891336453u ^ salt * 277803737u;
            h = (h ^ (h >> 16)) * 2246822519u;
            h = (h ^ (h >> 13)) * 3266489917u;
            h ^= h >> 16;
            return (h & 0x00ffffffu) / 16777216f;
        }
    }

    private void OnEnable()
    {
        if (!begun) return;
        shown.Add(this);
        Apply();
    }

    private void OnDisable() => shown.Remove(this);

    private void Apply()
    {
        Playing = ShouldPlay();
        Refresh();
    }

    private void Update()
    {
        if (ShouldPlay() != Playing) Apply();
        if (Playing && !TrafficClock.Paused) Tick(Clock, Time.unscaledDeltaTime);
    }

    private bool ShouldPlay()
    {
        if (!GraphicsConfig.BuildingAnimations) return false;
        float size = MovingSize;
        if (size > 0f && !IsSeen(size)) return false;
        float chance = Chance;
        return chance >= 1f || Sample(Seed, Turn, CHANCE_SALT) < chance;
    }

    /// <summary>Whether something of the given size at the nearest point of the site's bounds is large enough on screen.</summary>
    private bool IsSeen(float size)
    {
        if (cameraFrame != Time.frameCount)
        {
            cameraFrame = Time.frameCount;
            Camera cam = Camera.main;
            cameraKnown = cam != null;
            if (cameraKnown)
            {
                cameraPosition = cam.transform.position;
                cameraOrthographic = cam.orthographic;
                cameraTanHalfFov = DrawLodEvaluator.GetTanHalfFov(cam);
            }
        }
        if (!cameraKnown) return seen = false;
        if (site == null) site = GetComponentInParent<Renderer>();
        float distance = cameraOrthographic ? 1f
            : site != null ? Mathf.Sqrt(site.bounds.SqrDistance(cameraPosition)) : Vector3.Distance(transform.position, cameraPosition);
        float ratio = DrawLodEvaluator.ProjectedRatio(size * 0.5f, distance, cameraTanHalfFov);
        return seen = ratio >= (seen ? HIDE_RATIO : SHOW_RATIO);
    }
}
