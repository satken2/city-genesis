using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

/// <summary>
/// Render LOD measurement infrastructure. Managers report object counts by render LOD and mesh generation times,
/// displayed at the top left by <see cref="DrawLodStatsOverlay"/> (toggle with F8).
/// Assess performance improvements using frame time, generation time, and vertex count here, rather than vertex reduction percentage alone.
/// Measurements are static, so collection always runs without placing a component in the scene.
/// </summary>
public static class DrawLodStats
{
    public enum Category { Building = 0, Path = 1 }

    private static readonly int[,] objectCounts = new int[2, 4];
    private static readonly double[] generationMsWindow = new double[2];
    private static readonly int[] generationCountWindow = new int[2];
    private static double lastGenerationMs0, lastGenerationMs1;
    private static int lastGenerationCount0, lastGenerationCount1;
    private static float windowStart;

    /// <summary>Call when an object's render LOD changes (including creation/destruction). from/to may be null for creation/destruction.</summary>
    public static void OnDrawLodChanged(Category category, DrawLod? from, DrawLod? to)
    {
        int c = (int)category;
        if (from.HasValue) objectCounts[c, (int)from.Value] = Mathf.Max(0, objectCounts[c, (int)from.Value] - 1);
        if (to.HasValue) objectCounts[c, (int)to.Value]++;
    }

    /// <summary>Report mesh generation time (ms) for one object. Aggregate over one-second windows.</summary>
    public static void AddGenerationMs(Category category, double ms)
    {
        RollWindow();
        generationMsWindow[(int)category] += ms;
        generationCountWindow[(int)category]++;
        RenderWorkScheduler.CountEvent(category == Category.Building ? "building.generated" : "path.generated");
    }

    public static int GetObjectCount(Category category, DrawLod lod) => objectCounts[(int)category, (int)lod];

    /// <summary>Total generation time and count in the latest completed one-second window.</summary>
    public static void GetLastWindow(Category category, out double ms, out int count)
    {
        RollWindow();
        if (category == Category.Building) { ms = lastGenerationMs0; count = lastGenerationCount0; }
        else { ms = lastGenerationMs1; count = lastGenerationCount1; }
    }

    /// <summary>Reset object counts for a category to zero (called when each manager clears all).</summary>
    public static void ResetCounts(Category category)
    {
        int c = (int)category;
        for (int i = 0; i < 4; i++) objectCounts[c, i] = 0;
    }

    private static void RollWindow()
    {
        float now = Time.realtimeSinceStartup;
        if (now - windowStart < 1f) return;
        lastGenerationMs0 = generationMsWindow[0];
        lastGenerationMs1 = generationMsWindow[1];
        lastGenerationCount0 = generationCountWindow[0];
        lastGenerationCount1 = generationCountWindow[1];
        generationMsWindow[0] = generationMsWindow[1] = 0;
        generationCountWindow[0] = generationCountWindow[1] = 0;
        windowStart = now;
    }
}

/// <summary>
/// Debug display of render LOD statistics and per-frame CPU/render breakdown. No scene placement needed;
/// creates its own persistent object at startup. Toggle with F8. Uses ASCII labels so Web builds render clearly
/// without embedded CJK fonts, and positions clear of top-left HUD icons.
/// </summary>
public class DrawLodStatsOverlay : MonoBehaviour
{
    private const Key TOGGLE_KEY = Key.F8;
    private const float SAMPLE_INTERVAL_SEC = 2f;

    private bool visible;
    private float nextSampleTime;
    private long sampledVertices, sampledTriangles;
    private int sampledRenderers, sampledSubMeshes;
    private float smoothedFrameMs;
    private readonly float[] frameSamples = new float[600];
    private int frameSampleCount, frameSampleIndex;
    private float p95, p99;
    private readonly StringBuilder sb = new StringBuilder(1536);
    private GUIStyle style;
    private Texture2D backgroundTexture;

    // Frame phase breakdown (active only while the overlay is visible).
    private FrameTimingBegin timingBegin;
    private FrameTimingEnd timingEnd;
    private long updateStartTick, lateStartTick, lateEndTick, renderStartTick, renderEndTick;
    private int renderAccumFrame = -1;
    private double renderAccumMs;
    private float smoothUpdateMs, smoothLateMs, smoothPreRenderMs, smoothRenderMs, smoothWaitMs;
    private ProfilerRecorder drawCallsRecorder, batchesRecorder, setPassRecorder, shadowCastersRecorder, trianglesRecorder;

    private static double TicksToMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    private static float Smooth(float current, double sample)
    {
        float value = (float)System.Math.Max(0.0, sample);
        return current <= 0f ? value : Mathf.Lerp(current, value, 0.1f);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (FindAnyObjectByType<DrawLodStatsOverlay>() != null) return;
        var go = new GameObject("DrawLodStatsOverlay");
        go.hideFlags = HideFlags.HideAndDontSave;
        DontDestroyOnLoad(go);
        var overlay = go.AddComponent<DrawLodStatsOverlay>();
        overlay.timingBegin = go.AddComponent<FrameTimingBegin>();
        overlay.timingEnd = go.AddComponent<FrameTimingEnd>();
        overlay.timingBegin.Owner = overlay;
        overlay.timingEnd.Owner = overlay;
        overlay.timingBegin.enabled = false;
        overlay.timingEnd.enabled = false;
    }

    internal void MarkUpdateStart()
    {
        long now = Stopwatch.GetTimestamp();
        if (renderEndTick > 0)
        {
            smoothWaitMs = Smooth(smoothWaitMs, TicksToMs(now - renderEndTick));
            smoothRenderMs = Smooth(smoothRenderMs, renderAccumMs);
            renderAccumMs = 0;
        }
        updateStartTick = now;
    }

    internal void MarkLateStart()
    {
        long now = Stopwatch.GetTimestamp();
        if (updateStartTick > 0) smoothUpdateMs = Smooth(smoothUpdateMs, TicksToMs(now - updateStartTick));
        lateStartTick = now;
    }

    internal void MarkLateEnd()
    {
        long now = Stopwatch.GetTimestamp();
        if (lateStartTick > 0) smoothLateMs = Smooth(smoothLateMs, TicksToMs(now - lateStartTick));
        lateEndTick = now;
    }

    private void OnBeginContextRendering(ScriptableRenderContext context, List<Camera> cameras)
    {
        long now = Stopwatch.GetTimestamp();
        if (renderAccumFrame != Time.frameCount)
        {
            renderAccumFrame = Time.frameCount;
            renderAccumMs = 0;
            if (lateEndTick > 0 && now >= lateEndTick)
                smoothPreRenderMs = Smooth(smoothPreRenderMs, TicksToMs(now - lateEndTick));
        }
        renderStartTick = now;
    }

    private void OnEndContextRendering(ScriptableRenderContext context, List<Camera> cameras)
    {
        long now = Stopwatch.GetTimestamp();
        if (renderStartTick > 0 && now >= renderStartTick) renderAccumMs += TicksToMs(now - renderStartTick);
        renderEndTick = now;
    }

    private void SetInstrumentationActive(bool active)
    {
        if (timingBegin != null) timingBegin.enabled = active;
        if (timingEnd != null) timingEnd.enabled = active;
        RenderPipelineManager.beginContextRendering -= OnBeginContextRendering;
        RenderPipelineManager.endContextRendering -= OnEndContextRendering;
        DisposeRecorders();

        updateStartTick = lateStartTick = lateEndTick = renderStartTick = renderEndTick = 0;
        renderAccumFrame = -1;
        renderAccumMs = 0;
        smoothUpdateMs = smoothLateMs = smoothPreRenderMs = smoothRenderMs = smoothWaitMs = 0f;

        if (!active) return;
        RenderPipelineManager.beginContextRendering += OnBeginContextRendering;
        RenderPipelineManager.endContextRendering += OnEndContextRendering;
        drawCallsRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
        batchesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
        setPassRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
        shadowCastersRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Shadow Casters Count");
        trianglesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
    }

    private void DisposeRecorders()
    {
        if (drawCallsRecorder.Valid) drawCallsRecorder.Dispose();
        if (batchesRecorder.Valid) batchesRecorder.Dispose();
        if (setPassRecorder.Valid) setPassRecorder.Dispose();
        if (shadowCastersRecorder.Valid) shadowCastersRecorder.Dispose();
        if (trianglesRecorder.Valid) trianglesRecorder.Dispose();
        drawCallsRecorder = batchesRecorder = setPassRecorder = shadowCastersRecorder = trianglesRecorder = default;
    }

    private void OnDestroy()
    {
        SetInstrumentationActive(false);
        if (backgroundTexture != null) Destroy(backgroundTexture);
        backgroundTexture = null;
    }

    private void Update()
    {
        // Display exponentially smoothed frame time (instantaneous values are unreadable).
        float frameMs = Time.unscaledDeltaTime * 1000f;
        frameSamples[frameSampleIndex++ % frameSamples.Length] = frameMs;
        frameSampleCount = Mathf.Min(frameSampleCount+1, frameSamples.Length);
        smoothedFrameMs = smoothedFrameMs <= 0f ? frameMs : Mathf.Lerp(smoothedFrameMs, frameMs, 0.1f);

        if (InputUtil.KeyWasPressedThisFrame(TOGGLE_KEY))
        {
            visible = !visible;
            SetInstrumentationActive(visible);
            nextSampleTime = 0f;
        }
        if (!visible) return;
        if (Time.realtimeSinceStartup >= nextSampleTime)
        {
            var sorted = new float[frameSampleCount];
            System.Array.Copy(frameSamples, sorted, frameSampleCount);
            System.Array.Sort(sorted);
            p95 = sorted[Mathf.Min(sorted.Length-1, Mathf.FloorToInt(sorted.Length*.95f))];
            p99 = sorted[Mathf.Min(sorted.Length-1, Mathf.FloorToInt(sorted.Length*.99f))];
            SampleSceneMeshes();
            nextSampleTime = Time.realtimeSinceStartup + SAMPLE_INTERVAL_SEC;
        }
    }

    private void SampleSceneMeshes()
    {
        sampledVertices = 0;
        sampledTriangles = 0;
        sampledRenderers = 0;
        sampledSubMeshes = 0;
        // Exclude inactive objects (parked in the pool), since they are not rendered.
        var filters = FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var mf in filters)
        {
            Mesh m = mf.sharedMesh;
            if (m == null) continue;
            var r = mf.GetComponent<Renderer>();
            if (r != null && (!r.enabled || r.forceRenderingOff)) continue;
            sampledRenderers++;
            sampledSubMeshes += m.subMeshCount;
            sampledVertices += m.vertexCount;
            for (int s = 0; s < m.subMeshCount; s++)
            {
                sampledTriangles += (long)m.GetIndexCount(s) / 3;
            }
        }
    }

    private static string FormatRecorder(ProfilerRecorder recorder) => recorder.Valid ? $"{recorder.LastValue:N0}" : "n/a";

    private void OnGUI()
    {
        if (!visible) return;
        if (style == null)
        {
            backgroundTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            backgroundTexture.SetPixel(0, 0, new Color(0.05f, 0.07f, 0.10f, 0.86f));
            backgroundTexture.Apply();
            style = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.UpperLeft,
                fontSize = 13,
                richText = false,
                padding = new RectOffset(10, 10, 8, 8),
            };
            style.normal.textColor = Color.white;
            style.normal.background = backgroundTexture;
        }

        sb.Clear();
        sb.AppendLine($"[DrawLOD stats] F8 toggle | frame {smoothedFrameMs:F1} ms ({(smoothedFrameMs > 0 ? 1000f / smoothedFrameMs : 0):F0} fps) | p95 {p95:F1} / p99 {p99:F1} ms");
        sb.AppendLine($"Phases(ms): Update {smoothUpdateMs:F1} | Late {smoothLateMs:F1} (Sched {RenderWorkScheduler.LastFrameMs:F1}/{PerformanceConfig.FrameBudgetMs:F1}) | PreRen {smoothPreRenderMs:F1} | Render {smoothRenderMs:F1} | Wait/Present {smoothWaitMs:F1}");
        sb.AppendLine($"Render: draws {FormatRecorder(drawCallsRecorder)} | batches {FormatRecorder(batchesRecorder)} | setPass {FormatRecorder(setPassRecorder)} | shadows {FormatRecorder(shadowCastersRecorder)} | tris {FormatRecorder(trianglesRecorder)}");
        string maxStepOwner = string.IsNullOrEmpty(RenderWorkScheduler.MaximumStepName) ? "-" : RenderWorkScheduler.MaximumStepName;
        sb.AppendLine($"Sched: waiting {RenderWorkScheduler.WaitingCount} | maxStep {RenderWorkScheduler.MaximumStepMs:F1} ms ({maxStepOwner}) | cache {RenderObjectCache.TotalBytes/(1024*1024)}/{RenderObjectCache.GlobalLimit/(1024*1024)} MiB");
        sb.AppendLine($"RoadMark: {(RoadMarkingAtlas.ReservedBytes + RoadMarkingAtlas.TableBytes)/(1024*1024)}/{RoadMarkingAtlas.BudgetBytes/(1024*1024)} MiB | pages {RoadMarkingAtlas.ResidentPages} | pending {RoadMarkingAtlas.PendingPages} | baked {RoadMarkingAtlas.BakedPages} hit {RoadMarkingAtlas.CacheHits} evict {RoadMarkingAtlas.Evictions}");
        sb.AppendLine($"InstParts: batches {InstancedPartRenderer.SubmittedBatchCount:N0} | inst {InstancedPartRenderer.SubmittedInstanceCount:N0} | groups {InstancedPartRenderer.GroupCount:N0} | rebuilt {InstancedPartRenderer.RebuiltGroupCount:N0}");
        if (PropManager.Instance != null)
        {
            sb.AppendLine($"Props: cand {PropManager.Instance.ResidentCandidateCount:N0} / hide {PropManager.Instance.DistanceHiddenCount:N0} / draw {PropManager.Instance.SubmittedInstanceCount:N0} / shadow {PropManager.Instance.SubmittedShadowInstances:N0} | ForestGPU {PropManager.Instance.ForestCandidateCount:N0} cand / {PropManager.Instance.SubmittedForestBatches:N0} batches");
        }
        sb.AppendLine($"Occlusion: solids {StreetOcclusion.SolidCount:N0} | hidden buildings+batches {StreetOcclusion.HiddenBuildings:N0} / inst {StreetOcclusion.HiddenInstances:N0} | shadow {PropRenderPolicy.ShadowDistance:F0} m");
        AppendCategory("Buildings", DrawLodStats.Category.Building);
        AppendCategory("Paths", DrawLodStats.Category.Path);
        sb.AppendLine($"SceneMeshes: renderers {sampledRenderers:N0} | submeshes {sampledSubMeshes:N0} | verts {sampledVertices:N0} | tris {sampledTriangles:N0} (2s)");
        Camera cam = Camera.main;
        if (cam != null)
        {
            Vector3 p = cam.transform.position;
            sb.AppendLine($"Camera: ({p.x:F0}, {p.y:F0}, {p.z:F0}) pitch {cam.transform.eulerAngles.x:F0} fov {cam.fieldOfView:F0}");
        }
        float boxWidth = Mathf.Min(840f, Screen.width - 16f);
        float boxX = Mathf.Clamp(260f, 8f, Mathf.Max(8f, Screen.width - boxWidth - 8f));
        var content = new GUIContent(sb.ToString());
        GUI.Box(new Rect(boxX, 8f, boxWidth, style.CalcHeight(content, boxWidth)), content, style);
    }

    private void AppendCategory(string label, DrawLodStats.Category category)
    {
        DrawLodStats.GetLastWindow(category, out double ms, out int count);
        sb.AppendLine(
            $"{label}: close {DrawLodStats.GetObjectCount(category, DrawLod.Close):N0}  " +
            $"normal {DrawLodStats.GetObjectCount(category, DrawLod.Normal):N0}  " +
            $"far {DrawLodStats.GetObjectCount(category, DrawLod.Far):N0}  " +
            $"| gen {count} / {ms:F1} ms (1s)");
    }
}

[DefaultExecutionOrder(-10000)]
internal sealed class FrameTimingBegin : MonoBehaviour
{
    internal DrawLodStatsOverlay Owner;
    private void Update() => Owner?.MarkUpdateStart();
    private void LateUpdate() => Owner?.MarkLateStart();
}

[DefaultExecutionOrder(10000)]
internal sealed class FrameTimingEnd : MonoBehaviour
{
    internal DrawLodStatsOverlay Owner;
    private void LateUpdate() => Owner?.MarkLateEnd();
}
