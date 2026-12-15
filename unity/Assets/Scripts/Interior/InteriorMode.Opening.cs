using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// 初回起動の導入で、メインメニューの市長室を映画のように見せる部分。上下の黒帯、場面ごとのカメラのカット、
/// 被写界深度を受け持つ。どの場面をいつ映すかは Tauri が決め、字幕も Tauri が描く。
/// </summary>
public sealed partial class InteriorMode
{
    // 帯は上下とも画面の高さのこの比。Tauri の字幕ウィンドウ(opening.rs の placement、web/shell の openingPlacement)を同じ比で下の帯に重ねる。
    private const float CinemaBarRatio = 0.125f;
    private const float CutFadeOutDuration = 0.6f;
    private const float CutFadeInDuration = 1.0f;
    // 連続カットの終端で減速と重ねる暗転時間。フェードインと対称にして、動きながら暗転して止まるようにする。
    private const float CutMoveFadeOutDuration = 1.0f;
    private const float CinemaBarRetractDuration = 0.9f;
    private const float OpeningFocalLength = 50f;
    private const float OpeningAperture = 4f;
    private const string OpeningDepthOfFieldProfileResource = "Interior/OpeningDepthOfFieldProfile";

    // 座標は市長室のローカル。+Z が窓、-X が左の壁。
    private static readonly Vector3 OpeningLogoCenter = new Vector3(0f, 2.16f, 2.43f);
    private static readonly Vector3 OpeningNameplate = new Vector3(.58f, .85f, .15f);

    // 盾の原点は背面の中心。ピントは大理石の仕上げ面から手前に出た街並みに合わせる。
    private static readonly Vector3 OpeningBackWallTrophy = new Vector3(-.6f, 1.85f, -3.083f);
    private static readonly Vector3 OpeningSkyline = OpeningBackWallTrophy + Vector3.forward * .14f;

    // 場面 1 以降。場面 0 は暗転のまま歓迎の字幕だけを出す。Tauri の字幕の場面(OpeningCaption.tsx)と数を揃える。
    // 場面 2 の右壁は中央の地図(Z=-0.92..+0.52)を外し、扉側(Z=-1.86..-2.66)へ寄った3列のプレートを左から右へ映す。
    private static readonly OpeningScene[] OpeningScenes =
    {
        new OpeningScene(captionAfterCuts: true,
            new OpeningCut(new Vector3(0f, 2.16f, .45f), new Vector3(.45f, .88f, -.55f),
                OpeningLogoCenter, new Vector3(.2f, 1.5f, 2.43f), 6f, moveDelay: CutFadeInDuration,
                focusFrom: OpeningLogoCenter, focusTo: OpeningNameplate)),
        new OpeningScene(captionAfterCuts: false,
            new OpeningCut(new Vector3(-2.62f, 2.55f, 1.95f), new Vector3(-2.62f, 1.05f, 1.95f),
                new Vector3(-3.4f, 2.4f, 2.15f), new Vector3(-3.4f, .92f, 2.15f), 6f),
            new OpeningCut(new Vector3(2.57f, 1.66f, -1.72f), new Vector3(2.57f, 1.66f, -2.60f),
                new Vector3(3.72f, 1.66f, -1.95f), new Vector3(3.72f, 1.66f, -2.60f), 5f),
            new OpeningCut(new Vector3(-1.99f, 1.66f, -2.6f), new Vector3(-1.99f, 1.66f, -.7f),
                new Vector3(-3.19f, 1.62f, -2.6f), new Vector3(-3.19f, 1.62f, -.7f), 6f)),
        new OpeningScene(captionAfterCuts: false,
            new OpeningCut(new Vector3(OpeningBackWallTrophy.x, 1.75f, -1.6f), new Vector3(OpeningBackWallTrophy.x, 1.6f, -.3f),
                OpeningBackWallTrophy, OpeningBackWallTrophy - Vector3.up * .05f, 7f,
                focusFrom: OpeningSkyline, focusTo: OpeningSkyline)),
    };

    public static int OpeningLastStage => OpeningScenes.Length;

    private RectTransform cinemaBarTop;
    private RectTransform cinemaBarBottom;
    private float cinemaBarsShown;
    private Volume openingVolume;
    private DepthOfField openingFocus;
    private GameObject openingTrophy;

    /// <summary>暗転からのフェードインと、始点から終点へのカメラの移動。ピントの位置を省くと注視点に合わせる。</summary>
    private readonly struct OpeningCut
    {
        public readonly Vector3 EyeFrom, EyeTo, LookFrom, LookTo, FocusFrom, FocusTo;
        public readonly float MoveDelay, MoveDuration;

        public OpeningCut(Vector3 eyeFrom, Vector3 eyeTo, Vector3 lookFrom, Vector3 lookTo, float moveDuration,
            float moveDelay = 0f, Vector3? focusFrom = null, Vector3? focusTo = null)
        {
            EyeFrom = eyeFrom;
            EyeTo = eyeTo;
            LookFrom = lookFrom;
            LookTo = lookTo;
            FocusFrom = focusFrom ?? lookFrom;
            FocusTo = focusTo ?? lookTo;
            MoveDelay = moveDelay;
            MoveDuration = moveDuration;
        }
    }

    private readonly struct OpeningScene
    {
        public readonly OpeningCut[] Cuts;
        public readonly bool CaptionAfterCuts; // true はカメラが止まってから字幕を出す。false は最初のカットと同時に出す。

        public OpeningScene(bool captionAfterCuts, params OpeningCut[] cuts)
        {
            Cuts = cuts;
            CaptionAfterCuts = captionAfterCuts;
        }
    }

    private bool OpeningCancelled(int gen) =>
        gen != openingGeneration || (GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted());

    private bool OpeningSceneCancelled(int sceneGen) =>
        sceneGen != openingSceneGeneration || (GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted());

    /// <summary>0→1 の進み具合を滑らかに加減速させて毎フレーム渡す。導入が取り消されたらそこで止める。</summary>
    private IEnumerator OpeningTween(float duration, int gen, Action<float> apply) =>
        OpeningTween(duration, () => OpeningCancelled(gen), apply);

    private IEnumerator OpeningTween(float duration, Func<bool> cancelled, Action<float> apply)
    {
        float elapsed = 0f;
        while (elapsed < duration && !cancelled())
        {
            elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            apply(SmoothStep01(elapsed / duration));
            yield return null;
        }
    }

    /// <summary>カットを順に映す。連続カット間は終端の減速と重ねて暗転し、最終カットは映し終えた構図のまま次の場面を待つ。</summary>
    private IEnumerator PlayOpeningScene(OpeningScene scene, int sceneGen, Action captionReady, Action cutsFinished)
    {
        Func<bool> cancelled = () => OpeningSceneCancelled(sceneGen);
        for (int i = 0; i < scene.Cuts.Length; i++)
        {
            OpeningCut cut = scene.Cuts[i];
            float from = fadeOverlay != null ? fadeOverlay.alpha : 1f;
            if (from < 1f) yield return OpeningTween(CutFadeOutDuration, cancelled, t => SetFadeAlpha(Mathf.Lerp(from, 1f, t)));
            if (cancelled())
            {
                FinishOpeningScene(sceneGen);
                yield break;
            }
            SetFadeAlpha(1f);
            if (openingSceneStage == OpeningLastStage && i == 0) MountOpeningTrophy();
            ApplyOpeningCut(cut, 0f);
            if (i == 0 && !scene.CaptionAfterCuts) captionReady();

            bool fadeOutAtEnd = i + 1 < scene.Cuts.Length;
            float total = cut.MoveDelay + cut.MoveDuration;
            float elapsed = 0f;
            while (elapsed < total)
            {
                if (cancelled())
                {
                    FinishOpeningScene(sceneGen);
                    yield break;
                }
                elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                float fadeInAlpha = 1f - SmoothStep01(elapsed / CutFadeInDuration);
                float fadeOutAlpha = fadeOutAtEnd
                    ? SmoothStep01((elapsed - (total - CutMoveFadeOutDuration)) / CutMoveFadeOutDuration)
                    : 0f;
                SetFadeAlpha(Mathf.Max(fadeInAlpha, fadeOutAlpha));
                ApplyOpeningCut(cut, EvaluateOpeningCutProgress(cut, elapsed));
                yield return null;
            }
            if (fadeOutAtEnd) SetFadeAlpha(1f);
        }
        FinishOpeningScene(sceneGen);
        if (scene.CaptionAfterCuts) captionReady();
        else cutsFinished?.Invoke();
    }

    // 暗転明けと同時に動き出すカットは、フェードインに合わせて巡航速度まで加速し、終端も減速しながら止める。
    private static float EvaluateOpeningCutProgress(OpeningCut cut, float elapsed)
    {
        float moveElapsed = elapsed - cut.MoveDelay;
        if (cut.MoveDelay > 0f) return SmoothStep01(moveElapsed / cut.MoveDuration);
        return TrapezoidProgress(moveElapsed, cut.MoveDuration, CutFadeInDuration, CutMoveFadeOutDuration);
    }

    private static float TrapezoidProgress(float elapsed, float duration, float easeIn, float easeOut)
    {
        if (duration <= 0f) return 1f;
        float t = Mathf.Clamp(elapsed, 0f, duration);
        float a = Mathf.Clamp(easeIn, 0f, duration * 0.5f);
        float d = Mathf.Clamp(easeOut, 0f, duration * 0.5f);
        float cruising = duration - 0.5f * (a + d);
        if (t < a) return (0.5f * t * t / a) / cruising;
        if (t > duration - d)
        {
            float r = duration - t;
            return 1f - (0.5f * r * r / d) / cruising;
        }
        return (t - 0.5f * a) / cruising;
    }

    private void FinishOpeningScene(int sceneGen)
    {
        if (sceneGen != openingSceneGeneration) return;
        openingSceneCoroutine = null;
        openingSceneStage = 0;
    }

    /// <summary>最後の場面から暗転し、既定の構図でフェードインしてから帯を外す。</summary>
    private IEnumerator EndOpeningScenes(int gen)
    {
        float from = fadeOverlay != null ? fadeOverlay.alpha : 1f;
        if (from < 1f) yield return OpeningTween(CutFadeOutDuration, gen, t => SetFadeAlpha(Mathf.Lerp(from, 1f, t)));
        if (OpeningCancelled(gen)) yield break;
        SetFadeAlpha(1f);
        SetOpeningFocus(false);
        ShowAllTrophies(false);
        ResetCameraPoseToViewConfig();
        yield return OpeningTween(OpeningFadeInDuration, gen, t => SetFadeAlpha(1f - t));
        if (OpeningCancelled(gen)) yield break;
        SetFadeAlpha(0f);
        yield return OpeningTween(CinemaBarRetractDuration, gen, t => SetCinemaBars(1f - t));
    }

    private void ApplyOpeningCut(OpeningCut cut, float t)
    {
        Camera viewCam = ActiveViewCamera;
        if (viewCam == null || roomRoot == null) return;
        Transform room = roomRoot.transform;
        Vector3 eye = Vector3.Lerp(cut.EyeFrom, cut.EyeTo, t);
        Vector3 eyeWorld = room.TransformPoint(eye);
        Vector3 lookWorld = room.TransformPoint(Vector3.Lerp(cut.LookFrom, cut.LookTo, t));
        viewCam.transform.SetPositionAndRotation(eyeWorld, Quaternion.LookRotation(lookWorld - eyeWorld, room.up));
        if (openingFocus != null)
            openingFocus.focusDistance.value = Vector3.Distance(eye, Vector3.Lerp(cut.FocusFrom, cut.FocusTo, t));
    }

    private void ShowAllTrophies(bool show)
    {
        (activeBuilder as MayorOfficeBuilder)?.ShowAllTrophies(show);
        if (!show && openingTrophy != null)
        {
            Destroy(openingTrophy);
            openingTrophy = null;
        }
    }

    // 称号の盾は導入映像の小道具。個々の実績とは独立し、背面を映す間だけ展示灯と一緒に置く。
    private void MountOpeningTrophy()
    {
        if (openingTrophy != null || roomRoot == null) return;
        openingTrophy = MayorOfficeBuilder.InstantiatePart("award_super_mayor", roomRoot.transform,
            OpeningBackWallTrophy, Quaternion.Euler(0f, 180f, 0f));
        if (openingTrophy == null) return;
        ApplyInteriorRenderingToSubtree(openingTrophy);

        var lamp = new Vector3(-.64f, .91f, -1.10f);
        var light = CreateRoomSpotLight(openingTrophy.transform, "AwardLight", lamp,
            Quaternion.LookRotation(Vector3.back * .14f - lamp),
            new Color(1f, .92f, .78f), intensity: 3.4f, range: 3f, spotAngle: 65f, innerSpotAngle: 38f);
        light.GetUniversalAdditionalLightData().renderingLayers = InteriorLightLayer;
    }

    /// <summary>上下の黒帯を出す割合(0 で無し、1 で全部)。暗転幕のすぐ下に描く。</summary>
    private void SetCinemaBars(float shown)
    {
        cinemaBarsShown = shown;
        if (cinemaBarTop == null)
        {
            if (shown <= 0f) return;
            var root = new GameObject("OpeningCinemaBars", typeof(RectTransform), typeof(Canvas));
            root.transform.SetParent(transform, false);
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue - 2;
            cinemaBarTop = CreateCinemaBar(root.transform);
            cinemaBarBottom = CreateCinemaBar(root.transform);
        }
        float height = CinemaBarRatio * shown;
        cinemaBarTop.anchorMin = new Vector2(0f, 1f - height);
        cinemaBarTop.anchorMax = Vector2.one;
        cinemaBarBottom.anchorMin = Vector2.zero;
        cinemaBarBottom.anchorMax = new Vector2(1f, height);
        cinemaBarTop.parent.gameObject.SetActive(shown > 0f);
    }

    private static RectTransform CreateCinemaBar(Transform parent)
    {
        var image = new GameObject("Bar", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.color = Color.black;
        image.raycastTarget = false;
        image.rectTransform.offsetMin = Vector2.zero;
        image.rectTransform.offsetMax = Vector2.zero;
        return image.rectTransform;
    }

    private void SetOpeningFocus(bool on)
    {
        if (openingVolume == null)
        {
            if (!on) return;
            // 室内カメラの Volume のレイヤー(Default)に置く全体の Volume。
            // URP のビルド時シェーダー除外で BokehDepthOfField が落ちないよう、Bokeh を有効にした
            // VolumeProfile アセットを原本に持ち、実行時は Volume.profile の複製を書き換える。
            var go = new GameObject("OpeningDepthOfField");
            go.transform.SetParent(transform, false);
            openingVolume = go.AddComponent<Volume>();
            openingVolume.isGlobal = true;
            openingVolume.priority = 100f;
            openingVolume.sharedProfile = Resources.Load<VolumeProfile>(OpeningDepthOfFieldProfileResource);
            VolumeProfile profile = openingVolume.profile;
            if (!profile.TryGet(out openingFocus)) openingFocus = profile.Add<DepthOfField>();
            openingFocus.mode.Override(DepthOfFieldMode.Bokeh);
            openingFocus.focusDistance.Override(10f);
            openingFocus.focalLength.Override(OpeningFocalLength);
            openingFocus.aperture.Override(OpeningAperture);
        }
        openingVolume.enabled = on;
    }

    private void DisposeOpeningScenes()
    {
        openingFocus = null;
        if (openingVolume == null || !openingVolume.HasInstantiatedProfile()) return;
        VolumeProfile profile = openingVolume.profile;
        openingVolume.profile = null;
        if (profile == null) return;
        foreach (VolumeComponent component in profile.components)
            if (component != null) Destroy(component);
        Destroy(profile);
    }
}
