using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 建物の描画物の差し替え。詳細を表示中の建物を作り直したときは、新しい物の外構(<see cref="BuildingExteriorRenderer"/>)が
/// 揃うまで古い物を表示し続け、揃った時点で入れ替える。遠景の箱から詳細にするときと新しく出す建物は、失う見た目が無いので本体から順に出す。
/// グラフィック設定 <see cref="GraphicsConfig.BuildingFade"/> が有効なら、入れ替えと新しく出す部品を網点で徐々に出し、古い物を同じ網点で消す
/// (Assets/Shaders/RendererFade.hlsl。対応していないシェーダーの面は、網点の終わりに切り替わる)。
/// 持ち主の描画物が退避・破棄されたら、残っていた古い物は破棄する(都市の切り替え中に退避先へ戻さないため)。
/// </summary>
public sealed class BuildingPresentation : MonoBehaviour
{
    private const float FadeSeconds = 0.4f;
    private const uint Fading = 0x200, Outgoing = 0x100;

    private static readonly HashSet<BuildingPresentation> fading = new HashSet<BuildingPresentation>();
    private static readonly List<BuildingPresentation> tickScratch = new List<BuildingPresentation>();
    internal static bool IsFading => fading.Count > 0;
    private static BuildingPresentationHost host;

    private GameObject fallback;
    private RenderObjectCache cache;
    private bool pending;
    private float start;
    private uint applied;
    private readonly Dictionary<Renderer, bool> hidden = new Dictionary<Renderer, bool>();
    private readonly List<MeshRenderer> incoming = new List<MeshRenderer>();
    private readonly List<MeshRenderer> outgoing = new List<MeshRenderer>();

    /// <summary>go か親の建物が、外構が揃うのを待って隠れているか。</summary>
    public static bool IsPending(GameObject go)
    {
        for (Transform t = go.transform; t != null; t = t.parent)
            if (t.TryGetComponent(out BuildingPresentation state) && state.pending) return true;
        return false;
    }

    /// <summary>実際に見えている描画物。差し替えの準備中は、まだ表示している古い物。</summary>
    public static GameObject Displayed(GameObject go)
        => go != null && go.TryGetComponent(out BuildingPresentation state) && state.pending && state.fallback != null ? state.fallback : go;

    /// <summary>
    /// next を建物の描画物にする。previous はそれまでの描画物(無ければ null)で、入れ替えが済んだら cache へ退避する。
    /// previous がまだ外構を待って隠れていたなら、その前から見えている物を引き継ぐ。
    /// </summary>
    public static void Replace(GameObject next, GameObject previous, RenderObjectCache cache)
    {
        if (next == null || next == previous) return;
        GameObject visible = previous;
        if (previous != null && previous.TryGetComponent(out BuildingPresentation prior))
        {
            if (prior.pending) visible = prior.TakeFallback();
            else prior.Complete();
        }
        if (previous != null && previous != visible) cache.Park(previous);
        if (visible != null && !visible.activeInHierarchy)
        {
            cache.Park(visible);
            visible = null;
        }

        var state = Ensure(next);
        state.Complete();
        state.cache = cache;
        state.fallback = visible;
        state.pending = visible != null && visible.TryGetComponent(out ObjectIdInfo shown) && !shown.isFarObject
            && next.TryGetComponent(out BuildingExteriorRenderer exterior) && !exterior.IsComplete;
        if (!state.pending)
        {
            state.Commit();
            return;
        }
        state.Hide(next);
        next.GetComponent<BuildingExteriorRenderer>().Await();
        InstancedPartMember.RefreshObject(next);
    }

    /// <summary>外構が揃った建物を入れ替える。</summary>
    public static void OnExteriorComplete(GameObject owner)
    {
        if (owner.TryGetComponent(out BuildingPresentation state) && state.pending) state.Commit();
    }

    /// <summary>外構の仕事が後から足した部品を出す。持ち主が入れ替えを待っている間は一緒に隠す。</summary>
    public static void ShowPart(GameObject part)
    {
        Transform parent = part.transform.parent;
        var owner = parent != null ? parent.GetComponentInParent<BuildingPresentation>() : null;
        if (owner != null && owner.pending)
        {
            owner.Hide(part);
            return;
        }
        Ensure(part).Commit();
    }

    private static BuildingPresentation Ensure(GameObject go) =>
        go.TryGetComponent(out BuildingPresentation state) ? state : go.AddComponent<BuildingPresentation>();

    private GameObject TakeFallback()
    {
        var result = fallback;
        fallback = null;
        return result;
    }

    private void Hide(GameObject target)
    {
        foreach (var renderer in target.GetComponentsInChildren<Renderer>(true))
        {
            if (!hidden.ContainsKey(renderer)) hidden.Add(renderer, renderer.forceRenderingOff);
            renderer.forceRenderingOff = true;
        }
    }

    private void RestoreHidden()
    {
        foreach (var item in hidden)
            if (item.Key != null) item.Key.forceRenderingOff = item.Value;
        hidden.Clear();
    }

    private void Commit()
    {
        pending = false;
        RestoreHidden();
        InstancedPartMember.RefreshObject(gameObject);
        if (!GraphicsConfig.BuildingFade)
        {
            Complete();
            return;
        }
        GetComponentsInChildren(true, incoming);
        if (fallback != null) fallback.GetComponentsInChildren(true, outgoing);
        start = Time.unscaledTime;
        applied = uint.MaxValue;
        fading.Add(this);
        if (host == null)
        {
            var go = new GameObject("BuildingPresentation");
            if (Application.isPlaying) DontDestroyOnLoad(go);
            host = go.AddComponent<BuildingPresentationHost>();
        }
        Apply(0);
    }

    private void Apply(uint level)
    {
        if (level == applied) return;
        applied = level;
        SetValue(incoming, Fading | level);
        SetValue(outgoing, Fading | Outgoing | level);
    }

    private static void SetValue(List<MeshRenderer> renderers, uint value)
    {
        foreach (var renderer in renderers)
            if (renderer != null) renderer.SetShaderUserValue(value);
    }

    /// <summary>網点をやめて通常の描画に戻し、古い物を退避する。</summary>
    private void Complete()
    {
        fading.Remove(this);
        SetValue(incoming, 0);
        SetValue(outgoing, 0);
        incoming.Clear();
        outgoing.Clear();
        var old = TakeFallback();
        if (old != null) cache.Park(old);
    }

    internal static void Tick()
    {
        if (fading.Count == 0) return;
        tickScratch.AddRange(fading);
        float now = Time.unscaledTime;
        foreach (var state in tickScratch)
        {
            float t = (now - state.start) / FadeSeconds;
            if (t >= 1f || !GraphicsConfig.BuildingFade) state.Complete();
            else state.Apply((uint)Mathf.Min(255f, t * 256f));
        }
        tickScratch.Clear();
    }

    private void OnDisable()
    {
        pending = false;
        RestoreHidden();
        fading.Remove(this);
        SetValue(incoming, 0);
        incoming.Clear();
        outgoing.Clear();
        var old = TakeFallback();
        if (old == null) return;
        old.SetActive(false);
        Destroy(old);
    }
}

/// <summary>網点の段階を進める共通のホスト。最初の入れ替えで作る。</summary>
internal sealed class BuildingPresentationHost : MonoBehaviour
{
    private void Update() => BuildingPresentation.Tick();
}
