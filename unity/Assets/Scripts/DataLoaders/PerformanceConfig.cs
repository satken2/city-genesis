using UnityEngine;

/// <summary>
/// Centralized performance settings.
/// Provide runtime-adjustable parameters such as frame budgets and LOD switching thresholds.
/// </summary>
public static class PerformanceConfig
{
    /// <summary>Budget for parking completed render objects. Use only part of PC memory, capped even on large machines.</summary>
    private static int cacheMemoryMiB = -1;
    private static int CacheMemoryMiB => cacheMemoryMiB >= 0 ? cacheMemoryMiB : cacheMemoryMiB = SystemInfo.systemMemorySize;
    public static long BuildingCacheBytes => CacheBudget(CacheMemoryMiB, 16, 256, 2048);
    public static long RenderCacheBytes => CacheBudget(CacheMemoryMiB, 12, 512, 3072);

    private static long CacheBudget(int memoryMiB, int divisor, int minimumMiB, int maximumMiB)
        => (long)System.Math.Max(minimumMiB, System.Math.Min(maximumMiB, memoryMiB / divisor)) * 1024 * 1024;

    private static bool IsInitialLoading =>
        (GameStateManager.Instance != null && GameStateManager.Instance.IsInitialLoading)
        || InteriorMode.IsLoadingTransition
        || AerialPhotoCapture.IsCapturing;

    /// <summary>Cooperative yield interval preventing one generator from monopolizing the shared budget.</summary>
    public static float SliceBudgetMs
    {
        get
        {
            float maxSlice = IsInitialLoading ? 8f : 0.5f;
            return Mathf.Max(0.05f, Mathf.Min(maxSlice, FrameBudgetMs - (float)RenderWorkScheduler.UsedMs));
        }
    }
    /// <summary>操作中は通常の予算に戻し、黒画面でのロード中は生成を優先する。</summary>
    public static float FrameBudgetMs
    {
        get
        {
            if (IsInitialLoading) return 100f;
            int fps = Application.targetFrameRate;
            return InteractiveBudget(1000f / (fps > 0 ? fps : 60), Time.smoothDeltaTime * 1000f,
                Time.unscaledDeltaTime * 1000f, (float)RenderWorkScheduler.LastFrameMs, LodCamera.Settled);
        }
    }

    internal static float InteractiveBudget(float targetMs, float smoothMs, float elapsedMs, float usedMs, bool settled)
    {
        float normal = Mathf.Max(2f, Mathf.Max(targetMs, smoothMs) * .25f);
        if (!settled) return normal;

        // 静止中は細部の表示を優先し、30fpsを割り込むときに超過分を引く。
        // 前回の実費から少しずつ広げ、生成が途切れた後に大きな枠を持ち越さない。
        float settledFrameMs = Mathf.Max(targetMs, 1000f / 30f);
        float next = Mathf.Min(targetMs * .6f, usedMs + .5f);
        return Mathf.Max(normal, next - Mathf.Max(0f, elapsedMs - settledFrameMs));
    }
}
