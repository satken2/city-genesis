using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 道路の事故リスク色分け（VisualModePath.ACCIDENT_RISK）用のデータ取得・キャッシュ。
/// 通常表示や /paths/sync の負荷を増やさないよう、事故リスク色分けが有効な間だけ
/// GET /paths/accident-risk を取得し、VisualPathStats へ 0〜1 の正規化リスクを渡す。
/// </summary>
public class AccidentRiskOverlay : MonoBehaviour
{
    public static AccidentRiskOverlay Instance { get; private set; }

    private bool active;
    private bool loaded;
    private int requestSerial;
    private readonly Dictionary<int, float> risks = new Dictionary<int, float>();

    /// <summary>シーン配置なしで常駐オブジェクトを1つだけ生成する。</summary>
    public static void Ensure()
    {
        if (Instance != null) return;
        var go = new GameObject("AccidentRiskOverlay");
        DontDestroyOnLoad(go);
        go.AddComponent<AccidentRiskOverlay>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>取得済みの正規化事故リスク（0〜1）を返す。未取得または対象外の道路は false。</summary>
    public static bool TryGetRisk(int pathId, out float risk)
    {
        risk = 0f;
        var overlay = Instance;
        if (overlay == null || !overlay.active || !overlay.loaded) return false;
        return overlay.risks.TryGetValue(pathId, out risk);
    }

    /// <summary>事故リスク色分けの有効/無効を切り替える。有効化時は最新値を取得する。</summary>
    public void SetActive(bool isActive)
    {
        if (!isActive)
        {
            active = false;
            requestSerial++;
            return;
        }
        active = true;
        Refresh();
    }

    /// <summary>表示中であればコアから最新の事故リスクを再取得し、道路と交差点を再着色する。</summary>
    public void Refresh()
    {
        if (!active) return;
        int serial = ++requestSerial;
        StartCoroutine(ApiClient.GetBulk<AccidentRiskResponse>(
            "/paths/accident-risk",
            response =>
            {
                if (!active || serial != requestSerial) return;
                Apply(response);
            },
            error => Debug.LogError($"AccidentRiskOverlay: 事故リスクの取得に失敗しました ({error})"),
            "AccidentRiskOverlay"));
    }

    /// <summary>都市の切り替え時にキャッシュと有効状態を破棄する。</summary>
    public void Clear()
    {
        active = false;
        loaded = false;
        requestSerial++;
        risks.Clear();
    }

    private void Apply(AccidentRiskResponse response)
    {
        risks.Clear();
        if (response?.path_ids != null && response.risks != null)
        {
            int count = Mathf.Min(response.path_ids.Count, response.risks.Count);
            for (int i = 0; i < count; i++)
            {
                risks[response.path_ids[i]] = Mathf.Clamp01(response.risks[i]);
            }
        }
        loaded = true;
        VisualModeHandler.Instance?.RefreshObjects(InputObjectType.PATH);
    }
}

/// <summary>GET /paths/accident-risk の応答。</summary>
public class AccidentRiskResponse
{
    public List<int> path_ids = new List<int>();
    public List<float> risks = new List<float>();
}
