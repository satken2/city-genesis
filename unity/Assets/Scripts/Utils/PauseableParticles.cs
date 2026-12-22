using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Central pause registry for world-space ParticleSystems (chimney smoke, fire, accident smoke, explosions,
/// rain, snow, and transient effect prefabs). Setting simulationSpeed to 0 freezes existing airborne particles
/// in place without clearing them or disturbing stopped/culling states.
/// </summary>
public static class PauseableParticles
{
    private struct Entry
    {
        public ParticleSystem System;
        public float BaseSpeed;
    }

    private static readonly List<Entry> entries = new();
    private static bool subscribed;

    /// <summary>
    /// Register a ParticleSystem to freeze while TrafficClock.Paused is true.
    /// Call after Play() for prewarmed systems that start immediately, so prewarm populates particles before freezing.
    /// </summary>
    public static void Register(ParticleSystem system)
    {
        if (system == null) return;
        EnsureSubscribed();
        PruneDestroyed();

        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].System == system)
            {
                ApplySpeed(entries[i], TrafficClock.Paused);
                return;
            }
        }

        var entry = new Entry { System = system, BaseSpeed = system.main.simulationSpeed };
        entries.Add(entry);
        if (TrafficClock.Paused) ApplySpeed(entry, true);
    }

    /// <summary>
    /// Start a registered ParticleSystem safely even while paused: briefly restore base speed so prewarm runs
    /// during Play(), then immediately freeze again.
    /// </summary>
    public static void Play(ParticleSystem system)
    {
        if (system == null) return;
        EnsureSubscribed();

        float baseSpeed = 1f;
        bool found = false;
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].System == system)
            {
                baseSpeed = entries[i].BaseSpeed;
                found = true;
                break;
            }
        }
        if (!found)
        {
            // 表示時に初めて再生する火元は、破棄まで Register を通らないことがある。
            PruneDestroyed();
            baseSpeed = system.main.simulationSpeed;
            entries.Add(new Entry { System = system, BaseSpeed = baseSpeed });
        }

        if (TrafficClock.Paused) SetSpeed(system, baseSpeed);
        system.Play();
        if (TrafficClock.Paused) SetSpeed(system, 0f);
    }

    private static void EnsureSubscribed()
    {
        if (subscribed) return;
        subscribed = true;
        TrafficClock.PausedChanged += HandlePausedChanged;
    }

    private static void HandlePausedChanged(bool paused)
    {
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i].System == null)
            {
                entries.RemoveAt(i);
                continue;
            }
            ApplySpeed(entries[i], paused);
        }
    }

    private static void PruneDestroyed()
    {
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i].System == null) entries.RemoveAt(i);
        }
    }

    private static void ApplySpeed(in Entry entry, bool paused)
    {
        SetSpeed(entry.System, paused ? 0f : entry.BaseSpeed);
    }

    private static void SetSpeed(ParticleSystem system, float speed)
    {
        var main = system.main;
        main.simulationSpeed = speed;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        entries.Clear();
        subscribed = false;
    }
}
