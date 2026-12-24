using UnityEngine;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// Singleton playing visual particle effects and 3D sound effects when building or road statuses change.
/// Created by AppRoot.
/// Subscribe to settings master x sfx volume via ambience:volume; remain silent until received.
/// エポックで実績を解除したときの花火もここで打ち上げる。
/// </summary>
public class VisualEffectManager : MonoBehaviour
{
    public static VisualEffectManager Instance { get; private set; }

    [Header("建設完了エフェクト設定")]
    [Tooltip("完成時に再生するパーティクルプレハブ")]
    public GameObject constructionCompleteParticlePrefab;
    [Tooltip("完成時に再生する効果音。未設定なら Resources/Audio/Effects/construction-complete を探す")]
    public AudioClip constructionCompleteSound;

    [Header("解体・倒壊エフェクト設定")]
    [Tooltip("解体・倒壊時に再生するパーティクルプレハブ")]
    public GameObject demolitionParticlePrefab;
    [Tooltip("解体・倒壊時に再生する効果音。未設定なら Resources/Audio/Effects/demolition を探す")]
    public AudioClip demolitionSound;

    [Header("3Dオーディオ設定")]
    [Tooltip("設定音量(master×sfx)に掛ける基準ゲイン")]
    [Range(0f, 1f)] public float soundVolume = 0.8f;
    [Tooltip("3Dサウンドが減衰を開始する距離")]
    public float audioMinDistance = 10f;
    [Tooltip("3Dサウンドが全く聞こえなくなる距離")]
    public float audioMaxDistance = 100f;

    private IpcClient ipc;
    private float settingsVolume;
    private AudioClip explosionSound;
    private AudioClip achievementCheer;
    private AudioClip fireworkBurst;
    private readonly List<AudioSource> activeSounds = new List<AudioSource>();
    // AppRoot also contains children of other components, such as ambience and weather, so clear only children created here.
    private readonly List<GameObject> ownedEffects = new List<GameObject>();

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
        if (constructionCompleteSound == null) constructionCompleteSound = Resources.Load<AudioClip>("Audio/Effects/construction-complete");
        if (demolitionSound == null) demolitionSound = Resources.Load<AudioClip>("Audio/Effects/demolition");
        explosionSound = Resources.Load<AudioClip>("Audio/Effects/building-explosion");
        achievementCheer = Resources.Load<AudioClip>("Audio/Effects/achievement-cheer");
        fireworkBurst = Resources.Load<AudioClip>("Audio/Effects/firework-burst");
    }

    private void Update()
    {
        // IpcClient may be replaced after Unity restart or late startup, so compare its reference each frame as CameraAmbience does.
        if (ipc == IpcClient.Instance) return;
        Unsubscribe();
        ipc = IpcClient.Instance;
        if (ipc == null) return;
        ipc.OnAmbienceVolume += SetVolume;
        ipc.OnEpochFireworks += PlayEpochFireworks;
    }

    private void Unsubscribe()
    {
        if (ipc == null) return;
        ipc.OnAmbienceVolume -= SetVolume;
        ipc.OnEpochFireworks -= PlayEpochFireworks;
    }

    public void SetVolume(float value)
    {
        settingsVolume = float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Clamp01(value);
        activeSounds.RemoveAll(source => source == null);
        foreach (var source in activeSounds) source.volume = soundVolume * settingsVolume;
    }

    private void OnDestroy()
    {
        Unsubscribe();
        if (Instance == this) Instance = null;
    }

    /// <summary>
    /// Play the construction-completion effect.
    /// </summary>
    public void PlayConstructionComplete(Vector3 position)
    {
        SpawnParticle(constructionCompleteParticlePrefab, position);
        Play3DSound(constructionCompleteSound, position);
    }

    /// <summary>
    /// Play the demolition or collapse effect.
    /// </summary>
    public void PlayDemolition(Vector3 position)
    {
        SpawnParticle(demolitionParticlePrefab, position);
        Play3DSound(demolitionSound, position);
    }

    /// <summary>Used only for player-triggered blasting, never ordinary demolition or collapsed objects encountered on load.</summary>
    public void PlayExplosion(Vector3 position, float radius)
    {
        // Parent to this manager; a building child would lose its lingering effect when replaced by rubble or evicted by LOD.
        var effect = FireEffectFactory.CreateExplosion(radius, transform);
        Track(effect);
        effect.transform.position = position;
        StartCoroutine(DestroyAfterWorldSeconds(effect, FireEffectFactory.EXPLOSION_SECONDS));
        // Keep sound audible from the overview camera but silent on the opposite side of the city.
        Play3DSound(explosionSound, position, 80f, 1800f);
    }

    /// <summary>
    /// 画面中央の地面を中心に花火を打ち上げ、FIREWORKS_SECONDS 後に UI へ返す。UIはその後に実績を表示する。
    /// 地面が画面中央に無いときは打ち上げずに同じ時間で返す。
    /// </summary>
    private void PlayEpochFireworks(string id)
    {
        var view = CameraController.Instance;
        if (view != null && view.TryGetViewCenter(out Vector3 center))
        {
            var effect = new GameObject("Fireworks");
            effect.transform.SetParent(transform, false);
            Track(effect);
            effect.transform.position = center;
            PlayAchievementCheer();
            StartCoroutine(FireEffectFactory.PlayFireworks(view.GetComponent<Camera>(), effect.transform,
                (flight, pan) => ScheduleFireworkBurst(effect, flight, pan)));
            StartCoroutine(DestroyAfterRealtime(effect, FireEffectFactory.FIREWORKS_LIFETIME_SECONDS));
        }
        StartCoroutine(AnswerFireworks(id));
    }

    // 歓声は実績ウィンドウが出てからもフェードが続くため、花火とは別に寿命を管理する。
    private void PlayAchievementCheer()
    {
        if (achievementCheer == null || settingsVolume <= 0f) return;
        var crowd = new GameObject("AchievementCheer");
        crowd.transform.SetParent(transform, false);
        Track(crowd);
        AddSound(crowd, achievementCheer).Play();
        StartCoroutine(DestroyAfterRealtime(crowd, achievementCheer.length + 0.1f));
    }

    // カメラの高度で音量が変わらないよう、玉が開くまでの時間と画面上の左右の位置を使って 2D で鳴らす。
    private void ScheduleFireworkBurst(GameObject effect, float flight, float pan)
    {
        if (fireworkBurst == null || settingsVolume <= 0f) return;
        var source = AddSound(effect, fireworkBurst);
        source.panStereo = pan;
        source.pitch = Random.Range(0.88f, 1.12f);
        source.PlayDelayed(flight);
    }

    private IEnumerator AnswerFireworks(string id)
    {
        yield return new WaitForSecondsRealtime(FireEffectFactory.FIREWORKS_SECONDS);
        ipc?.EmitEpochFireworksDone(id);
    }

    public void ClearTransientEffects()
    {
        StopAllCoroutines();
        foreach (var effect in ownedEffects)
        {
            if (effect == null) continue;
            effect.SetActive(false);
            Destroy(effect);
        }
        ownedEffects.Clear();
        activeSounds.Clear();
    }

    private void Track(GameObject effect)
    {
        ownedEffects.RemoveAll(owned => owned == null);
        ownedEffects.Add(effect);
    }

    private IEnumerator DestroyAfterRealtime(GameObject target, float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        if (target != null) Destroy(target);
        activeSounds.RemoveAll(source => source == null);
    }

    /// <summary>Advance destruction countdown on the pauseable world clock so frozen particles do not vanish mid-pause.</summary>
    private IEnumerator DestroyAfterWorldSeconds(GameObject target, float seconds)
    {
        float elapsed = 0f;
        while (elapsed < seconds)
        {
            yield return null;
            if (target == null) yield break;
            elapsed += Time.unscaledDeltaTime * TrafficClock.Scale;
        }
        if (target != null) Destroy(target);
    }

    /// <summary>
    /// Instantiate the specified prefab and destroy it automatically after playback.
    /// </summary>
    private void SpawnParticle(GameObject prefab, Vector3 position)
    {
        if (prefab == null) return;

        // Raise particles slightly along Y, e.g. +0.5m, to keep them out of the ground.
        Vector3 spawnPos = position + new Vector3(0f, 0.5f, 0f);
        GameObject particleObj = Instantiate(prefab, spawnPos, Quaternion.identity);
        particleObj.transform.SetParent(transform, true);
        Track(particleObj);

        ParticleSystem[] systems = particleObj.GetComponentsInChildren<ParticleSystem>(true);
        foreach (ParticleSystem system in systems) PauseableParticles.Register(system);

        ParticleSystem ps = particleObj.GetComponent<ParticleSystem>();
        if (ps != null)
        {
            // Schedule destruction based on the particle system's duration.
            var main = ps.main;
            float duration = main.duration + main.startLifetime.constantMax;
            StartCoroutine(DestroyAfterWorldSeconds(particleObj, duration));
        }
        else
        {
            // If no ParticleSystem exists, destroy after a fixed 5 seconds.
            StartCoroutine(DestroyAfterWorldSeconds(particleObj, 5f));
        }
    }

    private AudioSource AddSound(GameObject owner, AudioClip clip)
    {
        var source = owner.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.clip = clip;
        source.volume = soundVolume * settingsVolume;
        activeSounds.Add(source);
        return source;
    }

    /// <summary>
    /// Play a sound effect at the specified 3D position with attenuation settings.
    /// </summary>
    private void Play3DSound(AudioClip clip, Vector3 position, float minDistance = -1f, float maxDistance = -1f)
    {
        if (clip == null || settingsVolume <= 0f) return;
        if (GameStateManager.Instance != null && !GameStateManager.Instance.IsWorldVisible) return;
        if (InteriorMode.SuppressesWorldAudio) return;

        GameObject audioObj = new GameObject("3D_Sound_Effect");
        audioObj.transform.SetParent(transform, false);
        Track(audioObj);
        audioObj.transform.position = position;

        AudioSource source = AddSound(audioObj, clip);

        // 3D audio settings.
        source.spatialBlend = 1.0f; // Fully 3D sound.
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = minDistance > 0f ? minDistance : audioMinDistance;
        source.maxDistance = maxDistance > 0f ? maxDistance : audioMaxDistance;
        if (maxDistance > 0f)
        {
            source.rolloffMode = AudioRolloffMode.Custom;
            source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(
                new Keyframe(0f, 1f), new Keyframe(0.15f, 0.8f), new Keyframe(0.5f, 0.25f), new Keyframe(1f, 0f)));
        }
        source.dopplerLevel = 0f; // Prevent pitch changes from rapid camera movement.

        source.Play();

        // Destroy the object after the clip finishes.
        StartCoroutine(DestroyAfterRealtime(audioObj, clip.length + 0.1f));
    }
}
