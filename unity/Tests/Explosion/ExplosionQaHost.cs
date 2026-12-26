using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Dedicated to the isolated project. Do not connect it to the main IPC or the city's destruction operation.
public class IpcClient : MonoBehaviour
{
    public static IpcClient Instance => null;
    public event Action<float> OnAmbienceVolume;
    public event Action<string> OnEpochFireworks;
    public void EmitEpochFireworksDone(string id) { }
}

public class CameraController : MonoBehaviour
{
    public static CameraController Instance => null;
    public bool TryGetViewCenter(out Vector3 center) { center = default; return false; }
}

public class GameStateManager
{
    public static GameStateManager Instance => null;
    public bool IsWorldVisible => true;
}

public static class InteriorMode { public static bool SuppressesWorldAudio => false; }
public static class WeatherPrecipitation { public static Vector3 WindDirection => Vector3.right; }

public class ExplosionQaHost : MonoBehaviour
{
    private int checks;
    private string root;
    private Camera camera;
    private bool runtimeError;

    private void Check(bool value, string message)
    {
        checks++;
        if (!value) throw new Exception(message);
    }

    private IEnumerator Start()
    {
        root = Path.GetDirectoryName(Application.dataPath);
        Application.logMessageReceived += (message, trace, type) =>
        {
            if (type == LogType.Error || type == LogType.Exception) runtimeError = true;
        };
        var suite = Suite();
        while (true)
        {
            object next;
            try { if (!suite.MoveNext()) break; next = suite.Current; }
            catch (Exception e)
            {
                File.WriteAllText(root + "/result.txt", "FAIL " + e);
                UnityEditor.EditorApplication.Exit(1);
                yield break;
            }
            yield return next;
        }
        File.WriteAllText(root + "/result.txt", $"PASS {checks} checks; captures in Captures");
        UnityEditor.EditorApplication.Exit(0);
    }

    private IEnumerator Suite()
    {
        camera = new GameObject("Camera").AddComponent<Camera>();
        camera.tag = "MainCamera";
        camera.transform.position = new Vector3(24, 25, -34);
        camera.transform.LookAt(new Vector3(0, 12, 0));
        camera.backgroundColor = new Color(0.35f, 0.45f, 0.56f);
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.gameObject.AddComponent<AudioListener>();
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.transform.rotation = Quaternion.Euler(45, -30, 0);
        sun.intensity = 1.5f;
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.transform.localScale = Vector3.one * 10;
        var surface = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        surface.color = new Color(0.26f, 0.3f, 0.23f);
        floor.GetComponent<Renderer>().sharedMaterial = surface;
        const float radius = 6f;
        var rubble = GameObject.CreatePrimitive(PrimitiveType.Cube);
        rubble.transform.position = new Vector3(0, 0.6f, 0);
        rubble.transform.localScale = new Vector3(2 * radius, 1.2f, 2 * radius);
        var concrete = new Material(surface); concrete.color = new Color(0.38f, 0.36f, 0.34f);
        rubble.GetComponent<Renderer>().sharedMaterial = concrete;

        var manager = new GameObject("Effects").AddComponent<VisualEffectManager>();
        manager.SetVolume(0.5f);
        var clip = Resources.Load<AudioClip>("Audio/Effects/building-explosion");
        Check(clip != null && clip.channels == 1 && Mathf.Abs(clip.length - 4.054694f) < 0.01f, "mono audio duration");
        Check(clip.preloadAudioData && clip.loadType == AudioClipLoadType.DecompressOnLoad, "preloaded single shot");
        yield return null;
        Capture("00-site");
        Time.timeScale = 0f;
        manager.PlayExplosion(Vector3.up * rubble.GetComponent<Renderer>().bounds.max.y, radius);
        var particles = manager.GetComponentsInChildren<ParticleSystem>();
        Check(particles.Length == 7, "flash, fire, smoke cap, column, dust, sparks and debris");
        foreach (var ps in particles)
        {
            Check(ps.isPlaying && !ps.main.loop && !ps.main.prewarm && ps.main.useUnscaledTime, "finite unscaled burst");
            Check(ps.GetComponent<Renderer>().sharedMaterial.shader.name == "Custom/FireParticle", "shared production shader");
        }
        CheckBlast(particles, radius, capture: true);
        var source = manager.GetComponentInChildren<AudioSource>();
        Check(source != null && !source.loop && source.spatialBlend == 1f, "single 3D source");
        Check(Mathf.Abs(source.volume - 0.4f) < 0.001f, "master times sfx gain");
        manager.SetVolume(0f);
        Check(source.volume == 0f, "mute applies during playback");
        manager.SetVolume(0.5f);
        yield return new WaitForSecondsRealtime(Mathf.Max(FireEffectFactory.EXPLOSION_SECONDS, clip.length) + 0.5f);
        Check(manager.transform.childCount == 0, "particles and audio cleaned up with timeScale zero");
        foreach (float size in new[] { 2.5f, 35f })
        {
            manager.PlayExplosion(Vector3.zero, size);
            CheckBlast(manager.GetComponentsInChildren<ParticleSystem>(), size, capture: false);
            manager.ClearTransientEffects();
            yield return null;
            Check(manager.transform.childCount == 0, "session reset removes transient effects");
        }
        Check(!runtimeError, "no Unity runtime errors");
        Time.timeScale = 1f;
    }

    private void CheckBlast(ParticleSystem[] systems, float radius, bool capture)
    {
        // シェーダーの初回コンパイルや描画時間に左右されず、同じ瞬間の広がりを比較する。
        uint seed = 321;
        int capacity = 0;
        foreach (var ps in systems)
        {
            ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.randomSeed = seed++;
            capacity = Mathf.Max(capacity, ps.main.maxParticles);
        }
        var samples = new ParticleSystem.Particle[capacity];
        var spread = new Dictionary<string, (float distance, float height, float width)>();
        bool Active(string name) => Array.Exists(systems, ps => ps.name == name && ps.particleCount > 0);
        void Sample(float t)
        {
            foreach (var ps in systems)
            {
                ps.Simulate(t, false, true);
                int count = ps.GetParticles(samples);
                float reach = 0f;
                float distance = 0f, height = 0f;
                var centers = new Bounds(Vector3.zero, Vector3.zero);
                for (int i = 0; i < count; i++)
                {
                    Vector3 p = (samples[i].position + ps.transform.localPosition) / radius;
                    float d = new Vector2(p.x, p.z).magnitude;
                    centers.Encapsulate(p);
                    distance += d;
                    height += p.y;
                    reach = Mathf.Max(reach, d + samples[i].GetCurrentSize(ps) * 0.5f / radius);
                }
                spread[ps.name] = count == 0 ? default : (distance / count, height / count, Mathf.Min(centers.size.x, centers.size.z));
                Check(reach <= (ps.name == "BlastFire" ? 3.25f : 6f), $"{ps.name} reaches {reach} radii at {t}s");
            }
            if (capture) Capture($"blast-{t:0.00}");
        }

        // 粒の膨張と区別するため、爆心からの移動を粒子の中心で測る。長さの単位は建物の底面半径。
        Sample(0.04f);
        Check(Active("BlastFlash"), "initial flash");
        float start = spread["BlastFire"].distance;
        Check(Active("BlastFire") && start < 0.4f, "flames originate at the center");
        Sample(0.1f);
        Sample(0.2f);
        Check(spread["BlastFire"].distance > start + 0.45f, "rapid outward flame motion");
        Check(spread["BlastDust"].distance > 1f && spread["BlastDust"].height < 0.3f, "low dust front");
        Check(spread["BlastSparks"].distance > 1f && spread["BlastDebris"].distance > 0.6f, "fragments fly outward");
        Sample(0.36f);
        Check(spread["BlastFire"].width >= 2f, "flames span the footprint");
        Check(Active("BlastFire") && Active("BlastSmoke") && Active("BlastDust"), "fire blends into smoke and dust");
        Check(Active("BlastSparks") && Active("BlastDebris"), "flying fragments");
        Sample(0.65f);
        Sample(1.2f);
        Check(!Active("BlastFire") && Active("BlastSmoke"), "flames end before smoke");
        var cap = spread["BlastSmoke"];
        var column = spread["BlastColumn"];
        Check(cap.height > 2f && cap.width > 3f, "smoke rises and spreads past the fire");
        Check(column.height > 0f && column.height < cap.height && column.width < cap.width * 0.5f, "narrow trailing column");
        Sample(2f);
        Sample(3.5f);
        Sample(FireEffectFactory.EXPLOSION_SECONDS);
        Check(Array.TrueForAll(systems, ps => ps.particleCount == 0), "no particles cut off at cleanup");
    }

    private void Capture(string name)
    {
        var target = RenderTexture.GetTemporary(960, 640, 24);
        camera.targetTexture = target;
        camera.Render();
        RenderTexture.active = target;
        var image = new Texture2D(960, 640, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, 960, 640), 0, 0);
        image.Apply();
        File.WriteAllBytes(root + "/Captures/" + name + ".png", image.EncodeToPNG());
        RenderTexture.active = null;
        camera.targetTexture = null;
        RenderTexture.ReleaseTemporary(target);
        Destroy(image);
    }
}
