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
    /// <summary>
    /// Maximum per-frame processing time (milliseconds) for operations such as coroutine object generation.
    /// During hidden initial loading, dedicate most of each frame (100ms) to building the scene while keeping
    /// the window responsive. During interactive play, use a fixed share of the actual frame time, never less
    /// than that share of the target frame time.
    /// </summary>
    public static float FrameBudgetMs
    {
        get
        {
            if (IsInitialLoading) return 100f;
            float targetFps = Application.targetFrameRate > 0
                ? Application.targetFrameRate
                : 60f;
            // Fraction of frame time allocated to coroutine work.
            // Remaining time is used for rendering, physics, input, etc.
            const float budgetRatio = 0.25f;
            float frameTime = Mathf.Max(1000f / targetFps, Time.smoothDeltaTime * 1000f);
            return Mathf.Max(2f, frameTime * budgetRatio);
        }
    }
}
